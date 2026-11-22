using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TeamTrace.Application.Analysis;
using TeamTrace.Application.Intake;
using TeamTrace.Domain.Outcomes;

namespace TeamTrace.Evaluation;

public sealed record ExpectedOutcome(string Id, string Kind, string Meaning, string? Owner, string? Due, int[] ContentSegments);
public sealed record EvaluationCase(string Id, string File, string Split, DateTimeOffset? HeldAt, string TimeZone,
    string[] Tags, string? ExpectedInputError, ExpectedOutcome[] Expected);
public sealed record Manifest(string Version, string Rights, string AnnotationStatus, EvaluationCase[] Cases);
public sealed record Capture(string CaseId, string SourceSha256, string InputSha256, double ElapsedMilliseconds,
    string? ErrorCode, string? OutputJson);
public sealed record EvaluationRun(string Version, string Commit, DateTimeOffset StartedAt, string Runtime,
    string Hardware, string PromptSha256, string ManifestSha256, ModelReference Model, Capture[] Cases);
public sealed record Match(int Prediction, string ExpectedId);
public sealed record CaseReview(string CaseId, Match[] Matches, int? SummaryFaithfulness, int? SummaryCoverage,
    int? EditCount, double? ReviewSeconds, string Notes);
public sealed record HumanReview(string Reviewer, string AnnotationStatus, CaseReview[] Cases);
public sealed record ExtractionCounts(int TruePositive, int FalsePositive, int FalseNegative)
{
    public double? Precision => TruePositive + FalsePositive == 0 ? null : (double)TruePositive / (TruePositive + FalsePositive);
    public double? Recall => TruePositive + FalseNegative == 0 ? null : (double)TruePositive / (TruePositive + FalseNegative);
}
public sealed record EvaluationScore(int CapturedCases, int ValidOutputs, int InvalidOutputs, int ExpectedInputRejections,
    int UnexpectedInputResults, int HumanReviewedCases, int PendingHumanCases, ExtractionCounts Tasks,
    ExtractionCounts Decisions, int MatchedTasks, int CorrectOwner, int UnknownOwner, int CorrectDue, int UnknownDue,
    CaseReview[] HumanObservations);

