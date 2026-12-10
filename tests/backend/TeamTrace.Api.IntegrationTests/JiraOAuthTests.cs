using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TeamTrace.Application.Abstractions.Integrations;
using TeamTrace.Application.Handoff;
using TeamTrace.Domain.Handoff;
using TeamTrace.Domain.Intake;
using TeamTrace.Infrastructure.Handoff;

namespace TeamTrace.Api.IntegrationTests;

public sealed class JiraOAuthTests
{
    private const string Callback = "/api/integrations/jira/oauth/callback";
    private const string Site = "https://fixture.atlassian.net";
    private const string Cloud = "11111111-2222-3333-4444-555555555555";
    private static readonly string[] JiraScopes = ["read:jira-work", "write:jira-work"];

    [Fact]
    public async Task OwnerConnectsViaConsentAndWorkerRefreshesAnEncryptedGrant()
    {
        await using var fixture = await AnalysisFixture.CreateAsync();
        var exchangeCount = 0;
        var refreshCount = 0;
        using var factory = new OidcApiFactory(new Dictionary<string, string?>(fixture.Settings)
        {
            ["Handoff:JiraOAuth:ClientId"] = "synthetic-client",
            ["Handoff:JiraOAuth:ClientSecret"] = "synthetic-secret",
            ["Handoff:JiraOAuth:EncryptionKey"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
        });
        using var host = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.AddHttpClient<JiraOAuthClient>().ConfigurePrimaryHttpMessageHandler(() => new JiraHandler(TokenOrProject));
            services.AddHttpClient<JiraCloudAdapter>().ConfigurePrimaryHttpMessageHandler(() => new JiraHandler(CreateIssue));
        }));
        using var browser = host.CreateClient(new()
        {
            BaseAddress = new Uri(OidcApiFactory.ApiOrigin),
            AllowAutoRedirect = false,
            HandleCookies = true
        });
        using var login = await browser.GetAsync("/api/auth/login/google");
        using var loginCallback = await browser.GetAsync(factory.CreateCallback(login.Headers.Location!, "google"));
        var user = (await browser.GetFromJsonAsync<JsonElement>("/api/auth/me")).GetProperty("userId").GetGuid();
        var path = $"/api/workspaces/{fixture.Workspace}/integration-connections/jira/oauth";
        var project = new JiraProjectRequest(Site, "TEST", "Task");
        await fixture.Db(async db =>
        {
            db.Members.Add(new WorkspaceMember { WorkspaceId = fixture.Workspace, UserId = user, Role = MemberRole.Manager });
            await db.SaveChangesAsync();
        });
        using var withoutCsrf = await browser.PostAsJsonAsync(path, project);
        Assert.Equal(HttpStatusCode.BadRequest, withoutCsrf.StatusCode);
        var csrf = await browser.GetFromJsonAsync<JsonElement>("/api/auth/csrf");
        browser.DefaultRequestHeaders.Add("X-CSRF-Token", csrf.GetProperty("token").GetString());
        using var manager = await browser.PostAsJsonAsync(path, project);
        Assert.Equal(HttpStatusCode.Forbidden, manager.StatusCode);
        await fixture.Db(async db =>
        {
            // Switch the fixture Owner to this authenticated account for the actual OAuth round trip.
            await db.Members.Where(x => x.WorkspaceId == fixture.Workspace && x.UserId == user)
                .ExecuteDeleteAsync();
            await db.Members.Where(x => x.WorkspaceId == fixture.Workspace && x.UserId == fixture.User)
                .ExecuteUpdateAsync(set => set.SetProperty(m => m.UserId, user));
        });
        using var invalidSite = await browser.PostAsJsonAsync(path, project with { Site = "https://example.test" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, invalidSite.StatusCode);
        using var start = await browser.PostAsJsonAsync(path, project);
        start.EnsureSuccessStatusCode();
        var authorization = new Uri((await start.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("authorizationUrl").GetString()!);
        Assert.Equal("auth.atlassian.com", authorization.Host);
        var query = QueryHelpers.ParseQuery(authorization.Query);
        Assert.Equal(OidcApiFactory.ApiOrigin + Callback, query["redirect_uri"].ToString());
        Assert.Contains("offline_access", query["scope"].ToString());
        using var forged = await browser.GetAsync(Callback + "?code=fake&state=" + new string('x', 43));
        Assert.Equal(HttpStatusCode.BadRequest, forged.StatusCode);
        Assert.Equal(0, exchangeCount);

        var callbackUrl = QueryHelpers.AddQueryString(Callback, new Dictionary<string, string?>
        {
            ["code"] = "synthetic-code",
            ["state"] = query["state"]
        });
        using var completed = await browser.GetAsync(callbackUrl);
        Assert.Equal(HttpStatusCode.Redirect, completed.StatusCode);
        Assert.Equal($"/app/workspaces/{fixture.Workspace}/integrations/jira-cloud?jira=connected",
            completed.Headers.Location!.PathAndQuery);
        using var repeated = await browser.GetAsync(callbackUrl);
        Assert.Equal(HttpStatusCode.BadRequest, repeated.StatusCode);
        Assert.Equal(1, exchangeCount);
        using var conflict = await browser.PostAsJsonAsync(path, project);
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        var connection = await fixture.ReadDb(db => db.Connections.SingleAsync());
        Assert.Equal(Guid.Parse(Cloud), connection.JiraCloudId);
        Assert.NotNull(connection.JiraOAuthGrant);
        Assert.DoesNotContain("first-refresh", connection.JiraOAuthGrant);
        var views = path[..path.IndexOf("/jira/oauth", StringComparison.Ordinal)];
        Assert.DoesNotContain("jiraOAuthGrant", await browser.GetStringAsync(views));

        var adapter = Assert.Single(host.Services.GetServices<ITaskDestinationAdapter>());
        var payload = new HandoffPayload("Confirmed task", "Synthetic evidence", null, null, "10000", "10001",
            Guid.NewGuid(), Guid.NewGuid());
        var delivery = new HandoffClaim(Guid.NewGuid(), Guid.NewGuid(), fixture.Workspace, connection, payload);
        var result = await adapter.CreateAsync(delivery, default);
        Assert.Equal(HandoffStatus.Succeeded, result.Status);
        Assert.Equal(Site + "/browse/TEST-1", result.ExternalUrl);
        Assert.Equal(1, refreshCount);
        var refreshed = await fixture.ReadDb(db => db.Connections.SingleAsync());
        Assert.NotEqual(connection.JiraOAuthGrant, refreshed.JiraOAuthGrant);

        using var disconnected = await browser.PatchAsJsonAsync(views + "/" + connection.Id, new UpdateConnection(connection.Version, false));
        disconnected.EnsureSuccessStatusCode();
        Assert.Null(await fixture.ReadDb(db => db.Connections.Select(x => x.JiraOAuthGrant).SingleAsync()));
        Assert.Equal("ConnectionDisabled", (await adapter.CreateAsync(delivery, default)).ErrorCode);

        async Task<HttpResponseMessage> TokenOrProject(HttpRequestMessage request)
        {
            if (request.RequestUri!.Host == "auth.atlassian.com")
            {
                var body = await request.Content!.ReadFromJsonAsync<JsonElement>();
                if (body.GetProperty("grant_type").GetString() == "refresh_token")
                {
                    Assert.Equal("first-refresh", body.GetProperty("refresh_token").GetString());
                    refreshCount++;
                    return Reply(new { access_token = "refreshed-access", refresh_token = "rotated-refresh", expires_in = 3600 });
                }
                Assert.Equal("synthetic-code", body.GetProperty("code").GetString());
                exchangeCount++;
                return Reply(new { access_token = "first-access", refresh_token = "first-refresh", expires_in = 1 });
            }
            Assert.Equal("api.atlassian.com", request.RequestUri.Host);
            Assert.Equal("first-access", request.Headers.Authorization!.Parameter);
            return request.RequestUri.AbsolutePath switch
            {
                "/oauth/token/accessible-resources" => Reply(new[] { new { id = Cloud, url = Site, scopes = JiraScopes } }),
                $"/ex/jira/{Cloud}/rest/api/3/project/TEST" => Reply(new { id = "10000" }),
                $"/ex/jira/{Cloud}/rest/api/3/issue/createmeta/10000/issuetypes" =>
                    Reply(new { issueTypes = new[] { new { id = "10001", name = "Task", subtask = false } } }),
                _ => throw new InvalidOperationException("Unexpected Jira request")
            };
        }

        static async Task<HttpResponseMessage> CreateIssue(HttpRequestMessage request)
        {
            Assert.Equal($"/ex/jira/{Cloud}/rest/api/3/issue", request.RequestUri!.AbsolutePath);
            Assert.Equal("Bearer", request.Headers.Authorization!.Scheme);
            Assert.Equal("refreshed-access", request.Headers.Authorization.Parameter);
            var body = await request.Content!.ReadFromJsonAsync<JsonElement>();
            Assert.False(body.GetProperty("fields").TryGetProperty("assignee", out _));
            return Reply(new { id = "12345", key = "TEST-1" }, HttpStatusCode.Created);
        }
    }

    private static HttpResponseMessage Reply(object body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = JsonContent.Create(body) };

    private sealed class JiraHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => send(request);
    }
}
