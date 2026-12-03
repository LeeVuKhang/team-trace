using System.Text.Json;
using TeamTrace.Application.Analysis;

namespace TeamTrace.Application.Tests;

public sealed class LongTranscriptAnalysisTests
{
    [Fact]
    public async Task LateRevocationAndReplacementKeepOnlyTheNewOutcomeAndItsEvidence()
    {
        var segments = Enumerable.Range(1, 8).Select(i => new AnalysisSegment(
            Guid.NewGuid(), i, "speaker", i * 1000, (i + 1) * 1000, new string('a', 4000))).ToArray();
        var input = new AnalysisInput(null, "Asia/Ho_Chi_Minh", segments);
        var model = new ModelReference("test", "fixed", "digest", 6100, 8000, 7200, 5,
            AnalysisContract.StructuredPromptVersion, MaxOutputTokens: 256, LongTranscriptVersion: LongTranscriptAnalysis.LegacyVersion);
        var reconciliations = 0;
        var chunks = 0;
        var result = await LongTranscriptAnalysis.RunAsync(model, input, Generate,
            (total, _) => { chunks = total; return Task.CompletedTask; },
            (_, _, _, _) => Task.FromResult<CheckpointHit?>(null),
            (_, _, _, _, _) => Task.CompletedTask,
            (_, _, _) => { },
            default);

        Assert.Equal(8, chunks);
        Assert.Equal(2, reconciliations);
        var outcome = Assert.Single(result.Outcomes);
        Assert.Equal("Replacement", outcome.Title);
        Assert.Equal("Mai", outcome.ProposedOwnerText);
        Assert.Equal("thứ Sáu", outcome.ProposedDueText);
        Assert.Equal(segments[6].Id, Assert.Single(outcome.Evidence.ContentSegmentIds));
        Assert.Equal(segments[7].Id, Assert.Single(outcome.Evidence.OwnerSegmentIds));
        Assert.Equal(segments[7].Id, Assert.Single(outcome.Evidence.DueDateSegmentIds));

        Task<string> Generate(string stage, string prompt, string payload, IReadOnlyCollection<string> ids, CancellationToken ct)
        {
            if (stage == "extract")
            {
                var id = Assert.Single(ids);
                return Task.FromResult("{\"schemaVersion\":\"1\",\"outcomes\":[" + Item("Summary", id, id, null, null, [], []) + "]}");
            }
            using var request = JsonDocument.Parse(payload);
            var prior = request.RootElement.GetProperty("priorDrafts");
            if (++reconciliations == 1)
            {
                Assert.Equal(0, prior.GetArrayLength());
                return Task.FromResult("{\"schemaVersion\":\"1\",\"changes\":[{\"draftId\":null,\"sourceSegmentIds\":[\"s1\"],\"outcome\":" +
                    Item("Task", "Revoked task", "s1", "Lan", null, ["s1"], []) + "}]}");
            }

            Assert.Equal("d1", prior[0].GetProperty("draftId").GetString());
            return Task.FromResult("{\"schemaVersion\":\"1\",\"changes\":[{\"draftId\":\"d1\",\"sourceSegmentIds\":[\"s7\"],\"outcome\":null},{\"draftId\":null,\"sourceSegmentIds\":[\"s7\"],\"outcome\":" +
                Item("Task", "Replacement", "s7", "Mai", "thứ Sáu", ["s8"], ["s8"]) + "}]}");
        }

        static string Item(string kind, string title, string id, string? owner, string? due, string[] ownerEvidence, string[] dueEvidence) =>
            JsonSerializer.Serialize(new
            {
                kind,
                title,
                body = title,
                proposedOwnerText = owner,
                proposedDueText = due,
                evidence = new { contentSegmentIds = new[] { id }, ownerSegmentIds = ownerEvidence, dueDateSegmentIds = dueEvidence }
            });
    }
}
