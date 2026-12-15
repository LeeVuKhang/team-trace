using TeamTrace.Domain.Intake;

namespace TeamTrace.Application.Members;

/// <summary>One person in a workspace. Email is returned only to owners, who manage access.</summary>
public sealed record WorkspacePerson(Guid Id, Guid UserId, string? DisplayName, string? Email, string Role, string Status,
    int Version, DateTimeOffset JoinedAt, bool IsYou);

public sealed record InvitationView(Guid Id, string Email, string Role, string Status, DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt, string? InvitedBy);

public sealed record WorkspacePeople(bool CanManage, IReadOnlyList<WorkspacePerson> Members, IReadOnlyList<InvitationView> Invitations);

/// <summary>Roles and statuses travel as names ("Member", "Inactive"), matching what this API returns.</summary>
public sealed record CreateInvitation(string? Email, string? Role);

public sealed record UpdatePerson(string? Role, string? Status, int ExpectedVersion);

/// <summary>The token is returned once, at creation; only its hash is stored.</summary>
public sealed record CreatedInvitation(InvitationView Invitation, string Token);

public sealed record InvitationPreview(string WorkspaceName, string Role, string? InvitedBy, DateTimeOffset ExpiresAt,
    string Status, bool AlreadyMember, bool EmailMismatch);

public sealed record AcceptedInvitation(Guid WorkspaceId);

public sealed record InvitationToken(string? Token);

public interface IWorkspacePeople
{
    Task<WorkspacePeople> ReadAsync(Guid user, Guid workspace, CancellationToken ct);
    Task UpdateAsync(Guid user, Guid workspace, Guid member, UpdatePerson request, CancellationToken ct);
    Task<CreatedInvitation> InviteAsync(Guid user, Guid workspace, CreateInvitation request, CancellationToken ct);
    Task RevokeAsync(Guid user, Guid workspace, Guid invitation, CancellationToken ct);
    Task<InvitationPreview> PreviewAsync(Guid user, string token, CancellationToken ct);
    Task<AcceptedInvitation> AcceptAsync(Guid user, string token, CancellationToken ct);
}
