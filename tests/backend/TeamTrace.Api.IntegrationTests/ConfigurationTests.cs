using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TeamTrace.Infrastructure.Ai.Ollama;
using TeamTrace.Infrastructure.Configuration;
using TeamTrace.Infrastructure.Messaging.RabbitMq;

namespace TeamTrace.Api.IntegrationTests;

public sealed class ConfigurationTests
{
    [Theory]
    [InlineData("Cors:AllowedOrigins:0", "*")]
    [InlineData("Cors:AllowedOrigins:0", "http://localhost:4200/")]
    [InlineData("Cors:AllowedOrigins:0", "https://example.com/path")]
    [InlineData("Cors:AllowedOrigins:0", "https://user:secret@example.com")]
    [InlineData("Cors:AllowedOrigins:0", "https://example.com?token=secret")]
    [InlineData("Cors:AllowedOrigins:0", "https://example.com#fragment")]
    [InlineData("Cors:AllowedOrigins:0", "ftp://example.com")]
    [InlineData("Cors:AllowedOrigins:0", "")]
    [InlineData("RabbitMq:Host", "")]
    [InlineData("RabbitMq:Host", "amqp://user:secret@localhost")]
    [InlineData("RabbitMq:Port", "0")]
    [InlineData("RabbitMq:Port", "65536")]
    [InlineData("Ollama:BaseUrl", "/relative")]
    [InlineData("Ollama:BaseUrl", "file:///private/model")]
    [InlineData("Ollama:BaseUrl", "http://user:secret@localhost:11434")]
    [InlineData("Ollama:BaseUrl", "http://localhost:11434?token=secret")]
    public void ApiRejectsInvalidConfigurationDuringStartup(string key, string value)
    {
        var logs = new CapturedLogs();
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.ConfigureLogging(logging => logging.AddProvider(logs));
            builder.ConfigureAppConfiguration((_, configuration) =>
                configuration.AddInMemoryCollection(new Dictionary<string, string?> { [key] = value }));
        });

        var failure = Record.Exception(() => factory.CreateClient());
        // DeferredHost can observe disposal before propagating the real startup exception.
        // In that case require the actual options-validation failure captured by Host.StartAsync;
        // an unrelated ObjectDisposedException must still fail this test.
        OptionsValidationException exception;
        if (failure is ObjectDisposedException)
        {
            Assert.Contains(logs.Entries, entry => entry.Exception is OptionsValidationException);
            exception = logs.Entries.Select(entry => entry.Exception).OfType<OptionsValidationException>().First();
        }
        else exception = Assert.IsType<OptionsValidationException>(failure);
        Assert.Contains(key.Split(':')[0], exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("RabbitMq:Port", "-1")]
    [InlineData("Ollama:BaseUrl", "ftp://localhost")]
    public async Task SharedConfigurationValidationAlsoRunsAtGenericHostStartup(string key, string value)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { [key] = value });
        builder.Services.AddInfrastructureConfiguration(builder.Configuration);
        using var host = builder.Build();

        await Assert.ThrowsAsync<OptionsValidationException>(() => host.StartAsync());
    }

    [Fact]
    public async Task UnconfiguredIntegrationsDoNotRequireCredentialsModelsOrExternalServices()
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });
        builder.Services.AddInfrastructureConfiguration(builder.Configuration);
        using var host = builder.Build();

        await host.StartAsync();
        Assert.Empty(host.Services.GetRequiredService<IOptions<OllamaOptions>>().Value.Model);
        Assert.Empty(host.Services.GetRequiredService<IOptions<RabbitMqOptions>>().Value.Username);
        Assert.Empty(host.Services.GetRequiredService<IOptions<RabbitMqOptions>>().Value.Password);
        await host.StopAsync();
    }
}
