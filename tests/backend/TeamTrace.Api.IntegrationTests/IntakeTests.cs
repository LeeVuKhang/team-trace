using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TeamTrace.Application.Intake;
using TeamTrace.Domain.Intake;
using TeamTrace.Infrastructure.Persistence;

namespace TeamTrace.Api.IntegrationTests;

public sealed class IntakeTests
{
    private static string Connection => Environment.GetEnvironmentVariable("TEAMTRACE_TEST_DATABASE") ?? throw new InvalidOperationException("Set TEAMTRACE_TEST_DATABASE to an isolated PostgreSQL test database.");
    private static OidcApiFactory Factory() => new(new Dictionary<string, string?> { ["ConnectionStrings:Database"] = Connection });
    private static async Task<HttpClient> Login(OidcApiFactory factory, string? subject = null)
    {
        var client = factory.CreateBrowser();
        using var login = await client.GetAsync("/api/auth/login/google");
        using var callback = await client.GetAsync(factory.CreateCallback(login.Headers.Location!, "google", subject: subject));
        Assert.Equal(HttpStatusCode.Redirect, callback.StatusCode); return client;
    }
    private static async Task<Guid> Setup(OidcApiFactory factory, HttpClient client)
    {
        using var scope = factory.Services.CreateScope(); var db = scope.ServiceProvider.GetRequiredService<TeamTraceDbContext>();
        await db.Database.MigrateAsync(); await db.Database.MigrateAsync();
        return await scope.ServiceProvider.GetRequiredService<IIntakeService>().BootstrapAsync(await User(client), "Integration workspace", default);
    }
    private static async Task<Guid> User(HttpClient client) => Guid.Parse((await client.GetFromJsonAsync<JsonElement>("/api/auth/me")).GetProperty("userId").GetString()!);
    private static async Task Token(HttpClient client)
    {
        var csrf = await client.GetFromJsonAsync<JsonElement>("/api/auth/csrf");
        client.DefaultRequestHeaders.Remove("X-CSRF-Token"); client.DefaultRequestHeaders.Add("X-CSRF-Token", csrf.GetProperty("token").GetString());
    }
    private static async Task<HttpResponseMessage> Upload(HttpClient client, string path, int version, string text, string reason = "Correction")
    {
        using var form = new MultipartFormDataContent(); form.Add(new StringContent(version.ToString(System.Globalization.CultureInfo.InvariantCulture)), "expectedVersion"); form.Add(new StringContent(reason), "reason"); form.Add(new ByteArrayContent(Encoding.UTF8.GetBytes(text)), "file", "meeting.vtt"); return await client.PostAsync(path, form);
    }
    private const string Vtt = "WEBVTT\n\n00:00.000 --> 00:01.500\n<v Khang>Xin chào &amp; cảm ơn.\n";
    [Fact]
    public async Task NewUserCanCreateTwoWorkspacesWithOwnerAccessAndSafeRetries()
    {
        using var factory = Factory();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TeamTraceDbContext>();
        await db.Database.MigrateAsync();
        using var client = await Login(factory, Guid.NewGuid().ToString("N"));
        using var other = await Login(factory, Guid.NewGuid().ToString("N"));
        using var anonymous = factory.CreateBrowser();
        const string path = "/api/workspaces";
        var first = new CreateWorkspace("  First workspace  ", Guid.NewGuid());
        var userId = await User(client);

        using var denied = await anonymous.PostAsJsonAsync(path, first);
        Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        using var missingCsrf = await client.PostAsJsonAsync(path, first);
        Assert.Equal(HttpStatusCode.BadRequest, missingCsrf.StatusCode);
        Assert.Empty((await client.GetFromJsonAsync<Workspace[]>(path))!);

        await Token(client);
        using var invalid = await client.PostAsJsonAsync(path, first with { Name = "   " });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, invalid.StatusCode);
        using var created = await client.PostAsJsonAsync(path, first);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal($"{path}/{first.RequestId}", created.Headers.Location?.OriginalString);

        await Token(other);
        using var anotherOwnerReplay = await other.PostAsJsonAsync(path, first);
        Assert.Equal(HttpStatusCode.Conflict, anotherOwnerReplay.StatusCode);
        using var privateWorkspace = await other.GetAsync($"{path}/{first.RequestId}");
        Assert.Equal(HttpStatusCode.NotFound, privateWorkspace.StatusCode);

        var shared = new CreateWorkspace("Shared workspace", Guid.NewGuid());
        using var sharedCreate = await other.PostAsJsonAsync(path, shared);
        Assert.Equal(HttpStatusCode.Created, sharedCreate.StatusCode);
        using var grantAccess = await other.PostAsJsonAsync($"{path}/{shared.RequestId}/members",
            new ChangeMember(userId, MemberRole.Member, MemberStatus.Active, null));
        grantAccess.EnsureSuccessStatusCode();

