using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Application.Notifications;
using SATAxis.Domain.Entities;
using SATAxis.Domain.Common;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

internal sealed record ApprovalReportActor(Guid Id, string Username, string Name, string Email);
internal sealed record ApprovalReportReference(Guid Id, string Code, string Name);
internal sealed record ApprovalReportTargets(ApprovalReportReference? Person, ApprovalReportReference? Account,
    ApprovalReportReference? Application, ApprovalReportReference? Platform, ApprovalReportReference? Connector,
    ApprovalReportReference? Role, ApprovalReportReference? Permission);
internal sealed record ApprovalReportTargetIds(long? Person = null, long? Account = null, long? Application = null,
    long? Platform = null, long? Connector = null, long? Role = null, long? Permission = null, long? Connection = null);
internal sealed record ApprovalReportSnapshot(int Version, DateTimeOffset RequestedAt,
    DateTimeOffset CycleStartedAt, ApprovalReportActor? Requester, string PolicyName,
    string Origin, string CorrelationId, string FlowOperation, NotificationContextDto Context, ApprovalReportTargets? Targets)
{
    public string ResourceCode { get; init; } = string.Empty;
    public string PolicyCode { get; init; } = string.Empty;
    public IReadOnlyList<ApprovalReportActor> Assignees { get; init; } = [];
}

