using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;
using TeamTrace.Api.Authentication;
using TeamTrace.Application.Handoff;
using TeamTrace.Infrastructure.Handoff;

namespace TeamTrace.Api.Endpoints;

internal static class JiraOAuthEndpoints
{
    private const string CallbackPath = "/api/integrations/jira/oauth/callback";
    private const string Cookie = "__Secure-TeamTrace.JiraOAuth";
    private static readonly TimeSpan StateLifetime = TimeSpan.FromMinutes(10);
    private sealed record Flow(Guid WorkspaceId, Guid UserId, JiraProjectRequest Project, string State);

    internal static void MapJiraOAuth(this WebApplication app, RouteGroupBuilder workspace)
    {
        workspace.MapGet("/integration-connections/jira/oauth", async (Guid workspaceId, HttpContext context,
            HandoffStore store, JiraOAuthClient client) =>
        {
            await store.CheckJiraOAuthAccess(User(context), workspaceId, context.RequestAborted);
            return new { enabled = client.Enabled };
        });
        workspace.MapPost("/integration-connections/jira/oauth", Start);
        app.MapGet(CallbackPath, Complete).RequireAuthorization();
    }

    private static async Task<IResult> Start(Guid workspaceId, JiraProjectRequest request, HttpContext context,
        HandoffStore store, JiraOAuthClient client, IDataProtectionProvider protection,
        IOptions<ApiAuthenticationOptions> auth)
    {
        var user = User(context);
        await store.CheckJiraOAuthAccess(user, workspaceId, context.RequestAborted);
        var project = JiraOAuthClient.Validate(request);
        var state = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        var redirect = client.AuthorizationUrl(auth.Value.PublicOrigin + CallbackPath, state);
        var flow = new Flow(workspaceId, user, project, state);
        context.Response.Cookies.Append(Cookie,
            Protector(protection).Protect(JsonSerializer.Serialize(flow), StateLifetime), FlowCookie());
        return Results.Ok(new { authorizationUrl = redirect });
    }

    private static async Task<IResult> Complete(string? code, string? state, string? error, HttpContext context,
        HandoffStore store, JiraOAuthClient client, JiraOAuthGrants grants, IDataProtectionProvider protection,
        IOptions<ApiAuthenticationOptions> auth, IOptions<HandoffOptions> handoff)
    {
        context.Response.Headers.CacheControl = "no-store";
        context.Response.Headers["Referrer-Policy"] = "no-referrer";
        if (state is not { Length: 43 } || !context.Request.Cookies.TryGetValue(Cookie, out var sealedFlow)
            || sealedFlow.Length > 4096 || !Guid.TryParse(context.User.FindFirst("internal_user_id")?.Value, out var user))
            return Results.BadRequest();
        Flow? flow;
        try { flow = JsonSerializer.Deserialize<Flow>(Protector(protection).Unprotect(sealedFlow)); }
        catch (Exception e) when (e is CryptographicException or JsonException) { return Results.BadRequest(); }
        if (flow is null || flow.UserId != user || flow.State != state) return Results.BadRequest();
        context.Response.Cookies.Delete(Cookie, FlowCookie());

        var status = error == "access_denied" ? "cancelled" : "JiraOAuthUnavailable";
        if (error is null && code is { Length: > 0 and <= 4096 })
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
            timeout.CancelAfter(TimeSpan.FromSeconds(handoff.Value.TimeoutSeconds));
            try
            {
                await store.CompleteJiraOAuth(user, flow.WorkspaceId, flow.Project, code,
                    auth.Value.PublicOrigin + CallbackPath, client, grants, timeout.Token);
                status = "connected";
            }
            catch (HandoffException e) { status = e.Code; }
            catch (OperationCanceledException) when (!context.RequestAborted.IsCancellationRequested) { }
        }
        var path = $"/app/workspaces/{flow.WorkspaceId:D}/integrations/jira-cloud";
        return Results.Redirect(auth.Value.FrontendOrigin + path + "?jira=" + Uri.EscapeDataString(status));
    }

    private static Guid User(HttpContext context) => Guid.Parse(context.User.FindFirst("internal_user_id")!.Value);
    private static ITimeLimitedDataProtector Protector(IDataProtectionProvider protection) =>
        protection.CreateProtector("TeamTrace.JiraOAuth.State.v1").ToTimeLimitedDataProtector();
    private static CookieOptions FlowCookie() => new()
    {
        HttpOnly = true,
        Secure = true,
        SameSite = SameSiteMode.Lax,
        Path = CallbackPath
    };
}
