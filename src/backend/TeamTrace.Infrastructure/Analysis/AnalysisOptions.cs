namespace TeamTrace.Infrastructure.Analysis;

public sealed class AnalysisOptions
{
    public string Provider { get; set; } = "ollama";
    public int MaxAttempts { get; set; } = 3;
    public int RetrySeconds { get; set; } = 10;
    public int LeaseSeconds { get; set; } = 120;
    public int HeartbeatSeconds { get; set; } = 20;
    public int PollMilliseconds { get; set; } = 1000;
    public int TimeoutSeconds { get; set; } = 90;
    public int MaxInputBytes { get; set; } = 16000;
    public int MaxResponseBytes { get; set; } = 8000;
    public int MaxOutputTokens { get; set; } = 2048;
    public int MapParallelism { get; set; } = 1;
    public bool? Think { get; set; }
    public bool EnableLongTranscripts { get; set; } = true;
    public int ContextWindow { get; set; } = 12288;
}
