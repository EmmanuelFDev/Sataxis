using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Conserva el cambio formal aplicado; los Roles no modificados no amplían sus destinos.</summary>
internal sealed partial class FormalAssignmentReconciliationCheckpointService(SataxisDbContext db)
{
    public async Task CaptureAsync(ExecutionQueueItem queue, PrepareEntityAccessChangeTaskRequest request,
        IReadOnlyCollection<long> people, CancellationToken cancellationToken)
    {
        using var before = JsonDocument.Parse(string.IsNullOrWhiteSpace(request.BeforeJson) ? "{}" : request.BeforeJson);
        using var after = JsonDocument.Parse(string.IsNullOrWhiteSpace(request.AfterJson) ? "{}" : request.AfterJson);
        var entityType = request.EntityType.Trim();
        if (request.JobType == ExecutionQueueTypes.FormalOrganizationLifecycle && request.OperationType == ExecutionOperationTypes.Delete
            && entityType is nameof(PositionLaborRole) or nameof(OrganizationUnitPositionLaborRole))
        {
            if (PolicyAccessReconciliationCheckpoint.Read(queue.ResultJson) is { } existing)
            {
                if (existing.EntityType != entityType || existing.EntityId != request.EntityId || existing.PopulationScope is null)
                    throw new InvalidOperationException("La baja ya conserva el alcance de otra propuesta; no puede reemplazarse.");
                return;
            }
            var laborRoleId = entityType == nameof(PositionLaborRole)
                ? await db.PositionLaborRoles.AsNoTracking().Where(x => x.Id == request.EntityId).Select(x => x.LaborRoleId).SingleAsync(cancellationToken)
                : await db.OrganizationUnitPositionLaborRoles.AsNoTracking().Where(x => x.Id == request.EntityId).Select(x => x.LaborRoleId).SingleAsync(cancellationToken);
            var logical = (await new PolicyAccessReconciliationScopeService(db).ForLaborRoleModelAsync(laborRoleId, cancellationToken))
                with { GrantTechnicalRoleIds = [], GrantTechnicalPermissionIds = [] };
            var physical = await new PolicyAccessReconciliationScopeMaterializer(db).MaterializeAsync(logical, cancellationToken);
            queue.ResultJson = new PolicyAccessReconciliationCheckpoint(entityType, request.EntityId,
                people.Distinct().ToDictionary(id => id, _ => physical), PopulationScope: physical, PopulationResolved: false).Write(queue.ResultJson);
            await db.SaveChangesAsync(cancellationToken);
            return;
        }
        if (entityType == nameof(OrganizationUnit) && request.OperationVariant == OrganizationTreeAdministrationService.ModelOperationVariant) return;
        if (entityType == nameof(PersonOrganizationalAssignment)
            && request.OperationVariant == OrganizationalPlanOperations.Move)
        {
            await new OrganizationalMovementReconciliationCheckpoint(db).CaptureAsync(queue, request, cancellationToken);
            return;
        }
        if (entityType == nameof(PersonOrganizationalAssignment)
            && request.JobType == ExecutionQueueTypes.FormalOrganizationLifecycle
            && request.OperationVariant is OrganizationalPlanOperations.CompensateMovement or OrganizationalPlanOperations.CancelReturn
                or OrganizationalPlanOperations.CancelClosure)
        {
            await new OrganizationalReturnReconciliationCheckpoint(db).CaptureAsync(queue, request, cancellationToken);
            return;
        }
        if (entityType == nameof(PersonOrganizationalAssignment)
            && request.JobType == ExecutionQueueTypes.FormalOrganizationLifecycle
            && request.OperationType == ExecutionOperationTypes.Delete
            && request.OperationVariant != PersonOrganizationalAssignmentDeletionKinds.PhysicalFutureCancellation)
        {
            foreach (var personId in people)
                await new OrganizationalAssignmentReconciliationCheckpointService(db)
                    .CaptureAsync(queue, personId, request.EntityId, null, cancellationToken);
            return;
        }
        var personState = entityType == nameof(Person)
            && request.JobType is ExecutionQueueTypes.AccessModelReconciliation or ExecutionQueueTypes.AgilePersonLifecycle
            && request.OperationType is ExecutionOperationTypes.Activate or ExecutionOperationTypes.Deactivate;
        var contextual = entityType == nameof(OrganizationUnitPosition)
            && request.JobType == ExecutionQueueTypes.AccessModelReconciliation
            && Value(after.RootElement, "LaborRoleIds").HasValue;
        var formalState = (entityType == nameof(OrganizationUnit) || entityType == nameof(Position))
            && request.JobType is ExecutionQueueTypes.AccessModelReconciliation or ExecutionQueueTypes.PositionModelApplication or ExecutionQueueTypes.FormalOrganizationLifecycle
            && Effective(before.RootElement) != Effective(after.RootElement);
        var unitState = formalState && entityType == nameof(OrganizationUnit) && request.JobType == ExecutionQueueTypes.AccessModelReconciliation;
        var businessApplicationState = entityType == nameof(BusinessApplication)
            && request.JobType == ExecutionQueueTypes.AccessModelReconciliation
            && request.OperationType is ExecutionOperationTypes.Activate or ExecutionOperationTypes.Deactivate
            && Effective(before.RootElement) != Effective(after.RootElement);
        var position = entityType == nameof(Position) && request.JobType == ExecutionQueueTypes.PositionModelApplication
            && (Value(after.RootElement, "LaborRoles").HasValue || Value(after.RootElement, "LaborRoleIds").HasValue);
        var positionProposal = position && request.OperationVariant == FormalOrganizationModelProposalVariants.Position;
        var positionReconciliation = entityType == nameof(Position) && request.JobType == ExecutionQueueTypes.PositionModelApplication
            && request.OperationVariant == FormalOrganizationModelProposalVariants.PositionReconciliation;
        var relationship = entityType == nameof(PositionLaborRole) && request.JobType == ExecutionQueueTypes.AccessModelReconciliation
            && request.OperationType is ExecutionOperationTypes.Create or ExecutionOperationTypes.UpdateAttributes;
        var laborRole = entityType == nameof(LaborRole)
            && request.JobType is ExecutionQueueTypes.LaborRoleModelApplication or ExecutionQueueTypes.RoleModelApplication or ExecutionQueueTypes.AccessModelReconciliation;
        var agileAssignment = entityType == nameof(PersonAgileRoleAssignment)
            && request.JobType is ExecutionQueueTypes.PersonAgileRoleAssignmentApplication or ExecutionQueueTypes.PersonAgileRoleAssignmentRemoval;
        var additionalRemoval = entityType == nameof(PersonAdditionalLaborRoleAssignment)
            && request.JobType == ExecutionQueueTypes.FormalOrganizationLifecycle && request.OperationType == ExecutionOperationTypes.Delete;
        var ownership = entityType == nameof(Account) && request.JobType == ExecutionQueueTypes.AccessModelReconciliation
            && request.OperationVariant == AccountIdentityApplicationService.OperationVariant
            && Value(before.RootElement, "PersonId").HasValue && Value(after.RootElement, "PersonId").HasValue
            && Value(before.RootElement, "PersonId")?.ToString() != Value(after.RootElement, "PersonId")?.ToString();
        if (!personState && !contextual && !position && !positionReconciliation && !relationship && !laborRole && !ownership
            && !agileAssignment && !formalState && !businessApplicationState && !additionalRemoval) return;
        var existingCheckpoint = PolicyAccessReconciliationCheckpoint.Read(queue.ResultJson);
        if (existingCheckpoint is not null)
        {
            if (string.Equals(existingCheckpoint.EntityType, entityType, StringComparison.Ordinal)
                && existingCheckpoint.EntityId == request.EntityId)
            {
                return;
            }
            throw new InvalidOperationException("El trabajo ya conserva un alcance formal de otra entidad; no debe reemplazarse.");
        }
        var scopes = new Dictionary<long, PolicyAccessReconciliationScope>();
        var populationScope = laborRole
            ? await new PolicyAccessReconciliationScopeService(db).ForLaborRoleChangeAsync(null, queue.PayloadJson, cancellationToken)
            : positionProposal ? await ForPositionChangeAsync(null, request.EntityId, queue.PayloadJson, cancellationToken)
            : positionReconciliation ? await ForPositionReconciliationAsync(null, request.EntityId, cancellationToken)
            : contextual ? await ForContextualModelChangeAsync(null, request.EntityId, queue.PayloadJson, cancellationToken)
            : relationship ? await ForPositionRoleChangeAsync(null, queue.PayloadJson, cancellationToken)
            : unitState ? await ForUnitStateChangeAsync(null, request.EntityId, queue.PayloadJson, cancellationToken) : null;
        foreach (var personId in people)
        {
            PolicyAccessReconciliationScope scope;
            if (personState)
            {
                scope = await new PersonStateReconciliationCheckpointService(db).BuildAsync(personId,
                    request.OperationType == ExecutionOperationTypes.Activate, cancellationToken);
            }
            else if (contextual)
            {
                scope = await ForContextualModelChangeAsync(personId, request.EntityId, queue.PayloadJson, cancellationToken);
            }
            else if (positionReconciliation)
            {
                scope = await ForPositionReconciliationAsync(personId, request.EntityId, cancellationToken);
            }
            else if (positionProposal)
            {
                scope = await ForPositionChangeAsync(personId, request.EntityId, queue.PayloadJson, cancellationToken);
            }
            else if (formalState)
            {
                var entire = await new PolicyAccessReconciliationScopeService(db)
                    .ForFormalStateChangeAsync(personId, entityType, request.EntityId, cancellationToken);
                var physical = await new PolicyAccessReconciliationScopeMaterializer(db).MaterializeAsync(entire, cancellationToken);
                scope = WithDirections(physical, Effective(after.RootElement) ? physical : PolicyAccessReconciliationScope.Empty,
                    Effective(before.RootElement) ? physical : PolicyAccessReconciliationScope.Empty);
            }
            else if (businessApplicationState)
            {
                scope = await ForBusinessApplicationStateAsync(
                    request.EntityId,
                    Effective(before.RootElement),
                    Effective(after.RootElement),
                    cancellationToken);
            }
            else if (additionalRemoval)
            {
                var assignment = await db.PersonAdditionalLaborRoleAssignments.AsNoTracking().IgnoreQueryFilters()
                    .SingleOrDefaultAsync(x => x.Id == request.EntityId && x.PersonId == personId && !x.IsDeleted, cancellationToken)
                    ?? throw new InvalidOperationException("La asignación adicional no corresponde a la Identidad del alcance.");
                scope = await new PolicyAccessReconciliationScopeService(db)
                    .ForAdditionalLaborRoleAsync(personId, assignment.Id, assignment.LaborRoleId, cancellationToken);
                scope = await new PolicyAccessReconciliationScopeMaterializer(db).MaterializeAsync(scope, cancellationToken);
                scope = WithDirections(scope, PolicyAccessReconciliationScope.Empty, scope) with { ReconcileRemovedTargets = true };
            }
            else if (agileAssignment)
            {
                if (!await db.PersonAgileRoleAssignments.IgnoreQueryFilters().AnyAsync(
                        x => x.Id == request.EntityId && x.PersonId == personId && !x.IsDeleted, cancellationToken))
                    throw new InvalidOperationException("La asignación Agile no corresponde a la Identidad del alcance.");
                scope = await new PolicyAccessReconciliationScopeService(db)
                    .ForAgileAssignmentsAsync(personId, [request.EntityId], cancellationToken);
                scope = await new PolicyAccessReconciliationScopeMaterializer(db).MaterializeAsync(scope, cancellationToken);
                var removal = request.JobType == ExecutionQueueTypes.PersonAgileRoleAssignmentRemoval;
                scope = scope with
                {
                    ReconcileRemovedTargets = removal,
                    ReconcileAccountSelection = !removal,
                    GrantTechnicalRoleIds = removal ? [] : scope.TechnicalRoleIds,
                    GrantTechnicalPermissionIds = removal ? [] : scope.TechnicalPermissionIds
                };
            }
            else if (ownership)
            {
                scope = await new PolicyAccessReconciliationScopeService(db)
                    .ForAccountOwnershipChangeAsync(
                        personId,
                        request.EntityId,
                        queue.PayloadJson,
                        cancellationToken,
                        requireAppliedOwnership: false);
                scope = await new PolicyAccessReconciliationScopeMaterializer(db).MaterializeAsync(scope, cancellationToken);
                scope = scope with { GrantTechnicalRoleIds = scope.TechnicalRoleIds, GrantTechnicalPermissionIds = scope.TechnicalPermissionIds };
            }
            else if (laborRole)
            {
                scope = await new PolicyAccessReconciliationScopeService(db)
                    .ForLaborRoleChangeAsync(personId, queue.PayloadJson, cancellationToken);
                scope = await new PolicyAccessReconciliationScopeMaterializer(db)
                    .MaterializeAsync(scope, cancellationToken);
            }
            else if (relationship)
            {
                var personPositions = await (from assignment in db.PersonOrganizationalAssignments.AsNoTracking()
                        .IgnoreQueryFilters().OperationallyEffectiveAt(db, DateTimeOffset.UtcNow)
                    join pair in db.OrganizationUnitPositions.AsNoTracking().IgnoreQueryFilters()
                        on assignment.OrganizationUnitPositionId equals pair.Id
                    where assignment.PersonId == personId
                    select pair.PositionId).Distinct().ToArrayAsync(cancellationToken);
                var oldRole = InternalRole(before.RootElement, personPositions);
                var newRole = InternalRole(after.RootElement, personPositions);
                scope = await ForChangedRolesAsync(oldRole, newRole, cancellationToken);
            }
            else
            {
                scope = contextual ? populationScope! : await ForPublicRoleDeltaAsync(before.RootElement, after.RootElement, cancellationToken);
            }
            scopes[personId] = scope;
        }
        if (positionReconciliation) populationScope = MergePhysicalScopes(scopes.Values.Append(populationScope!));
        queue.ResultJson = new PolicyAccessReconciliationCheckpoint(entityType, request.EntityId, scopes,
            PopulationScope: populationScope, PopulationResolved: !laborRole && !contextual && !positionProposal && !positionReconciliation && !relationship && !unitState).Write(queue.ResultJson);
        if (agileAssignment && request.JobType == ExecutionQueueTypes.PersonAgileRoleAssignmentApplication
            || personState && request.OperationType == ExecutionOperationTypes.Activate)
            await TemporalAccessDestinationBinding.CaptureAsync(db, queue, cancellationToken);
        else
            await db.SaveChangesAsync(cancellationToken);
    }

