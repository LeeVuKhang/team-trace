using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.Extensions.Options;
using TeamTrace.Api.Diagnostics;

namespace TeamTrace.Api.Configuration;

public static class CorsServiceCollectionExtensions
{
    public static IServiceCollection AddApiCors(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<ApiCorsOptions>()
            .Bind(configuration.GetSection(ApiCorsOptions.SectionName))
            .Validate(options => options.AllowedOrigins is not null
                && options.AllowedOrigins.All(ApiCorsOptions.IsValidOrigin),
                "Cors:AllowedOrigins must contain only HTTP(S) origins without credentials, paths, trailing slashes, queries, fragments, or wildcards.")
            .ValidateOnStart();

        services.AddCors();
        services.AddOptions<CorsOptions>()
            .Configure<IOptions<ApiCorsOptions>>((cors, options) =>
            {
                cors.AddDefaultPolicy(policy => policy
                    .WithOrigins(options.Value.AllowedOrigins)
                    .AllowAnyHeader()
                    .AllowAnyMethod()
                    .AllowCredentials()
                    .WithExposedHeaders(RequestLoggingMiddleware.TraceHeaderName));
            });

        return services;
    }
}
