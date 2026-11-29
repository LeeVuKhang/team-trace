using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Options;
using TeamTrace.Application.Handoff;
using TeamTrace.Domain.Handoff;
using TeamTrace.Infrastructure.Handoff;

namespace TeamTrace.Api.IntegrationTests;

public sealed class JiraHandoffTests
{
    private sealed class Monitor(HandoffOptions value) : IOptionsMonitor<HandoffOptions>
    {
        public HandoffOptions CurrentValue => value;
        public HandoffOptions Get(string? name) => value;
        public IDisposable? OnChange(Action<HandoffOptions, string?> listener) => null;
    }
    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => send(request, cancellationToken);
    }
    private static (HandoffTargets Targets, HandoffClaim Claim, JiraTarget Target) Setup()
    {
        var workspace = Guid.NewGuid(); var member = Guid.NewGuid(); var revision = Guid.NewGuid();
        var target = new JiraTarget { Reference = "test", WorkspaceId = workspace, BaseUrl = "https://fixture.atlassian.net", ProjectId = "10000", IssueTypeId = "10001", AllowUnassigned = true, Email = "test@example.test", ApiToken = "synthetic-test-token" };
        var targets = new HandoffTargets(new Monitor(new() { Targets = [target] }));
        return (targets, new(Guid.NewGuid(), Guid.NewGuid(), workspace, targets.Create(workspace, Guid.NewGuid(), "test", DateTimeOffset.UtcNow),
            new("Reviewed title", "Synthetic text <script>not HTML</script>", null, null, "10000", "10001", revision, member)), target);
    }
    [Theory]
    [InlineData(201, "{\"id\":\"10001\",\"key\":\"TEST-1\",\"self\":\"https://evil.test\"}", HandoffStatus.Succeeded)]
    [InlineData(201, "{}", HandoffStatus.Unknown)]
    [InlineData(201, "invalid", HandoffStatus.Unknown)]
    [InlineData(400, "{}", HandoffStatus.Failed)]
    [InlineData(401, "{}", HandoffStatus.Failed)]
    [InlineData(403, "{}", HandoffStatus.Failed)]
    [InlineData(429, "{}", HandoffStatus.Unknown)]
    [InlineData(500, "{}", HandoffStatus.Unknown)]
    [InlineData(302, "{}", HandoffStatus.Unknown)]
    public async Task CreateUsesExactStoredAdfPayloadAndClassifiesAmbiguity(int status, string responseBody, HandoffStatus expected)
    {
        var (targets, claim, _) = Setup();
        using var handler = new Handler(async (request, ct) =>
        {
            Assert.Equal("https://fixture.atlassian.net/rest/api/3/issue", request.RequestUri!.AbsoluteUri); Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("Basic", request.Headers.Authorization!.Scheme);
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct)); var fields = json.RootElement.GetProperty("fields");
            Assert.Equal(claim.Payload.Title, fields.GetProperty("summary").GetString()); Assert.Equal(JsonValueKind.Null, fields.GetProperty("assignee").ValueKind);
            Assert.False(fields.TryGetProperty("duedate", out _)); Assert.Equal("doc", fields.GetProperty("description").GetProperty("type").GetString());
            Assert.Equal(claim.Id, json.RootElement.GetProperty("properties")[0].GetProperty("value").GetProperty("handoffId").GetGuid());
            Assert.DoesNotContain("synthetic-test-token", await request.Content.ReadAsStringAsync(ct));
            return new((HttpStatusCode)status) { Content = new StringContent(responseBody) };
        });
        using var http = new HttpClient(handler); var result = await new JiraCloudAdapter(http, targets).CreateAsync(claim, default); Assert.Equal(expected, result.Status);
        if (expected == HandoffStatus.Succeeded) Assert.Equal("https://fixture.atlassian.net/browse/TEST-1", result.ExternalUrl);
    }
    [Fact]
    public async Task SameProjectIdentifiersInDifferentSitesUseTheSelectedOriginAndCredentials()
    {
        var (_, claim, first) = Setup();
        var second = new JiraTarget
        {
            Reference = "second-site",
            WorkspaceId = first.WorkspaceId,
            BaseUrl = "https://operations-fixture.atlassian.net",
            ProjectId = first.ProjectId,
            IssueTypeId = first.IssueTypeId,
            AllowUnassigned = true,
            Email = "operations@example.test",
            ApiToken = "synthetic-operations-token"
        };
        var targets = new HandoffTargets(new Monitor(new() { Targets = [first, second] }));
        var received = new List<(string Origin, string Credentials)>();
        using var http = new HttpClient(new Handler((request, _) =>
        {
            var origin = request.RequestUri!.GetLeftPart(UriPartial.Authority);
            var credentials = request.Headers.Authorization!.Parameter!;
            received.Add((origin, credentials));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Created)
            {
                Content = JsonContent(new { id = "10001", key = "TEST-1" })
            });
        }));
        var adapter = new JiraCloudAdapter(http, targets);
        foreach (var entry in new[] { first, second })
        {
            var selected = targets.Create(claim.WorkspaceId, Guid.NewGuid(), entry.Reference, DateTimeOffset.UtcNow);
            var result = await adapter.CreateAsync(claim with { Connection = selected }, default);
            Assert.Equal(HandoffStatus.Succeeded, result.Status);
            Assert.Equal(entry.BaseUrl + "/browse/TEST-1", result.ExternalUrl);
        }
        Assert.Equal(new[] { first.BaseUrl, second.BaseUrl }, received.Select(x => x.Origin));
        Assert.Equal(new[] { first, second }.Select(x =>
            Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(x.Email + ":" + x.ApiToken))),
            received.Select(x => x.Credentials));
    }

    [Fact]
    public async Task TimeoutOrResetAfterCreateStaysUnknown()
    {
        var (targets, claim, _) = Setup();
        using var handler = new Handler((_, _) => throw new HttpRequestException("Injected reset after server may have created an issue"));
        using var http = new HttpClient(handler); Assert.Equal(HandoffStatus.Unknown, (await new JiraCloudAdapter(http, targets).CreateAsync(claim, default)).Status);
    }
    [Theory]
    [InlineData("http://fixture.atlassian.net")]
    [InlineData("https://localhost")]
    [InlineData("https://fixture.atlassian.net.evil.test")]
    [InlineData("https://user:secret@fixture.atlassian.net")]
    [InlineData("https://fixture.atlassian.net:8443")]
    [InlineData("https://fixture.atlassian.net/path")]
    public void TargetsRejectUntrustedUrlsAndScopeSecretReferences(string url)
    {
        Assert.False(HandoffTargets.TrustedUrl(url)); var (targets, claim, _) = Setup();
        Assert.Empty(targets.List(Guid.NewGuid())); Assert.Throws<HandoffException>(() => targets.Create(Guid.NewGuid(), Guid.NewGuid(), "test", DateTimeOffset.UtcNow));
        Assert.Throws<HandoffException>(() => targets.Resolve(new IntegrationConnection { WorkspaceId = claim.WorkspaceId, TargetReference = "test", BaseUrl = url, ProjectId = "10000", IssueTypeId = "10001" }, true));
    }
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CandidateMustMatchServerFetchedProjectAndExactCorrelation(bool valid)
    {
        var (targets, claim, _) = Setup();
        using var handler = new Handler((request, _) =>
        {
            Assert.Equal(HttpMethod.Get, request.Method); Assert.Contains("/issue/TEST-1?", request.RequestUri!.AbsoluteUri);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent(new { id = "10001", key = "TEST-1", fields = new { project = new { id = valid ? "10000" : "999" }, issuetype = new { id = "10001" } }, properties = new Dictionary<string, object> { ["teamtrace.handoff"] = new { handoffId = claim.Id, workspaceId = claim.WorkspaceId, revisionId = claim.Payload.RevisionId } } }) });
        });
        using var http = new HttpClient(handler); var result = await new JiraCloudAdapter(http, targets).ReconcileAsync(claim, "TEST-1", default);
        Assert.Equal(valid ? HandoffStatus.Succeeded : HandoffStatus.Unknown, result.Status);
    }
    [Fact]
    public async Task EmptyEventuallyConsistentSearchNeverProvesNotCreated()
    {
        var (targets, claim, _) = Setup();
        using var handler = new Handler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"issues\":[],\"isLast\":true}") }));
        using var http = new HttpClient(handler); Assert.Equal(HandoffStatus.Unknown, (await new JiraCloudAdapter(http, targets).ReconcileAsync(claim, null, default)).Status);
    }
    [Fact]
    public async Task MissingCredentialsAndUnmappedAssigneeNeverSend()
    {
        var (targets, claim, target) = Setup(); target.ApiToken = "";
        using var handler = new Handler((_, _) => throw new InvalidOperationException("Must not send")); using var http = new HttpClient(handler);
        Assert.Equal(HandoffStatus.Failed, (await new JiraCloudAdapter(http, targets).CreateAsync(claim, default)).Status);
        target.ApiToken = "synthetic-test-only"; target.AllowUnassigned = false;
        Assert.Throws<HandoffException>(() => targets.Snapshot(claim.Connection, claim.Payload.OwnerMemberId, "Title", "Body", null, claim.Payload.RevisionId));
    }
    private static StringContent JsonContent(object value) => new(JsonSerializer.Serialize(value), System.Text.Encoding.UTF8, "application/json");
}
