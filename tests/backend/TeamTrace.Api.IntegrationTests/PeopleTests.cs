using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TeamTrace.Application.Intake;
using TeamTrace.Domain.Intake;
using TeamTrace.Infrastructure.Members;
using TeamTrace.Infrastructure.Persistence;

namespace TeamTrace.Api.IntegrationTests;

// Workspace invitation links, member management and the notification bell (user-selected 2026-12-14).
public sealed class PeopleTests
{
    // The synthetic OIDC provider signs every account in with this email claim.
    private const string InvitedEmail = "synthetic@example.test";
    private static string Connection => Environment.GetEnvironmentVariable("TEAMTRACE_TEST_DATABASE") ?? throw new InvalidOperationException("Set TEAMTRACE_TEST_DATABASE to an isolated PostgreSQL test database.");

    [Fact]
    public async Task OwnersInviteBySingleUseLinkAndTheInviteeJoinsWithThePresetRole()
    {
        using var factory = await FactoryAsync();
        using var owner = await LoginAsync(factory);
        var workspace = await WorkspaceAsync(factory, await UserAsync(owner));
        using var invitee = await LoginAsync(factory);
        using var latecomer = await LoginAsync(factory);
        var path = $"/api/workspaces/{workspace}";

        using (var invalid = await owner.PostAsJsonAsync(path + "/invitations", new { email = "not an email", role = "Member" }))
            Assert.Equal("InvalidEmail", await CodeAsync(invalid, HttpStatusCode.UnprocessableEntity));
        using (var asOwner = await owner.PostAsJsonAsync(path + "/invitations", new { email = InvitedEmail, role = "Owner" }))
            Assert.Equal("InvalidRole", await CodeAsync(asOwner, HttpStatusCode.UnprocessableEntity));

        // A second link for the same address replaces the first one.
        var first = await InviteAsync(owner, workspace, "Viewer");
        var created = await InviteAsync(owner, workspace, "Member", "  Synthetic@Example.TEST ");
        var token = created.GetProperty("token").GetString()!;
        Assert.Matches("^[A-Za-z0-9_-]{43}$", token);
        Assert.Equal(InvitedEmail, created.GetProperty("invitation").GetProperty("email").GetString());
        var stored = await ReadAsync(factory, db => db.Invitations.AsNoTracking().Where(x => x.WorkspaceId == workspace).OrderBy(x => x.CreatedAt).ToListAsync());
        Assert.Equal([InvitationStatus.Revoked, InvitationStatus.Pending], stored.Select(x => x.Status));
        Assert.Equal(WorkspacePeopleService.Hash(token), stored[1].TokenHash);
        Assert.DoesNotContain(stored, x => x.TokenHash == token);
        using (var replaced = await invitee.PostAsJsonAsync("/api/invitations/accept", new { token = first.GetProperty("token").GetString() }))
            Assert.Equal("InvitationRevoked", await CodeAsync(replaced, HttpStatusCode.Gone));

        var people = await owner.GetFromJsonAsync<JsonElement>(path + "/people");
        Assert.True(people.GetProperty("canManage").GetBoolean());
        Assert.Equal(InvitedEmail, Assert.Single(people.GetProperty("invitations").EnumerateArray()).GetProperty("email").GetString());

        // Preview and accept use the token from the request body.
        var preview = await PostAsync(invitee, "/api/invitations/preview", new { token });
        Assert.Equal("Invite workspace", preview.GetProperty("workspaceName").GetString());
        Assert.Equal("Member", preview.GetProperty("role").GetString());
        Assert.Equal("pending", preview.GetProperty("status").GetString());
        Assert.False(preview.GetProperty("emailMismatch").GetBoolean());
        Assert.Equal(workspace, (await PostAsync(invitee, "/api/invitations/accept", new { token })).GetProperty("workspaceId").GetGuid());
        var inviteeId = await UserAsync(invitee);
        var joined = await ReadAsync(factory, db => db.Members.AsNoTracking().SingleAsync(x => x.WorkspaceId == workspace && x.UserId == inviteeId));
        Assert.Equal((MemberRole.Member, MemberStatus.Active), (joined.Role, joined.Status));

        // The link works once.
        using (var again = await invitee.PostAsJsonAsync("/api/invitations/accept", new { token }))
            Assert.Equal("AlreadyMember", await CodeAsync(again, HttpStatusCode.Conflict));
        using (var reused = await latecomer.PostAsJsonAsync("/api/invitations/accept", new { token }))
            Assert.Equal("InvitationAccepted", await CodeAsync(reused, HttpStatusCode.Gone));
        using (var unknown = await latecomer.PostAsJsonAsync("/api/invitations/accept", new { token = new string('x', 43) }))
            Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);

