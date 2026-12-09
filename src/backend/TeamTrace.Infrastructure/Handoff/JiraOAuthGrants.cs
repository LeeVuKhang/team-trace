using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TeamTrace.Application.Handoff;
using TeamTrace.Domain.Handoff;
using TeamTrace.Infrastructure.Persistence;

namespace TeamTrace.Infrastructure.Handoff;

public sealed class JiraOAuthGrants(TeamTraceDbContext db, JiraOAuthClient client,
    IOptionsMonitor<HandoffOptions> options, TimeProvider clock)
{
    private const int NonceLength = 12;
    private const int TagLength = 16;

    internal string Seal(IntegrationConnection connection, JiraOAuthTokens tokens)
    {
        using var cipher = CreateCipher();
        var plaintext = JsonSerializer.SerializeToUtf8Bytes(tokens);
        var buffer = new byte[NonceLength + TagLength + plaintext.Length];
        RandomNumberGenerator.Fill(buffer.AsSpan(0, NonceLength));
        try
        {
            cipher.Encrypt(buffer.AsSpan(0, NonceLength), plaintext, buffer.AsSpan(NonceLength + TagLength),
                buffer.AsSpan(NonceLength, TagLength), Purpose(connection));
            return Convert.ToBase64String(buffer);
        }
        finally { CryptographicOperations.ZeroMemory(plaintext); }
    }

    private JiraOAuthTokens Open(IntegrationConnection connection)
    {
        if (connection.JiraOAuthGrant is null) throw new HandoffException(503, "JiraReconnectRequired");
        using var cipher = CreateCipher();
        try
        {
            var buffer = Convert.FromBase64String(connection.JiraOAuthGrant);
            if (buffer.Length <= NonceLength + TagLength) throw new CryptographicException();
            var plaintext = new byte[buffer.Length - NonceLength - TagLength];
            try
            {
                cipher.Decrypt(buffer.AsSpan(0, NonceLength), buffer.AsSpan(NonceLength + TagLength),
                    buffer.AsSpan(NonceLength, TagLength), plaintext, Purpose(connection));
                return JsonSerializer.Deserialize<JiraOAuthTokens>(plaintext) ?? throw new JsonException();
            }
            finally { CryptographicOperations.ZeroMemory(plaintext); }
        }
        catch (Exception e) when (e is CryptographicException or FormatException or JsonException)
        {
            throw new HandoffException(503, "JiraReconnectRequired");
        }
    }

    internal async Task<string> AccessTokenAsync(IntegrationConnection expected, CancellationToken ct)
    {
        // Serialize refresh across processes so only the latest rotating refresh token is stored.
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var connection = await db.Connections.FromSqlInterpolated($"""
            SELECT * FROM integration_connection WHERE workspace_id = {expected.WorkspaceId} AND id = {expected.Id} FOR UPDATE
            """).SingleOrDefaultAsync(ct);
        if (connection is null || connection.JiraCloudId != expected.JiraCloudId || !connection.Enabled)
            throw new HandoffException(409, "ConnectionDisabled");

        var tokens = Open(connection);
        if (tokens.ExpiresAt <= clock.GetUtcNow().AddMinutes(1))
        {
            tokens = await client.Refresh(tokens.Refresh, ct);
            connection.JiraOAuthGrant = Seal(connection, tokens);
            await db.SaveChangesAsync(ct);
        }
        await transaction.CommitAsync(ct);
        return tokens.Access;
    }

    private AesGcm CreateCipher()
    {
        var settings = options.CurrentValue.JiraOAuth;
        if (!settings.IsConfigured) throw new HandoffException(503, "JiraOAuthUnavailable");
        var key = Convert.FromBase64String(settings.EncryptionKey);
        try { return new AesGcm(key, TagLength); }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    private static byte[] Purpose(IntegrationConnection connection) =>
        Encoding.UTF8.GetBytes($"TeamTrace.JiraOAuth.v1/{connection.WorkspaceId:D}/{connection.Id:D}/{connection.JiraCloudId:D}");
}
