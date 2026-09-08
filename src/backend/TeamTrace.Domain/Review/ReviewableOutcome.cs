namespace TeamTrace.Domain.Review;

public sealed class ReviewableOutcome
{
    public ReviewableOutcome(Guid id)
    {
        if (id == Guid.Empty)
        {
            throw new ArgumentException("An outcome identifier is required.", nameof(id));
        }

        Id = id;
    }

    public Guid Id { get; }

    public ReviewStatus Status { get; private set; } = ReviewStatus.Draft;

    public bool IsEligibleForHandoff => Status == ReviewStatus.Confirmed;

    public void Confirm()
    {
        EnsureDraft();
        Status = ReviewStatus.Confirmed;
    }

    public void Reject()
    {
        EnsureDraft();
        Status = ReviewStatus.Rejected;
    }

    private void EnsureDraft()
    {
        if (Status != ReviewStatus.Draft)
        {
            throw new InvalidOperationException("Only a draft outcome can be reviewed.");
        }
    }
}

