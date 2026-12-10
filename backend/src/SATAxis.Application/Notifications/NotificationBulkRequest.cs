namespace SATAxis.Application.Notifications;

public sealed record NotificationBulkRequest(
    Guid OperationId,
    string Action,
    IReadOnlyList<Guid>? Ids,
    NotificationSelectionRequest? Selection,
    IReadOnlyList<Guid>? ExcludedIds = null);
