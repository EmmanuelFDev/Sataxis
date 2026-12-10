namespace SATAxis.Application.Notifications;

public sealed record NotificationSummaryDto(
    int TotalCount,
    int InboxCount,
    int ArchivedCount,
    int UnreadCount,
    int ActionRequiredCount,
    IReadOnlyList<UserNotificationDto> Recent,
    DateTimeOffset ServerTime);
