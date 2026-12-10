namespace SATAxis.Application.Notifications;

public sealed record NotificationPageDto(IReadOnlyList<UserNotificationDto> Items, int Total, int Page, int PageSize, string? NextCursor);
