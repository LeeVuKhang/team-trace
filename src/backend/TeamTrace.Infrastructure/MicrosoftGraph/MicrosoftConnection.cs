namespace TeamTrace.Infrastructure.MicrosoftGraph;

public sealed class MicrosoftConnection
{
    public Guid UserId { get; init; }
    public Guid ConnectionId { get; set; }
    public Guid TenantId { get; set; }
    public Guid ObjectId { get; set; }
    public string Issuer { get; set; } = "";
    public string Subject { get; set; } = "";
    public string? Account { get; set; }
    public string Scopes { get; set; } = "";
    public string? ProtectedTokens { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public bool NeedsReconnect { get; set; }
}

public sealed class MicrosoftGraphOptions
{
    public bool Enabled { get; set; }
    public Guid TenantId { get; set; }

    /// <summary>True when sign-in uses the Microsoft "common" authority; any verified tenant is then accepted.</summary>
    public bool AnyTenant { get; set; }

    public bool AllowsTenant(Guid tenant) => tenant != Guid.Empty && (AnyTenant || tenant == TenantId);
    public string ClientId { get; set; } = "";
    public string ClientSecret { get; set; } = "";
    public string? KeyRingPath { get; set; }
}
