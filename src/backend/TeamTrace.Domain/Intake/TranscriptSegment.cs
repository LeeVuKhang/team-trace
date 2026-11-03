namespace TeamTrace.Domain.Intake;

public sealed class TranscriptSegment
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid WorkspaceId { get; init; }
    public Guid MeetingId { get; init; }
    public Guid TranscriptRevisionId { get; init; }
    public int SequenceNo { get; init; }
    public string? SpeakerLabel { get; init; }
    public long StartMs { get; init; }
    public long EndMs { get; init; }
    public string Content { get; init; } = "";
}
