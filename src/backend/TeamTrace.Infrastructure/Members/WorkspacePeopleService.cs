using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using TeamTrace.Application.Intake;
using TeamTrace.Application.Members;
using TeamTrace.Domain.Intake;
using TeamTrace.Infrastructure.Persistence;

namespace TeamTrace.Infrastructure.Members;

/// <summary>Workspace people and invitation links. Owners manage access, as in the approved role matrix.</summary>
public sealed class WorkspacePeopleService(TeamTraceDbContext db, IWorkspaceAuthorization authorization, IIntakeService intake, TimeProvider clock) : IWorkspacePeople
{
    private const int MaxPendingInvitations = 50;
    private const int MaxMembers = 500;

    public async Task<WorkspacePeople> ReadAsync(Guid user, Guid workspace, CancellationToken ct)
    {
        var me = await authorization.AuthorizeAsync(user, workspace, false, false, ct);
        var owner = me.Role == MemberRole.Owner;
        var rows = await db.Members.AsNoTracking().Where(x => x.WorkspaceId == workspace)
            .Join(db.Users, m => m.UserId, u => u.Id, (m, u) => new { m, u.DisplayName, u.EmailHint })
            .OrderBy(x => x.m.Status).ThenBy(x => x.m.JoinedAt).ThenBy(x => x.m.Id).Take(MaxMembers).ToListAsync(ct);
        var members = rows.Select(x => new WorkspacePerson(x.m.Id, x.m.UserId, x.DisplayName, owner ? x.EmailHint : null,
            x.m.Role.ToString(), x.m.Status.ToString(), x.m.Version, x.m.JoinedAt, x.m.UserId == user)).ToList();
        var invitations = owner ? await PendingAsync(workspace, ct) : [];
        return new(owner, members, invitations);
    }

    public async Task<CreatedInvitation> InviteAsync(Guid user, Guid workspace, CreateInvitation request, CancellationToken ct)
    {
        var email = NormalizeEmail(request.Email) ?? throw new IntakeException(422, "Enter a valid email address.", "InvalidEmail");
        if (!TryParse(request.Role, out MemberRole role) || !WorkspaceInvitation.CanInviteAs(role))
            throw new IntakeException(422, "Invite people as Manager, Member or Viewer.", "InvalidRole");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockAsync(workspace, ct);
        await authorization.AuthorizeAsync(user, workspace, true, true, ct);
        var now = clock.GetUtcNow();
        // Email claims are unverified and may be shared by several accounts, so membership is checked per account on accept.
        // A new link replaces any earlier open link for the same address.
        var earlier = await db.Invitations.Where(x => x.WorkspaceId == workspace && x.Email == email && x.Status == InvitationStatus.Pending).ToListAsync(ct);
        foreach (var old in earlier) Close(old, InvitationStatus.Revoked, now);
        if (await db.Invitations.CountAsync(x => x.WorkspaceId == workspace && x.Email != email && x.Status == InvitationStatus.Pending && x.ExpiresAt > now, ct) >= MaxPendingInvitations)
            throw new IntakeException(409, "Too many open invitations. Revoke some first.", "InvitationLimitReached");

        var token = Base64Url(RandomNumberGenerator.GetBytes(32));
        var invitation = new WorkspaceInvitation
        {
            WorkspaceId = workspace,
            Email = email,
            Role = role,
            TokenHash = Hash(token),
            CreatedByUserId = user,
            CreatedAt = now,
            ExpiresAt = now + WorkspaceInvitation.Lifetime
        };
        db.Invitations.Add(invitation);
        Event(user, workspace, "InvitationCreated", null, $"Role={role}");
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        var inviter = await db.Users.Where(x => x.Id == user).Select(x => x.DisplayName).SingleOrDefaultAsync(ct);
        return new(View(invitation, inviter), token);
    }

