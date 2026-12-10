using System.Collections.Concurrent;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using TeamTrace.Infrastructure.MicrosoftGraph;
using TeamTrace.Api.Authentication;

namespace TeamTrace.Api.IntegrationTests;

// The real OIDC handler, state, nonce, PKCE and token validation run against this synthetic backchannel.
public sealed class OidcApiFactory : WebApplicationFactory<Program>
{
    private static readonly string[] Providers = ["microsoft", "google"];
    public const string TenantId = "11111111-2222-3333-4444-555555555555";
    public const string OtherTenantId = "66666666-7777-8888-9999-000000000000";
    /// <summary>Microsoft's fixed tenant for personal accounts (outlook.com, hotmail.com, live.com).</summary>
    public const string ConsumerTenantId = "9188040d-6c67-4c5b-b112-36a304b66dad";
    public const string ApiOrigin = "https://localhost:7080";
    public const string FrontendOrigin = "https://localhost:4200";
    private readonly RSA _rsa = RSA.Create(2048);
    private readonly ConcurrentDictionary<string, PendingCode> _codes = new();
    private readonly IReadOnlyDictionary<string, string?> _overrides;
    private readonly Func<HttpMessageHandler>? _graph;
    private int _tokenRequests;

    public OidcApiFactory(IReadOnlyDictionary<string, string?>? overrides = null, Func<HttpMessageHandler>? graph = null)
    {
        _graph = graph;
        _overrides = overrides ?? new Dictionary<string, string?>();
    }

    public CapturedLogs Logs { get; } = new();
    public AdjustableTimeProvider Clock { get; } = new();
    public int TokenRequests => _tokenRequests;

