using TeamTrace.Domain.Intake;
using TeamTrace.Domain.Outcomes;

namespace TeamTrace.Application.Review;

public sealed class ReviewException(int status, string code) : Exception(code)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
}
public sealed record EvidenceInput(Guid SegmentId, string Purpose);
public sealed record DraftContent(string Title, string Body, string? ProposedOwnerText, string? ProposedDueText,
    Guid? OwnerMemberId, DateOnly? DueDate, EvidenceInput[] Evidence);
public sealed record ManualDraft(Guid TranscriptRevisionId, int ExpectedMeetingVersion, string Kind, DraftContent Content, string Reason);
public sealed record CorrectDraft(int ExpectedVersion, Guid ExpectedRevisionId, DraftContent Content, string Reason);
public sealed record ConfirmDraft(int ExpectedVersion, Guid ExpectedRevisionId, Guid ExpectedTranscriptRevisionId,
    Guid? SupersedesOutcomeId = null, int? ExpectedTargetVersion = null);
public sealed record RejectDraft(int ExpectedVersion, Guid ExpectedRevisionId, string Reason);
public sealed record ReviewResult(Guid Id, int Version, Guid RevisionId, string ReviewStatus, Guid TranscriptRevisionId);
public sealed record EvidenceKey(Guid SegmentId, EvidencePurpose Purpose);
public sealed record MemberView(Guid Id, Guid UserId, string? DisplayName, string Status, bool UserActive);
public sealed record EvidenceView(Guid SegmentId, string Purpose, int SequenceNo, string? SpeakerLabel, long StartMs, long EndMs, string Content);
public sealed record SegmentView(Guid Id, Guid TranscriptRevisionId, int SequenceNo, string? SpeakerLabel, long StartMs, long EndMs, string Content);
public sealed record SegmentSearchPage(IReadOnlyList<SegmentView> Items, bool HasMore);
public sealed record NormalizedDraftHints(MemberView? Owner, DateOnly? DueDate);
public sealed record RevisionView(Guid Id, int RevisionNo, Guid TranscriptRevisionId, string Title, string Body,
    string? ProposedOwnerText, string? ProposedDueText, Guid? OwnerMemberId, MemberView? Owner, DateOnly? DueDate,
    Guid? ActorUserId, DateTimeOffset CreatedAt, IReadOnlyList<EvidenceView> Evidence, NormalizedDraftHints? NormalizedHints = null);
public sealed record ReviewActions(bool Correct, bool Confirm, bool Reject);
public sealed record OutcomeView(Guid Id, Guid WorkspaceId, Guid MeetingId, Guid TranscriptRevisionId, Guid? AnalysisRunId,
    string Origin, string Kind, string ReviewStatus, int Version, bool IsOutdated, RevisionView LatestRevision,
    ReviewActions PermittedActions, IReadOnlyList<Guid> PossibleDuplicateOutcomeIds, string DuplicateCriterion, bool DuplicateMatchesTruncated,
    DecisionLink? Supersedes = null, DecisionLink? SupersededBy = null);
public sealed record DecisionLink(Guid OutcomeId, Guid MeetingId);
public sealed record DecisionLedgerItem(Guid Id, Guid MeetingId, string MeetingTitle, int Version, Guid TranscriptRevisionId,
    bool IsOutdated, Guid RevisionId, int RevisionNo, string Title, DateTimeOffset? ConfirmedAt,
    Guid? ConfirmedByUserId, string? ConfirmedByDisplayName, DecisionLink? Supersedes, DecisionLink? SupersededBy);
public sealed record DecisionFilter(string Status = "effective", Guid? MeetingId = null, string? Cursor = null, int Limit = 50, string? Search = null);
public sealed record ActivityView(Guid Id, Guid WorkspaceId, Guid? MeetingId, string ActorKind, Guid? ActorUserId,
    string? ActorDisplayName, string? ActorRole, string Action, Guid? MemberId, Guid? TranscriptRevisionId,
    Guid? AnalysisRunId, Guid? OutcomeId, Guid? OutcomeRevisionId, string? Reason, string? CorrelationId, DateTimeOffset OccurredAt, Guid? TaskHandoffId = null, Guid? ConnectionId = null,
    Guid? SupersedesOutcomeId = null, string? MeetingTitle = null);
