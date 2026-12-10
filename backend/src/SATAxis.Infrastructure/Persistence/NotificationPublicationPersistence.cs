using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Infrastructure.Persistence;

internal static partial class NotificationPublicationPersistence
{
    internal static async Task PrepareAsync(SataxisDbContext db, CancellationToken ct)
    {
        NotificationFollowUpPersistence.PrepareCycles(db);
        if (NotificationPublicationScope.IsSuppressed) return;
        var publisher = new NotificationPublisher(db);
        var workflows = db.ChangeTracker.Entries<ApprovalWorkflow>()
            .Where(x => x.State is EntityState.Added or EntityState.Modified).Select(x => x.Entity).ToArray();
        foreach (var workflow in workflows)
            await PublishWorkflowAsync(db, publisher, workflow, ct);

        // Los avisos accionables se distribuyen a nuevos destinatarios cuando cambia su elegibilidad.
        var eligibilityChanged = db.ChangeTracker.Entries().Any(x =>
            (x.State is EntityState.Added or EntityState.Modified or EntityState.Deleted
                && x.Entity is SysUserGroup or SysUserRole or SysGroupRole or SysGroup or SysRole or SysUser)
            || (x.State == EntityState.Modified && x.Entity is Person && x.Property(nameof(Person.EmploymentStatus)).IsModified));
        if (eligibilityChanged)
        {
            var pending = await db.ApprovalWorkflows.Where(x => x.IsCurrent && x.Status == "Pending").ToListAsync(ct);
            foreach (var workflow in pending)
                await PublishWorkflowAsync(db, publisher, workflow, ct);
        }
        await PublishPendingAccessReasonsAsync(db, publisher, eligibilityChanged, ct);
        await RegisteredRunNotice.PrepareReportResultsAsync(db, ct);
        await RegisteredRunNotice.FinishCertificationsAsync(db, ct);
        await IndependentProcessNotice.RefreshCertificationsAsync(db, ct);
        await IndependentProcessNotice.RefreshReportsAsync(db, ct);
        await PublishProcessResultsAsync(db, publisher, ct);
        await PublishGovernedResultsAsync(db, publisher, ct);
        await NotificationFollowUpPersistence.PrepareAsync(db, ct);
        await NotificationEmailPreparation.PrepareApprovalChangesAsync(db, ct);
        await NotificationEmailPreparation.ReconcileTransportAsync(db, ct);
    }

    private static async Task PublishWorkflowAsync(SataxisDbContext db, NotificationPublisher publisher, ApprovalWorkflow workflow, CancellationToken ct)
    {
        if (workflow.Resolution?.BlockReason is not null) return;
        if (!workflow.IsCurrent || workflow.Status is not ("Pending" or "Approved" or "Rejected")) return;
        var context = await NotificationContextQuery.ForOccurrenceAsync(db, new NotificationOccurrence
        {
            SourceType = workflow.SourceType, SourceId = workflow.SourceId, Reference = workflow.Title
        }, ct);
        if (workflow.Status != "Pending")
        {
            if (workflow.Status is not ("Approved" or "Rejected")) return;
            await publisher.PublishAsync(new NotificationOccurrence
            {
                EventKey = $"approval:{workflow.PublicId:D}:{workflow.Status}", Kind = "ApprovalResolved",
                OccurredAt = workflow.ResolvedAt ?? DateTimeOffset.UtcNow,
                Title = SATAxis.Application.Notifications.NotificationEventTitles.Approval(context?.Operation ?? "Realizar cambio", context?.Resource ?? workflow.Title, workflow.Status == "Approved"),
                Summary = context is null
                    ? workflow.Status == "Approved" ? "Se completaron todos los niveles de aprobación. El resultado de la ejecución se informará por separado." : "La solicitud fue rechazada. Podés consultar el motivo y su historial."
                    : NotificationContextQuery.Summary(context, workflow.Status == "Approved" ? "Se completaron todos los niveles de aprobación. El resultado de la ejecución se informará por separado." : "La solicitud fue rechazada. Podés consultar el motivo y su historial."),
                Severity = workflow.Status == "Approved" ? "Success" : "Warning", SourceType = workflow.SourceType,
                SourceId = workflow.SourceId, PermissionModule = "access-change-tasks", Reference = workflow.Title,
                ApprovalWorkflowId = workflow.PublicId
                , ResourceType = workflow.ResourceType, ResourceId = workflow.ResourceId
            }, workflow.RequesterSysUserId.HasValue ? [workflow.RequesterSysUserId.Value] : [], "Solicitante", ct);
            return;
        }
        if (workflow.CurrentLevel < 1 || workflow.CurrentLevel > workflow.Levels.Count) return;
        var level = workflow.Levels[workflow.CurrentLevel - 1];
        var obligations = workflow.Resolution?.Obligations.Where(x => x.Level == workflow.CurrentLevel).ToArray();
        var userIds = obligations is null ? new[] { level.UserId }.OfType<Guid>().ToArray()
            : obligations.Select(x => x.UserId).OfType<Guid>().Distinct().ToArray();
        var groupIds = obligations is null ? new[] { level.GroupId }.OfType<Guid>().ToArray()
            : obligations.Select(x => x.GroupId).OfType<Guid>().Distinct().ToArray();
        var candidates = await db.SysUsers.Where(x => userIds.Contains(x.PublicId)).Select(x => x.Id).ToListAsync(ct);
        var memberships = await (from member in db.SysUserGroups
                                 join accessGroup in db.SysGroups on member.SysGroupId equals accessGroup.Id
                                 where groupIds.Contains(accessGroup.PublicId)
                                 select member.SysUserId).ToListAsync(ct);
        candidates.AddRange(memberships);
        var internalGroupIds = await db.SysGroups.Where(x => groupIds.Contains(x.PublicId)).Select(x => x.Id).ToArrayAsync(ct);
        candidates.AddRange(db.SysUserGroups.Local.Where(x => internalGroupIds.Contains(x.SysGroupId) && !x.IsDeleted).Select(x => x.SysUserId));
        var eligible = new List<long>();
        foreach (var candidate in candidates.Distinct())
            if (await new ApprovalWorkflowService(db).IsEligibleAsync(workflow, candidate, ct)) eligible.Add(candidate);
        var description = level.Approvers is { Count: > 1 }
            ? level.DecisionMode == ApprovalDecisionModes.Any ? "Aprueba uno de los designados" : "Aprueban todos los designados"
            : level.Label;
        await publisher.PublishAsync(new NotificationOccurrence
        {
            EventKey = $"approval:{workflow.PublicId:D}:level:{workflow.CurrentLevel}", Kind = "ApprovalPending",
            OccurredAt = DateTimeOffset.UtcNow, Title = SATAxis.Application.Notifications.NotificationEventTitles.Approval(context?.Operation ?? "Realizar cambio", context?.Resource ?? workflow.Title, level: workflow.CurrentLevel),
            Summary = context is null ? $"{workflow.Title}. Nivel {workflow.CurrentLevel}: {description}."
                : NotificationContextQuery.Summary(context, $"Pendiente de aprobación. Nivel {workflow.CurrentLevel}: {description}."), Severity = "Attention",
            SourceType = workflow.SourceType, SourceId = workflow.SourceId, Reference = workflow.Title,
            PermissionModule = "access-change-tasks", ApprovalWorkflowId = workflow.PublicId, ApprovalLevel = workflow.CurrentLevel
            , ResourceType = workflow.ResourceType, ResourceId = workflow.ResourceId
        }, eligible, "Aprobador del nivel activo", ct);
    }
}
