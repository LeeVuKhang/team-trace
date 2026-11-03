namespace TeamTrace.Infrastructure.Messaging.RabbitMq;

public sealed class RabbitMqOptions
{
    public const string SectionName = "RabbitMq";

    public int OperationTimeoutSeconds { get; init; } = 15;

    public string Exchange { get; init; } = "teamtrace.analysis";
    public string Queue { get; init; } = "teamtrace.analysis.requests";
    public string DeadLetterExchange { get; init; } = "teamtrace.analysis.dead";
    public string DeadLetterQueue { get; init; } = "teamtrace.analysis.quarantine";
    public string Host { get; init; } = "localhost";

    public int Port { get; init; } = 5672;

    public string Username { get; init; } = string.Empty;

    public string Password { get; init; } = string.Empty;
}

