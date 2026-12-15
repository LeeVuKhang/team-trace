using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.DataProtection;
using TeamTrace.Api.Authentication;
using TeamTrace.Application.Intake;
using TeamTrace.Application.MicrosoftGraph;

namespace TeamTrace.Api.Endpoints;

internal static partial class MicrosoftGraphEndpoints
{
    internal static void MapMicrosoftGraphEndpoints(this WebApplication app)
    {
        var account = app.MapGroup("/api/auth/microsoft-graph").RequireAuthorization();
        account.AddEndpointFilter(ProtectAsync);
        account.MapGet("", async (HttpContext context, IMicrosoftAccounts accounts) =>
        {
            if (!accounts.Enabled) return new MicrosoftAccount("disabled");
            var identity = MicrosoftGraphAuthentication.Identity(context.User);
            return identity is null ? new("microsoft-sign-in-required") : await accounts.StatusAsync(identity, context.RequestAborted);
        });
        account.MapPost("/consent", async (ConsentRequest request, HttpContext context, IMicrosoftAccounts accounts,
            IDataProtectionProvider protection) => new
            {
                url = await MicrosoftGraphAuthentication.PrepareAsync(RequireIdentity(context), request.Scope,
                accounts, protection, context.RequestAborted)
            }).RequireRateLimiting(ApiAuthenticationExtensions.LoginRateLimit);
        account.MapGet("/authorize", MicrosoftGraphAuthentication.ChallengeAsync)
            .RequireRateLimiting(ApiAuthenticationExtensions.LoginRateLimit);
        account.MapPost("/disconnect", async (HttpContext context, IMicrosoftAccounts accounts) =>
        {
            await accounts.DisconnectAsync(RequireIdentity(context), context.RequestAborted);
            return Results.NoContent();
        });
        account.MapPost("/calendar-sync", async (CalendarSyncRequest request, HttpContext context, IMicrosoftAccounts accounts) =>
            await accounts.SetCalendarSyncAsync(RequireIdentity(context), request.Enabled, context.RequestAborted));
        MapCalendar(app);
        MapExport(app);
    }

    private static async ValueTask<object?> ProtectAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        http.Response.Headers.CacheControl = "no-store";
        http.Response.Headers["Referrer-Policy"] = "no-referrer";
        if (http.Request.Method != HttpMethods.Get)
        {
            try { await http.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(http); }
            catch (AntiforgeryValidationException) { return Problem(400, "InvalidCsrf"); }
        }
        try { return await next(context); }
        catch (MicrosoftGraphException ex) { return Problem(ex.Status, ex.Code); }
        catch (IntakeException ex) { return Problem(ex.Status, "WorkspaceAccessUnavailable"); }
    }

    private static MicrosoftIdentity RequireIdentity(HttpContext context) => MicrosoftGraphAuthentication.Identity(context.User)
        ?? throw new MicrosoftGraphException(403, "MicrosoftSignInRequired");

    private static IResult Problem(int status, string code) => Results.Problem(statusCode: status,
        title: "The Microsoft request could not be completed.",
        extensions: new Dictionary<string, object?> { ["code"] = code });

    private sealed record ConsentRequest(string Scope);
    private sealed record CalendarSyncRequest(bool Enabled);
}
