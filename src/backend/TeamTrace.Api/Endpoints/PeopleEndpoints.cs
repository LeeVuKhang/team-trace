using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;
using TeamTrace.Application.Intake;
using TeamTrace.Application.Members;
using TeamTrace.Application.Notifications;

namespace TeamTrace.Api.Endpoints;

/// <summary>Workspace people, invitation links and the notification bell.</summary>
public static class PeopleEndpoints
{
    public static void MapPeopleEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api").RequireAuthorization();
        api.AddEndpointFilter(async (context, next) =>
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

        api.MapGet("/workspaces/{workspaceId:guid}/people", (Guid workspaceId, HttpContext h, IWorkspacePeople people) =>
            people.ReadAsync(User(h), workspaceId, h.RequestAborted));
        api.MapPatch("/workspaces/{workspaceId:guid}/people/{memberId:guid}", async (Guid workspaceId, Guid memberId, UpdatePerson request, HttpContext h, IWorkspacePeople people) =>
        {
            await people.UpdateAsync(User(h), workspaceId, memberId, request, h.RequestAborted);
            return Results.NoContent();
        });
        api.MapPost("/workspaces/{workspaceId:guid}/invitations", async (Guid workspaceId, CreateInvitation request, HttpContext h, IWorkspacePeople people) =>
            Results.Json(await people.InviteAsync(User(h), workspaceId, request, h.RequestAborted), statusCode: StatusCodes.Status201Created));
        api.MapPost("/workspaces/{workspaceId:guid}/invitations/{invitationId:guid}/revoke", async (Guid workspaceId, Guid invitationId, HttpContext h, IWorkspacePeople people) =>
        {
            await people.RevokeAsync(User(h), workspaceId, invitationId, h.RequestAborted);
            return Results.NoContent();
        });
        // The secret token travels only in request bodies: request paths are written to the diagnostic log.
        api.MapPost("/invitations/preview", (InvitationToken request, HttpContext h, IWorkspacePeople people) =>
            people.PreviewAsync(User(h), request.Token ?? "", h.RequestAborted));
        api.MapPost("/invitations/accept", (InvitationToken request, HttpContext h, IWorkspacePeople people) =>
            people.AcceptAsync(User(h), request.Token ?? "", h.RequestAborted));

        api.MapGet("/notifications", (HttpContext h, INotificationFeed feed) => feed.ReadAsync(User(h), h.RequestAborted));
        api.MapPost("/notifications/seen", async (HttpContext h, INotificationFeed feed) =>
        {
            await feed.MarkSeenAsync(User(h), h.RequestAborted);
            return Results.NoContent();
        });
    }

    private static Guid User(HttpContext h) => Guid.Parse(h.User.FindFirst("internal_user_id")!.Value);
}
