using Microsoft.Extensions.Options;
using TeamTrace.Infrastructure.Analysis;

namespace TeamTrace.Worker;

public sealed class TranscriptProcessingWorker(AnalysisProcessor processor, IOptions<AnalysisOptions> options,
    IConfiguration configuration, ILogger<TranscriptProcessingWorker> logger) : BackgroundService
{
    private static readonly Action<ILogger, Exception?> LogUnavailable = LoggerMessage.Define(LogLevel.Warning,
        new EventId(1, "AnalysisDependencyUnavailable"), "Analysis worker dependency unavailable; retrying. Inspect database, broker and model configuration. No payload is logged.");
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (string.IsNullOrWhiteSpace(configuration.GetConnectionString("Database")))
        {
            LogUnavailable(logger, null); await Task.Delay(Timeout.InfiniteTimeSpan, stoppingToken); return;
        }
        while (!stoppingToken.IsCancellationRequested)
        {
            try { if (await processor.TickAsync(stoppingToken)) continue; }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception) { LogUnavailable(logger, null); }
            await Task.Delay(options.Value.PollMilliseconds, stoppingToken);
        }
    }
}
