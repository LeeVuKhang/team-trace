using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using TeamTrace.Application.Calendar;
using TeamTrace.Application.Review;

namespace TeamTrace.Api.Endpoints;

public static class ReviewEndpoints
{
    public static void MapReviewEndpoints(this WebApplication app)
    {
        var workspace = app.MapGroup("/api/workspaces/{workspaceId:guid}").RequireAuthorization();
        workspace.AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext; http.Response.Headers.CacheControl = "no-store";
            if (!Guid.TryParse(http.User.FindFirst("internal_user_id")?.Value, out _)) return Results.Unauthorized();
            if (http.Request.Method is not ("GET" or "HEAD"))
            {
                try { await http.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(http); }
                catch (AntiforgeryValidationException) { return Problem(400, "InvalidCsrf"); }
            }
            try { return await next(context); }
            catch (ReviewException e) { return Problem(e.Status, e.Code); }
            catch (DbUpdateConcurrencyException) { return Problem(409, "VersionConflict"); }
            catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "IX_activity_event_outcome_id" }) { return Problem(409, "OutcomeTerminal"); }
            catch (NpgsqlException e) when (e.IsTransient) { return Problem(503, "DatabaseUnavailable"); }
            catch (DbUpdateException e) when (e.InnerException is NpgsqlException { IsTransient: true }) { return Problem(503, "DatabaseUnavailable"); }
        });
        workspace.MapGet("/decisions", (Guid workspaceId, HttpContext h, IReviewReads reads, [AsParameters] DecisionFilter filter) => reads.DecisionsAsync(User(h), workspaceId, filter, h.RequestAborted));
        workspace.MapGet("/review-inbox", (Guid workspaceId, HttpContext h, IReviewReads reads, int page = 0) =>
            reads.InboxAsync(User(h), workspaceId, page, h.RequestAborted));
        workspace.MapGet("/team-calendar", (Guid workspaceId, HttpContext h, ITeamCalendar calendar, DateOnly from, DateOnly to) =>
            calendar.ReadAsync(User(h), workspaceId, from, to, h.RequestAborted));
        workspace.MapGet("/review-access", (Guid workspaceId, HttpContext h, IReviewReads reads) => reads.AccessAsync(User(h), workspaceId, h.RequestAborted));
        workspace.MapGet("/review-members", (Guid workspaceId, HttpContext h, IReviewReads reads, string? search = null, string? cursor = null) => reads.MembersAsync(User(h), workspaceId, search, cursor, h.RequestAborted));
        // Preserve the existing workspace activity array/page contract using the same projection as meeting history.
        workspace.MapGet("/activity", (Guid workspaceId, HttpContext h, IReviewReads reads, int page = 0, string? category = null) =>
            reads.LegacyActivityAsync(User(h), workspaceId, page, h.RequestAborted, category));
        var meeting = workspace.MapGroup("/meetings/{meetingId:guid}");
        meeting.MapGet("/outcomes", (Guid workspaceId, Guid meetingId, HttpContext h, IReviewReads reads, [AsParameters] OutcomeFilter filter) => reads.ListAsync(User(h), workspaceId, meetingId, filter, h.RequestAborted));
        meeting.MapGet("/outcomes/{outcomeId:guid}", (Guid workspaceId, Guid meetingId, Guid outcomeId, HttpContext h, IReviewReads reads) => reads.GetAsync(User(h), workspaceId, meetingId, outcomeId, h.RequestAborted));
        meeting.MapGet("/outcomes/{outcomeId:guid}/revisions", (Guid workspaceId, Guid meetingId, Guid outcomeId, HttpContext h, IReviewReads reads, string? cursor = null, int limit = 50) => reads.RevisionsAsync(User(h), workspaceId, meetingId, outcomeId, cursor, limit, h.RequestAborted));
        meeting.MapGet("/outcomes/{outcomeId:guid}/revisions/{revisionId:guid}", (Guid workspaceId, Guid meetingId, Guid outcomeId, Guid revisionId, HttpContext h, IReviewReads reads) => reads.RevisionAsync(User(h), workspaceId, meetingId, outcomeId, revisionId, h.RequestAborted));
        meeting.MapGet("/transcript-revisions/{sourceId:guid}/segments/{segmentId:guid}", (Guid workspaceId, Guid meetingId, Guid sourceId, Guid segmentId, HttpContext h, IReviewReads reads) => reads.SegmentAsync(User(h), workspaceId, meetingId, sourceId, segmentId, h.RequestAborted));
        meeting.MapGet("/transcript-revisions/{sourceId:guid}/segments", (Guid workspaceId, Guid meetingId, Guid sourceId, HttpContext h, IReviewReads reads, string? search = null, int page = 0) =>
            reads.SearchSegmentsAsync(User(h), workspaceId, meetingId, sourceId, search, page, h.RequestAborted));
        meeting.MapGet("/activity", (Guid workspaceId, Guid meetingId, HttpContext h, IReviewReads reads, Guid? outcomeId = null, string? cursor = null, int limit = 50) => reads.ActivityAsync(User(h), workspaceId, meetingId, outcomeId, cursor, limit, h.RequestAborted));
        meeting.MapPost("/outcomes", async (Guid workspaceId, Guid meetingId, ManualDraft request, HttpContext h, IOutcomeReviewService service) =>
        {
            var result = await service.CreateAsync(User(h), workspaceId, meetingId, request, h.RequestAborted);
            return Results.Created($"/api/workspaces/{workspaceId}/meetings/{meetingId}/outcomes/{result.Id}", result);
        });
        meeting.MapPost("/outcomes/{outcomeId:guid}/revisions", (Guid workspaceId, Guid meetingId, Guid outcomeId, CorrectDraft request, HttpContext h, IOutcomeReviewService service) => service.CorrectAsync(User(h), workspaceId, meetingId, outcomeId, request, h.RequestAborted));
        meeting.MapPost("/outcomes/{outcomeId:guid}/confirm", (Guid workspaceId, Guid meetingId, Guid outcomeId, ConfirmDraft request, HttpContext h, IOutcomeReviewService service) => service.ConfirmAsync(User(h), workspaceId, meetingId, outcomeId, request, h.RequestAborted));
        meeting.MapPost("/outcomes/{outcomeId:guid}/reject", (Guid workspaceId, Guid meetingId, Guid outcomeId, RejectDraft request, HttpContext h, IOutcomeReviewService service) => service.RejectAsync(User(h), workspaceId, meetingId, outcomeId, request, h.RequestAborted));
    }
    private static Guid User(HttpContext h) => Guid.Parse(h.User.FindFirst("internal_user_id")!.Value);
    private static IResult Problem(int status, string code) => Results.Problem(statusCode: status, title: "Outcome request could not be completed.", extensions: new Dictionary<string, object?> { ["code"] = code });
}
