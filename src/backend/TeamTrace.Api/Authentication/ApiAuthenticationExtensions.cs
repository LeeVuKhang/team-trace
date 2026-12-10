using TeamTrace.Application.Intake;
using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using TeamTrace.Api.Errors;

namespace TeamTrace.Api.Authentication;

public static partial class ApiAuthenticationExtensions
{
    public const string SessionScheme = "TeamTrace.Session";
    public const string LoginRateLimit = "auth-login";
    public const string CsrfHeader = "X-CSRF-Token";

    public static IServiceCollection AddApiAuthentication(this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddSingleton<IValidateOptions<ApiAuthenticationOptions>, ApiAuthenticationOptionsValidator>();
        services.AddOptions<ApiAuthenticationOptions>()
            .Bind(configuration.GetSection(ApiAuthenticationOptions.SectionName))
            .ValidateOnStart();

        var authentication = services.AddAuthentication(SessionScheme)
            .AddCookie(SessionScheme, options =>
            {
                options.Cookie.Name = "__Host-TeamTrace.Session";
                options.Cookie.Path = "/";
                options.Cookie.HttpOnly = true;
                options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
                options.Cookie.SameSite = SameSiteMode.Lax;
                options.SlidingExpiration = false;
                options.Events.OnRedirectToLogin = context => ApiProblemResponses.WriteAsync(context.HttpContext, 401);
                options.Events.OnRedirectToAccessDenied = context => ApiProblemResponses.WriteAsync(context.HttpContext, 403);
            });
        services.AddOptions<Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationOptions>(SessionScheme)
            .Configure<IOptions<ApiAuthenticationOptions>>((cookie, configured) =>
            {
                cookie.ExpireTimeSpan = TimeSpan.FromMinutes(configured.Value.SessionMinutes);
                cookie.Events.OnValidatePrincipal = async context =>
                {
                    var service = context.HttpContext.RequestServices.GetRequiredService<IIntakeService>();
                    if (service.Enabled && (!Guid.TryParse(context.Principal?.FindFirst("internal_user_id")?.Value, out var userId) || !await service.IsUserActiveAsync(userId, context.HttpContext.RequestAborted)))
                    {
                        context.RejectPrincipal();
                        await context.HttpContext.SignOutAsync(SessionScheme);
                        return;
                    }
                    var provider = context.Principal?.FindFirst("provider")?.Value;
                    if (provider is null || configured.Value.FindProvider(provider)?.Enabled != true)
                    {
                        context.RejectPrincipal();
                        await context.HttpContext.SignOutAsync(SessionScheme);
                    }
                };
            });

        var settings = configuration.GetSection(ApiAuthenticationOptions.SectionName)
            .Get<ApiAuthenticationOptions>() ?? new();
        foreach (var provider in new[] { "microsoft", "google" })
        {
            if (settings.FindProvider(provider)?.Enabled == true)
            {
                authentication.AddOpenIdConnect(provider, _ => { });
                services.AddOptions<OpenIdConnectOptions>(provider)
                    .Configure<IOptions<ApiAuthenticationOptions>>((oidc, configured) =>
                        ConfigureProvider(oidc, configured.Value, provider));
            }
        }

        MicrosoftGraphAuthentication.Add(services, configuration, authentication, settings);
        services.AddAuthorization();
        services.AddAntiforgery(options =>
        {
            options.HeaderName = CsrfHeader;
            options.Cookie.Name = "__Host-TeamTrace.Antiforgery";
            options.Cookie.Path = "/";
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.Cookie.SameSite = SameSiteMode.Strict;
        });
        services.AddRateLimiter(options =>
        {
            options.AddPolicy(LoginRateLimit, context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = context.RequestServices.GetRequiredService<IOptions<ApiAuthenticationOptions>>()
                        .Value.LoginAttemptsPerMinute,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0
                }));
            options.OnRejected = (context, _) => new ValueTask(ApiProblemResponses.WriteAsync(context.HttpContext, 429));
        });

        return services;
    }

    internal static void ConfigureProvider(OpenIdConnectOptions oidc, ApiAuthenticationOptions settings,
        string provider, string? scheme = null)
    {
        var configured = settings.FindProvider(provider)!;
        oidc.Authority = provider == "google" ? "https://accounts.google.com"
            : MicrosoftIssuer.ForTenant(configured.TenantId);
        oidc.ClientId = configured.ClientId;
        oidc.ClientSecret = configured.ClientSecret;
        oidc.SignInScheme = SessionScheme;
        scheme ??= provider;
        oidc.CallbackPath = $"/api/auth/callback/{scheme}";
        oidc.RemoteSignOutPath = PathString.Empty;
        oidc.SignedOutCallbackPath = PathString.Empty;
        oidc.ResponseType = OpenIdConnectResponseType.Code;
        oidc.ResponseMode = OpenIdConnectResponseMode.Query;
        oidc.UsePkce = true;
        oidc.RequireHttpsMetadata = true;
        oidc.MapInboundClaims = false;
        // The validated principal is normalized below; preserve its explicit issuer/subject claims.
        oidc.ClaimActions.Clear();
        oidc.SaveTokens = false;
        oidc.GetClaimsFromUserInfoEndpoint = false;
        oidc.UseTokenLifetime = false;
        oidc.RemoteAuthenticationTimeout = TimeSpan.FromMinutes(5);
        oidc.BackchannelTimeout = TimeSpan.FromSeconds(30);
        oidc.Scope.Clear();
        oidc.Scope.Add("openid");
        oidc.Scope.Add("profile");
        oidc.Scope.Add("email");
        oidc.TokenValidationParameters.ValidateIssuer = true;
        oidc.TokenValidationParameters.ValidateAudience = true;
        oidc.TokenValidationParameters.ValidateLifetime = true;
        oidc.TokenValidationParameters.RequireSignedTokens = true;
        oidc.TokenValidationParameters.ValidateIssuerSigningKey = true;
        oidc.TokenValidationParameters.ClockSkew = TimeSpan.FromSeconds(30);
        if (provider == "google")
        {
            oidc.TokenValidationParameters.ValidIssuers = ["https://accounts.google.com", "accounts.google.com"];
        }
        else if (MicrosoftIssuer.IsCommon(configured.TenantId))
        {
            // Multi-tenant + personal accounts: the issuer must be the token's own tenant, never a template.
            oidc.TokenValidationParameters.IssuerValidator = MicrosoftIssuer.ValidateCommon;
        }
        oidc.NonceCookie.Name = $"__Host-TeamTrace.Nonce.{scheme}.";
        oidc.CorrelationCookie.Name = $"__Host-TeamTrace.Correlation.{scheme}.";
        oidc.NonceCookie.Path = "/";
        oidc.CorrelationCookie.Path = "/";
        oidc.NonceCookie.SecurePolicy = CookieSecurePolicy.Always;
        oidc.CorrelationCookie.SecurePolicy = CookieSecurePolicy.Always;

        oidc.Events.OnRedirectToIdentityProvider = context =>
        {
            // Never derive OAuth redirect destinations from an untrusted Host/forwarded header.
            context.ProtocolMessage.RedirectUri = settings.PublicOrigin + oidc.CallbackPath;
            return Task.CompletedTask;
        };
        oidc.Events.OnTokenValidated = context =>
        {
            var subject = context.Principal?.FindFirst("sub")?.Value;
            var issuer = context.Principal?.FindFirst("iss")?.Value;
            if (string.IsNullOrWhiteSpace(subject) || string.IsNullOrWhiteSpace(issuer))
            {
                context.Fail("Missing external identity.");
                return Task.CompletedTask;
            }

            if (provider == "google")
            {
                // Google's two documented issuer forms refer to the same identity namespace.
                issuer = "https://accounts.google.com";
            }

            // Only identity claims enter the session. Provider roles never become TeamTrace roles.
            var identity = new ClaimsIdentity(SessionScheme, "name", ClaimTypes.Role);
            identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, $"{issuer}|{subject}"));
            identity.AddClaim(new Claim("provider", provider));
            identity.AddClaim(new Claim("iss", issuer));
            identity.AddClaim(new Claim("sub", subject));
            foreach (var type in new[] { "name", "email" })
            {
                var value = context.Principal?.FindFirst(type)?.Value;
                if (!string.IsNullOrWhiteSpace(value) && value.Length <= 512)
                {
                    identity.AddClaim(new Claim(type, value));
                }
            }

            context.Principal = new ClaimsPrincipal(identity);
            context.Properties ??= new AuthenticationProperties();
            context.Properties.IsPersistent = false;
            context.Properties.AllowRefresh = false;
            return Task.CompletedTask;
        };
        oidc.Events.OnTicketReceived = async context =>
        {
            var service = context.HttpContext.RequestServices.GetRequiredService<IIntakeService>();
            if (service.Enabled && context.Principal?.Identity is ClaimsIdentity identity)
            {
                var id = await service.ResolveIdentityAsync(provider, identity.FindFirst("iss")!.Value, identity.FindFirst("sub")!.Value, identity.FindFirst("name")?.Value, identity.FindFirst("email")?.Value, context.HttpContext.RequestAborted);
                if (!await service.IsUserActiveAsync(id, context.HttpContext.RequestAborted)) { context.Fail("Account unavailable."); return; }
                identity.AddClaim(new Claim("internal_user_id", id.ToString()));
            }
        };
        oidc.Events.OnRemoteFailure = context =>
        {
            LogFailedSignIn(context.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>()
                .CreateLogger("TeamTrace.Authentication"), provider, context.HttpContext.TraceIdentifier);
            context.HandleResponse();
            return WriteCallbackFailureAsync(context.HttpContext, settings, 400);
        };
        oidc.Events.OnAccessDenied = context =>
        {
            context.HandleResponse();
            return WriteCallbackFailureAsync(context.HttpContext, settings, 403);
        };
    }

    private static Task WriteCallbackFailureAsync(HttpContext context, ApiAuthenticationOptions settings, int statusCode)
    {
        var acceptsHtml = context.Request.GetTypedHeaders().Accept?.Any(value =>
            value.MediaType.Equals("text/html", StringComparison.OrdinalIgnoreCase)
            && (value.Quality ?? 1) > 0) == true;
        if (!acceptsHtml)
        {
            return ApiProblemResponses.WriteAsync(context, statusCode);
        }

        // Only the configured frontend receives this fixed error code. Never forward protocol payloads.
        context.Response.Headers.Vary = "Accept";
        context.Response.Redirect(settings.FrontendOrigin + "/login?error=" + (statusCode == 403 ? "cancelled" : "failed"));
        return Task.CompletedTask;
    }

    [LoggerMessage(1100, LogLevel.Warning, "Sign-in failed for {Provider}. TraceId: {TraceId}")]
    private static partial void LogFailedSignIn(ILogger logger, string provider, string traceId);
}
