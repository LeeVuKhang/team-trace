using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Logging;
using TeamTrace.Application.Analysis;

namespace TeamTrace.Infrastructure.Analysis;

public sealed partial class AnalysisProcessor(IServiceScopeFactory scopes, IAnalysisModels models, IAnalysisBroker broker, IOptions<AnalysisOptions> options, ILogger<AnalysisProcessor> logger)
{
    private static readonly Action<ILogger, Exception?> LogQuarantine = LoggerMessage.Define(LogLevel.Warning,
        new EventId(2, "AnalysisEnvelopeQuarantined"), "Analysis envelope quarantined: invalid schema or target. No payload is logged.");
    [LoggerMessage(3, LogLevel.Information, "Analysis {RunId} attempt {Attempt} started after {QueueWaitMs} ms in queue, run age {RunAgeMs} ms")]
    private static partial void LogStarted(ILogger logger, Guid runId, int attempt, double queueWaitMs, double runAgeMs);

    [LoggerMessage(4, LogLevel.Information, "Analysis {RunId} {Stage} {Number} checkpoint reused {Reused}")]
    private static partial void LogCheckpoint(ILogger logger, Guid runId, string stage, int number, bool reused);

    [LoggerMessage(5, LogLevel.Information, "Analysis {RunId} attempt {Attempt} processed in {ElapsedMs} ms")]
    private static partial void LogCompleted(ILogger logger, Guid runId, int attempt, double elapsedMs);

    [LoggerMessage(6, LogLevel.Information, "Analysis {RunId} attempt {Attempt} ended with {ErrorCode} ({Diagnostic}) in {ElapsedMs} ms")]
    private static partial void LogFailed(ILogger logger, Guid runId, int attempt, string errorCode, string? diagnostic, double elapsedMs);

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
        using var processing = CancellationTokenSource.CreateLinkedTokenSource(ct);
        using var logScope = logger.BeginScope(new Dictionary<string, object> { ["AnalysisRunId"] = claim.RunId });
        LogStarted(logger, claim.RunId, claim.Attempt, claim.QueueWaitMs, claim.RunAgeMs);
        var elapsed = Stopwatch.StartNew();
        using var heartbeat = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var renew = RenewAsync(claim, processing, heartbeat.Token);
        try
        {
            var input = await Store(s => s.LoadInputAsync(claim, processing.Token));
            var adapter = models.GetAdapter(claim.Model.Provider);
            var model = claim.Model;
            ModelOutput output;
            if ((model.LongTranscriptVersion == LongTranscriptAnalysis.LegacyVersion || LongTranscriptAnalysis.IsSelective(model.LongTranscriptVersion))
                && adapter is ILongTranscriptAdapter longAdapter
                && !AnalysisContract.FitsInput(model, AnalysisContract.GetSystemPrompt(model.PromptVersion), AnalysisContract.SerializeInput(input, model.PromptVersion)))
            {
                output = await LongTranscriptAnalysis.RunAsync(model, input,
                    (stage, prompt, payload, ids, token) => InferAsync(model, t => longAdapter.GenerateAsync(model, stage, prompt, payload, ids, t), token),
                    (total, token) => Store(s => s.PlanChunksAsync(claim, total, token)),
                    (stage, number, hash, token) => Store(s => s.ReadCheckpointAsync(claim, stage, number, hash, token)),
                    (stage, number, hash, result, token) => Store(s => s.SaveCheckpointAsync(claim, stage, number, hash, result, token)),
                    (stage, number, reused) => LogCheckpoint(logger, claim.RunId, stage, number, reused),
                    processing.Token);
            }
            else
            {
                AnalysisContract.CheckInput(model, input);
                var raw = await InferAsync(model, token => adapter.AnalyzeAsync(model, input, token), processing.Token);
                output = AnalysisContract.Validate(raw, model, input);
            }
            await Store(s => s.CompleteAsync(claim, output, processing.Token));
            LogCompleted(logger, claim.RunId, claim.Attempt, elapsed.Elapsed.TotalMilliseconds);
        }
        catch (ModelException e) { await RecordFailure(e.Code, e.Transient, e.Diagnostic); }
        catch (HttpRequestException) { await RecordFailure("ModelUnavailable", true); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested && processing.IsCancellationRequested)
        {
            // Lease loss fences writes. Recovery owns the retry.
        }
        finally
        {
            await heartbeat.CancelAsync();
            try { await renew; } catch (OperationCanceledException) when (heartbeat.IsCancellationRequested) { }
        }

        async Task RecordFailure(string code, bool transient, string? diagnostic = null)
        {
            await Store(s => s.FailAsync(claim, code, transient, ct));
            LogFailed(logger, claim.RunId, claim.Attempt, code, diagnostic, elapsed.Elapsed.TotalMilliseconds);
        }
    }

    private static async Task<string> InferAsync(ModelReference model, Func<CancellationToken, Task<string>> generate, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(model.TimeoutSeconds));
        try { return await generate(timeout.Token); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new ModelException("ModelTimeout", true);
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
