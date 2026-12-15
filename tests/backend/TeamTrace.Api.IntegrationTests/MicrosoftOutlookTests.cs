using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TeamTrace.Application.Intake;
using TeamTrace.Application.MicrosoftGraph;
using TeamTrace.Application.Review;
using TeamTrace.Domain.Intake;
using TeamTrace.Infrastructure.Persistence;

namespace TeamTrace.Api.IntegrationTests;

public sealed class MicrosoftOutlookTests
{
    private const string AccountPath = "/api/auth/microsoft-graph";
    private const string Vtt = "WEBVTT\n\n00:00.000 --> 00:01.500\nPrivate fixture transcript.\n";

    [Fact]
    public async Task DisabledByDefaultAndGoogleCannotEstablishMicrosoftConsent()
    {
        await using var f = await AnalysisFixture.CreateAsync();
        using var disabled = new OidcApiFactory(f.Settings);
        using var microsoft = await LoginAsync(disabled, "microsoft");
        Assert.False((await microsoft.GetFromJsonAsync<JsonElement>("/api/auth/me")).GetProperty("microsoftGraphEnabled").GetBoolean());
        Assert.Equal("disabled", await StatusAsync(microsoft));
        using var enabled = Factory(f, new GraphFixture());
        using var google = await LoginAsync(enabled, "google");
        Assert.Equal("microsoft-sign-in-required", await StatusAsync(google));
        await CsrfAsync(google);
        using var denial = await google.PostAsJsonAsync(AccountPath + "/consent", new { scope = MicrosoftScopes.ReadCalendar });
        Assert.Equal(HttpStatusCode.Forbidden, denial.StatusCode);

        using var missing = new OidcApiFactory(new Dictionary<string, string?>
        {
            ["MicrosoftGraph:Enabled"] = "true",
            ["Authentication:Microsoft:Enabled"] = "false"
        });
        using var googleWithoutMicrosoftCreds = await LoginAsync(missing, "google");
        Assert.Equal("disabled", await StatusAsync(googleWithoutMicrosoftCreds));
    }

    [Fact]
    public async Task ConsentKeepsOldGrantAcrossCancellationAndAccountMismatchAndDisconnectClearsTokens()
    {
        await using var f = await AnalysisFixture.CreateAsync();
        var graph = new GraphFixture();
        using var factory = Factory(f, graph);
        using var client = await LoginAsync(factory, "microsoft");
        Assert.Equal("disconnected", await StatusAsync(client));
        using var noCsrf = await client.PostAsJsonAsync(AccountPath + "/consent", new { scope = MicrosoftScopes.ReadCalendar });
        Assert.Equal(HttpStatusCode.BadRequest, noCsrf.StatusCode);
        await CsrfAsync(client);
        Assert.Equal("connected", await ConsentAsync(factory, client, MicrosoftScopes.ReadCalendar));
        var original = await client.GetFromJsonAsync<JsonElement>(AccountPath);
        Assert.Equal("outlook@example.test", original.GetProperty("account").GetString());
        var initial = original.GetProperty("connectionId").GetGuid();
        var ciphertext = await f.ReadDb(db => db.MicrosoftConnections.Select(x => x.ProtectedTokens).SingleAsync());
        Assert.NotNull(ciphertext);
        Assert.DoesNotContain("private-access-token", ciphertext, StringComparison.Ordinal);
        Assert.DoesNotContain("private-refresh-token", ciphertext, StringComparison.Ordinal);
        foreach (var test in new[] { "wrong-account", "wrong-tenant", "wrong-nonce", "expired", "missing-scope", "cancelled" })
        {
            Assert.NotEqual("connected", await ConsentAsync(factory, client, MicrosoftScopes.WriteDraft, test));
            Assert.Equal(initial, (await client.GetFromJsonAsync<JsonElement>(AccountPath)).GetProperty("connectionId").GetGuid());
        }
        Assert.Equal("connected", await ConsentAsync(factory, client, MicrosoftScopes.WriteDraft));
        var scopes = (await client.GetFromJsonAsync<JsonElement>(AccountPath)).GetProperty("scopes");
        Assert.Contains(scopes.EnumerateArray(), x => x.GetString() == MicrosoftScopes.ReadCalendar);
        Assert.Contains(scopes.EnumerateArray(), x => x.GetString() == MicrosoftScopes.WriteDraft);
        Assert.DoesNotContain(scopes.EnumerateArray(), x => x.GetString() == MicrosoftScopes.WriteCalendar);
        using var disconnected = await client.PostAsJsonAsync(AccountPath + "/disconnect", new { });
        Assert.Equal(HttpStatusCode.NoContent, disconnected.StatusCode);
        Assert.Equal("disconnected", await StatusAsync(client));
        Assert.Null(await f.ReadDb(db => db.MicrosoftConnections.Select(x => x.ProtectedTokens).SingleAsync()));
        Assert.Empty(graph.Writes);
    }

