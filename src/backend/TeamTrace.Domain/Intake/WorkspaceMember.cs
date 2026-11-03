namespace TeamTrace.Domain.Intake;

public sealed class WorkspaceMember
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid WorkspaceId { get; init; }
    public Guid UserId { get; init; }
    public MemberRole Role { get; set; }
    public MemberStatus Status { get; set; } = MemberStatus.Active;
    public DateTimeOffset JoinedAt { get; init; } = DateTimeOffset.UtcNow;
    public int Version { get; set; } = 1;
}
