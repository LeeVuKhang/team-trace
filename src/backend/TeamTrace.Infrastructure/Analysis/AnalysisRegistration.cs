using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TeamTrace.Application.Analysis;
using TeamTrace.Infrastructure.Ai.Ollama;
using TeamTrace.Infrastructure.Messaging.RabbitMq;

namespace TeamTrace.Infrastructure.Analysis;

public static class AnalysisRegistration
{
    public static IServiceCollection AddAnalysis(this IServiceCollection services, IConfiguration configuration)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddOptions<AnalysisOptions>().Bind(configuration.GetSection("Analysis"))
            .Validate(o => o.MaxAttempts is >= 1 and <= 10 && o.RetrySeconds is >= 1 and <= 3600 && o.PollMilliseconds is >= 10 and <= 60000
                && o.HeartbeatSeconds >= 1 && o.LeaseSeconds > 2 * o.HeartbeatSeconds && o.TimeoutSeconds is >= 1 and <= 3600
                && o.MaxInputBytes is >= 1 and <= 2097152 && o.MaxResponseBytes is >= 1 and <= 1048576 && o.MaxOutputTokens is >= 1 and <= 1048576
                && o.MapParallelism is >= 1 and <= 4 && o.ContextWindow > o.MaxOutputTokens + AnalysisContract.ChatTemplateReserveTokens,
                "Invalid analysis limits, retries or lease configuration.").ValidateOnStart();
        services.AddScoped<IAnalysisStore, AnalysisStore>();
        services.AddScoped<IAnalysisService, AnalysisService>();
        services.AddSingleton<IAnalysisModels, AnalysisModels>();
        services.AddHttpClient<OllamaAnalysisAdapter>(client => client.Timeout = TimeSpan.FromSeconds(3600));
        services.AddSingleton<IAnalysisModelAdapter>(sp => sp.GetRequiredService<OllamaAnalysisAdapter>());
        services.AddSingleton<IAnalysisBroker, RabbitAnalysisBroker>();
        services.AddSingleton<AnalysisProcessor>();
        return services;
    }
}