internal static class ApprovalReportSnapshotFactory
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    internal static ApprovalReportSnapshot? Read(ApprovalWorkflow flow) =>
        JsonSerializer.Deserialize<ApprovalReportSnapshot>(flow.ReportSnapshotJson, Json);

    internal static async Task CompleteModelContextAsync(SataxisDbContext db, ExecutionQueueItem item, CancellationToken ct)
    {
        // El registro de la cola obtiene primero su Id; su fotografía se agrega en el
        // guardado siguiente. Completar sólo entonces y antes del primer voto.
        var flows = await db.ApprovalWorkflows.Where(x => x.SourceType == "Model" && x.SourceId == item.PublicId
            && x.IsCurrent && x.Status == "Pending").ToListAsync(ct);
        if (flows.Count == 0) return;
        var flowIds = flows.Select(x => x.Id).ToArray();
        var voted = await db.ApprovalWorkflowDecisions.Where(x => flowIds.Contains(x.ApprovalWorkflowId))
            .Select(x => x.ApprovalWorkflowId).ToListAsync(ct);
        foreach (var flow in flows.Where(x => x.IsCurrent && x.Status == "Pending" && !voted.Contains(x.Id)
            && !db.ApprovalWorkflowDecisions.Local.Any(v => v.ApprovalWorkflowId == x.Id)))
        {
            var frozen = Read(flow);
            if (frozen is not { Version: 1 }) continue;
            var context = await NotificationContextQuery.ForExecutionAsync(db, item, flow.Title, ct);
            flow.ReportSnapshotJson = JsonSerializer.Serialize(frozen with { Context = context }, Json);
        }
    }

    internal static async Task<string> ForRequestAsync(SataxisDbContext db, ApprovalWorkflow workflow,
        ModelChangeRequest request, ModelChangeApprovalRequirement requirement, PublicEntity? resource, CancellationToken ct)
    {
        var context = await NotificationCatalogContext.ForRequestAsync(db, request, ct);
        var code = await db.ActionGovernancePolicies.IgnoreQueryFilters().AsNoTracking()
            .Where(x => x.PublicId == requirement.PolicyId).Select(x => x.Code).SingleOrDefaultAsync(ct) ?? string.Empty;
        var label = ModelBusinessActionCatalog.Find(requirement.EntityType ?? request.EntityType, requirement.OperationType)?.OperationLabel
            ?? throw new InvalidOperationException("La acción de aprobación no pertenece al catálogo de negocio.");
        return await FreezeAsync(db, workflow, request.CreatedAt, requirement.PolicyName, code, ResourceCode(resource),
            request.RequestSource, request.CorrelationId, label, context, new ApprovalReportTargetIds(), ct);
    }

    internal static async Task<string> ForModelAsync(SataxisDbContext db, ApprovalWorkflow workflow,
        ExecutionQueueItem item, string policyName, PublicEntity? resource, CancellationToken ct)
    {
        var context = await NotificationContextQuery.ForExecutionAsync(db, item, workflow.Title, ct);
        var requirement = ModelChangeApprovalRequirements.Read(item.PayloadJson).SingleOrDefault(x => x.FlowKey == workflow.OperationType);
        var flowOperation = requirement is null ? context.Operation
            : AccessTaskOperationLabels.Model(item.JobType, requirement.OperationType, requirement.EntityType ?? string.Empty, item.EntityType);
        var targets = item.EntityType switch
        {
            nameof(Person) => new ApprovalReportTargetIds(Person: item.EntityId),
            nameof(Account) => new ApprovalReportTargetIds(Account: item.EntityId),
            nameof(BusinessApplication) => new ApprovalReportTargetIds(Application: item.EntityId),
            nameof(TechnicalPlatform) => new ApprovalReportTargetIds(Platform: item.EntityId),
            nameof(Connector) => new ApprovalReportTargetIds(Connector: item.EntityId),
            nameof(TechnicalConnection) => new ApprovalReportTargetIds(Connection: item.EntityId),
            nameof(TechnicalRole) => new ApprovalReportTargetIds(Role: item.EntityId),
            nameof(TechnicalPermission) => new ApprovalReportTargetIds(Permission: item.EntityId),
            _ => new ApprovalReportTargetIds()
        };
        using var payload = JsonDocument.Parse(item.PayloadJson);
        var policyId = requirement?.PolicyId ?? (payload.RootElement.TryGetProperty("actionGovernancePolicyId", out var policy)
            && policy.ValueKind == JsonValueKind.String && policy.TryGetGuid(out var id) ? id : (Guid?)null);
        var policyCode = policyId.HasValue ? await db.ActionGovernancePolicies.IgnoreQueryFilters().AsNoTracking()
            .Where(x => x.PublicId == policyId.Value).Select(x => x.Code).SingleOrDefaultAsync(ct) ?? string.Empty : string.Empty;
        return await FreezeAsync(db, workflow, item.CreatedAt, policyName, policyCode, ResourceCode(resource),
            item.RequestSource, item.CorrelationId, flowOperation, context, targets, ct);
    }

    internal static async Task<string> ForAccessAsync(SataxisDbContext db, ApprovalWorkflow workflow,
        AccessRemediationTask task, Guid policyId, PublicEntity? resource, CancellationToken ct)
    {
        var context = await NotificationContextQuery.ForAccessAsync(db, task, ct);
        var policyCode = await db.AccessGovernancePolicies.IgnoreQueryFilters().AsNoTracking()
            .Where(x => x.PublicId == policyId).Select(x => x.Code).SingleOrDefaultAsync(ct)
            ?? await db.ActionGovernancePolicies.IgnoreQueryFilters().AsNoTracking()
                .Where(x => x.PublicId == policyId).Select(x => x.Code).SingleOrDefaultAsync(ct) ?? string.Empty;
        return await FreezeAsync(db, workflow, task.CreatedAt, task.EffectiveGovernancePolicyName, policyCode, ResourceCode(resource),
            task.IsAutomatic ? "Remediación automática" : "Cambio de acceso", string.Empty, context.Operation, context,
            new(task.PersonId, task.AccountId, task.BusinessApplicationId, task.TechnicalPlatformId, task.ConnectorId, task.TechnicalRoleId, task.TechnicalPermissionId), ct);
    }

    private static async Task<string> FreezeAsync(SataxisDbContext db, ApprovalWorkflow workflow,
        DateTimeOffset requestedAt, string policyName, string policyCode, string resourceCode, string origin, string correlation, string flowOperation,
        NotificationContextDto context, ApprovalReportTargetIds targets, CancellationToken ct)
    {
        var assignedIds = workflow.Levels.Where(x => x.UserId.HasValue).Select(x => x.UserId!.Value).ToHashSet();
        if (workflow.Resolution is { } resolution)
            assignedIds.UnionWith(resolution.Obligations.Select(x => x.UserId).OfType<Guid>());
        var users = await ReportUserPresentation.ReadAsync(db, [workflow.RequesterSysUserId], assignedIds, ct: ct);
        var requester = users.SingleOrDefault(x => x.InternalId == workflow.RequesterSysUserId);
        static ApprovalReportActor Actor(ReportUserIdentity user) => new(user.Id, user.Username, user.PersonName, user.Email);
        var actor = requester is null ? null : Actor(requester);
        return JsonSerializer.Serialize(new ApprovalReportSnapshot(1, requestedAt, workflow.CreatedAt,
            actor, policyName, origin, correlation, flowOperation, context, await TargetsAsync(db, targets, ct))
            { ResourceCode = resourceCode, PolicyCode = policyCode, Assignees = users.Where(x => assignedIds.Contains(x.Id)).Select(Actor).ToArray() }, Json);
    }

    // El código funcional depende de la entidad; nunca sustituirlo por su ID numérico.
    private static string ResourceCode(PublicEntity? resource) => resource switch
    {
        Person value => value.EmployeeNumber,
        Account value => value.Username,
        SysUser value => value.Username,
        Company value => value.Code,
        OrganizationUnit value => value.Code,
        OrganizationUnitType value => value.Code,
        BusinessProcess value => value.Code,
        CostCenter value => value.Code,
        Position value => value.Code,
        LaborRole value => value.Code,
        BusinessApplication value => value.Code,
        TechnicalPlatform value => value.Code,
        TechnicalConnection value => value.Code,
        Connector value => value.Code,
        TechnicalRole value => value.Code,
        TechnicalPermission value => value.Code,
        TechnicalAccessResource value => value.Code,
        AgileTribe value => value.Code,
        AgileSquad value => value.Code,
        AgileChapter value => value.Code,
        AgileGuild value => value.Code,
        AgileRole value => value.Code,
        ScheduledJob value => value.Code,
        ReportDefinition value => value.Code,
        CertificationCampaign value => value.Code,
        MatrixGroup value => value.Code,
        MatrixTemplate value => value.Code,
        SecurityMatrix value => value.Code,
        SoDRule value => value.Code,
        SysGroup value => value.Code,
        SysRole value => value.Code,
        ActionGovernancePolicy value => value.Code,
        AccessGovernancePolicy value => value.Code,
        AccessRemediationTask value => value.TaskNumber,
        ReportRun value => value.RunNumber,
        AccessDeviation value => value.DeviationNumber,
        _ => string.Empty
    };

    private static Task<ApprovalReportTargets?> TargetsAsync(SataxisDbContext db, ApprovalReportTargetIds ids, CancellationToken ct)
    {
        if (ids == new ApprovalReportTargetIds()) return Task.FromResult<ApprovalReportTargets?>(null);
        // Una consulta por propuesta, con relaciones tipadas; el reporte no vuelve
        // a consultar estos catálogos ni depende de sus nombres posteriores.
        var query = from role in db.TechnicalRoles.IgnoreQueryFilters().AsNoTracking().Where(x => x.Id == ids.Role).DefaultIfEmpty()
            from permission in db.TechnicalPermissions.IgnoreQueryFilters().AsNoTracking().Where(x => x.Id == ids.Permission).DefaultIfEmpty()
            from account in db.Accounts.IgnoreQueryFilters().AsNoTracking().Where(x => x.Id == ids.Account).DefaultIfEmpty()
            from connector in db.Connectors.IgnoreQueryFilters().AsNoTracking().Where(x => x.Id == (ids.Connector ?? (permission == null ? null : (long?)permission.ConnectorId) ?? (role == null ? null : role.ConnectorId))).DefaultIfEmpty()
            from connection in db.TechnicalConnections.IgnoreQueryFilters().AsNoTracking().Where(x => x.Id == (ids.Connection ?? (connector == null ? null : (long?)connector.TechnicalConnectionId))).DefaultIfEmpty()
            from person in db.Persons.IgnoreQueryFilters().AsNoTracking().Where(x => x.Id == (ids.Person ?? (account == null ? null : account.PersonId))).DefaultIfEmpty()
            from application in db.BusinessApplications.IgnoreQueryFilters().AsNoTracking().Where(x => x.Id == (ids.Application ?? (permission == null ? null : (long?)permission.BusinessApplicationId) ?? (role == null ? null : role.BusinessApplicationId))).DefaultIfEmpty()
            from platform in db.TechnicalPlatforms.IgnoreQueryFilters().AsNoTracking().Where(x => x.Id == (ids.Platform ?? (account == null ? null : (long?)account.TechnicalPlatformId) ?? (connection == null ? null : (long?)connection.TechnicalPlatformId))).DefaultIfEmpty()
            select new ApprovalReportTargets(
                person == null ? null : new(person.PublicId, person.EmployeeNumber, person.FirstName + " " + person.LastName),
                account == null ? null : new(account.PublicId, account.Username, account.Username),
                application == null ? null : new(application.PublicId, application.Code, application.Name),
                platform == null ? null : new(platform.PublicId, platform.Code, platform.Name),
                connector == null ? null : new(connector.PublicId, connector.Code, connector.Name),
                role == null ? null : new(role.PublicId, role.Code, role.Name),
                permission == null ? null : new(permission.PublicId, permission.Code, permission.Name));
        return query.SingleOrDefaultAsync(ct);
    }
}
