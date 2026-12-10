using SATAxis.Application.Auth;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Notifications;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Resuelve referencias de consulta; nunca elige la última ejecución ni concede permisos por la entrega.</summary>
internal sealed partial class NotificationResourceLinkQuery(SataxisDbContext db, IReadOnlyCollection<SysRole> roles, long userId)
{
    private readonly List<NotificationResourceLinkDto> links = [];

    internal async Task<IReadOnlyList<NotificationResourceLinkDto>> ReadRequestAsync(
        ModelChangeRequest request, ModelChangeSnapshot snapshot, CancellationToken ct)
    {
        await AddCatalogAsync(request.EntityType, request.EntityId, ct);
        await AddModelResourcesAsync(request.EntityType, request.PayloadJson, snapshot.BeforeJson, snapshot.AfterJson, ct);
        return links.ToArray();
    }

    internal async Task<IReadOnlyList<NotificationResourceLinkDto>> ReadModelAsync(ExecutionQueueItem item, CancellationToken ct)
    {
        await AddCatalogAsync(item.EntityType, item.EntityId, ct);
        await AddModelResourcesAsync(item, ct);
        return links.ToArray();
    }

    internal async Task<IReadOnlyList<NotificationResourceLinkDto>> ReadAsync(NotificationOccurrence source, CancellationToken ct)
    {
        if ((source.SourceType == CatalogModelNotice.SourceType || LogicalAccountRequirementNotice.IsNotice(source))
            && source.ResourceId is { } resourceId && CatalogTarget(source.ResourceType) is { } target
            && NotificationAccessPolicy.CanView(roles, target.Module))
            Add(await NotificationResourceState.FindPublicAsync(db, source.ResourceType, resourceId, ct),
                target.Kind, target.Module, target.Label + (source.Reference.Length > 0 ? ": " + source.Reference : ""));
        if (source.SourceType == CatalogModelNotice.SourceType)
            foreach (var account in await FormalCatalogNotice.AccountsAsync(db, source, ct))
            {
                Add(await db.Accounts.AsNoTracking().SingleOrDefaultAsync(x => x.PublicId == account.Id, ct), "account", "accounts", "Cuenta: " + account.Name);
                foreach (var destination in account.Destinations)
                {
                    Add(await db.BusinessApplications.AsNoTracking().SingleOrDefaultAsync(x => x.PublicId == destination.ApplicationId, ct),
                        "application", "business-applications", "Aplicación: " + destination.Application);
                    Add(await db.Connectors.AsNoTracking().SingleOrDefaultAsync(x => x.PublicId == destination.ConnectorId, ct),
                        "connector", "connectors", "Conector: " + destination.Connector);
                }
            }
        if (source.ResourceType == nameof(Connector) && source.ResourceId.HasValue)
            Add(await db.Connectors.AsNoTracking().SingleOrDefaultAsync(x => x.PublicId == source.ResourceId, ct), "connector", "connectors", "Conector");
        if (source.SourceType == "Access")
        {
            var task = await db.AccessRemediationTasks.AsNoTracking().SingleOrDefaultAsync(x => x.PublicId == source.SourceId, ct);
            if (task is not null)
            {
                await AddCatalogAsync(nameof(Person), task.PersonId, ct);
                await AddCatalogAsync(nameof(Account), task.AccountId, ct);
                await AddCatalogAsync(nameof(TechnicalRole), task.TechnicalRoleId, ct);
                await AddCatalogAsync(nameof(TechnicalPermission), task.TechnicalPermissionId, ct);
                if (task.CertificationItemId.HasValue)
                {
                    var runId = await (from item in db.CertificationItems.AsNoTracking()
                                       join run in db.CertificationCampaignRuns.AsNoTracking() on item.CertificationCampaignRunId equals run.Id
                                       where item.Id == task.CertificationItemId
                                       select (Guid?)run.PublicId).SingleOrDefaultAsync(ct);
                    await AddCertificationRunAsync(runId, ct);
                }
                else await AddCatalogAsync(nameof(CertificationCampaign), task.CertificationCampaignId, ct);
            }
        }
        else if (source.SourceType == ModelChangeApprovalGate.RequestSource)
        {
            var request = await db.ModelChangeRequests.AsNoTracking().Include(x => x.Snapshot)
                .SingleOrDefaultAsync(x => x.PublicId == source.SourceId, ct);
            if (request is not null)
            {
                await AddCatalogAsync(request.EntityType, request.EntityId, ct);
                await AddModelResourcesAsync(request.EntityType, request.PayloadJson,
                    request.Snapshot.BeforeJson, request.Snapshot.AfterJson, ct);
            }
        }
        else if (source.SourceType is "Model" or "Execution")
        {
            var item = await db.ExecutionQueueItems.AsNoTracking().SingleOrDefaultAsync(x => x.PublicId == source.SourceId, ct);
            if (item is not null)
            {
                await AddCatalogAsync(item.EntityType, item.EntityId, ct);
                await AddExecutionResourcesAsync(item, source, ct);
                await AddModelResourcesAsync(item, ct);
            }
        }
        else if (RegisteredRunNotice.IsNotice(source))
        {
            if (source.ResourceType == nameof(CertificationCampaignRun))
            {
                await AddCertificationRunAsync(source.ResourceId, ct);
                if (source.EventKey.Contains(":annotation:", StringComparison.Ordinal)
                    && links.Any(x => x.Kind == "certificationRun" && x.Id == source.ResourceId))
                {
                    var item = await (from entry in db.CertificationItems.AsNoTracking()
                                      join run in db.CertificationCampaignRuns.AsNoTracking() on entry.CertificationCampaignRunId equals run.Id
                                      where entry.PublicId == source.SourceId && run.PublicId == source.ResourceId
                                      select entry).SingleOrDefaultAsync(ct);
                    Add(item, "certificationItem", "certification-campaigns", "Ítem " + item?.SequenceNumber, source.ResourceId);
                }
            }
            else if (NotificationAccessPolicy.CanView(roles, "report-executions"))
                await AddReportAsync(await ReportRunMetadataQuery.Select(db.ReportRuns.AsNoTracking())
                    .SingleOrDefaultAsync(x => x.PublicId == source.ResourceId, ct), ct);
        }
        else if (source.SourceType == "Connector")
            Add(await db.Connectors.AsNoTracking().SingleOrDefaultAsync(x => x.PublicId == source.SourceId, ct), "connector", "connectors", "Conector");

        if (source.ApprovalWorkflowId.HasValue)
        {
            var workflow = await db.ApprovalWorkflows.AsNoTracking().SingleOrDefaultAsync(x => x.PublicId == source.ApprovalWorkflowId, ct);
            if (workflow is not null) await AddCatalogAsync(workflow.ResourceType, workflow.ResourceInternalId, ct);
        }
        if (source.EventKey.StartsWith("connectorrun:", StringComparison.Ordinal))
        {
            // Contrato del publicador de fallos de captura, también para avisos anteriores a estos enlaces.
            var key = source.EventKey.Split(':');
            if (key.Length == 3 && key[2] == "failed" && Guid.TryParse(key[1], out var runId))
                await AddConnectorRunAsync(runId, ct);
        }
        return links.ToArray();
    }

