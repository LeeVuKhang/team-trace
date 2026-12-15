using Microsoft.Extensions.Options;
using TeamTrace.Infrastructure.MicrosoftGraph;

namespace TeamTrace.Api.Background;

/// <summary>Runs in the API host, which owns the Outlook token key ring.</summary>
public sealed partial class OutlookCalendarSyncWorker(IServiceScopeFactory scopes, IOptions<MicrosoftGraphOptions> options,
    ILogger<OutlookCalendarSyncWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var idle = TimeSpan.FromMilliseconds(Math.Clamp(options.Value.CalendarSyncPollMilliseconds, 50, 60_000));
        while (!stoppingToken.IsCancellationRequested)
        {
            var worked = false;
            try
            {
                using var scope = scopes.CreateScope();
                worked = await scope.ServiceProvider.GetRequiredService<OutlookCalendarSyncProcessor>().RunOnceAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception error)
            {
                // Never log tokens or event content; the type is enough to diagnose database/provider outages.
                PassFailed(logger, error.GetType().Name);
            }
            if (worked) continue;
            try { await Task.Delay(idle, stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }

    [LoggerMessage(EventId = 7301, Level = LogLevel.Warning, Message = "Outlook calendar sync pass failed: {ErrorType}")]
    private static partial void PassFailed(ILogger logger, string errorType);
}
