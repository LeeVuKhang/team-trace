namespace TeamTrace.Application.Abstractions.Integrations;

public interface ITaskDestinationAdapter
{
    string Provider { get; }
    Task<TeamTrace.Application.Handoff.DestinationResult> CreateAsync(TeamTrace.Application.Handoff.HandoffClaim claim, CancellationToken ct);
    Task<TeamTrace.Application.Handoff.DestinationResult> ReconcileAsync(TeamTrace.Application.Handoff.HandoffClaim claim, string? candidateKey, CancellationToken ct);
}

