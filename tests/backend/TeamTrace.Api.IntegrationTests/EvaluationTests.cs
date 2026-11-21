using System.Text.Json;
using TeamTrace.Application.Analysis;
using TeamTrace.Domain.Outcomes;
using TeamTrace.Evaluation;

namespace TeamTrace.Api.IntegrationTests;

public sealed class EvaluationTests
{
    private static readonly string Root = Path.Combine(AppContext.BaseDirectory, "EvaluationFixtures");
    private static readonly ModelReference Model = new("synthetic", "grader-test-only", "fixture", 16000, 8000, 32768, 90);
    private static EvaluationRun Run(Manifest manifest, params Capture[] captures) => new("1", "test-only", DateTimeOffset.UtcNow,
        ".NET test", "synthetic", EvaluationData.Hash(AnalysisContract.SystemPrompt),
        EvaluationData.Hash(File.ReadAllText(Path.Combine(Root, "manifest.json"))), Model, captures);
    private static Capture Capture(EvaluationCase item, string? output, string? error = null) => new(item.Id,
        EvaluationData.Hash(File.ReadAllText(Path.Combine(Root, item.File))),
        EvaluationData.Hash(AnalysisContract.SerializeInput(EvaluationData.Input(Root, item))), 1, error, output);

    [Fact]
    public void SyntheticFixturesHaveScopedLabelsDisjointSplitsAndExplicitBudgetFailure()
    {
        var manifest = EvaluationData.Load(Root);
        Assert.Equal(9, manifest.Cases.Length);
        Assert.Single(manifest.Cases.Where(x => x.Split == "tuning"));
        foreach (var item in manifest.Cases)
        {
            var input = EvaluationData.Input(Root, item);
            if (item.ExpectedInputError is not null)
            {
                Assert.Equal(201, input.Segments.Count);
                Assert.Equal(item.ExpectedInputError, Assert.Throws<ModelException>(() => AnalysisContract.CheckInput(Model, input)).Code);
            }
            else AnalysisContract.CheckInput(Model, input);
        }
        var candidate = EvaluationData.Input(Root, manifest.Cases[0]);
        var bytes = System.Text.Encoding.UTF8.GetByteCount(AnalysisContract.SerializeInput(candidate)) + System.Text.Encoding.UTF8.GetByteCount(AnalysisContract.SystemPrompt);
        AnalysisContract.CheckInput(Model with { MaxInputBytes = bytes }, candidate);
        Assert.Equal("InputTooLargeForModel", Assert.Throws<ModelException>(() => AnalysisContract.CheckInput(Model with { MaxInputBytes = bytes - 1 }, candidate)).Code);
    }

    [Fact]
    public void PendingHumanReviewCannotBecomePerfectExtractionScore()
    {
        var manifest = EvaluationData.Load(Root);
        var item = manifest.Cases.Single(x => x.Id == "no-actions");
        var score = EvaluationData.Score(Root, manifest, Run(manifest, Capture(item, "{\"schemaVersion\":\"1\",\"outcomes\":[]}")), new("", "pending", []));
        Assert.Equal(1, score.ValidOutputs); Assert.Equal(1, score.PendingHumanCases);
        Assert.Null(score.Tasks.Precision); Assert.Null(score.Tasks.Recall);
        Assert.Throws<InvalidDataException>(() => EvaluationData.Score(Root, manifest, Run(manifest, Capture(item, "{\"schemaVersion\":\"1\",\"outcomes\":[]}")),
            new("", "pending", [new(item.Id, [], null, null, null, null, "")])));
    }

    [Fact]
    public void GraderCountsHallucinationsMissesUnknownsAndRejectsDuplicateMatches()
    {
        var manifest = EvaluationData.Load(Root);
        var item = manifest.Cases.Single(x => x.Id == "clear-commitment");
        var segment = EvaluationData.Input(Root, item).Segments[0].Id;
        var output = JsonSerializer.Serialize(new ModelOutput("1", [
            new(OutcomeKind.Task, "Spec", "Check spec", null, null, new([segment], [], [])),
            new(OutcomeKind.Task, "Invented", "No support", "Someone", null, new([segment], [], []))]), AnalysisContract.Json);
        var human = new CaseReview(item.Id, [new(0, "spec")], 1, 1, 2, 30, "Synthetic grader assertion only");
        var run = Run(manifest, Capture(item, output));
        var score = EvaluationData.Score(Root, manifest, run, new("test-only", "human-reviewed", [human]));
        Assert.Equal(new ExtractionCounts(1, 1, 0), score.Tasks);
        Assert.Equal(new ExtractionCounts(0, 0, 1), score.Decisions);
        Assert.Equal(1, score.UnknownOwner); Assert.Equal(0, score.CorrectOwner);
        Assert.Equal(1, score.UnknownDue); Assert.Equal(0, score.CorrectDue);
        Assert.Throws<InvalidDataException>(() => EvaluationData.Score(Root, manifest, run,
            new("test-only", "human-reviewed", [human with { Matches = [new(0, "spec"), new(1, "spec")] }])));
    }

    [Fact]
    public void InvalidEvidenceIsNotValidOutputAndInputRejectionsStaySeparate()
    {
        var manifest = EvaluationData.Load(Root);
        var item = manifest.Cases.Single(x => x.Id == "ambiguous-owner");
        var tooLarge = manifest.Cases.Single(x => x.ExpectedInputError is not null);
        var output = JsonSerializer.Serialize(new ModelOutput("1", [new(OutcomeKind.Task, "Task", "Body", null, null, new([Guid.NewGuid()], [], []))]), AnalysisContract.Json);
        var run = Run(manifest, Capture(item, output), Capture(tooLarge, null, "InputTooLargeForModel"));
        var score = EvaluationData.Score(Root, manifest, run, new("test-only", "human-reviewed", [new(item.Id, [], null, null, null, null, "Invalid output counts as missed extraction")]));
        Assert.Equal(0, score.ValidOutputs); Assert.Equal(1, score.InvalidOutputs);
        Assert.Equal(1, score.ExpectedInputRejections); Assert.Equal(1, score.Tasks.FalseNegative);
        Assert.Throws<InvalidDataException>(() => EvaluationData.Score(Root, manifest, run with { Cases = [run.Cases[0] with { SourceSha256 = "changed" }] }, new("", "pending", [])));
    }
}
