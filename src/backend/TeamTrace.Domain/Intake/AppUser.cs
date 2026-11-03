namespace TeamTrace.Domain.Intake;

public sealed class AppUser
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string? DisplayName { get; init; }
    public string? EmailHint { get; init; }
    public DateTimeOffset? DisabledAt { get; set; }
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
}
