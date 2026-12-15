using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TeamTrace.Domain.Intake;
using TeamTrace.Domain.Outcomes;
using TeamTrace.Domain.Review;
using TeamTrace.Infrastructure.Persistence;

namespace TeamTrace.Infrastructure.MicrosoftGraph;

/// <summary>
/// Adds automatic Outlook calendar writes to the caller's unit of work (transactional outbox).
/// Only users who explicitly turned on automatic sync and still hold a stored grant are queued.
/// </summary>
public sealed class OutlookCalendarScheduler(TeamTraceDbContext db, IOptions<MicrosoftGraphOptions> options, TimeProvider clock)
{
    private const int BackfillLimit = 100;

    private bool Enabled => options.Value.Enabled;

    /// <summary>A confirmed task with an owner and a due date goes to its owner's calendar.</summary>
    public async Task TaskConfirmedAsync(Outcome outcome, OutcomeRevision revision, CancellationToken ct)
    {
        if (!Enabled || outcome.Kind != OutcomeKind.Task || outcome.ReviewStatus != ReviewStatus.Confirmed ||
            revision.DueDate is null || revision.OwnerMemberId is not Guid member) return;
        var owner = await db.Members.AsNoTracking()
            .Where(x => x.Id == member && x.WorkspaceId == outcome.WorkspaceId && x.Status == MemberStatus.Active)
            .Select(x => (Guid?)x.UserId).SingleOrDefaultAsync(ct);
        if (owner is Guid user)
            await AddAsync([user], OutlookCalendarSync.TaskItem, outcome.Id, outcome.MeetingId, outcome.WorkspaceId, ct);
    }

    /// <summary>An upcoming meeting scheduled in TeamTrace goes to every opted-in active member's calendar.</summary>
    public async Task MeetingScheduledAsync(Meeting meeting, CancellationToken ct)
    {
        if (!Enabled || !IsUpcoming(meeting)) return;
        var users = await db.Members.AsNoTracking()
            .Where(x => x.WorkspaceId == meeting.WorkspaceId && x.Status == MemberStatus.Active)
            .Select(x => x.UserId).ToListAsync(ct);
        await AddAsync(users, OutlookCalendarSync.MeetingItem, meeting.Id, meeting.Id, meeting.WorkspaceId, ct);
    }

    /// <summary>When a user turns sync on, queue their upcoming confirmed tasks and scheduled meetings.</summary>
    public async Task BackfillAsync(Guid user, CancellationToken ct)
    {
        if (!Enabled) return;
        var now = clock.GetUtcNow();
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var memberships = await db.Members.AsNoTracking()
            .Where(x => x.UserId == user && x.Status == MemberStatus.Active)
            .Select(x => new { x.Id, x.WorkspaceId }).ToListAsync(ct);
        var memberIds = memberships.Select(x => x.Id).ToArray();
        var workspaces = memberships.Select(x => x.WorkspaceId).Distinct().ToArray();
        if (workspaces.Length == 0) return;

        var tasks = await db.Outcomes.AsNoTracking()
            .Where(x => workspaces.Contains(x.WorkspaceId) && x.Kind == OutcomeKind.Task && x.ReviewStatus == ReviewStatus.Confirmed &&
                db.Meetings.Any(m => m.Id == x.MeetingId && m.WorkspaceId == x.WorkspaceId && m.ArchivedAt == null))
            .Select(x => new
            {
                x.Id,
                x.MeetingId,
                x.WorkspaceId,
                Latest = db.OutcomeRevisions.Where(r => r.OutcomeId == x.Id).OrderByDescending(r => r.RevisionNo)
                    .Select(r => new { r.OwnerMemberId, r.DueDate }).First()
            })
            .Where(x => x.Latest.DueDate != null && x.Latest.DueDate >= today && x.Latest.OwnerMemberId != null &&
                memberIds.Contains(x.Latest.OwnerMemberId!.Value))
            .OrderBy(x => x.Latest.DueDate).Take(BackfillLimit).ToListAsync(ct);
        foreach (var task in tasks)
            await AddAsync([user], OutlookCalendarSync.TaskItem, task.Id, task.MeetingId, task.WorkspaceId, ct);

        var meetings = await db.Meetings.AsNoTracking()
            .Where(x => workspaces.Contains(x.WorkspaceId) && x.ArchivedAt == null && x.OutlookSourceKey == null && x.HeldAt > now)
            .OrderBy(x => x.HeldAt).Take(BackfillLimit).Select(x => new { x.Id, x.WorkspaceId }).ToListAsync(ct);
        foreach (var meeting in meetings)
            await AddAsync([user], OutlookCalendarSync.MeetingItem, meeting.Id, meeting.Id, meeting.WorkspaceId, ct);
    }

    // Meetings imported from Outlook already exist in the calendar they came from.
    internal bool IsUpcoming(Meeting meeting) =>
        meeting.HeldAt is { } held && held > clock.GetUtcNow() && meeting.OutlookSourceKey is null && meeting.ArchivedAt is null;

    private async Task AddAsync(IReadOnlyCollection<Guid> users, string kind, Guid item, Guid meeting, Guid workspace, CancellationToken ct)
    {
        if (users.Count == 0) return;
        var opted = await db.MicrosoftConnections.AsNoTracking()
            .Where(x => users.Contains(x.UserId) && x.AutoCalendarSync && x.ProtectedTokens != null && !x.NeedsReconnect)
            .Select(x => x.UserId).ToListAsync(ct);
        if (opted.Count == 0) return;
        var existing = await db.OutlookCalendarSyncs.AsNoTracking()
            .Where(x => x.ItemKind == kind && x.ItemId == item && opted.Contains(x.UserId)).Select(x => x.UserId).ToListAsync(ct);
        var pending = db.OutlookCalendarSyncs.Local.Where(x => x.ItemKind == kind && x.ItemId == item).Select(x => x.UserId);
        foreach (var user in opted.Except(existing).Except(pending).ToArray())
        {
            db.OutlookCalendarSyncs.Add(new OutlookCalendarSync
            {
                UserId = user,
                WorkspaceId = workspace,
                MeetingId = meeting,
                ItemKind = kind,
                ItemId = item,
                AvailableAt = clock.GetUtcNow(),
                CreatedAt = clock.GetUtcNow()
            });
        }
    }
}
