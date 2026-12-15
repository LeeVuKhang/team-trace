using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TeamTrace.Application.Intake;
using TeamTrace.Application.MicrosoftGraph;
using TeamTrace.Domain.Intake;
using TeamTrace.Infrastructure.MicrosoftGraph;
using TeamTrace.Infrastructure.Persistence;

namespace TeamTrace.Infrastructure.Intake;

public static class IntakeRegistration
{
    public static IServiceCollection AddIntake(this IServiceCollection services, IConfiguration config)
    {
        services.AddDbContext<TeamTraceDbContext>(o => o.UseNpgsql(config.GetConnectionString("Database") ?? "Host=localhost;Database=unconfigured"));
        services.AddScoped<IntakeService>();
        services.AddScoped<IIntakeService>(sp => sp.GetRequiredService<IntakeService>());
        services.AddScoped<IWorkspaceAuthorization, WorkspaceAuthorization>();
        services.TryAddScoped<OutlookCalendarScheduler>();
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<TeamTrace.Application.Members.IWorkspacePeople, TeamTrace.Infrastructure.Members.WorkspacePeopleService>();
        services.AddScoped<TeamTrace.Application.Notifications.INotificationFeed, TeamTrace.Infrastructure.Notifications.NotificationFeedService>();
        return services;
    }
}

