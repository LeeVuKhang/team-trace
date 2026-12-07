using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using TeamTrace.Application.MicrosoftGraph;

namespace TeamTrace.Api.Endpoints;

internal static partial class MicrosoftGraphEndpoints
{
    private static void MapCalendar(WebApplication app)
    {
        var group = app.MapGroup("/api/workspaces/{workspaceId:guid}/outlook").RequireAuthorization();
        group.AddEndpointFilter(ProtectAsync);
        group.MapGet("/events", async (Guid workspaceId, DateTimeOffset start, DateTimeOffset end, string? cursor,
            HttpContext context, IOutlookCalendar calendar, IDataProtectionProvider protection) =>
        {
            var identity = RequireIdentity(context);
            var previous = cursor is null ? null : Read<CalendarCursor>(protection, "cursor", cursor);
            if (previous is not null && (previous.User != identity.UserId || previous.Workspace != workspaceId ||
                previous.Start != start || previous.End != end))
                throw new MicrosoftGraphException(409, "MicrosoftTargetChanged");
            var page = await calendar.ListAsync(identity, workspaceId, start, end, previous?.Connection, previous?.Url, context.RequestAborted);
            return new
            {
                events = page.Events.Select(entry => new
                {
                    entry.Subject,
                    entry.StartsAt,
                    entry.EndsAt,
                    entry.TeamsJoinUrl,
                    selection = Seal(protection, "selection", new CalendarSelection(identity.UserId, workspaceId, page.ConnectionId, entry))
                }),
                nextCursor = page.Next is null ? null : Seal(protection, "cursor",
                    new CalendarCursor(identity.UserId, workspaceId, page.ConnectionId, start, end, page.Next))
            };
        });
        group.MapPost("/import", async (Guid workspaceId, ImportRequest request, HttpContext context, IOutlookCalendar calendar,
            IDataProtectionProvider protection) =>
        {
            var identity = RequireIdentity(context);
            var entry = Read<CalendarSelection>(protection, "selection", request.Selection);
            if (entry.User != identity.UserId || entry.Workspace != workspaceId)
                throw new MicrosoftGraphException(409, "MicrosoftTargetChanged");
            return await calendar.ImportAsync(identity, workspaceId, entry.Connection, entry.Occurrence,
                request.TimeZone, context.RequestAborted);
        });
    }

    private static string Seal<T>(IDataProtectionProvider protection, string purpose, T value) =>
        protection.CreateProtector("TeamTrace.Outlook.v1", purpose).ToTimeLimitedDataProtector()
            .Protect(JsonSerializer.Serialize(value), TimeSpan.FromMinutes(10));

    private static T Read<T>(IDataProtectionProvider protection, string purpose, string? token) where T : class
    {
        if (token is not { Length: > 0 and <= 14000 }) throw new MicrosoftGraphException(422, "InvalidMicrosoftPreview");
        try
        {
            return JsonSerializer.Deserialize<T>(protection.CreateProtector("TeamTrace.Outlook.v1", purpose)
                .ToTimeLimitedDataProtector().Unprotect(token)) ?? throw new MicrosoftGraphException(422, "InvalidMicrosoftPreview");
        }
        catch (CryptographicException) { throw new MicrosoftGraphException(409, "MicrosoftPreviewExpired"); }
        catch (JsonException) { throw new MicrosoftGraphException(422, "InvalidMicrosoftPreview"); }
    }

    private sealed record CalendarCursor(Guid User, Guid Workspace, Guid Connection, DateTimeOffset Start, DateTimeOffset End, string Url);
    private sealed record CalendarSelection(Guid User, Guid Workspace, Guid Connection, OutlookOccurrence Occurrence);
    private sealed record ImportRequest(string Selection, string TimeZone);
}
