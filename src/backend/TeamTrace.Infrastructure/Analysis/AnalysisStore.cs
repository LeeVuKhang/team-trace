using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TeamTrace.Application.Analysis;
using TeamTrace.Application.Intake;
using TeamTrace.Domain.Analysis;
using TeamTrace.Domain.Intake;
using TeamTrace.Domain.Outcomes;
using TeamTrace.Infrastructure.Persistence;

namespace TeamTrace.Infrastructure.Analysis;

public sealed class AnalysisStore(TeamTraceDbContext db, IWorkspaceAuthorization authorization,
    IOptions<AnalysisOptions> options, TimeProvider clock) : IAnalysisStore
{
    private DateTimeOffset Now => clock.GetUtcNow();
    private TimeSpan Lease => TimeSpan.FromSeconds(options.Value.LeaseSeconds);
    public async Task<RequestResult> RequestConfiguredAsync(Guid user, Guid workspace, Guid meeting, RequestAnalysis request, Func<CancellationToken, Task<ModelReference>> resolve, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.RequestKey) || request.RequestKey.Length > 128 || request.ExpectedMeetingVersion < 1 || request.TranscriptRevisionId == Guid.Empty) throw new AnalysisException(422, "InvalidRequest");
        // Resolve model metadata outside locks. The callback is evaluated only after replay lookup.
        var caller = await Authorize(user, workspace, false, ct);
        if (caller.Role == MemberRole.Viewer) throw new AnalysisException(403, "PermissionDenied");
        if (!await db.Meetings.AnyAsync(x => x.WorkspaceId == workspace && x.Id == meeting, ct)) throw new AnalysisException(404, "MeetingUnavailable");
        var replay = await db.AnalysisRuns.AsNoTracking().SingleOrDefaultAsync(x => x.WorkspaceId == workspace && x.RequestKey == request.RequestKey, ct);
        if (replay is not null) return await Replay(replay, meeting, request, ct);
        var model = await resolve(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockWorkspace(workspace, ct);
        var member = await Authorize(user, workspace, true, ct);
        // Recheck the key while serialized with concurrent requests.
        replay = await db.AnalysisRuns.AsNoTracking().SingleOrDefaultAsync(x => x.WorkspaceId == workspace && x.RequestKey == request.RequestKey, ct);
        if (replay is not null) return await Replay(replay, meeting, request, ct);
        var row = await LockMeeting(workspace, meeting, ct) ?? throw new AnalysisException(404, "MeetingUnavailable");
        if (row.ArchivedAt != null) throw new AnalysisException(409, "MeetingArchived");
        if (row.Version != request.ExpectedMeetingVersion || await CurrentSource(meeting, ct) != request.TranscriptRevisionId) throw new AnalysisException(409, "SourceOrVersionChanged");
        var run = new AnalysisRun
        {
            WorkspaceId = workspace,
            MeetingId = meeting,
            TranscriptRevisionId = request.TranscriptRevisionId,
            RequestedByUserId = user,
            RequestKey = request.RequestKey,
            ExpectedMeetingVersion = request.ExpectedMeetingVersion,
            RequestedAt = Now,
            ModelConfiguration = JsonSerializer.Serialize(model, AnalysisContract.Json)
        };
        db.AnalysisRuns.Add(run); Enqueue(run, Now);
        Event(run, "AnalysisRequested", user, member.Role.ToString());
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        return new(await View(run, ct), true);
    }
    private async Task<RequestResult> Replay(AnalysisRun run, Guid meeting, RequestAnalysis request, CancellationToken ct)
    {
        if (run.MeetingId != meeting || run.TranscriptRevisionId != request.TranscriptRevisionId || run.ExpectedMeetingVersion != request.ExpectedMeetingVersion) throw new AnalysisException(409, "RequestKeyConflict");
        return new(await View(run, ct), false);
    }
    private async Task<WorkspaceMember> Authorize(Guid user, Guid workspace, bool write, CancellationToken ct)
    {
        try { return await authorization.AuthorizeAsync(user, workspace, write, false, ct); }
        catch (IntakeException e) { throw new AnalysisException(e.Status, e.Status switch { 401 => "AccountUnavailable", 403 => "PermissionDenied", 404 => "WorkspaceUnavailable", 409 => "WorkspaceArchived", _ => "DatabaseUnavailable" }); }
    }
    public async Task<RunView> GetAsync(Guid user, Guid workspace, Guid meeting, Guid run, CancellationToken ct)
    {
        await Authorize(user, workspace, false, ct);
        var row = await db.AnalysisRuns.AsNoTracking().SingleOrDefaultAsync(x => x.WorkspaceId == workspace && x.MeetingId == meeting && x.Id == run, ct) ?? throw new AnalysisException(404, "RunUnavailable");
        return await View(row, ct, includeProgress: true);
    }
    public async Task<RunPage> ListAsync(Guid user, Guid workspace, Guid meeting, Guid? source, string? cursor, int limit, CancellationToken ct)
    {
        await Authorize(user, workspace, false, ct);
        if (!await db.Meetings.AnyAsync(x => x.Id == meeting && x.WorkspaceId == workspace, ct)) throw new AnalysisException(404, "MeetingUnavailable");
        if (limit is < 1 or > 100) throw new AnalysisException(422, "InvalidLimit");
        var query = db.AnalysisRuns.AsNoTracking().Where(x => x.WorkspaceId == workspace && x.MeetingId == meeting && (source == null || x.TranscriptRevisionId == source));
        if (cursor is not null)
        {
            DateTimeOffset time; Guid id;
            try { var parts = Encoding.UTF8.GetString(Convert.FromBase64String(cursor)).Split('|'); time = DateTimeOffset.ParseExact(parts[0], "O", System.Globalization.CultureInfo.InvariantCulture); id = Guid.Parse(parts[1]); }
            catch (Exception e) when (e is FormatException or IndexOutOfRangeException) { throw new AnalysisException(422, "InvalidCursor"); }
            query = query.Where(x => x.RequestedAt < time || (x.RequestedAt == time && x.Id.CompareTo(id) < 0));
        }
        var rows = await query.OrderByDescending(x => x.RequestedAt).ThenByDescending(x => x.Id).Take(limit + 1).ToListAsync(ct);
        var items = new List<RunView>(); foreach (var row in rows.Take(limit)) items.Add(await View(row, ct));
        var last = rows.Take(limit).LastOrDefault();
        return new(items, rows.Count > limit && last is not null ? Convert.ToBase64String(Encoding.UTF8.GetBytes($"{last.RequestedAt:O}|{last.Id}")) : null);
    }
    private static ModelReference Model(AnalysisRun run) => JsonSerializer.Deserialize<ModelReference>(run.ModelConfiguration, AnalysisContract.Json)!;
    private Task<Guid?> CurrentSource(Guid meeting, CancellationToken ct) => db.Revisions.Where(x => x.MeetingId == meeting).OrderByDescending(x => x.RevisionNo).Select(x => (Guid?)x.Id).FirstOrDefaultAsync(ct);
    private async Task<RunView> View(AnalysisRun run, CancellationToken ct, bool includeProgress = false) => new(run.Id, run.TranscriptRevisionId, run.Status.ToString(), run.Version,
        await CurrentSource(run.MeetingId, ct) != run.TranscriptRevisionId, run.RequestedAt, run.CompletedAt, run.AttemptCount, run.NextAttemptAt,
        run.SummaryCount, run.TaskCount, run.DecisionCount, run.ErrorCode, Model(run),
        includeProgress && run.TotalChunks.HasValue ? await ProgressAsync(run, ct) : null);

    private async Task<RunProgress> ProgressAsync(AnalysisRun run, CancellationToken ct)
    {
        var chunks = db.Set<AnalysisCheckpoint>().AsNoTracking().Where(x => x.RunId == run.Id && x.Stage == "extract");
        var count = await chunks.CountAsync(ct);
        if (run.Status == AnalysisStatus.Succeeded) return new(count, run.TotalChunks!.Value, []);
        var recent = await chunks.Where(x => x.Number <= count).OrderByDescending(x => x.Number).Take(3).Select(x => x.Output).ToListAsync(ct);
        var preview = new List<AnalysisPreviewItem>();
        foreach (var raw in recent)
        {
            using var document = JsonDocument.Parse(raw);
            foreach (var item in document.RootElement.GetProperty("outcomes").EnumerateArray())
            {
                preview.Add(new(item.GetProperty("kind").GetString()!, item.GetProperty("title").GetString()!, item.GetProperty("body").GetString()!));
                if (preview.Count == 5) return new(count, run.TotalChunks!.Value, preview);
            }
        }
        return new(count, run.TotalChunks!.Value, preview);
    }
    private Task<int> LockWorkspace(Guid id, CancellationToken ct) => db.Database.ExecuteSqlInterpolatedAsync($"SELECT id FROM workspace WHERE id = {id} FOR UPDATE", ct);
    private Task<Meeting?> LockMeeting(Guid workspace, Guid id, CancellationToken ct) => db.Meetings.FromSqlInterpolated($"SELECT * FROM meeting WHERE workspace_id = {workspace} AND id = {id} FOR UPDATE").SingleOrDefaultAsync(ct);
    private Task<AnalysisRun?> LockRun(Guid id, CancellationToken ct) => db.AnalysisRuns.FromSqlInterpolated($"SELECT * FROM analysis_run WHERE id = {id} FOR UPDATE").SingleOrDefaultAsync(ct);
    private void Enqueue(AnalysisRun run, DateTimeOffset at) => db.Outbox.Add(new OutboxMessage { WorkspaceId = run.WorkspaceId, AnalysisRunId = run.Id, AvailableAt = at });
    private void Event(AnalysisRun run, string action, Guid? user = null, string? role = null, Guid? outcome = null, Guid? revision = null) => db.Activities.Add(new ActivityEvent
    {
        WorkspaceId = run.WorkspaceId,
        MeetingId = run.MeetingId,
        TranscriptRevisionId = run.TranscriptRevisionId,
        AnalysisRunId = run.Id,
        ActorKind = user is null ? "System" : "Human",
        ActorUserId = user,
        ActorRole = role,
        Action = action,
        OutcomeId = outcome,
        OutcomeRevisionId = revision,
        OccurredAt = Now,
        CorrelationId = run.Id.ToString()
    });
    public async Task<DispatchClaim?> ClaimDispatchAsync(CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var now = Now;
        var box = await db.Outbox.FromSqlInterpolated($"SELECT * FROM outbox_message WHERE message_type = 'AnalysisRequested' AND ((status = 'Pending' AND available_at <= {now}) OR (status = 'Processing' AND lease_until <= {now})) ORDER BY available_at, id LIMIT 1 FOR UPDATE SKIP LOCKED").SingleOrDefaultAsync(ct);
        if (box is null) return null;
        box.Status = OutboxStatus.Processing; box.LeaseToken = Guid.NewGuid(); box.LeaseUntil = now + Lease; box.AttemptCount++; box.Version++;
        var run = await db.AnalysisRuns.AsNoTracking().SingleAsync(x => x.Id == box.AnalysisRunId, ct);
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        return new(new(box.Id, box.MessageType, box.SchemaVersion, run.WorkspaceId, run.Id, run.TranscriptRevisionId), box.LeaseToken.Value);
    }
    public async Task FinishDispatchAsync(DispatchClaim claim, bool published, CancellationToken ct)
    {
        var now = Now;
        await db.Outbox.Where(x => x.Id == claim.Envelope.MessageId && x.LeaseToken == claim.Token && x.Status == OutboxStatus.Processing && x.LeaseUntil > now)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, published ? OutboxStatus.Published : OutboxStatus.Pending)
                .SetProperty(x => x.PublishedAt, published ? now : (DateTimeOffset?)null).SetProperty(x => x.LeaseToken, (Guid?)null)
                .SetProperty(x => x.LeaseUntil, (DateTimeOffset?)null).SetProperty(x => x.AvailableAt, now.AddSeconds(options.Value.RetrySeconds))
                .SetProperty(x => x.ErrorCode, published ? null : "BrokerUnavailable").SetProperty(x => x.Version, x => x.Version + 1), ct);
    }
    public async Task<RunClaim?> ClaimRunAsync(AnalysisEnvelope envelope, CancellationToken ct)
    {
        if (envelope.Type != "AnalysisRequested" || envelope.SchemaVersion != 1) throw new ModelException("InvalidEnvelope");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var run = await LockRun(envelope.RunId, ct);
        if (run is null || run.WorkspaceId != envelope.WorkspaceId || run.TranscriptRevisionId != envelope.SourceId || !await db.Outbox.AnyAsync(x => x.Id == envelope.MessageId && x.AnalysisRunId == run.Id, ct)) throw new ModelException("InvalidEnvelope");
        // Early/duplicate deliveries can be acknowledged: their pending outbox or recovery scan is durable.
        var now = Now;
        if (!run.CanClaim(now)) return null;
        var token = run.Claim(now, Lease);
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        var readyAt = run.AttemptCount == 1 ? run.RequestedAt : run.NextAttemptAt;
        return new(run.Id, token, Model(run), run.AttemptCount,
            (now - readyAt).TotalMilliseconds, (now - run.RequestedAt).TotalMilliseconds);
    }
    public async Task<AnalysisInput> LoadInputAsync(RunClaim claim, CancellationToken ct)
    {
        var run = await db.AnalysisRuns.AsNoTracking().SingleAsync(x => x.Id == claim.RunId, ct);
        var meeting = await db.Meetings.AsNoTracking().SingleAsync(x => x.Id == run.MeetingId, ct);
        var segments = await db.Segments.AsNoTracking().Where(x => x.WorkspaceId == run.WorkspaceId && x.MeetingId == run.MeetingId && x.TranscriptRevisionId == run.TranscriptRevisionId)
            .OrderBy(x => x.SequenceNo).Select(x => new AnalysisSegment(x.Id, x.SequenceNo, x.SpeakerLabel, x.StartMs, x.EndMs, x.Content)).ToListAsync(ct);
        return new(meeting.HeldAt, meeting.TimeZone, segments);
    }
    public async Task PlanChunksAsync(RunClaim claim, int total, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var run = await LockRun(claim.RunId, ct);
        var now = Now;
        if (run is null || !run.Owns(claim.Token, now)) throw new ModelException("AnalysisLeaseLost", true);
        if (run.TotalChunks.HasValue && run.TotalChunks != total) throw new ModelException("AnalysisInputChanged");
        run.PlanChunks(claim.Token, now, total);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task<CheckpointHit?> ReadCheckpointAsync(RunClaim claim, string stage, int number, string inputHash, CancellationToken ct)
    {
        var row = await db.Set<AnalysisCheckpoint>().AsNoTracking().SingleOrDefaultAsync(
            x => x.RunId == claim.RunId && x.Stage == stage && x.Number == number, ct);
        if (row is not null)
        {
            if (row.InputHash != inputHash) throw new ModelException("AnalysisInputChanged");
            return new(row.Output, true);
        }
        if (stage != "extract") return null;

        // A deliberate new run can resume extraction from a failed run of the same source and configuration.
        var output = await (from saved in db.Set<AnalysisCheckpoint>().AsNoTracking()
                            join previous in db.AnalysisRuns.AsNoTracking() on saved.RunId equals previous.Id
                            join current in db.AnalysisRuns.AsNoTracking() on previous.TranscriptRevisionId equals current.TranscriptRevisionId
                            where current.Id == claim.RunId && previous.WorkspaceId == current.WorkspaceId
                                && previous.Status == AnalysisStatus.Failed && saved.Stage == stage && saved.InputHash == inputHash
                            orderby previous.CompletedAt descending
                            select saved.Output).FirstOrDefaultAsync(ct);
        return output is null ? null : new(output, false);
    }

    public async Task SaveCheckpointAsync(RunClaim claim, string stage, int number, string inputHash, string output, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var run = await LockRun(claim.RunId, ct);
        if (run is null || !run.Owns(claim.Token, Now)) throw new ModelException("AnalysisLeaseLost", true);
        db.Set<AnalysisCheckpoint>().Add(new AnalysisCheckpoint
        {
            RunId = run.Id,
            Stage = stage,
            Number = number,
            InputHash = inputHash,
            Output = output
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task<bool> RenewAsync(RunClaim claim, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var run = await LockRun(claim.RunId, ct);
        if (run is null || !run.Owns(claim.Token, Now)) return false;
        run.Renew(claim.Token, Now, Lease); await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return true;
    }
    public async Task CompleteAsync(RunClaim claim, ModelOutput output, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var scope = await db.AnalysisRuns.AsNoTracking().SingleAsync(x => x.Id == claim.RunId, ct);
        await LockWorkspace(scope.WorkspaceId, ct); await LockMeeting(scope.WorkspaceId, scope.MeetingId, ct);
        var run = (await LockRun(claim.RunId, ct))!;
        if (!run.Owns(claim.Token, Now)) return;
        foreach (var item in output.Outcomes)
        {
            var outcome = new Outcome { WorkspaceId = run.WorkspaceId, MeetingId = run.MeetingId, TranscriptRevisionId = run.TranscriptRevisionId, AnalysisRunId = run.Id, Origin = OutcomeOrigin.Ai, Kind = item.Kind };
            var revision = new OutcomeRevision
            {
                WorkspaceId = run.WorkspaceId,
                MeetingId = run.MeetingId,
                TranscriptRevisionId = run.TranscriptRevisionId,
                OutcomeId = outcome.Id,
                Title = item.Title,
                Body = item.Body,
                ProposedOwnerText = item.ProposedOwnerText,
                ProposedDueText = item.ProposedDueText,
                CreatedAt = Now
            };
            db.Outcomes.Add(outcome); db.OutcomeRevisions.Add(revision);
            AddEvidence(item.Evidence.ContentSegmentIds, EvidencePurpose.Content); AddEvidence(item.Evidence.OwnerSegmentIds, EvidencePurpose.Owner); AddEvidence(item.Evidence.DueDateSegmentIds, EvidencePurpose.DueDate);
            void AddEvidence(Guid[] ids, EvidencePurpose purpose) => db.Evidence.AddRange(ids.Select(id => new OutcomeEvidence { WorkspaceId = run.WorkspaceId, MeetingId = run.MeetingId, TranscriptRevisionId = run.TranscriptRevisionId, OutcomeRevisionId = revision.Id, SegmentId = id, Purpose = purpose }));
            Event(run, "OutcomeProposed", outcome: outcome.Id, revision: revision.Id);
        }
        run.Complete(claim.Token, Now, output.Outcomes.Count(x => x.Kind == OutcomeKind.Summary), output.Outcomes.Count(x => x.Kind == OutcomeKind.Task), output.Outcomes.Count(x => x.Kind == OutcomeKind.Decision));
        Event(run, "AnalysisSucceeded"); await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
    }
    public async Task FailAsync(RunClaim claim, string code, bool transient, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var scope = await db.AnalysisRuns.AsNoTracking().SingleAsync(x => x.Id == claim.RunId, ct);
        await LockWorkspace(scope.WorkspaceId, ct); await LockMeeting(scope.WorkspaceId, scope.MeetingId, ct);
        var run = await LockRun(claim.RunId, ct);
        if (run is null || !run.Owns(claim.Token, Now)) return;
        var retry = transient && run.AttemptCount < options.Value.MaxAttempts;
        run.Fail(claim.Token, Now, code, retry, Backoff(run));
        if (retry) Enqueue(run, run.NextAttemptAt);
        Event(run, retry ? "AnalysisRetryScheduled" : "AnalysisFailed");
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
    }
    private TimeSpan Backoff(AnalysisRun run) => TimeSpan.FromSeconds(options.Value.RetrySeconds * Math.Pow(2, run.AttemptCount - 1));
    public async Task RecoverAsync(CancellationToken ct)
    {
        var now = Now;
        // Discover without holding run locks; each recovery takes the same lock order as completion.
        // A transaction per run also avoids holding locks across unrelated workspaces.
        var candidates = await db.AnalysisRuns.AsNoTracking().Where(x => x.Status == AnalysisStatus.Running && x.LeaseUntil <= now)
            .OrderBy(x => x.LeaseUntil).ThenBy(x => x.Id).Take(50).Select(x => new { x.Id, x.WorkspaceId, x.MeetingId }).ToListAsync(ct);
        foreach (var candidate in candidates)
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await LockWorkspace(candidate.WorkspaceId, ct); await LockMeeting(candidate.WorkspaceId, candidate.MeetingId, ct);
            var run = await LockRun(candidate.Id, ct);
            if (run is null || run.Status != AnalysisStatus.Running || run.LeaseUntil > Now) continue;
            var retry = run.AttemptCount < options.Value.MaxAttempts;
            run.Recover(Now, retry, Backoff(run)); if (retry) Enqueue(run, run.NextAttemptAt);
            Event(run, retry ? "AnalysisRetryScheduled" : "AnalysisFailed");
            await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        }
    }
}
