using SATAxis.Application.Notifications;

namespace SATAxis.Infrastructure.Operations;

internal sealed record NotificationProcessPresentation(string Summary, string? Details,
    NotificationEventStateDto State, string? CorrectedTitle, IReadOnlyList<NotificationAccessResolutionDto> Resolutions);
