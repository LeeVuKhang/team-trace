using Microsoft.EntityFrameworkCore;
using TeamTrace.Application.Calendar;
using TeamTrace.Application.Intake;
using TeamTrace.Application.Review;
using TeamTrace.Domain.Outcomes;
using TeamTrace.Domain.Review;
using TeamTrace.Infrastructure.MicrosoftGraph;
using TeamTrace.Infrastructure.Persistence;
using TeamTrace.Infrastructure.Review;

namespace TeamTrace.Infrastructure.Calendar;

public sealed class TeamCalendarReads(TeamTraceDbContext db, IWorkspaceAuthorization authorization) : ITeamCalendar
{
    public const int MaxDays = 62;
    private const int MaxItems = 500;

    public async Task<TeamCalendar> ReadAsync(Guid user, Guid workspace, DateOnly firstDay, DateOnly lastDay, CancellationToken ct)
    {
        var (from, to) = (firstDay, lastDay);
        if (to < from || to.DayNumber - from.DayNumber > MaxDays) throw new ReviewException(422, "InvalidCalendarRange");
        await ReviewStore.AuthorizeAsync(authorization, user, workspace, false, ct);

        // Meetings are stored in UTC; widen by a day on each side so every browser time zone sees its whole range.
        var start = new DateTimeOffset(from.AddDays(-1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var end = new DateTimeOffset(to.AddDays(2).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var meetings = await db.Meetings.AsNoTracking()
            .Where(x => x.WorkspaceId == workspace && x.ArchivedAt == null && x.HeldAt >= start && x.HeldAt < end)
            .OrderBy(x => x.HeldAt).Take(MaxItems)
            .Select(x => new { x.Id, x.Title, x.HeldAt, x.TimeZone, x.TeamsJoinUrl })
            .ToListAsync(ct);

        var tasks = await db.Outcomes.AsNoTracking()
            .Where(x => x.WorkspaceId == workspace && x.Kind == OutcomeKind.Task && x.ReviewStatus == ReviewStatus.Confirmed)
            .Join(db.Meetings.Where(m => m.WorkspaceId == workspace && m.ArchivedAt == null), x => x.MeetingId, m => m.Id,
                (x, m) => new
                {
                    x.Id,
                    x.MeetingId,
                    MeetingTitle = m.Title,
                    m.TimeZone,
                    Latest = db.OutcomeRevisions.Where(r => r.OutcomeId == x.Id).OrderByDescending(r => r.RevisionNo)
                        .Select(r => new { r.Title, r.DueDate, r.OwnerMemberId }).First()
                })
            .Where(x => x.Latest.DueDate >= from && x.Latest.DueDate <= to)
            .OrderBy(x => x.Latest.DueDate).Take(MaxItems)
            .ToListAsync(ct);

        var ownerIds = tasks.Select(x => x.Latest.OwnerMemberId).OfType<Guid>().Distinct().ToArray();
        var owners = await db.Members.AsNoTracking()
            .Where(m => m.WorkspaceId == workspace && ownerIds.Contains(m.Id))
            .Join(db.Users, m => m.UserId, u => u.Id, (m, u) => new { m.Id, m.UserId, u.DisplayName })
            .ToDictionaryAsync(x => x.Id, ct);

        var itemIds = meetings.Select(x => x.Id).Concat(tasks.Select(x => x.Id)).ToArray();
        var syncs = await db.OutlookCalendarSyncs.AsNoTracking()
            .Where(x => x.UserId == user && x.WorkspaceId == workspace && itemIds.Contains(x.ItemId))
            .Select(x => new { x.ItemKind, x.ItemId, x.Status, x.WebLink })
            .ToListAsync(ct);
        string? Status(string kind, Guid id) => syncs.FirstOrDefault(x => x.ItemKind == kind && x.ItemId == id)?.Status;
        string? Link(string kind, Guid id) => syncs.FirstOrDefault(x => x.ItemKind == kind && x.ItemId == id)?.WebLink;

        var items = meetings.Select(x => new TeamCalendarItem(OutlookCalendarSync.MeetingItem, x.Id, x.Id, x.Title, x.Title,
                x.HeldAt, null, x.TimeZone, null, false, x.TeamsJoinUrl,
                Status(OutlookCalendarSync.MeetingItem, x.Id), Link(OutlookCalendarSync.MeetingItem, x.Id)))
            .Concat(tasks.Select(x =>
            {
                var owner = x.Latest.OwnerMemberId is Guid id && owners.TryGetValue(id, out var found) ? found : null;
                return new TeamCalendarItem(OutlookCalendarSync.TaskItem, x.Id, x.MeetingId, x.Latest.Title, x.MeetingTitle,
                    null, x.Latest.DueDate, x.TimeZone, owner?.DisplayName, owner?.UserId == user, null,
                    Status(OutlookCalendarSync.TaskItem, x.Id), Link(OutlookCalendarSync.TaskItem, x.Id));
            }))
            .ToArray();

        var autoSync = await db.MicrosoftConnections.AsNoTracking()
            .AnyAsync(x => x.UserId == user && x.AutoCalendarSync && x.ProtectedTokens != null, ct);
        return new TeamCalendar(from, to, autoSync, items);
    }
}
