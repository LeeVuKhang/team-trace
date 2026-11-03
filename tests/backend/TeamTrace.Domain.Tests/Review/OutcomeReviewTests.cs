using TeamTrace.Domain.Outcomes;
using TeamTrace.Domain.Review;

namespace TeamTrace.Domain.Tests.Review;

public sealed class OutcomeReviewTests
{
    [Fact]
    public void DraftCorrectionAndReviewAdvanceVersionAndTerminalStateIsImmutable()
    {
        var outcome = new Outcome { Kind = OutcomeKind.Task };
        Assert.Equal(ReviewStatus.Draft, outcome.ReviewStatus); outcome.Correct(); Assert.Equal(2, outcome.Version);
        outcome.Confirm(true, true, true); Assert.Equal(ReviewStatus.Confirmed, outcome.ReviewStatus); Assert.Equal(3, outcome.Version);
        Assert.Throws<OutcomeRuleException>(outcome.Correct);
        Assert.Throws<OutcomeRuleException>(() => outcome.Confirm(true, true, true));
        Assert.Throws<OutcomeRuleException>(() => outcome.Reject("Cannot reopen"));
    }
    [Theory]
    [InlineData(false, true, true, "SourceOutdated")]
    [InlineData(true, false, true, "ContentEvidenceRequired")]
    [InlineData(true, true, false, "TaskOwnerRequired")]
    public void ConfirmRequiresCurrentSourceContentEvidenceAndActiveTaskOwner(bool current, bool evidence, bool owner, string code)
    {
        var outcome = new Outcome { Kind = OutcomeKind.Task };
        Assert.Equal(code, Assert.Throws<OutcomeRuleException>(() => outcome.Confirm(current, evidence, owner)).Code);
        Assert.Equal(ReviewStatus.Draft, outcome.ReviewStatus); Assert.Equal(1, outcome.Version);
    }
    [Theory]
    [InlineData(OutcomeKind.Summary)]
    [InlineData(OutcomeKind.Decision)]
    public void NonTasksNeedNoOwner(OutcomeKind kind)
    {
        var outcome = new Outcome { Kind = kind }; outcome.Confirm(true, true, false); Assert.Equal(ReviewStatus.Confirmed, outcome.ReviewStatus);
    }
    [Fact]
    public void RejectRequiresReasonAndIsTerminal()
    {
        var outcome = new Outcome(); Assert.Throws<OutcomeRuleException>(() => outcome.Reject(" "));
        outcome.Reject("Unsupported proposal"); Assert.Equal(ReviewStatus.Rejected, outcome.ReviewStatus);
        Assert.Throws<OutcomeRuleException>(outcome.Correct);
    }
}
