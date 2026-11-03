using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;
using TeamTrace.Application.Analysis;
using Npgsql;

namespace TeamTrace.Api.Endpoints;

public static class AnalysisEndpoints
{
    public static void MapAnalysisEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/workspaces/{workspaceId:guid}/meetings/{meetingId:guid}/analysis-runs").RequireAuthorization();
        group.AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext; http.Response.Headers.CacheControl = "no-store";
            if (!Guid.TryParse(http.User.FindFirst("internal_user_id")?.Value, out _)) return Results.Unauthorized();
            if (http.Request.Method == "POST")
            {
                try { await http.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(http); }
                catch (AntiforgeryValidationException) { return Problem(400, "InvalidCsrf"); }
            }
            try { return await next(context); }
            catch (AnalysisException e) { return Problem(e.Status, e.Code); }
            catch (DbUpdateConcurrencyException) { return Problem(409, "VersionConflict"); }
            catch (NpgsqlException e) when (e.IsTransient) { return Problem(503, "DatabaseUnavailable"); }
            catch (DbUpdateException e) when (e.InnerException is NpgsqlException { IsTransient: true }) { return Problem(503, "DatabaseUnavailable"); }
            catch (HttpRequestException) { return Problem(503, "ModelUnavailable"); }
            catch (OperationCanceledException) when (!http.RequestAborted.IsCancellationRequested) { return Problem(503, "ModelUnavailable"); }
        });
        group.MapPost("", async (Guid workspaceId, Guid meetingId, RequestAnalysis request, HttpContext h, IAnalysisService service) =>
        {
            var result = await service.RequestAsync(User(h), workspaceId, meetingId, request, h.RequestAborted);
            var location = $"/api/workspaces/{workspaceId}/meetings/{meetingId}/analysis-runs/{result.Run.Id}";
            return result.Run.Status is "Succeeded" or "Failed" ? Results.Ok(result.Run) : Results.Accepted(location, result.Run);
        });
        group.MapGet("/{runId:guid}", (Guid workspaceId, Guid meetingId, Guid runId, HttpContext h, IAnalysisService service) => service.GetAsync(User(h), workspaceId, meetingId, runId, h.RequestAborted));
        group.MapGet("", (Guid workspaceId, Guid meetingId, HttpContext h, IAnalysisService service, Guid? transcriptRevisionId = null, string? cursor = null, int limit = 50) => service.ListAsync(User(h), workspaceId, meetingId, transcriptRevisionId, cursor, limit, h.RequestAborted));
    }
    private static Guid User(HttpContext h) => Guid.Parse(h.User.FindFirst("internal_user_id")!.Value);
    private static IResult Problem(int status, string code) => Results.Problem(statusCode: status, title: "Analysis request could not be completed.", extensions: new Dictionary<string, object?> { ["code"] = code });
}
