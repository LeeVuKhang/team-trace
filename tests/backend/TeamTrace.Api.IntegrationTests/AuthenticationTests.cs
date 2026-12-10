using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using TeamTrace.Api.Authentication;

namespace TeamTrace.Api.IntegrationTests;

public sealed class AuthenticationTests
{
    [Theory]
    [InlineData("google", "text/html", true)]
    [InlineData("microsoft", "text/html,application/xhtml+xml,*/*;q=0.8", true)]
    [InlineData("google", "application/json", false)]
    [InlineData("google", "text/html;q=0,application/json", false)]
    [InlineData("google", "*/*", false)]
    public async Task FailedCallbacksGiveBrowserAFixedFrontendDestination(string provider, string accept, bool redirects)
    {
        using var factory = new OidcApiFactory();
        using var client = factory.CreateBrowser();
        using var login = await client.GetAsync($"/api/auth/login/{provider}");
        using var request = new HttpRequestMessage(HttpMethod.Get,
            factory.CreateCallback(login.Headers.Location!, provider, "wrong-nonce"));
        request.Headers.TryAddWithoutValidation("Accept", accept);
        request.Headers.Host = "attacker.example";
        request.Headers.Add("X-Forwarded-Host", "attacker.example");
        using var response = await client.SendAsync(request);
        Assert.Equal(redirects ? HttpStatusCode.Redirect : HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal("no-referrer", Assert.Single(response.Headers.GetValues("Referrer-Policy")));
        if (redirects)
        {
            Assert.Equal(OidcApiFactory.FrontendOrigin + "/login?error=failed", response.Headers.Location?.AbsoluteUri);
            Assert.Equal("", await response.Content.ReadAsStringAsync());
        }
        else
        {
            Assert.Null(response.Headers.Location);
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        }
        using var me = await client.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
    }

    [Theory]
    [InlineData("google", true)]
    [InlineData("microsoft", true)]
    [InlineData("google", false)]
    public async Task ConsentDenialOmitsProviderPayloads(string provider, bool html)
    {
        using var factory = new OidcApiFactory();
        using var client = factory.CreateBrowser();
        using var login = await client.GetAsync($"/api/auth/login/{provider}");
        var state = QueryHelpers.ParseQuery(login.Headers.Location!.Query)["state"].ToString();
        using var request = new HttpRequestMessage(HttpMethod.Get,
            QueryHelpers.AddQueryString($"/api/auth/callback/{provider}", new Dictionary<string, string?>
            {
                ["state"] = state,
                ["error"] = "access_denied",
                ["error_description"] = "private-provider-description"
            }));
        request.Headers.Add("Accept", html ? "text/html" : "application/json");
        using var response = await client.SendAsync(request);
        Assert.Equal(html ? HttpStatusCode.Redirect : HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(html ? OidcApiFactory.FrontendOrigin + "/login?error=cancelled" : null, response.Headers.Location?.AbsoluteUri);
        Assert.DoesNotContain("private-provider-description", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        using var me = await client.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
    }

    [Theory]
    [InlineData("google")]
    [InlineData("microsoft")]
    public async Task CodeFlowCreatesMinimalSessionAndLogoutRequiresCsrf(string provider)
    {
        using var factory = new OidcApiFactory();
        using var client = factory.CreateBrowser();
        using var login = await client.GetAsync($"/api/auth/login/{provider}?returnUrl=/account");
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
        var authorization = Assert.IsType<Uri>(login.Headers.Location);
        var parameters = QueryHelpers.ParseQuery(authorization.Query);
        Assert.Equal("code", parameters["response_type"].ToString());
        Assert.Equal("S256", parameters["code_challenge_method"].ToString());
        Assert.False(parameters.TryGetValue("response_mode", out var responseMode) && responseMode != "query");
        Assert.Equal("openid profile email", parameters["scope"].ToString());
        Assert.Equal($"{OidcApiFactory.ApiOrigin}/api/auth/callback/{provider}", parameters["redirect_uri"].ToString());
        Assert.All(login.Headers.GetValues("Set-Cookie"), cookie =>
        {
            Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("samesite=none", cookie, StringComparison.OrdinalIgnoreCase);
        });

        var callbackUrl = factory.CreateCallback(authorization, provider);
        using var callback = await client.GetAsync(callbackUrl);
        Assert.Equal(HttpStatusCode.Redirect, callback.StatusCode);
        Assert.Equal($"{OidcApiFactory.FrontendOrigin}/account", callback.Headers.Location?.AbsoluteUri);
        Assert.Equal(1, factory.TokenRequests);
        var cookieHeader = Assert.Single(callback.Headers.GetValues("Set-Cookie")
            .Where(cookie => cookie.StartsWith("__Host-TeamTrace.Session=", StringComparison.Ordinal)));
        Assert.Contains("secure", cookieHeader, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", cookieHeader, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", cookieHeader, StringComparison.OrdinalIgnoreCase);
        var cookieValue = cookieHeader.Split(';')[0].Split('=', 2)[1];
        var options = factory.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
            .Get(ApiAuthenticationExtensions.SessionScheme);
        var ticket = Assert.IsType<AuthenticationTicket>(options.TicketDataFormat.Unprotect(cookieValue));
        Assert.Empty(ticket.Properties.GetTokens());
        Assert.False(ticket.Properties.IsPersistent);
        Assert.Equal(TimeSpan.FromMinutes(60), ticket.Properties.ExpiresUtc - ticket.Properties.IssuedUtc);
        Assert.False(ticket.Principal.IsInRole("Owner"));
        Assert.DoesNotContain(ticket.Principal.Claims, claim => claim.Type is "roles" or "nonce" or "access_token");

        using var me = await client.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        Assert.True(me.Headers.CacheControl?.NoStore);
        using var identity = JsonDocument.Parse(await me.Content.ReadAsStringAsync());
        Assert.Equal(provider, identity.RootElement.GetProperty("provider").GetString());
        Assert.Equal(OidcApiFactory.Issuer(provider), identity.RootElement.GetProperty("issuer").GetString());
        Assert.Equal("external-test-user", identity.RootElement.GetProperty("subject").GetString());

        using var missingCsrf = await client.PostAsync("/api/auth/logout", null);
        Assert.Equal(HttpStatusCode.BadRequest, missingCsrf.StatusCode);
        using var stillSignedIn = await client.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.OK, stillSignedIn.StatusCode);
        using var invalidLogout = new HttpRequestMessage(HttpMethod.Post, "/api/auth/logout");
        invalidLogout.Headers.Add(ApiAuthenticationExtensions.CsrfHeader, "invalid-csrf-token");
        using var invalidCsrf = await client.SendAsync(invalidLogout);
        Assert.Equal(HttpStatusCode.BadRequest, invalidCsrf.StatusCode);
        using var csrf = await client.GetAsync("/api/auth/csrf");
        using var csrfBody = JsonDocument.Parse(await csrf.Content.ReadAsStringAsync());
        using var logoutRequest = new HttpRequestMessage(HttpMethod.Post, "/api/auth/logout");
        logoutRequest.Headers.Add(ApiAuthenticationExtensions.CsrfHeader, csrfBody.RootElement.GetProperty("token").GetString());
        using var logout = await client.SendAsync(logoutRequest);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        using var signedOut = await client.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, signedOut.StatusCode);

        using var replay = await client.GetAsync(callbackUrl);
        Assert.Equal(HttpStatusCode.BadRequest, replay.StatusCode);
        Assert.Equal(1, factory.TokenRequests);
    }

    [Theory]
    [InlineData("google", "wrong-issuer")]
    [InlineData("microsoft", "wrong-issuer")]
    [InlineData("google", "wrong-audience")]
    [InlineData("microsoft", "wrong-audience")]
    [InlineData("google", "wrong-signature")]
    [InlineData("microsoft", "wrong-signature")]
    [InlineData("google", "expired")]
    [InlineData("microsoft", "expired")]
    [InlineData("google", "wrong-nonce")]
    [InlineData("google", "missing-nonce")]
    [InlineData("google", "missing-sub")]
    [InlineData("google", "provider-error")]
    public async Task InvalidProviderResponsesCannotCreateSession(string provider, string tokenCase)
    {
        using var factory = new OidcApiFactory();
        using var client = factory.CreateBrowser();
        using var login = await client.GetAsync($"/api/auth/login/{provider}");
        using var callback = await client.GetAsync(factory.CreateCallback(login.Headers.Location!, provider, tokenCase));
        Assert.Equal(HttpStatusCode.BadRequest, callback.StatusCode);
        Assert.Equal("application/problem+json", callback.Content.Headers.ContentType?.MediaType);
        Assert.DoesNotContain("private-", await callback.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        using var me = await client.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
        Assert.All(factory.Logs.Entries, entry =>
        {
            Assert.DoesNotContain("private-", entry.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("synthetic-google-secret", entry.Message, StringComparison.Ordinal);
            Assert.Null(entry.Exception);
        });
    }

    [Fact]
    public async Task CallbackRequiresUnmodifiedStateAndBrowserCorrelation()
    {
        using var factory = new OidcApiFactory();
        using var browser = factory.CreateBrowser();
        using var otherBrowser = factory.CreateBrowser();
        using var login = await browser.GetAsync("/api/auth/login/google");
        var callback = factory.CreateCallback(login.Headers.Location!, "google");
        using var missingCookie = await otherBrowser.GetAsync(callback);
        Assert.Equal(HttpStatusCode.BadRequest, missingCookie.StatusCode);
        using var tamperedState = await browser.GetAsync("/api/auth/callback/google?code=private-code&state=invalid-state");
        Assert.Equal(HttpStatusCode.BadRequest, tamperedState.StatusCode);
        Assert.Equal(0, factory.TokenRequests);
    }

    [Fact]
    public async Task ProviderStateCannotBeReusedAtTheOtherProviderCallback()
    {
        using var factory = new OidcApiFactory();
        using var client = factory.CreateBrowser();
        using var login = await client.GetAsync("/api/auth/login/google");
        var callback = factory.CreateCallback(login.Headers.Location!, "microsoft");
        using var response = await client.GetAsync(callback);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, factory.TokenRequests);
    }

    [Fact]
    public async Task GoogleIssuerAliasesKeepOneIdentityAndOptionalProfileCanBeAbsent()
    {
        using var factory = new OidcApiFactory();
        using var client = factory.CreateBrowser();
        using var login = await client.GetAsync("/api/auth/login/google");
        using var callback = await client.GetAsync(factory.CreateCallback(login.Headers.Location!, "google", "google-legacy-issuer"));
        Assert.Equal(HttpStatusCode.Redirect, callback.StatusCode);
        using var me = await client.GetAsync("/api/auth/me");
        using var body = JsonDocument.Parse(await me.Content.ReadAsStringAsync());
        Assert.Equal("https://accounts.google.com", body.RootElement.GetProperty("issuer").GetString());

        using var withoutProfile = factory.CreateBrowser();
        using var secondLogin = await withoutProfile.GetAsync("/api/auth/login/google");
        using var secondCallback = await withoutProfile.GetAsync(factory.CreateCallback(secondLogin.Headers.Location!, "google", "no-profile"));
        Assert.Equal(HttpStatusCode.Redirect, secondCallback.StatusCode);
        using var secondMe = await withoutProfile.GetAsync("/api/auth/me");
        using var secondBody = JsonDocument.Parse(await secondMe.Content.ReadAsStringAsync());
        Assert.Equal(JsonValueKind.Null, secondBody.RootElement.GetProperty("name").ValueKind);
        Assert.Equal(JsonValueKind.Null, secondBody.RootElement.GetProperty("email").ValueKind);
    }

    [Fact]
    public async Task TamperedAndExpiredSessionCookiesAreRejected()
    {
        using var factory = new OidcApiFactory();
        using var client = factory.CreateBrowser();
        using var login = await client.GetAsync("/api/auth/login/google");
        using var callback = await client.GetAsync(factory.CreateCallback(login.Headers.Location!, "google"));
        Assert.Equal(HttpStatusCode.Redirect, callback.StatusCode);
        using var attacker = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri(OidcApiFactory.ApiOrigin),
            AllowAutoRedirect = false,
            HandleCookies = false
        });
        attacker.DefaultRequestHeaders.Add("Cookie", "__Host-TeamTrace.Session=tampered-value");
        using var tampered = await attacker.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, tampered.StatusCode);
        factory.Clock.Advance(TimeSpan.FromMinutes(61));
        using var expired = await client.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, expired.StatusCode);
    }

    [Fact]
    public async Task ExistingSessionIsRejectedWhenItsProviderIsDisabled()
    {
        using var factory = new OidcApiFactory();
        using var client = factory.CreateBrowser();
        using var login = await client.GetAsync("/api/auth/login/google");
        using var callback = await client.GetAsync(factory.CreateCallback(login.Headers.Location!, "google"));
        Assert.Equal(HttpStatusCode.Redirect, callback.StatusCode);
        factory.Services.GetRequiredService<IOptions<ApiAuthenticationOptions>>().Value.Google.Enabled = false;
        using var me = await client.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
    }

    [Theory]
    [InlineData("https://attacker.example")]
    [InlineData("//attacker.example")]
    [InlineData("/\\attacker.example")]
    [InlineData("javascript:alert(1)")]
    [InlineData("/\r\nLocation: https://attacker.example")]
    [InlineData("")]
    public async Task LoginRejectsUnsafeReturnUrls(string returnUrl)
    {
        using var factory = new OidcApiFactory();
        using var client = factory.CreateBrowser();
        using var response = await client.GetAsync(QueryHelpers.AddQueryString("/api/auth/login/google", "returnUrl", returnUrl));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Null(response.Headers.Location);
    }

    [Fact]
    public async Task CallbackOriginDoesNotTrustRequestHostOrForwardedHeaders()
    {
        using var factory = new OidcApiFactory();
        using var client = factory.CreateBrowser();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/auth/login/google");
        request.Headers.Host = "attacker.example";
        request.Headers.Add("X-Forwarded-Host", "attacker.example");
        request.Headers.Add("X-Forwarded-Proto", "http");
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(OidcApiFactory.ApiOrigin + "/api/auth/callback/google",
            QueryHelpers.ParseQuery(response.Headers.Location!.Query)["redirect_uri"].ToString());
    }

    [Theory]
    [InlineData("GET", "/api/auth/me")]
    [InlineData("GET", "/api/auth/csrf")]
    [InlineData("POST", "/api/auth/logout")]
    [InlineData("POST", "/hubs/processing/negotiate?negotiateVersion=1")]
    public async Task ProtectedEndpointsReturn401WithoutBrowserRedirect(string method, string path)
    {
        // Production: developer user secrets (e.g. enabled providers) must not leak into this test.
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => builder.UseEnvironment("Production"));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Null(response.Headers.Location);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task DisabledProvidersDoNotRequireCredentialsOrPretendToLogIn()
    {
        // Production: developer user secrets (e.g. enabled providers) must not leak into this test.
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => builder.UseEnvironment("Production"));
        using var client = factory.CreateClient();
        using var providers = await client.GetAsync("/api/auth/providers");
        Assert.Equal("[]", await providers.Content.ReadAsStringAsync());
        using var disabled = await client.GetAsync("/api/auth/login/google");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, disabled.StatusCode);
        using var unknown = await client.GetAsync("/api/auth/login/unknown");
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        using var health = await client.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
    }

    [Theory]
    [InlineData("/app/workspaces/11111111-2222-3333-4444-555555555555/meetings/11111111-2222-3333-4444-555555555555/outcomes/11111111-2222-3333-4444-555555555555?revision=11111111-2222-3333-4444-555555555555", true)]
    [InlineData("//attacker.test", false)]
    [InlineData("/app/%2f%2fattacker.test", false)]
    [InlineData("/app/%252f%252fattacker.test", false)]
    [InlineData("/app/../account", false)]
    public async Task ReturnTargetsKeepDeepLinksButRejectEncodedAndTraversalRoutes(string path, bool valid)
    {
        using var factory = new OidcApiFactory(); using var client = factory.CreateBrowser(); using var login = await client.GetAsync("/api/auth/login/google?returnUrl=" + Uri.EscapeDataString(path));
        Assert.Equal(valid ? HttpStatusCode.Redirect : HttpStatusCode.BadRequest, login.StatusCode);
        if (valid) { using var callback = await client.GetAsync(factory.CreateCallback(login.Headers.Location!, "google")); Assert.Equal(OidcApiFactory.FrontendOrigin + path, callback.Headers.Location!.OriginalString); }
    }
    [Fact]
    public async Task LoginAttemptsAreRateLimited()
    {
        using var factory = new OidcApiFactory(new Dictionary<string, string?>
        {
            ["Authentication:LoginAttemptsPerMinute"] = "1"
        });
        using var client = factory.CreateBrowser();
        using var first = await client.GetAsync("/api/auth/login/google");
        Assert.Equal(HttpStatusCode.Redirect, first.StatusCode);
        using var second = await client.GetAsync("/api/auth/login/google");
        Assert.Equal(HttpStatusCode.TooManyRequests, second.StatusCode);
        Assert.Equal("application/problem+json", second.Content.Headers.ContentType?.MediaType);
    }

    [Theory]
    [InlineData("Authentication:PublicOrigin", "http://example.test")]
    [InlineData("Authentication:FrontendOrigin", "https://user:private-value@example.test")]
    [InlineData("Authentication:FrontendOrigin", "https://example.test/")]
    [InlineData("Authentication:Google:ClientId", "")]
    [InlineData("Authentication:Google:ClientSecret", "")]
    [InlineData("Authentication:Microsoft:ClientSecret", "")]
    [InlineData("Authentication:Microsoft:TenantId", "organizations")]
    [InlineData("Authentication:Microsoft:TenantId", "../private-value")]
    [InlineData("Authentication:SessionMinutes", "0")]
    [InlineData("Authentication:LoginAttemptsPerMinute", "0")]
    public void InvalidAuthenticationConfigurationFailsAtStartup(string key, string value)
    {
        using var factory = new OidcApiFactory(new Dictionary<string, string?> { [key] = value });
        var error = StartupAssertions.OptionsValidation(() => factory.CreateBrowser(), factory.Logs);
        Assert.Contains(key, error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("private-value", error.Message, StringComparison.Ordinal);
    }
}
