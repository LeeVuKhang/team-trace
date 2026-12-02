using System.Text.Json.Serialization;
using TeamTrace.Domain.Analysis;
using TeamTrace.Domain.Outcomes;

namespace TeamTrace.Application.Analysis;

public sealed class AnalysisException(int status, string code) : Exception(code)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
}
public sealed class ModelException(string code, bool transient = false, string? diagnostic = null) : Exception(code)
{
    public string Code { get; } = code;
    public bool Transient { get; } = transient;
    public string? Diagnostic { get; } = diagnostic;
}
// Captured once per run. Configuration changes only affect new requests.
public sealed record ModelReference(string Provider, string Model, string? Digest, int MaxInputBytes,
    int MaxResponseBytes, int ContextWindow, int TimeoutSeconds, string PromptVersion = "1", string SchemaVersion = "1", int? MaxOutputTokens = null, int? LongTranscriptVersion = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? MapParallelism = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Think = null);
public sealed record AnalysisSegment(Guid Id, int SequenceNo, string? SpeakerLabel, long StartMs, long EndMs, string Content);
public sealed record AnalysisInput(DateTimeOffset? HeldAt, string TimeZone, IReadOnlyList<AnalysisSegment> Segments);
public sealed record ProposedEvidence(Guid[] ContentSegmentIds, Guid[] OwnerSegmentIds, Guid[] DueDateSegmentIds);
public sealed record ProposedOutcome(OutcomeKind Kind, string Title, string Body, string? ProposedOwnerText, string? ProposedDueText, ProposedEvidence Evidence);
public sealed record ModelOutput(string SchemaVersion, ProposedOutcome[] Outcomes);
public sealed record RequestAnalysis(Guid TranscriptRevisionId, int ExpectedMeetingVersion, string RequestKey);
public sealed record RunView(Guid Id, Guid TranscriptRevisionId, string Status, int Version, bool IsOutdated,
    DateTimeOffset RequestedAt, DateTimeOffset? CompletedAt, int AttemptCount, DateTimeOffset NextAttemptAt,
    int? SummaryCount, int? TaskCount, int? DecisionCount, string? ErrorCode, ModelReference Model, RunProgress? Progress = null);
public sealed record RunProgress(int CompletedChunks, int TotalChunks, IReadOnlyList<AnalysisPreviewItem> UnreconciledPreview);
public sealed record AnalysisPreviewItem(string Kind, string Title, string Body);
public sealed record CheckpointHit(string Output, bool CurrentRun);
public sealed record RunPage(IReadOnlyList<RunView> Items, string? NextCursor);
public sealed record RequestResult(RunView Run, bool Created);
public sealed record AnalysisEnvelope(Guid MessageId, string Type, int SchemaVersion, Guid WorkspaceId, Guid RunId, Guid SourceId);
public sealed record DispatchClaim(AnalysisEnvelope Envelope, Guid Token);
public sealed record RunClaim(Guid RunId, Guid Token, ModelReference Model, int Attempt = 0, double QueueWaitMs = 0, double RunAgeMs = 0);
public sealed record BrokerDelivery(ulong Tag, byte[] Body);

// A replacement adapter registers a unique Provider; no provider SDK crosses this port.
public interface IAnalysisModelAdapter
{
    string Provider { get; }
    Task<ModelReference> ResolveAsync(CancellationToken ct);
    Task<string> AnalyzeAsync(ModelReference model, AnalysisInput input, CancellationToken ct);
}
public interface ILongTranscriptAdapter : IAnalysisModelAdapter
{
    Task<string> GenerateAsync(ModelReference model, string stage, string prompt, string payload, IReadOnlyCollection<string> evidenceIds, CancellationToken ct);
}

public interface IAnalysisModels
{
    Task<ModelReference> ResolveAsync(CancellationToken ct);
    IAnalysisModelAdapter GetAdapter(string provider);
}
public interface IAnalysisService
{
    Task<RequestResult> RequestAsync(Guid user, Guid workspace, Guid meeting, RequestAnalysis request, CancellationToken ct);
    Task<RunView> GetAsync(Guid user, Guid workspace, Guid meeting, Guid run, CancellationToken ct);
    Task<RunPage> ListAsync(Guid user, Guid workspace, Guid meeting, Guid? source, string? cursor, int limit, CancellationToken ct);
}
public interface IAnalysisStore
{
    Task<RunView> GetAsync(Guid user, Guid workspace, Guid meeting, Guid run, CancellationToken ct);
    Task<RunPage> ListAsync(Guid user, Guid workspace, Guid meeting, Guid? source, string? cursor, int limit, CancellationToken ct);
    Task<RequestResult> RequestConfiguredAsync(Guid user, Guid workspace, Guid meeting, RequestAnalysis request, Func<CancellationToken, Task<ModelReference>> resolve, CancellationToken ct);
    Task<DispatchClaim?> ClaimDispatchAsync(CancellationToken ct);
    Task FinishDispatchAsync(DispatchClaim claim, bool published, CancellationToken ct);
    Task<RunClaim?> ClaimRunAsync(AnalysisEnvelope envelope, CancellationToken ct);
    Task<AnalysisInput> LoadInputAsync(RunClaim claim, CancellationToken ct);
    Task PlanChunksAsync(RunClaim claim, int total, CancellationToken ct);
    Task<CheckpointHit?> ReadCheckpointAsync(RunClaim claim, string stage, int number, string inputHash, CancellationToken ct);
    Task SaveCheckpointAsync(RunClaim claim, string stage, int number, string inputHash, string output, CancellationToken ct);
    Task<bool> RenewAsync(RunClaim claim, CancellationToken ct);
    Task CompleteAsync(RunClaim claim, ModelOutput output, CancellationToken ct);
    Task FailAsync(RunClaim claim, string code, bool transient, CancellationToken ct);
    Task RecoverAsync(CancellationToken ct);
}
public interface IAnalysisBroker
{
    Task PublishAsync(AnalysisEnvelope envelope, CancellationToken ct);
    Task<BrokerDelivery?> ReceiveAsync(CancellationToken ct);
    Task SettleAsync(ulong tag, bool quarantine, CancellationToken ct);
}
public sealed class AnalysisService(IAnalysisStore store, IAnalysisModels models) : IAnalysisService
{
    public Task<RequestResult> RequestAsync(Guid user, Guid workspace, Guid meeting, RequestAnalysis request, CancellationToken ct) => store.RequestConfiguredAsync(user, workspace, meeting, request, models.ResolveAsync, ct);
    public Task<RunView> GetAsync(Guid user, Guid workspace, Guid meeting, Guid run, CancellationToken ct) => store.GetAsync(user, workspace, meeting, run, ct);
    public Task<RunPage> ListAsync(Guid user, Guid workspace, Guid meeting, Guid? source, string? cursor, int limit, CancellationToken ct) => store.ListAsync(user, workspace, meeting, source, cursor, limit, ct);
}
