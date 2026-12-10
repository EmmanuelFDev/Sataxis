using SATAxis.Application.Operations;

namespace SATAxis.Application.Notifications;

public sealed record NotificationDetailDto(UserNotificationDto Notification, string? CurrentStatus, IReadOnlyList<ApprovalStepDto> ApprovalSteps,
    NotificationContextDto? Context = null, string BusinessReference = "",
    IReadOnlyList<NotificationResourceLinkDto>? Resources = null)
{
    public ApprovalFlowDto? ApprovalFlow { get; init; }
    public bool CanOpenOrigin { get; init; } = true;
    public string? AccessReasonTaskRowVersion { get; init; }
    public IReadOnlyList<RelatedNotificationDto> RelatedNotifications { get; init; } = [];
    public IReadOnlyList<NotificationMetricGroupDto> ResultMetrics { get; init; } = [];
    public IReadOnlyList<NotificationAccessResolutionDto> ResultResolutions { get; init; } = [];
    public string? ProcessDetails { get; init; }
}

public sealed record RelatedNotificationDto(Guid Id, string Title, string Kind, DateTimeOffset OccurredAt);
