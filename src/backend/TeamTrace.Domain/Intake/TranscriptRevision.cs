namespace TeamTrace.Domain.Intake;

public sealed class TranscriptRevision
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid WorkspaceId { get; init; }
    public Guid MeetingId { get; init; }
    public int RevisionNo { get; init; }
    public string Format { get; init; } = "Vtt";
    public string RawSource { get; init; } = "";
    public string SourceSha256 { get; init; } = "";
    public Guid CreatedByUserId { get; init; }
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
    public string? ChangeReason { get; init; }
}
