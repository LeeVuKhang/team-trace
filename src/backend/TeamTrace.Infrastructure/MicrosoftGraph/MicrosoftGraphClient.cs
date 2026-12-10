using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;
using TeamTrace.Application.MicrosoftGraph;

namespace TeamTrace.Infrastructure.MicrosoftGraph;

public sealed class MicrosoftGraphClient(HttpClient http, IOptions<MicrosoftGraphOptions> configured)
{
    internal async Task<RefreshedTokens> RefreshAsync(string refresh, CancellationToken ct)
    {
        var settings = configured.Value;
        using var body = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token",
            ["client_id"] = settings.ClientId,
            ["client_secret"] = settings.ClientSecret,
            ["refresh_token"] = refresh
        });
        using var request = new HttpRequestMessage(HttpMethod.Post,
            $"https://login.microsoftonline.com/{(settings.AnyTenant ? "common" : settings.TenantId.ToString("D"))}/oauth2/v2.0/token")
        { Content = body };
        using var response = await SendAsync(request, false, ct);
        if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized)
        {
            using var error = await ReadAsync(response, false, ct);
            if (Text(error.RootElement, "error") is "invalid_grant" or "interaction_required")
                throw new MicrosoftGraphException(409, "MicrosoftReconnectRequired");
        }

        if (!response.IsSuccessStatusCode) throw new MicrosoftGraphException(503, "MicrosoftUnavailable");
        using var json = await ReadAsync(response, false, ct);
        var access = Text(json.RootElement, "access_token");
        if (string.IsNullOrWhiteSpace(access) || !json.RootElement.TryGetProperty("expires_in", out var expiry) ||
            !expiry.TryGetInt32(out var lifetime) || lifetime is < 1 or > 86400)
            throw new MicrosoftGraphException(503, "MicrosoftUnavailable");
        return new(access, Text(json.RootElement, "refresh_token"), lifetime, Text(json.RootElement, "scope"));
    }

    internal async Task<JsonDocument> RequestAsync(HttpMethod method, string path, string access, object? value,
        CancellationToken ct)
    {
        var uri = new Uri(new Uri("https://graph.microsoft.com/v1.0/"), path);
        if (uri.Scheme != "https" || uri.Host != "graph.microsoft.com" || !uri.IsDefaultPort ||
            uri.UserInfo.Length != 0 || !uri.AbsolutePath.StartsWith("/v1.0/me/", StringComparison.Ordinal))
            throw new MicrosoftGraphException(422, "InvalidMicrosoftTarget");
        var write = method == HttpMethod.Post;
        if (write && uri.AbsolutePath is not ("/v1.0/me/mailFolders/drafts/messages" or "/v1.0/me/calendar/events"))
            throw new MicrosoftGraphException(422, "InvalidMicrosoftTarget");
        using var request = new HttpRequestMessage(method, uri);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
        request.Headers.TryAddWithoutValidation("Prefer", "IdType=\"ImmutableId\", outlook.timezone=\"UTC\"");
        if (value is not null) request.Content = JsonContent.Create(value);
        using var response = await SendAsync(request, write, ct);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
            throw new MicrosoftGraphException(409, "MicrosoftReconnectRequired");
        if (response.StatusCode == HttpStatusCode.Forbidden)
            throw new MicrosoftGraphException(403, "MicrosoftPermissionRequired");
        if (response.StatusCode == HttpStatusCode.NotFound)
            throw new MicrosoftGraphException(404, "MicrosoftItemUnavailable");
        if (!response.IsSuccessStatusCode)
            throw new MicrosoftGraphException(503, write ? "MicrosoftWriteUnknown" : "MicrosoftUnavailable");
        return await ReadAsync(response, write, ct);
    }

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, bool write, CancellationToken ct)
    {
        try { return await http.SendAsync(request, ct); }
        catch (HttpRequestException) { throw Unavailable(write); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw Unavailable(write); }
    }

    private static async Task<JsonDocument> ReadAsync(HttpResponseMessage response, bool write, CancellationToken ct)
    {
        try { return await response.Content.ReadFromJsonAsync<JsonDocument>(ct) ?? throw Unavailable(write); }
        catch (JsonException) { throw Unavailable(write); }
        catch (IOException) { throw Unavailable(write); }
    }

    private static MicrosoftGraphException Unavailable(bool write) =>
        new(503, write ? "MicrosoftWriteUnknown" : "MicrosoftUnavailable");

    internal static string? Text(JsonElement json, string name) =>
        json.ValueKind == JsonValueKind.Object && json.TryGetProperty(name, out var item) &&
        item.ValueKind == JsonValueKind.String ? item.GetString() : null;

    internal sealed record RefreshedTokens(string Access, string? Refresh, int Lifetime, string? Scope);
}
