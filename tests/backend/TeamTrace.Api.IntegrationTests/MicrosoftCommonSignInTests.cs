using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace TeamTrace.Api.IntegrationTests;

// TenantId=common: personal Microsoft accounts and work/school accounts from any directory.
public sealed class MicrosoftCommonSignInTests
{
    private static OidcApiFactory Factory(string tenant) =>
        new(new Dictionary<string, string?> { ["Authentication:Microsoft:TenantId"] = tenant });

    private static async Task<(HttpResponseMessage Callback, HttpClient Client)> SignIn(OidcApiFactory factory, string tokenCase)
    {
        var client = factory.CreateBrowser();
        using var login = await client.GetAsync("/api/auth/login/microsoft");
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
        var callback = await client.GetAsync(factory.CreateCallback(login.Headers.Location!, "microsoft", tokenCase));
        return (callback, client);
    }

    [Fact]
    public void CommonUsesTheCommonAuthority()
    {
        using var factory = Factory("common");
        var options = factory.Services.GetRequiredService<IOptionsMonitor<OpenIdConnectOptions>>().Get("microsoft");
        Assert.Equal("https://login.microsoftonline.com/common/v2.0", options.Authority);
    }

    [Theory]
    [InlineData("valid", OidcApiFactory.TenantId)]
    [InlineData("other-tenant", OidcApiFactory.OtherTenantId)]
    [InlineData("consumer-account", OidcApiFactory.ConsumerTenantId)]
    public async Task CommonAcceptsAccountsFromAnyTenantWithTheirOwnIssuer(string tokenCase, string tenant)
    {
        using var factory = Factory("common");
        var (callback, client) = await SignIn(factory, tokenCase);
        using (callback) using (client)
        {
            Assert.Equal(HttpStatusCode.Redirect, callback.StatusCode);
            using var me = await client.GetAsync("/api/auth/me");
            Assert.Equal(HttpStatusCode.OK, me.StatusCode);
            using var identity = JsonDocument.Parse(await me.Content.ReadAsStringAsync());
            // The per-tenant issuer is part of the identity key, so accounts in different tenants never merge.
            Assert.Equal($"https://login.microsoftonline.com/{tenant}/v2.0", identity.RootElement.GetProperty("issuer").GetString());
            Assert.Equal("microsoft", identity.RootElement.GetProperty("provider").GetString());
        }
    }

    [Theory]
    [InlineData("tenant-mismatch")]
    [InlineData("missing-tid")]
    [InlineData("wrong-issuer")]
    [InlineData("wrong-audience")]
    [InlineData("wrong-signature")]
    public async Task CommonRejectsTokensWhoseIssuerIsNotTheirTenant(string tokenCase)
    {
        using var factory = Factory("common");
        var (callback, client) = await SignIn(factory, tokenCase);
        using (callback) using (client)
        {
            Assert.Equal(HttpStatusCode.BadRequest, callback.StatusCode);
            using var me = await client.GetAsync("/api/auth/me");
            Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
            Assert.All(factory.Logs.Entries, entry => Assert.DoesNotContain("private-", entry.Message, StringComparison.Ordinal));
        }
    }

    [Theory]
    [InlineData("other-tenant")]
    [InlineData("consumer-account")]
    public async Task SingleDirectoryConfigurationStillRejectsOtherTenants(string tokenCase)
    {
        using var factory = Factory(OidcApiFactory.TenantId);
        var (callback, client) = await SignIn(factory, tokenCase);
        using (callback) using (client)
        {
            Assert.Equal(HttpStatusCode.BadRequest, callback.StatusCode);
        }
    }
}
