using TeamTrace.Domain.Review;

namespace TeamTrace.Domain.Tests.Review;

public sealed class ReviewableOutcomeTests
{
    [Fact]
    public void NewOutcomeIsDraftAndCannotBeHandedOff()
    {
        var outcome = new ReviewableOutcome(Guid.NewGuid());

        Assert.Equal(ReviewStatus.Draft, outcome.Status);
        Assert.False(outcome.IsEligibleForHandoff);
    }

    [Fact]
    public void ConfirmedOutcomeBecomesEligibleForHandoff()
    {
        var outcome = new ReviewableOutcome(Guid.NewGuid());

        outcome.Confirm();

        Assert.Equal(ReviewStatus.Confirmed, outcome.Status);
        Assert.True(outcome.IsEligibleForHandoff);
    }

    [Fact]
    public void ReviewedOutcomeCannotBeReviewedAgain()
    {
        var outcome = new ReviewableOutcome(Guid.NewGuid());
        outcome.Reject();

        Assert.Throws<InvalidOperationException>(outcome.Confirm);
    }
}

