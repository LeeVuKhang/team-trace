using System.Globalization;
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
using static TeamTrace.Api.IntegrationTests.MicrosoftOutlookTests;

namespace TeamTrace.Api.IntegrationTests;

// Automatic Outlook entries for confirmed tasks and scheduled meetings (user-selected 2026-12-14).
public sealed class OutlookCalendarSyncTests
{
    private const string AccountPath = "/api/auth/microsoft-graph";
    private const string EventsPath = "/v1.0/me/calendar/events";
    private const string Vtt = "WEBVTT\n\n00:00.000 --> 00:02.000\n<v Lan>I will prepare the demo by Friday.\n";

    [Fact]
    public async Task ConfirmedTasksAndScheduledMeetingsReachOnlyOptedInCalendars()
    {
        await using var f = await AnalysisFixture.CreateAsync();
        var graph = new GraphFixture();
        using var factory = Factory(f, graph);
        using var client = await LoginAsync(factory);
        var user = await UserAsync(client);
        var workspace = await WorkspaceAsync(factory, user);

        Assert.Equal("connected", await ConsentAsync(factory, client, MicrosoftScopes.ReadCalendar));
        using (var denied = await client.PostAsJsonAsync(AccountPath + "/calendar-sync", new { enabled = true }))
        {
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
            Assert.Equal("MicrosoftPermissionRequired", await CodeAsync(denied));
        }
        Assert.Equal("connected", await ConsentAsync(factory, client, MicrosoftScopes.WriteCalendar));
        var account = await PostAsync(client, AccountPath + "/calendar-sync", new { enabled = true });
        Assert.True(account.GetProperty("autoCalendar").GetBoolean());
        Assert.True((await client.GetFromJsonAsync<JsonElement>(AccountPath)).GetProperty("autoCalendar").GetBoolean());

        // An upcoming meeting is added as a personal event without attendees; a past meeting is not.
        var held = DateTimeOffset.UtcNow.AddDays(3);
        var meeting = await PostAsync(client, $"/api/workspaces/{workspace}/meetings",
            new { title = "Sprint review", heldAt = held, timeZone = "Asia/Ho_Chi_Minh" });
        await PostAsync(client, $"/api/workspaces/{workspace}/meetings",
            new { title = "Last retro", heldAt = DateTimeOffset.UtcNow.AddDays(-1), timeZone = "UTC" });
        var meetingEvent = await EventAsync(f, graph, "Sprint review");
        Assert.False(meetingEvent.GetProperty("isAllDay").GetBoolean());
        Assert.False(meetingEvent.TryGetProperty("attendees", out _));
        Assert.Equal("UTC", meetingEvent.GetProperty("start").GetProperty("timeZone").GetString());
        Assert.Equal(meetingEvent.GetProperty("transactionId").GetString(),
            (await SyncAsync(f, "meeting", meeting.GetProperty("id").GetGuid())).Id.ToString("D"));

        // A confirmed task goes to its owner's calendar as an all-day entry on the due date.
        var due = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(5);
        var (source, mine) = await TaskDraftAsync(factory, user, workspace, "Prepare the demo", await MemberAsync(f, workspace, user), due);
        await ConfirmAsync(client, workspace, source, mine);
        var taskEvent = await EventAsync(f, graph, "Task due: Prepare the demo");
        Assert.True(taskEvent.GetProperty("isAllDay").GetBoolean());
        Assert.Equal(due.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "T00:00:00", taskEvent.GetProperty("start").GetProperty("dateTime").GetString());
        Assert.Equal("SE Asia Standard Time", taskEvent.GetProperty("start").GetProperty("timeZone").GetString());
        Assert.Contains("Added automatically by TeamTrace", taskEvent.GetProperty("body").GetProperty("content").GetString(), StringComparison.Ordinal);

        // A task owned by a teammate without Outlook sync never writes to anyone's calendar.
        var teammate = await TeammateAsync(factory, workspace);
        var (_, theirs) = await TaskDraftAsync(factory, user, workspace, "Write release notes", teammate, due, source.Meeting);
        await ConfirmAsync(client, workspace, source, theirs);

        var calendar = await client.GetFromJsonAsync<JsonElement>(
            $"/api/workspaces/{workspace}/team-calendar?from={due.AddDays(-10):yyyy-MM-dd}&to={due.AddDays(10):yyyy-MM-dd}");
        Assert.True(calendar.GetProperty("outlookAutoSync").GetBoolean());
        var items = calendar.GetProperty("items").EnumerateArray().ToArray();
        var review = Assert.Single(items, x => x.GetProperty("title").GetString() == "Sprint review");
        Assert.Equal("synced", review.GetProperty("outlookStatus").GetString());
        Assert.Equal("https://outlook.office.com/calendar/item/fixture", review.GetProperty("outlookLink").GetString());
        var myTask = Assert.Single(items, x => x.GetProperty("title").GetString() == "Prepare the demo");
        Assert.True(myTask.GetProperty("assignedToMe").GetBoolean());
        Assert.Equal("synced", myTask.GetProperty("outlookStatus").GetString());
        var theirTask = Assert.Single(items, x => x.GetProperty("title").GetString() == "Write release notes");
        Assert.False(theirTask.GetProperty("assignedToMe").GetBoolean());
        Assert.Equal("Teammate", theirTask.GetProperty("ownerName").GetString());
        Assert.Equal(JsonValueKind.Null, theirTask.GetProperty("outlookStatus").ValueKind);
        var retro = Assert.Single(items, x => x.GetProperty("title").GetString() == "Last retro");
        Assert.Equal(JsonValueKind.Null, retro.GetProperty("outlookStatus").ValueKind);

        var activity = await client.GetFromJsonAsync<JsonElement>($"/api/workspaces/{workspace}/activity");
        Assert.Equal(2, activity.EnumerateArray().Count(x => x.GetProperty("action").GetString() == "OutlookCalendarSynced"));

        // Turning sync off stops new entries.
        Assert.False((await PostAsync(client, AccountPath + "/calendar-sync", new { enabled = false })).GetProperty("autoCalendar").GetBoolean());
        await PostAsync(client, $"/api/workspaces/{workspace}/meetings",
            new { title = "Planning", heldAt = DateTimeOffset.UtcNow.AddDays(4), timeZone = "UTC" });
        await Task.Delay(1000);
        Assert.Equal(2, Events(graph).Length);
        Assert.Equal(0, await f.ReadDb(db => db.OutlookCalendarSyncs.CountAsync(x => x.Status != "synced")));

        using var wide = await client.GetAsync($"/api/workspaces/{workspace}/team-calendar?from=2026-01-01&to=2026-04-01");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, wide.StatusCode);
        Assert.Equal("InvalidCalendarRange", await CodeAsync(wide));
    }

    [Fact]
    public async Task EnablingSyncBackfillsUpcomingItemsAndRetriesTransientFailuresWithTheSameTransaction()
    {
        await using var f = await AnalysisFixture.CreateAsync();
        var graph = new GraphFixture { CalendarFailures = 1 };
        using var factory = Factory(f, graph);
        using var client = await LoginAsync(factory);
        var user = await UserAsync(client);
        var workspace = await WorkspaceAsync(factory, user);
        Assert.Equal("connected", await ConsentAsync(factory, client, MicrosoftScopes.WriteCalendar));

        // Scheduled before sync was turned on.
        await PostAsync(client, $"/api/workspaces/{workspace}/meetings",
            new { title = "Design sync", heldAt = DateTimeOffset.UtcNow.AddDays(2), timeZone = "UTC" });
        await Task.Delay(300);
        Assert.Empty(Events(graph));

        await PostAsync(client, AccountPath + "/calendar-sync", new { enabled = true });
        var row = await WaitAsync(() => f.ReadDb(db => db.OutlookCalendarSyncs.SingleOrDefaultAsync(x => x.Status == "synced")),
            TimeSpan.FromSeconds(30));
        Assert.NotNull(row);
        Assert.Equal(2, row!.Attempts);
        var writes = Events(graph);
        Assert.Equal(2, writes.Length);
        Assert.All(writes, x => Assert.Equal(row.Id.ToString("D"), x.GetProperty("transactionId").GetString()));

        // Members without Microsoft sign-in can still read the team calendar; outsiders cannot.
        using var outsider = await LoginAsync(factory, "google");
        using var denied = await outsider.GetAsync($"/api/workspaces/{workspace}/team-calendar?from=2026-01-01&to=2026-01-31");
        Assert.True(denied.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound, denied.StatusCode.ToString());
    }

    private static OidcApiFactory Factory(AnalysisFixture f, GraphFixture graph) =>
        new(new Dictionary<string, string?>(f.Settings)
        {
            ["MicrosoftGraph:Enabled"] = "true",
            ["MicrosoftGraph:CalendarSyncPollMilliseconds"] = "50"
        }, () => new GraphBackchannel(graph));

    private static async Task<HttpClient> LoginAsync(OidcApiFactory factory, string provider = "microsoft")
    {
        var client = factory.CreateBrowser();
        using var login = await client.GetAsync("/api/auth/login/" + provider);
        using var returned = await client.GetAsync(factory.CreateCallback(login.Headers.Location!, provider));
        Assert.Equal(HttpStatusCode.Redirect, returned.StatusCode);
        client.DefaultRequestHeaders.Add("X-CSRF-Token",
            (await client.GetFromJsonAsync<JsonElement>("/api/auth/csrf")).GetProperty("token").GetString());
        return client;
    }

    private static async Task<Guid> UserAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<JsonElement>("/api/auth/me")).GetProperty("userId").GetGuid();

    private static async Task<Guid> WorkspaceAsync(OidcApiFactory factory, Guid user)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IIntakeService>().BootstrapAsync(user, "Calendar fixtures", default);
    }

    private static Task<Guid> MemberAsync(AnalysisFixture f, Guid workspace, Guid user) =>
        f.ReadDb(db => db.Members.Where(x => x.WorkspaceId == workspace && x.UserId == user).Select(x => x.Id).SingleAsync());

    private static async Task<Guid> TeammateAsync(OidcApiFactory factory, Guid workspace)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TeamTraceDbContext>();
        var person = new AppUser { DisplayName = "Teammate" };
        db.Users.Add(person);
        var member = new WorkspaceMember { WorkspaceId = workspace, UserId = person.Id, Role = MemberRole.Member };
        db.Members.Add(member);
        await db.SaveChangesAsync();
        return member.Id;
    }

    private sealed record Source(Guid Meeting, Guid Transcript);

    private static async Task<(Source Source, ReviewResult Draft)> TaskDraftAsync(OidcApiFactory factory, Guid user, Guid workspace,
        string title, Guid owner, DateOnly due, Guid? existing = null)
    {
        using var scope = factory.Services.CreateScope();
        var intake = scope.ServiceProvider.GetRequiredService<IIntakeService>();
        var db = scope.ServiceProvider.GetRequiredService<TeamTraceDbContext>();
        Guid meeting;
        Guid transcript;
        if (existing is Guid id)
        {
            meeting = id;
            transcript = await db.Revisions.Where(x => x.MeetingId == id).Select(x => x.Id).SingleAsync();
        }
        else
        {
            var created = (Meeting)await intake.CreateMeetingAsync(user, workspace,
                new CreateMeeting("Planning sync", DateTimeOffset.UtcNow.AddDays(-1), "Asia/Ho_Chi_Minh"), default);
            meeting = created.Id;
            transcript = (await intake.ImportAsync(user, workspace, meeting, created.Version, Vtt, null, default)).Id;
        }
        var segment = await db.Segments.Where(x => x.TranscriptRevisionId == transcript).Select(x => x.Id).FirstAsync();
        var version = await db.Meetings.AsNoTracking().Where(x => x.Id == meeting).Select(x => x.Version).SingleAsync();
        var draft = await scope.ServiceProvider.GetRequiredService<IOutcomeReviewService>().CreateAsync(user, workspace, meeting,
            new ManualDraft(transcript, version, "Task",
                new DraftContent(title, "Synthetic task for calendar sync.", null, null, owner, due, [new(segment, "Content")]),
                "Calendar fixture"), default);
        return (new(meeting, transcript), draft);
    }

    private static async Task ConfirmAsync(HttpClient client, Guid workspace, Source source, ReviewResult draft) =>
        await PostAsync(client, $"/api/workspaces/{workspace}/meetings/{source.Meeting}/outcomes/{draft.Id}/confirm",
            new { expectedVersion = draft.Version, expectedRevisionId = draft.RevisionId, expectedTranscriptRevisionId = source.Transcript });

    private static Task<TeamTrace.Infrastructure.MicrosoftGraph.OutlookCalendarSync> SyncAsync(AnalysisFixture f, string kind, Guid item) =>
        f.ReadDb(db => db.OutlookCalendarSyncs.SingleAsync(x => x.ItemKind == kind && x.ItemId == item));

    private static JsonElement[] Events(GraphFixture graph) =>
        graph.Writes.Where(x => x.Path == EventsPath).Select(x => x.Body).ToArray();

    private static async Task<JsonElement> EventAsync(AnalysisFixture f, GraphFixture graph, string subject)
    {
        var found = await WaitAsync(() => Task.FromResult<JsonElement?>(Events(graph)
            .Where(x => x.GetProperty("subject").GetString() == subject).Select(x => (JsonElement?)x).FirstOrDefault()),
            TimeSpan.FromSeconds(15));
        if (!found.HasValue)
        {
            var rows = await f.ReadDb(db => db.OutlookCalendarSyncs.Select(x => x.ItemKind + ":" + x.Status + ":" + x.Code).ToListAsync());
            Assert.Fail($"No Outlook event for {subject}; queued: {string.Join(", ", rows)}");
        }
        return found!.Value;
    }

    private static async Task<T?> WaitAsync<T>(Func<Task<T?>> probe, TimeSpan limit)
    {
        var deadline = DateTime.UtcNow + limit;
        while (true)
        {
            var value = await probe();
            if (value is not null || DateTime.UtcNow > deadline) return value;
            await Task.Delay(100);
        }
    }

    private static async Task<JsonElement> PostAsync(HttpClient client, string path, object value)
    {
        using var response = await client.PostAsJsonAsync(path, value);
        Assert.True(response.IsSuccessStatusCode, path + ": " + await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<string?> CodeAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString();

    private static async Task<string?> ConsentAsync(OidcApiFactory factory, HttpClient client, string scope)
    {
        var start = await PostAsync(client, AccountPath + "/consent", new { scope });
        using var authorize = await client.GetAsync(start.GetProperty("url").GetString());
        using var result = await client.GetAsync(factory.CreateCallback(authorize.Headers.Location!, "microsoft-graph"));
        return QueryHelpers.ParseQuery(result.Headers.Location!.Query)["microsoft"];
    }
}
