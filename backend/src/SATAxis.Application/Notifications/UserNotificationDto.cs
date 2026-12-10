namespace SATAxis.Application.Notifications;

public sealed record UserNotificationDto(
    Guid Id, string Kind, string Title, string Summary, string Severity,
    DateTimeOffset OccurredAt, DateTimeOffset ReceivedAt, bool IsRead, DateTimeOffset? ReadAt,
    bool IsArchived, string Reference, string SourceType, Guid SourceId,
    string ResourceType, Guid? ResourceId, string RowVersion,
    bool ResourceDeleted = false, bool CanApprove = false, bool CanReject = false, bool RequiresAction = false,
    Guid? ApprovalWorkflowId = null, int? ApprovalLevel = null, string ReceiptReason = "")
{
    public NotificationEventSummaryDto? Event { get; init; }
    public NotificationEventStateDto? State { get; init; }
    public string EventDateLabel { get; init; } = "Fecha del evento";
    public string? ProcessSummary { get; init; }
    public IReadOnlyList<string> SummaryEmphasis { get; init; } = [];
}
