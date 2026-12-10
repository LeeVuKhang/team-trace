using System.IdentityModel.Tokens.Jwt;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace TeamTrace.Api.Authentication;

/// <summary>
/// Microsoft identity platform issuer rules. With the <c>common</c> authority the discovery document
/// publishes a <c>{tenantid}</c> template, so each token's issuer is checked against its own <c>tid</c>.
/// </summary>
public static class MicrosoftIssuer
{
    public const string CommonTenant = "common";
    private const string Login = "https://login.microsoftonline.com/";

    public static bool IsCommon(string tenantId) => string.Equals(tenantId, CommonTenant, StringComparison.Ordinal);

    public static string ForTenant(string tenantId) => $"{Login}{tenantId}/v2.0";

    /// <summary>
    /// Accepts the token only when it carries a GUID <c>tid</c> claim and its issuer is exactly that
    /// tenant's v2.0 issuer. Personal Microsoft accounts use their fixed consumer tenant GUID.
    /// </summary>
    public static string ValidateCommon(string issuer, SecurityToken token, TokenValidationParameters parameters)
    {
        var tenant = token switch
        {
            JsonWebToken json when json.TryGetPayloadValue<string>("tid", out var value) => value,
            JwtSecurityToken jwt => jwt.Payload.TryGetValue("tid", out var value) ? value as string : null,
            _ => null,
        };
        if (!Guid.TryParseExact(tenant, "D", out var id) || id == Guid.Empty
            || !string.Equals(issuer, ForTenant(tenant!), StringComparison.Ordinal))
        {
            // Generic message: never echo token contents into errors or logs.
            throw new SecurityTokenInvalidIssuerException("The token issuer does not match its Microsoft tenant.");
        }

        return issuer;
    }
}