public static class EvaluationData
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    public static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
    public static T Read<T>(string path) => JsonSerializer.Deserialize<T>(File.ReadAllText(path), Json) ?? throw new InvalidDataException("Empty JSON.");
    public static Manifest Load(string root)
    {
        var manifest = Read<Manifest>(Path.Combine(root, "manifest.json"));
        if (manifest.Version != "1" || manifest.AnnotationStatus != "draft-needs-human-review" || manifest.Cases.Length == 0
            || manifest.Cases.Select(x => x.Id).Distinct().Count() != manifest.Cases.Length)
            throw new InvalidDataException("Invalid manifest/version/annotation provenance.");
        var sources = new HashSet<string>();
        foreach (var item in manifest.Cases)
        {
            if (string.IsNullOrWhiteSpace(item.Id) || item.Split is not ("tuning" or "evaluation") || Path.GetFileName(item.File) != item.File
                || !sources.Add(Hash(File.ReadAllText(Path.Combine(root, item.File)))))
                throw new InvalidDataException("Invalid case or duplicate source across splits.");
            var input = Input(root, item);
            if (item.Expected.Select(x => x.Id).Distinct().Count() != item.Expected.Length) throw new InvalidDataException("Duplicate expected ID.");
            foreach (var expected in item.Expected)
            {
                if (expected.Kind is not ("Task" or "Decision") || string.IsNullOrWhiteSpace(expected.Meaning)
                    || expected.ContentSegments.Length == 0 || expected.ContentSegments.Any(n => !input.Segments.Any(s => s.SequenceNo == n))
                    || (expected.Kind != "Task" && (expected.Owner is not null || expected.Due is not null)))
                    throw new InvalidDataException("Invalid expected annotation/evidence.");
            }
        }
        return manifest;
    }
    public static AnalysisInput Input(string root, EvaluationCase item)
    {
        var cues = VttParser.Parse(File.ReadAllText(Path.Combine(root, item.File)));
        return new(item.HeldAt, item.TimeZone, cues.Select(c => new AnalysisSegment(
            new Guid(SHA256.HashData(Encoding.UTF8.GetBytes($"teamtrace-eval-v1/{item.Id}/{c.SequenceNo}"))[..16]),
            c.SequenceNo, c.SpeakerLabel, c.StartMs, c.EndMs, c.Content)).ToArray());
    }
    public static EvaluationScore Score(string root, Manifest manifest, EvaluationRun run, HumanReview review)
    {
        if (run.Version != "1" || run.ManifestSha256 != Hash(File.ReadAllText(Path.Combine(root, "manifest.json")))
            || run.PromptSha256 != Hash(AnalysisContract.GetSystemPrompt(run.Model.PromptVersion))) throw new InvalidDataException("Run version/provenance differs.");
        if (run.Cases.Select(x => x.CaseId).Distinct().Count() != run.Cases.Length
            || review.Cases.Select(x => x.CaseId).Distinct().Count() != review.Cases.Length
            || review.Cases.Any(x => !run.Cases.Any(c => c.CaseId == x.CaseId))) throw new InvalidDataException("Duplicate or unknown review case.");
        if (review.Cases.Length > 0 && (string.IsNullOrWhiteSpace(review.Reviewer) || review.AnnotationStatus != "human-reviewed"))
            throw new InvalidDataException("Human adjudication and label review must be attributed.");
        int valid = 0, invalid = 0, rejected = 0, unexpected = 0, reviewed = 0, pending = 0;
        int taskTp = 0, taskFp = 0, taskFn = 0, decisionTp = 0, decisionFp = 0, decisionFn = 0;
        int matchedTasks = 0, owner = 0, ownerUnknown = 0, due = 0, dueUnknown = 0;
        foreach (var capture in run.Cases)
        {
            var item = manifest.Cases.SingleOrDefault(x => x.Id == capture.CaseId) ?? throw new InvalidDataException("Unknown case.");
            var input = Input(root, item);
            if (capture.SourceSha256 != Hash(File.ReadAllText(Path.Combine(root, item.File)))
                || capture.InputSha256 != Hash(AnalysisContract.SerializeInput(input, run.Model.PromptVersion))) throw new InvalidDataException("Source/input mismatch.");
            if (item.ExpectedInputError is not null)
            {
                if (capture.ErrorCode == item.ExpectedInputError && capture.OutputJson is null) rejected++; else unexpected++;
                continue;
            }
            ModelOutput? output = null;
            if (capture.ErrorCode is null && capture.OutputJson is not null)
            {
                try { output = AnalysisContract.Validate(capture.OutputJson, run.Model, input); }
                catch (ModelException) { }
            }
            if (output is null) invalid++; else valid++;
            var human = review.Cases.SingleOrDefault(x => x.CaseId == item.Id);
            if (human is null) { pending++; continue; }
            if (human.Matches is null || human.Matches.Select(x => x.Prediction).Distinct().Count() != human.Matches.Length
                || human.Matches.Select(x => x.ExpectedId).Distinct().Count() != human.Matches.Length
                || human.SummaryFaithfulness is < 0 or > 2 || human.SummaryCoverage is < 0 or > 2
                || human.EditCount < 0 || human.ReviewSeconds < 0 || !double.IsFinite(human.ReviewSeconds ?? 0))
                throw new InvalidDataException("Invalid or duplicate human matching/observations.");
            var predictions = output?.Outcomes ?? [];
            foreach (var match in human.Matches)
            {
                if (match.Prediction < 0 || match.Prediction >= predictions.Length) throw new InvalidDataException("Prediction out of range.");
                var expected = item.Expected.SingleOrDefault(x => x.Id == match.ExpectedId) ?? throw new InvalidDataException("Expected ID missing.");
                var prediction = predictions[match.Prediction];
                if (prediction.Kind.ToString() != expected.Kind) throw new InvalidDataException("Cannot match different kinds.");
                if (prediction.Kind == OutcomeKind.Task)
                {
                    matchedTasks++;
                    if (EqualRaw(prediction.ProposedOwnerText, expected.Owner)) owner++;
                    if (string.IsNullOrWhiteSpace(prediction.ProposedOwnerText)) ownerUnknown++;
                    if (EqualRaw(prediction.ProposedDueText, expected.Due)) due++;
                    if (string.IsNullOrWhiteSpace(prediction.ProposedDueText)) dueUnknown++;
                }
            }
            var taskMatches = human.Matches.Count(m => predictions[m.Prediction].Kind == OutcomeKind.Task);
            var decisionMatches = human.Matches.Count(m => predictions[m.Prediction].Kind == OutcomeKind.Decision);
            taskTp += taskMatches; taskFp += predictions.Count(x => x.Kind == OutcomeKind.Task) - taskMatches;
            taskFn += item.Expected.Count(x => x.Kind == "Task") - taskMatches;
            decisionTp += decisionMatches; decisionFp += predictions.Count(x => x.Kind == OutcomeKind.Decision) - decisionMatches;
            decisionFn += item.Expected.Count(x => x.Kind == "Decision") - decisionMatches;
            reviewed++;
        }
        return new(run.Cases.Length, valid, invalid, rejected, unexpected, reviewed, pending,
            new(taskTp, taskFp, taskFn), new(decisionTp, decisionFp, decisionFn), matchedTasks,
            owner, ownerUnknown, due, dueUnknown, review.Cases);
    }
    private static bool EqualRaw(string? actual, string? expected) => string.Equals(
        string.IsNullOrWhiteSpace(actual) ? null : actual.Trim().Normalize(),
        string.IsNullOrWhiteSpace(expected) ? null : expected.Trim().Normalize(), StringComparison.Ordinal);
}
