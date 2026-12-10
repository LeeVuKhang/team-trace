using TeamTrace.Domain.Handoff;

namespace TeamTrace.Application.Handoff;

public sealed class HandoffException(int status, string code) : Exception(code)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
}
public sealed record ConnectionView(Guid Id, string Provider, string BaseUrl, string ProjectId, string IssueTypeId, bool Enabled, int Version);
public sealed record TargetView(string Reference, string BaseUrl, string ProjectId, string IssueTypeId, bool AllowUnassigned);
public sealed record CreateConnection(string TargetReference);
public sealed record UpdateConnection(int ExpectedVersion, bool Enabled);
public sealed record RequestHandoff(Guid ConnectionId, int ExpectedOutcomeVersion, Guid OutcomeRevisionId, string IdempotencyKey, string? ExpectedPayloadHash = null);
public sealed record RetryHandoff(int ExpectedVersion, string Reason);
public sealed record ReconcileHandoff(int ExpectedVersion, string? CandidateKey);
public sealed record HandoffPayload(string Title, string Body, DateOnly? DueDate, string? AssigneeId, string ProjectId, string IssueTypeId, Guid RevisionId, Guid OwnerMemberId);
public sealed record HandoffPreview(HandoffPayload Snapshot, string PayloadHash, string BaseUrl, bool UsesJiraDefaultAssignee = false);
public sealed record HandoffView(Guid Id, Guid ConnectionId, Guid OutcomeRevisionId, string Status, int Version, int AttemptCount,
    HandoffPayload Snapshot, string BaseUrl, DateTimeOffset RequestedAt, DateTimeOffset? CheckedAt, DateTimeOffset? CompletedAt,
    string? ErrorCode, string? ExternalId, string? ExternalUrl);
public sealed record HandoffPage<T>(IReadOnlyList<T> Items, string? NextCursor);
public sealed record HandoffEnvelope(Guid MessageId, string Type, int SchemaVersion, Guid WorkspaceId, Guid HandoffId);
public sealed record HandoffDispatch(HandoffEnvelope Envelope, Guid Token);
public sealed record HandoffClaim(Guid Id, Guid Token, Guid WorkspaceId, IntegrationConnection Connection, HandoffPayload Payload, int Version = 0);
// Failed means definitely not created. Transport errors and invalid/missing responses are Unknown.
public sealed record DestinationResult(HandoffStatus Status, string? ErrorCode = null, string? ExternalId = null, string? ExternalUrl = null);
public interface IHandoffTargets
{
    IReadOnlyList<TargetView> List(Guid workspace);
    IntegrationConnection Create(Guid workspace, Guid user, string reference, DateTimeOffset now);
    HandoffPayload Snapshot(IntegrationConnection connection, Guid member, string title, string body, DateOnly? due, Guid revision);
}
public interface IHandoffStore
{
    Task<IReadOnlyList<TargetView>> TargetsAsync(Guid user, Guid workspace, CancellationToken ct);
    Task<HandoffPage<ConnectionView>> ConnectionsAsync(Guid user, Guid workspace, string? cursor, CancellationToken ct, string? provider = null, bool enabledOnly = false);
    Task<ConnectionView> CreateConnectionAsync(Guid user, Guid workspace, CreateConnection request, CancellationToken ct);
    Task<ConnectionView> UpdateConnectionAsync(Guid user, Guid workspace, Guid id, UpdateConnection request, CancellationToken ct);
    Task<HandoffView> RequestAsync(Guid user, Guid workspace, Guid meeting, Guid outcome, RequestHandoff request, CancellationToken ct);
    Task<HandoffPreview> PreviewAsync(Guid user, Guid workspace, Guid meeting, Guid outcome, RequestHandoff request, CancellationToken ct);
    Task<HandoffPage<HandoffView>> ListAsync(Guid user, Guid workspace, Guid meeting, Guid outcome, string? cursor, CancellationToken ct, Guid? connectionId = null);
    Task<HandoffView> GetAsync(Guid user, Guid workspace, Guid meeting, Guid outcome, Guid id, CancellationToken ct);
    Task<HandoffView> RetryAsync(Guid user, Guid workspace, Guid meeting, Guid outcome, Guid id, RetryHandoff request, CancellationToken ct);
    Task<HandoffClaim> ReconcileAsync(Guid user, Guid workspace, Guid meeting, Guid outcome, Guid id, int expectedVersion, CancellationToken ct);
    Task FinishReconcileAsync(HandoffClaim claim, DestinationResult result, Guid actor, CancellationToken ct);
    Task<HandoffDispatch?> DispatchAsync(CancellationToken ct);
    Task DispatchedAsync(HandoffDispatch dispatch, bool success, CancellationToken ct);
    Task<HandoffClaim?> ClaimAsync(HandoffEnvelope envelope, CancellationToken ct);
    Task<bool> RenewAsync(HandoffClaim claim, CancellationToken ct);
    Task CompleteAsync(HandoffClaim claim, DestinationResult result, CancellationToken ct);
    Task RecoverAsync(CancellationToken ct);
}
public interface IHandoffBroker
{
    Task PublishAsync(HandoffEnvelope envelope, CancellationToken ct);
    Task<TeamTrace.Application.Analysis.BrokerDelivery?> ReceiveAsync(CancellationToken ct);
    Task SettleAsync(ulong tag, bool quarantine, CancellationToken ct);
}
