using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using TeamTrace.Api.Background;
using TeamTrace.Application.MicrosoftGraph;
using TeamTrace.Infrastructure.MicrosoftGraph;

namespace TeamTrace.Api.Authentication;

internal static class MicrosoftGraphAuthentication
{
    internal const string Scheme = "microsoft-graph";
    internal const string StartPath = "/api/auth/microsoft-graph/authorize";
    private const string FlowItem = "microsoft_graph_flow";
    private static readonly object GrantItem = new();

    internal static void Add(IServiceCollection services, IConfiguration configuration, AuthenticationBuilder authentication,
        ApiAuthenticationOptions settings)
    {
        var enabled = configuration.GetValue<bool>("MicrosoftGraph:Enabled") && settings.Microsoft.Enabled &&
            !string.IsNullOrWhiteSpace(configuration.GetConnectionString("Database"));
        var keyRing = configuration["MicrosoftGraph:KeyRingPath"];
        if (enabled && !string.IsNullOrWhiteSpace(keyRing) && !Path.IsPathFullyQualified(keyRing))
            throw new InvalidOperationException("MicrosoftGraph:KeyRingPath must be an absolute directory.");
        services.AddOptions<MicrosoftGraphOptions>().Configure(options =>
        {
            options.Enabled = enabled;
            options.TenantId = Guid.TryParse(settings.Microsoft.TenantId, out var tenant) ? tenant : Guid.Empty;
            options.AnyTenant = MicrosoftIssuer.IsCommon(settings.Microsoft.TenantId);
            options.ClientId = settings.Microsoft.ClientId;
            options.ClientSecret = settings.Microsoft.ClientSecret;
            options.KeyRingPath = enabled && !string.IsNullOrWhiteSpace(keyRing) ? keyRing : null;
            options.FrontendOrigin = settings.FrontendOrigin;
            options.CalendarSyncPollMilliseconds = configuration.GetValue("MicrosoftGraph:CalendarSyncPollMilliseconds", 3000);
        });
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IMicrosoftTokenProtection, MicrosoftTokenProtection>();
        services.AddScoped<MicrosoftAccountStore>();
        services.AddScoped<IOutlookCalendar, OutlookCalendar>();
        services.AddScoped<IOutlookExport, OutlookExport>();
        services.AddScoped<IMicrosoftAccounts>(sp => sp.GetRequiredService<MicrosoftAccountStore>());
        services.TryAddScoped<OutlookCalendarScheduler>();
        services.AddScoped<OutlookCalendarSyncProcessor>();
        services.AddHttpClient<MicrosoftGraphClient>(client =>
        {
            client.Timeout = TimeSpan.FromSeconds(20);
            client.MaxResponseContentBufferSize = 1024 * 1024;
        }).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
            .RemoveAllLoggers();
        if (!enabled) return;
        services.AddHostedService<OutlookCalendarSyncWorker>();
        authentication.AddOpenIdConnect(Scheme, _ => { });
        services.AddOptions<OpenIdConnectOptions>(Scheme)
            .Configure<IOptions<ApiAuthenticationOptions>>((oidc, configured) => Configure(oidc, configured.Value));
    }

    internal static MicrosoftIdentity? Identity(ClaimsPrincipal? principal) =>
        principal?.FindFirst("provider")?.Value == "microsoft" &&
        Guid.TryParse(principal.FindFirst("internal_user_id")?.Value, out var user) &&
        principal.FindFirst("iss")?.Value is { Length: > 0 } issuer &&
        principal.FindFirst("sub")?.Value is { Length: > 0 } subject ? new(user, issuer, subject) : null;

    internal static async Task<string> PrepareAsync(MicrosoftIdentity identity, string scope,
        IMicrosoftAccounts accounts, IDataProtectionProvider protection, CancellationToken ct)
    {
        if (!accounts.Enabled) throw new MicrosoftGraphException(503, "MicrosoftGraphDisabled");
        if (!MicrosoftScopes.IsSupported(scope)) throw new MicrosoftGraphException(422, "InvalidMicrosoftPermission");
        var status = await accounts.StatusAsync(identity, ct);
        var scopes = (status.Scopes ?? []).Append(scope).Distinct(StringComparer.Ordinal).ToArray();
        var flow = new ConsentFlow(identity, scope, scopes, status.ConnectionId);
        return StartPath + "?request=" + Uri.EscapeDataString(Protector(protection).Protect(JsonSerializer.Serialize(flow), TimeSpan.FromMinutes(5)));
    }

    internal static async Task<IResult> ChallengeAsync(HttpContext context, string? request, IDataProtectionProvider protection,
        IMicrosoftAccounts accounts)
    {
        if (!accounts.Enabled) return Results.StatusCode(503);
        var identity = Identity(context.User);
        if (identity is null) return Results.Forbid();
        ConsentFlow? flow;
        try
        {
            flow = request is { Length: > 0 and <= 4096 }
                ? JsonSerializer.Deserialize<ConsentFlow>(Protector(protection).Unprotect(request))
                : null;
        }
        catch (CryptographicException) { return Results.BadRequest(); }
        catch (JsonException) { return Results.BadRequest(); }
        if (flow is null || flow.Identity != identity) return Results.BadRequest();
        var properties = new AuthenticationProperties();
        properties.Items[FlowItem] = JsonSerializer.Serialize(flow);
        await context.ChallengeAsync(Scheme, properties);
        return Results.Empty;
    }

