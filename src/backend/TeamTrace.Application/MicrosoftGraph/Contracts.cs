namespace TeamTrace.Application.MicrosoftGraph;

public static class MicrosoftScopes
{
    public const string ReadCalendar = "Calendars.ReadBasic";
    public const string WriteCalendar = "Calendars.ReadWrite";
    public const string WriteDraft = "Mail.ReadWrite";

    public static bool IsSupported(string? scope) => scope is ReadCalendar or WriteCalendar or WriteDraft;

    public static bool Allows(IEnumerable<string> scopes, string required) =>
        scopes.Contains(required, StringComparer.Ordinal) ||
        (required == ReadCalendar && scopes.Contains(WriteCalendar, StringComparer.Ordinal));

    public static string[] Parse(string? scope) => (scope ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries)
        .Select(value => value.StartsWith("https://graph.microsoft.com/", StringComparison.OrdinalIgnoreCase)
            ? value["https://graph.microsoft.com/".Length..] : value)
        .Select(value => new[] { ReadCalendar, WriteCalendar, WriteDraft }
            .FirstOrDefault(allowed => string.Equals(allowed, value, StringComparison.OrdinalIgnoreCase)))
        .OfType<string>().Distinct(StringComparer.Ordinal).ToArray();
}

public sealed class MicrosoftGraphException(int status, string code) : Exception(code)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
}

public sealed record MicrosoftIdentity(Guid UserId, string Issuer, string Subject);
public sealed record MicrosoftAccount(string Status, Guid? ConnectionId = null, string? Account = null,
    Guid? TenantId = null, string[]? Scopes = null, bool AutoCalendar = false);
public sealed record MicrosoftGrant(Guid TenantId, Guid ObjectId, string? Account, string AccessToken,
    string RefreshToken, DateTimeOffset ExpiresAt, string[] Scopes);

public interface IMicrosoftAccounts
{
    bool Enabled { get; }
    Task<MicrosoftAccount> StatusAsync(MicrosoftIdentity identity, CancellationToken ct);
    Task ConnectAsync(MicrosoftIdentity identity, Guid? expectedConnection, MicrosoftGrant grant, CancellationToken ct);
    Task DisconnectAsync(MicrosoftIdentity identity, CancellationToken ct);

    /// <summary>Turns automatic Outlook calendar entries for confirmed tasks and scheduled meetings on or off.</summary>
    Task<MicrosoftAccount> SetCalendarSyncAsync(MicrosoftIdentity identity, bool enabled, CancellationToken ct);
}
