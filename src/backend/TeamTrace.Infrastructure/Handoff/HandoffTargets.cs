using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using TeamTrace.Application.Handoff;
using TeamTrace.Domain.Handoff;

namespace TeamTrace.Infrastructure.Handoff;

public sealed class HandoffOptions
{
    public int LeaseSeconds { get; set; } = 120;
    public int HeartbeatSeconds { get; set; } = 20;
    public int TimeoutSeconds { get; set; } = 30;
    public int MaxAttempts { get; set; } = 3;
    public List<JiraTarget> Targets { get; set; } = [];
    public JiraOAuthOptions JiraOAuth { get; set; } = new();
}
public sealed class JiraTarget
{
    public string Reference { get; set; } = "";
    public Guid WorkspaceId { get; set; }
    public string BaseUrl { get; set; } = "";
    public string ProjectId { get; set; } = "";
    public string IssueTypeId { get; set; } = "";
    public bool AllowUnassigned { get; set; }
    // Deployment-owned references, never accepted as arbitrary secret names from HTTP callers.
    public string Email { get; set; } = "";
    public string ApiToken { get; set; } = "";
    public Dictionary<string, string> Assignees { get; set; } = [];
    internal Guid? CloudId { get; init; }
    internal string? AccessToken { get; set; }
}
public sealed class HandoffTargets(IOptionsMonitor<HandoffOptions> options) : IHandoffTargets
{
    public static bool TrustedUrl(string value) => Uri.TryCreate(value, UriKind.Absolute, out var u) && u.Scheme == "https" && u.IsDefaultPort
        && string.IsNullOrEmpty(u.UserInfo) && string.IsNullOrEmpty(u.Query) && string.IsNullOrEmpty(u.Fragment)
        && u.AbsolutePath == "/" && Regex.IsMatch(u.Host, @"\A[a-z0-9][a-z0-9-]*\.atlassian\.net\z", RegexOptions.CultureInvariant);
    public static bool Valid(JiraTarget t) => t.WorkspaceId != Guid.Empty && Regex.IsMatch(t.Reference, @"\A[a-zA-Z0-9_-]{1,100}\z", RegexOptions.CultureInvariant)
        && TrustedUrl(t.BaseUrl) && Regex.IsMatch(t.ProjectId, @"\A[0-9]{1,30}\z", RegexOptions.CultureInvariant)
        && Regex.IsMatch(t.IssueTypeId, @"\A[0-9]{1,30}\z", RegexOptions.CultureInvariant)
        && t.Assignees.All(x => Guid.TryParse(x.Key, out _) && !string.IsNullOrWhiteSpace(x.Value) && x.Value.Length <= 128);
    private IEnumerable<JiraTarget> Scoped(Guid workspace) => options.CurrentValue.Targets.Where(t => t.WorkspaceId == workspace && Valid(t));
    public IReadOnlyList<TargetView> List(Guid workspace) => Scoped(workspace).Select(t => new TargetView(t.Reference, t.BaseUrl.TrimEnd('/'), t.ProjectId, t.IssueTypeId, t.AllowUnassigned)).ToArray();
    public IntegrationConnection Create(Guid workspace, Guid user, string reference, DateTimeOffset now)
    {
        var t = Scoped(workspace).SingleOrDefault(x => x.Reference == reference) ?? throw new HandoffException(503, "DestinationUnavailable");
        return new() { WorkspaceId = workspace, CreatedByUserId = user, CreatedAt = now, TargetReference = t.Reference, BaseUrl = t.BaseUrl.TrimEnd('/'), ProjectId = t.ProjectId, IssueTypeId = t.IssueTypeId };
    }
    public JiraTarget Resolve(IntegrationConnection c, bool requireCredentials)
    {
        if (c.JiraCloudId is { } cloudId)
        {
            if (!options.CurrentValue.JiraOAuth.IsConfigured || string.IsNullOrEmpty(c.JiraOAuthGrant))
                throw new HandoffException(503, "JiraReconnectRequired");
            return new()
            {
                CloudId = cloudId,
                BaseUrl = c.BaseUrl,
                ProjectId = c.ProjectId,
                IssueTypeId = c.IssueTypeId,
                AllowUnassigned = true
            };
        }
        var t = Scoped(c.WorkspaceId).SingleOrDefault(x => x.Reference == c.TargetReference && x.BaseUrl.TrimEnd('/') == c.BaseUrl && x.ProjectId == c.ProjectId && x.IssueTypeId == c.IssueTypeId)
            ?? throw new HandoffException(503, "DestinationUnavailable");
        if (requireCredentials && (string.IsNullOrWhiteSpace(t.Email) || t.Email.Contains(':', StringComparison.Ordinal) || string.IsNullOrWhiteSpace(t.ApiToken))) throw new HandoffException(503, "CredentialsUnavailable");
        return t;
    }
    public HandoffPayload Snapshot(IntegrationConnection connection, Guid member, string title, string body, DateOnly? due, Guid revision)
    {
        var t = Resolve(connection, true);
        t.Assignees.TryGetValue(member.ToString(), out var assignee);
        if (assignee is null && !t.AllowUnassigned) throw new HandoffException(422, "AssigneeMappingRequired");
        // Jira summary has a tighter bound than TeamTrace titles. Do not silently truncate reviewed content.
        if (title.Length > 255) throw new HandoffException(422, "DestinationTitleTooLong");
        return new(title, body, due, assignee, t.ProjectId, t.IssueTypeId, revision, member);
    }
}
