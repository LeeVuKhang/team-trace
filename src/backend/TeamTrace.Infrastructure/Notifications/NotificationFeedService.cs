using Microsoft.EntityFrameworkCore;
using TeamTrace.Application.Intake;
using TeamTrace.Application.Notifications;
using TeamTrace.Domain.Intake;
using TeamTrace.Infrastructure.Persistence;

namespace TeamTrace.Infrastructure.Notifications;

/// <summary>When the user last opened the notification bell. Everything newer counts as unread.</summary>
public sealed class NotificationState
{
    public Guid UserId { get; init; }
    public DateTimeOffset SeenAt { get; set; }
}

/// <summary>
/// The bell feed: recent activity in the user's active workspaces that is worth attention (user-selected 2026-12-14).
/// It is read from the same audit events as History, so it never shows anything a member could not already see.
/// </summary>
public sealed class NotificationFeedService(TeamTraceDbContext db, TimeProvider clock) : INotificationFeed
{
    public const int Limit = 20;
    public const int MaxUnread = 99;
    private static readonly TimeSpan Window = TimeSpan.FromDays(30);

    /// <summary>Results of automatic work; shown even when they ran on the user's own behalf.</summary>
    private static readonly string[] Automatic =
        ["AnalysisSucceeded", "AnalysisFailed", "HandoffSucceeded", "HandoffFailed", "HandoffUnknown", "OutlookCalendarSynced"];

    /// <summary>Things teammates did; the user's own actions are left out.</summary>
    private static readonly string[] Teammate =
        ["MeetingCreated", "TranscriptImported", "OutlookMeetingImported", "OutcomeConfirmed", "OutcomeRejected", "InvitationAccepted"];

    public async Task<NotificationFeed> ReadAsync(Guid user, CancellationToken ct)
    {
        await EnsureActiveAsync(user, ct);
        var since = clock.GetUtcNow() - Window;
        var seen = await db.NotificationStates.AsNoTracking().Where(x => x.UserId == user).Select(x => (DateTimeOffset?)x.SeenAt).SingleOrDefaultAsync(ct);
        var memberships = db.Members.Where(m => m.UserId == user && m.Status == MemberStatus.Active);
        // Automatic results, teammates' actions, and changes someone else made to the user's own access.
        var relevant = db.Activities.AsNoTracking()
            .Where(a => a.OccurredAt > since && memberships.Any(m => m.WorkspaceId == a.WorkspaceId))
            .Where(a => Automatic.Contains(a.Action)
                || (Teammate.Contains(a.Action) && a.ActorUserId != user)
                || (a.Action == "MemberChanged" && a.ActorUserId != user && memberships.Any(m => m.Id == a.MemberId)));

        var unread = await relevant.Where(a => seen == null || a.OccurredAt > seen).Take(MaxUnread).CountAsync(ct);
        var rows = await relevant.OrderByDescending(a => a.OccurredAt).ThenByDescending(a => a.Id).Take(Limit)
            .Select(a => new
            {
                a.Id,
                a.WorkspaceId,
                WorkspaceName = db.Workspaces.Where(w => w.Id == a.WorkspaceId).Select(w => w.Name).First(),
                a.Action,
                ActorName = db.Users.Where(u => u.Id == a.ActorUserId).Select(u => u.DisplayName).FirstOrDefault(),
                a.MeetingId,
                MeetingTitle = db.Meetings.Where(m => m.WorkspaceId == a.WorkspaceId && m.Id == a.MeetingId).Select(m => m.Title).FirstOrDefault(),
                a.OutcomeId,
                a.OccurredAt
            }).ToListAsync(ct);
        return new(unread, rows.Select(x => new NotificationItem(x.Id, x.WorkspaceId, x.WorkspaceName, x.Action, x.ActorName,
            x.MeetingId, x.MeetingTitle, x.OutcomeId, x.OccurredAt, seen is null || x.OccurredAt > seen)).ToList());
    }

    public async Task MarkSeenAsync(Guid user, CancellationToken ct)
    {
        await EnsureActiveAsync(user, ct);
        var now = clock.GetUtcNow();
        // Never move the marker backwards if two tabs mark at once.
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO notification_state (user_id, seen_at) VALUES ({user}, {now}) ON CONFLICT (user_id) DO UPDATE SET seen_at = GREATEST(notification_state.seen_at, EXCLUDED.seen_at)", ct);
    }

    private async Task EnsureActiveAsync(Guid user, CancellationToken ct)
    {
        if (!await db.Users.AnyAsync(x => x.Id == user && x.DisabledAt == null, ct)) throw new IntakeException(401, "Account unavailable.");
    }
}
