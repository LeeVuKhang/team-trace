using Microsoft.AspNetCore.Diagnostics;

namespace TeamTrace.Api.Errors;

public sealed partial class ApiExceptionHandler(ILogger<ApiExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception,
        CancellationToken cancellationToken)
    {
        var statusCode = exception is BadHttpRequestException badRequest
            ? badRequest.StatusCode
            : StatusCodes.Status500InternalServerError;

        if (statusCode >= StatusCodes.Status500InternalServerError)
        {
            // Exception messages can contain provider payloads or meeting content.
            LogServerError(logger, exception.GetType().Name, httpContext.TraceIdentifier);
        }

        await ApiProblemResponses.WriteAsync(httpContext, statusCode);
        return true;
    }

    [LoggerMessage(1002, LogLevel.Error,
        "Request failed with {ExceptionType}. TraceId: {TraceId}")]
    private static partial void LogServerError(ILogger logger, string exceptionType, string traceId);
}
