using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using TeamTrace.Application.Analysis;
using TeamTrace.Application.Intake;
using TeamTrace.Domain.Analysis;
using TeamTrace.Domain.Intake;
using TeamTrace.Domain.Review;
using Xunit.Abstractions;

namespace TeamTrace.Api.IntegrationTests;

public sealed class LongTranscriptTests(ITestOutputHelper output)
{
    [Fact]
    public async Task OversizedFixtureResumesAfterWorkerRestartAndPublishesOneReconciledDraft()
    {
        var fixture = Path.Combine(AppContext.BaseDirectory, "EvaluationFixtures", "overlap-long-source.vtt");
        await using var f = await AnalysisFixture.CreateAsync(transcript: await File.ReadAllTextAsync(fixture));
        f.Adapter.Reference = f.Adapter.Reference with
        {
            LongTranscriptVersion = LongTranscriptAnalysis.LegacyVersion,
            MaxOutputTokens = 2048,
            PromptVersion = AnalysisContract.StructuredPromptVersion
        };
        var run = (await f.RequestAsync()).Run;
        var firstPass = new List<string>();
        var attempted = new List<string>();
        var interrupted = false;
        f.Adapter.GenerateStage = (stage, payload, ids, _) =>
        {
            if (stage == "extract")
            {
                using var doc = JsonDocument.Parse(payload);
                var chunk = doc.RootElement.GetProperty("segments");
                var last = chunk[chunk.GetArrayLength() - 1].GetProperty("id").GetString()!;
                attempted.Add(last);
                if (attempted.Count == 2 && !interrupted)
                {
                    interrupted = true;
                    throw new IOException("Simulated worker stop after first checkpoint");
                }
                firstPass.Add(last);
                return Json("Summary", "Key source", "A backed fact", null, null, last);
            }
            using var reconciliation = JsonDocument.Parse(payload);
            var selected = reconciliation.RootElement.GetProperty("newEvidenceIds")[0].GetString()!;
            return Json("Task", "Reconciled", "Final action", "Lan", "thứ Sáu", selected, reconcile: true);
        };

        await Assert.ThrowsAsync<IOException>(() => f.Tick());
        Assert.Equal(0, await f.ReadDb(db => db.Outcomes.CountAsync()));
        Assert.Equal(AnalysisStatus.Running, await f.ReadDb(db => db.AnalysisRuns.Select(r => r.Status).SingleAsync()));
        var inProgress = await f.Store(s => s.GetAsync(f.User, f.Workspace, f.Meeting, run.Id, default));
        Assert.NotNull(inProgress.Progress);
        Assert.Equal(1, inProgress.Progress.CompletedChunks);
        Assert.True(inProgress.Progress.TotalChunks > 1);
        Assert.Equal("Key source", Assert.Single(inProgress.Progress.UnreconciledPreview).Title);
        await f.RestartAsync();
        f.Clock.Advance(7);
        await f.Tick(); // Recover the expired lease and schedule a retry.
        f.Clock.Advance(2);
        await f.Tick();

        Assert.Equal(1, attempted.Count(id => id == attempted[0]));
        Assert.Equal(2, attempted.Count(id => id == attempted[1]));
        Assert.Equal(firstPass.Count, firstPass.Distinct().Count());
        var completed = await f.ReadDb(db => db.AnalysisRuns.SingleAsync());
        Assert.Equal(AnalysisStatus.Succeeded, completed.Status);
        Assert.Equal(2, completed.AttemptCount);
        var final = await f.Store(s => s.GetAsync(f.User, f.Workspace, f.Meeting, run.Id, default));
        Assert.Equal(final.Progress!.TotalChunks, final.Progress.CompletedChunks);
        Assert.Empty(final.Progress.UnreconciledPreview);
        Assert.Equal(0, f.Adapter.Calls);
        var draft = Assert.Single(await f.ReadDb(db => db.Outcomes.Where(x => x.AnalysisRunId == run.Id).ToListAsync()));
        Assert.Equal(ReviewStatus.Draft, draft.ReviewStatus);
        Assert.Equal(3, await f.ReadDb(db => db.Evidence.Select(x => x.Purpose).Distinct().CountAsync()));

        var box = await f.ReadDb(db => db.Outbox.OrderByDescending(x => x.AvailableAt).FirstAsync());
        var calls = attempted.Count;
        await f.Broker.PublishAsync(new(box.Id, box.MessageType, 1, f.Workspace, run.Id, f.Source), default);
        await f.Tick();
        Assert.Equal(calls, attempted.Count);
        Assert.Equal(1, await f.ReadDb(db => db.Outcomes.CountAsync()));
    }

