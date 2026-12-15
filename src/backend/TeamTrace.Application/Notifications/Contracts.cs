namespace TeamTrace.Application.Notifications;

/// <summary>
/// One in-app notification, projected from workspace activity the user can already see in History.
/// Notifications are informational and never authorize an action.
/// </summary>
public sealed record NotificationItem(Guid Id, Guid WorkspaceId, string WorkspaceName, string Action, string? ActorName,
    Guid? MeetingId, string? MeetingTitle, Guid? OutcomeId, DateTimeOffset OccurredAt, bool Unread);

public sealed record NotificationFeed(int UnreadCount, IReadOnlyList<NotificationItem> Items);

public interface INotificationFeed
{
    Task<NotificationFeed> ReadAsync(Guid user, CancellationToken ct);
    Task MarkSeenAsync(Guid user, CancellationToken ct);
}