        // Members see people without emails and cannot invite; owners can still change roles and remove access.
        var asMember = await invitee.GetFromJsonAsync<JsonElement>(path + "/people");
        Assert.False(asMember.GetProperty("canManage").GetBoolean());
        Assert.All(asMember.GetProperty("members").EnumerateArray(), x => Assert.Equal(JsonValueKind.Null, x.GetProperty("email").ValueKind));
        Assert.Empty(asMember.GetProperty("invitations").EnumerateArray());
        using (var denied = await invitee.PostAsJsonAsync(path + "/invitations", new { email = "x@example.test", role = "Viewer" }))
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        var ownerMember = await ReadAsync(factory, db => db.Members.AsNoTracking().SingleAsync(x => x.WorkspaceId == workspace && x.Role == MemberRole.Owner));
        using (var self = await owner.PatchAsJsonAsync($"{path}/people/{ownerMember.Id}", new { role = "Owner", status = "Inactive", expectedVersion = ownerMember.Version }))
            Assert.Equal("CannotRemoveSelf", await CodeAsync(self, HttpStatusCode.Conflict));
        using (var numeric = await owner.PatchAsJsonAsync($"{path}/people/{joined.Id}", new { role = "1", status = "Active", expectedVersion = joined.Version }))
            Assert.Equal(HttpStatusCode.UnprocessableEntity, numeric.StatusCode);
        using (var byMember = await invitee.PatchAsJsonAsync($"{path}/people/{ownerMember.Id}", new { role = "Viewer", status = "Active", expectedVersion = ownerMember.Version }))
            Assert.Equal(HttpStatusCode.Forbidden, byMember.StatusCode);
        using (var promoted = await owner.PatchAsJsonAsync($"{path}/people/{joined.Id}", new { role = "Manager", status = "Active", expectedVersion = joined.Version }))
            Assert.Equal(HttpStatusCode.NoContent, promoted.StatusCode);
        using (var stale = await owner.PatchAsJsonAsync($"{path}/people/{joined.Id}", new { role = "Viewer", status = "Active", expectedVersion = joined.Version }))
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        using (var removed = await owner.PatchAsJsonAsync($"{path}/people/{joined.Id}", new { role = "Manager", status = "Inactive", expectedVersion = joined.Version + 1 }))
            Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        using (var gone = await invitee.GetAsync(path + "/people"))
            Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);

        // A removed member comes back through a new invitation with the new role, on the same membership row.
        var back = await InviteAsync(owner, workspace, "Viewer");
        await PostAsync(invitee, "/api/invitations/accept", new { token = back.GetProperty("token").GetString() });
        var returned = await ReadAsync(factory, db => db.Members.AsNoTracking().SingleAsync(x => x.Id == joined.Id));
        Assert.Equal((MemberRole.Viewer, MemberStatus.Active), (returned.Role, returned.Status));

        var actions = await ReadAsync(factory, db => db.Activities.AsNoTracking().Where(x => x.WorkspaceId == workspace && x.Action.StartsWith("Invitation")).Select(x => x.Reason).ToListAsync());
        Assert.DoesNotContain(actions, x => x != null && x.Contains('@', StringComparison.Ordinal));
    }

    [Fact]
    public async Task RevokedAndMismatchedInvitationsCannotBeAccepted()
    {
        using var factory = await FactoryAsync();
        using var owner = await LoginAsync(factory);
        var workspace = await WorkspaceAsync(factory, await UserAsync(owner));
        using var stranger = await LoginAsync(factory);

        var other = await InviteAsync(owner, workspace, "Member", "someone.else@example.test");
        var otherToken = other.GetProperty("token").GetString()!;
        Assert.True((await PostAsync(stranger, "/api/invitations/preview", new { token = otherToken })).GetProperty("emailMismatch").GetBoolean());
        using (var mismatch = await stranger.PostAsJsonAsync("/api/invitations/accept", new { token = otherToken }))
            Assert.Equal("InvitationEmailMismatch", await CodeAsync(mismatch, HttpStatusCode.Forbidden));

        var revoked = await InviteAsync(owner, workspace, "Member");
        var id = revoked.GetProperty("invitation").GetProperty("id").GetGuid();
        using (var revoke = await owner.PostAsJsonAsync($"/api/workspaces/{workspace}/invitations/{id}/revoke", new { }))
            Assert.Equal(HttpStatusCode.NoContent, revoke.StatusCode);
        using (var twice = await owner.PostAsJsonAsync($"/api/workspaces/{workspace}/invitations/{id}/revoke", new { }))
            Assert.Equal("InvitationClosed", await CodeAsync(twice, HttpStatusCode.Conflict));
        using (var accept = await stranger.PostAsJsonAsync("/api/invitations/accept", new { token = revoked.GetProperty("token").GetString() }))
            Assert.Equal("InvitationRevoked", await CodeAsync(accept, HttpStatusCode.Gone));

        // Expired links are refused as well.
        var expiring = await InviteAsync(owner, workspace, "Member");
        await ReadAsync(factory, db => db.Invitations.Where(x => x.Id == expiring.GetProperty("invitation").GetProperty("id").GetGuid())
            .ExecuteUpdateAsync(x => x.SetProperty(i => i.ExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-1))));
        using (var expired = await stranger.PostAsJsonAsync("/api/invitations/accept", new { token = expiring.GetProperty("token").GetString() }))
            Assert.Equal("InvitationExpired", await CodeAsync(expired, HttpStatusCode.Gone));
        var strangerId = await UserAsync(stranger);
        Assert.False(await ReadAsync(factory, db => db.Members.AnyAsync(x => x.WorkspaceId == workspace && x.UserId == strangerId)));
    }

    [Fact]
    public async Task NotificationsShowTeammateActivityAndAutomaticResultsUntilSeen()
    {
        using var factory = await FactoryAsync();
        using var owner = await LoginAsync(factory);
        var workspace = await WorkspaceAsync(factory, await UserAsync(owner));
        using var teammate = await LoginAsync(factory);
        using var outsider = await LoginAsync(factory);
        await PostAsync(teammate, "/api/invitations/accept", new { token = (await InviteAsync(owner, workspace, "Member")).GetProperty("token").GetString() });

        // The owner's own action is not a notification; the teammate's actions are.
        await PostAsync(owner, $"/api/workspaces/{workspace}/meetings", new { title = "Owner meeting", heldAt = DateTimeOffset.UtcNow, timeZone = "UTC" });
        await PostAsync(teammate, $"/api/workspaces/{workspace}/meetings", new { title = "Teammate meeting", heldAt = DateTimeOffset.UtcNow, timeZone = "UTC" });
        var feed = await owner.GetFromJsonAsync<JsonElement>("/api/notifications");
        var items = feed.GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal(["MeetingCreated", "InvitationAccepted"], items.Select(x => x.GetProperty("action").GetString()));
        Assert.Equal("Teammate meeting", items[0].GetProperty("meetingTitle").GetString());
        Assert.Equal("Invite workspace", items[0].GetProperty("workspaceName").GetString());
        Assert.Equal(2, feed.GetProperty("unreadCount").GetInt32());
        Assert.All(items, x => Assert.True(x.GetProperty("unread").GetBoolean()));

        using (var noCsrf = factory.CreateBrowser())
        using (var anonymous = await noCsrf.PostAsJsonAsync("/api/notifications/seen", new { }))
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        using (var seen = await owner.PostAsJsonAsync("/api/notifications/seen", new { }))
            Assert.Equal(HttpStatusCode.NoContent, seen.StatusCode);
        var after = await owner.GetFromJsonAsync<JsonElement>("/api/notifications");
        Assert.Equal(0, after.GetProperty("unreadCount").GetInt32());
        Assert.Equal(2, after.GetProperty("items").GetArrayLength());

        // Automatic results reach their own requester too; people outside the workspace see nothing.
        await ReadAsync(factory, async db =>
        {
            db.Activities.Add(new ActivityEvent { WorkspaceId = workspace, ActorKind = "System", Action = "AnalysisSucceeded", OccurredAt = DateTimeOffset.UtcNow.AddSeconds(1) });
            return await db.SaveChangesAsync();
        });
        var fresh = await owner.GetFromJsonAsync<JsonElement>("/api/notifications");
        Assert.Equal(1, fresh.GetProperty("unreadCount").GetInt32());
        Assert.Equal("AnalysisSucceeded", fresh.GetProperty("items")[0].GetProperty("action").GetString());
        var none = await outsider.GetFromJsonAsync<JsonElement>("/api/notifications");
        Assert.Equal(0, none.GetProperty("items").GetArrayLength());
    }

    private static async Task<OidcApiFactory> FactoryAsync()
    {
        var factory = new OidcApiFactory(new Dictionary<string, string?> { ["ConnectionStrings:Database"] = Connection });
        await ReadAsync(factory, async db => { await db.Database.MigrateAsync(); return 0; });
        return factory;
    }

    private static async Task<HttpClient> LoginAsync(OidcApiFactory factory)
    {
        var client = factory.CreateBrowser();
        using var login = await client.GetAsync("/api/auth/login/google");
        using var callback = await client.GetAsync(factory.CreateCallback(login.Headers.Location!, "google", subject: Guid.NewGuid().ToString("N")));
        Assert.Equal(HttpStatusCode.Redirect, callback.StatusCode);
        client.DefaultRequestHeaders.Add("X-CSRF-Token", (await client.GetFromJsonAsync<JsonElement>("/api/auth/csrf")).GetProperty("token").GetString());
        return client;
    }

    private static async Task<Guid> UserAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<JsonElement>("/api/auth/me")).GetProperty("userId").GetGuid();

    private static async Task<Guid> WorkspaceAsync(OidcApiFactory factory, Guid owner)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IIntakeService>().BootstrapAsync(owner, "Invite workspace", default);
    }

    private static Task<JsonElement> InviteAsync(HttpClient owner, Guid workspace, string role, string email = InvitedEmail) =>
        PostAsync(owner, $"/api/workspaces/{workspace}/invitations", new { email, role }, HttpStatusCode.Created);

    private static async Task<JsonElement> PostAsync(HttpClient client, string path, object body, HttpStatusCode expected = HttpStatusCode.OK)
    {
        using var response = await client.PostAsJsonAsync(path, body);
        Assert.True(response.StatusCode == expected, $"{path}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<string?> CodeAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        Assert.Equal(expected, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString();
    }

    private static async Task<T> ReadAsync<T>(OidcApiFactory factory, Func<TeamTraceDbContext, Task<T>> read)
    {
        using var scope = factory.Services.CreateScope();
        return await read(scope.ServiceProvider.GetRequiredService<TeamTraceDbContext>());
    }
}
