namespace TeamTrace.Application.MicrosoftGraph;

public sealed record OutlookExportPreview(string Kind, string Workspace, string Destination, string Account, Guid TenantId,
    Guid ConnectionId, string TargetId, string SourceVersion, string Title, string Body, string TimeZone);
public sealed record OutlookExportEdit(string Title, string? Body, string[]? Recipients,
    DateTime? StartsAt, DateTime? EndsAt, string? TimeZone);
public sealed record OutlookExportResult(Guid OperationId, string Status, string? Code = null);

public interface IOutlookExport
{
    Task<OutlookExportPreview> PreviewAsync(MicrosoftIdentity identity, Guid workspace, Guid meeting, string kind, CancellationToken ct);
    Task<OutlookExportResult> ExportAsync(MicrosoftIdentity identity, Guid workspace, Guid meeting, Guid operationId,
        OutlookExportPreview preview, OutlookExportEdit edit, CancellationToken ct);
}
