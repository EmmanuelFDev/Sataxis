namespace SATAxis.Application.Notifications;

public sealed record OperationNotificationDto(Guid TaskId, string Outcome, bool ModelApplied, UserNotificationDto Notification);
