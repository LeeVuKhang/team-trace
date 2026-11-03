namespace TeamTrace.Domain.Intake;

public sealed class Meeting
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid WorkspaceId { get; init; }
    public string Title { get; init; } = "";
    public DateTimeOffset? HeldAt { get; init; }
    public string TimeZone { get; init; } = "Asia/Ho_Chi_Minh";
    public Guid CreatedByUserId { get; init; }
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ArchivedAt { get; set; }
    public int Version { get; set; } = 1;
}
