using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Notifications;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Hechos breves de catálogo publicados desde su aplicación, con y sin tarea.</summary>
internal static class CatalogModelNotice
{
    internal const string SourceType = "Catalog";
    internal const string Kind = "ProcessResult";
    internal const string StartedKind = "ProcessStarted";
    internal const string ControlKind = "ProcessControl";
    internal const string AttentionKind = "ProcessAttention";
    internal const string Prefix = "catalog:";
    internal static readonly string[] ResourceTypes = [nameof(OrganizationUnitType), nameof(CostCenter), nameof(BusinessProcess), nameof(Company),
        nameof(OrganizationUnit), nameof(Position), nameof(OrganizationUnitPosition), nameof(LaborRole), nameof(ActionGovernancePolicy),
        nameof(SysGroup), nameof(SysRole), nameof(Person), nameof(Account), nameof(SysUser), nameof(TechnicalRole), nameof(TechnicalPermission),
        nameof(BusinessApplication), nameof(TechnicalPlatform), nameof(TechnicalConnection), nameof(Connector),
        nameof(AgileTribe), nameof(AgileSquad), nameof(AgileChapter), nameof(AgileGuild), nameof(AgileRole),
        nameof(AgileStructureRoleConfiguration), nameof(PersonAgileRoleAssignment), nameof(AccessGovernancePolicy), nameof(SoDRule), nameof(AccessPolicyException),
        nameof(CertificationCampaign), nameof(SecurityMatrix), nameof(MatrixGroup), nameof(MatrixTemplate), nameof(ReportDefinition), nameof(ScheduledJob), nameof(AccessDeviation)];

    // La excepción de consulta básica queda limitada a productores y recursos explícitos.
    internal static bool IsCatalog(NotificationOccurrence notice) => LogicalAccountRequirementNotice.IsNotice(notice) || ConnectorProcessNotice.IsNotice(notice) || RegisteredRunNotice.IsNotice(notice) ||
        notice.SourceType == SourceType && (notice.Kind == Kind || notice.Kind == StartedKind || notice.Kind == ControlKind || notice.Kind == AttentionKind)
        && ResourceTypes.Contains(notice.ResourceType, StringComparer.Ordinal) && notice.ResourceId.HasValue
        && (notice.Kind == StartedKind ? notice.EventKey == $"{Prefix}{notice.SourceId:D}:started"
            : notice.Kind == ControlKind ? notice.EventKey.StartsWith($"{Prefix}{notice.SourceId:D}:control:", StringComparison.Ordinal)
            : notice.Kind == AttentionKind ? notice.EventKey.StartsWith($"{Prefix}{notice.SourceId:D}:attention:", StringComparison.Ordinal)
            : notice.EventKey == Key(notice.SourceId) || notice.EventKey.StartsWith($"{Prefix}{notice.SourceId:D}:result:", StringComparison.Ordinal));

    internal static bool IsBrief(string type) => type is nameof(OrganizationUnitType) or nameof(CostCenter) or nameof(BusinessProcess)
        or nameof(Company) or nameof(ActionGovernancePolicy) or nameof(SysGroup) or nameof(SysRole) or nameof(SysUser);

    internal static string Key(Guid operationId) => $"{Prefix}{operationId:D}:applied";

