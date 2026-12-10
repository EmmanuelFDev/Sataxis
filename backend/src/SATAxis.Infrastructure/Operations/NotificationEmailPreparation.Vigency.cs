using SATAxis.Application.Auth;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Notifications;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

internal static partial class NotificationEmailPreparation
{
    internal static async Task<bool> IsActionableAsync(SataxisDbContext db, string type, EmailDeliveryContext context,
        Notification delivery, CancellationToken ct)
    {
        if (!EmailNotificationTypes.IsActionable(type)) return true;
        var users = delivery.RecipientPersonId.HasValue
            ? await db.SysUsers.Where(x => x.PersonId == delivery.RecipientPersonId && x.IsActive).Select(x => x.Id).ToArrayAsync(ct)
            : await db.SysUsers.Where(x => x.Id == delivery.RecipientSysUserId && x.IsActive).Select(x => x.Id).ToArrayAsync(ct);
        if (type == EmailNotificationTypes.ApprovalRequested)
        {
            var workflow = await db.ApprovalWorkflows.AsNoTracking().SingleOrDefaultAsync(x => x.PublicId == context.WorkflowId, ct);
            if (workflow is null || !workflow.IsCurrent || workflow.Status != "Pending"
                || workflow.CurrentLevel != context.Level || workflow.ReportCycleId != context.CycleId) return false;
            foreach (var user in users)
                if (await new ApprovalWorkflowService(db).IsEligibleAsync(workflow, user, ct)) return true;
            return false;
        }
        if (type == EmailNotificationTypes.OperationReasonRequested)
        {
            var task = await db.AccessRemediationTasks.SingleOrDefaultAsync(x => x.PublicId == context.SourceId, ct);
            if (task is null || !AccessRemediationReasonPending.IsPending(task)) return false;
            foreach (var user in users)
            {
                var roles = await new NotificationAccessPolicy(db).RolesAsync(user, ct);
                if (NotificationAccessPolicy.HasTaskPermission(roles, AccessOperationPermissions.Execute)
                    && NotificationAccessPolicy.CanView(roles, "access-change-tasks")) return true;
            }
            return false;
        }
        var notice = new NotificationOccurrence
        {
            EventKey = context.EventKey, SourceId = context.SourceId, SourceType = context.SourceType,
            ResourceId = context.ResourceId, ResourceType = context.ResourceType, Kind = CatalogModelNotice.AttentionKind
        };
        foreach (var user in users)
            if ((await LogicalAccountRequirementNotice.ActionableKeysAsync(db, [notice], user, ct)).Length > 0) return true;
        return false;
    }
}
