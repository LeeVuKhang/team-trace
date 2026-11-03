using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Logging;
using TeamTrace.Application.Analysis;

namespace TeamTrace.Infrastructure.Analysis;

public sealed class AnalysisProcessor(IServiceScopeFactory scopes, IAnalysisModels models, IAnalysisBroker broker, IOptions<AnalysisOptions> options, ILogger<AnalysisProcessor> logger)
{
    private static readonly Action<ILogger, Exception?> LogQuarantine = LoggerMessage.Define(LogLevel.Warning,
        new EventId(2, "AnalysisEnvelopeQuarantined"), "Analysis envelope quarantined: invalid schema or target. No payload is logged.");
    private async Task<T> Store<T>(Func<IAnalysisStore, Task<T>> action)
    {
        using var scope = scopes.CreateScope(); return await action(scope.ServiceProvider.GetRequiredService<IAnalysisStore>());
    }
    private async Task Store(Func<IAnalysisStore, Task> action)
    {
        using var scope = scopes.CreateScope(); await action(scope.ServiceProvider.GetRequiredService<IAnalysisStore>());
    }
    public async Task<bool> TickAsync(CancellationToken ct)
    {
        await Store(s => s.RecoverAsync(ct));
        var dispatch = await Store(s => s.ClaimDispatchAsync(ct));
        if (dispatch is not null)
        {
            try { await broker.PublishAsync(dispatch.Envelope, ct); }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                await Store(s => s.FinishDispatchAsync(dispatch, false, ct)); throw;
            }
            await Store(s => s.FinishDispatchAsync(dispatch, true, ct));
        }
        var delivery = await broker.ReceiveAsync(ct);
        if (delivery is null) return dispatch is not null;
        AnalysisEnvelope envelope;
        try { envelope = JsonSerializer.Deserialize<AnalysisEnvelope>(delivery.Body, AnalysisContract.Json) ?? throw new JsonException(); }
        catch (JsonException) { LogQuarantine(logger, null); await broker.SettleAsync(delivery.Tag, true, ct); return true; }
        RunClaim? claim;
        try { claim = await Store(s => s.ClaimRunAsync(envelope, ct)); }
        catch (ModelException) { LogQuarantine(logger, null); await broker.SettleAsync(delivery.Tag, true, ct); return true; }
        if (claim is not null) await ProcessAsync(claim, ct);
        // State/result or retry schedule is committed before acknowledging.
        await broker.SettleAsync(delivery.Tag, false, ct);
        return true;
    }
    private async Task ProcessAsync(RunClaim claim, CancellationToken ct)
    {
        using var inference = CancellationTokenSource.CreateLinkedTokenSource(ct);
        inference.CancelAfter(TimeSpan.FromSeconds(claim.Model.TimeoutSeconds));
        using var heartbeat = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var renew = RenewAsync(claim, inference, heartbeat.Token);
        try
        {
            var input = await Store(s => s.LoadInputAsync(claim, inference.Token));
            AnalysisContract.CheckInput(claim.Model, input);
            var raw = await models.GetAdapter(claim.Model.Provider).AnalyzeAsync(claim.Model, input, inference.Token);
            var output = AnalysisContract.Validate(raw, claim.Model, input);
            await Store(s => s.CompleteAsync(claim, output, ct));
        }
        catch (ModelException e) { await Store(s => s.FailAsync(claim, e.Code, e.Transient, ct)); }
        catch (HttpRequestException) { await Store(s => s.FailAsync(claim, "ModelUnavailable", true, ct)); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { await Store(s => s.FailAsync(claim, "ModelTimeout", true, ct)); }
        finally
        {
            await heartbeat.CancelAsync();
            try { await renew; } catch (OperationCanceledException) when (heartbeat.IsCancellationRequested) { }
        }
    }
    private async Task RenewAsync(RunClaim claim, CancellationTokenSource inference, CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(options.Value.HeartbeatSeconds));
        try
        {
            while (await timer.WaitForNextTickAsync(ct))
                if (!await Store(s => s.RenewAsync(claim, ct))) { await inference.CancelAsync(); return; }
        }
        catch (Exception) when (!ct.IsCancellationRequested) { await inference.CancelAsync(); throw; }
    }
}