    public HttpClient CreateBrowser() => CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri(ApiOrigin),
        AllowAutoRedirect = false,
        HandleCookies = true
    });

    public string CreateCallback(Uri authorizationUri, string provider, string tokenCase = "valid", string? subject = null)
    {
        var query = QueryHelpers.ParseQuery(authorizationUri.Query);
        var code = Guid.NewGuid().ToString("N");
        _codes[code] = new(provider, query["nonce"].ToString(), query["code_challenge"].ToString(), tokenCase, query["scope"].ToString(), subject);
        return QueryHelpers.AddQueryString($"/api/auth/callback/{provider}", new Dictionary<string, string?>
        {
            ["code"] = code,
            ["state"] = query["state"].ToString()
        });
    }

    public static string Issuer(string provider) => provider == "google" ? "https://accounts.google.com"
        : $"https://login.microsoftonline.com/{TenantId}/v2.0";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        var repository = new DirectoryInfo(AppContext.BaseDirectory);
        while (repository is not null && !File.Exists(Path.Combine(repository.FullName, "TeamTrace.sln"))) repository = repository.Parent;
        if (repository is null) throw new InvalidOperationException("Run the test host from a TeamTrace checkout.");
        builder.UseContentRoot(Path.Combine(repository.FullName, "src", "backend", "TeamTrace.Api"));
        builder.UseEnvironment("Production");
        builder.ConfigureLogging(logging => logging.AddProvider(Logs));
        var values = new Dictionary<string, string?>
        {
            ["Authentication:PublicOrigin"] = ApiOrigin,
            ["Authentication:FrontendOrigin"] = FrontendOrigin,
            ["Authentication:Microsoft:Enabled"] = "true",
            ["Authentication:Microsoft:TenantId"] = TenantId,
            ["Authentication:Microsoft:ClientId"] = "microsoft-test-client",
            ["Authentication:Microsoft:ClientSecret"] = "synthetic-microsoft-secret",
            ["Authentication:Google:Enabled"] = "true",
            ["Authentication:Google:ClientId"] = "google-test-client",
            ["Authentication:Google:ClientSecret"] = "synthetic-google-secret",
            ["Cors:AllowedOrigins:0"] = FrontendOrigin
        };
        foreach (var pair in _overrides)
        {
            values[pair.Key] = pair.Value;
        }

        // Provider registration runs while the minimal host is being built. Supply bootstrap settings early.
        foreach (var pair in values)
        {
            builder.UseSetting(pair.Key, pair.Value);
        }

        builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(values));
        builder.ConfigureServices(services =>
        {
            services.PostConfigure<CookieAuthenticationOptions>(ApiAuthenticationExtensions.SessionScheme,
                options => options.TimeProvider = Clock);
            if (_graph is not null) services.AddHttpClient<MicrosoftGraphClient>().ConfigurePrimaryHttpMessageHandler(_graph);
            foreach (var provider in Providers.Append("microsoft-graph"))
            {
                services.PostConfigure<OpenIdConnectOptions>(provider, options =>
                {
                    var metadata = new OpenIdConnectConfiguration
                    {
                        Issuer = Issuer(provider),
                        AuthorizationEndpoint = $"https://identity.example/{provider}/authorize",
                        TokenEndpoint = $"https://identity.example/{provider}/token"
                    };
                    metadata.SigningKeys.Add(new RsaSecurityKey(_rsa) { KeyId = "test-signing-key" });
                    options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(metadata);
                    options.Backchannel = new HttpClient(new TokenBackchannel(this));
                });
            }
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            _rsa.Dispose();
        }
    }

    private sealed record PendingCode(string Provider, string Nonce, string CodeChallenge, string TokenCase, string Scope, string? Subject);

    public sealed class AdjustableTimeProvider : TimeProvider
    {
        private DateTimeOffset _utcNow = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => _utcNow;
        public void Advance(TimeSpan duration) => _utcNow += duration;
    }

    private sealed class TokenBackchannel(OidcApiFactory owner) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref owner._tokenRequests);
            var form = QueryHelpers.ParseQuery(await request.Content!.ReadAsStringAsync(cancellationToken));
            if (!owner._codes.TryRemove(form["code"].ToString(), out var pending))
            {
                return new(HttpStatusCode.BadRequest) { Content = JsonContent.Create(new { error = "invalid_grant" }) };
            }

            Assert.Equal($"https://identity.example/{pending.Provider}/token", request.RequestUri?.AbsoluteUri);
            Assert.Equal($"{ApiOrigin}/api/auth/callback/{pending.Provider}", form["redirect_uri"].ToString());
            var credentials = pending.Provider == "microsoft-graph" ? "microsoft" : pending.Provider;
            Assert.Equal($"{credentials}-test-client", form["client_id"].ToString());
            Assert.Equal($"synthetic-{credentials}-secret", form["client_secret"].ToString());
            Assert.Equal(pending.CodeChallenge,
                Base64UrlEncoder.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(form["code_verifier"].ToString()))));

            if (pending.TokenCase == "provider-error")
            {
                return new(HttpStatusCode.BadRequest)
                {
                    Content = JsonContent.Create(new { error = "invalid_grant", error_description = "private-provider-payload" })
                };
            }

            var claims = new List<Claim>
            {
                new("sub", pending.Subject ?? (pending.TokenCase == "wrong-account" ? "different-test-user" : "external-test-user")),
                new("name", "Synthetic User"),
                new("email", "synthetic@example.test"),
                new("roles", "Owner"),
                new("nonce", pending.TokenCase == "wrong-nonce" ? "invalid-nonce" : pending.Nonce)
            };
            // Microsoft tokens carry the signed-in user's tenant; "common" validates issuer against it.
            var tenant = pending.TokenCase switch
            {
                "consumer-account" => ConsumerTenantId,
                "other-tenant" or "tenant-mismatch" => OtherTenantId,
                _ => TenantId
            };
            if (pending.Provider == "microsoft" && pending.TokenCase != "missing-tid")
            {
                claims.Add(new("tid", tenant));
            }

            if (pending.Provider == "microsoft-graph")
            {
                claims.Add(new("tid", pending.TokenCase == "wrong-tenant" ? Guid.Empty.ToString() : tenant));
                claims.Add(new("oid", "09b9ff97-c392-4471-a6f2-4c36aa2e6744"));
                claims.Add(new("preferred_username", "outlook@example.test"));
            }

            if (pending.TokenCase == "missing-sub")
            {
                claims.RemoveAll(claim => claim.Type == "sub");
            }

            if (pending.TokenCase == "missing-nonce")
            {
                claims.RemoveAll(claim => claim.Type == "nonce");
            }

            if (pending.TokenCase == "no-profile")
            {
                claims.RemoveAll(claim => claim.Type is "name" or "email");
            }

            var now = DateTime.UtcNow;
            using var otherKey = RSA.Create(2048);
            var signingKey = new RsaSecurityKey(pending.TokenCase == "wrong-signature" ? otherKey : owner._rsa)
            {
                KeyId = "test-signing-key"
            };
            var token = new JwtSecurityToken(
                pending.TokenCase switch
                {
                    "wrong-issuer" => "https://untrusted.example",
                    "google-legacy-issuer" => "accounts.google.com",
                    "consumer-account" or "other-tenant" => $"https://login.microsoftonline.com/{tenant}/v2.0",
                    _ => Issuer(pending.Provider)
                },
                pending.TokenCase == "wrong-audience" ? "another-client" : $"{credentials}-test-client",
                claims, now.AddHours(-2), pending.TokenCase == "expired" ? now.AddHours(-1) : now.AddMinutes(5),
                new SigningCredentials(signingKey, SecurityAlgorithms.RsaSha256));
            token.Payload["iat"] = new DateTimeOffset(now).ToUnixTimeSeconds();
            var encoded = new JwtSecurityTokenHandler().WriteToken(token);
            return new(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new
                {
                    access_token = "private-access-token",
                    token_type = "Bearer",
                    expires_in = 300,
                    id_token = encoded,
                    refresh_token = "private-refresh-token",
                    scope = pending.TokenCase == "missing-scope" ? "openid" : pending.Scope
                })
            };
        }
    }
}