public sealed class IntakeService(TeamTraceDbContext db, IConfiguration config, IWorkspaceAuthorization authorization,
    OutlookCalendarScheduler calendar) : IIntakeService
{
    private const int WorkspaceCreationLimit = 2;

    public bool Enabled => !string.IsNullOrWhiteSpace(config.GetConnectionString("Database"));
    public Task<bool> IsUserActiveAsync(Guid user, CancellationToken ct) => db.Users.AnyAsync(x => x.Id == user && x.DisabledAt == null, ct);
    public async Task<Guid> ResolveIdentityAsync(string provider, string issuer, string subject, string? name, string? email, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Serialize provisioning by the identity key;
        // The DB unique constraint remains authoritative.
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({issuer + "|" + subject}, 0))", ct);
        var identity = await db.Identities.SingleOrDefaultAsync(x => x.Issuer == issuer && x.Subject == subject, ct);
        if (identity is not null) return identity.UserId;
        var user = new AppUser { DisplayName = name, EmailHint = email };
        db.Users.Add(user);
        db.Identities.Add(new ExternalIdentity { UserId = user.Id, Issuer = issuer, Subject = subject, Provider = provider });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return user.Id;
    }
    private Task<WorkspaceMember> Authorize(Guid user, Guid workspace, bool write, bool owner, CancellationToken ct) => authorization.AuthorizeAsync(user, workspace, write, owner, ct);
    private Task<int> Lock(Guid workspace, CancellationToken ct) => db.Database.ExecuteSqlInterpolatedAsync($"SELECT id FROM workspace WHERE id = {workspace} FOR UPDATE", ct);
    private void Event(Guid user, Guid workspace, string action, Guid? meeting = null, Guid? revision = null, Guid? member = null, string? reason = null) => db.Activities.Add(new ActivityEvent { ActorUserId = user, WorkspaceId = workspace, Action = action, MeetingId = meeting, TranscriptRevisionId = revision, MemberId = member, Reason = reason });
    public async Task<Guid> BootstrapAsync(Guid owner, string name, CancellationToken ct)
    {
        if (!await IsUserActiveAsync(owner, ct) || string.IsNullOrWhiteSpace(name) || name.Length > 200) throw new IntakeException(422, "An active owner and workspace name are required.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockWorkspaceCreator(owner, ct);
        var workspaceId = Guid.NewGuid();
        AddWorkspace(workspaceId, owner, name.Trim(), "MemberChanged");
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return workspaceId;
    }
    public async Task<Guid> CreateWorkspaceAsync(Guid user, CreateWorkspace request, CancellationToken ct)
    {
        if (!Enabled) throw new IntakeException(503, "Database is not configured.");
        if (!await IsUserActiveAsync(user, ct)) throw new IntakeException(401, "Account unavailable.");
        var name = request.Name?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 200)
            throw new IntakeException(422, "Enter a workspace name of up to 200 characters.");
        if (request.RequestId == Guid.Empty)
            throw new IntakeException(422, "A workspace creation request ID is required.");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockWorkspaceCreator(user, ct);
        // The request ID becomes the workspace ID, so a retry needs no separate record.
        var lockKey = $"workspace-create:{request.RequestId:D}";
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({lockKey}, 0))", ct);
        var existing = await db.Workspaces.AsNoTracking().SingleOrDefaultAsync(x => x.Id == request.RequestId, ct);
        if (existing is not null)
        {
            if (existing.CreatedByUserId != user || existing.Name != name)
                throw new IntakeException(409, "The workspace creation request is already in use.");
            return existing.Id;
        }

        var count = await db.Workspaces.CountAsync(x => x.CreatedByUserId == user, ct);
        if (count >= WorkspaceCreationLimit)
            throw new IntakeException(409, $"You can create up to {WorkspaceCreationLimit} workspaces.", "WorkspaceCreationLimitReached");

        AddWorkspace(request.RequestId, user, name, "WorkspaceCreated");
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return request.RequestId;
    }
    private Task<int> LockWorkspaceCreator(Guid user, CancellationToken ct)
    {
        // A user's creations share a lock, including requests with different IDs.
        var key = $"workspace-creator:{user:D}";
        return db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", ct);
    }
    private void AddWorkspace(Guid id, Guid owner, string name, string action)
    {
        var space = new Workspace { Id = id, Name = name, CreatedByUserId = owner };
        var member = new WorkspaceMember { WorkspaceId = id, UserId = owner, Role = MemberRole.Owner };
        db.Workspaces.Add(space);
        db.Members.Add(member);
        Event(owner, id, action, member: member.Id);
    }
    public async Task<object> ReadAsync(Guid user, Guid? workspace, Guid? meeting, Guid? revision, string resource, int page, CancellationToken ct)
    {
        if (!Enabled) throw new IntakeException(503, "Database is not configured.");
        if (!await IsUserActiveAsync(user, ct)) throw new IntakeException(401, "Account unavailable.");
        page = Math.Clamp(page, 0, 10000);
        if (workspace is null) return await db.Workspaces.AsNoTracking().Where(w => db.Members.Any(m => m.WorkspaceId == w.Id && m.UserId == user && m.Status == MemberStatus.Active)).OrderBy(x => x.CreatedAt).ThenBy(x => x.Id).Skip(page * 50).Take(50).ToListAsync(ct);
        await Authorize(user, workspace.Value, false, false, ct);
        if (meeting.HasValue && !await db.Meetings.AnyAsync(x => x.WorkspaceId == workspace && x.Id == meeting, ct)) throw new IntakeException(404, "Meeting unavailable.");
        return resource switch
        {
            "workspace" => await db.Workspaces.AsNoTracking().SingleAsync(x => x.Id == workspace, ct),
            "members" => await db.Members.AsNoTracking().Where(x => x.WorkspaceId == workspace).OrderBy(x => x.JoinedAt).ThenBy(x => x.Id).Skip(page * 50).Take(50).ToListAsync(ct),
            "activity" => await db.Activities.AsNoTracking().Where(x => x.WorkspaceId == workspace).OrderByDescending(x => x.OccurredAt).ThenByDescending(x => x.Id).Skip(page * 50).Take(50).ToListAsync(ct),
            "meeting" => await db.Meetings.AsNoTracking().SingleAsync(x => x.WorkspaceId == workspace && x.Id == meeting, ct),
            "revisions" => await db.Revisions.AsNoTracking().Where(x => x.WorkspaceId == workspace && x.MeetingId == meeting).OrderByDescending(x => x.RevisionNo).Skip(page * 50).Take(50).Select(x => new { x.Id, x.RevisionNo, x.CreatedAt, x.SourceSha256, x.ChangeReason }).ToListAsync(ct),
            "revision" => new { Revision = await db.Revisions.AsNoTracking().SingleOrDefaultAsync(x => x.WorkspaceId == workspace && x.MeetingId == meeting && x.Id == revision, ct) ?? throw new IntakeException(404, "Revision unavailable."), Segments = await db.Segments.AsNoTracking().Where(x => x.WorkspaceId == workspace && x.MeetingId == meeting && x.TranscriptRevisionId == revision).OrderBy(x => x.SequenceNo).Skip(page * 200).Take(200).ToListAsync(ct) },
            _ => await db.Meetings.AsNoTracking().Where(x => x.WorkspaceId == workspace).OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).Skip(page * 50).Take(50).ToListAsync(ct)
        };
    }
    public async Task<IReadOnlyList<MeetingListItem>> ListMeetingsAsync(Guid user, Guid workspace, int page,
        string? search, string? state, CancellationToken ct)
    {
        await Authorize(user, workspace, false, false, ct);
        if (search?.Length > 200) throw new IntakeException(422, "Search must be at most 200 characters.");
        var meetings = db.Meetings.AsNoTracking().Where(x => x.WorkspaceId == workspace);
        meetings = state switch
        {
            "active" => meetings.Where(x => x.ArchivedAt == null),
            "archived" => meetings.Where(x => x.ArchivedAt != null),
            null or "all" => meetings,
            _ => throw new IntakeException(422, "Invalid meeting filter.")
        };
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = SearchPattern.ContainsLiteral(search);
            meetings = meetings.Where(x => EF.Functions.ILike(x.Title, pattern, "\\"));
        }
        return await meetings.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
            .Skip(Math.Clamp(page, 0, 10000) * 50).Take(50)
            .Select(x => new MeetingListItem(x.Id, x.WorkspaceId, x.Title, x.HeldAt, x.TimeZone,
                x.CreatedByUserId, x.CreatedAt, x.ArchivedAt, x.Version,
                db.Revisions.Any(r => r.WorkspaceId == workspace && r.MeetingId == x.Id)))
            .ToListAsync(ct);
    }
    public async Task<object> ChangeMemberAsync(Guid user, Guid workspace, Guid? member, ChangeMember request, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await Lock(workspace, ct);
        await Authorize(user, workspace, true, true, ct);
        if (!Enum.IsDefined(request.Role) || !Enum.IsDefined(request.Status)) throw new IntakeException(422, "Invalid role or status.");
        WorkspaceMember row;
        if (member.HasValue)
        {
            row = await db.Members.SingleOrDefaultAsync(x => x.WorkspaceId == workspace && x.Id == member, ct) ?? throw new IntakeException(404, "Member unavailable.");
            if (request.Status == MemberStatus.Active && !await IsUserActiveAsync(row.UserId, ct)) throw new IntakeException(422, "User unavailable.");
            if (row.Version != request.ExpectedVersion) throw new IntakeException(409, "Membership changed.");
            if (row.Role == MemberRole.Owner && row.Status == MemberStatus.Active && (request.Role != MemberRole.Owner || request.Status != MemberStatus.Active) && !await db.Members.AnyAsync(x => x.WorkspaceId == workspace && x.Id != row.Id && x.Role == MemberRole.Owner && x.Status == MemberStatus.Active && db.Users.Any(u => u.Id == x.UserId && u.DisabledAt == null), ct)) throw new IntakeException(409, "The last active owner must remain.");
            row.Role = request.Role;
            row.Status = request.Status;
            row.Version++;
        }
        else
        {
            if (!await IsUserActiveAsync(request.UserId, ct)) throw new IntakeException(422, "User unavailable.");
            if (await db.Members.AnyAsync(x => x.WorkspaceId == workspace && x.UserId == request.UserId, ct)) throw new IntakeException(409, "Membership already exists; update it instead.");
            row = new WorkspaceMember { WorkspaceId = workspace, UserId = request.UserId, Role = request.Role, Status = request.Status };
            db.Members.Add(row);
        }
        Event(user, workspace, "MemberChanged", member: row.Id, reason: $"Role={row.Role}; Status={row.Status}; Version={row.Version}");
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return row;
    }
    public async Task<object> CreateMeetingAsync(Guid user, Guid workspace, CreateMeeting request, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await Lock(workspace, ct);
        await Authorize(user, workspace, true, false, ct);
        var row = AddMeeting(user, workspace, request);
        await calendar.MeetingScheduledAsync(row, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return row;
    }

    internal async Task<OutlookImport> ImportOutlookMeetingAsync(Guid user, Guid workspace, CreateMeeting request,
        string sourceKey, string? joinUrl, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Outlook imports require a connection transaction.");
        await Lock(workspace, ct);
        await Authorize(user, workspace, true, false, ct);
        var existing = await db.Meetings.AsNoTracking().Where(x => x.WorkspaceId == workspace && x.OutlookSourceKey == sourceKey)
            .Select(x => (Guid?)x.Id).SingleOrDefaultAsync(ct);
        if (existing is { } meeting) return new(meeting, true);
        var row = AddMeeting(user, workspace, request, sourceKey, joinUrl);
        Event(user, workspace, "OutlookMeetingImported", row.Id);
        await db.SaveChangesAsync(ct);
        return new(row.Id, false);
    }

    private Meeting AddMeeting(Guid user, Guid workspace, CreateMeeting request, string? sourceKey = null, string? joinUrl = null)
    {
        if (string.IsNullOrWhiteSpace(request.Title) || request.Title.Length > 300 || string.IsNullOrWhiteSpace(request.TimeZone) || !TimeZoneInfo.TryFindSystemTimeZoneById(request.TimeZone, out _))
            throw new IntakeException(422, "A title and valid time zone are required.");
        var row = new Meeting
        {
            WorkspaceId = workspace,
            Title = request.Title.Trim(),
            HeldAt = request.HeldAt?.ToUniversalTime(),
            TimeZone = request.TimeZone,
            CreatedByUserId = user,
            OutlookSourceKey = sourceKey,
            TeamsJoinUrl = joinUrl
        };
        db.Meetings.Add(row);
        Event(user, workspace, "MeetingCreated", row.Id);
        return row;
    }
    public async Task ArchiveAsync(Guid user, Guid workspace, Guid meeting, int version, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await Lock(workspace, ct);
        var member = await Authorize(user, workspace, true, false, ct);
        if (member.Role is not (MemberRole.Owner or MemberRole.Manager)) throw new IntakeException(403, "Insufficient workspace permission.");
        var row = await db.Meetings.SingleOrDefaultAsync(x => x.WorkspaceId == workspace && x.Id == meeting, ct) ?? throw new IntakeException(404, "Meeting unavailable.");
        if (row.Version != version || row.ArchivedAt != null) throw new IntakeException(409, "Meeting changed or archived.");
        row.ArchivedAt = DateTimeOffset.UtcNow;
        row.Version++;
        Event(user, workspace, "MeetingArchived", meeting);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }
    public async Task<TranscriptImportResult> ImportAsync(Guid user, Guid workspace, Guid meeting, int version, string source, string? reason, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await Lock(workspace, ct);
        await Authorize(user, workspace, true, false, ct);
        var row = await db.Meetings.SingleOrDefaultAsync(x => x.WorkspaceId == workspace && x.Id == meeting, ct) ?? throw new IntakeException(404, "Meeting unavailable.");
        if (row.Version != version || row.ArchivedAt != null) throw new IntakeException(409, "Meeting changed or archived.");
        if (Encoding.UTF8.GetByteCount(source) > VttParser.MaxBytes) throw new IntakeException(413, "VTT exceeds 2 MiB.");
        var cues = VttParser.Parse(source);
        var number = (await db.Revisions.Where(x => x.MeetingId == meeting).MaxAsync(x => (int?)x.RevisionNo, ct) ?? 0) + 1;
        if (number > 1 && (string.IsNullOrWhiteSpace(reason) || reason.Length > 1000)) throw new IntakeException(422, "A change reason of at most 1000 characters is required.");
        var revision = new TranscriptRevision { WorkspaceId = workspace, MeetingId = meeting, RevisionNo = number, RawSource = source, SourceSha256 = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(source))).ToLowerInvariant(), CreatedByUserId = user, ChangeReason = reason };
        db.Revisions.Add(revision);
        db.Segments.AddRange(cues.Select(c => new TranscriptSegment { WorkspaceId = workspace, MeetingId = meeting, TranscriptRevisionId = revision.Id, SequenceNo = c.SequenceNo, SpeakerLabel = c.SpeakerLabel, StartMs = c.StartMs, EndMs = c.EndMs, Content = c.Content }));
        row.Version++;
        Event(user, workspace, number == 1 ? "TranscriptImported" : "TranscriptRevised", meeting, revision.Id, reason: reason);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new(revision.Id, revision.RevisionNo, row.Version);
    }
}

public sealed class WorkspaceAuthorization(TeamTraceDbContext db, IConfiguration config) : IWorkspaceAuthorization
{
    public async Task<WorkspaceMember> AuthorizeAsync(Guid user, Guid workspace, bool write, bool owner, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(config.GetConnectionString("Database"))) throw new IntakeException(503, "Database is not configured.");
        if (!await db.Users.AnyAsync(x => x.Id == user && x.DisabledAt == null, ct)) throw new IntakeException(401, "Account unavailable.");
        var member = await db.Members.AsNoTracking().SingleOrDefaultAsync(x => x.WorkspaceId == workspace && x.UserId == user && x.Status == MemberStatus.Active, ct) ?? throw new IntakeException(404, "Workspace unavailable.");
        var space = await db.Workspaces.AsNoTracking().SingleAsync(x => x.Id == workspace, ct);
        if (write && space.ArchivedAt != null) throw new IntakeException(409, "Workspace archived.");
        if ((owner && member.Role != MemberRole.Owner) || (write && member.Role == MemberRole.Viewer)) throw new IntakeException(403, "Insufficient workspace permission.");
        return member;
    }
}
