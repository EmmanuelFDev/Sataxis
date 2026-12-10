using SATAxis.Application.Auth;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Infrastructure.Persistence;

internal static partial class NotificationPublicationPersistence
{
    private static async Task PublishPendingAccessReasonsAsync(SataxisDbContext db, NotificationPublisher publisher,
        bool eligibilityChanged, CancellationToken ct)
    {
        var changed = db.ChangeTracker.Entries<AccessRemediationTask>()
            .Where(entry => entry.State is EntityState.Added or EntityState.Modified)
            .ToDictionary(entry => entry.Entity.PublicId, entry => entry.Entity);
        if (eligibilityChanged)
        {
            var pending = await AccessRemediationDependencyQuery.ReadCommitted(db).AsNoTracking()
                .Where(AccessRemediationReasonPending.Candidates).ToListAsync(ct);
            foreach (var task in pending) changed.TryAdd(task.PublicId, task);
        }
        var tasks = changed.Values.Where(AccessRemediationReasonPending.IsPending).ToArray();
        if (tasks.Length == 0) return;

        var permissions = new NotificationAccessPolicy(db);
        var roles = new Dictionary<long, IReadOnlyList<SysRole>>();
        async Task<IReadOnlyList<SysRole>> RolesAsync(long id)
        {
            if (!roles.TryGetValue(id, out var value))
                roles[id] = value = await permissions.RolesAsync(id, ct);
            return value;
        }
        async Task<bool> CanRegisterAsync(long id)
        {
            var effective = await RolesAsync(id);
            return NotificationAccessPolicy.HasTaskPermission(effective, AccessOperationPermissions.Execute)
                && NotificationAccessPolicy.CanView(effective, "access-change-tasks");
        }

        Dictionary<long, string>? fallback = null;
        foreach (var task in tasks)
        {
            var requester = await AccessRemediationRequesterResolver.ForTaskAsync(db, task, ct);
            IReadOnlyDictionary<long, string> recipients;
            if (requester is long initiator && await CanRegisterAsync(initiator))
                recipients = new Dictionary<long, string> { [initiator] = "Solicitante del cambio de acceso" };
            else if (task.ResponsibleSysUserId is long responsible && await CanRegisterAsync(responsible))
                recipients = new Dictionary<long, string> { [responsible] = "Responsable de la remediación" };
            else
            {
                fallback ??= await FallbackRecipientsAsync(db, CanRegisterAsync, RolesAsync, ct);
                recipients = fallback;
            }

            var context = await NotificationContextQuery.ForAccessAsync(db, task, ct);
            await publisher.PublishAsync(new NotificationOccurrence
            {
                EventKey = AccessRemediationReasonPending.EventKey(task), Kind = AccessRemediationReasonPending.NotificationKind,
                OccurredAt = DateTimeOffset.UtcNow, Title = SATAxis.Application.Notifications.NotificationEventTitles.Reference("Motivo requerido: " + SATAxis.Application.Notifications.NotificationEventTitles.Text(context.Operation, 220), context.Resource),
                Summary = $"La tarea {task.TaskNumber} necesita un Motivo para iniciar su aprobación.",
                Severity = "Attention", SourceType = "Access", SourceId = task.PublicId,
                PermissionModule = "access-change-tasks", Reference = task.TaskNumber,
                ResourceType = nameof(AccessRemediationTask), ResourceId = task.PublicId,
            }, recipients.Keys, AccessRemediationReasonPending.NotificationTitle, ct, recipients);
        }
    }

    private static async Task<Dictionary<long, string>> FallbackRecipientsAsync(SataxisDbContext db,
        Func<long, Task<bool>> canRegister, Func<long, Task<IReadOnlyList<SysRole>>> roles,
        CancellationToken ct)
    {
        var candidates = db.SysUsers.AsNoTracking().Where(user => user.IsActive).Select(user => user.Id);
        var remediators = new Dictionary<long, string>();
        var administrators = new Dictionary<long, string>();
        foreach (var id in await candidates.ToArrayAsync(ct))
        {
            if (!await canRegister(id)) continue;
            if (NotificationAccessPolicy.HasTaskPermission(await roles(id), AccessOperationPermissions.ReceiveMissingReasonAlerts))
                remediators[id] = "Remediación de accesos";
            else administrators[id] = "Administración de accesos";
        }
        return remediators.Count > 0 ? remediators : administrators;
    }
}
