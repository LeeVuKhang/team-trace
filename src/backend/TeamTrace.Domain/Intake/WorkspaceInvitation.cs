namespace TeamTrace.Domain.Intake;

/// <summary>
/// A single-use link that lets one person join a workspace with a preset role (user-selected 2026-12-14).
/// Only the SHA-256 hash of the secret token is stored. The link itself is the credential; the invited email
/// only guards against accepting with an obviously different signed-in account.
/// </summary>
public sealed class WorkspaceInvitation
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);
    public const int MaxEmailLength = 254;

    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid WorkspaceId { get; init; }
    public string Email { get; init; } = "";
    public MemberRole Role { get; init; }
    public string TokenHash { get; init; } = "";
    public InvitationStatus Status { get; set; } = InvitationStatus.Pending;
    public Guid CreatedByUserId { get; init; }
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset ExpiresAt { get; init; }
    public Guid? AcceptedByUserId { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }
    public int Version { get; set; } = 1;

    /// <summary>Owners are only created by promoting an existing member, never through a link.</summary>
    public static bool CanInviteAs(MemberRole role) => role is MemberRole.Manager or MemberRole.Member or MemberRole.Viewer;

    public bool IsOpen(DateTimeOffset now) => Status == InvitationStatus.Pending && ExpiresAt > now;
}

public enum InvitationStatus
{
    Pending,
    Accepted,
    Revoked
}