    public async Task UpdateAsync(Guid user, Guid workspace, Guid member, UpdatePerson request, CancellationToken ct)
    {
        if (!TryParse(request.Role, out MemberRole role) || !TryParse(request.Status, out MemberStatus status))
            throw new IntakeException(422, "Choose a valid role and status.", "InvalidRole");
        if (member == (await authorization.AuthorizeAsync(user, workspace, true, true, ct)).Id && status != MemberStatus.Active)
            throw new IntakeException(409, "You cannot remove yourself. Ask another owner.", "CannotRemoveSelf");
        var userId = await db.Members.AsNoTracking().Where(x => x.WorkspaceId == workspace && x.Id == member).Select(x => (Guid?)x.UserId).SingleOrDefaultAsync(ct)
            ?? throw new IntakeException(404, "Member unavailable.", "MemberUnavailable");
        // The existing membership rules (owner-only, last active owner, version check) stay authoritative.
        await intake.ChangeMemberAsync(user, workspace, member, new ChangeMember(userId, role, status, request.ExpectedVersion), ct);
    }

    public async Task RevokeAsync(Guid user, Guid workspace, Guid invitation, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockAsync(workspace, ct);
        await authorization.AuthorizeAsync(user, workspace, true, true, ct);
        var row = await db.Invitations.SingleOrDefaultAsync(x => x.WorkspaceId == workspace && x.Id == invitation, ct)
            ?? throw new IntakeException(404, "Invitation unavailable.", "InvitationUnavailable");
        if (row.Status != InvitationStatus.Pending) throw new IntakeException(409, "This invitation is no longer open.", "InvitationClosed");
        Close(row, InvitationStatus.Revoked, clock.GetUtcNow());
        Event(user, workspace, "InvitationRevoked", null, $"Role={row.Role}");
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task<InvitationPreview> PreviewAsync(Guid user, string token, CancellationToken ct)
    {
        var account = await ActiveUserAsync(user, ct);
        var row = await FindAsync(token, ct);
        var space = await db.Workspaces.AsNoTracking().SingleAsync(x => x.Id == row.WorkspaceId, ct);
        var inviter = await db.Users.AsNoTracking().Where(x => x.Id == row.CreatedByUserId).Select(x => x.DisplayName).SingleOrDefaultAsync(ct);
        var member = await db.Members.AsNoTracking().AnyAsync(x => x.WorkspaceId == row.WorkspaceId && x.UserId == user && x.Status == MemberStatus.Active, ct);
        return new(space.Name, row.Role.ToString(), inviter, row.ExpiresAt, StatusOf(row, space.ArchivedAt), member, Mismatch(account, row));
    }

    public async Task<AcceptedInvitation> AcceptAsync(Guid user, string token, CancellationToken ct)
    {
        var account = await ActiveUserAsync(user, ct);
        var found = await FindAsync(token, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockAsync(found.WorkspaceId, ct);
        var row = await db.Invitations.SingleAsync(x => x.Id == found.Id, ct);
        var space = await db.Workspaces.AsNoTracking().SingleAsync(x => x.Id == row.WorkspaceId, ct);
        var member = await db.Members.SingleOrDefaultAsync(x => x.WorkspaceId == row.WorkspaceId && x.UserId == user, ct);
        if (member?.Status == MemberStatus.Active) throw new IntakeException(409, "You are already a member of this workspace.", "AlreadyMember");
        var status = StatusOf(row, space.ArchivedAt);
        if (status != "pending") throw new IntakeException(410, "This invitation link is no longer valid. Ask the workspace owner for a new one.", "Invitation" + char.ToUpperInvariant(status[0]) + status[1..]);
        if (Mismatch(account, row)) throw new IntakeException(403, "This invitation was sent to a different email. Sign in with the invited account.", "InvitationEmailMismatch");

        if (member is null)
        {
            member = new WorkspaceMember { WorkspaceId = row.WorkspaceId, UserId = user, Role = row.Role, JoinedAt = clock.GetUtcNow() };
            db.Members.Add(member);
        }
        else
        {
            // A previously removed member returns with the invited role; their history stays attached to the same row.
            member.Role = row.Role;
            member.Status = MemberStatus.Active;
            member.Version++;
        }
        Close(row, InvitationStatus.Accepted, clock.GetUtcNow());
        row.AcceptedByUserId = user;
        Event(user, row.WorkspaceId, "InvitationAccepted", member.Id, $"Role={row.Role}");
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new(row.WorkspaceId);
    }

    public static string? NormalizeEmail(string? value)
    {
        var email = value?.Trim();
        if (string.IsNullOrEmpty(email) || email.Length > WorkspaceInvitation.MaxEmailLength) return null;
        if (!MailAddress.TryCreate(email, out var parsed) || parsed.Address != email || parsed.DisplayName.Length > 0) return null;
        return email.ToLowerInvariant();
    }

    private static bool TryParse<T>(string? value, out T parsed) where T : struct, Enum =>
        Enum.TryParse(value, false, out parsed) && Enum.IsDefined(parsed) && !int.TryParse(value, out _);

    public static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();

    private async Task<List<InvitationView>> PendingAsync(Guid workspace, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var rows = await db.Invitations.AsNoTracking()
            .Where(x => x.WorkspaceId == workspace && x.Status == InvitationStatus.Pending && x.ExpiresAt > now)
            .OrderByDescending(x => x.CreatedAt).Take(MaxPendingInvitations)
            .Select(x => new { Row = x, InvitedBy = db.Users.Where(u => u.Id == x.CreatedByUserId).Select(u => u.DisplayName).FirstOrDefault() })
            .ToListAsync(ct);
        return rows.Select(x => View(x.Row, x.InvitedBy)).ToList();
    }

    private async Task<WorkspaceInvitation> FindAsync(string token, CancellationToken ct)
    {
        // Tokens are 43 base64url characters; anything else cannot match and is not looked up.
        if (token.Length != 43 || token.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '-' or '_')))
            throw new IntakeException(404, "Invitation unavailable.", "InvitationUnavailable");
        var hash = Hash(token);
        return await db.Invitations.AsNoTracking().SingleOrDefaultAsync(x => x.TokenHash == hash, ct)
            ?? throw new IntakeException(404, "Invitation unavailable.", "InvitationUnavailable");
    }

