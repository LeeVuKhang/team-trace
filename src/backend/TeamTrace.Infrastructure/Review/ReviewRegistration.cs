using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TeamTrace.Application.Calendar;
using TeamTrace.Application.Review;
using TeamTrace.Infrastructure.Calendar;
using TeamTrace.Infrastructure.MicrosoftGraph;

namespace TeamTrace.Infrastructure.Review;

public static class ReviewRegistration
{
    public static IServiceCollection AddOutcomeReview(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddScoped<OutlookCalendarScheduler>();
        services.AddScoped<IReviewStore, ReviewStore>();
        services.AddScoped<IReviewReads, ReviewReads>();
        services.AddScoped<ITeamCalendar, TeamCalendarReads>();
        services.AddScoped<IOutcomeReviewService, OutcomeReviewService>();
        return services;
    }
}
