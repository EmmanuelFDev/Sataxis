namespace SATAxis.Application.Notifications;

public sealed record NotificationBulkResultDto(Guid OperationId, string Action, int Selected, int Modified, int Omitted, int Pending, bool IsCompleted);
