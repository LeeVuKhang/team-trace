using System.Text.Json;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TeamTrace.Application.Handoff;
using TeamTrace.Application.Intake;
using TeamTrace.Domain.Analysis;
using TeamTrace.Domain.Handoff;
using TeamTrace.Domain.Intake;
using TeamTrace.Domain.Outcomes;
using TeamTrace.Domain.Review;
using TeamTrace.Infrastructure.Persistence;

namespace TeamTrace.Infrastructure.Handoff;

public sealed class HandoffStore(TeamTraceDbContext db, IWorkspaceAuthorization authorization, IHandoffTargets targets,
    IOptions<HandoffOptions> options, TimeProvider clock) : IHandoffStore
{
    private DateTimeOffset Now => clock.GetUtcNow();
    private TimeSpan Lease => TimeSpan.FromSeconds(options.Value.LeaseSeconds);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static HandoffException Error(int status, string code) => new(status, code);
    private static string Hash(HandoffPayload payload) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload, Json))));
    private async Task<WorkspaceMember> Access(Guid user, Guid workspace, bool write, bool owner, CancellationToken ct)
    {
        WorkspaceMember member;
        try { member = await authorization.AuthorizeAsync(user, workspace, write, false, ct); }
        catch (IntakeException e) { throw Error(e.Status, e.Status switch { 401 => "AccountUnavailable", 403 => "PermissionDenied", 404 => "WorkspaceUnavailable", 409 => "WorkspaceArchived", _ => "DatabaseUnavailable" }); }
        if ((write && member.Role is not (MemberRole.Owner or MemberRole.Manager)) || (owner && member.Role != MemberRole.Owner)) throw Error(403, "PermissionDenied");
        return member;
    }
    private Task<int> LockWorkspace(Guid workspace, CancellationToken ct) => db.Database.ExecuteSqlInterpolatedAsync($"SELECT id FROM workspace WHERE id = {workspace} FOR UPDATE", ct);
    private async Task<Outcome> LockOutcome(Guid workspace, Guid meeting, Guid outcome, CancellationToken ct)
    {
        var m = await db.Meetings.FromSqlInterpolated($"SELECT * FROM meeting WHERE workspace_id = {workspace} AND id = {meeting} FOR UPDATE").SingleOrDefaultAsync(ct) ?? throw Error(404, "MeetingUnavailable");
        // Archive is checked separately; reconciliation may still read and resolve historical side effects.
        return await db.Outcomes.FromSqlInterpolated($"SELECT * FROM outcome WHERE workspace_id = {workspace} AND meeting_id = {m.Id} AND id = {outcome} FOR UPDATE").SingleOrDefaultAsync(ct) ?? throw Error(404, "OutcomeUnavailable");
    }
    private Task<TaskHandoff?> LockHandoff(Guid id, CancellationToken ct) => db.Handoffs.FromSqlInterpolated($"SELECT * FROM task_handoff WHERE id = {id} FOR UPDATE").SingleOrDefaultAsync(ct);
    private async Task<OutcomeRevision> Eligible(Outcome outcome, Guid revision, IntegrationConnection connection, CancellationToken ct)
    {
        if (await db.Meetings.AnyAsync(x => x.Id == outcome.MeetingId && x.ArchivedAt != null, ct)) throw Error(409, "MeetingArchived");
        if (outcome.Kind != OutcomeKind.Task || outcome.ReviewStatus != ReviewStatus.Confirmed) throw Error(409, "ConfirmedTaskRequired");
        var latest = await db.OutcomeRevisions.AsNoTracking().Where(x => x.OutcomeId == outcome.Id).OrderByDescending(x => x.RevisionNo).FirstAsync(ct);
        if (latest.Id != revision || !await db.Activities.AnyAsync(x => x.OutcomeId == outcome.Id && x.OutcomeRevisionId == revision && x.Action == "OutcomeConfirmed", ct)) throw Error(409, "VersionOrRevisionChanged");
        var source = await db.Revisions.Where(x => x.MeetingId == outcome.MeetingId).OrderByDescending(x => x.RevisionNo).Select(x => x.Id).FirstAsync(ct);
        if (source != outcome.TranscriptRevisionId) throw Error(409, "SourceOutdated");
        if (!await db.Evidence.AnyAsync(x => x.OutcomeRevisionId == revision && x.Purpose == EvidencePurpose.Content, ct)) throw Error(422, "ContentEvidenceRequired");
        if (latest.OwnerMemberId is null || !await db.Members.AnyAsync(x => x.Id == latest.OwnerMemberId && x.WorkspaceId == outcome.WorkspaceId && x.Status == MemberStatus.Active && db.Users.Any(u => u.Id == x.UserId && u.DisabledAt == null), ct)) throw Error(422, "OwnerUnavailable");
        if (!connection.Enabled) throw Error(409, "ConnectionDisabled");
        return latest;
    }
    private static ConnectionView View(IntegrationConnection c) => new(c.Id, c.Provider, c.BaseUrl, c.ProjectId, c.IssueTypeId, c.Enabled, c.Version);
    private async Task<HandoffView> View(TaskHandoff h, CancellationToken ct)
    {
        var url = await db.Connections.Where(c => c.Id == h.ConnectionId).Select(c => c.BaseUrl).SingleAsync(ct);
        return new(h.Id, h.ConnectionId, h.OutcomeRevisionId, h.Status.ToString(), h.Version, h.AttemptCount, JsonSerializer.Deserialize<HandoffPayload>(h.Payload, Json)!, url,
            h.RequestedAt, h.CheckedAt, h.CompletedAt, h.ErrorCode, h.ExternalId, h.ExternalUrl);
    }
    private void Record(TaskHandoff h, string action, Guid? actor = null, string? role = null, string? reason = null) => db.Activities.Add(new ActivityEvent
    {
        WorkspaceId = h.WorkspaceId,
        MeetingId = h.MeetingId,
        OutcomeId = h.OutcomeId,
        OutcomeRevisionId = h.OutcomeRevisionId,
        ConnectionId = h.ConnectionId,
        TaskHandoffId = h.Id,
        ActorKind = actor is null ? "System" : "Human",
        ActorUserId = actor,
        ActorRole = role,
        TranscriptRevisionId = db.Outcomes.Local.Single(x => x.Id == h.OutcomeId).TranscriptRevisionId,
        Action = action,
        Reason = reason,
        CorrelationId = h.Id.ToString(),
        OccurredAt = Now
    });
    private void Enqueue(TaskHandoff h) => db.Outbox.Add(new OutboxMessage { WorkspaceId = h.WorkspaceId, TaskHandoffId = h.Id, MessageType = "HandoffRequested", AvailableAt = Now });
    private static Guid? Cursor(string? value) => value is null ? null : value.Length <= 36 && Guid.TryParseExact(value, "D", out var id) ? id : throw Error(422, "InvalidCursor");
    public async Task<IReadOnlyList<TargetView>> TargetsAsync(Guid user, Guid workspace, CancellationToken ct)
    { await Access(user, workspace, false, true, ct); return targets.List(workspace); }
    public async Task<HandoffPage<ConnectionView>> ConnectionsAsync(Guid user, Guid workspace, string? cursor, CancellationToken ct,
        string? provider = null, bool enabledOnly = false)
    {
        await Access(user, workspace, false, false, ct);
        if (provider is { Length: > 80 }) throw Error(422, "InvalidProvider");
        var after = Cursor(cursor);
        var rows = await db.Connections.AsNoTracking()
            .Where(x => x.WorkspaceId == workspace && (provider == null || x.Provider == provider)
                && (!enabledOnly || x.Enabled) && (after == null || x.Id.CompareTo(after.Value) > 0))
            .OrderBy(x => x.Id).Take(51).ToListAsync(ct);
        return new(rows.Take(50).Select(View).ToArray(), rows.Count > 50 ? rows[49].Id.ToString() : null);
    }
    private async Task EnsureJiraProjectSlot(IntegrationConnection connection, CancellationToken ct)
    {
        if (connection.Provider == "jira-cloud" && await db.Connections.AnyAsync(
                x => x.WorkspaceId == connection.WorkspaceId && x.Provider == connection.Provider
                    && x.Enabled && x.Id != connection.Id, ct))
            throw Error(409, "JiraProjectAlreadyConnected");
    }
    public async Task<ConnectionView> CreateConnectionAsync(Guid user, Guid workspace, CreateConnection request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.TargetReference) || request.TargetReference.Length > 100) throw Error(422, "InvalidTarget");
        await Access(user, workspace, false, true, ct); await using var tx = await db.Database.BeginTransactionAsync(ct); await LockWorkspace(workspace, ct);
        var member = await Access(user, workspace, true, true, ct);
        var connection = targets.Create(workspace, user, request.TargetReference, Now);
        var existing = await db.Connections.AsNoTracking().SingleOrDefaultAsync(x => x.WorkspaceId == workspace && x.TargetReference == request.TargetReference, ct);
        if (existing is not null)
        {
            if (existing.BaseUrl != connection.BaseUrl || existing.ProjectId != connection.ProjectId || existing.IssueTypeId != connection.IssueTypeId) throw Error(409, "TargetReferenceChanged");
            return View(existing);
        }
        await EnsureJiraProjectSlot(connection, ct);
        db.Connections.Add(connection); ConnectionEvent(connection, user, member, "ConnectionCreated");
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return View(connection);
    }
    public async Task CheckJiraOAuthAccess(Guid user, Guid workspace, CancellationToken ct)
    {
        await Access(user, workspace, true, true, ct);
        if (await db.Connections.AnyAsync(x => x.WorkspaceId == workspace && x.Provider == "jira-cloud" && x.Enabled, ct))
            throw Error(409, "JiraProjectAlreadyConnected");
    }

    public async Task CompleteJiraOAuth(Guid user, Guid workspace, JiraProjectRequest request, string code,
        string redirectUri, JiraOAuthClient client, JiraOAuthGrants grants, CancellationToken ct)
    {
        await CheckJiraOAuthAccess(user, workspace, ct);
        var tokens = await client.Exchange(code, redirectUri, ct);
        var project = await client.Project(request, tokens.Access, ct);

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await LockWorkspace(workspace, ct);
        var member = await Access(user, workspace, true, true, ct);
        var reference = $"oauth-{project.CloudId:N}-{project.ProjectId}-{project.IssueTypeId}";
        var existing = await db.Connections.SingleOrDefaultAsync(x => x.WorkspaceId == workspace &&
            x.TargetReference == reference, ct);
        if (existing is not null && (existing.JiraCloudId != project.CloudId || existing.BaseUrl != request.Site))
            throw Error(409, "TargetReferenceChanged");
        var connection = existing ?? new IntegrationConnection
        {
            WorkspaceId = workspace,
            BaseUrl = request.Site,
            ProjectId = project.ProjectId,
            IssueTypeId = project.IssueTypeId,
            JiraCloudId = project.CloudId,
            TargetReference = reference,
            CreatedByUserId = user,
            CreatedAt = Now
        };
        await EnsureJiraProjectSlot(connection, ct);
        if (existing?.Enabled == true) throw Error(409, "JiraProjectAlreadyConnected");
        connection.JiraOAuthGrant = grants.Seal(connection, tokens);
        connection.Enabled = true;
        if (existing is null) db.Connections.Add(connection);
        else connection.Version++;
        ConnectionEvent(connection, user, member, existing is null ? "ConnectionCreated" : "ConnectionEnabled");
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task<ConnectionView> UpdateConnectionAsync(Guid user, Guid workspace, Guid id, UpdateConnection request, CancellationToken ct)
    {
        await Access(user, workspace, false, true, ct); await using var tx = await db.Database.BeginTransactionAsync(ct); await LockWorkspace(workspace, ct);
        var member = await Access(user, workspace, true, true, ct);
        var c = await db.Connections.SingleOrDefaultAsync(x => x.Id == id && x.WorkspaceId == workspace, ct) ?? throw Error(404, "ConnectionUnavailable");
        if (request.ExpectedVersion != c.Version) throw Error(409, "VersionConflict");
        if (request.Enabled && c.JiraCloudId is not null && c.JiraOAuthGrant is null)
            throw Error(409, "JiraReconnectRequired");
        if (request.Enabled && !c.Enabled) await EnsureJiraProjectSlot(c, ct);
        c.Enabled = request.Enabled; c.Version++; ConnectionEvent(c, user, member, request.Enabled ? "ConnectionEnabled" : "ConnectionDisabled");
        if (!c.Enabled) c.JiraOAuthGrant = null;
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return View(c);
    }
    private void ConnectionEvent(IntegrationConnection c, Guid user, WorkspaceMember member, string action) => db.Activities.Add(new ActivityEvent { WorkspaceId = c.WorkspaceId, ConnectionId = c.Id, ActorUserId = user, ActorRole = member.Role.ToString(), Action = action, OccurredAt = Now });
    public async Task<HandoffPreview> PreviewAsync(Guid user, Guid workspace, Guid meeting, Guid outcome, RequestHandoff request, CancellationToken ct)
    {
        await Access(user, workspace, false, false, ct); await using var tx = await db.Database.BeginTransactionAsync(ct); await LockWorkspace(workspace, ct);
        await Access(user, workspace, true, false, ct); var row = await LockOutcome(workspace, meeting, outcome, ct);
        if (row.Version != request.ExpectedOutcomeVersion) throw Error(409, "VersionConflict");
        var c = await db.Connections.SingleOrDefaultAsync(x => x.Id == request.ConnectionId && x.WorkspaceId == workspace, ct) ?? throw Error(404, "ConnectionUnavailable");
        var revision = await Eligible(row, request.OutcomeRevisionId, c, ct);
        await EnsureJiraProjectSlot(c, ct);
        var payload = targets.Snapshot(c, revision.OwnerMemberId!.Value, revision.Title, revision.Body, revision.DueDate, revision.Id);
        return new(payload, Hash(payload), c.BaseUrl, c.JiraCloudId is not null);
    }
    public async Task<HandoffView> RequestAsync(Guid user, Guid workspace, Guid meeting, Guid outcome, RequestHandoff request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.IdempotencyKey) || request.IdempotencyKey.Length > 128 || request.ExpectedOutcomeVersion < 1 || request.ConnectionId == Guid.Empty || request.OutcomeRevisionId == Guid.Empty) throw Error(422, "InvalidRequest");
        await Access(user, workspace, false, false, ct); await using var tx = await db.Database.BeginTransactionAsync(ct); await LockWorkspace(workspace, ct);
        var member = await Access(user, workspace, true, false, ct); var row = await LockOutcome(workspace, meeting, outcome, ct);
        var replay = await db.Handoffs.AsNoTracking().SingleOrDefaultAsync(x => x.WorkspaceId == workspace && x.IdempotencyKey == request.IdempotencyKey, ct);
        if (replay is not null)
        {
            if (replay.MeetingId != meeting || replay.OutcomeId != outcome || replay.ConnectionId != request.ConnectionId || replay.OutcomeRevisionId != request.OutcomeRevisionId || row.Version != request.ExpectedOutcomeVersion || request.ExpectedPayloadHash != Hash(JsonSerializer.Deserialize<HandoffPayload>(replay.Payload, Json)!)) throw Error(409, "IdempotencyKeyConflict");
            return await View(replay, ct);
        }
        var existing = await db.Handoffs.AsNoTracking().SingleOrDefaultAsync(x => x.OutcomeId == outcome && x.ConnectionId == request.ConnectionId, ct);
        if (existing is not null)
        {
            if (existing.OutcomeRevisionId != request.OutcomeRevisionId || row.Version != request.ExpectedOutcomeVersion || request.ExpectedPayloadHash != Hash(JsonSerializer.Deserialize<HandoffPayload>(existing.Payload, Json)!)) throw Error(409, "VersionOrRevisionChanged");
            return await View(existing, ct);
        }
        var c = await db.Connections.SingleOrDefaultAsync(x => x.Id == request.ConnectionId && x.WorkspaceId == workspace, ct) ?? throw Error(404, "ConnectionUnavailable");
        if (row.Version != request.ExpectedOutcomeVersion) throw Error(409, "VersionConflict");
        var revision = await Eligible(row, request.OutcomeRevisionId, c, ct);
        await EnsureJiraProjectSlot(c, ct);
        var payload = targets.Snapshot(c, revision.OwnerMemberId!.Value, revision.Title, revision.Body, revision.DueDate, revision.Id);
        if (request.ExpectedPayloadHash != Hash(payload)) throw Error(409, "PreviewChanged");
        var h = new TaskHandoff { WorkspaceId = workspace, MeetingId = meeting, OutcomeId = outcome, OutcomeRevisionId = revision.Id, ConnectionId = c.Id, RequestedByUserId = user, IdempotencyKey = request.IdempotencyKey, Payload = JsonSerializer.Serialize(payload, Json), RequestedAt = Now };
        db.Handoffs.Add(h); Enqueue(h); Record(h, "HandoffRequested", user, member.Role.ToString());
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return await View(h, ct);
    }
    private async Task CheckScope(Guid user, Guid workspace, Guid meeting, Guid outcome, CancellationToken ct)
    {
        await Access(user, workspace, false, false, ct);
        if (!await db.Outcomes.AnyAsync(x => x.WorkspaceId == workspace && x.MeetingId == meeting && x.Id == outcome, ct)) throw Error(404, "OutcomeUnavailable");
    }
    public async Task<HandoffPage<HandoffView>> ListAsync(Guid user, Guid workspace, Guid meeting, Guid outcome, string? cursor, CancellationToken ct, Guid? connectionId = null)
    {
        await CheckScope(user, workspace, meeting, outcome, ct); var after = Cursor(cursor);
        var rows = await db.Handoffs.AsNoTracking()
            .Where(x => x.WorkspaceId == workspace && x.MeetingId == meeting && x.OutcomeId == outcome
                && (connectionId == null || x.ConnectionId == connectionId) && (after == null || x.Id.CompareTo(after.Value) > 0))
            .OrderBy(x => x.Id).Take(51).ToListAsync(ct);
        var result = new List<HandoffView>(); foreach (var h in rows.Take(50)) result.Add(await View(h, ct));
        return new(result, rows.Count > 50 ? rows[49].Id.ToString() : null);
    }
    public async Task<HandoffView> GetAsync(Guid user, Guid workspace, Guid meeting, Guid outcome, Guid id, CancellationToken ct)
    {
        await CheckScope(user, workspace, meeting, outcome, ct);
        var h = await db.Handoffs.AsNoTracking().SingleOrDefaultAsync(x => x.WorkspaceId == workspace && x.MeetingId == meeting && x.OutcomeId == outcome && x.Id == id, ct) ?? throw Error(404, "HandoffUnavailable");
        return await View(h, ct);
    }
    private async Task<TaskHandoff> Locked(Guid workspace, Guid meeting, Guid outcome, Guid id, CancellationToken ct)
    {
        await LockOutcome(workspace, meeting, outcome, ct);
        var h = await LockHandoff(id, ct);
        return h is not null && h.WorkspaceId == workspace && h.MeetingId == meeting && h.OutcomeId == outcome ? h : throw Error(404, "HandoffUnavailable");
    }
    public async Task<HandoffView> RetryAsync(Guid user, Guid workspace, Guid meeting, Guid outcome, Guid id, RetryHandoff request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Reason) || request.Reason.Length > 1000) throw Error(422, "ReasonRequired");
        await Access(user, workspace, false, false, ct); await using var tx = await db.Database.BeginTransactionAsync(ct); await LockWorkspace(workspace, ct);
        var member = await Access(user, workspace, true, false, ct); var h = await Locked(workspace, meeting, outcome, id, ct);
        if (h.Version != request.ExpectedVersion) throw Error(409, "VersionConflict");
        var row = await db.Outcomes.SingleAsync(x => x.Id == outcome, ct); var c = await db.Connections.SingleAsync(x => x.Id == h.ConnectionId, ct);
        await Eligible(row, h.OutcomeRevisionId, c, ct);
        if (h.Status != HandoffStatus.Failed || h.AttemptCount >= options.Value.MaxAttempts) throw Error(409, "HandoffNotRetryable");
        // Retry still belongs to the original requester; revoked requester cannot be impersonated.
        await Access(h.RequestedByUserId, workspace, true, false, ct);
        h.Retry(options.Value.MaxAttempts); Enqueue(h); Record(h, "HandoffRetryRequested", user, member.Role.ToString(), request.Reason);
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return await View(h, ct);
    }
    public async Task<HandoffClaim> ReconcileAsync(Guid user, Guid workspace, Guid meeting, Guid outcome, Guid id, int expectedVersion, CancellationToken ct)
    {
        await Access(user, workspace, false, false, ct); await using var tx = await db.Database.BeginTransactionAsync(ct); await LockWorkspace(workspace, ct);
        var member = await Access(user, workspace, false, false, ct);
        if (member.Role is not (MemberRole.Owner or MemberRole.Manager)) throw Error(403, "PermissionDenied");
        var h = await Locked(workspace, meeting, outcome, id, ct);
        if (h.Version != expectedVersion || h.Status != HandoffStatus.Unknown) throw Error(409, "HandoffNotReconcilable");
        return await ClaimView(h, Guid.Empty, ct);
    }
    private async Task<HandoffClaim> ClaimView(TaskHandoff h, Guid token, CancellationToken ct) => new(h.Id, token, h.WorkspaceId,
        await db.Connections.AsNoTracking().SingleAsync(x => x.Id == h.ConnectionId, ct), JsonSerializer.Deserialize<HandoffPayload>(h.Payload, Json)!, h.Version);
    public async Task FinishReconcileAsync(HandoffClaim claim, DestinationResult result, Guid actor, CancellationToken ct)
    {
        var scope = await db.Handoffs.AsNoTracking().SingleAsync(x => x.Id == claim.Id, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct); await LockWorkspace(scope.WorkspaceId, ct);
        var member = await Access(actor, scope.WorkspaceId, false, false, ct);
        if (member.Role is not (MemberRole.Owner or MemberRole.Manager)) throw Error(403, "PermissionDenied");
        var h = await Locked(scope.WorkspaceId, scope.MeetingId, scope.OutcomeId, scope.Id, ct);
        if (h.Status != HandoffStatus.Unknown || h.Version != claim.Version) throw Error(409, "VersionConflict");
        // A lookup cannot prove absence on an eventually consistent search. Never reopen create from reconciliation.
        h.Resolve(result.Status == HandoffStatus.Succeeded ? HandoffStatus.Succeeded : HandoffStatus.Unknown, result.ErrorCode, Now, result.ExternalId, result.ExternalUrl);
        Record(h, result.Status == HandoffStatus.Succeeded ? "HandoffReconciled" : "HandoffReconciliationUnresolved", actor, member.Role.ToString());
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
    }
    public async Task<HandoffDispatch?> DispatchAsync(CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct); var now = Now;
        var box = await db.Outbox.FromSqlInterpolated($"SELECT * FROM outbox_message WHERE message_type = 'HandoffRequested' AND ((status = 'Pending' AND available_at <= {now}) OR (status = 'Processing' AND lease_until <= {now})) ORDER BY available_at, id LIMIT 1 FOR UPDATE SKIP LOCKED").SingleOrDefaultAsync(ct);
        if (box is null) return null;
        box.Status = OutboxStatus.Processing; box.LeaseToken = Guid.NewGuid(); box.LeaseUntil = now + Lease; box.AttemptCount++; box.Version++;
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        return new(new(box.Id, box.MessageType, box.SchemaVersion, box.WorkspaceId, box.TaskHandoffId!.Value), box.LeaseToken.Value);
    }
    public Task DispatchedAsync(HandoffDispatch dispatch, bool success, CancellationToken ct)
    {
        var now = Now;
        return db.Outbox.Where(x => x.Id == dispatch.Envelope.MessageId && x.Status == OutboxStatus.Processing && x.LeaseToken == dispatch.Token && x.LeaseUntil > now)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, success ? OutboxStatus.Published : OutboxStatus.Pending).SetProperty(x => x.LeaseToken, (Guid?)null).SetProperty(x => x.LeaseUntil, (DateTimeOffset?)null)
                .SetProperty(x => x.PublishedAt, success ? now : (DateTimeOffset?)null).SetProperty(x => x.AvailableAt, now.AddSeconds(10)).SetProperty(x => x.ErrorCode, success ? null : "BrokerUnavailable").SetProperty(x => x.Version, x => x.Version + 1), ct);
    }
    public async Task<HandoffClaim?> ClaimAsync(HandoffEnvelope envelope, CancellationToken ct)
    {
        if (envelope.Type != "HandoffRequested" || envelope.SchemaVersion != 1) throw Error(422, "InvalidEnvelope");
        var scope = await db.Handoffs.AsNoTracking().SingleOrDefaultAsync(x => x.Id == envelope.HandoffId && x.WorkspaceId == envelope.WorkspaceId, ct) ?? throw Error(422, "InvalidEnvelope");
        await using var tx = await db.Database.BeginTransactionAsync(ct); await LockWorkspace(scope.WorkspaceId, ct);
        var h = await Locked(scope.WorkspaceId, scope.MeetingId, scope.OutcomeId, scope.Id, ct);
        if (!await db.Outbox.AnyAsync(x => x.Id == envelope.MessageId && x.TaskHandoffId == h.Id && x.MessageType == envelope.Type, ct)) throw Error(422, "InvalidEnvelope");
        if (h.Status != HandoffStatus.Pending) return null;
        try
        {
            await Access(h.RequestedByUserId, h.WorkspaceId, true, false, ct);
            var row = await db.Outcomes.SingleAsync(x => x.Id == h.OutcomeId, ct); var c = await db.Connections.SingleAsync(x => x.Id == h.ConnectionId, ct);
            await Eligible(row, h.OutcomeRevisionId, c, ct);
        }
        catch (HandoffException e)
        {
            h.Resolve(HandoffStatus.Failed, e.Code, Now); Record(h, "HandoffBlocked"); await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return null;
        }
        var token = h.Claim(Now, Lease); Record(h, "HandoffSending"); await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        return await ClaimView(h, token, ct);
    }
    public Task<bool> RenewAsync(HandoffClaim claim, CancellationToken ct)
    {
        var now = Now;
        return RenewCore();
        async Task<bool> RenewCore() => await db.Handoffs.Where(x => x.Id == claim.Id && x.Status == HandoffStatus.Sending && x.LeaseToken == claim.Token && x.LeaseUntil > now)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.LeaseUntil, now + Lease).SetProperty(x => x.Version, x => x.Version + 1), ct) == 1;
    }
    public async Task CompleteAsync(HandoffClaim claim, DestinationResult result, CancellationToken ct)
    {
        var scope = await db.Handoffs.AsNoTracking().SingleAsync(x => x.Id == claim.Id, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct); await LockWorkspace(scope.WorkspaceId, ct);
        var h = await Locked(scope.WorkspaceId, scope.MeetingId, scope.OutcomeId, scope.Id, ct);
        if (!h.Owns(claim.Token, Now)) return;
        h.Resolve(result.Status, result.ErrorCode, Now, result.ExternalId, result.ExternalUrl); Record(h, "Handoff" + h.Status);
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
    }
    public async Task RecoverAsync(CancellationToken ct)
    {
        var now = Now;
        var rows = await db.Handoffs.AsNoTracking().Where(x => x.Status == HandoffStatus.Sending && x.LeaseUntil <= now).OrderBy(x => x.LeaseUntil).Take(50).ToListAsync(ct);
        foreach (var row in rows)
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct); await LockWorkspace(row.WorkspaceId, ct);
            var h = await Locked(row.WorkspaceId, row.MeetingId, row.OutcomeId, row.Id, ct);
            if (h.Status != HandoffStatus.Sending || h.LeaseUntil > Now) continue;
            h.Resolve(HandoffStatus.Unknown, "SendingLeaseExpired", Now); Record(h, "HandoffUnknown"); await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        }
    }
}
