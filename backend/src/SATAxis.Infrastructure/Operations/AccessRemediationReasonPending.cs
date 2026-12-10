using System.Linq.Expressions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

internal static class AccessRemediationReasonPending
{
    internal static readonly Expression<Func<AccessRemediationTask, bool>> Candidates = task =>
        !task.IsDeleted && task.Status == AccessRemediationStatuses.Created && task.RequiresJustification
        && task.RequiredApprovalCount > 0 && task.Justification.Trim() == ""
        && task.OperationReasonContextJson != "";

    internal static bool IsPending(AccessRemediationTask task) =>
        IsMissingText(task) && OperationReasonContextStorage.Read(task.OperationReasonContextJson)?.DeferredApprovalLevels is { Count: > 0 };

    internal static bool IsPending(AccessRemediationTask task, OperationReasonContext? context) =>
        IsMissingText(task) && context?.DeferredApprovalLevels is { Count: > 0 };

    private static bool IsMissingText(AccessRemediationTask task) =>
        !task.IsDeleted && task.Status == AccessRemediationStatuses.Created && task.RequiresJustification
        && task.RequiredApprovalCount > 0 && string.IsNullOrWhiteSpace(task.Justification);

    internal const string NotificationKind = "AccessReasonPending";
    internal const string NotificationTitle = "Ingreso de motivo";

    internal static string EventKey(AccessRemediationTask task)
        => $"accessreason:{task.PublicId:D}:{task.NotificationCycleId:D}";
}