    [Theory]
    [InlineData("consumer-account")]
    [InlineData("other-tenant")]
    public async Task CommonTenantConnectsAccountsFromAnyTenantButStillRequiresAVerifiedTenant(string tokenCase)
    {
        await using var f = await AnalysisFixture.CreateAsync();
        var graph = new GraphFixture();
        using var factory = Factory(f, graph, "common");
        using var client = await LoginAsync(factory, "microsoft", tokenCase);
        await CsrfAsync(client);
        Assert.Equal("disconnected", await StatusAsync(client));
        Assert.NotEqual("connected", await ConsentAsync(factory, client, MicrosoftScopes.ReadCalendar, "wrong-tenant"));
        Assert.Equal("disconnected", await StatusAsync(client));
        Assert.Equal("connected", await ConsentAsync(factory, client, MicrosoftScopes.ReadCalendar, tokenCase));
        var expected = tokenCase == "consumer-account" ? OidcApiFactory.ConsumerTenantId : OidcApiFactory.OtherTenantId;
        Assert.Equal(Guid.Parse(expected), await f.ReadDb(db => db.MicrosoftConnections.Select(x => x.TenantId).SingleAsync()));
        Assert.Equal("connected", await StatusAsync(client));
    }

    [Fact]
    public async Task ImportsOnlySelectedEventAndDeduplicatesConcurrentRequestsWithoutAnalysis()
    {
        await using var f = await AnalysisFixture.CreateAsync();
        var graph = new GraphFixture();
        using var factory = Factory(f, graph);
        using var client = await LoginAsync(factory, "microsoft");
        var user = await UserAsync(client);
        var workspace = await WorkspaceAsync(factory, user);
        await CsrfAsync(client);
        Assert.Equal("connected", await ConsentAsync(factory, client, MicrosoftScopes.ReadCalendar));
        var path = $"/api/workspaces/{workspace}/outlook";
        const string period = "?start=2026-12-01T00%3A00%3A00Z&end=2026-12-14T00%3A00%3A00Z";
        var page = await client.GetFromJsonAsync<JsonElement>(path + "/events" + period);
        var entry = Assert.Single(page.GetProperty("events").EnumerateArray());
        Assert.Equal("Calendar fixture", entry.GetProperty("subject").GetString());
        Assert.DoesNotContain("Private fixture body", page.GetRawText(), StringComparison.Ordinal);
        Assert.False(entry.TryGetProperty("id", out _));
        var cursor = Uri.EscapeDataString(page.GetProperty("nextCursor").GetString()!);
        var nextPage = await client.GetFromJsonAsync<JsonElement>(path + "/events" + period + "&cursor=" + cursor);
        Assert.Empty(nextPage.GetProperty("events").EnumerateArray());
        using var denied = await client.GetAsync($"/api/workspaces/{Guid.NewGuid()}/outlook/events" + period);
        Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);
        var selection = entry.GetProperty("selection").GetString();
        var request = new { selection, timeZone = "Asia/Ho_Chi_Minh" };
        // The same signed selection cannot be replayed in a different workspace.
        var otherWorkspace = await WorkspaceAsync(factory, user);
        using var wrong = await client.PostAsJsonAsync($"/api/workspaces/{otherWorkspace}/outlook/import", request);
        Assert.Equal(HttpStatusCode.Conflict, wrong.StatusCode);
        var outcomes = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => PostAsync(client, path + "/import", request)));
        Assert.Equal(outcomes[0].GetProperty("meetingId").GetGuid(), outcomes[1].GetProperty("meetingId").GetGuid());
        Assert.Single(outcomes.Where(x => x.GetProperty("alreadyImported").GetBoolean()));
        Assert.NotNull(await f.ReadDb(db => db.Meetings.Where(x => x.WorkspaceId == workspace).Select(x => x.TeamsJoinUrl).SingleAsync()));
        Assert.False(await f.ReadDb(db => db.AnalysisRuns.AnyAsync(x => x.WorkspaceId == workspace)));
        Assert.False(await f.ReadDb(db => db.Revisions.AnyAsync(x => x.WorkspaceId == workspace)));
        await f.Db(async db =>
        {
            var row = await db.MicrosoftConnections.SingleAsync(x => x.UserId == user);
            row.ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(-5);
            await db.SaveChangesAsync();
        });
        graph.RefreshRejected = true;
        using var expired = await client.GetAsync(path + "/events" + period);
        Assert.Equal(HttpStatusCode.Conflict, expired.StatusCode);
        Assert.Equal("reconnect", await StatusAsync(client));
    }

    [Fact]
    public async Task ConfirmedExportsVerifyDestinationAndNeverSendOrInviteAndUncertainDraftIsNotRetried()
    {
        await using var f = await AnalysisFixture.CreateAsync(transcript: Vtt);
        var graph = new GraphFixture();
        using var factory = Factory(f, graph);
        using var client = await LoginAsync(factory, "microsoft");
        var user = await UserAsync(client);
        await CsrfAsync(client);
        await f.Db(async db =>
        {
            db.Members.Add(new WorkspaceMember { UserId = user, WorkspaceId = f.Workspace, Role = MemberRole.Manager });
            await db.SaveChangesAsync();
        });
        using (var scope = factory.Services.CreateScope())
        {
            var review = scope.ServiceProvider.GetRequiredService<IOutcomeReviewService>();
            var segment = await f.ReadDb(db => db.Segments.Where(x => x.TranscriptRevisionId == f.Source).Select(x => x.Id).SingleAsync());
            var member = await f.ReadDb(db => db.Members.Where(x => x.UserId == user && x.WorkspaceId == f.Workspace)
                .Select(x => x.Id).SingleAsync());
            foreach (var (kind, title, confirm) in new[]
            {
                ("Summary", "Confirmed summary", true),
                ("Decision", "Confirmed decision", true),
                ("Task", "Confirmed follow-up", true),
                ("Summary", "Private pending summary", false)
            })
            {
                var draft = await review.CreateAsync(user, f.Workspace, f.Meeting, new(f.Source, 2, kind,
                    new(title, "Reviewed content", null, null, kind == "Task" ? member : null,
                        kind == "Task" ? new DateOnly(2026, 12, 12) : null, [new(segment, "Content")]), "Test draft"), default);
                if (confirm)
                    await review.ConfirmAsync(user, f.Workspace, f.Meeting, draft.Id, new(draft.Version, draft.RevisionId, f.Source), default);
            }
        }

        Assert.Equal("connected", await ConsentAsync(factory, client, MicrosoftScopes.WriteDraft));
        var path = $"/api/workspaces/{f.Workspace}/meetings/{f.Meeting}/outlook";
        using var missingPermission = await client.PostAsJsonAsync(path + "/preview", new { kind = "event" });
        Assert.Equal(HttpStatusCode.Forbidden, missingPermission.StatusCode);
        var draftPreview = await PostAsync(client, path + "/preview", new { kind = "draft" });
        var body = draftPreview.GetProperty("body").GetString()!;
        Assert.Contains("Confirmed summary", body, StringComparison.Ordinal);
        Assert.Contains("Confirmed decision", body, StringComparison.Ordinal);
        Assert.Contains("Confirmed follow-up", body, StringComparison.Ordinal);
        Assert.Contains("Owner: Synthetic User", body, StringComparison.Ordinal);
        Assert.Contains("Due: 2026-12-12", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Private", body, StringComparison.Ordinal);
        var draftRequest = new { ticket = draftPreview.GetProperty("ticket").GetString(), edit = new { title = "Edited", body, recipients = Array.Empty<string>() } };
        graph.Target = "different-folder";
        var mismatch = await PostAsync(client, path + "/export", draftRequest);
        Assert.Equal("MicrosoftTargetChanged", mismatch.GetProperty("code").GetString());
        Assert.Empty(graph.Writes);
        graph.Target = "fixture-folder";
        var newDraft = await PostAsync(client, path + "/preview", new { kind = "draft" });
        graph.UnknownDraft = true;
        var uncertainRequest = new { ticket = newDraft.GetProperty("ticket").GetString(), draftRequest.edit };
        Assert.Equal("unknown", (await PostAsync(client, path + "/export", uncertainRequest)).GetProperty("status").GetString());
        Assert.Equal("unknown", (await PostAsync(client, path + "/export", uncertainRequest)).GetProperty("status").GetString());
        var repeat = await PostAsync(client, path + "/preview", new { kind = "draft" });
        Assert.Equal("unknown", (await PostAsync(client, path + "/export", new { ticket = repeat.GetProperty("ticket").GetString(), draftRequest.edit })).GetProperty("status").GetString());
        Assert.Single(graph.Writes);
        Assert.Empty(graph.Writes.Single().Body.GetProperty("toRecipients").EnumerateArray());

        Assert.Equal("connected", await ConsentAsync(factory, client, MicrosoftScopes.WriteCalendar));
        var eventPreview = await PostAsync(client, path + "/preview", new { kind = "event" });
        var eventRequest = new
        {
            ticket = eventPreview.GetProperty("ticket").GetString(),
            edit = new { title = "Follow-up", startsAt = "2026-12-09T09:00", endsAt = "2026-12-09T09:30", timeZone = "Asia/Ho_Chi_Minh" }
        };
        Assert.Equal("saved", (await PostAsync(client, path + "/export", eventRequest)).GetProperty("status").GetString());
        Assert.Equal("saved", (await PostAsync(client, path + "/export", eventRequest)).GetProperty("status").GetString());
        var calendar = Assert.Single(graph.Writes.Where(x => x.Path.EndsWith("/calendar/events", StringComparison.Ordinal)));
        Assert.False(calendar.Body.TryGetProperty("attendees", out _));
        Assert.Equal("2026-12-09T02:00:00", calendar.Body.GetProperty("start").GetProperty("dateTime").GetString());
        Assert.True(Guid.TryParse(calendar.Body.GetProperty("transactionId").GetString(), out _));
        Assert.Equal(2, graph.Writes.Count);
        Assert.Equal(1, await f.ReadDb(db => db.Activities.CountAsync(x => x.MeetingId == f.Meeting && x.Action == "OutlookFollowUpCreated")));
        await f.Db(async db =>
        {
            var member = await db.Members.SingleAsync(x => x.UserId == user && x.WorkspaceId == f.Workspace);
            member.Role = MemberRole.Viewer;
            member.Version++;
            await db.SaveChangesAsync();
        });
        using var viewer = await client.PostAsJsonAsync(path + "/preview", new { kind = "draft" });
        Assert.Equal(HttpStatusCode.Forbidden, viewer.StatusCode);
        Assert.Equal(2, graph.Writes.Count);
    }

    private static OidcApiFactory Factory(AnalysisFixture f, GraphFixture graph, string? tenant = null)
    {
        var settings = new Dictionary<string, string?>(f.Settings) { ["MicrosoftGraph:Enabled"] = "true" };
        if (tenant is not null) settings["Authentication:Microsoft:TenantId"] = tenant;
        return new(settings, () => new GraphBackchannel(graph));
    }

    private static async Task<HttpClient> LoginAsync(OidcApiFactory factory, string provider, string tokenCase = "valid")
    {
        var client = factory.CreateBrowser();
        using var login = await client.GetAsync("/api/auth/login/" + provider);
        using var returned = await client.GetAsync(factory.CreateCallback(login.Headers.Location!, provider, tokenCase));
        Assert.Equal(HttpStatusCode.Redirect, returned.StatusCode);
        return client;
    }

    private static async Task CsrfAsync(HttpClient client) =>
        client.DefaultRequestHeaders.Add("X-CSRF-Token", (await client.GetFromJsonAsync<JsonElement>("/api/auth/csrf")).GetProperty("token").GetString());

    private static async Task<Guid> UserAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<JsonElement>("/api/auth/me")).GetProperty("userId").GetGuid();

    private static async Task<Guid> WorkspaceAsync(OidcApiFactory factory, Guid user)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IIntakeService>().BootstrapAsync(user, "Outlook fixtures", default);
    }

    private static async Task<string?> StatusAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<JsonElement>(AccountPath)).GetProperty("status").GetString();

    private static async Task<JsonElement> PostAsync(HttpClient client, string path, object value)
    {
        using var response = await client.PostAsJsonAsync(path, value);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<string?> ConsentAsync(OidcApiFactory factory, HttpClient client, string scope, string tokenCase = "valid")
    {
        var start = await PostAsync(client, AccountPath + "/consent", new { scope });
        using var authorize = await client.GetAsync(start.GetProperty("url").GetString());
        Assert.Equal(HttpStatusCode.Redirect, authorize.StatusCode);
        var parameters = QueryHelpers.ParseQuery(authorize.Headers.Location!.Query);
        Assert.Contains("https://graph.microsoft.com/" + scope, parameters["scope"].ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("Mail.Send", parameters["scope"].ToString(), StringComparison.OrdinalIgnoreCase);
        var callback = tokenCase == "cancelled"
            ? QueryHelpers.AddQueryString("/api/auth/callback/microsoft-graph", new Dictionary<string, string?> { ["state"] = parameters["state"], ["error"] = "access_denied" })
            : factory.CreateCallback(authorize.Headers.Location, "microsoft-graph", tokenCase);
        using var result = await client.GetAsync(callback);
        Assert.Equal(HttpStatusCode.Redirect, result.StatusCode);
        return QueryHelpers.ParseQuery(result.Headers.Location!.Query)["microsoft"];
    }

    public sealed class GraphFixture
    {
        public string Target { get; set; } = "fixture-folder";
        public bool UnknownDraft { get; set; }
        public bool RefreshRejected { get; set; }
        public int CalendarFailures { get; set; }
        public ConcurrentQueue<(string Path, JsonElement Body)> Writes { get; } = new();
    }

    public sealed class GraphBackchannel(GraphFixture fixture) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            if (uri.Host == "login.microsoftonline.com")
            {
                Assert.True(fixture.RefreshRejected);
                return Json(new { error = "invalid_grant" }, HttpStatusCode.BadRequest);
            }
            Assert.Equal("graph.microsoft.com", uri.Host);
            Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
            Assert.Equal("private-access-token", request.Headers.Authorization?.Parameter);
            if (request.Method == HttpMethod.Post)
            {
                var document = await request.Content!.ReadFromJsonAsync<JsonElement>(cancellationToken);
                fixture.Writes.Enqueue((uri.AbsolutePath, document));
                if (uri.AbsolutePath == "/v1.0/me/calendar/events" && fixture.CalendarFailures > 0)
                {
                    fixture.CalendarFailures--;
                    return Json(new { error = "synthetic" }, HttpStatusCode.ServiceUnavailable);
                }
                return uri.AbsolutePath switch
                {
                    "/v1.0/me/mailFolders/drafts/messages" when fixture.UnknownDraft => Json(new { error = "synthetic" }, HttpStatusCode.ServiceUnavailable),
                    "/v1.0/me/mailFolders/drafts/messages" => Json(new { id = "draft", isDraft = true }, HttpStatusCode.Created),
                    "/v1.0/me/calendar/events" => Json(new { id = "event", webLink = "https://outlook.office.com/calendar/item/fixture" }, HttpStatusCode.Created),
                    _ => throw new InvalidOperationException("Unexpected Graph write.")
                };
            }
            Assert.Equal(HttpMethod.Get, request.Method);
            return uri.AbsolutePath switch
            {
                "/v1.0/me/mailFolders/drafts" => Json(new { id = fixture.Target, displayName = "Drafts" }),
                "/v1.0/me/calendar" => Json(new { id = "calendar", name = "Calendar" }),
                "/v1.0/me/calendarView" when uri.Query.Contains("skiptoken", StringComparison.Ordinal) => Json(new { value = Array.Empty<object>() }),
                "/v1.0/me/calendar/calendarView" => Json(new Dictionary<string, object>
                {
                    ["value"] = new[] { Item(false), Item(true) },
                    ["@odata.nextLink"] = "https://graph.microsoft.com/v1.0/me/calendarView?$skiptoken=fixture"
                }),
                "/v1.0/me/events/fixture-event" => Json(Item(false)),
                _ => throw new InvalidOperationException("Unexpected Graph read: " + uri.AbsolutePath)
            };
        }

        private static object Item(bool cancelled) => new
        {
            id = "fixture-event",
            iCalUId = "fixture-calendar-key",
            changeKey = "fixture-v1",
            type = "occurrence",
            subject = "Calendar fixture",
            isCancelled = cancelled,
            start = new { dateTime = "2026-12-09T09:00:00", timeZone = "UTC" },
            end = new { dateTime = "2026-12-09T10:00:00", timeZone = "UTC" },
            onlineMeeting = new { joinUrl = "https://teams.microsoft.com/l/meetup-join/fixture" },
            body = "Private fixture body",
            attendees = new[] { "private@example.test" }
        };

        private static HttpResponseMessage Json(object content, HttpStatusCode status = HttpStatusCode.OK) =>
            new(status) { Content = JsonContent.Create(content) };
    }
}
