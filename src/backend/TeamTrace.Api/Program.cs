using TeamTrace.Api.Configuration;
using TeamTrace.Api.Diagnostics;
using TeamTrace.Api.Endpoints;
using TeamTrace.Api.Errors;
using TeamTrace.Api.Hubs;
using TeamTrace.Infrastructure.Configuration;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddProblemDetails(options =>
{
    options.CustomizeProblemDetails = context =>
        context.ProblemDetails.Extensions["traceId"] = context.HttpContext.TraceIdentifier;
});
builder.Services.AddExceptionHandler<ApiExceptionHandler>();
// .NET 8 logs the full exception before invoking IExceptionHandler. Use the sanitized handler log instead.
builder.Logging.AddFilter("Microsoft.AspNetCore.Diagnostics.ExceptionHandlerMiddleware", LogLevel.None);
builder.Logging.AddJsonConsole(options => options.IncludeScopes = true);
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddHealthChecks();
builder.Services.AddSignalR();
builder.Services.AddApiCors(builder.Configuration);
builder.Services.AddInfrastructureConfiguration(builder.Configuration);

var app = builder.Build();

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

app.MapHealthChecks("/health");
app.MapSystemEndpoints();
app.MapHub<ProcessingHub>("/hubs/processing");

app.Run();

public partial class Program;
