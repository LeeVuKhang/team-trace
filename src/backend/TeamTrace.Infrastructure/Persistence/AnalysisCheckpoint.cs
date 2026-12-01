namespace TeamTrace.Infrastructure.Persistence;

internal sealed class AnalysisCheckpoint
{
    public Guid RunId { get; init; }
    public string Stage { get; init; } = "";
    public int Number { get; init; }
    public string InputHash { get; init; } = "";
    public string Output { get; init; } = "";
}
