namespace TeamTrace.Infrastructure.MicrosoftGraph;

public sealed class MicrosoftExportOperation
{
    public Guid Id { get; init; }
    public Guid UserId { get; init; }
    public Guid WorkspaceId { get; init; }
    public Guid MeetingId { get; init; }
    public string PayloadHash { get; init; } = "";
    public string Kind { get; init; } = "";
    public string Status { get; set; } = "pending";
    public string? Code { get; set; }
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
}
