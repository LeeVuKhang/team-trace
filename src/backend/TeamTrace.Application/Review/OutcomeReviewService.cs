using TeamTrace.Application.Analysis;
using TeamTrace.Domain.Intake;
using TeamTrace.Domain.Outcomes;
using TeamTrace.Domain.Review;

namespace TeamTrace.Application.Review;

public sealed class OutcomeReviewService(IReviewStore store, TimeProvider clock) : IOutcomeReviewService
{
    public Task<ReviewResult> CreateAsync(Guid user, Guid workspace, Guid meeting, ManualDraft request, CancellationToken ct) =>
        store.MutateAsync(user, workspace, meeting, null, async (state, tx, token) =>
        {
            Reason(request.Reason);
            if (request.ExpectedMeetingVersion < 1 || request.TranscriptRevisionId == Guid.Empty) throw new ReviewException(422, "InvalidRequest");
            if (state.Meeting.Version != request.ExpectedMeetingVersion || state.CurrentSourceId != request.TranscriptRevisionId) throw new ReviewException(409, "SourceOrVersionChanged");
            var kind = Parse<OutcomeKind>(request.Kind);
            var evidence = await ValidateAsync(kind, request.Content, request.TranscriptRevisionId, tx, token);
            var outcome = new Outcome { WorkspaceId = workspace, MeetingId = meeting, TranscriptRevisionId = request.TranscriptRevisionId, Kind = kind, Origin = OutcomeOrigin.Manual };
            tx.AddOutcome(outcome);
            var revision = Append(state, tx, outcome, 1, request.Content, evidence);
            tx.Record(outcome, revision.Id, "OutcomeCreated", request.Reason);
            return Result(outcome, revision);
        }, ct);
    public Task<ReviewResult> CorrectAsync(Guid user, Guid workspace, Guid meeting, Guid outcome, CorrectDraft request, CancellationToken ct) =>
        store.MutateAsync(user, workspace, meeting, outcome, async (state, tx, token) =>
        {
            Reason(request.Reason); Exact(state, request.ExpectedVersion, request.ExpectedRevisionId);
            var row = state.Outcome!;
            var evidence = await ValidateAsync(row.Kind, request.Content, row.TranscriptRevisionId, tx, token);
            row.Correct();
            var revision = Append(state, tx, row, state.LatestRevision!.RevisionNo + 1, request.Content, evidence);
            tx.Record(row, revision.Id, "OutcomeCorrected", request.Reason);
            return Result(row, revision);
        }, ct);
    public Task<ReviewResult> ConfirmAsync(Guid user, Guid workspace, Guid meeting, Guid outcome, ConfirmDraft request, CancellationToken ct) =>
        store.MutateAsync(user, workspace, meeting, outcome, async (state, tx, token) =>
        {
            CanReview(state); Exact(state, request.ExpectedVersion, request.ExpectedRevisionId);
            if (request.ExpectedTranscriptRevisionId == Guid.Empty) throw new ReviewException(422, "InvalidRequest");
            var row = state.Outcome!; var revision = state.LatestRevision!;
            if (request.ExpectedTranscriptRevisionId != row.TranscriptRevisionId) throw new ReviewException(409, "SourceChanged");
            await ValidateReplacementAsync(row, request, tx, token);
            var keys = await tx.ReadEvidenceAsync(revision.Id, token);
            var content = new DraftContent(revision.Title, revision.Body, revision.ProposedOwnerText, revision.ProposedDueText,
                revision.OwnerMemberId, revision.DueDate, keys.Select(x => new EvidenceInput(x.SegmentId, x.Purpose.ToString())).ToArray());
            await ValidateAsync(row.Kind, content, row.TranscriptRevisionId, tx, token);
            var activeOwner = revision.OwnerMemberId.HasValue && await tx.IsActiveOwnerAsync(revision.OwnerMemberId.Value, token);
            row.Confirm(state.CurrentSourceId == row.TranscriptRevisionId, keys.Any(x => x.Purpose == EvidencePurpose.Content), activeOwner, request.SupersedesOutcomeId);
            tx.Record(row, revision.Id, "OutcomeConfirmed", null);
            return Result(row, revision);
        }, ct);
    public Task<ReviewResult> RejectAsync(Guid user, Guid workspace, Guid meeting, Guid outcome, RejectDraft request, CancellationToken ct) =>
        store.MutateAsync(user, workspace, meeting, outcome, (state, tx, _) =>
        {
            CanReview(state); Reason(request.Reason); Exact(state, request.ExpectedVersion, request.ExpectedRevisionId);
            state.Outcome!.Reject(request.Reason);
            tx.Record(state.Outcome, state.LatestRevision!.Id, "OutcomeRejected", request.Reason);
            return Task.FromResult(Result(state.Outcome, state.LatestRevision));
        }, ct);
    private static async Task ValidateReplacementAsync(Outcome replacement, ConfirmDraft request, IReviewTransaction tx, CancellationToken ct)
    {
        if (request.SupersedesOutcomeId.HasValue != request.ExpectedTargetVersion.HasValue || request.ExpectedTargetVersion is < 1)
            throw new ReviewException(422, "InvalidDecisionReplacement");
        if (request.SupersedesOutcomeId is not Guid id) return;
        if (replacement.Kind != OutcomeKind.Decision || id == Guid.Empty || id == replacement.Id)
            throw new ReviewException(422, "InvalidDecisionReplacement");

        var target = await tx.FindDecisionTargetAsync(id, ct) ?? throw new ReviewException(404, "DecisionTargetUnavailable");
        if (target.Kind != OutcomeKind.Decision || target.ReviewStatus != ReviewStatus.Confirmed)
            throw new ReviewException(422, "InvalidDecisionTarget");
        if (await tx.HasConfirmedReplacementAsync(id, ct))
            throw new ReviewException(409, "DecisionAlreadySuperseded");
        if (target.Version != request.ExpectedTargetVersion)
            throw new ReviewException(409, "DecisionTargetChanged");

        var visited = new HashSet<Guid> { replacement.Id, target.Id };
        while (target.SupersedesOutcomeId is Guid predecessor)
        {
            if (!visited.Add(predecessor))
                throw new ReviewException(409, "InvalidDecisionChain");
            target = await tx.FindDecisionTargetAsync(predecessor, ct) ?? throw new ReviewException(409, "InvalidDecisionChain");
            if (target.Kind != OutcomeKind.Decision || target.ReviewStatus != ReviewStatus.Confirmed)
                throw new ReviewException(409, "InvalidDecisionChain");
        }
    }