    private async Task<AppUser> ActiveUserAsync(Guid user, CancellationToken ct) =>
        await db.Users.AsNoTracking().SingleOrDefaultAsync(x => x.Id == user && x.DisabledAt == null, ct)
        ?? throw new IntakeException(401, "Account unavailable.");

    private string StatusOf(WorkspaceInvitation row, DateTimeOffset? archivedAt) =>
        archivedAt is not null ? "archived"
        : row.Status == InvitationStatus.Accepted ? "accepted"
        : row.Status == InvitationStatus.Revoked ? "revoked"
        : row.ExpiresAt <= clock.GetUtcNow() ? "expired"
        : "pending";

    // Accounts without an email claim can still use the secret link; a different email is a likely wrong account.
    private static bool Mismatch(AppUser account, WorkspaceInvitation row) =>
        account.EmailHint is { } email && !string.Equals(email.Trim(), row.Email, StringComparison.OrdinalIgnoreCase);

    private static void Close(WorkspaceInvitation row, InvitationStatus status, DateTimeOffset now)
    {
        row.Status = status;
        row.ClosedAt = now;
        row.Version++;
    }

    private static InvitationView View(WorkspaceInvitation x, string? inviter) =>
        new(x.Id, x.Email, x.Role.ToString(), x.Status.ToString().ToLowerInvariant(), x.CreatedAt, x.ExpiresAt, inviter);

    private void Event(Guid user, Guid workspace, string action, Guid? member, string reason) =>
        db.Activities.Add(new ActivityEvent { ActorUserId = user, WorkspaceId = workspace, Action = action, MemberId = member, Reason = reason, OccurredAt = clock.GetUtcNow() });

    private Task<int> LockAsync(Guid workspace, CancellationToken ct) =>
        db.Database.ExecuteSqlInterpolatedAsync($"SELECT id FROM workspace WHERE id = {workspace} FOR UPDATE", ct);

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
