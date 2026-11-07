using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using RabbitMQ.Client;
using TeamTrace.Application.Analysis;
using TeamTrace.Application.Intake;
using TeamTrace.Domain.Analysis;
using TeamTrace.Domain.Intake;
using TeamTrace.Domain.Outcomes;
using TeamTrace.Domain.Review;
using TeamTrace.Infrastructure.Persistence;

namespace TeamTrace.Api.IntegrationTests;

public sealed class AnalysisTests
{
    [Fact]
    public async Task RealBrokerPersistsDraftAndDuplicateDeliveryDoesNotInferAgain()
    {
        await using var f = await AnalysisFixture.CreateAsync(); var request = f.Request(); var run = await f.RequestAsync(request);
        f.Adapter.Configured = false;
        Assert.Equal(run.Run.Id, (await f.RequestAsync(request)).Run.Id); // Replay does not need current configuration.
        f.Adapter.Configured = true;
        await f.Tick();
        Assert.Equal(AnalysisStatus.Succeeded, await f.ReadDb(db => db.AnalysisRuns.Select(x => x.Status).SingleAsync()));
        var output = await f.ReadDb(db => db.Outcomes.SingleAsync()); Assert.Equal(ReviewStatus.Draft, output.ReviewStatus);
        var revision = await f.ReadDb(db => db.OutcomeRevisions.SingleAsync()); Assert.Null(revision.OwnerMemberId); Assert.Null(revision.DueDate); Assert.Null(revision.ActorUserId);
        Assert.Equal("Lan", revision.ProposedOwnerText);
        Assert.Equal(f.Source, output.TranscriptRevisionId);
        var box = await f.ReadDb(db => db.Outbox.SingleAsync());
        await f.Broker.PublishAsync(new(box.Id, box.MessageType, 1, f.Workspace, run.Run.Id, f.Source), default);
        await f.Tick(); Assert.Equal(1, f.Adapter.Calls); Assert.Equal(1, await f.ReadDb(db => db.Outcomes.CountAsync()));
        Assert.Equal(1, await f.ReadDb(db => db.Activities.CountAsync(x => x.Action == "OutcomeProposed" && x.ActorUserId == null && x.ActorKind == "System")));
        Assert.Equal(1, await f.ReadDb(db => db.Evidence.CountAsync()));
    }
    [Fact]
    public async Task ReplayConflictsAuthorizationConfigurationAndAtomicRequest()
    {
        await using var f = await AnalysisFixture.CreateAsync(); f.Adapter.Configured = false;
        Assert.Equal(503, (await Assert.ThrowsAsync<AnalysisException>(() => f.RequestAsync())).Status);
        Assert.Equal(0, await f.ReadDb(db => db.AnalysisRuns.CountAsync())); Assert.Equal(0, await f.ReadDb(db => db.Outbox.CountAsync()));
        f.Adapter.Configured = true; var request = f.Request();
        var runs = await Task.WhenAll(f.RequestAsync(request), f.RequestAsync(request)); Assert.Equal(runs[0].Run.Id, runs[1].Run.Id);
        Assert.Equal(1, await f.ReadDb(db => db.AnalysisRuns.CountAsync())); Assert.Equal(1, await f.ReadDb(db => db.Outbox.CountAsync()));
        Assert.Equal(1, await f.ReadDb(db => db.Activities.CountAsync(x => x.Action == "AnalysisRequested")));
        Assert.Equal("RequestKeyConflict", (await Assert.ThrowsAsync<AnalysisException>(() => f.RequestAsync(request with { ExpectedMeetingVersion = 3 }))).Code);
        Assert.Equal(409, (await Assert.ThrowsAsync<AnalysisException>(() => f.RequestAsync(f.Request() with { ExpectedMeetingVersion = 1 }))).Status);
        await f.Db(async db => { var member = await db.Members.SingleAsync(); member.Role = MemberRole.Viewer; await db.SaveChangesAsync(); });
        Assert.Equal(403, (await Assert.ThrowsAsync<AnalysisException>(() => f.RequestAsync(request))).Status);
        var read = await f.Store(s => s.GetAsync(f.User, f.Workspace, f.Meeting, runs[0].Run.Id, default)); Assert.Equal(runs[0].Run.Id, read.Id);
        Assert.Equal(404, (await Assert.ThrowsAsync<AnalysisException>(() => f.Store(s => s.GetAsync(f.User, Guid.NewGuid(), f.Meeting, read.Id, default)))).Status);
    }
    [Fact]
    public async Task SourceChangeAndArchiveDuringInferenceKeepOriginalEvidenceAndReadonlyHistory()
    {
        await using var f = await AnalysisFixture.CreateAsync(); var run = await f.RequestAsync();
        f.Adapter.Generate = async (input, _) =>
        {
            await f.WithServices(async sp =>
            {
                var intake = sp.GetRequiredService<IIntakeService>();
                await intake.ImportAsync(f.User, f.Workspace, f.Meeting, 2, "WEBVTT\n\n00:00.000 --> 00:02.000\nNew source\n", "Correction", default);
                await intake.ArchiveAsync(f.User, f.Workspace, f.Meeting, 3, default);
            });
            return JsonSerializer.Serialize(new ModelOutput("1", [new(OutcomeKind.Summary, "History", "Original source", null, null, new([input.Segments[0].Id], [], []))]), AnalysisContract.Json);
        };
        await f.Tick(); var view = await f.Store(s => s.GetAsync(f.User, f.Workspace, f.Meeting, run.Run.Id, default));
        Assert.True(view.IsOutdated); Assert.Equal("Succeeded", view.Status);
        Assert.Equal(f.Source, await f.ReadDb(db => db.Outcomes.Select(x => x.TranscriptRevisionId).SingleAsync()));
        Assert.Equal(409, (await Assert.ThrowsAsync<AnalysisException>(() => f.RequestAsync())).Status);
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EmptyResultsDifferFromInvalidOutputAndNeverSavePartialResults(bool invalid)
    {
        await using var f = await AnalysisFixture.CreateAsync(); await f.RequestAsync();
        f.Adapter.Generate = (input, _) => Task.FromResult(invalid ? JsonSerializer.Serialize(new ModelOutput("1", [new(OutcomeKind.Task, "Valid", "Body", null, null, new([input.Segments[0].Id], [], [])), new(OutcomeKind.Task, "Invalid", "Body", null, null, new([Guid.NewGuid()], [], []))]), AnalysisContract.Json) : "{\"schemaVersion\":\"1\",\"outcomes\":[]}");
        await f.Tick(); var run = await f.ReadDb(db => db.AnalysisRuns.SingleAsync());
        Assert.Equal(invalid ? AnalysisStatus.Failed : AnalysisStatus.Succeeded, run.Status); Assert.Equal(0, await f.ReadDb(db => db.Outcomes.CountAsync()));
        if (invalid) Assert.Equal("InvalidEvidence", run.ErrorCode); else Assert.Equal(0, run.TaskCount);
    }
    [Fact]
    public async Task BrokerFailureAndCrashAfterConfirmRecoverWithoutLostRun()
    {
        await using var f = await AnalysisFixture.CreateAsync(); await f.RequestAsync(); f.FailPublish = true;
        await Assert.ThrowsAsync<IOException>(() => f.Tick()); Assert.Equal(OutboxStatus.Pending, await f.ReadDb(db => db.Outbox.Select(x => x.Status).SingleAsync()));
        f.FailPublish = false; f.Clock.Advance(2);
        var claim = (await f.Store(s => s.ClaimDispatchAsync(default)))!;
        await f.Broker.PublishAsync(claim.Envelope, default); // Simulate death after publisher confirm, before DB mark.
        await f.RestartAsync(); f.Clock.Advance(10);
        await f.Tick(); await f.Tick();
        Assert.Equal(OutboxStatus.Published, await f.ReadDb(db => db.Outbox.Select(x => x.Status).SingleAsync()));
        Assert.Equal(1, f.Adapter.Calls); Assert.Equal(1, await f.ReadDb(db => db.Outcomes.CountAsync()));
    }
    [Fact]
    public async Task CrashAfterCommitBeforeAckRequeuesButDoesNotDuplicateOutput()
    {
        await using var f = await AnalysisFixture.CreateAsync(); await f.RequestAsync(); f.FailAck = true;
        await Assert.ThrowsAsync<IOException>(() => f.Tick()); Assert.Equal(1, await f.ReadDb(db => db.Outcomes.CountAsync()));
        await f.RestartAsync(); await f.Tick(); Assert.Equal(1, f.Adapter.Calls); Assert.Equal(1, await f.ReadDb(db => db.Outcomes.CountAsync()));
    }
    [Fact]
    public async Task RetryHasDurableNewOutboxBackoffAndFiniteAttempts()
    {
        await using var f = await AnalysisFixture.CreateAsync(); await f.RequestAsync();
        f.Adapter.Generate = (_, _) => throw new ModelException("ModelUnavailable", true);
        await f.Tick(); Assert.Equal(2, await f.ReadDb(db => db.Outbox.CountAsync()));
        await f.Tick(); Assert.Equal(1, f.Adapter.Calls); // Early polling must not discard the scheduled retry.
        f.Clock.Advance(2); await f.Tick(); f.Clock.Advance(3); await f.Tick();
        var run = await f.ReadDb(db => db.AnalysisRuns.SingleAsync()); Assert.Equal(AnalysisStatus.Failed, run.Status); Assert.Equal(3, run.AttemptCount);
        Assert.Equal(3, await f.ReadDb(db => db.Outbox.CountAsync())); Assert.Equal(0, await f.ReadDb(db => db.Outcomes.CountAsync()));
    }
    [Fact]
    public async Task ExpiredLeaseFencesOldCompletionAndRecoveryNeedsNoBrokerRedelivery()
    {
        await using var f = await AnalysisFixture.CreateAsync(); await f.RequestAsync();
        var dispatch = (await f.Store(s => s.ClaimDispatchAsync(default)))!;
        var claim = (await f.Store(s => s.ClaimRunAsync(dispatch.Envelope, default)))!;
        Assert.Null(await f.Store(s => s.ClaimRunAsync(dispatch.Envelope, default)));
        f.Clock.Advance(4); Assert.True(await f.Store(s => s.RenewAsync(claim, default)));
        f.Clock.Advance(7); await f.Store(s => s.RecoverAsync(default));
        await f.Store(s => s.CompleteAsync(claim, new("1", []), default)); Assert.Equal(AnalysisStatus.Queued, await f.ReadDb(db => db.AnalysisRuns.Select(x => x.Status).SingleAsync()));
        f.Clock.Advance(2); await f.Tick(); Assert.Equal(AnalysisStatus.Succeeded, await f.ReadDb(db => db.AnalysisRuns.Select(x => x.Status).SingleAsync()));
    }
    [Fact]
    public async Task ConcurrentRecoveryAndLateCompletionRespectWorkspaceBeforeRunLockOrder()
    {
        await using var f = await AnalysisFixture.CreateAsync(); await f.RequestAsync();
        var dispatch = (await f.Store(s => s.ClaimDispatchAsync(default)))!;
        var claim = (await f.Store(s => s.ClaimRunAsync(dispatch.Envelope, default)))!;
        f.Clock.Advance(10);
        using var blocker = f.Host.Services.CreateScope(); var db = blocker.ServiceProvider.GetRequiredService<TeamTraceDbContext>();
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT id FROM workspace WHERE id = {f.Workspace} FOR UPDATE");
        var completion = f.Store(s => s.CompleteAsync(claim, new("1", []), default));
        await WaitForLocks(1);
        var recovery = f.Store(s => s.RecoverAsync(default));
        await WaitForLocks(2);
        await tx.CommitAsync(); await Task.WhenAll(completion, recovery).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(AnalysisStatus.Queued, await f.ReadDb(d => d.AnalysisRuns.Select(x => x.Status).SingleAsync()));
        Assert.Equal(0, await f.ReadDb(d => d.Outcomes.CountAsync()));
        async Task WaitForLocks(int expected)
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while (await f.ReadDb(d => d.Database.SqlQueryRaw<int>("SELECT count(*)::int AS \"Value\" FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'").SingleAsync(deadline.Token)) < expected)
                await Task.Delay(20, deadline.Token);
        }
    }
    [Fact]
    public async Task HostedWorkerRestartRecoversInterruptedModelCall()
    {
        await using var f = await AnalysisFixture.CreateAsync(); await f.RequestAsync();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        f.Adapter.Generate = async (_, ct) => { entered.TrySetResult(); await Task.Delay(Timeout.Infinite, ct); return ""; };
        await f.Host.StartAsync(); await entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        await f.RestartAsync(); Assert.Equal(AnalysisStatus.Running, await f.ReadDb(db => db.AnalysisRuns.Select(x => x.Status).SingleAsync()));
        f.Clock.Advance(10); f.Adapter.Generate = null; await f.Host.StartAsync();
        // Recovery writes a backoff schedule; move test time forward until the restarted host completes.
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while (await f.ReadDb(db => db.AnalysisRuns.Select(x => x.Status).SingleAsync()) != AnalysisStatus.Succeeded)
        { deadline.Token.ThrowIfCancellationRequested(); f.Clock.Advance(2); await Task.Delay(50, deadline.Token); }
        await f.Host.StopAsync(); Assert.Equal(1, await f.ReadDb(db => db.Outcomes.CountAsync()));
    }
    [Fact]
    public async Task PoisonMessageIsQuarantinedAndValidWorkContinues()
    {
        await using var f = await AnalysisFixture.CreateAsync();
        await f.Broker.ReceiveAsync(default); // Declare topology.
        var factory = new ConnectionFactory { HostName = f.Settings["RabbitMq:Host"]!, Port = int.Parse(f.Settings["RabbitMq:Port"]!, System.Globalization.CultureInfo.InvariantCulture), UserName = "analysis", Password = "analysis-test-only" };
        await using var connection = await factory.CreateConnectionAsync(); await using var channel = await connection.CreateChannelAsync(new CreateChannelOptions(true, true));
        await channel.BasicPublishAsync(f.Settings["RabbitMq:Exchange"]!, "analysis.requested", "not JSON"u8.ToArray());
        await f.Tick(); BasicGetResult? poison = null;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (poison is null)
        {
            poison = await channel.BasicGetAsync(f.Settings["RabbitMq:DeadLetterQueue"]!, true, deadline.Token);
            if (poison is null) await Task.Delay(20, deadline.Token);
        }
        Assert.NotNull(poison);
        await f.RequestAsync(); await f.Tick(); Assert.Equal(1, await f.ReadDb(db => db.Outcomes.CountAsync()));
    }
    [Fact]
    public async Task PaginationAndCrossSourceEvidenceAreEnforced()
    {
        await using var f = await AnalysisFixture.CreateAsync(); await f.RequestAsync(); f.Clock.Advance(1); await f.RequestAsync();
        var first = await f.Store(s => s.ListAsync(f.User, f.Workspace, f.Meeting, null, null, 1, default)); Assert.NotNull(first.NextCursor);
        var second = await f.Store(s => s.ListAsync(f.User, f.Workspace, f.Meeting, null, first.NextCursor, 1, default)); Assert.Single(second.Items); Assert.NotEqual(first.Items[0].Id, second.Items[0].Id);
        await f.Tick();
        await f.Db(async db =>
        {
            var revision = await db.OutcomeRevisions.SingleAsync(); var segment = await db.Segments.SingleAsync();
            db.Evidence.Add(new OutcomeEvidence { WorkspaceId = Guid.NewGuid(), MeetingId = f.Meeting, TranscriptRevisionId = f.Source, OutcomeRevisionId = revision.Id, SegmentId = segment.Id, Purpose = EvidencePurpose.Owner });
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        });
    }
    [Fact]
    public async Task ApiEnforcesAuthenticationCsrfScopeAndConfigurationErrors()
    {
        await using var f = await AnalysisFixture.CreateAsync(); using var factory = new OidcApiFactory(f.Settings);
        using var client = factory.CreateBrowser(); var path = $"/api/workspaces/{f.Workspace}/meetings/{f.Meeting}/analysis-runs";
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(path)).StatusCode);
        using var login = await client.GetAsync("/api/auth/login/google"); using var callback = await client.GetAsync(factory.CreateCallback(login.Headers.Location!, "google")); Assert.Equal(HttpStatusCode.Redirect, callback.StatusCode);
        var user = (await client.GetFromJsonAsync<JsonElement>("/api/auth/me")).GetProperty("userId").GetGuid();
        await f.Db(async db => { db.Members.Add(new WorkspaceMember { WorkspaceId = f.Workspace, UserId = user, Role = MemberRole.Member }); await db.SaveChangesAsync(); });
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(path, f.Request())).StatusCode);
        var csrf = await client.GetFromJsonAsync<JsonElement>("/api/auth/csrf"); client.DefaultRequestHeaders.Add("X-CSRF-Token", csrf.GetProperty("token").GetString());
        // API host intentionally has no synthetic provider registered: missing adapter is explicit 503.
        using var unavailable = await client.PostAsJsonAsync(path, f.Request()); Assert.Equal(HttpStatusCode.ServiceUnavailable, unavailable.StatusCode);
        var problem = await unavailable.Content.ReadFromJsonAsync<JsonElement>(); Assert.Equal("ConfigurationUnavailable", problem.GetProperty("code").GetString()); Assert.True(problem.TryGetProperty("traceId", out _));
        Assert.Equal("no-store", unavailable.Headers.CacheControl!.ToString());
        Assert.Equal(0, await f.ReadDb(db => db.AnalysisRuns.CountAsync()));
        await f.Db(async db => { var member = await db.Members.SingleAsync(x => x.UserId == user); member.Role = MemberRole.Viewer; await db.SaveChangesAsync(); });
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(path, f.Request())).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/workspaces/{Guid.NewGuid()}/meetings/{f.Meeting}/analysis-runs")).StatusCode);
    }
    [Fact]
    public async Task WorkerReadsAllSegmentsBeyondHttpPageAndChecksBudgetBeforeAdapter()
    {
        await using var f = await AnalysisFixture.CreateAsync();
        var source = "WEBVTT\n\n" + string.Concat(Enumerable.Range(0, 201).Select(_ => "00:00.000 --> 00:01.000\nSynthetic cue\n\n"));
        await f.WithServices(sp => sp.GetRequiredService<IIntakeService>().ImportAsync(f.User, f.Workspace, f.Meeting, 2, source, "More segments", default));
        var revision = await f.ReadDb(db => db.Revisions.OrderByDescending(x => x.RevisionNo).Select(x => x.Id).FirstAsync());
        f.Adapter.Reference = f.Adapter.Reference with { MaxInputBytes = 100000, ContextWindow = 200000 };
        f.Adapter.Generate = (input, _) => { Assert.Equal(201, input.Segments.Count); return Task.FromResult("{\"schemaVersion\":\"1\",\"outcomes\":[]}"); };
        await f.RequestAsync(new(revision, 3, Guid.NewGuid().ToString())); await f.Tick(); Assert.Equal(1, f.Adapter.Calls);
        f.Adapter.Reference = f.Adapter.Reference with { MaxInputBytes = 10 };
        await f.RequestAsync(new(revision, 3, Guid.NewGuid().ToString())); await f.Tick(); Assert.Equal(1, f.Adapter.Calls);
        Assert.Equal(1, await f.ReadDb(db => db.AnalysisRuns.CountAsync(x => x.ErrorCode == "InputTooLargeForModel")));
    }
    [Fact]
    public async Task ModelTimeoutCommitsDurableRetryWithoutFalseSuccess()
    {
        await using var f = await AnalysisFixture.CreateAsync();
        f.Adapter.Reference = f.Adapter.Reference with { TimeoutSeconds = 1 };
        f.Adapter.Generate = async (_, ct) => { await Task.Delay(Timeout.Infinite, ct); return ""; };
        await f.RequestAsync(); await f.Tick();
        var run = await f.ReadDb(db => db.AnalysisRuns.SingleAsync()); Assert.Equal(AnalysisStatus.Queued, run.Status); Assert.Equal("ModelTimeout", run.ErrorCode);
        Assert.Equal(2, await f.ReadDb(db => db.Outbox.CountAsync())); Assert.Equal(0, await f.ReadDb(db => db.Outcomes.CountAsync()));
    }
    [Fact]
    public async Task ApiAcceptsAndPollsRunAndTerminalReplayWithInjectedReplacementAdapter()
    {
        await using var f = await AnalysisFixture.CreateAsync(); using var oidc = new OidcApiFactory(f.Settings);
        using var factory = oidc.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            // The API schedules work that the fixture worker claims using this same clock.
            services.AddSingleton<TimeProvider>(f.Clock);
            services.AddSingleton<IAnalysisModelAdapter>(f.Adapter);
        }));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri(OidcApiFactory.ApiOrigin), AllowAutoRedirect = false, HandleCookies = true });
        using var login = await client.GetAsync("/api/auth/login/google"); using var callback = await client.GetAsync(oidc.CreateCallback(login.Headers.Location!, "google")); Assert.Equal(HttpStatusCode.Redirect, callback.StatusCode);
        var user = (await client.GetFromJsonAsync<JsonElement>("/api/auth/me")).GetProperty("userId").GetGuid();
        await f.Db(async db => { db.Members.Add(new WorkspaceMember { WorkspaceId = f.Workspace, UserId = user, Role = MemberRole.Member }); await db.SaveChangesAsync(); });
        var csrf = await client.GetFromJsonAsync<JsonElement>("/api/auth/csrf"); client.DefaultRequestHeaders.Add("X-CSRF-Token", csrf.GetProperty("token").GetString());
        var path = $"/api/workspaces/{f.Workspace}/meetings/{f.Meeting}/analysis-runs"; var request = f.Request();
        using var accepted = await client.PostAsJsonAsync(path, request); Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode); Assert.NotNull(accepted.Headers.Location);
        using var replay = await client.PostAsJsonAsync(path, request); Assert.Equal(HttpStatusCode.Accepted, replay.StatusCode);
        await f.Tick();
        var completed = await client.GetFromJsonAsync<JsonElement>(accepted.Headers.Location); Assert.Equal("Succeeded", completed.GetProperty("status").GetString()); Assert.Equal(1, completed.GetProperty("taskCount").GetInt32());
        using var terminal = await client.PostAsJsonAsync(path, request); Assert.Equal(HttpStatusCode.OK, terminal.StatusCode);
        Assert.Equal(1, f.Adapter.Calls); Assert.Equal(1, await f.ReadDb(db => db.AnalysisRuns.CountAsync()));
    }
    [Fact]
    public async Task DatabaseFailureRollsBackRequestAndEntireCompletionThenRecoverySucceeds()
    {
        await using var f = await AnalysisFixture.CreateAsync();
        await f.Db(db => db.Database.ExecuteSqlRawAsync("ALTER TABLE activity_event ADD CONSTRAINT test_fault CHECK (action <> 'AnalysisRequested')"));
        await Assert.ThrowsAsync<DbUpdateException>(() => f.RequestAsync());
        Assert.Equal(0, await f.ReadDb(db => db.AnalysisRuns.CountAsync())); Assert.Equal(0, await f.ReadDb(db => db.Outbox.CountAsync()));
        await f.Db(db => db.Database.ExecuteSqlRawAsync("ALTER TABLE activity_event DROP CONSTRAINT test_fault"));
        await f.RequestAsync();
        await f.Db(db => db.Database.ExecuteSqlRawAsync("ALTER TABLE activity_event ADD CONSTRAINT test_fault CHECK (action <> 'AnalysisSucceeded')"));
        await Assert.ThrowsAsync<DbUpdateException>(() => f.Tick());
        Assert.Equal(0, await f.ReadDb(db => db.Outcomes.CountAsync())); Assert.Equal(0, await f.ReadDb(db => db.OutcomeRevisions.CountAsync())); Assert.Equal(0, await f.ReadDb(db => db.Evidence.CountAsync()));
        Assert.Equal(AnalysisStatus.Running, await f.ReadDb(db => db.AnalysisRuns.Select(x => x.Status).SingleAsync()));
        await f.Db(db => db.Database.ExecuteSqlRawAsync("ALTER TABLE activity_event DROP CONSTRAINT test_fault"));
        f.Clock.Advance(10); await f.Store(s => s.RecoverAsync(default)); f.Clock.Advance(2); await f.Tick();
        Assert.Equal(1, await f.ReadDb(db => db.Outcomes.CountAsync()));
    }
    [Fact]
    public async Task MigrationUpgradesPopulatedIntakeWithoutChangingIdentityOrHistory()
    {
        await using var f = await AnalysisFixture.CreateAsync(false);
        var user = Guid.NewGuid(); var workspace = Guid.NewGuid(); var member = Guid.NewGuid(); var meeting = Guid.NewGuid(); var revision = Guid.NewGuid(); var segment = Guid.NewGuid(); var identity = Guid.NewGuid(); var activity = Guid.NewGuid();
        await f.Db(async db =>
        {
            await db.GetService<IMigrator>().MigrateAsync("20261103034125_HardenIntakeVersions");
            await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO app_user(id, created_at) VALUES ({user}, now())");
            await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO external_identity(id,user_id,provider,issuer,subject) VALUES ({identity},{user},'google','https://example.test','unchanged')");
            await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO workspace(id,name,created_by_user_id,created_at,version) VALUES ({workspace},'Before analysis',{user},now(),1)");
            await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO workspace_member(id,workspace_id,user_id,role,status,joined_at,version) VALUES ({member},{workspace},{user},'Owner','Active',now(),1)");
            await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO meeting(id,workspace_id,title,time_zone,created_by_user_id,created_at,version) VALUES ({meeting},{workspace},'M','UTC',{user},now(),2)");
            await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO transcript_revision(id,workspace_id,meeting_id,revision_no,format,raw_source,source_sha256,created_by_user_id,created_at) VALUES ({revision},{workspace},{meeting},1,'Vtt','original','hash',{user},now())");
            await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO transcript_segment(id,workspace_id,meeting_id,transcript_revision_id,sequence_no,start_ms,end_ms,content) VALUES ({segment},{workspace},{meeting},{revision},1,0,1000,'original')");
            await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO activity_event(id,workspace_id,meeting_id,actor_user_id,action,transcript_revision_id,occurred_at) VALUES ({activity},{workspace},{meeting},{user},'TranscriptImported',{revision},now())");
            await db.Database.MigrateAsync(); await db.Database.MigrateAsync();
            Assert.Equal(identity, (await db.Identities.SingleAsync()).Id); Assert.Equal(user, (await db.Identities.SingleAsync()).UserId);
            Assert.Equal("original", (await db.Revisions.SingleAsync()).RawSource); Assert.Equal(segment, (await db.Segments.SingleAsync()).Id);
            var history = await db.Activities.SingleAsync(); Assert.Equal("Human", history.ActorKind); Assert.Equal(user, history.ActorUserId); Assert.Null(history.ActorRole);
            Assert.Equal(member, (await db.Members.SingleAsync()).Id); Assert.Equal(0, await db.AnalysisRuns.CountAsync());
        });
    }
}