    private OutcomeRevision Append(ReviewState state, IReviewTransaction tx, Outcome outcome, int number, DraftContent content, IReadOnlyList<EvidenceKey> evidence)
    {
        var revision = new OutcomeRevision
        {
            WorkspaceId = outcome.WorkspaceId,
            MeetingId = outcome.MeetingId,
            TranscriptRevisionId = outcome.TranscriptRevisionId,
            OutcomeId = outcome.Id,
            RevisionNo = number,
            Title = content.Title,
            Body = content.Body,
            ProposedOwnerText = content.ProposedOwnerText,
            ProposedDueText = content.ProposedDueText,
            OwnerMemberId = content.OwnerMemberId,
            DueDate = content.DueDate,
            ActorUserId = state.UserId,
            CreatedAt = clock.GetUtcNow()
        };
        tx.AppendRevision(revision, evidence); return revision;
    }
    private static ReviewResult Result(Outcome outcome, OutcomeRevision revision) => new(outcome.Id, outcome.Version, revision.Id, outcome.ReviewStatus.ToString(), outcome.TranscriptRevisionId);
    private static void Exact(ReviewState state, int version, Guid revision)
    {
        if (version < 1 || revision == Guid.Empty) throw new ReviewException(422, "InvalidRequest");
        if (state.Outcome!.Version != version || state.LatestRevision!.Id != revision) throw new ReviewException(409, "VersionOrRevisionChanged");
        state.Outcome.EnsureDraft();
    }
    private static void CanReview(ReviewState state)
    {
        if (state.Member.Role is not (MemberRole.Owner or MemberRole.Manager)) throw new ReviewException(403, "PermissionDenied");
    }
    private static void Reason(string? reason)
    {
        if (string.IsNullOrWhiteSpace(reason) || reason.Length > 1000) throw new ReviewException(422, "ReasonRequired");
    }
    public static T Parse<T>(string? value) where T : struct, Enum =>
        value is not null && Enum.GetNames<T>().Contains(value, StringComparer.Ordinal) ? Enum.Parse<T>(value) : throw new ReviewException(422, "InvalidEnum");
    private static async Task<IReadOnlyList<EvidenceKey>> ValidateAsync(OutcomeKind kind, DraftContent? content, Guid source, IReviewTransaction tx, CancellationToken ct)
    {
        if (content is null || string.IsNullOrWhiteSpace(content.Title) || content.Title.Length > AnalysisContract.MaxTitle
            || string.IsNullOrWhiteSpace(content.Body) || content.Body.Length > AnalysisContract.MaxBody
            || content.ProposedOwnerText?.Length > AnalysisContract.MaxSuggestion || content.ProposedDueText?.Length > AnalysisContract.MaxSuggestion
            || content.Evidence is null || content.Evidence.Length > AnalysisContract.MaxEvidence * 3) throw new ReviewException(422, "InvalidContent");
        if (kind != OutcomeKind.Task && (content.OwnerMemberId is not null || content.DueDate is not null || content.ProposedOwnerText is not null || content.ProposedDueText is not null)) throw new ReviewException(422, "TaskFieldsNotAllowed");
        var keys = content.Evidence.Select(x => x is not null ? new EvidenceKey(x.SegmentId, Parse<EvidencePurpose>(x.Purpose)) : throw new ReviewException(422, "InvalidEvidence")).ToArray();
        if (!keys.Any(x => x.Purpose == EvidencePurpose.Content) || keys.Distinct().Count() != keys.Length
            || keys.GroupBy(x => x.Purpose).Any(x => x.Count() > AnalysisContract.MaxEvidence)
            || (kind != OutcomeKind.Task && keys.Any(x => x.Purpose != EvidencePurpose.Content))
            || (keys.Any(x => x.Purpose == EvidencePurpose.Owner) && content.OwnerMemberId is null && string.IsNullOrWhiteSpace(content.ProposedOwnerText))
            || (keys.Any(x => x.Purpose == EvidencePurpose.DueDate) && content.DueDate is null && string.IsNullOrWhiteSpace(content.ProposedDueText))
            || !await tx.EvidenceExistsAsync(source, keys, ct)) throw new ReviewException(422, "InvalidEvidence");
        if (content.OwnerMemberId.HasValue && !await tx.IsActiveOwnerAsync(content.OwnerMemberId.Value, ct)) throw new ReviewException(422, "OwnerUnavailable");
        return keys;
    }
}
