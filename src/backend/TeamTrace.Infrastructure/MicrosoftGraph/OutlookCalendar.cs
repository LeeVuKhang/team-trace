using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TeamTrace.Application.Intake;
using TeamTrace.Application.MicrosoftGraph;
using TeamTrace.Infrastructure.Intake;

namespace TeamTrace.Infrastructure.MicrosoftGraph;

public sealed class OutlookCalendar(MicrosoftAccountStore accounts, MicrosoftGraphClient graph,
    IWorkspaceAuthorization authorization, IntakeService intake) : IOutlookCalendar
{
    private const string Fields = "id,iCalUId,changeKey,subject,start,end,isCancelled,type,onlineMeeting";
    private const string ListPath = "me/calendar/calendarView";

    public async Task<OutlookPage> ListAsync(MicrosoftIdentity identity, Guid workspace, DateTimeOffset start, DateTimeOffset rangeEnd,
        Guid? expectedConnection, string? nextPage, CancellationToken ct)
    {
        if (rangeEnd <= start || rangeEnd - start > TimeSpan.FromDays(31))
            throw new MicrosoftGraphException(422, "InvalidCalendarRange");
        await authorization.AuthorizeAsync(identity.UserId, workspace, true, false, ct);
        var path = nextPage is null
            ? ListPath + "?startDateTime=" + Uri.EscapeDataString(start.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)) +
              "&endDateTime=" + Uri.EscapeDataString(rangeEnd.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)) +
              "&$top=25&$select=" + Fields
            : VerifyNext(nextPage);
        return await accounts.UseAsync(identity, MicrosoftScopes.ReadCalendar, expectedConnection, async (row, token, cancel) =>
        {
            using var response = await graph.RequestAsync(HttpMethod.Get, path, token, null, cancel);
            if (!response.RootElement.TryGetProperty("value", out var value) || value.ValueKind != JsonValueKind.Array)
                throw new MicrosoftGraphException(503, "MicrosoftUnavailable");
            var events = value.EnumerateArray().Select(Occurrence).OfType<OutlookOccurrence>().ToArray();
            var nextLink = MicrosoftGraphClient.Text(response.RootElement, "@odata.nextLink");
            return new OutlookPage(row.ConnectionId, events, nextLink is null ? null : VerifyNext(nextLink));
        }, ct);
    }

    public async Task<OutlookImport> ImportAsync(MicrosoftIdentity identity, Guid workspace, Guid connection,
        OutlookOccurrence occurrence, string timeZone, CancellationToken ct)
    {
        await authorization.AuthorizeAsync(identity.UserId, workspace, true, false, ct);
        return await accounts.UseAsync(identity, MicrosoftScopes.ReadCalendar, connection, async (row, token, cancel) =>
        {
            using var response = await graph.RequestAsync(HttpMethod.Get,
                "me/events/" + Uri.EscapeDataString(occurrence.Id) + "?$select=" + Fields, token, null, cancel);
            if (Occurrence(response.RootElement) != occurrence)
                throw new MicrosoftGraphException(409, "OutlookEventChanged");
            var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
                row.TenantId.ToString("D") + "|" + occurrence.CalendarKey)));
            return await intake.ImportOutlookMeetingAsync(identity.UserId, workspace,
                new CreateMeeting(occurrence.Subject, occurrence.StartsAt, timeZone), key, occurrence.TeamsJoinUrl, cancel);
        }, ct);
    }

    private static string VerifyNext(string next)
    {
        if (next.Length > 8192 || !Uri.TryCreate(next, UriKind.Absolute, out var uri) ||
            uri.Scheme != "https" || uri.Host != "graph.microsoft.com" || !uri.IsDefaultPort ||
            uri.UserInfo.Length != 0 || uri.Fragment.Length != 0 ||
            !(uri.AbsolutePath.Equals("/v1.0/" + ListPath, StringComparison.OrdinalIgnoreCase) ||
              uri.AbsolutePath.Equals("/v1.0/me/calendarView", StringComparison.OrdinalIgnoreCase)))
            throw new MicrosoftGraphException(503, "InvalidMicrosoftPagination");
        return uri.AbsoluteUri;
    }

    private static OutlookOccurrence? Occurrence(JsonElement json)
    {
        if (json.ValueKind != JsonValueKind.Object || !json.TryGetProperty("isCancelled", out var cancelled) ||
            cancelled.ValueKind != JsonValueKind.False ||
            MicrosoftGraphClient.Text(json, "type") is not ("singleInstance" or "occurrence" or "exception") ||
            MicrosoftGraphClient.Text(json, "id") is not { Length: > 0 and <= 1024 } id ||
            MicrosoftGraphClient.Text(json, "iCalUId") is not { Length: > 0 and <= 1024 } key ||
            MicrosoftGraphClient.Text(json, "changeKey") is not { Length: > 0 and <= 1024 } version ||
            !Date(json, "start", out var start) || !Date(json, "end", out var end) || end <= start)
            return null;
        var title = MicrosoftGraphClient.Text(json, "subject")?.Trim();
        if (string.IsNullOrEmpty(title)) title = "Outlook meeting";
        if (title.Length > 300) title = title[..300];
        var url = json.TryGetProperty("onlineMeeting", out var online) ? TeamsLink(MicrosoftGraphClient.Text(online, "joinUrl")) : null;
        return new(id, key, version, title, start, end, url);
    }

    private static bool Date(JsonElement json, string name, out DateTimeOffset date)
    {
        date = default;
        return json.TryGetProperty(name, out var value) &&
            MicrosoftGraphClient.Text(value, "timeZone") == "UTC" &&
            DateTimeOffset.TryParse(MicrosoftGraphClient.Text(value, "dateTime"), CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out date);
    }

    private static string? TeamsLink(string? link) =>
        link is { Length: <= 2048 } && Uri.TryCreate(link, UriKind.Absolute, out var uri) &&
        uri.Scheme == "https" && uri.Host is "teams.microsoft.com" or "teams.cloud.microsoft" && uri.IsDefaultPort &&
        uri.UserInfo.Length == 0 &&
        (uri.AbsolutePath.StartsWith("/l/meetup-join/", StringComparison.Ordinal) || uri.AbsolutePath.StartsWith("/meet/", StringComparison.Ordinal))
            ? uri.AbsoluteUri : null;
}
