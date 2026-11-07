namespace TeamTrace.Domain.Analysis;

public enum OutboxStatus { Pending, Processing, Published }
public sealed class OutboxMessage
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid WorkspaceId { get; init; }
    public Guid? AnalysisRunId { get; init; }
    public Guid? TaskHandoffId { get; init; }
    public string MessageType { get; init; } = "AnalysisRequested";
    public int SchemaVersion { get; init; } = 1;
    public OutboxStatus Status { get; set; }
    public DateTimeOffset AvailableAt { get; set; }
    public int AttemptCount { get; set; }
    public Guid? LeaseToken { get; set; }
    public DateTimeOffset? LeaseUntil { get; set; }
    public DateTimeOffset? PublishedAt { get; set; }
    public string? ErrorCode { get; set; }
    public int Version { get; set; } = 1;
}
