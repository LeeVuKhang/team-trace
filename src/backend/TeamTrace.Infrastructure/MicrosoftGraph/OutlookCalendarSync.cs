namespace TeamTrace.Infrastructure.MicrosoftGraph;

/// <summary>
/// One automatic write of a confirmed task or scheduled meeting into one user's Outlook calendar.
/// The row ID is also the Graph event transactionId, so retries of the same row never create duplicates.
/// </summary>
public sealed class OutlookCalendarSync
{
    public const string TaskItem = "task";
    public const string MeetingItem = "meeting";

    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid UserId { get; init; }
    public Guid WorkspaceId { get; init; }
    public Guid MeetingId { get; init; }
    public string ItemKind { get; init; } = "";
    public Guid ItemId { get; init; }
    public string Status { get; set; } = "pending";
    public string? Code { get; set; }
    public int Attempts { get; set; }
    public DateTimeOffset AvailableAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? LeaseUntil { get; set; }
    public string? WebLink { get; set; }
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? CompletedAt { get; set; }
}
