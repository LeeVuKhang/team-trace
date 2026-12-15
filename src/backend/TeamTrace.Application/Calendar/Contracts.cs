namespace TeamTrace.Application.Calendar;

/// <summary>
/// One entry on the workspace calendar: a scheduled meeting (StartsAt) or a confirmed task (DueDate).
/// OutlookStatus describes only the signed-in user's own automatic Outlook entry; null means none was queued.
/// </summary>
public sealed record TeamCalendarItem(string Kind, Guid Id, Guid MeetingId, string Title, string MeetingTitle,
    DateTimeOffset? StartsAt, DateOnly? DueDate, string TimeZone, string? OwnerName, bool AssignedToMe,
    string? TeamsJoinUrl, string? OutlookStatus, string? OutlookLink);

public sealed record TeamCalendar(DateOnly From, DateOnly To, bool OutlookAutoSync, IReadOnlyList<TeamCalendarItem> Items);

public interface ITeamCalendar
{
    Task<TeamCalendar> ReadAsync(Guid user, Guid workspace, DateOnly firstDay, DateOnly lastDay, CancellationToken ct);
}
