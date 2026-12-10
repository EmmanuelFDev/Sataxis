using SATAxis.Application.Notifications;

namespace SATAxis.Application.Operations;

public sealed record AuditChangePresentation(IReadOnlyList<NotificationChangeDto> Changes, string ChangePresentation);
