using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TeamTrace.Application.MicrosoftGraph;
using TeamTrace.Infrastructure.Persistence;

namespace TeamTrace.Infrastructure.MicrosoftGraph;

public interface IMicrosoftTokenProtection
{
    string Protect(string value);
    string Unprotect(string value);
}

public sealed class MicrosoftAccountStore(
    TeamTraceDbContext db, IOptions<MicrosoftGraphOptions> configured, IMicrosoftTokenProtection protection,
    MicrosoftGraphClient graph, TimeProvider clock, OutlookCalendarScheduler calendar) : IMicrosoftAccounts
{
    public bool Enabled => configured.Value.Enabled;

    public async Task<MicrosoftAccount> StatusAsync(MicrosoftIdentity identity, CancellationToken ct)
    {
        if (!Enabled) return new("disabled");
        var row = await db.MicrosoftConnections.AsNoTracking().SingleOrDefaultAsync(x => x.UserId == identity.UserId, ct);
        if (row is null || row.ProtectedTokens is null) return new("disconnected");
        if (!Matches(row, identity)) return new("reconnect");
        try { _ = protection.Unprotect(row.ProtectedTokens); }
        catch (CryptographicException) { return new("reconnect", row.ConnectionId, row.Account, row.TenantId); }
        return new(row.NeedsReconnect ? "reconnect" : "connected", row.ConnectionId, row.Account, row.TenantId,
            MicrosoftScopes.Parse(row.Scopes), row.AutoCalendarSync);
    }

    public async Task ConnectAsync(MicrosoftIdentity identity, Guid? expectedConnection, MicrosoftGrant grant, CancellationToken ct)
    {
        EnsureEnabled();
        if (!configured.Value.AllowsTenant(grant.TenantId) || grant.ObjectId == Guid.Empty)
            throw new MicrosoftGraphException(409, "MicrosoftAccountMismatch");

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await LockAsync(identity.UserId, ct);
        var row = await db.MicrosoftConnections.SingleOrDefaultAsync(x => x.UserId == identity.UserId, ct);
        var connected = row?.ProtectedTokens is not null;
        if ((connected ? row!.ConnectionId : (Guid?)null) != expectedConnection)
            throw new MicrosoftGraphException(409, "MicrosoftTargetChanged");
        if (connected && (!Matches(row!, identity) || row!.ObjectId != grant.ObjectId))
            throw new MicrosoftGraphException(409, "MicrosoftAccountMismatch");
        if (row is null)
        {
            row = new MicrosoftConnection { UserId = identity.UserId };
            db.MicrosoftConnections.Add(row);
        }

        row.ConnectionId = Guid.NewGuid();
        row.TenantId = grant.TenantId;
        row.ObjectId = grant.ObjectId;
        row.Issuer = identity.Issuer;
        row.Subject = identity.Subject;
        row.Account = grant.Account;
        row.Scopes = string.Join(' ', grant.Scopes);
        row.ProtectedTokens = Seal(new(grant.AccessToken, grant.RefreshToken));
        row.ExpiresAt = grant.ExpiresAt;
        row.NeedsReconnect = false;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task DisconnectAsync(MicrosoftIdentity identity, CancellationToken ct)
    {
        EnsureEnabled();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await LockAsync(identity.UserId, ct);
        var row = await db.MicrosoftConnections.SingleOrDefaultAsync(x => x.UserId == identity.UserId, ct);
        if (row is not null)
        {
            row.ConnectionId = Guid.NewGuid();
            row.Account = null;
            row.Issuer = "";
            row.Subject = "";
            row.ObjectId = Guid.Empty;
            row.TenantId = Guid.Empty;
            row.ExpiresAt = DateTimeOffset.UnixEpoch;
            row.Scopes = "";
            row.ProtectedTokens = null;
            row.NeedsReconnect = false;
            row.AutoCalendarSync = false;
            await db.SaveChangesAsync(ct);
        }
        await transaction.CommitAsync(ct);
    }

    public async Task<MicrosoftAccount> SetCalendarSyncAsync(MicrosoftIdentity identity, bool enabled, CancellationToken ct)
    {
        EnsureEnabled();
        await using (var transaction = await db.Database.BeginTransactionAsync(ct))
        {
            await LockAsync(identity.UserId, ct);
            var row = await db.MicrosoftConnections.SingleOrDefaultAsync(x => x.UserId == identity.UserId, ct);
            if (row is null || row.ProtectedTokens is null || !Matches(row, identity) || row.NeedsReconnect)
                throw new MicrosoftGraphException(409, "MicrosoftReconnectRequired");
            if (enabled && !MicrosoftScopes.Allows(MicrosoftScopes.Parse(row.Scopes), MicrosoftScopes.WriteCalendar))
                throw new MicrosoftGraphException(403, "MicrosoftPermissionRequired");
            var turnedOn = enabled && !row.AutoCalendarSync;
            row.AutoCalendarSync = enabled;
            await db.SaveChangesAsync(ct);
            // Queue items that are already confirmed or scheduled, so turning sync on is not only forward-looking.
            if (turnedOn)
            {
                await calendar.BackfillAsync(identity.UserId, ct);
                await db.SaveChangesAsync(ct);
            }
            await transaction.CommitAsync(ct);
        }
        return await StatusAsync(identity, ct);
    }

    // Keep a personal connection stable for the entire provider operation, including refresh.
    internal async Task<T> UseAsync<T>(MicrosoftIdentity identity, string required, Guid? expectedConnection,
        Func<MicrosoftConnection, string, CancellationToken, Task<T>> operation, CancellationToken ct)
    {
        EnsureEnabled();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await LockAsync(identity.UserId, ct);
        var row = await db.MicrosoftConnections.SingleOrDefaultAsync(x => x.UserId == identity.UserId, ct);
        if (row is null || row.ProtectedTokens is null || !Matches(row, identity) || row.NeedsReconnect)
            throw new MicrosoftGraphException(409, "MicrosoftReconnectRequired");
        if (expectedConnection is not null && expectedConnection != row.ConnectionId)
            throw new MicrosoftGraphException(409, "MicrosoftTargetChanged");
        if (!MicrosoftScopes.Allows(MicrosoftScopes.Parse(row.Scopes), required))
            throw new MicrosoftGraphException(403, "MicrosoftPermissionRequired");
        try
        {
            var tokens = JsonSerializer.Deserialize<StoredTokens>(protection.Unprotect(row.ProtectedTokens))
                ?? throw new CryptographicException();
            if (row.ExpiresAt <= clock.GetUtcNow().AddMinutes(1))
            {
                var refreshed = await graph.RefreshAsync(tokens.Refresh, ct);
                tokens = new(refreshed.Access, refreshed.Refresh ?? tokens.Refresh);
                row.ProtectedTokens = Seal(tokens);
                row.ExpiresAt = clock.GetUtcNow().AddSeconds(refreshed.Lifetime);
                if (refreshed.Scope is not null) row.Scopes = string.Join(' ', MicrosoftScopes.Parse(refreshed.Scope));
                await db.SaveChangesAsync(ct);
                if (!MicrosoftScopes.Allows(MicrosoftScopes.Parse(row.Scopes), required))
                {
                    await transaction.CommitAsync(ct);
                    throw new MicrosoftGraphException(403, "MicrosoftPermissionRequired");
                }
            }
            var result = await operation(row, tokens.Access, ct);
            await transaction.CommitAsync(ct);
            return result;
        }
        catch (MicrosoftGraphException e) when (e.Code == "MicrosoftReconnectRequired")
        {
            row.NeedsReconnect = true;
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            throw;
        }
        catch (CryptographicException)
        {
            throw new MicrosoftGraphException(409, "MicrosoftReconnectRequired");
        }
    }

    private bool Matches(MicrosoftConnection row, MicrosoftIdentity identity) =>
        configured.Value.AllowsTenant(row.TenantId) && row.Issuer == identity.Issuer && row.Subject == identity.Subject;

    private void EnsureEnabled()
    {
        if (!Enabled) throw new MicrosoftGraphException(503, "MicrosoftGraphDisabled");
    }

    private Task<int> LockAsync(Guid user, CancellationToken ct) =>
        db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({'m' + user.ToString()}, 1))", ct);

    private string Seal(StoredTokens tokens) => protection.Protect(JsonSerializer.Serialize(tokens));
    private sealed record StoredTokens(string Access, string Refresh);
}
