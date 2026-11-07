using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TeamTrace.Application.Abstractions.Integrations;
using TeamTrace.Application.Handoff;
using TeamTrace.Domain.Handoff;

namespace TeamTrace.Infrastructure.Handoff;

public sealed class HandoffProcessor(IServiceScopeFactory scopes, IHandoffBroker broker, IEnumerable<ITaskDestinationAdapter> adapters,
    IOptions<HandoffOptions> options, ILogger<HandoffProcessor> logger)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly Action<ILogger, Exception?> LogQuarantine = LoggerMessage.Define(LogLevel.Warning, new EventId(3, "HandoffEnvelopeQuarantined"), "Invalid handoff envelope quarantined. No payload is logged.");
    private async Task<T> Store<T>(Func<IHandoffStore, Task<T>> action) { using var scope = scopes.CreateScope(); return await action(scope.ServiceProvider.GetRequiredService<IHandoffStore>()); }
    private async Task Store(Func<IHandoffStore, Task> action) { using var scope = scopes.CreateScope(); await action(scope.ServiceProvider.GetRequiredService<IHandoffStore>()); }
    public async Task<bool> TickAsync(CancellationToken ct)
    {
        await Store(s => s.RecoverAsync(ct));
        var dispatch = await Store(s => s.DispatchAsync(ct));
        if (dispatch is not null)
        {
            try { await broker.PublishAsync(dispatch.Envelope, ct); }
            catch (Exception) when (!ct.IsCancellationRequested) { await Store(s => s.DispatchedAsync(dispatch, false, ct)); throw; }
            await Store(s => s.DispatchedAsync(dispatch, true, ct));
        }
        var delivery = await broker.ReceiveAsync(ct);
        if (delivery is null) return dispatch is not null;
        HandoffClaim? claim;
        try
        {
            var envelope = JsonSerializer.Deserialize<HandoffEnvelope>(delivery.Body, Json) ?? throw new JsonException();
            claim = await Store(s => s.ClaimAsync(envelope, ct));
        }
        catch (Exception e) when (e is JsonException or HandoffException { Code: "InvalidEnvelope" })
        { LogQuarantine(logger, null); await broker.SettleAsync(delivery.Tag, true, ct); return true; }
        if (claim is not null) await Process(claim, ct);
        await broker.SettleAsync(delivery.Tag, false, ct); return true;
    }
    private async Task Process(HandoffClaim claim, CancellationToken ct)
    {
        using var request = CancellationTokenSource.CreateLinkedTokenSource(ct);
        request.CancelAfter(TimeSpan.FromSeconds(options.Value.TimeoutSeconds));
        using var heartbeat = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var renewal = Renew(claim, request, heartbeat.Token);
        try
        {
            var adapter = adapters.SingleOrDefault(x => x.Provider == claim.Connection.Provider);
            DestinationResult result;
            try { result = adapter is null ? new(HandoffStatus.Failed, "DestinationUnavailable") : await adapter.CreateAsync(claim, request.Token); }
            catch (Exception) { result = new(HandoffStatus.Unknown, "DestinationAmbiguous"); }
            // Shutdown/lease loss never turns a possibly submitted create back into Pending.
            await Store(s => s.CompleteAsync(claim, result, ct));
        }
        finally { await heartbeat.CancelAsync(); await renewal; }
    }
    private async Task Renew(HandoffClaim claim, CancellationTokenSource request, CancellationToken ct)
    {
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(options.Value.HeartbeatSeconds));
            while (await timer.WaitForNextTickAsync(ct))
                if (!await Store(s => s.RenewAsync(claim, ct))) { await request.CancelAsync(); return; }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception) { await request.CancelAsync(); }
    }
}
