namespace SATAxis.Application.Notifications;

public sealed record NotificationEventStateDto(
    string Code, string Label, string Severity, string Description,
    DateTimeOffset? DecidedAt = null, string? DecidedBy = null,
    DateTimeOffset? ChangedAt = null, Guid? ResolutionEventId = null);