    private async Task<PolicyAccessReconciliationScope> ForPublicRoleDeltaAsync(JsonElement before, JsonElement after, CancellationToken cancellationToken)
    {
        var oldPublicIds = PublicRoles(before);
        var newPublicIds = PublicRoles(after);
        var allPublicIds = oldPublicIds.Union(newPublicIds).ToArray();
        var roles = await db.LaborRoles.AsNoTracking().IgnoreQueryFilters()
            .Where(x => allPublicIds.Contains(x.PublicId) && !x.IsDeleted)
            .Select(x => new { x.Id, x.PublicId, x.Status }).ToArrayAsync(cancellationToken);
        if (roles.Length != allPublicIds.Length)
            throw new InvalidOperationException("No se pudieron resolver todos los Roles Laborales del cambio formal.");
        var active = roles.Where(x => x.Status == "Active").ToArray();
        return await ForChangedRolesAsync(active.Where(x => oldPublicIds.Contains(x.PublicId)).Select(x => x.Id).ToArray(),
            active.Where(x => newPublicIds.Contains(x.PublicId)).Select(x => x.Id).ToArray(), cancellationToken);
    }

    internal async Task<PolicyAccessReconciliationScope> ForChangedRolesAsync(
        IReadOnlyCollection<long> before, IReadOnlyCollection<long> after, CancellationToken cancellationToken)
    {
        var added = after.Except(before).ToArray();
        var removed = before.Except(after).ToArray();
        async Task<PolicyAccessReconciliationScope> Physical(long[] laborRoleIds)
        {
            var roles = await db.LaborRoleTechnicalRoleRequirements.AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && laborRoleIds.Contains(x.LaborRoleId))
                .Select(x => x.TechnicalRoleId).Distinct().ToArrayAsync(cancellationToken);
            var permissions = await db.LaborRoleTechnicalPermissionRequirements.AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && laborRoleIds.Contains(x.LaborRoleId))
                .Select(x => x.TechnicalPermissionId).Distinct().ToArrayAsync(cancellationToken);
            return await new PolicyAccessReconciliationScopeMaterializer(db)
                .MaterializeAsync(new(roles, [], permissions), cancellationToken);
        }
        var grant = await Physical(added);
        var revoke = await Physical(removed);
        var affected = new PolicyAccessReconciliationScope([], grant.TechnicalRoleIds.Union(revoke.TechnicalRoleIds).ToArray(),
            grant.TechnicalPermissionIds.Union(revoke.TechnicalPermissionIds).ToArray());
        return WithDirections(affected, grant, revoke);
    }

    private async Task<PolicyAccessReconciliationScope> ForBusinessApplicationStateAsync(
        long businessApplicationId,
        bool wasActive,
        bool willBeActive,
        CancellationToken cancellationToken)
    {
        var roleIds = await db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.BusinessApplicationId == businessApplicationId && !x.IsDeleted
                        && (x.Status == "" || x.Status == "Active" || x.Status == "Activo"))
            .Select(x => x.Id)
            .ToArrayAsync(cancellationToken);
        var permissionIds = await db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.BusinessApplicationId == businessApplicationId && !x.IsDeleted
                        && (x.Status == "" || x.Status == "Active" || x.Status == "Activo"))
            .Select(x => x.Id)
            .ToArrayAsync(cancellationToken);
        var physical = await new PolicyAccessReconciliationScopeMaterializer(db)
            .MaterializeAsync(new(roleIds, [], permissionIds), cancellationToken);
        return WithDirections(
            physical,
            willBeActive ? physical : PolicyAccessReconciliationScope.Empty,
            wasActive ? physical : PolicyAccessReconciliationScope.Empty);
    }

    private static PolicyAccessReconciliationScope WithDirections(PolicyAccessReconciliationScope affected,
        PolicyAccessReconciliationScope grant, PolicyAccessReconciliationScope revoke)
        => affected with { ReconcileRemovedTargets = false, RemovedRequestedTechnicalRoleIds = [],
            TechnicalRoleIds = grant.TechnicalRoleIds.Except(revoke.TechnicalRoleIds).Union(revoke.TechnicalRoleIds.Except(grant.TechnicalRoleIds)).ToArray(),
            TechnicalPermissionIds = grant.TechnicalPermissionIds.Except(revoke.TechnicalPermissionIds).Union(revoke.TechnicalPermissionIds.Except(grant.TechnicalPermissionIds)).ToArray(),
            RemovedTechnicalRoleIds = revoke.TechnicalRoleIds.Except(grant.TechnicalRoleIds).ToArray(),
            RemovedTechnicalPermissionIds = revoke.TechnicalPermissionIds.Except(grant.TechnicalPermissionIds).ToArray(),
            GrantTechnicalRoleIds = grant.TechnicalRoleIds.Except(revoke.TechnicalRoleIds).ToArray(),
            GrantTechnicalPermissionIds = grant.TechnicalPermissionIds.Except(revoke.TechnicalPermissionIds).ToArray() };

    private static long[] InternalRole(JsonElement snapshot, long[] personPositions)
    {
        if (!snapshot.EnumerateObject().Any()) return [];
        var position = Value(snapshot, "PositionId")?.GetInt64()
            ?? throw new InvalidOperationException("La fotografía del vínculo no conserva su Posición.");
        var role = Value(snapshot, "LaborRoleId")?.GetInt64()
            ?? throw new InvalidOperationException("La fotografía del vínculo no conserva su Rol Laboral.");
        if (position <= 0 || role <= 0) throw new InvalidOperationException("El vínculo formal conserva identificadores inválidos.");
        return Effective(snapshot) && personPositions.Contains(position) ? [role] : [];
    }

    private static Guid[] PublicRoles(JsonElement snapshot)
    {
        if (!snapshot.EnumerateObject().Any()) return [];
        var ids = Value(snapshot, "LaborRoleIds");
        var items = ids ?? Value(snapshot, "LaborRoles")
            ?? throw new InvalidOperationException("La fotografía no conserva la composición de Roles Laborales.");
        if (items.ValueKind != JsonValueKind.Array)
            throw new InvalidOperationException("La composición de Roles Laborales no es una lista válida.");
        var result = items.EnumerateArray().Select(x => ids.HasValue ? x.GetGuid()
            : (Value(x, "Id") ?? throw new InvalidOperationException("Un Rol Laboral no conserva su identidad.")).GetGuid()).Distinct().ToArray();
        if (result.Contains(Guid.Empty)) throw new InvalidOperationException("La composición conserva un Rol Laboral inválido.");
        return result;
    }

    private static bool Effective(JsonElement snapshot)
    {
        if (!snapshot.EnumerateObject().Any()) return false;
        var status = Value(snapshot, "Status")?.GetString() ?? "Active";
        return status == "Active";
    }

    private static JsonElement? Value(JsonElement snapshot, string name)
    {
        if (snapshot.ValueKind != JsonValueKind.Object)
            throw new InvalidOperationException("La fotografía del cambio formal no es un objeto válido.");
        foreach (var field in snapshot.EnumerateObject())
            if (field.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) return field.Value;
        return null;
    }
}
