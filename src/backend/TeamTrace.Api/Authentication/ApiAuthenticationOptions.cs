using Microsoft.Extensions.Options;

namespace TeamTrace.Api.Authentication;

public sealed class ApiAuthenticationOptions
{
    public const string SectionName = "Authentication";

    public string PublicOrigin { get; set; } = "";
    public string FrontendOrigin { get; set; } = "";
    public int SessionMinutes { get; set; } = 60;
    public int LoginAttemptsPerMinute { get; set; } = 20;
    public OidcProviderOptions Microsoft { get; set; } = new();
    public OidcProviderOptions Google { get; set; } = new();

    public OidcProviderOptions? FindProvider(string provider) => provider switch
    {
        "microsoft" => Microsoft,
        "google" => Google,
        _ => null
    };
}

public sealed class OidcProviderOptions
{
    public bool Enabled { get; set; }
    public string ClientId { get; set; } = "";
    public string ClientSecret { get; set; } = "";
    /// <summary>
    /// Microsoft only: one directory GUID (that directory's accounts), or <c>common</c> for personal Microsoft
    /// accounts and work/school accounts from any directory. Sign-in never grants workspace access.
    /// </summary>
    public string TenantId { get; set; } = "";
}

public sealed class ApiAuthenticationOptionsValidator : IValidateOptions<ApiAuthenticationOptions>
{
    public ValidateOptionsResult Validate(string? name, ApiAuthenticationOptions options)
    {
        var errors = new List<string>();
        if (options.SessionMinutes is < 5 or > 480)
        {
            errors.Add("Authentication:SessionMinutes must be between 5 and 480.");
        }

        if (options.LoginAttemptsPerMinute is < 1 or > 1000)
        {
            errors.Add("Authentication:LoginAttemptsPerMinute must be between 1 and 1000.");
        }

        if (options.Microsoft.Enabled || options.Google.Enabled)
        {
            ValidateOrigin(options.PublicOrigin, "PublicOrigin", errors);
            ValidateOrigin(options.FrontendOrigin, "FrontendOrigin", errors);
        }

        ValidateProvider(options.Google, "Google", errors);
        ValidateProvider(options.Microsoft, "Microsoft", errors);
        if (options.Microsoft.Enabled && !MicrosoftIssuer.IsCommon(options.Microsoft.TenantId)
            && (!Guid.TryParseExact(options.Microsoft.TenantId, "D", out var tenant) || tenant == Guid.Empty))
        {
            errors.Add("Authentication:Microsoft:TenantId must be an explicit directory GUID or \"common\".");
        }

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }

    private static void ValidateOrigin(string value, string key, List<string> errors)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps || string.IsNullOrEmpty(uri.Host)
            || uri.UserInfo.Length != 0 || uri.AbsolutePath != "/"
            || uri.Query.Length != 0 || uri.Fragment.Length != 0
            || !string.Equals(value, uri.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase))
        {
            errors.Add($"Authentication:{key} must be an HTTPS origin without credentials, a path, trailing slash, query, or fragment.");
        }
    }

    private static void ValidateProvider(OidcProviderOptions provider, string name, List<string> errors)
    {
        if (!provider.Enabled)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(provider.ClientId))
        {
            errors.Add($"Authentication:{name}:ClientId is required when enabled.");
        }

        if (string.IsNullOrWhiteSpace(provider.ClientSecret))
        {
            errors.Add($"Authentication:{name}:ClientSecret is required when enabled.");
        }
    }
}
