using System.Text;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;
using TeamTrace.Application.Analysis;
using TeamTrace.Application.Intake;
using TeamTrace.Infrastructure.Persistence;

namespace TeamTrace.Api.Endpoints;

public static class IntakeEndpoints
{
    public static void MapIntakeEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/workspaces").RequireAuthorization();
        group.AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            http.Response.Headers.CacheControl = "no-store";
            if (!Guid.TryParse(http.User.FindFirst("internal_user_id")?.Value, out _)) return Results.Unauthorized();
            if (http.Request.Method is not ("GET" or "HEAD"))
            {
                try { await http.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(http); }
                catch (AntiforgeryValidationException) { return Results.Problem(statusCode: 400, title: "Invalid CSRF token."); }
            }
            try { return await next(context); }
            catch (IntakeException e)
            {
                var extensions = e.Code is null ? null : new Dictionary<string, object?> { ["code"] = e.Code };
                return Results.Problem(statusCode: e.Status, title: e.Message, extensions: extensions);
            }
            catch (DbUpdateConcurrencyException) { return Results.Problem(statusCode: 409, title: "Data changed. Reload and retry."); }
        });
        group.MapGet("", (HttpContext h, IIntakeService service, int page = 0) => service.ReadAsync(User(h), null, null, null, "workspaces", page, h.RequestAborted));
        group.MapPost("", async (CreateWorkspace request, HttpContext h, IIntakeService service) =>
        {
            var id = await service.CreateWorkspaceAsync(User(h), request, h.RequestAborted);
            return Results.Created($"/api/workspaces/{id}", new { id });
        });
        group.MapGet("/{workspaceId:guid}", (Guid workspaceId, HttpContext h, IIntakeService s) => s.ReadAsync(User(h), workspaceId, null, null, "workspace", 0, h.RequestAborted));
        group.MapGet("/{workspaceId:guid}/members", (Guid workspaceId, HttpContext h, IIntakeService s, int page = 0) =>
            s.ReadAsync(User(h), workspaceId, null, null, "members", page, h.RequestAborted));
        group.MapGet("/{workspaceId:guid}/meetings", (Guid workspaceId, HttpContext h, IIntakeService s,
            int page = 0, string? search = null, string? state = null) =>
            s.ListMeetingsAsync(User(h), workspaceId, page, search, state, h.RequestAborted));
        group.MapPost("/{workspaceId:guid}/members", (Guid workspaceId, ChangeMember request, HttpContext h, IIntakeService s) => s.ChangeMemberAsync(User(h), workspaceId, null, request, h.RequestAborted));
        group.MapPatch("/{workspaceId:guid}/members/{memberId:guid}", (Guid workspaceId, Guid memberId, ChangeMember request, HttpContext h, IIntakeService s) => s.ChangeMemberAsync(User(h), workspaceId, memberId, request, h.RequestAborted));
        group.MapPost("/{workspaceId:guid}/meetings", (Guid workspaceId, CreateMeeting request, HttpContext h, IIntakeService s) => s.CreateMeetingAsync(User(h), workspaceId, request, h.RequestAborted));
        group.MapGet("/{workspaceId:guid}/meetings/{meetingId:guid}", (Guid workspaceId, Guid meetingId, HttpContext h, IIntakeService s) => s.ReadAsync(User(h), workspaceId, meetingId, null, "meeting", 0, h.RequestAborted));
        group.MapPost("/{workspaceId:guid}/meetings/{meetingId:guid}/archive", async (Guid workspaceId, Guid meetingId, ArchiveRequest request, HttpContext h, IIntakeService s) => { await s.ArchiveAsync(User(h), workspaceId, meetingId, request.ExpectedVersion, h.RequestAborted); return Results.NoContent(); });
        group.MapGet("/{workspaceId:guid}/meetings/{meetingId:guid}/transcript-revisions", (Guid workspaceId, Guid meetingId, HttpContext h, IIntakeService s, int page = 0) => s.ReadAsync(User(h), workspaceId, meetingId, null, "revisions", page, h.RequestAborted));
        group.MapGet("/{workspaceId:guid}/meetings/{meetingId:guid}/transcript-revisions/{revisionId:guid}", (Guid workspaceId, Guid meetingId, Guid revisionId, HttpContext h, IIntakeService s, int page = 0) => s.ReadAsync(User(h), workspaceId, meetingId, revisionId, "revision", page, h.RequestAborted));
        group.MapPost("/{workspaceId:guid}/meetings/{meetingId:guid}/transcript-revisions", ImportAsync);
        app.MapGet("/health/ready", async (TeamTraceDbContext db, IIntakeService service, CancellationToken ct) =>
        {
            try { return service.Enabled && await db.Database.CanConnectAsync(ct) && !(await db.Database.GetPendingMigrationsAsync(ct)).Any() ? Results.Ok(new { status = "ready" }) : Results.StatusCode(503); }
            catch (Exception) { return Results.StatusCode(503); }
        });
    }
    private static Guid User(HttpContext h) => Guid.Parse(h.User.FindFirst("internal_user_id")!.Value);
    private static async Task<IResult> ImportAsync(Guid workspaceId, Guid meetingId, HttpContext h, IIntakeService service, IAnalysisService analysis)
    {
        if (h.Request.ContentLength > VttParser.MaxBytes + 65536) return Results.StatusCode(413);
        if (!h.Request.HasFormContentType) return Results.StatusCode(415);
        var form = await h.Request.ReadFormAsync(h.RequestAborted);
        var file = form.Files.GetFile("file");
        if (file is null || !file.FileName.EndsWith(".vtt", StringComparison.OrdinalIgnoreCase) || !int.TryParse(form["expectedVersion"], out var version)) return Results.Problem(statusCode: 422, title: "A VTT file and expectedVersion are required.");
        if (file.Length > VttParser.MaxBytes) return Results.StatusCode(413);
        string source;
        try
        {
            await using var stream = file.OpenReadStream();
            using var memory = new MemoryStream(); await stream.CopyToAsync(memory, h.RequestAborted);
            var bytes = memory.ToArray(); var offset = bytes.AsSpan().StartsWith(new byte[] { 239, 187, 191 }) ? 3 : 0;
            source = new UTF8Encoding(false, true).GetString(bytes, offset, bytes.Length - offset);
        }
        catch (DecoderFallbackException) { return Results.Problem(statusCode: 422, title: "VTT must be UTF-8."); }
        var user = User(h);
        var ct = h.RequestAborted;
        var imported = await service.ImportAsync(user, workspaceId, meetingId, version, source, form["reason"], ct);
        if (!bool.TryParse(form["startAnalysis"], out var startAnalysis) || !startAnalysis) return Results.Ok(imported);

        try
        {
            var request = new RequestAnalysis(imported.Id, imported.MeetingVersion, $"import:{imported.Id:N}");
            using var scheduling = CancellationTokenSource.CreateLinkedTokenSource(ct);
            scheduling.CancelAfter(TimeSpan.FromSeconds(5));
            var job = await analysis.RequestAsync(user, workspaceId, meetingId, request, scheduling.Token);
            return Results.Accepted($"/api/workspaces/{workspaceId}/meetings/{meetingId}/analysis-runs/{job.Run.Id}",
                imported with { JobId = job.Run.Id });
        }
        catch (AnalysisException e) { return Results.Ok(imported with { AnalysisErrorCode = e.Code }); }
        catch (DbUpdateConcurrencyException) { return Results.Ok(imported with { AnalysisErrorCode = "VersionConflict" }); }
        catch (HttpRequestException) { return Results.Ok(imported with { AnalysisErrorCode = "ModelUnavailable" }); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        { return Results.Ok(imported with { AnalysisErrorCode = "ModelUnavailable" }); }
    }
    public sealed record ArchiveRequest(int ExpectedVersion);
}
