namespace TeamTrace.Domain.Intake;

public sealed class ExternalIdentity
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid UserId { get; init; }
    public string Provider { get; init; } = "";
    public string Issuer { get; init; } = "";
    public string Subject { get; init; } = "";
}
