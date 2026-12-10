using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TeamTrace.Application.Abstractions.Integrations;
using TeamTrace.Application.Handoff;
using TeamTrace.Infrastructure.Messaging.RabbitMq;

namespace TeamTrace.Infrastructure.Handoff;

public static class HandoffRegistration
{
    public static IServiceCollection AddTaskHandoff(this IServiceCollection services, IConfiguration configuration)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddOptions<HandoffOptions>().Bind(configuration.GetSection("Handoff"))
            .Validate(o => o.TimeoutSeconds is >= 1 and <= 120 && o.HeartbeatSeconds is >= 1 and <= 300 && o.LeaseSeconds <= 3600 && o.LeaseSeconds > o.HeartbeatSeconds * 2
                && o.MaxAttempts is >= 1 and <= 10 && o.Targets.All(HandoffTargets.Valid)
                && o.Targets.Select(t => (t.WorkspaceId, t.Reference)).Distinct().Count() == o.Targets.Count,
                "Invalid handoff limits or deployment target configuration.").ValidateOnStart();
        services.AddSingleton<HandoffTargets>(); services.AddSingleton<IHandoffTargets>(sp => sp.GetRequiredService<HandoffTargets>());
        services.AddScoped<IHandoffStore, HandoffStore>();
        services.AddScoped<HandoffStore>(sp => (HandoffStore)sp.GetRequiredService<IHandoffStore>());
        services.AddHttpClient<JiraOAuthClient>(client => client.Timeout = Timeout.InfiniteTimeSpan)
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
            .RemoveAllLoggers();
        services.AddScoped<JiraOAuthGrants>();
        services.AddHttpClient<JiraCloudAdapter>(client => client.Timeout = Timeout.InfiniteTimeSpan)
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }).RemoveAllLoggers();
        services.AddSingleton<ITaskDestinationAdapter>(sp => sp.GetRequiredService<JiraCloudAdapter>());
        services.AddSingleton<IHandoffBroker, RabbitHandoffBroker>(); services.AddSingleton<HandoffProcessor>(); return services;
    }
}
