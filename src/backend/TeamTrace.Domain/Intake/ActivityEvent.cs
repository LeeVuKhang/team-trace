namespace TeamTrace.Domain.Intake;

public sealed class ActivityEvent
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid WorkspaceId { get; init; }
    public Guid? MeetingId { get; init; }
    public Guid? ActorUserId { get; init; }
    public string ActorKind { get; init; } = "Human";
    public string? ActorRole { get; init; }
    public Guid? AnalysisRunId { get; init; }
    public Guid? OutcomeId { get; init; }
    public Guid? OutcomeRevisionId { get; init; }
    public Guid? TaskHandoffId { get; init; }
    public Guid? ConnectionId { get; init; }
    public string? CorrelationId { get; init; }
    public string Action { get; init; } = "";
    public Guid? MemberId { get; init; }
    public Guid? TranscriptRevisionId { get; init; }
    public string? Reason { get; init; }
    public DateTimeOffset OccurredAt { get; init; } = DateTimeOffset.UtcNow;
}
