using System.Diagnostics;

namespace TeamTrace.Api.Diagnostics;

public sealed partial class RequestLoggingMiddleware(
    RequestDelegate next,
    ILogger<RequestLoggingMiddleware> logger)
{
    public const string TraceHeaderName = "X-Trace-Id";

    public async Task InvokeAsync(HttpContext context)
    {
        var traceId = Activity.Current?.TraceId.ToString() ?? context.TraceIdentifier;
        context.TraceIdentifier = traceId;
        context.Response.OnStarting(() =>
        {
            context.Response.Headers[TraceHeaderName] = traceId;
            return Task.CompletedTask;
        });

        using var scope = logger.BeginScope(new Dictionary<string, object> { ["TraceId"] = traceId });
        var startedAt = Stopwatch.GetTimestamp();
        var outcome = "Completed";

        try
        {
            await next(context);
        }
        catch (Exception exception)
        {
            outcome = "Failed";
            LogInterruptedRequest(logger, exception.GetType().Name, traceId);
            throw;
        }
        finally
        {
            if (context.RequestAborted.IsCancellationRequested)
            {
                outcome = "Aborted";
            }

            LogRequest(logger, context.Request.Method, context.Request.Path.Value ?? "/",
                context.Response.StatusCode, Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds,
                outcome, traceId);
        }
    }

    [LoggerMessage(1000, LogLevel.Information,
        "HTTP {Method} {Path} returned {StatusCode} in {ElapsedMs} ms. Outcome: {Outcome}. TraceId: {TraceId}")]
    private static partial void LogRequest(ILogger logger, string method, string path,
        int statusCode, double elapsedMs, string outcome, string traceId);

    [LoggerMessage(1001, LogLevel.Error,
        "HTTP pipeline interrupted by {ExceptionType}. TraceId: {TraceId}")]
    private static partial void LogInterruptedRequest(ILogger logger, string exceptionType, string traceId);
}