    private void Add(PublicEntity? entity, string kind, string module, string label, Guid? parentId = null)
    {
        if (entity is ReportDefinition definition && ReportSourcePermissions.IsUnavailable(definition.Code)
            || entity is ReportRun report && ReportSourcePermissions.IsUnavailable(report.ReportCode)
            || entity is not null && UnavailableModelResources.Contains(entity.GetType().Name)) return;
        if (entity is null || !NotificationResourceState.CanNavigate(db, entity) || !NotificationAccessPolicy.CanView(roles, module)
            || links.Any(x => x.Kind == kind && x.Id == entity.PublicId)) return;
        links.Add(new(kind, entity.PublicId, label, parentId));
    }

    private async Task AddCatalogAsync(string type, long? id, CancellationToken ct)
    {
        if (type.StartsWith("AgileExpiration:", StringComparison.Ordinal)) type = type["AgileExpiration:".Length..];
        if (type == nameof(CertificationCampaign))
        {
            await AddCampaignAsync(await db.CertificationCampaigns.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct), ct);
            return;
        }
        var target = CatalogTarget(type);
        if (target is not null && NotificationAccessPolicy.CanView(roles, target.Value.Module))
        {
            if (id.HasValue && (type is nameof(ActionGovernancePolicy) or nameof(AccessGovernancePolicy))
                && await GovernancePolicyCreationState.IsPendingAsync(db, type, id.Value, ct)) return;
            var entity = await NotificationResourceState.FindAsync(db, type, id, ct);
            var name = entity is null ? "" : ExecutionQueueWaitingResourceReferenceResolver.DisplayName(entity);
            Add(entity, target.Value.Kind, target.Value.Module, name.Length == 0 ? target.Value.Label : $"{target.Value.Label}: {name}");
        }
        if (type == nameof(PersonAgileRoleAssignment) && id.HasValue)
        {
            var assignment = await db.PersonAgileRoleAssignments.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct);
            if (assignment is null) return;
            await AddCatalogAsync(nameof(Person), assignment.PersonId, ct);
            await AddCatalogAsync(nameof(AgileRole), assignment.AgileRoleId, ct);
            await AddStructureAsync(assignment.TribeId, assignment.SquadId, assignment.ChapterId, assignment.GuildId, ct);
        }
        if (type == nameof(AgileStructureRoleConfiguration) && id.HasValue)
        {
            var configuration = await db.AgileStructureRoleConfigurations.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct);
            if (configuration is null) return;
            await AddCatalogAsync(nameof(AgileRole), configuration.AgileRoleId, ct);
            await AddStructureAsync(configuration.TribeId, configuration.SquadId, configuration.ChapterId, configuration.GuildId, ct);
        }
    }

    private async Task AddStructureAsync(long? tribe, long? squad, long? chapter, long? guild, CancellationToken ct)
    {
        await AddCatalogAsync(nameof(AgileTribe), tribe, ct);
        await AddCatalogAsync(nameof(AgileSquad), squad, ct);
        await AddCatalogAsync(nameof(AgileChapter), chapter, ct);
        await AddCatalogAsync(nameof(AgileGuild), guild, ct);
    }

    internal static (string Kind, string Module, string Label)? CatalogTarget(string type) => type switch
    {
        nameof(ActionGovernancePolicy) => ("actionGovernancePolicy", "access-approval-policy", "Política de cambio"),
        nameof(AccessGovernancePolicy) => ("accessGovernancePolicy", "access-governance-policies", "Política de acceso"),
        nameof(AccessDeviation) => ("accessDeviation", "access-deviations", "Desvío de acceso"),
        nameof(Person) => ("person", "persons", "Identidad"),
        nameof(Account) => ("account", "accounts", "Cuenta"),
        nameof(AgileRole) => ("agileRole", "agile-roles", "Rol Agile"),
        nameof(AgileTribe) => ("tribe", "agile-tribes", "Tribe"),
        nameof(AgileSquad) => ("squad", "agile-squads", "Squad"),
        nameof(AgileChapter) => ("chapter", "agile-chapters", "Chapter"),
        nameof(AgileGuild) => ("guild", "agile-guilds", "Guild"),
        nameof(AgileStructureRoleConfiguration) => ("roleConfiguration", "agile-role-configurations", "Configuración de Rol Agile"),
        nameof(TechnicalRole) => ("technicalRole", "technical-roles", "Rol técnico"),
        nameof(TechnicalPermission) => ("technicalPermission", "technical-permissions", "Permiso técnico"),
        nameof(TechnicalPlatform) => ("technicalPlatform", "technical-platforms", "Plataforma técnica"),
        nameof(TechnicalConnection) => ("technicalConnection", "technical-connections", "Conexión técnica"),
        nameof(Connector) => ("connector", "connectors", "Conector"),
        nameof(BusinessApplication) => ("application", "business-applications", "Aplicación"),
        nameof(Position) => ("position", "positions", "Posición laboral"),
        nameof(LaborRole) => ("laborRole", "labor-roles", "Rol laboral"),
        nameof(CostCenter) => ("costCenter", "cost-centers", "Centro de costo"),
        nameof(BusinessProcess) => ("businessProcess", "business-processes", "Proceso de negocio"),
        nameof(OrganizationUnit) => ("organizationUnit", "org-units", "Unidad organizativa"),
        nameof(OrganizationUnitType) => ("organizationUnitType", "organization-unit-types", "Tipo de unidad"),
        nameof(SysUser) => ("sysUser", "users", "Usuario del sistema"),
        nameof(SysGroup) => ("sysGroup", "system-groups", "Grupo del sistema"),
        nameof(SysRole) => ("sysRole", "internal-roles", "Rol del sistema"),
        nameof(ReportDefinition) => ("reportDefinition", "reports", "Reporte"),
        nameof(ScheduledJob) => ("scheduledJob", "worker-operations", "Programación"),
        _ => null
    };

}
