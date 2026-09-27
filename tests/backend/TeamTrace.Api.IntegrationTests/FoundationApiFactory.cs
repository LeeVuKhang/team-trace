using System.Collections.Concurrent;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace TeamTrace.Api.IntegrationTests;

public sealed class FoundationApiFactory : WebApplicationFactory<Program>
{
    public CapturedLogs Logs { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Production");
        builder.ConfigureLogging(logging => logging.AddProvider(Logs));
        builder.ConfigureServices(services => services.AddTransient<IStartupFilter, TestEndpoints>());
    }

    private sealed class TestEndpoints : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
        {
            return app =>
            {
                app.UseRouting();
                next(app);
                app.UseEndpoints(endpoints =>
                {
                    endpoints.MapGet("/__tests/throw", (Func<IResult>)(() =>
                        throw new InvalidOperationException("private-provider-payload")));
                    endpoints.MapGet("/__tests/bad-request", (Func<IResult>)(() =>
                        throw new BadHttpRequestException("private-invalid-input")));
                    endpoints.MapPost("/__tests/json", (TestPayload payload) => TypedResults.Ok(payload));
                    endpoints.MapGet("/__tests/unavailable", () => Results.StatusCode(503));
                });
            };
        }
    }

    public sealed record TestPayload(string Text);
}

public sealed record CapturedLog(string Category, int EventId, string Message,
    IReadOnlyDictionary<string, object?> Properties, Exception? Exception);

public sealed class CapturedLogs : ILoggerProvider
{
    private readonly ConcurrentQueue<CapturedLog> _entries = new();
    private readonly ConcurrentDictionary<string, TaskCompletionSource<CapturedLog>> _requests = new();

    public IReadOnlyList<CapturedLog> Entries => _entries.ToArray();

    public ILogger CreateLogger(string categoryName) => new CapturingLogger(this, categoryName);

    public Task<CapturedLog> WaitForRequestAsync(string traceId) =>
        GetRequest(traceId).Task.WaitAsync(TimeSpan.FromSeconds(5));

    public void Dispose()
    {
    }

    private TaskCompletionSource<CapturedLog> GetRequest(string traceId) =>
        _requests.GetOrAdd(traceId, _ => new(TaskCreationOptions.RunContinuationsAsynchronously));

    private sealed class CapturingLogger(CapturedLogs owner, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            var properties = state is IEnumerable<KeyValuePair<string, object?>> values
                ? values.ToDictionary(pair => pair.Key, pair => pair.Value)
                : new Dictionary<string, object?>();
            var entry = new CapturedLog(category, eventId.Id, formatter(state, exception), properties, exception);
            owner._entries.Enqueue(entry);

            if (eventId.Id == 1000 && properties.TryGetValue("TraceId", out var traceId) && traceId is string id)
            {
                owner.GetRequest(id).TrySetResult(entry);
            }
        }
    }
}
