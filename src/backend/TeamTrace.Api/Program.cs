using TeamTrace.Application.Intake;
using TeamTrace.Infrastructure.Analysis;
using TeamTrace.Infrastructure.Review;
using TeamTrace.Infrastructure.Intake;
using TeamTrace.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using TeamTrace.Api.Authentication;
using TeamTrace.Api.Configuration;
using TeamTrace.Api.Diagnostics;
using TeamTrace.Api.Endpoints;
using TeamTrace.Api.Errors;
using TeamTrace.Api.Hubs;
using TeamTrace.Infrastructure.Configuration;

var builder = WebApplication.CreateBuilder(args);
TeamTrace.Infrastructure.Handoff.HandoffRegistration.AddTaskHandoff(builder.Services, builder.Configuration);

builder.Services.AddProblemDetails(options =>
{
    options.CustomizeProblemDetails = context =>
        context.ProblemDetails.Extensions["traceId"] = context.HttpContext.TraceIdentifier;
});
builder.Services.AddExceptionHandler<ApiExceptionHandler>();
// .NET 8 logs the full exception before invoking IExceptionHandler. Use the sanitized handler log instead.
builder.Logging.AddFilter("Microsoft.AspNetCore.Diagnostics.ExceptionHandlerMiddleware", LogLevel.None);
// Remote authentication failures may include protocol payloads. Emit only our sanitized event.
builder.Logging.AddFilter("Microsoft.AspNetCore.Authentication", LogLevel.None);
builder.Logging.AddJsonConsole(options => options.IncludeScopes = true);
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddHealthChecks();
builder.Services.AddSignalR();
builder.Services.AddApiCors(builder.Configuration);
builder.Services.AddApiAuthentication(builder.Configuration);
builder.Services.AddInfrastructureConfiguration(builder.Configuration);

builder.Services.AddIntake(builder.Configuration);
builder.Services.AddAnalysis(builder.Configuration);
builder.Services.AddOutcomeReview();
builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(o => o.MultipartBodyLengthLimit = VttParser.MaxBytes + 65536);
var app = builder.Build();
if (args.Contains("--migrate", StringComparer.Ordinal))
{
    using var scope = app.Services.CreateScope();
    await scope.ServiceProvider.GetRequiredService<TeamTraceDbContext>().Database.MigrateAsync();
    return;
}
if (args.Contains("--bootstrap", StringComparer.Ordinal))
{
    using var scope = app.Services.CreateScope();
    var owner = Guid.Parse(builder.Configuration["Bootstrap:OwnerId"] ?? throw new InvalidOperationException("Set Bootstrap__OwnerId."));
    var name = builder.Configuration["Bootstrap:WorkspaceName"] ?? "TeamTrace";
    Console.WriteLine(await scope.ServiceProvider.GetRequiredService<IIntakeService>().BootstrapAsync(owner, name, default));
    return;
}

app.UseMiddleware<RequestLoggingMiddleware>();
app.UseExceptionHandler();
app.UseStatusCodePages(context =>
    ApiProblemResponses.WriteAsync(context.HttpContext, context.HttpContext.Response.StatusCode));

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseCors();
app.Use(async (context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/api/auth"))
    {
        context.Response.Headers.CacheControl = "no-store";
        context.Response.Headers["Referrer-Policy"] = "no-referrer";
    }

    await next(context);
});
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapHealthChecks("/health");
app.MapSystemEndpoints();
app.MapIntakeEndpoints();
app.MapAnalysisEndpoints();
app.MapReviewEndpoints();
app.MapHandoffEndpoints();
app.MapAuthenticationEndpoints();
app.MapMicrosoftGraphEndpoints();
app.MapPeopleEndpoints();
app.MapHub<ProcessingHub>("/hubs/processing").RequireAuthorization();

app.Run();

public partial class Program;
