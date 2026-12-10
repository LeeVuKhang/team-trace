using System.Globalization;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TeamTrace.Application.Intake;
using TeamTrace.Application.MicrosoftGraph;
using TeamTrace.Domain.Intake;
using TeamTrace.Domain.Review;
using TeamTrace.Infrastructure.Persistence;

namespace TeamTrace.Infrastructure.MicrosoftGraph;

public sealed class OutlookExport(TeamTraceDbContext db, IWorkspaceAuthorization authorization,
    MicrosoftAccountStore accounts, MicrosoftGraphClient graph) : IOutlookExport
{
    private const string Draft = "draft";
    private const string Event = "event";

    public async Task<OutlookExportPreview> PreviewAsync(MicrosoftIdentity identity, Guid workspace, Guid meeting,
        string kind, CancellationToken ct)
    {
        var permission = Permission(kind);
        var source = await SourceAsync(identity.UserId, workspace, meeting, ct);
        return await accounts.UseAsync(identity, permission, null, async (row, token, cancel) =>
        {
            var target = await TargetAsync(kind, token, cancel);
            return new OutlookExportPreview(kind, source.Workspace, target.Name, row.Account ?? "Microsoft work or school account",
                row.TenantId, row.ConnectionId, target.Id, source.Version, source.Title, source.Body, source.TimeZone);
        }, ct);
    }

    public async Task<OutlookExportResult> ExportAsync(MicrosoftIdentity identity, Guid workspace, Guid meeting, Guid operationId,
        OutlookExportPreview preview, OutlookExportEdit edit, CancellationToken ct)
    {
        if (!accounts.Enabled) throw new MicrosoftGraphException(503, "MicrosoftGraphDisabled");
        var permission = Permission(preview.Kind);
        var body = Payload(preview.Kind, edit, operationId);
        var fingerprint = Hash(JsonSerializer.Serialize(new
        {
            preview.TenantId,
            preview.TargetId,
            preview.SourceVersion,
            Payload = Payload(preview.Kind, edit, Guid.Empty)
        }));
        var prior = await ReserveAsync(identity.UserId, workspace, meeting, operationId, preview, fingerprint, ct);
        if (prior is not null) return Result(prior);

        try
        {
            return await accounts.UseAsync(identity, permission, preview.ConnectionId, async (row, token, cancel) =>
            {
                await LockWorkspaceAsync(workspace, cancel);
                var source = await SourceAsync(identity.UserId, workspace, meeting, cancel);
                if (source.Version != preview.SourceVersion || row.TenantId != preview.TenantId)
                    throw new MicrosoftGraphException(409, "MicrosoftPreviewChanged");
                var target = await TargetAsync(preview.Kind, token, cancel);
                if (target.Id != preview.TargetId || target.Name != preview.Destination)
                    throw new MicrosoftGraphException(409, "MicrosoftTargetChanged");
                var path = preview.Kind == Draft ? "me/mailFolders/drafts/messages" : "me/calendar/events";
                using var created = await graph.RequestAsync(HttpMethod.Post, path, token, body, cancel);
                if (MicrosoftGraphClient.Text(created.RootElement, "id") is not { Length: > 0 } ||
                    (preview.Kind == Draft && (!created.RootElement.TryGetProperty("isDraft", out var draft) || draft.ValueKind != JsonValueKind.True)))
                    throw new MicrosoftGraphException(503, "MicrosoftWriteUnknown");
                var operation = await db.MicrosoftExports.SingleAsync(x => x.Id == operationId, cancel);
                operation.Status = "saved";
                db.Activities.Add(new ActivityEvent
                {
                    WorkspaceId = workspace,
                    MeetingId = meeting,
                    ActorUserId = identity.UserId,
                    ActorRole = source.Role.ToString(),
                    CorrelationId = operationId.ToString("D"),
                    Action = preview.Kind == Draft ? "OutlookDraftSaved" : "OutlookFollowUpCreated"
                });
                await db.SaveChangesAsync(cancel);
                return Result(operation);
            }, ct);
        }
        catch (MicrosoftGraphException error)
        {
            var unknown = error.Code == "MicrosoftWriteUnknown";
            var status = unknown ? "unknown" : "rejected";
            await db.MicrosoftExports.Where(x => x.Id == operationId && x.Status == "pending")
                .ExecuteUpdateAsync(update => update.SetProperty(x => x.Status, status).SetProperty(x => x.Code, error.Code), ct);
            return new(operationId, status, error.Code);
        }
    }

    private async Task<MicrosoftExportOperation?> ReserveAsync(Guid user, Guid workspace, Guid meeting, Guid operationId,
        OutlookExportPreview preview, string fingerprint, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await LockWorkspaceAsync(workspace, ct);
        var source = await SourceAsync(user, workspace, meeting, ct);
        if (source.Version != preview.SourceVersion) throw new MicrosoftGraphException(409, "MicrosoftPreviewChanged");
        var prior = await db.MicrosoftExports.AsNoTracking().SingleOrDefaultAsync(x => x.Id == operationId, ct);
        if (prior is not null)
        {
            if (prior.UserId != user || prior.WorkspaceId != workspace || prior.MeetingId != meeting ||
                prior.Kind != preview.Kind || prior.PayloadHash != fingerprint)
                throw new MicrosoftGraphException(409, "MicrosoftExportConflict");
            return prior;
        }

        var duplicate = await db.MicrosoftExports.AsNoTracking().Where(x => x.UserId == user && x.WorkspaceId == workspace &&
                x.MeetingId == meeting && x.Kind == preview.Kind && x.PayloadHash == fingerprint && x.Status != "rejected")
            .OrderBy(x => x.CreatedAt).FirstOrDefaultAsync(ct);
        if (duplicate is not null) return duplicate;

        db.MicrosoftExports.Add(new MicrosoftExportOperation
        {
            Id = operationId,
            UserId = user,
            WorkspaceId = workspace,
            MeetingId = meeting,
            Kind = preview.Kind,
            PayloadHash = fingerprint
        });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return null;
    }

    private async Task<Source> SourceAsync(Guid user, Guid workspace, Guid meeting, CancellationToken ct)
    {
        var member = await authorization.AuthorizeAsync(user, workspace, true, false, ct);
        if (member.Role is not (MemberRole.Owner or MemberRole.Manager))
            throw new MicrosoftGraphException(403, "MicrosoftExportForbidden");
        var item = await db.Meetings.AsNoTracking().SingleOrDefaultAsync(x => x.Id == meeting && x.WorkspaceId == workspace, ct);
        if (item is null) throw new MicrosoftGraphException(404, "MeetingUnavailable");
        if (item.ArchivedAt is not null) throw new MicrosoftGraphException(409, "MeetingArchived");
        var revision = await db.Revisions.Where(x => x.MeetingId == meeting && x.WorkspaceId == workspace)
            .OrderByDescending(x => x.RevisionNo).Select(x => (Guid?)x.Id).FirstOrDefaultAsync(ct);
        if (revision is null) throw new MicrosoftGraphException(409, "NoConfirmedOutcomes");
        var entries = await db.Outcomes.AsNoTracking()
            .Where(x => x.WorkspaceId == workspace && x.MeetingId == meeting && x.TranscriptRevisionId == revision &&
                x.ReviewStatus == ReviewStatus.Confirmed && !db.Outcomes.Any(replacement =>
                    replacement.WorkspaceId == workspace && replacement.ReviewStatus == ReviewStatus.Confirmed && replacement.SupersedesOutcomeId == x.Id))
            .OrderBy(x => x.Kind).ThenBy(x => x.Id).Take(51)
            .Select(x => new
            {
                x.Id,
                x.Kind,
                x.Version,
                Content = db.OutcomeRevisions.Where(y => y.OutcomeId == x.Id && y.WorkspaceId == workspace)
                    .OrderByDescending(y => y.RevisionNo).Select(y => new
                    {
                        y.Id,
                        y.Title,
                        y.Body,
                        y.DueDate,
                        Owner = (from m in db.Members
                                 where m.Id == y.OwnerMemberId && m.WorkspaceId == workspace
                                 join u in db.Users on m.UserId equals u.Id
                                 select u.DisplayName).FirstOrDefault()
                    }).First()
            }).ToListAsync(ct);
        if (entries.Count == 0) throw new MicrosoftGraphException(409, "NoConfirmedOutcomes");
        if (entries.Count > 50) throw new MicrosoftGraphException(422, "MicrosoftExportTooLarge");
        var label = await db.Workspaces.Where(x => x.Id == workspace).Select(x => x.Name).SingleAsync(ct);
        var title = ("Meeting results: " + item.Title);
        var body = string.Join("\n\n", entries.Select(entry =>
            $"{entry.Kind}: {entry.Content.Title}\n{entry.Content.Body}" +
            (entry.Content.Owner is { Length: > 0 } owner ? "\nOwner: " + owner : "") +
            (entry.Content.DueDate is { } due ? "\nDue: " + due.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "")));
        if (body.Length > 16000) throw new MicrosoftGraphException(422, "MicrosoftExportTooLarge");
        return new(label, title[..Math.Min(title.Length, 300)], body, item.TimeZone, member.Role,
            Hash(JsonSerializer.Serialize(new { Revision = revision, item.Version, label, Entries = entries.Select(x => new { x.Id, x.Version, Snapshot = x.Content.Id }) })));
    }

    private async Task<(string Id, string Name)> TargetAsync(string kind, string token, CancellationToken ct)
    {
        var path = kind == Draft ? "me/mailFolders/drafts?$select=id,displayName" : "me/calendar?$select=id,name";
        using var target = await graph.RequestAsync(HttpMethod.Get, path, token, null, ct);
        var id = MicrosoftGraphClient.Text(target.RootElement, "id");
        var name = MicrosoftGraphClient.Text(target.RootElement, kind == Draft ? "displayName" : "name");
        if (id is not { Length: > 0 and <= 1024 } || name is not { Length: > 0 and <= 512 })
            throw new MicrosoftGraphException(503, "MicrosoftTargetUnavailable");
        return (id, name);
    }

    private static object Payload(string kind, OutlookExportEdit edit, Guid operation)
    {
        if (string.IsNullOrWhiteSpace(edit.Title) || edit.Title.Length > 300)
            throw new MicrosoftGraphException(422, "InvalidMicrosoftTitle");
        if (kind == Draft)
        {
            var recipients = edit.Recipients ?? [];
            if (edit.Body is not { Length: <= 16000 } || string.IsNullOrWhiteSpace(edit.Body) || recipients.Length > 20 ||
                recipients.Any(address => address is not { Length: > 0 and <= 254 } ||
                    !MailAddress.TryCreate(address, out var parsed) || !string.Equals(address, parsed.Address, StringComparison.Ordinal)))
                throw new MicrosoftGraphException(422, "InvalidOutlookDraft");
            return new
            {
                subject = edit.Title.Trim(),
                body = new { contentType = "Text", content = edit.Body },
                toRecipients = recipients.Distinct(StringComparer.OrdinalIgnoreCase).Select(address => new { emailAddress = new { address } }).ToArray()
            };
        }
        if (edit.StartsAt is not { Kind: DateTimeKind.Unspecified } starts || edit.EndsAt is not { Kind: DateTimeKind.Unspecified } ends ||
            edit.TimeZone is not { Length: > 0 and <= 100 } zoneId || !TimeZoneInfo.TryFindSystemTimeZoneById(zoneId, out var zone) ||
            zone.IsInvalidTime(starts) || zone.IsInvalidTime(ends) || zone.IsAmbiguousTime(starts) || zone.IsAmbiguousTime(ends))
            throw new MicrosoftGraphException(422, "InvalidOutlookTime");
        var start = TimeZoneInfo.ConvertTimeToUtc(starts, zone);
        var end = TimeZoneInfo.ConvertTimeToUtc(ends, zone);
        if (end <= start || end - start > TimeSpan.FromDays(1)) throw new MicrosoftGraphException(422, "InvalidOutlookTime");
        return new
        {
            subject = edit.Title.Trim(),
            start = new { dateTime = start.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture), timeZone = "UTC" },
            end = new { dateTime = end.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture), timeZone = "UTC" },
            transactionId = operation.ToString("D")
        };
    }

    private static string Permission(string kind) => kind switch
    {
        Draft => MicrosoftScopes.WriteDraft,
        Event => MicrosoftScopes.WriteCalendar,
        _ => throw new MicrosoftGraphException(422, "InvalidMicrosoftExport")
    };

    private Task<int> LockWorkspaceAsync(Guid workspace, CancellationToken ct) =>
        db.Database.ExecuteSqlInterpolatedAsync($"SELECT id FROM workspace WHERE id = {workspace} FOR UPDATE", ct);

    private static string Hash(string input) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(input)));

    private static OutlookExportResult Result(MicrosoftExportOperation operation) =>
        new(operation.Id, operation.Status == "pending" ? "unknown" : operation.Status, operation.Code);

    private sealed record Source(string Workspace, string Title, string Body, string TimeZone, MemberRole Role, string Version);
}