public sealed record ReviewPage<T>(IReadOnlyList<T> Items, string? NextCursor);
public sealed record OutcomeFilter(Guid? AnalysisRunId = null, string? Origin = null, Guid? TranscriptRevisionId = null,
    string? Kind = null, string? ReviewStatus = null, Guid? OwnerMemberId = null, DateOnly? DueFrom = null,
    DateOnly? DueTo = null, string DueState = "Any", string? Cursor = null, int Limit = 50, string OwnerState = "Any");
public sealed record ReviewAccess(string Role, bool CanWrite, bool CanReview, DateTimeOffset? ArchivedAt);
public sealed record ReviewState(Guid UserId, WorkspaceMember Member, Meeting Meeting, Guid? CurrentSourceId,
    Outcome? Outcome, OutcomeRevision? LatestRevision);
public interface IReviewTransaction
{
    Task<bool> IsActiveOwnerAsync(Guid member, CancellationToken ct);
    Task<bool> EvidenceExistsAsync(Guid source, IReadOnlyList<EvidenceKey> evidence, CancellationToken ct);
    Task<IReadOnlyList<EvidenceKey>> ReadEvidenceAsync(Guid revision, CancellationToken ct);
    Task<Outcome?> FindDecisionTargetAsync(Guid id, CancellationToken ct);
    Task<bool> HasConfirmedReplacementAsync(Guid id, CancellationToken ct);
    void AddOutcome(Outcome outcome);
    void AppendRevision(OutcomeRevision revision, IReadOnlyList<EvidenceKey> evidence);
    void Record(Outcome outcome, Guid revision, string action, string? reason);
}
public interface IReviewStore
{
    Task<T> MutateAsync<T>(Guid user, Guid workspace, Guid meeting, Guid? outcome,
        Func<ReviewState, IReviewTransaction, CancellationToken, Task<T>> action, CancellationToken ct);
}
public sealed record InboxMeeting(Guid MeetingId, string Title, DateTimeOffset Date, int DraftCount, Guid NextOutcomeId);
public sealed record InboxPage(int TotalMeetings, IReadOnlyList<InboxMeeting> Items, bool HasMore);

public interface IReviewReads
{
    Task<InboxPage> InboxAsync(Guid user, Guid workspace, int page, CancellationToken ct);
    Task<ReviewAccess> AccessAsync(Guid user, Guid workspace, CancellationToken ct);
    Task<ReviewPage<MemberView>> MembersAsync(Guid user, Guid workspace, string? search, string? cursor, CancellationToken ct);
    Task<ReviewPage<DecisionLedgerItem>> DecisionsAsync(Guid user, Guid workspace, DecisionFilter filter, CancellationToken ct);
    Task<OutcomeView> GetAsync(Guid user, Guid workspace, Guid meeting, Guid outcome, CancellationToken ct);
    Task<ReviewPage<OutcomeView>> ListAsync(Guid user, Guid workspace, Guid meeting, OutcomeFilter filter, CancellationToken ct);
    Task<ReviewPage<RevisionView>> RevisionsAsync(Guid user, Guid workspace, Guid meeting, Guid outcome, string? cursor, int limit, CancellationToken ct);
    Task<RevisionView> RevisionAsync(Guid user, Guid workspace, Guid meeting, Guid outcome, Guid revision, CancellationToken ct);
    Task<SegmentView> SegmentAsync(Guid user, Guid workspace, Guid meeting, Guid source, Guid segment, CancellationToken ct);
    Task<SegmentSearchPage> SearchSegmentsAsync(Guid user, Guid workspace, Guid meeting, Guid source, string? search, int page, CancellationToken ct);
    Task<ReviewPage<ActivityView>> ActivityAsync(Guid user, Guid workspace, Guid meeting, Guid? outcome, string? cursor, int limit, CancellationToken ct);
    Task<IReadOnlyList<ActivityView>> LegacyActivityAsync(Guid user, Guid workspace, int page, CancellationToken ct, string? category = null);
}
public interface IOutcomeReviewService
{
    Task<ReviewResult> CreateAsync(Guid user, Guid workspace, Guid meeting, ManualDraft request, CancellationToken ct);
    Task<ReviewResult> CorrectAsync(Guid user, Guid workspace, Guid meeting, Guid outcome, CorrectDraft request, CancellationToken ct);
    Task<ReviewResult> ConfirmAsync(Guid user, Guid workspace, Guid meeting, Guid outcome, ConfirmDraft request, CancellationToken ct);
    Task<ReviewResult> RejectAsync(Guid user, Guid workspace, Guid meeting, Guid outcome, RejectDraft request, CancellationToken ct);
}
