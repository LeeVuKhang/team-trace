using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using TeamTrace.Application.Abstractions.Integrations;
using TeamTrace.Application.Handoff;
using TeamTrace.Domain.Handoff;

namespace TeamTrace.Infrastructure.Handoff;

// Jira create has no assumed idempotency guarantee. Ambiguous outcomes are never blindly retried.
public sealed class JiraCloudAdapter(HttpClient http, HandoffTargets targets, IServiceScopeFactory? scopes = null) : ITaskDestinationAdapter
{
    public string Provider => "jira-cloud";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly string[] SearchFields = ["key"];
    private static string Marker(Guid id) => "teamtrace-" + id.ToString("N");
    private static DestinationResult Unknown(string code) => new(HandoffStatus.Unknown, code);
    private static bool Key(string? key) => key is not null && Regex.IsMatch(key, @"\A[A-Z][A-Z0-9_]{0,99}-[1-9][0-9]{0,29}\z", RegexOptions.CultureInvariant);
    private static HttpRequestMessage Request(JiraTarget t, HttpMethod method, string path, object? body = null)
    {
        var request = new HttpRequestMessage(method, t.CloudId is { } id ? JiraOAuthClient.ApiUrl(id, path) : t.BaseUrl.TrimEnd('/') + path);
        request.Headers.Authorization = t.CloudId is null
            ? new("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(t.Email + ":" + t.ApiToken)))
            : new("Bearer", t.AccessToken);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (body is not null) request.Content = JsonContent.Create(body, options: Json);
        return request;
    }
    internal static async Task<JsonDocument> Read(HttpResponseMessage response, CancellationToken ct)
    {
        const int maximum = 65536;
        if (response.Content.Headers.ContentLength > maximum) throw new JsonException();
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var bytes = new MemoryStream(); var buffer = new byte[4096]; int count;
        while ((count = await stream.ReadAsync(buffer, ct)) != 0)
        { if (bytes.Length + count > maximum) throw new JsonException(); await bytes.WriteAsync(buffer.AsMemory(0, count), ct); }
        return JsonDocument.Parse(bytes.ToArray(), new JsonDocumentOptions { MaxDepth = 32 });
    }
    private async Task<JiraTarget> Authenticate(IntegrationConnection connection, CancellationToken ct)
    {
        var target = targets.Resolve(connection, true);
        if (target.CloudId is not null)
        {
            await using var scope = scopes!.CreateAsyncScope();
            target.AccessToken = await scope.ServiceProvider.GetRequiredService<JiraOAuthGrants>().AccessTokenAsync(connection, ct);
        }
        return target;
    }
    public async Task<DestinationResult> CreateAsync(HandoffClaim claim, CancellationToken ct)
    {
        JiraTarget target;
        try { target = await Authenticate(claim.Connection, ct); }
        catch (HandoffException e) { return new(HandoffStatus.Failed, e.Code); }
        var p = claim.Payload;
        if (p.ProjectId != target.ProjectId || p.IssueTypeId != target.IssueTypeId) return new(HandoffStatus.Failed, "DestinationChanged");
        // Project-specific assignment policy is deployment-verified; explicit null never means Jira's default assignee.
        if (p.AssigneeId is null && !target.AllowUnassigned) return new(HandoffStatus.Failed, "AssigneeMappingRequired");
        target.Assignees.TryGetValue(p.OwnerMemberId.ToString(), out var currentAssignee);
        if (currentAssignee != p.AssigneeId) return new(HandoffStatus.Failed, "AssigneeMappingChanged");
        var fields = new Dictionary<string, object?>
        {
            ["project"] = new { id = p.ProjectId },
            ["issuetype"] = new { id = p.IssueTypeId },
            ["summary"] = p.Title,
            ["description"] = new { type = "doc", version = 1, content = new[] { new { type = "paragraph", content = new[] { new { type = "text", text = p.Body } } } } },
            ["labels"] = new[] { Marker(claim.Id) }
        };
        if (target.CloudId is null) fields["assignee"] = p.AssigneeId is null ? null : new { accountId = p.AssigneeId };
        if (p.DueDate is not null) fields["duedate"] = p.DueDate.Value.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        using var request = Request(target, HttpMethod.Post, "/rest/api/3/issue", new { fields, properties = new[] { new { key = "teamtrace.handoff", value = new { handoffId = claim.Id, workspaceId = claim.WorkspaceId, revisionId = p.RevisionId } } } });
        try
        {
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound or HttpStatusCode.UnprocessableEntity)
                return new(HandoffStatus.Failed, "JiraRejected" + (int)response.StatusCode);
            if (response.StatusCode != HttpStatusCode.Created) return Unknown("JiraCreateAmbiguous");
            using var json = await Read(response, ct); var root = json.RootElement;
            if (!root.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.String || !Regex.IsMatch(id.GetString()!, @"\A[0-9]{1,30}\z", RegexOptions.CultureInvariant)
                || !root.TryGetProperty("key", out var key) || key.ValueKind != JsonValueKind.String || !Key(key.GetString())) return Unknown("JiraInvalidCreateResponse");
            return new(HandoffStatus.Succeeded, ExternalId: id.GetString(), ExternalUrl: target.BaseUrl.TrimEnd('/') + "/browse/" + key.GetString());
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException or IOException) { return Unknown("JiraCreateAmbiguous"); }
    }
    public async Task<DestinationResult> ReconcileAsync(HandoffClaim claim, string? candidateKey, CancellationToken ct)
    {
        JiraTarget target;
        try { target = await Authenticate(claim.Connection, ct); }
        catch (HandoffException e) { return Unknown(e.Code); }
        if (candidateKey is not null && !Key(candidateKey)) return Unknown("InvalidCandidateKey");
        try
        {
            var keys = new List<string>();
            if (candidateKey is not null) keys.Add(candidateKey);
            else
            {
                using var search = Request(target, HttpMethod.Post, "/rest/api/3/search/jql", new { jql = $"project = {target.ProjectId} AND labels = \"{Marker(claim.Id)}\"", maxResults = 2, fields = SearchFields });
                using var response = await http.SendAsync(search, HttpCompletionOption.ResponseHeadersRead, ct);
                if (!response.IsSuccessStatusCode) return Unknown("JiraLookupUnavailable");
                using var json = await Read(response, ct);
                if (!json.RootElement.TryGetProperty("issues", out var issues) || issues.ValueKind != JsonValueKind.Array || issues.GetArrayLength() != 1
                    || json.RootElement.TryGetProperty("nextPageToken", out var next) && next.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(next.GetString())) return Unknown("JiraLookupInconclusive");
                var issue = issues[0];
                if (!issue.TryGetProperty("key", out var key) || key.ValueKind != JsonValueKind.String || !Key(key.GetString())) return Unknown("JiraLookupInconclusive");
                keys.Add(key.GetString()!);
            }
            using var request = Request(target, HttpMethod.Get, "/rest/api/3/issue/" + Uri.EscapeDataString(keys[0]) + "?fields=project,issuetype,labels&properties=teamtrace.handoff");
            using var verified = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!verified.IsSuccessStatusCode) return Unknown("JiraLookupUnavailable");
            using var proof = await Read(verified, ct); var root = proof.RootElement; var p = claim.Payload;
            var property = root.GetProperty("properties").GetProperty("teamtrace.handoff"); var fields = root.GetProperty("fields");
            var id = root.GetProperty("id").GetString(); var keyValue = root.GetProperty("key").GetString();
            if (property.GetProperty("handoffId").GetGuid() != claim.Id || property.GetProperty("workspaceId").GetGuid() != claim.WorkspaceId
                || property.GetProperty("revisionId").GetGuid() != p.RevisionId || fields.GetProperty("project").GetProperty("id").GetString() != p.ProjectId
                || fields.GetProperty("issuetype").GetProperty("id").GetString() != p.IssueTypeId || !Key(keyValue) || keyValue != keys[0]
                || id is null || !Regex.IsMatch(id, @"\A[0-9]{1,30}\z", RegexOptions.CultureInvariant)) return Unknown("JiraReferenceNotVerified");
            return new(HandoffStatus.Succeeded, ExternalId: id, ExternalUrl: target.BaseUrl.TrimEnd('/') + "/browse/" + keyValue);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException or IOException or KeyNotFoundException or InvalidOperationException or FormatException) { return Unknown("JiraLookupInconclusive"); }
    }
}
