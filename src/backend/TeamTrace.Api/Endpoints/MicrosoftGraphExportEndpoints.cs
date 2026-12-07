using Microsoft.AspNetCore.DataProtection;
using TeamTrace.Application.MicrosoftGraph;

namespace TeamTrace.Api.Endpoints;

internal static partial class MicrosoftGraphEndpoints
{
    private static void MapExport(WebApplication app)
    {
        var group = app.MapGroup("/api/workspaces/{workspaceId:guid}/meetings/{meetingId:guid}/outlook").RequireAuthorization();
        group.AddEndpointFilter(ProtectAsync);
        group.MapPost("/preview", async (Guid workspaceId, Guid meetingId, PreviewRequest request, HttpContext context,
            IOutlookExport exports, IDataProtectionProvider protection) =>
        {
            var identity = RequireIdentity(context);
            var preview = await exports.PreviewAsync(identity, workspaceId, meetingId, request.Kind, context.RequestAborted);
            // The client receives editable text separately. The opaque receipt carries only authority and source metadata.
            var receipt = new ExportReceipt(identity.UserId, workspaceId, meetingId, Guid.NewGuid(), preview with { Title = "", Body = "" });
            return new
            {
                preview.Workspace,
                preview.Destination,
                preview.Account,
                preview.Kind,
                preview.Title,
                preview.Body,
                preview.TimeZone,
                preview.TenantId,
                ticket = Seal(protection, "export", receipt)
            };
        });
        group.MapPost("/export", async (Guid workspaceId, Guid meetingId, ExportRequest request, HttpContext context,
            IOutlookExport exports, IDataProtectionProvider protection) =>
        {
            var identity = RequireIdentity(context);
            if (request.Edit is null) throw new MicrosoftGraphException(422, "InvalidMicrosoftExport");
            var receipt = Read<ExportReceipt>(protection, "export", request.Ticket);
            if (receipt.User != identity.UserId || receipt.Workspace != workspaceId || receipt.Meeting != meetingId)
                throw new MicrosoftGraphException(409, "MicrosoftTargetChanged");
            return await exports.ExportAsync(identity, workspaceId, meetingId, receipt.OperationId, receipt.Preview,
                request.Edit, context.RequestAborted);
        });
    }

    private sealed record PreviewRequest(string Kind);
    private sealed record ExportRequest(string Ticket, OutlookExportEdit Edit);
    private sealed record ExportReceipt(Guid User, Guid Workspace, Guid Meeting, Guid OperationId, OutlookExportPreview Preview);
}
