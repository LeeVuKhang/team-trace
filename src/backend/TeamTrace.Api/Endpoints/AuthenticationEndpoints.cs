using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using TeamTrace.Api.Authentication;
using TeamTrace.Api.Errors;
using TeamTrace.Application.MicrosoftGraph;

namespace TeamTrace.Api.Endpoints;

public static class AuthenticationEndpoints
{
    private static readonly string[] Providers = ["microsoft", "google"];

    public static IEndpointRouteBuilder MapAuthenticationEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/auth").WithTags("Authentication");

        group.MapGet("/providers", (IOptions<ApiAuthenticationOptions> options) =>
            TypedResults.Ok(Providers
                .Where(provider => options.Value.FindProvider(provider)?.Enabled == true)
                .Select(provider => new { id = provider, loginUrl = $"/api/auth/login/{provider}" })));

        group.MapGet("/login/{provider}", LoginAsync)
            .RequireRateLimiting(ApiAuthenticationExtensions.LoginRateLimit);

        group.MapGet("/me", (HttpContext context, IMicrosoftAccounts accounts) => TypedResults.Ok(new
        {
            userId = context.User.FindFirst("internal_user_id")?.Value,
            provider = context.User.FindFirst("provider")?.Value,
            issuer = context.User.FindFirst("iss")?.Value,
            subject = context.User.FindFirst("sub")?.Value,
            name = context.User.FindFirst("name")?.Value,
            email = context.User.FindFirst("email")?.Value,
            microsoftGraphEnabled = accounts.Enabled
        })).RequireAuthorization();

        group.MapGet("/csrf", (HttpContext context, IAntiforgery antiforgery) =>
        {
            var tokens = antiforgery.GetAndStoreTokens(context);
            return TypedResults.Ok(new { token = tokens.RequestToken, headerName = tokens.HeaderName });
        }).RequireAuthorization();

        group.MapPost("/logout", LogoutAsync).RequireAuthorization();

        return endpoints;
    }

    private static async Task LoginAsync(string provider, string? returnUrl, HttpContext context,
        IOptions<ApiAuthenticationOptions> configured)
    {
        var options = configured.Value;
        var providerOptions = options.FindProvider(provider);
        if (providerOptions is null || !providerOptions.Enabled)
        {
            await ApiProblemResponses.WriteAsync(context, providerOptions is null ? 404 : 503);
            return;
        }

        var path = returnUrl ?? "/";
        if (path.Length > 2048 || !path.StartsWith('/') || path.StartsWith("//", StringComparison.Ordinal)
            || path.Contains('\\') || path.Contains('%') || path.Split('?')[0].Split('/').Any(segment => segment is "." or "..") || path.Any(char.IsControl)
            || !Uri.TryCreate(options.FrontendOrigin + path, UriKind.Absolute, out var target)
            || !string.Equals(target.GetLeftPart(UriPartial.Authority), options.FrontendOrigin,
                StringComparison.OrdinalIgnoreCase))
        {
            await ApiProblemResponses.WriteAsync(context, 400);
            return;
        }

        await context.ChallengeAsync(provider, new AuthenticationProperties
        {
            RedirectUri = target.AbsoluteUri,
            IsPersistent = false,
            AllowRefresh = false
        });
    }

    private static async Task LogoutAsync(HttpContext context, IAntiforgery antiforgery)
    {
        try
        {
            await antiforgery.ValidateRequestAsync(context);
        }
        catch (AntiforgeryValidationException)
        {
            await ApiProblemResponses.WriteAsync(context, 400);
            return;
        }

        await context.SignOutAsync(ApiAuthenticationExtensions.SessionScheme);
        context.Response.StatusCode = StatusCodes.Status204NoContent;
    }
}
