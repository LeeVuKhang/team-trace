namespace TeamTrace.Domain.Handoff;

public enum HandoffStatus { Pending, Sending, Succeeded, Failed, Unknown }

public sealed class IntegrationConnection
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid WorkspaceId { get; init; }
    public string Provider { get; init; } = "jira-cloud";
    public string TargetReference { get; init; } = "";
    public string BaseUrl { get; init; } = "";
    public string ProjectId { get; init; } = "";
    public string IssueTypeId { get; init; } = "";
    public Guid? JiraCloudId { get; init; }
    public string? JiraOAuthGrant { get; set; }
    public bool Enabled { get; set; } = true;
    public int Version { get; set; } = 1;
    public Guid CreatedByUserId { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
}

public sealed class TaskHandoff
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid WorkspaceId { get; init; }
    public Guid MeetingId { get; init; }
    public Guid OutcomeId { get; init; }
    public Guid OutcomeRevisionId { get; init; }
    public Guid ConnectionId { get; init; }
    public Guid RequestedByUserId { get; init; }
    public string IdempotencyKey { get; init; } = "";
    public string Payload { get; init; } = "";
    public HandoffStatus Status { get; private set; }
    public int AttemptCount { get; private set; }
    public Guid? LeaseToken { get; private set; }
    public DateTimeOffset? LeaseUntil { get; private set; }
    public DateTimeOffset RequestedAt { get; init; }
    public DateTimeOffset? CheckedAt { get; private set; }
    public DateTimeOffset? CompletedAt { get; private set; }
    public string? ExternalId { get; private set; }
    public string? ExternalUrl { get; private set; }
    public string? ErrorCode { get; private set; }
    public int Version { get; private set; } = 1;
    public bool Owns(Guid token, DateTimeOffset now) => Status == HandoffStatus.Sending && LeaseToken == token && LeaseUntil > now;
    public Guid Claim(DateTimeOffset now, TimeSpan lease)
    {
        if (Status != HandoffStatus.Pending) throw new InvalidOperationException("HandoffNotPending");
        Status = HandoffStatus.Sending; AttemptCount++; CheckedAt = now;
        LeaseToken = Guid.NewGuid(); LeaseUntil = now + lease; Version++; return LeaseToken.Value;
    }
    public void Renew(DateTimeOffset now, TimeSpan lease) { LeaseUntil = now + lease; Version++; }
    public void Resolve(HandoffStatus status, string? code, DateTimeOffset now, string? id = null, string? url = null)
    {
        if (Status is HandoffStatus.Succeeded or HandoffStatus.Failed || Status == HandoffStatus.Pending && status != HandoffStatus.Failed || Status == HandoffStatus.Unknown && status == HandoffStatus.Failed) throw new InvalidOperationException("InvalidHandoffTransition");
        if (status is not (HandoffStatus.Succeeded or HandoffStatus.Failed or HandoffStatus.Unknown)) throw new InvalidOperationException("InvalidResult");
        if (status == HandoffStatus.Succeeded && (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(url))) throw new InvalidOperationException("ExternalReferenceRequired");
        Status = status; ErrorCode = code; ExternalId = id; ExternalUrl = url;
        CompletedAt = status == HandoffStatus.Succeeded ? now : null; LeaseToken = null; LeaseUntil = null; Version++;
    }
    public void Retry(int maximumAttempts)
    {
        if (Status != HandoffStatus.Failed || AttemptCount >= maximumAttempts) throw new InvalidOperationException("HandoffNotRetryable");
        Status = HandoffStatus.Pending; ErrorCode = null; Version++;
    }
}
