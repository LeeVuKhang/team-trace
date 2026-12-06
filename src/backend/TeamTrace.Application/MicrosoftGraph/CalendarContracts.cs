namespace TeamTrace.Application.MicrosoftGraph;

public sealed record OutlookOccurrence(string Id, string CalendarKey, string Version, string Subject, DateTimeOffset StartsAt,
    DateTimeOffset EndsAt, string? TeamsJoinUrl);
public sealed record OutlookPage(Guid ConnectionId, IReadOnlyList<OutlookOccurrence> Events, string? Next);
public sealed record OutlookImport(Guid MeetingId, bool AlreadyImported);

public interface IOutlookCalendar
{
    Task<OutlookPage> ListAsync(MicrosoftIdentity identity, Guid workspace, DateTimeOffset start, DateTimeOffset rangeEnd,
        Guid? expectedConnection, string? nextPage, CancellationToken ct);
    Task<OutlookImport> ImportAsync(MicrosoftIdentity identity, Guid workspace, Guid connection, OutlookOccurrence occurrence,
        string timeZone, CancellationToken ct);
}
