namespace SATAxis.Application.Notifications;

public sealed record ApproverSelectionRequest(IReadOnlyList<Guid> Ids, Guid? ScheduledJobId = null);
