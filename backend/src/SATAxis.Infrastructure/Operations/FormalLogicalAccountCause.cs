using System.Security.Cryptography;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Fotografía de una necesidad formal registrada para un único par y con autoridad de alta.</summary>
internal sealed record FormalLogicalAccountCause(
    long PersonId, long AssignmentId, long EvaluationTaskId, long RelationshipId, long ConnectorId, long ConnectionId,
    DateTimeOffset EffectiveAt, long[] RoleIds, long[] PermissionIds,
    LogicalAccountIncidentAssignmentEvidence? Assignment = null, bool Partitioned = false,
    AcceptedLogicalAccountDecision? Decision = null, string? AssignmentType = null, bool RequiresPackage = false)
{
    internal const string FormalLifecycleSource = "SATAxis.FormalOrganizationLifecycle";
    internal const string RegistrationSource = "SATAxis.LogicalAccountRequirement";
    internal const string ContinuationSource = "SATAxis.LogicalAccountContinuation";
    internal const int Version = 1;

    internal static bool Supports(ExecutionQueueItem origin) => ReadAssignmentType(origin) is not null;

    internal static string? ReadAssignmentType(ExecutionQueueItem origin)
    {
        if (origin.EntityId is not > 0) return null;
        if (origin.JobType == ExecutionQueueTypes.AccessModelReconciliation && origin.EntityType == nameof(PersonOrganizationalAssignment)
            && origin.RequestSource is FormalLifecycleSource or PersonDefinitionContinuation.Source)
            return nameof(PersonOrganizationalAssignment);
        if (origin.OperationType == ExecutionOperationTypes.AssignRelation)
        {
            if (origin.JobType == ExecutionQueueTypes.AccessModelReconciliation && origin.RequestSource == PersonDefinitionContinuation.Source
                && origin.EntityType is nameof(PersonAdditionalLaborRoleAssignment) or nameof(PersonAgileRoleAssignment))
                return origin.EntityType;
            if (origin.JobType == ExecutionQueueTypes.PersonAgileRoleAssignmentApplication
                && origin.RequestSource == "SATAxis.AccessChange" && origin.EntityType == nameof(PersonAgileRoleAssignment))
                return nameof(PersonAgileRoleAssignment);
        }
        if (origin.RequestSource == "SATAxis.AccessChange"
            && (origin.JobType == ExecutionQueueTypes.AgileRoleModelApplication && origin.EntityType == nameof(AgileRole)
                || origin.JobType == ExecutionQueueTypes.AgileStructureModelApplication
                && origin.EntityType is nameof(AgileStructureRoleConfiguration) or nameof(AgileTribe) or nameof(AgileSquad)
                    or nameof(AgileChapter) or nameof(AgileGuild)))
            return origin.EntityType;
        if (origin.RequestSource == "SATAxis.AccessChange"
            && (ModelPopulationReconciliationCheckpointService.Handles(origin) || ModelReconciliationCheckpointReader.IsTechnicalProposal(origin)))
            return origin.EntityType;
        if (origin.RequestSource == "SATAxis.AccessChange" && origin.EntityType == nameof(Person)
            && origin.OperationType == ExecutionOperationTypes.Activate
            && origin.JobType is ExecutionQueueTypes.AccessModelReconciliation or ExecutionQueueTypes.AgilePersonLifecycle)
            return nameof(Person);
        if (origin.JobType != ExecutionQueueTypes.AccessModelReconciliation) return null;
        if (origin.RequestSource == PersonDefinitionContinuation.AgileValidityEditSource
            && origin.EntityType == nameof(PersonAgileRoleAssignment) && origin.OperationType == ExecutionOperationTypes.UpdateAttributes)
            return nameof(PersonAgileRoleAssignment);
        if (origin.RequestSource != "SATAxis.AgileValidity" || origin.OperationType != ExecutionOperationTypes.Activate)
            return null;
        var parts = origin.EntityType.Split(':');
        return parts is ["AgileActivation", var type, var ticks] && long.TryParse(ticks, out var boundary)
            && boundary > 0 && boundary <= DateTime.MaxValue.Ticks
            && type is nameof(PersonAgileRoleAssignment) or nameof(AgileRole) or nameof(AgileStructureRoleConfiguration)
                or nameof(AgileTribe) or nameof(AgileSquad)
            ? type : null;
    }

    internal static bool IsAssignment(string type) => type is nameof(PersonOrganizationalAssignment)
        or nameof(PersonAdditionalLaborRoleAssignment) or nameof(PersonAgileRoleAssignment);

    internal async Task<bool> RegisterAsync(SataxisDbContext db, ExecutionQueueItem origin, AccessDeviation incident, CancellationToken ct)
    {
        var id = RegistrationId(origin.PublicId);
        if (db.ExecutionQueueItems.Local.Any(item => item.PublicId == id)
            || await ExecutionQueueDependencyQuery.ReadCommitted(db).IgnoreQueryFilters().AnyAsync(item => item.PublicId == id, ct))
            return false;
        var now = DateTimeOffset.UtcNow;
        db.ExecutionQueueItems.Add(new ExecutionQueueItem
        {
            PublicId = id,
            QueueName = ExecutionQueueNames.IamAccess,
            JobType = ExecutionQueueTypes.LogicalAccountRequirement,
            OperationType = ExecutionOperationTypes.Grant,
            OperationVersion = Version,
            RequestSource = RegistrationSource,
            EntityType = nameof(AccessDeviation),
            EntityId = incident.Id,
            ParentExecutionQueueItemId = origin.Id,
            RequestedBySysUserId = origin.RequestedBySysUserId,
            Status = ExecutionQueueStatuses.Completed,
            StartedAt = now, FinishedAt = now, ProgressPercent = 100, ProgressCurrent = 1, ProgressTotal = 1,
            ProgressMessage = "Necesidad de Cuenta lógica registrada para la operación de origen.",
            PayloadJson = JsonSerializer.Serialize(this)
        });
        return true;
    }

    internal static async Task<ExecutionQueueItem[]> ReadPendingAsync(
        SataxisDbContext db, long personId, long relationshipId, CancellationToken ct)
    {
        var incidentIds = await db.AccessDeviations.AsNoTracking().Where(incident =>
                incident.PersonId == personId && incident.BusinessApplicationConnectorId == relationshipId)
            .Select(incident => incident.Id).ToArrayAsync(ct);
        if (incidentIds.Length == 0) return [];
        var registrations = await ExecutionQueueDependencyQuery.ReadCommittedForEntities(db, nameof(AccessDeviation), incidentIds)
            .AsNoTracking().Where(item => !item.IsDeleted && item.JobType == ExecutionQueueTypes.LogicalAccountRequirement
                && item.RequestSource == RegistrationSource && item.Status == ExecutionQueueStatuses.Completed)
            .OrderBy(item => item.Id).ToArrayAsync(ct);
        if (registrations.Length == 0) return [];
        var parents = registrations.Select(item => item.Id).ToArray();
        var consumed = await ExecutionQueueDependencyQuery.ReadCommittedForParents(db, parents).AsNoTracking().IgnoreQueryFilters()
            .Where(item => item.RequestSource == ContinuationSource)
            .Select(item => item.ParentExecutionQueueItemId!.Value).ToArrayAsync(ct);
        return registrations.Where(item => !consumed.Contains(item.Id)).ToArray();
    }

    internal static FormalLogicalAccountCause Read(ExecutionQueueItem item)
        => item.OperationVersion == Version && item.ParentExecutionQueueItemId is > 0
            ? JsonSerializer.Deserialize<FormalLogicalAccountCause>(item.PayloadJson)
                ?? throw new InvalidOperationException("El registro de necesidad de Cuenta no conserva el alcance de la causa.")
            : throw new InvalidOperationException("El registro de necesidad de Cuenta no tiene una versión o un origen válido.");

    internal async Task<PolicyAccessReconciliationScope> ReadEffectiveScopeAsync(
        SataxisDbContext db, ExecutionQueueItem origin, long? accountId, CancellationToken ct)
    {
        var assignmentType = AssignmentType ?? nameof(PersonOrganizationalAssignment);
        if (ReadAssignmentType(origin) != assignmentType || origin.EntityId != AssignmentId)
            throw new InvalidOperationException("La necesidad de Cuenta no corresponde al período organizativo de su origen.");
        if (origin.Status is ExecutionQueueStatuses.Cancelled or ExecutionQueueStatuses.Rejected)
            return PolicyAccessReconciliationScope.Empty;
        if (origin.Status is not (ExecutionQueueStatuses.Completed or ExecutionQueueStatuses.Failed))
            throw new InvalidOperationException("La operación de origen debe terminar de evaluar el acceso antes de continuar.");
        if (EvaluationTaskId != origin.Id)
        {
            var evaluation = await ExecutionQueueDependencyQuery.ReadCommittedForIds(db, [EvaluationTaskId]).AsNoTracking()
                .Where(item => !item.IsDeleted && item.ParentExecutionQueueItemId == origin.Id
                    && item.JobType == ExecutionQueueTypes.AccessModelPersonReconciliation)
                .Select(item => item.Status).SingleOrDefaultAsync(ct);
            if (evaluation is ExecutionQueueStatuses.Cancelled or ExecutionQueueStatuses.Rejected)
                return PolicyAccessReconciliationScope.Empty;
            if (evaluation is not (ExecutionQueueStatuses.Completed or ExecutionQueueStatuses.Failed))
                throw new InvalidOperationException("La evaluación de la Identidad debe terminar antes de continuar.");
        }
        var authorized = await new PolicyAccessReconciliationExecutionScopeService(db).ReadOriginScopeAsync(origin.Id, PersonId, ct);
        if (authorized is null || RoleIds.Except(authorized.GrantTechnicalRoleIds ?? authorized.TechnicalRoleIds).Any()
            || PermissionIds.Except(authorized.GrantTechnicalPermissionIds ?? authorized.TechnicalPermissionIds).Any())
            throw new InvalidOperationException("La necesidad de Cuenta contiene destinos fuera del otorgamiento autorizado.");

        var now = DateTimeOffset.UtcNow;
        if (EffectiveAt > now) return PolicyAccessReconciliationScope.Empty;

        if (Partitioned)
        {
            var applicationId = await db.BusinessApplicationConnectors.AsNoTracking().Where(row => row.Id == RelationshipId)
                .Select(row => row.BusinessApplicationId).SingleAsync(ct);
            var units = await FormalDirectPermissionPartition.ReadAsync(db, origin, authorized, ct);
            if (units is null || !units.TryGetValue((applicationId, ConnectorId), out var unit)
                || PermissionIds.Except(unit.GrantTechnicalPermissionIds!).Any() || RoleIds.Length > 0)
                throw new InvalidOperationException("El destino de la necesidad ya no conserva su independencia respecto del cambio formal.");
        }

        var effective = await new LogicalAccountRequirementPlanner(db).ReadCurrentAssignmentGrantTargetsAsync(PersonId, assignmentType, AssignmentId, now, ct);
        var roles = RoleIds.Intersect(effective.TechnicalRoleIds).ToArray();
        var permissions = PermissionIds.Intersect(effective.TechnicalPermissionIds).ToArray();
        if (roles.Length == 0 && permissions.Length == 0) return PolicyAccessReconciliationScope.Empty;
        var scope = new PolicyAccessReconciliationScope([], roles, permissions,
            AccountIds: accountId.HasValue ? [accountId.Value] : null, GrantTechnicalRoleIds: roles, GrantTechnicalPermissionIds: permissions);
        var result = await ModelReconciliationCheckpointReader.ReadResultAsync(db, origin, ct);
        await TemporalAccessDestinationBinding.RequireUnchangedAsync(db, result, scope, ct, "continuación de Cuenta receptora");
        return scope;
    }

    internal static Guid ContinuationId(Guid registrationId) => StableId(ContinuationSource, registrationId, "aplicar");

    internal Guid RegistrationId(Guid originId) => StableId(RegistrationSource, originId,
        IsAssignment(AssignmentType ?? nameof(PersonOrganizationalAssignment))
            ? RelationshipId.ToString(CultureInfo.InvariantCulture)
            : string.Create(CultureInfo.InvariantCulture, $"{PersonId}:{RelationshipId}"));

    internal static Guid AutomationId(Guid registrationId) => StableId(ExecutionQueueTypes.ResolveLogicalAccountRequirement, registrationId, "resolver");

    internal static async Task<PolicyAccessReconciliationScope> RevalidateContinuationAsync(SataxisDbContext db,
        ExecutionQueueItem continuation, long personId, PolicyAccessReconciliationScope frozen, CancellationToken ct)
    {
        if (!frozen.HasTechnicalTargets) return frozen;
        var registration = await ExecutionQueueDependencyQuery.ReadCommittedForIds(db, [continuation.ParentExecutionQueueItemId ?? 0])
            .AsNoTracking().SingleOrDefaultAsync(item => item.JobType == ExecutionQueueTypes.LogicalAccountRequirement
            && item.RequestSource == RegistrationSource && item.Status == ExecutionQueueStatuses.Completed, ct)
            ?? throw new InvalidOperationException("La continuación perdió el registro de la necesidad de Cuenta.");
        var cause = Read(registration);
        if (cause.PersonId != personId || continuation.PublicId != ContinuationId(registration.PublicId)
            || frozen.AccountIds?.Count != 1 || frozen.AccountIds.Single() <= 0)
            throw new InvalidOperationException("La continuación no identifica la Cuenta y la causa autorizadas.");
        var origin = await ExecutionQueueDependencyQuery.ReadCommittedForIds(db, [registration.ParentExecutionQueueItemId!.Value])
            .AsNoTracking().SingleOrDefaultAsync(item => !item.IsDeleted, ct)
            ?? throw new InvalidOperationException("La continuación perdió su operación de origen.");
        var active = await cause.ReadEffectiveScopeAsync(db, origin, frozen.AccountIds.Single(), ct);
        var roles = frozen.TechnicalRoleIds.Intersect(active.TechnicalRoleIds).ToArray();
        var permissions = frozen.TechnicalPermissionIds.Intersect(active.TechnicalPermissionIds).ToArray();
        return new([], roles, permissions, AccountIds: frozen.AccountIds,
            GrantTechnicalRoleIds: roles, GrantTechnicalPermissionIds: permissions);
    }

    internal static Guid StableId(string operation, Guid first, string second)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes($"{operation}:{first:N}:{second}"));
        bytes[6] = (byte)((bytes[6] & 0x0f) | 0x50);
        bytes[8] = (byte)((bytes[8] & 0x3f) | 0x80);
        return new Guid(bytes.AsSpan(0, 16), bigEndian: true);
    }
}
