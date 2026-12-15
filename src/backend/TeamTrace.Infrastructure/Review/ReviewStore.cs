using Microsoft.EntityFrameworkCore;
using Npgsql;
using TeamTrace.Application.Intake;
using TeamTrace.Application.Review;
using TeamTrace.Domain.Intake;
using TeamTrace.Domain.Outcomes;
using TeamTrace.Domain.Review;
using TeamTrace.Infrastructure.MicrosoftGraph;
using TeamTrace.Infrastructure.Persistence;

namespace TeamTrace.Infrastructure.Review;

public sealed class ReviewStore(TeamTraceDbContext db, IWorkspaceAuthorization authorization, TimeProvider clock,
    OutlookCalendarScheduler calendar) : IReviewStore
{
    public async Task<T> MutateAsync<T>(Guid user, Guid workspace, Guid meeting, Guid? outcome,
        Func<ReviewState, IReviewTransaction, CancellationToken, Task<T>> action, CancellationToken ct)
    {
        await AuthorizeAsync(authorization, user, workspace, false, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT id FROM workspace WHERE id = {workspace} FOR UPDATE", ct);
        var member = await AuthorizeAsync(authorization, user, workspace, true, ct);
        var row = await db.Meetings.FromSqlInterpolated($"SELECT * FROM meeting WHERE workspace_id = {workspace} AND id = {meeting} FOR UPDATE").SingleOrDefaultAsync(ct) ?? throw new ReviewException(404, "MeetingUnavailable");
        if (row.ArchivedAt is not null) throw new ReviewException(409, "MeetingArchived");
        Outcome? result = null; OutcomeRevision? latest = null;
        if (outcome.HasValue)
        {
            result = await db.Outcomes.FromSqlInterpolated($"SELECT * FROM outcome WHERE workspace_id = {workspace} AND meeting_id = {meeting} AND id = {outcome.Value} FOR UPDATE").SingleOrDefaultAsync(ct) ?? throw new ReviewException(404, "OutcomeUnavailable");
            latest = await db.OutcomeRevisions.AsNoTracking().Where(x => x.OutcomeId == outcome).OrderByDescending(x => x.RevisionNo).FirstAsync(ct);
        }
        var current = await db.Revisions.Where(x => x.WorkspaceId == workspace && x.MeetingId == meeting).OrderByDescending(x => x.RevisionNo).Select(x => (Guid?)x.Id).FirstOrDefaultAsync(ct);
        var state = new ReviewState(user, member, row, current, result, latest);
        try
        {
            var response = await action(state, new Writer(db, state, clock), ct);
            // Queue the owner's automatic Outlook entry in the same transaction as the confirmation.
            if (result is { Kind: OutcomeKind.Task, ReviewStatus: ReviewStatus.Confirmed } && latest is not null &&
                db.Entry(result).Property(x => x.ReviewStatus).OriginalValue != ReviewStatus.Confirmed)
                await calendar.TaskConfirmedAsync(result, latest, ct);
            await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return response;
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException
        { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "UX_outcome_confirmed_replacement" })
        {
            throw new ReviewException(409, "DecisionAlreadySuperseded");
        }
        catch (OutcomeRuleException e) { throw new ReviewException(e.Code is "TaskOwnerRequired" or "ContentEvidenceRequired" or "ReasonRequired" ? 422 : 409, e.Code); }
    }
    internal static async Task<WorkspaceMember> AuthorizeAsync(IWorkspaceAuthorization authorization, Guid user, Guid workspace, bool write, CancellationToken ct)
    {
        try { return await authorization.AuthorizeAsync(user, workspace, write, false, ct); }
        catch (IntakeException e) { throw new ReviewException(e.Status, e.Status switch { 401 => "AccountUnavailable", 403 => "PermissionDenied", 404 => "WorkspaceUnavailable", 409 => "WorkspaceArchived", _ => "DatabaseUnavailable" }); }
    }
    private sealed class Writer(TeamTraceDbContext db, ReviewState state, TimeProvider clock) : IReviewTransaction
    {
        public Task<bool> IsActiveOwnerAsync(Guid member, CancellationToken ct) => db.Members.AsNoTracking().AnyAsync(x => x.Id == member && x.WorkspaceId == state.Meeting.WorkspaceId
            && x.Status == MemberStatus.Active && db.Users.Any(u => u.Id == x.UserId && u.DisabledAt == null), ct);
        public async Task<bool> EvidenceExistsAsync(Guid source, IReadOnlyList<EvidenceKey> evidence, CancellationToken ct)
        {
            var ids = evidence.Select(x => x.SegmentId).Distinct().ToArray();
            return await db.Segments.CountAsync(x => x.WorkspaceId == state.Meeting.WorkspaceId && x.MeetingId == state.Meeting.Id && x.TranscriptRevisionId == source && ids.Contains(x.Id), ct) == ids.Length;
        }
        public async Task<IReadOnlyList<EvidenceKey>> ReadEvidenceAsync(Guid revision, CancellationToken ct) => await db.Evidence.AsNoTracking()
            .Where(x => x.OutcomeRevisionId == revision && x.WorkspaceId == state.Meeting.WorkspaceId && x.MeetingId == state.Meeting.Id).Select(x => new EvidenceKey(x.SegmentId, x.Purpose)).ToListAsync(ct);
        // Review mutations share the workspace lock. The target and ancestors are read in that
        // transaction without locking additional meeting rows or changing terminal outcomes.
        public Task<Outcome?> FindDecisionTargetAsync(Guid id, CancellationToken ct) => db.Outcomes.AsNoTracking()
            .SingleOrDefaultAsync(x => x.WorkspaceId == state.Meeting.WorkspaceId && x.Id == id, ct);

        public Task<bool> HasConfirmedReplacementAsync(Guid id, CancellationToken ct) => db.Outcomes.AsNoTracking()
            .AnyAsync(x => x.WorkspaceId == state.Meeting.WorkspaceId && x.SupersedesOutcomeId == id && x.ReviewStatus == ReviewStatus.Confirmed, ct);

        public void AddOutcome(Outcome outcome) => db.Outcomes.Add(outcome);
        public void AppendRevision(OutcomeRevision revision, IReadOnlyList<EvidenceKey> evidence)
        {
            db.OutcomeRevisions.Add(revision);
            db.Evidence.AddRange(evidence.Select(x => new OutcomeEvidence
            {
                WorkspaceId = revision.WorkspaceId,
                MeetingId = revision.MeetingId,
                TranscriptRevisionId = revision.TranscriptRevisionId,
                OutcomeRevisionId = revision.Id,
                SegmentId = x.SegmentId,
                Purpose = x.Purpose
            }));
        }
        public void Record(Outcome outcome, Guid revision, string action, string? reason) => db.Activities.Add(new ActivityEvent
        {
            WorkspaceId = state.Meeting.WorkspaceId,
            MeetingId = state.Meeting.Id,
            ActorKind = "Human",
            ActorUserId = state.UserId,
            ActorRole = state.Member.Role.ToString(),
            Action = action,
            TranscriptRevisionId = outcome.TranscriptRevisionId,
            AnalysisRunId = outcome.AnalysisRunId,
            OutcomeId = outcome.Id,
            OutcomeRevisionId = revision,
            Reason = reason,
            CorrelationId = outcome.Id.ToString(),
            OccurredAt = clock.GetUtcNow()
        });
    }
}