    [Fact]
    public async Task NewRunReusesFailedChunksOnlyForTheSameSourceAndModelConfiguration()
    {
        var fixture = Path.Combine(AppContext.BaseDirectory, "EvaluationFixtures", "overlap-long-source.vtt");
        await using var f = await AnalysisFixture.CreateAsync(transcript: await File.ReadAllTextAsync(fixture));
        f.Adapter.Reference = f.Adapter.Reference with
        {
            LongTranscriptVersion = LongTranscriptAnalysis.LegacyVersion,
            MaxOutputTokens = 2048,
            PromptVersion = AnalysisContract.StructuredPromptVersion
        };
        var extractCalls = new List<string>();
        var failing = true;
        f.Adapter.GenerateStage = (stage, payload, ids, _) =>
        {
            if (stage == "extract")
            {
                extractCalls.Add(ids.Last());
                if (failing && extractCalls.Count == 2) throw new ModelException("InvalidModelOutput");
            }
            if (stage == "extract") return Json("Summary", "Key source", "A backed fact", null, null, ids.Last());
            using var reconciliation = JsonDocument.Parse(payload);
            var evidence = reconciliation.RootElement.GetProperty("newEvidenceIds")[0].GetString()!;
            return Json("Summary", "Key source", "A backed fact", null, null, evidence, reconcile: true);
        };
        var failed = (await f.RequestAsync()).Run.Id;
        await f.Tick();
        Assert.Equal("Failed", (await f.Store(s => s.GetAsync(f.User, f.Workspace, f.Meeting, failed, default))).Status);
        var firstChunk = extractCalls[0];
        var failedChunk = extractCalls[1];

        failing = false;
        extractCalls.Clear();
        var retry = (await f.RequestAsync()).Run.Id;
        await f.Tick();
        Assert.Equal("Succeeded", (await f.Store(s => s.GetAsync(f.User, f.Workspace, f.Meeting, retry, default))).Status);
        Assert.DoesNotContain(firstChunk, extractCalls);
        Assert.Equal(failedChunk, extractCalls[0]);

        extractCalls.Clear();
        f.Adapter.Reference = f.Adapter.Reference with { MaxOutputTokens = 2049 };
        await f.RequestAsync();
        await f.Tick();
        Assert.Equal(firstChunk, extractCalls[0]);
    }

    [Fact]
    public async Task ParallelMapCompletesOutOfOrderAndPublishesEvidenceBackedDrafts()
    {
        var fixture = Path.Combine(AppContext.BaseDirectory, "EvaluationFixtures", "overlap-long-source.vtt");
        await using var f = await AnalysisFixture.CreateAsync(transcript: await File.ReadAllTextAsync(fixture));
        f.Adapter.Reference = f.Adapter.Reference with
        {
            LongTranscriptVersion = LongTranscriptAnalysis.Version,
            MapParallelism = 2,
            MaxInputBytes = 5000,
            MaxOutputTokens = 2048,
            PromptVersion = AnalysisContract.StructuredPromptVersion
        };
        var secondFinished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var mapCalls = 0;
        var summaryCalls = 0;
        f.Adapter.GenerateStage = async (stage, payload, ids, ct) =>
        {
            if (stage == "extract")
            {
                var call = Interlocked.Increment(ref mapCalls);
                if (call == 1) await secondFinished.Task.WaitAsync(TimeSpan.FromSeconds(4), ct);
                if (call == 2) secondFinished.TrySetResult();
                var raw = await Json("Task", "Task " + ids.Last(), "Check the fixtures.", null, null, ids.Last());
                return raw.Insert(raw.Length - 1, ",\"changes\":[]");
            }

            Assert.Equal("summarize", stage);
            summaryCalls++;
            return await Json("Summary", "Meeting summary", "Tasks were discussed.", null, null, ids.First());
        };

        var run = (await f.RequestAsync()).Run;
        await f.Tick();
        var final = await f.Store(s => s.GetAsync(f.User, f.Workspace, f.Meeting, run.Id, default));
        Assert.Equal("Succeeded", final.Status);
        Assert.True(mapCalls > 1);
        Assert.Equal(mapCalls, final.Progress!.CompletedChunks);
        Assert.Equal(mapCalls, final.Progress.TotalChunks);
        Assert.Equal(mapCalls, final.TaskCount);
        Assert.True(summaryCalls >= 1);
    }

