using TeamTrace.Domain.Handoff;

namespace TeamTrace.Domain.Tests.Review;

public sealed class TaskHandoffTests
{
    [Fact]
    public void LeaseFencesCompletionAndUnknownCannotBecomeFailedOrRetry()
    {
        var h = new TaskHandoff(); var now = DateTimeOffset.UtcNow; var token = h.Claim(now, TimeSpan.FromSeconds(10));
        Assert.True(h.Owns(token, now)); Assert.False(h.Owns(Guid.NewGuid(), now)); Assert.False(h.Owns(token, now.AddSeconds(10)));
        h.Resolve(HandoffStatus.Unknown, "Timeout", now);
        Assert.Throws<InvalidOperationException>(() => h.Retry(3)); Assert.Throws<InvalidOperationException>(() => h.Resolve(HandoffStatus.Failed, "NoSearchResults", now));
        h.Resolve(HandoffStatus.Succeeded, null, now, "10001", "https://fixture.atlassian.net/browse/TEST-1");
        Assert.Throws<InvalidOperationException>(() => h.Resolve(HandoffStatus.Unknown, "Late", now));
    }
    [Fact]
    public void DefiniteFailureRequiresExplicitRetryAndSuccessNeedsReference()
    {
        var h = new TaskHandoff(); var now = DateTimeOffset.UtcNow;
        Assert.Throws<InvalidOperationException>(() => h.Resolve(HandoffStatus.Succeeded, null, now));
        h.Claim(now, TimeSpan.FromSeconds(10)); Assert.Throws<InvalidOperationException>(() => h.Resolve(HandoffStatus.Succeeded, null, now));
        h.Resolve(HandoffStatus.Failed, "Rejected", now); h.Retry(2); h.Claim(now, TimeSpan.FromSeconds(10)); h.Resolve(HandoffStatus.Failed, "Rejected", now);
        Assert.Throws<InvalidOperationException>(() => h.Retry(2)); Assert.Equal(2, h.AttemptCount);
    }
}
