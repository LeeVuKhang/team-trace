namespace TeamTrace.Domain.Analysis;

public enum AnalysisStatus { Queued, Running, Succeeded, Failed }
public sealed class AnalysisRun
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid WorkspaceId { get; init; }
    public Guid MeetingId { get; init; }
    public Guid TranscriptRevisionId { get; init; }
    public Guid RequestedByUserId { get; init; }
    public string RequestKey { get; init; } = "";
    public int ExpectedMeetingVersion { get; init; }
    public string ModelConfiguration { get; init; } = "";
    public AnalysisStatus Status { get; private set; }
    public DateTimeOffset RequestedAt { get; init; }
    public DateTimeOffset? CompletedAt { get; private set; }
    public DateTimeOffset NextAttemptAt { get; private set; }
    public DateTimeOffset? LeaseUntil { get; private set; }
    public Guid? LeaseToken { get; private set; }
    public int? TotalChunks { get; private set; }
    public int AttemptCount { get; private set; }
    public int Version { get; private set; } = 1;
    public int? SummaryCount { get; private set; }
    public int? TaskCount { get; private set; }
    public int? DecisionCount { get; private set; }
    public string? ErrorCode { get; private set; }
    public bool CanClaim(DateTimeOffset now) => Status == AnalysisStatus.Queued && NextAttemptAt <= now;
    public Guid Claim(DateTimeOffset now, TimeSpan lease)
    {
        if (!CanClaim(now)) throw new InvalidOperationException("Run cannot be claimed.");
        Status = AnalysisStatus.Running; AttemptCount++; Version++;
        LeaseToken = Guid.NewGuid(); LeaseUntil = now + lease;
        return LeaseToken.Value;
    }
    public bool Owns(Guid token, DateTimeOffset now) => Status == AnalysisStatus.Running && LeaseToken == token && LeaseUntil > now;
    public void PlanChunks(Guid token, DateTimeOffset now, int total)
    {
        EnsureOwner(token, now);
        if (total <= 0 || (TotalChunks.HasValue && TotalChunks != total))
            throw new InvalidOperationException("Chunk plan has changed.");
        if (TotalChunks == total) return;
        TotalChunks = total;
        Version++;
    }

    public void Renew(Guid token, DateTimeOffset now, TimeSpan lease)
    {
        EnsureOwner(token, now); LeaseUntil = now + lease; Version++;
    }
    public void Complete(Guid token, DateTimeOffset now, int summaries, int tasks, int decisions)
    {
        EnsureOwner(token, now);
        Status = AnalysisStatus.Succeeded; SummaryCount = summaries; TaskCount = tasks; DecisionCount = decisions;
        CompletedAt = now; ErrorCode = null; Release();
    }
    public void Fail(Guid token, DateTimeOffset now, string code, bool retry, TimeSpan delay)
    {
        EnsureOwner(token, now); TransitionFailure(now, code, retry, delay);
    }
    public void Recover(DateTimeOffset now, bool retry, TimeSpan delay)
    {
        if (Status != AnalysisStatus.Running || LeaseUntil > now) throw new InvalidOperationException("Lease has not expired.");
        TransitionFailure(now, "WorkerInterrupted", retry, delay);
    }
    private void TransitionFailure(DateTimeOffset now, string code, bool retry, TimeSpan delay)
    {
        Status = retry ? AnalysisStatus.Queued : AnalysisStatus.Failed;
        ErrorCode = code; NextAttemptAt = now + delay; CompletedAt = retry ? null : now; Release();
    }
    private void Release() { LeaseToken = null; LeaseUntil = null; Version++; }
    private void EnsureOwner(Guid token, DateTimeOffset now)
    {
        if (!Owns(token, now)) throw new InvalidOperationException("Run lease lost.");
    }
}
