using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using TeamTrace.Application.Handoff;

namespace TeamTrace.Infrastructure.Handoff;

public sealed class JiraOAuthOptions
{
    public string ClientId { get; set; } = "";
    public string ClientSecret { get; set; } = "";
    public string EncryptionKey { get; set; } = "";

    public bool IsConfigured => !string.IsNullOrWhiteSpace(ClientId) && !string.IsNullOrWhiteSpace(ClientSecret)
        && HasEncryptionKey();

    private bool HasEncryptionKey()
    {
        Span<byte> key = stackalloc byte[32];
        return Convert.TryFromBase64String(EncryptionKey, key, out var length) && length == key.Length;
    }
}

public sealed record JiraProjectRequest(string Site, string ProjectKey, string IssueType);
internal sealed record JiraOAuthTokens(string Access, string Refresh, DateTimeOffset ExpiresAt);
internal sealed record JiraOAuthProject(Guid CloudId, string ProjectId, string IssueTypeId);

public sealed class JiraOAuthClient(HttpClient http, IOptionsMonitor<HandoffOptions> options, TimeProvider clock)
{
    private const string Scopes = "read:jira-work write:jira-work offline_access";
    public bool Enabled => options.CurrentValue.JiraOAuth.IsConfigured;
    internal static string ApiUrl(Guid id, string path) => $"https://api.atlassian.com/ex/jira/{id:D}{path}";

    public static JiraProjectRequest Validate(JiraProjectRequest request)
    {
        var site = request.Site?.Trim();
        var key = request.ProjectKey?.Trim().ToUpperInvariant();
        var type = request.IssueType?.Trim();
        if (site is not { Length: <= 253 } || !HandoffTargets.TrustedUrl(site)
            || key is not { Length: <= 100 } || !Regex.IsMatch(key, @"\A[A-Z][A-Z0-9_]*\z", RegexOptions.CultureInvariant)
            || type is not { Length: > 0 and <= 100 })
            throw new HandoffException(422, "JiraInvalidProject");
        return new(new Uri(site).GetLeftPart(UriPartial.Authority), key, type);
    }

    public string AuthorizationUrl(string redirectUri, string state)
    {
        if (!Enabled) throw new HandoffException(503, "JiraOAuthUnavailable");
        return "https://auth.atlassian.com/authorize?audience=api.atlassian.com&response_type=code&prompt=consent"
            + "&client_id=" + Uri.EscapeDataString(options.CurrentValue.JiraOAuth.ClientId)
            + "&scope=" + Uri.EscapeDataString(Scopes)
            + "&redirect_uri=" + Uri.EscapeDataString(redirectUri)
            + "&state=" + Uri.EscapeDataString(state);
    }

    internal Task<JiraOAuthTokens> Exchange(string code, string redirectUri, CancellationToken ct) =>
        Exchange(new() { ["grant_type"] = "authorization_code", ["code"] = code, ["redirect_uri"] = redirectUri }, ct);

    internal Task<JiraOAuthTokens> Refresh(string refreshToken, CancellationToken ct) =>
        Exchange(new() { ["grant_type"] = "refresh_token", ["refresh_token"] = refreshToken }, ct);

    private async Task<JiraOAuthTokens> Exchange(Dictionary<string, string> payload, CancellationToken ct)
    {
        if (!Enabled) throw new HandoffException(503, "JiraOAuthUnavailable");
        var settings = options.CurrentValue.JiraOAuth;
        payload["client_id"] = settings.ClientId;
        payload["client_secret"] = settings.ClientSecret;
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://auth.atlassian.com/oauth/token")
        {
            Content = JsonContent.Create(payload)
        };
        using var json = await Send(request, "JiraReconnectRequired", ct);
        var root = json.RootElement;
        var access = String(root, "access_token");
        var refresh = String(root, "refresh_token");
        if (access is not { Length: > 0 and <= 8192 } || access.Any(c => char.IsControl(c) || char.IsWhiteSpace(c))
            || refresh is not { Length: > 0 and <= 8192 }
            || root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("expires_in", out var expires)
            || expires.ValueKind != JsonValueKind.Number || !expires.TryGetInt32(out var seconds) || seconds is <= 0 or > 86400)
            throw new HandoffException(502, "JiraOAuthUnavailable");
        return new(access, refresh, clock.GetUtcNow().AddSeconds(seconds));
    }

    internal async Task<JiraOAuthProject> Project(JiraProjectRequest project, string access, CancellationToken ct)
    {
        using var resources = await Get("https://api.atlassian.com/oauth/token/accessible-resources", access, "JiraSiteNotGranted", ct);
        if (resources.RootElement.ValueKind != JsonValueKind.Array) throw new HandoffException(502, "JiraOAuthUnavailable");
        var cloudIds = resources.RootElement.EnumerateArray()
            .Where(site => string.Equals(String(site, "url")?.TrimEnd('/'), project.Site, StringComparison.OrdinalIgnoreCase)
                && site.TryGetProperty("scopes", out var scopes) && scopes.ValueKind == JsonValueKind.Array
                && scopes.EnumerateArray().Any(scope => scope.ValueKind == JsonValueKind.String && scope.GetString() == "write:jira-work"))
            .Select(site => Guid.TryParse(String(site, "id"), out var id) ? id : Guid.Empty)
            .Where(id => id != Guid.Empty).Distinct().ToArray();
        if (cloudIds.Length != 1) throw new HandoffException(422, "JiraSiteNotGranted");
        var cloudId = cloudIds[0];
        using var details = await Get(ApiUrl(cloudId, "/rest/api/3/project/" + Uri.EscapeDataString(project.ProjectKey)),
            access, "JiraProjectUnavailable", ct);
        var projectId = String(details.RootElement, "id");
        if (!NumericId(projectId)) throw new HandoffException(502, "JiraOAuthUnavailable");
        for (var offset = 0; offset < 500; offset += 50)
        {
            using var metadata = await Get(ApiUrl(cloudId, $"/rest/api/3/issue/createmeta/{projectId}/issuetypes?startAt={offset}&maxResults=50"),
                access, "JiraProjectUnavailable", ct);
            var root = metadata.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("issueTypes", out var types) || types.ValueKind != JsonValueKind.Array)
                throw new HandoffException(502, "JiraOAuthUnavailable");
            foreach (var type in types.EnumerateArray())
            {
                if (!string.Equals(String(type, "name"), project.IssueType, StringComparison.OrdinalIgnoreCase)
                    || !type.TryGetProperty("subtask", out var subtask) || subtask.ValueKind != JsonValueKind.False) continue;
                var typeId = String(type, "id");
                if (NumericId(typeId)) return new(cloudId, projectId!, typeId!);
            }
            if (types.GetArrayLength() < 50) break;
        }
        throw new HandoffException(422, "JiraIssueTypeUnavailable");
    }

    private async Task<JsonDocument> Get(string url, string access, string failure, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
        return await Send(request, failure, ct);
    }

    private async Task<JsonDocument> Send(HttpRequestMessage request, string failure, CancellationToken ct)
    {
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        try
        {
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
                throw new HandoffException(422, failure);
            if (!response.IsSuccessStatusCode) throw new HandoffException(502, "JiraOAuthUnavailable");
            return await JiraCloudAdapter.Read(response, ct);
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or IOException)
        {
            throw new HandoffException(502, "JiraOAuthUnavailable");
        }
    }

    private static string? String(JsonElement value, string name) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out var property)
            && property.ValueKind == JsonValueKind.String ? property.GetString() : null;

    private static bool NumericId(string? id) =>
        id is { Length: > 0 and <= 30 } && id.All(char.IsAsciiDigit);
}
