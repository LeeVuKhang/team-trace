using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TeamTrace.Application.Review;

namespace TeamTrace.Infrastructure.Review;

public static class ReviewRegistration
{
    public static IServiceCollection AddOutcomeReview(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<IReviewStore, ReviewStore>();
        services.AddScoped<IReviewReads, ReviewReads>();
        services.AddScoped<IOutcomeReviewService, OutcomeReviewService>();
        return services;
    }
}
