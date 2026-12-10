using System.Text.Json;
using TeamTrace.Application.Analysis;
using TeamTrace.Domain.Outcomes;

namespace TeamTrace.Application.Tests;

public sealed class SelectiveAnalysisTests
{
    [Fact]
    public async Task MergesExactDuplicatesAndUsesModelOnlyForAnExplicitCancellationAndSummary()
    {
        var segments = Enumerable.Range(1, 6).Select(i => new AnalysisSegment(
            Guid.NewGuid(), i, "Speaker", i * 1000, (i + 1) * 1000, new string('a', 1300))).ToArray();
        var input = new AnalysisInput(null, "UTC", segments);
        var model = new ModelReference("test", "fixed", "digest", 3250, 8000, 8192, 5,
            AnalysisContract.StructuredPromptVersion, MaxOutputTokens: 2048, LongTranscriptVersion: LongTranscriptAnalysis.SelectiveVersion);
        var calls = new List<string>();
        var result = await LongTranscriptAnalysis.RunAsync(model, input, Generate,
            (_, _) => Task.CompletedTask, (_, _, _, _) => Task.FromResult<CheckpointHit?>(null),
            (_, _, _, _, _) => Task.CompletedTask, (_, _, _) => { }, default);

        Assert.Equal(6, calls.Count(stage => stage == "extract"));
        Assert.Equal(1, calls.Count(stage => stage == "reconcile"));
        Assert.Equal(1, calls.Count(stage => stage == "summarize"));
        Assert.DoesNotContain(result.Outcomes, item => item.Title == "Prepare slides");
        Assert.Contains(result.Outcomes, item => item.Kind == OutcomeKind.Decision && item.Title == "Use March dates");
        Assert.Contains(result.Outcomes, item => item.Kind == OutcomeKind.Task && item.Title == "Send minutes");
        Assert.Single(result.Outcomes.Where(item => item.Kind == OutcomeKind.Summary));

        Task<string> Generate(string stage, string prompt, string payload, IReadOnlyCollection<string> ids, CancellationToken ct)
        {
            calls.Add(stage);
            using var doc = JsonDocument.Parse(payload);
            if (stage == "extract")
            {
                var id = Assert.Single(ids);
                Assert.Equal(id, doc.RootElement.GetProperty("segments")[0][0].GetString());
                return Task.FromResult(id switch
                {
                    "s1" => Map(Outcome("Task", "Prepare slides", "Prepare the slides.", id)),
                    "s2" => Map(Outcome("Task", " prepare  slides ", "Prepare the slides.", id, "Lan")),
                    "s3" => Map(Outcome("Decision", "Use March dates", "The meeting agreed to use March dates.", id)),
                    "s5" => """{"schemaVersion":"1","outcomes":[],"changes":[""" + Outcome("Summary", "Cancel slides", "The slides are canceled.", id) + "]}",
                    "s6" => Map(Outcome("Task", "Send minutes", "Send the minutes.", id)),
                    _ => Map(Outcome("Summary", "Budget unchanged", "The budget is unchanged.", id))
                });
            }
            if (stage == "reconcile")
            {
                var prior = doc.RootElement.GetProperty("priorDrafts").EnumerateArray()
                    .Single(x => x.GetProperty("draftId").GetString() == "d1").GetProperty("outcome");
                Assert.Equal("Lan", prior.GetProperty("proposedOwnerText").GetString());
                Assert.Equal(2, prior.GetProperty("evidence").GetProperty("contentSegmentIds").GetArrayLength());
                return Task.FromResult("""{"schemaVersion":"1","changes":[{"draftId":"d1","sourceSegmentIds":["s5"],"outcome":null}]}""");
            }
            Assert.DoesNotContain("Prepare slides", payload, StringComparison.OrdinalIgnoreCase);
            return Task.FromResult("""{"schemaVersion":"1","outcomes":[""" +
                Outcome("Summary", "Meeting summary", "The meeting agreed on the dates.", "s3") + "]}");
        }
    }

    private static string Map(string outcome) => """{"schemaVersion":"1","outcomes":[""" + outcome + """],"changes":[]}""";

    internal static string Outcome(string kind, string title, string body, string id, string? owner = null) =>
        JsonSerializer.Serialize(new
        {
            kind,
            title,
            body,
            proposedOwnerText = owner,
            proposedDueText = (string?)null,
            evidence = new
            {
                contentSegmentIds = new[] { id },
                ownerSegmentIds = owner is null ? Array.Empty<string>() : new[] { id },
                dueDateSegmentIds = Array.Empty<string>()
            }
        });
}