    private static void Configure(OpenIdConnectOptions oidc, ApiAuthenticationOptions settings)
    {
        ApiAuthenticationExtensions.ConfigureProvider(oidc, settings, "microsoft", Scheme);
        oidc.Scope.Remove("email");
        oidc.Scope.Add("offline_access");
        oidc.BackchannelHttpHandler = new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false };
        oidc.Events.OnRedirectToIdentityProvider = context =>
        {
            context.ProtocolMessage.RedirectUri = settings.PublicOrigin + oidc.CallbackPath;
            var flow = Flow(context.Properties)!;
            context.ProtocolMessage.Scope = string.Join(' ', oidc.Scope.Concat(
                flow.Scopes.Select(scope => "https://graph.microsoft.com/" + scope)));
            context.ProtocolMessage.Prompt = "select_account";
            return Task.CompletedTask;
        };
        oidc.Events.OnTokenValidated = context =>
        {
            var flow = Flow(context.Properties);
            var principal = context.Principal;
            if (flow is null || principal?.FindFirst("iss")?.Value != flow.Identity.Issuer ||
                principal.FindFirst("sub")?.Value != flow.Identity.Subject ||
                !Guid.TryParse(principal.FindFirst("tid")?.Value, out var tenant) || !TenantAllowed(settings, tenant) ||
                !Guid.TryParse(principal.FindFirst("oid")?.Value, out var objectId) || objectId == Guid.Empty)
            {
                context.HttpContext.Items[GrantItem] = "account-mismatch";
                context.Fail("Microsoft account mismatch.");
                return Task.CompletedTask;
            }

            var token = context.TokenEndpointResponse;
            if (token is not null && !string.IsNullOrWhiteSpace(token.AccessToken) && !string.IsNullOrWhiteSpace(token.RefreshToken) &&
                int.TryParse(token.ExpiresIn, NumberStyles.None, CultureInfo.InvariantCulture, out var lifetime) && lifetime is > 0 and <= 86400)
            {
                var scopes = MicrosoftScopes.Parse(token.Scope);
                if (MicrosoftScopes.Allows(scopes, flow.Required))
                {
                    var account = principal.FindFirst("preferred_username")?.Value ?? principal.FindFirst("name")?.Value;
                    var clock = context.HttpContext.RequestServices.GetRequiredService<TimeProvider>();
                    context.HttpContext.Items[GrantItem] = new MicrosoftGrant(tenant, objectId,
                        account is { Length: > 0 and <= 512 } ? account : null,
                        token.AccessToken, token.RefreshToken, clock.GetUtcNow().AddSeconds(lifetime), scopes);
                    return Task.CompletedTask;
                }
                context.HttpContext.Items[GrantItem] = "permission-required";
            }
            context.Fail("Microsoft consent incomplete.");
            return Task.CompletedTask;
        };
        oidc.Events.OnTicketReceived = async context =>
        {
            context.HandleResponse(); // This flow never replaces the application session.
            var session = await context.HttpContext.AuthenticateAsync(ApiAuthenticationExtensions.SessionScheme);
            var flow = Flow(context.Properties);
            if (!session.Succeeded || flow is null || Identity(session.Principal) != flow.Identity ||
                context.HttpContext.Items[GrantItem] is not MicrosoftGrant grant)
            {
                Redirect(context.HttpContext, settings, "account-mismatch");
                return;
            }
            try
            {
                await context.HttpContext.RequestServices.GetRequiredService<IMicrosoftAccounts>().ConnectAsync(
                    flow.Identity, flow.ExpectedConnection, grant, context.HttpContext.RequestAborted);
                Redirect(context.HttpContext, settings, "connected");
            }
            catch (MicrosoftGraphException e)
            {
                Redirect(context.HttpContext, settings, e.Code == "MicrosoftAccountMismatch" ? "account-mismatch" : "changed");
            }
        };
        oidc.Events.OnRemoteFailure = context =>
        {
            context.HandleResponse();
            Redirect(context.HttpContext, settings, context.HttpContext.Items[GrantItem] as string ?? "failed");
            return Task.CompletedTask;
        };
        oidc.Events.OnAccessDenied = context =>
        {
            context.HandleResponse();
            Redirect(context.HttpContext, settings, "cancelled");
            return Task.CompletedTask;
        };
    }

    private static void Redirect(HttpContext context, ApiAuthenticationOptions settings, string status) =>
        context.Response.Redirect(settings.FrontendOrigin + "/account/profile?microsoft=" + status);

    private static bool TenantAllowed(ApiAuthenticationOptions settings, Guid tenant) =>
        tenant != Guid.Empty && (MicrosoftIssuer.IsCommon(settings.Microsoft.TenantId) ||
            (Guid.TryParse(settings.Microsoft.TenantId, out var configured) && tenant == configured));

    private static ConsentFlow? Flow(AuthenticationProperties? properties) =>
        properties?.Items.TryGetValue(FlowItem, out var value) == true && value is not null
            ? JsonSerializer.Deserialize<ConsentFlow>(value) : null;

    private static ITimeLimitedDataProtector Protector(IDataProtectionProvider protection) =>
        protection.CreateProtector("TeamTrace.MicrosoftGraph.Consent.v1").ToTimeLimitedDataProtector();

    private sealed record ConsentFlow(MicrosoftIdentity Identity, string Required, string[] Scopes, Guid? ExpectedConnection);
}

internal sealed class MicrosoftTokenProtection(IDataProtectionProvider provider, IOptions<MicrosoftGraphOptions> options)
    : IMicrosoftTokenProtection
{
    private readonly IDataProtector protector = (options.Value.KeyRingPath is { } path
        ? DataProtectionProvider.Create(new DirectoryInfo(path), settings => settings.SetApplicationName("TeamTrace.MicrosoftGraph"))
        : provider).CreateProtector("TeamTrace.MicrosoftGraph.Tokens.v1");
    public string Protect(string value) => protector.Protect(value);
    public string Unprotect(string value) => protector.Unprotect(value);
}
