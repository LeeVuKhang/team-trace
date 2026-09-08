namespace TeamTrace.Worker;

public sealed class TranscriptProcessingWorker(
    ILogger<TranscriptProcessingWorker> logger) : BackgroundService
{
    private static readonly Action<ILogger, Exception?> LogWorkerReady =
        LoggerMessage.Define(
            LogLevel.Information,
            new EventId(1, nameof(LogWorkerReady)),
            "Transcript processing worker is ready; the RabbitMQ consumer will be registered with the first processing slice.");

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        LogWorkerReady(logger, null);

        await Task.Delay(Timeout.InfiniteTimeSpan, stoppingToken);
    }
}