        var competing = await Task.WhenAll(
            client.PostAsJsonAsync(path, new CreateWorkspace("Second workspace", Guid.NewGuid())),
            client.PostAsJsonAsync(path, new CreateWorkspace("Third workspace", Guid.NewGuid())));
        using var left = competing[0];
        using var right = competing[1];
        Assert.Single(competing, response => response.StatusCode == HttpStatusCode.Created);
        var limited = Assert.Single(competing, response => response.StatusCode == HttpStatusCode.Conflict);
        var problem = await limited.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("WorkspaceCreationLimitReached", problem.GetProperty("code").GetString());

        using var replay = await client.PostAsJsonAsync(path, first);
        Assert.Equal(HttpStatusCode.Created, replay.StatusCode);
        Assert.Equal(created.Headers.Location, replay.Headers.Location);
        var visible = (await client.GetFromJsonAsync<Workspace[]>(path))!;
        Assert.Equal(3, visible.Length);
        Assert.Equal("First workspace", Assert.Single(visible, x => x.Id == first.RequestId).Name);
        var owned = await db.Members.AsNoTracking().Where(x => x.UserId == userId && x.Role == MemberRole.Owner).ToListAsync();
        Assert.Equal(2, owned.Count);
        Assert.All(owned, membership => Assert.Equal(MemberStatus.Active, membership.Status));
        Assert.Equal(2, await db.Activities.CountAsync(x => x.ActorUserId == userId && x.Action == "WorkspaceCreated"));
    }

    [Fact]
    public async Task OidcIntakePersistsRevisionsAndEnforcesCsrfConflictAndArchive()
    {
        using var factory = Factory();
        // Apply migrations before OIDC first uses the database.
        using (var scope = factory.Services.CreateScope()) await scope.ServiceProvider.GetRequiredService<TeamTraceDbContext>().Database.MigrateAsync();
        using var client = await Login(factory); var workspace = await Setup(factory, client); var basePath = $"/api/workspaces/{workspace}/meetings";
        using var missing = await client.PostAsJsonAsync(basePath, new CreateMeeting("Meeting", null, "Asia/Ho_Chi_Minh")); Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        await Token(client);
        using var created = await client.PostAsJsonAsync(basePath, new CreateMeeting("Meeting", null, "Asia/Ho_Chi_Minh")); created.EnsureSuccessStatusCode();
        var meeting = await created.Content.ReadFromJsonAsync<JsonElement>(); var id = meeting.GetProperty("id").GetGuid(); var path = $"{basePath}/{id}/transcript-revisions";
        using var first = await Upload(client, path, 1, Vtt); first.EnsureSuccessStatusCode(); var revision = await first.Content.ReadFromJsonAsync<JsonElement>();
        using var invalid = await Upload(client, path, 2, "not VTT"); Assert.Equal((HttpStatusCode)422, invalid.StatusCode);
        using var second = await Upload(client, path, 2, Vtt.Replace("Xin chào", "Đã sửa", StringComparison.Ordinal)); second.EnsureSuccessStatusCode();
        using var conflict = await Upload(client, path, 2, Vtt); Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        var original = await client.GetFromJsonAsync<JsonElement>($"{path}/{revision.GetProperty("id").GetGuid()}"); Assert.Equal(Vtt, original.GetProperty("revision").GetProperty("rawSource").GetString()); Assert.Equal("Khang", original.GetProperty("segments")[0].GetProperty("speakerLabel").GetString());
        using var archive = await client.PostAsJsonAsync($"{basePath}/{id}/archive", new { expectedVersion = 3 }); archive.EnsureSuccessStatusCode();
        using var archived = await Upload(client, path, 4, Vtt); Assert.Equal(HttpStatusCode.Conflict, archived.StatusCode);
        using var fresh = Factory(); using var again = await Login(fresh); var read = await again.GetFromJsonAsync<JsonElement>($"{path}/{revision.GetProperty("id").GetGuid()}"); Assert.Equal(Vtt, read.GetProperty("revision").GetProperty("rawSource").GetString());
    }
    [Fact]
    public async Task RolesIsolationAndLastOwnerAreEnforced()
    {
        using var factory = Factory(); using (var scope = factory.Services.CreateScope()) await scope.ServiceProvider.GetRequiredService<TeamTraceDbContext>().Database.MigrateAsync();
        using var client = await Login(factory); var user = await User(client); var workspace = await Setup(factory, client); await Token(client);
        using var scope2 = factory.Services.CreateScope(); var db = scope2.ServiceProvider.GetRequiredService<TeamTraceDbContext>(); var owner = await db.Members.SingleAsync(x => x.WorkspaceId == workspace && x.UserId == user);
        using var last = await client.PatchAsJsonAsync($"/api/workspaces/{workspace}/members/{owner.Id}", new ChangeMember(user, MemberRole.Viewer, MemberStatus.Active, 1)); Assert.Equal(HttpStatusCode.Conflict, last.StatusCode);
        using var outsider = await client.GetAsync($"/api/workspaces/{Guid.NewGuid()}/meetings"); Assert.Equal(HttpStatusCode.NotFound, outsider.StatusCode);
        var other = new AppUser(); db.Users.Add(other); var secondOwner = new WorkspaceMember { WorkspaceId = workspace, UserId = other.Id, Role = MemberRole.Owner }; db.Members.Add(secondOwner); await db.SaveChangesAsync();
        using var downgrade = await client.PatchAsJsonAsync($"/api/workspaces/{workspace}/members/{owner.Id}", new ChangeMember(user, MemberRole.Viewer, MemberStatus.Active, 1)); downgrade.EnsureSuccessStatusCode();
        using var denied = await client.PostAsJsonAsync($"/api/workspaces/{workspace}/meetings", new CreateMeeting("Denied", null, "UTC")); Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
    }
    [Fact]
    public async Task DatabaseRejectsCrossWorkspaceSegmentAndRollsBack()
    {
        using var factory = Factory(); using var scope = factory.Services.CreateScope(); var db = scope.ServiceProvider.GetRequiredService<TeamTraceDbContext>(); await db.Database.MigrateAsync(); var service = scope.ServiceProvider.GetRequiredService<IIntakeService>();
        var user = await service.ResolveIdentityAsync("google", "https://accounts.google.com", Guid.NewGuid().ToString(), null, "shared@example.test", default);
        var other = await service.ResolveIdentityAsync("microsoft", "https://issuer.example", Guid.NewGuid().ToString(), null, "shared@example.test", default); Assert.NotEqual(user, other);
        var a = await service.BootstrapAsync(user, "A", default); var b = await service.BootstrapAsync(user, "B", default); var meeting = (Meeting)await service.CreateMeetingAsync(user, a, new CreateMeeting("M", null, "UTC"), default);
        await service.ImportAsync(user, a, meeting.Id, 1, Vtt, null, default); var revision = await db.Revisions.SingleAsync(x => x.MeetingId == meeting.Id);
        db.Segments.Add(new TranscriptSegment { WorkspaceId = b, MeetingId = meeting.Id, TranscriptRevisionId = revision.Id, SequenceNo = 99, StartMs = 0, EndMs = 100, Content = "wrong scope" });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }
    [Fact]
    public async Task ConcurrentProvisioningAndImportsHaveOneWinnerWithoutPartialHistory()
    {
        using var factory = Factory();
        using (var setup = factory.Services.CreateScope()) await setup.ServiceProvider.GetRequiredService<TeamTraceDbContext>().Database.MigrateAsync();
        var subject = Guid.NewGuid().ToString();
        async Task<Guid> Provision()
        {
            using var scope = factory.Services.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<IIntakeService>().ResolveIdentityAsync("google", "https://accounts.google.com", subject, null, null, default);
        }
        var identities = await Task.WhenAll(Provision(), Provision()); Assert.Equal(identities[0], identities[1]);
        Guid workspace; Meeting meeting;
        using (var setup = factory.Services.CreateScope())
        {
            var service = setup.ServiceProvider.GetRequiredService<IIntakeService>();
            workspace = await service.BootstrapAsync(identities[0], "Concurrent imports", default);
            meeting = (Meeting)await service.CreateMeetingAsync(identities[0], workspace, new CreateMeeting("Concurrent", null, "UTC"), default);
        }
        async Task<int> Import()
        {
            using var scope = factory.Services.CreateScope();
            try { await scope.ServiceProvider.GetRequiredService<IIntakeService>().ImportAsync(identities[0], workspace, meeting.Id, 1, Vtt, null, default); return 200; }
            catch (IntakeException e) { return e.Status; }
        }
        var outcomes = await Task.WhenAll(Import(), Import()); Assert.Contains(200, outcomes); Assert.Contains(409, outcomes);
        using var verify = factory.Services.CreateScope(); var db = verify.ServiceProvider.GetRequiredService<TeamTraceDbContext>();
        Assert.Equal(1, await db.Revisions.CountAsync(x => x.MeetingId == meeting.Id));
        Assert.Equal(1, await db.Activities.CountAsync(x => x.MeetingId == meeting.Id && x.Action == "TranscriptImported"));
    }
    [Fact]
    public void ParserPreservesMultilineSpeechAndRejectsOverflow()
    {
        var source = "WEBVTT\n\nNOTE ignore\nmetadata\n\nfirst\n00:00.000 --> 00:02.000 align:start\n<v Lan>Hello\nworld\n\n00:01.000 --> 00:03.000\nOverlap\n";
        var cues = VttParser.Parse(source); Assert.Equal(2, cues.Count); Assert.Equal("Hello\nworld", cues[0].Content); Assert.Null(cues[1].SpeakerLabel);
        Assert.Throws<IntakeException>(() => VttParser.Parse("WEBVTT\n\n999999999999999999999:00:00.000 --> 999999999999999999999:00:01.000\nX"));
    }
    [Theory]
    [InlineData("", false)]
    [InlineData("WEBVTT\n\n00:00.000 --> 00:00.000\nBad", false)]
    [InlineData(Vtt, true)]
    public void ParserValidatesSources(string source, bool valid)
    {
        if (valid) { var cues = VttParser.Parse(source); Assert.Single(cues); Assert.Equal("Xin chào & cảm ơn.", cues[0].Content); }
        else Assert.Throws<IntakeException>(() => VttParser.Parse(source));
    }
}
