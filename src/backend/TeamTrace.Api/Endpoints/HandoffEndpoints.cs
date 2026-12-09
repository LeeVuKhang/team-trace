using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;
using TeamTrace.Application.Abstractions.Integrations;
using TeamTrace.Application.Handoff;
using TeamTrace.Infrastructure.Handoff;

namespace TeamTrace.Api.Endpoints;

public static class HandoffEndpoints
{
    public static void MapHandoffEndpoints(this WebApplication app)
    {
        var workspace = app.MapGroup("/api/workspaces/{workspaceId:guid}").RequireAuthorization();
        workspace.AddEndpointFilter(async (context, next) =>
        {
            var h = context.HttpContext; h.Response.Headers.CacheControl = "no-store";
            if (!Guid.TryParse(h.User.FindFirst("internal_user_id")?.Value, out _)) return Results.Unauthorized();
            if (h.Request.Method is not ("GET" or "HEAD"))
            {
                try { await h.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(h); }
                catch (AntiforgeryValidationException) { return Problem(400, "InvalidCsrf"); }
            }
            try { return await next(context); }
            catch (HandoffException e) { return Problem(e.Status, e.Code); }
            catch (DbUpdateConcurrencyException) { return Problem(409, "VersionConflict"); }
            catch (NpgsqlException e) when (e.IsTransient) { return Problem(503, "DatabaseUnavailable"); }
            catch (DbUpdateException e) when (e.InnerException is NpgsqlException { IsTransient: true }) { return Problem(503, "DatabaseUnavailable"); }
        });
        workspace.MapGet("/integration-targets", (Guid workspaceId, HttpContext h, IHandoffStore store) => store.TargetsAsync(User(h), workspaceId, h.RequestAborted));
        workspace.MapGet("/integration-connections", (Guid workspaceId, HttpContext h, IHandoffStore store, string? cursor = null,
            string? provider = null, bool enabledOnly = false) => store.ConnectionsAsync(User(h), workspaceId, cursor, h.RequestAborted, provider, enabledOnly));
        workspace.MapPost("/integration-connections", async (Guid workspaceId, CreateConnection request, HttpContext h, IHandoffStore store) =>
        {
            var result = await store.CreateConnectionAsync(User(h), workspaceId, request, h.RequestAborted);
            return Results.Created($"/api/workspaces/{workspaceId}/integration-connections/{result.Id}", result);
        });
        workspace.MapPatch("/integration-connections/{connectionId:guid}", (Guid workspaceId, Guid connectionId, UpdateConnection request, HttpContext h, IHandoffStore store) => store.UpdateConnectionAsync(User(h), workspaceId, connectionId, request, h.RequestAborted));
        app.MapJiraOAuth(workspace);
        var outcome = workspace.MapGroup("/meetings/{meetingId:guid}/outcomes/{outcomeId:guid}/handoffs");
        outcome.MapPost("/preview", (Guid workspaceId, Guid meetingId, Guid outcomeId, RequestHandoff request, HttpContext h, IHandoffStore store) => store.PreviewAsync(User(h), workspaceId, meetingId, outcomeId, request, h.RequestAborted));
        outcome.MapPost("", async (Guid workspaceId, Guid meetingId, Guid outcomeId, RequestHandoff request, HttpContext h, IHandoffStore store) =>
        {
            var result = await store.RequestAsync(User(h), workspaceId, meetingId, outcomeId, request, h.RequestAborted);
            return Results.Accepted($"/api/workspaces/{workspaceId}/meetings/{meetingId}/outcomes/{outcomeId}/handoffs/{result.Id}", result);
        });
        outcome.MapGet("", (Guid workspaceId, Guid meetingId, Guid outcomeId, HttpContext h, IHandoffStore store, string? cursor = null, Guid? connectionId = null) =>
            store.ListAsync(User(h), workspaceId, meetingId, outcomeId, cursor, h.RequestAborted, connectionId));
        outcome.MapGet("/{handoffId:guid}", (Guid workspaceId, Guid meetingId, Guid outcomeId, Guid handoffId, HttpContext h, IHandoffStore store) => store.GetAsync(User(h), workspaceId, meetingId, outcomeId, handoffId, h.RequestAborted));
        outcome.MapPost("/{handoffId:guid}/retry", (Guid workspaceId, Guid meetingId, Guid outcomeId, Guid handoffId, RetryHandoff request, HttpContext h, IHandoffStore store) => store.RetryAsync(User(h), workspaceId, meetingId, outcomeId, handoffId, request, h.RequestAborted));
        outcome.MapPost("/{handoffId:guid}/reconcile", async (Guid workspaceId, Guid meetingId, Guid outcomeId, Guid handoffId, ReconcileHandoff request,
            HttpContext h, IHandoffStore store, IEnumerable<ITaskDestinationAdapter> adapters, IOptions<HandoffOptions> options) =>
        {
            if (request.CandidateKey is not null && !System.Text.RegularExpressions.Regex.IsMatch(request.CandidateKey, @"\A[A-Z][A-Z0-9_]{0,99}-[1-9][0-9]{0,29}\z", System.Text.RegularExpressions.RegexOptions.CultureInvariant)) throw new HandoffException(422, "InvalidCandidateKey");
            var actor = User(h); var claim = await store.ReconcileAsync(actor, workspaceId, meetingId, outcomeId, handoffId, request.ExpectedVersion, h.RequestAborted);
            var adapter = adapters.SingleOrDefault(a => a.Provider == claim.Connection.Provider) ?? throw new HandoffException(503, "DestinationUnavailable");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(h.RequestAborted); timeout.CancelAfter(TimeSpan.FromSeconds(options.Value.TimeoutSeconds));
            var result = await adapter.ReconcileAsync(claim, request.CandidateKey, timeout.Token);
            await store.FinishReconcileAsync(claim, result, actor, h.RequestAborted);
            return await store.GetAsync(actor, workspaceId, meetingId, outcomeId, handoffId, h.RequestAborted);
        });
    }
    private static Guid User(HttpContext h) => Guid.Parse(h.User.FindFirst("internal_user_id")!.Value);
    private static IResult Problem(int status, string code) => Results.Problem(statusCode: status, title: "Handoff request could not be completed.", extensions: new Dictionary<string, object?> { ["code"] = code });
}
