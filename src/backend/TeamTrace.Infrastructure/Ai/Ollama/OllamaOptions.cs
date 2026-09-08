namespace TeamTrace.Infrastructure.Ai.Ollama;

public sealed class OllamaOptions
{
    public const string SectionName = "Ollama";

    public Uri BaseUrl { get; init; } = new("http://localhost:11434");

    public string Model { get; init; } = string.Empty;
}