    [LocalTranscriptFact]
    public async Task LocalOllamaAnalyzesSuppliedTranscriptThroughApiAndWorker()
    {
        var file = Environment.GetEnvironmentVariable("TEAMTRACE_PIPELINE_VTT")!;
        var model = Environment.GetEnvironmentVariable("TEAMTRACE_PIPELINE_MODEL")!;
        var transcript = await File.ReadAllTextAsync(file);
        await using var f = await AnalysisFixture.CreateAsync(localModel: model);
        using var factory = new OidcApiFactory(f.Settings);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri(OidcApiFactory.ApiOrigin),
            AllowAutoRedirect = false,
            HandleCookies = true
        });
        using var login = await client.GetAsync("/api/auth/login/google");
        using var callback = await client.GetAsync(factory.CreateCallback(login.Headers.Location!, "google"));
        Assert.Equal(HttpStatusCode.Redirect, callback.StatusCode);
        var identity = await client.GetFromJsonAsync<JsonElement>("/api/auth/me");
        var user = identity.GetProperty("userId").GetGuid();
        await f.Db(async db =>
        {
            db.Members.Add(new WorkspaceMember { WorkspaceId = f.Workspace, UserId = user, Role = MemberRole.Member });
            await db.SaveChangesAsync();
        });
        var csrf = await client.GetFromJsonAsync<JsonElement>("/api/auth/csrf");
        client.DefaultRequestHeaders.Add("X-CSRF-Token", csrf.GetProperty("token").GetString());
        var meetingPath = $"/api/workspaces/{f.Workspace}/meetings/{f.Meeting}";
        using var form = new MultipartFormDataContent();
        using var fileContent = new StringContent(transcript, Encoding.UTF8, new MediaTypeHeaderValue("text/vtt"));
        form.Add(fileContent, "file", Path.GetFileName(file));
        form.Add(new StringContent("2"), "expectedVersion");
        form.Add(new StringContent("Local pipeline verification"), "reason");
        form.Add(new StringContent("true"), "startAnalysis");
        var timer = Stopwatch.StartNew();
        using var response = await client.PostAsync($"{meetingPath}/transcript-revisions", form);
        var imported = await response.Content.ReadFromJsonAsync<TranscriptImportResult>();
        Assert.True(response.StatusCode == HttpStatusCode.Accepted, imported?.AnalysisErrorCode);
        var job = Assert.IsType<Guid>(imported!.JobId);
        var location = $"/api/workspaces/{f.Workspace}/meetings/{f.Meeting}/analysis-runs/{job}";
        Assert.Equal(location, response.Headers.Location?.OriginalString);
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(20));

        RunView run;
        do
        {
            await f.Tick(deadline.Token);
            run = (await client.GetFromJsonAsync<RunView>(location, deadline.Token))!;
            if (run.Status is "Queued" or "Running") await Task.Delay(250, deadline.Token);
        }
        while (run.Status is "Queued" or "Running");

        var cues = await f.ReadDb(db => db.Segments.CountAsync(x => x.TranscriptRevisionId == imported.Id));
        var checkpoints = await f.ReadDb(db => db.Database.SqlQueryRaw<int>("SELECT count(*)::int AS \"Value\" FROM analysis_checkpoint WHERE stage = 'extract'").SingleAsync());
        output.WriteLine($"{Path.GetFileName(file)}: {Encoding.UTF8.GetByteCount(transcript)} bytes, {cues} cues, {checkpoints} saved chunks, {timer.Elapsed.TotalSeconds:F2}s, {run.AttemptCount} attempts, status {run.Status}, error {run.ErrorCode}, drafts {run.SummaryCount}/{run.TaskCount}/{run.DecisionCount} (summary/task/decision).");
        Assert.True(run.Status == "Succeeded", run.ErrorCode);
        Assert.True(checkpoints > 1);
        Assert.Equal(imported.Id, run.TranscriptRevisionId);
        Assert.Equal(checkpoints, run.Progress!.CompletedChunks);
        Assert.Equal(checkpoints, run.Progress.TotalChunks);
        Assert.Empty(run.Progress.UnreconciledPreview);
        Assert.True(run.SummaryCount + run.TaskCount + run.DecisionCount > 0, "Expected a draft for this sample.");
        var statuses = await f.ReadDb(db => db.Outcomes.Select(x => x.ReviewStatus).Distinct().ToListAsync());
        Assert.Equal(ReviewStatus.Draft, Assert.Single(statuses));
    }

    private static Task<string> Json(string kind, string title, string body, string? owner, string? due, string id, bool reconcile = false)
    {
        var outcome = new
        {
            kind,
            title,
            body,
            proposedOwnerText = owner,
            proposedDueText = due,
            evidence = new
            {
                contentSegmentIds = new[] { id },
                ownerSegmentIds = owner is null ? [] : new[] { id },
                dueDateSegmentIds = due is null ? [] : new[] { id }
            }
        };
        return Task.FromResult(reconcile
            ? JsonSerializer.Serialize(new { schemaVersion = "1", changes = new[] { new { draftId = (string?)null, sourceSegmentIds = new[] { id }, outcome } } })
            : JsonSerializer.Serialize(new { schemaVersion = "1", outcomes = new[] { outcome } }));
    }

    private sealed class LocalTranscriptFactAttribute : FactAttribute
    {
        public LocalTranscriptFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("TEAMTRACE_PIPELINE_VTT")) ||
                string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("TEAMTRACE_PIPELINE_MODEL")))
                Skip = "Set TEAMTRACE_PIPELINE_VTT and TEAMTRACE_PIPELINE_MODEL for a local Ollama end-to-end run.";
        }
    }
}
