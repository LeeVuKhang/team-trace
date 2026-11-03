using TeamTrace.Infrastructure.Handoff;

namespace TeamTrace.Worker;

public sealed class TaskHandoffWorker(HandoffProcessor processor, IConfiguration configuration, ILogger<TaskHandoffWorker> logger) : BackgroundService
{
    private static readonly Action<ILogger, Exception?> LogUnavailable = LoggerMessage.Define(LogLevel.Warning,
        new EventId(4, "HandoffDependencyUnavailable"), "Handoff dependency unavailable; inspect database/broker/configuration. No payload is logged.");
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (string.IsNullOrWhiteSpace(configuration.GetConnectionString("Database"))) return;
        while (!stoppingToken.IsCancellationRequested)
        {
            try { if (await processor.TickAsync(stoppingToken)) continue; }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception) { LogUnavailable(logger, null); }
            await Task.Delay(1000, stoppingToken);
        }
    }
}
