using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TeamTrace.Application.MicrosoftGraph;
using TeamTrace.Domain.Intake;
using TeamTrace.Domain.Outcomes;
using TeamTrace.Domain.Review;
using TeamTrace.Infrastructure.Persistence;

namespace TeamTrace.Infrastructure.MicrosoftGraph;

/// <summary>Claims one queued calendar write at a time and creates the Outlook event through Microsoft Graph.</summary>
public sealed class OutlookCalendarSyncProcessor(TeamTraceDbContext db, MicrosoftAccountStore accounts, MicrosoftGraphClient graph,
    IOptions<MicrosoftGraphOptions> options, TimeProvider clock)
{
    public const int MaxAttempts = 3;
    private static readonly TimeSpan Lease = TimeSpan.FromMinutes(2);
    private static readonly string[] OutlookHosts = ["outlook.office.com", "outlook.office365.com", "outlook.live.com"];

    /// <summary>Returns false when nothing was due, so the caller can wait before polling again.</summary>
    public async Task<bool> RunOnceAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var id = await db.OutlookCalendarSyncs.AsNoTracking()
            .Where(x => (x.Status == "pending" && x.AvailableAt <= now) || (x.Status == "processing" && x.LeaseUntil <= now))
            .OrderBy(x => x.AvailableAt).ThenBy(x => x.Id).Select(x => (Guid?)x.Id).FirstOrDefaultAsync(ct);
        if (id is null) return false;
        var claimed = await db.OutlookCalendarSyncs
            .Where(x => x.Id == id && ((x.Status == "pending" && x.AvailableAt <= now) || (x.Status == "processing" && x.LeaseUntil <= now)))
            .ExecuteUpdateAsync(update => update
                .SetProperty(x => x.Status, "processing")
                .SetProperty(x => x.LeaseUntil, now.Add(Lease))
                .SetProperty(x => x.Attempts, x => x.Attempts + 1), ct);
        if (claimed == 1) await ProcessAsync(await db.OutlookCalendarSyncs.SingleAsync(x => x.Id == id, ct), ct);
        return true;
    }

    private async Task ProcessAsync(OutlookCalendarSync row, CancellationToken ct)
    {
        if (row.Attempts > MaxAttempts + 1)
        {
            await FinishAsync(row, "failed", "CalendarSyncAttemptsExhausted", ct);
            return;
        }
        var connection = await db.MicrosoftConnections.AsNoTracking().SingleOrDefaultAsync(x => x.UserId == row.UserId, ct);
        if (connection?.ProtectedTokens is null)
        {
            await FinishAsync(row, "skipped", "MicrosoftNotConnected", ct);
            return;
        }
        if (!connection.AutoCalendarSync)
        {
            await FinishAsync(row, "skipped", "OutlookSyncOff", ct);
            return;
        }
        var item = await ItemAsync(row, ct);
        if (item is null)
        {
            await FinishAsync(row, "skipped", "CalendarItemUnavailable", ct);
            return;
        }

        try
        {
            var identity = new MicrosoftIdentity(row.UserId, connection.Issuer, connection.Subject);
            var link = await accounts.UseAsync(identity, MicrosoftScopes.WriteCalendar, null, async (_, token, cancel) =>
            {
                using var created = await graph.RequestAsync(HttpMethod.Post, "me/calendar/events", token, item.Body, cancel);
                if (MicrosoftGraphClient.Text(created.RootElement, "id") is not { Length: > 0 })
                    throw new MicrosoftGraphException(503, "MicrosoftWriteUnknown");
                return SafeLink(MicrosoftGraphClient.Text(created.RootElement, "webLink"));
            }, ct);
            row.Status = "synced";
            row.Code = null;
            row.WebLink = link;
            row.LeaseUntil = null;
            row.CompletedAt = clock.GetUtcNow();
            db.Activities.Add(new ActivityEvent
            {
                WorkspaceId = row.WorkspaceId,
                MeetingId = row.MeetingId,
                ActorUserId = row.UserId,
                OutcomeId = item.OutcomeId,
                OutcomeRevisionId = item.OutcomeRevisionId,
                CorrelationId = row.Id.ToString("D"),
                Action = "OutlookCalendarSynced",
                OccurredAt = clock.GetUtcNow()
            });
            await db.SaveChangesAsync(ct);
        }
        catch (MicrosoftGraphException error)
        {
            // The transactionId makes a repeated POST of the same row safe, so transient failures are retried.
            if (error.Status == 503 && error.Code != "MicrosoftGraphDisabled" && row.Attempts < MaxAttempts)
            {
                row.Status = "pending";
                row.Code = error.Code;
                row.LeaseUntil = null;
                row.AvailableAt = clock.GetUtcNow().AddSeconds(10 * Math.Pow(2, row.Attempts - 1));
                await db.SaveChangesAsync(ct);
            }
            else await FinishAsync(row, "failed", error.Code, ct);
        }
    }

    private async Task FinishAsync(OutlookCalendarSync row, string status, string code, CancellationToken ct)
    {
        row.Status = status;
        row.Code = code;
        row.LeaseUntil = null;
        row.CompletedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
    }

    private async Task<CalendarItem?> ItemAsync(OutlookCalendarSync row, CancellationToken ct)
    {
        var meeting = await db.Meetings.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == row.MeetingId && x.WorkspaceId == row.WorkspaceId && x.ArchivedAt == null, ct);
        if (meeting is null) return null;
        var workspace = await db.Workspaces.Where(x => x.Id == row.WorkspaceId).Select(x => x.Name).SingleAsync(ct);
        var origin = options.Value.FrontendOrigin.TrimEnd('/');
        var meetingLink = origin.Length == 0 ? null : $"{origin}/app/workspaces/{row.WorkspaceId:D}/meetings/{meeting.Id:D}";

        if (row.ItemKind == OutlookCalendarSync.MeetingItem)
        {
            if (meeting.HeldAt is not { } held || meeting.OutlookSourceKey is not null) return null;
            var text = Lines($"Meeting scheduled in the TeamTrace workspace \"{workspace}\".",
                meeting.TeamsJoinUrl is { } teams ? "Join in Microsoft Teams: " + teams : null,
                meetingLink is null ? null : "Open in TeamTrace: " + meetingLink,
                "Added automatically by TeamTrace. No invitations were sent.");
            var start = held.UtcDateTime;
            return new(Event(Cap(meeting.Title), text, row.Id, false,
                new { dateTime = Stamp(start), timeZone = "UTC" },
                new { dateTime = Stamp(start.AddHours(1)), timeZone = "UTC" }), null, null);
        }

        var outcome = await db.Outcomes.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == row.ItemId && x.WorkspaceId == row.WorkspaceId && x.MeetingId == meeting.Id, ct);
        if (outcome is not { Kind: OutcomeKind.Task, ReviewStatus: ReviewStatus.Confirmed }) return null;
        var revision = await db.OutcomeRevisions.AsNoTracking().Where(x => x.OutcomeId == outcome.Id)
            .OrderByDescending(x => x.RevisionNo).FirstAsync(ct);
        if (revision.DueDate is not { } due) return null;
        var owner = await (from m in db.Members
                           where m.Id == revision.OwnerMemberId && m.WorkspaceId == row.WorkspaceId
                           join u in db.Users on m.UserId equals u.Id
                           select u.DisplayName).FirstOrDefaultAsync(ct);
        var zone = WindowsZone(meeting.TimeZone);
        var body = Lines(revision.Body, "",
            "Meeting: " + meeting.Title,
            "Workspace: " + workspace,
            owner is { Length: > 0 } ? "Owner: " + owner : null,
            meetingLink is null ? null : "Open in TeamTrace: " + meetingLink + "/outcomes/" + outcome.Id.ToString("D"),
            "Added automatically by TeamTrace after the task was confirmed.");
        return new(Event(Cap("Task due: " + revision.Title), body, row.Id, true,
            new { dateTime = Midnight(due), timeZone = zone },
            new { dateTime = Midnight(due.AddDays(1)), timeZone = zone }),
            outcome.Id, revision.Id);
    }

    private static object Event(string subject, string body, Guid transaction, bool allDay, object start, object end) => new
    {
        subject,
        body = new { contentType = "Text", content = body },
        isAllDay = allDay,
        showAs = allDay ? "free" : "busy",
        start,
        end,
        transactionId = transaction.ToString("D")
    };

    // Graph accepts Windows time zone names everywhere; IANA names are converted when possible.
    internal static string WindowsZone(string zone) =>
        TimeZoneInfo.TryConvertIanaIdToWindowsId(zone, out var windows) ? windows : zone;

    internal static string? SafeLink(string? link) =>
        Uri.TryCreate(link, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort &&
        uri.UserInfo.Length == 0 && OutlookHosts.Contains(uri.Host, StringComparer.OrdinalIgnoreCase) && link!.Length <= 2048
            ? uri.AbsoluteUri : null;

    private static string Midnight(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "T00:00:00";
    private static string Stamp(DateTime value) => value.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
    private static string Cap(string value) => value.Length <= 255 ? value : value[..255];
    private static string Lines(params string?[] lines) => string.Join("\n", lines.Where(x => x is not null));

    private sealed record CalendarItem(object Body, Guid? OutcomeId, Guid? OutcomeRevisionId);
}
