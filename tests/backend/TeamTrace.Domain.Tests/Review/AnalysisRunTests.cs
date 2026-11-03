using TeamTrace.Domain.Analysis;

namespace TeamTrace.Domain.Tests.Review;

public sealed class AnalysisRunTests
{
    [Fact]
    public void LeaseFencesOldWorkerAndTerminalRunCannotBeClaimedAgain()
    {
        var run = new AnalysisRun(); var now = DateTimeOffset.UtcNow;
        var first = run.Claim(now, TimeSpan.FromSeconds(10));
        Assert.Throws<InvalidOperationException>(() => run.Claim(now, TimeSpan.FromSeconds(10)));
        run.Renew(first, now.AddSeconds(5), TimeSpan.FromSeconds(10));
        Assert.True(run.Owns(first, now.AddSeconds(11)));
        run.Recover(now.AddSeconds(16), true, TimeSpan.Zero);
        var second = run.Claim(now.AddSeconds(16), TimeSpan.FromSeconds(10));
        Assert.Throws<InvalidOperationException>(() => run.Complete(first, now.AddSeconds(17), 0, 1, 0));
        run.Complete(second, now.AddSeconds(17), 0, 0, 0);
        Assert.Equal(AnalysisStatus.Succeeded, run.Status); Assert.Equal(0, run.TaskCount);
        Assert.False(run.CanClaim(now.AddDays(1)));
    }
}
