using TeamTrace.Domain.Review;

namespace TeamTrace.Domain.Outcomes;

public enum OutcomeKind { Summary, Task, Decision }
public enum OutcomeOrigin { Ai, Manual }
public enum EvidencePurpose { Content, Owner, DueDate }
public sealed class Outcome
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid WorkspaceId { get; init; }
    public Guid MeetingId { get; init; }
    public Guid TranscriptRevisionId { get; init; }
    public Guid? AnalysisRunId { get; init; }
    public OutcomeOrigin Origin { get; init; }
    public OutcomeKind Kind { get; init; }
    public ReviewStatus ReviewStatus { get; private set; } = ReviewStatus.Draft;
    public int Version { get; private set; } = 1;
    public Guid? SupersedesOutcomeId { get; private set; }
    public void EnsureDraft()
    {
        if (ReviewStatus != ReviewStatus.Draft) throw new OutcomeRuleException("OutcomeTerminal");
    }
    public void Correct() { EnsureDraft(); Version++; }
    public void Confirm(bool currentSource, bool hasContentEvidence, bool hasActiveOwner, Guid? supersedesOutcomeId = null)
    {
        EnsureDraft();
        if (!currentSource) throw new OutcomeRuleException("SourceOutdated");
        if (!hasContentEvidence) throw new OutcomeRuleException("ContentEvidenceRequired");
        if (Kind == OutcomeKind.Task && !hasActiveOwner) throw new OutcomeRuleException("TaskOwnerRequired");
        if (supersedesOutcomeId.HasValue && (Kind != OutcomeKind.Decision || supersedesOutcomeId == Id || supersedesOutcomeId == Guid.Empty))
            throw new OutcomeRuleException("InvalidDecisionReplacement");
        SupersedesOutcomeId = supersedesOutcomeId;
        ReviewStatus = ReviewStatus.Confirmed; Version++;
    }
    public void Reject(string reason)
    {
        EnsureDraft();
        if (string.IsNullOrWhiteSpace(reason)) throw new OutcomeRuleException("ReasonRequired");
        ReviewStatus = ReviewStatus.Rejected; Version++;
    }
}
public sealed class OutcomeRevision
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid WorkspaceId { get; init; }
    public Guid MeetingId { get; init; }
    public Guid TranscriptRevisionId { get; init; }
    public Guid OutcomeId { get; init; }
    public int RevisionNo { get; init; } = 1;
    public string Title { get; init; } = "";
    public string Body { get; init; } = "";
    public string? ProposedOwnerText { get; init; }
    public string? ProposedDueText { get; init; }
    public Guid? OwnerMemberId { get; init; }
    public DateOnly? DueDate { get; init; }
    public Guid? ActorUserId { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
}
public sealed class OutcomeEvidence
{
    public Guid WorkspaceId { get; init; }
    public Guid MeetingId { get; init; }
    public Guid TranscriptRevisionId { get; init; }
    public Guid OutcomeRevisionId { get; init; }
    public Guid SegmentId { get; init; }
    public EvidencePurpose Purpose { get; init; }
}

public sealed class OutcomeRuleException(string code) : Exception(code)
{
    public string Code { get; } = code;
}
