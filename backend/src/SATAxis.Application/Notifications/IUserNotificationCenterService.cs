namespace SATAxis.Application.Notifications;

public interface IUserNotificationCenterService
{
    Task<bool> CanUseCenterAsync(CancellationToken ct);
    Task<bool> CanConsultAccessChangesAsync(CancellationToken ct);
    Task<NotificationPageDto> ListAsync(NotificationListRequest request, bool incremental, CancellationToken ct);
    Task<NotificationSummaryDto> SummaryAsync(CancellationToken ct);
    Task<IReadOnlyList<OperationNotificationDto>> OperationResultsAsync(OperationNotificationRequest request, CancellationToken ct);
    Task<NotificationDetailDto?> DetailAsync(Guid id, CancellationToken ct);
    Task<Guid?> ResolveOccurrenceAsync(Guid occurrenceId, CancellationToken ct);
    Task<UserNotificationDto?> SetStateAsync(Guid id, bool value, bool archive, CancellationToken ct);
    Task<NotificationBulkResultDto> ApplyBulkAsync(NotificationBulkRequest request, CancellationToken ct);
    Task<NotificationBulkResultDto?> GetBulkAsync(Guid operationId, CancellationToken ct);
    Task<NotificationSettingsDto> GetSettingsAsync(CancellationToken ct);
    Task<NotificationSettingsDto> SaveSettingsAsync(PutNotificationSettingsRequest settings, CancellationToken ct);
    Task<ApproverSearchPageDto> SearchApproversAsync(string? search, string type, int page, int pageSize, CancellationToken ct);
    Task<IReadOnlyList<ApproverSearchItemDto>> ApproverSelectionAsync(ApproverSelectionRequest request, CancellationToken ct);
}
