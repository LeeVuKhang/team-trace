using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TeamTrace.Infrastructure.Ai.Ollama;
using TeamTrace.Infrastructure.Messaging.RabbitMq;

namespace TeamTrace.Infrastructure.Configuration;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddInfrastructureConfiguration(
        this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<RabbitMqOptions>()
            .Bind(configuration.GetSection(RabbitMqOptions.SectionName))
            .Validate(options => !string.IsNullOrWhiteSpace(options.Host)
                && Uri.CheckHostName(options.Host) != UriHostNameType.Unknown,
                "RabbitMq:Host must be a hostname or IP address without a scheme, port, or credentials.")
            .Validate(options => options.Port is >= 1 and <= 65535,
                "RabbitMq:Port must be between 1 and 65535.")
            .Validate(options => options.OperationTimeoutSeconds is >= 1 and <= 120
                && !string.IsNullOrWhiteSpace(options.Queue) && !string.IsNullOrWhiteSpace(options.Exchange)
                && !string.IsNullOrWhiteSpace(options.DeadLetterQueue) && !string.IsNullOrWhiteSpace(options.DeadLetterExchange),
                "RabbitMq queue names and operation timeout must be configured.")
            .ValidateOnStart();

        services.AddOptions<OllamaOptions>()
            .Bind(configuration.GetSection(OllamaOptions.SectionName))
            .Validate(options => options.BaseUrl is { IsAbsoluteUri: true } uri
                && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
                && string.IsNullOrEmpty(uri.UserInfo)
                && string.IsNullOrEmpty(uri.Query)
                && string.IsNullOrEmpty(uri.Fragment),
                "Ollama:BaseUrl must be an absolute HTTP(S) URL without credentials, query, or fragment.")
            .ValidateOnStart();

        return services;
    }
}