    internal static async Task PublishAppliedAsync(SataxisDbContext db, PublicEntity resource,
        IReadOnlyCollection<string> operations, CancellationToken ct, long? taskId = null, object? beforeValues = null,
        ModelChangeRequest? request = null, object? afterValues = null)
    {
        if (NotificationPublicationScope.IsSuppressed || operations.Count == 0) return;
        var (entityType, label, name, creationPending, _) = resource switch
        {
            OrganizationUnitType type => (nameof(OrganizationUnitType), "Tipo de Unidad Organizativa", type.Name, type.CreationPending, false),
            CostCenter center => (nameof(CostCenter), "Centro de Costo", center.Name, center.CreationPending, false),
            BusinessProcess process => (nameof(BusinessProcess), "Proceso de Negocio", process.Name, process.CreationPending, false),
            Company company => (nameof(Company), "Empresa", company.Name, company.CreationPending, true),
            ActionGovernancePolicy policy => (nameof(ActionGovernancePolicy), "Política de Cambio", policy.Name, false, true),
            SysGroup group => (nameof(SysGroup), "Grupo de acceso del Sistema", group.Name, group.CreationPending, false),
            SysRole role => (nameof(SysRole), "Rol de acceso del Sistema", role.Name, role.CreationPending, false),
            SysUser user => (nameof(SysUser), "Usuario del Sistema", user.Username, user.CreationPending, false),
            _ => throw new InvalidOperationException("La entidad no corresponde a un catálogo breve habilitado para notificaciones.")
        };
        if (creationPending || entityType == nameof(Company) && operations.Any(operation => operation != ExecutionOperationTypes.UpdateAttributes)) return;
        var task = taskId.HasValue
            ? await ExecutionQueueDependencyQuery.ReadCommittedForIds(db, [taskId.Value])
                .AsNoTracking().SingleAsync(ct) : null;
        if (task is not null && (task.EntityType != entityType || task.EntityId != resource.Id))
            throw new InvalidOperationException("La tarea no corresponde al catálogo cuyo cambio se está notificando.");
        if (request is not null && (taskId.HasValue || request.EntityType != entityType || request.EntityId != resource.Id))
            throw new InvalidOperationException("La solicitud no corresponde al cambio que se está notificando.");
        var requesterId = request?.RequestedBySysUserId ?? task?.RequestedBySysUserId ?? (task is null ? db.CurrentActorId : null);
        if (requesterId is null && task is null && db.CurrentAuditActor?.SysUserPublicId is { } actorId)
            requesterId = await db.SysUsers.Where(user => user.PublicId == actorId).Select(user => (long?)user.Id).SingleOrDefaultAsync(ct);
        var operationId = request?.PublicId ?? task?.PublicId ?? Guid.NewGuid();
        var recipients = requesterId.HasValue
            ? new Dictionary<long, string> { [requesterId.Value] = "Solicitante del cambio de " + label }
            : [];
        _ = operations.Count > 1 ? "actualizado" : operations.Single() switch
        {
            ExecutionOperationTypes.Create => "creado", ExecutionOperationTypes.Activate => "activado",
            ExecutionOperationTypes.Deactivate => "desactivado", ExecutionOperationTypes.Delete => "eliminado",
            ExecutionOperationTypes.UpdateAttributes => "actualizado",
            ExecutionOperationTypes.UpdateSystemRoles or ExecutionOperationTypes.UpdateSystemPermissions
                or ExecutionOperationTypes.UpdateSystemAssignments or ExecutionOperationTypes.UpdateSystemGroups => "actualizado",
            _ => throw new InvalidOperationException("La operación no corresponde a un cambio breve de catálogo.")
        };
        var title = SATAxis.Application.Notifications.NotificationEventTitles.ModelFact(entityType, label, name, operations);
        if (task is not null)
        {
            await FormalCatalogNotice.CaptureAsync(db, resource, operations, [], ct, task.Id,
                contextualRecipients: recipients, factTitle: title);
            return;
        }
        var actions = operations.Select(operation => ModelBusinessActionCatalog.Find(entityType, operation)?.OperationLabel
            ?? throw new InvalidOperationException("La operación no corresponde a un cambio breve de catálogo."));
        await new NotificationPublisher(db).PublishAsync(new NotificationOccurrence
        {
            ContextJson = await NotificationCatalogContext.CaptureAsync(db, resource, name, operations, requesterId,
                beforeValues, ct, request, afterValues),
            EventKey = Key(operationId), Kind = Kind, SourceType = SourceType, SourceId = operationId,
            ExecutionId = task?.PublicId, OccurredAt = DateTimeOffset.UtcNow, Title = title,
            Summary = $"{name}. Operaciones aplicadas: {string.Join(", ", actions)}. El cambio de catálogo terminó sin trabajos de acceso derivados.",
            Severity = "Success", ResourceType = entityType, ResourceId = resource.PublicId,
            PermissionModule = "access-change-tasks", Reference = name
        }, recipients.Keys, "Solicitante", ct, recipients);
        await db.SaveChangesAsync(ct);
    }

    internal static async Task<bool> OwnsAppliedTaskAsync(SataxisDbContext db, ExecutionQueueItem task, CancellationToken ct)
    {
        if (await CertificationExceptionBatchNotice.OwnsAsync(db, task, ct)) return true;
        if (await FormalCatalogNotice.OwnsTaskAsync(db, task, ct)) return true;
        if (!ResourceTypes.Contains(task.EntityType, StringComparer.Ordinal)) return false;
        var key = Key(task.PublicId);
        return db.NotificationOccurrences.Local.Any(notice => IsCatalog(notice) && notice.EventKey == key)
            || await db.NotificationOccurrences.AnyAsync(notice => notice.EventKey == key
                && notice.Kind == Kind && notice.SourceType == SourceType
                && ResourceTypes.Contains(notice.ResourceType), ct);
    }

    internal static NotificationEventSummaryDto Summary(NotificationOccurrence notice)
    {
        var label = NotificationResourceLinkQuery.CatalogTarget(notice.ResourceType)?.Label
            ?? (notice.ResourceType switch
            {
                nameof(CertificationCampaignRun) => "Ejecución de Certificación",
                nameof(CertificationCampaign) => "Campaña de Certificación",
                nameof(PersonAgileRoleAssignment) => "Asignación Agile",
                nameof(ReportRun) => "Ejecución de reporte",
                nameof(Company) => "Empresa",
                nameof(OrganizationUnitPosition) => "Unidad–Posición",
                nameof(SecurityMatrix) => "Matriz de Seguridad",
                nameof(MatrixGroup) => "Grupo de Matrices",
                nameof(MatrixTemplate) => "Plantilla de Matriz",
                nameof(SoDRule) => "Regla de segregación de funciones",
                nameof(AccessPolicyException) => "Excepción de Acceso",
                _ => "Operación"
            });
        return new(notice.Title, notice.Reference, [new("Tipo de recurso", label)], null);
    }
}
