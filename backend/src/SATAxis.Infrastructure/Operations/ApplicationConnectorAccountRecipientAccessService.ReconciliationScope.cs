using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Access;
using SATAxis.Application.Operations;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class ApplicationConnectorAccountRecipientAccessService
{
    private async Task<PolicyAccessReconciliationScope> ReadOrCaptureOriginScopeAsync(
        long personId, long originId, PolicyAccessReconciliationScope incoming, CancellationToken cancellationToken)
    {
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            var queue = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters()
                .SingleOrDefaultAsync(x => x.Id == originId && !x.IsDeleted, ct)
                ?? throw new InvalidOperationException("No se encontró el origen necesario para conservar el alcance del cambio.");
            var checkpoint = await ModelReconciliationCheckpointReader.ReadAsync(_db, queue, ct);
            var authority = queue;
            if (checkpoint is null && queue.ParentExecutionQueueItemId.HasValue)
            {
                var parent = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters()
                    .SingleOrDefaultAsync(x => x.Id == queue.ParentExecutionQueueItemId && !x.IsDeleted, ct)
                    ?? throw new InvalidOperationException("No se encontró el padre necesario para comprobar el alcance del cambio.");
                checkpoint = await ModelReconciliationCheckpointReader.ReadAsync(_db, parent, ct);
                if (checkpoint is not null) authority = parent;
            }
            if (checkpoint is not null)
            {
            if (!checkpoint.PopulationResolved && authority.EntityType is nameof(LaborRole) or nameof(Position) or nameof(OrganizationUnitPosition) or nameof(OrganizationUnit))
                throw new InvalidOperationException("El modelo formal todavía no conserva una población aplicada para reconciliar.");
                if (!checkpoint.PopulationResolved && authority.EntityType is nameof(PositionLaborRole) or nameof(OrganizationUnitPositionLaborRole))
                    throw new InvalidOperationException("La baja formal todavía no conserva una población aplicada para reconciliar.");
                if (checkpoint.EntityType != authority.EntityType || checkpoint.EntityId != authority.EntityId
                    || !checkpoint.PersonScopes.TryGetValue(personId, out var scope))
                    throw new InvalidOperationException("La reconciliación no coincide con las Identidades y el origen del alcance guardado.");
                if (authority.RequestSource == PersonDefinitionContinuation.AgileValidityEditSource)
                    await TemporalAccessDestinationBinding.RequireUnchangedAsync(_db, authority.ResultJson, scope, ct);
                if (authority.RequestSource == LogicalAccountPackageContinuation.Source)
                    return await LogicalAccountPackageContinuation.ReadScopeAsync(_db, authority, personId, ct);
                return await ScheduledLogicalAccountPreparation.ReadPreparedScopeAsync(_db, authority, personId, scope, ct);
            }
            if (queue.EntityId is not > 0 || string.IsNullOrWhiteSpace(queue.EntityType))
                throw new InvalidOperationException("El origen no conserva la entidad del cambio y no permite guardar un alcance válido.");
            if (queue.Status == ExecutionQueueStatuses.Running)
                throw new InvalidOperationException("El trabajo en ejecución no conserva su alcance. Debe registrarse antes del despacho, sin modificar la reserva durante el cambio de negocio.");
            var mutable = await _db.ExecutionQueueItems.IgnoreQueryFilters().SingleAsync(x => x.Id == originId && !x.IsDeleted, ct);
            await _db.Entry(mutable).ReloadAsync(ct);
            if (mutable.Status == ExecutionQueueStatuses.Running || !mutable.RowVersion.AsSpan().SequenceEqual(queue.RowVersion))
                throw new InvalidOperationException("El trabajo cambió antes de conservar su alcance; no se modificó la reserva ni su evidencia.");
            var physical = await MaterializePolicyReconciliationScopeAsync(incoming, ct);
            mutable.ResultJson = new PolicyAccessReconciliationCheckpoint(queue.EntityType, queue.EntityId.Value,
                new Dictionary<long, PolicyAccessReconciliationScope> { [personId] = physical }).Write(mutable.ResultJson);
            await _db.SaveChangesAsync(ct);
            return physical;
        }, cancellationToken);
    }

    public async Task<PolicyAccessReconciliationScope> MaterializePolicyReconciliationScopeAsync(
        PolicyAccessReconciliationScope scope, CancellationToken cancellationToken = default)
    {
        var affected = await ResolveReconciliationScopeAsync(scope, null, cancellationToken);
        var removed = scope.ReconcileRemovedTargets ? affected
            : await ResolveReconciliationScopeAsync(new PolicyAccessReconciliationScope(
                scope.RemovedRequestedTechnicalRoleIds ?? [], scope.RemovedTechnicalRoleIds ?? [],
                scope.RemovedTechnicalPermissionIds ?? []), null, cancellationToken);
        return scope with { RequestedTechnicalRoleIds = [], TechnicalRoleIds = affected.RoleIds,
            TechnicalPermissionIds = affected.PermissionIds, RemovedRequestedTechnicalRoleIds = [],
            RemovedTechnicalRoleIds = removed.RoleIds, RemovedTechnicalPermissionIds = removed.PermissionIds,
            GrantTechnicalRoleIds = affected.GrantRoleIds, GrantTechnicalPermissionIds = affected.GrantPermissionIds };
    }

    private sealed record ResolvedReconciliationScope(long[] RoleIds, long[] PermissionIds,
        IReadOnlyCollection<long>? GrantRoleIds = null, IReadOnlyCollection<long>? GrantPermissionIds = null);

    private static bool HasGrantTargetsInScope(ExpectedPhysicalAccessPlan expected, ResolvedReconciliationScope? scope)
        => scope is null ? expected.HasTargets
            : expected.Roles.Keys.Any(id => scope.GrantRoleIds?.Contains(id) ?? scope.RoleIds.Contains(id))
                || expected.Permissions.Keys.Any(id => scope.GrantPermissionIds?.Contains(id) ?? scope.PermissionIds.Contains(id));

    private async Task<ResolvedReconciliationScope> ResolveReconciliationScopeAsync(
        PolicyAccessReconciliationScope? scope,
        IReadOnlyCollection<Guid>? publicPermissionIds,
        CancellationToken cancellationToken)
    {
        var publicIds = publicPermissionIds?.Distinct().ToArray() ?? [];
        if (publicIds.Contains(Guid.Empty))
            throw new InvalidOperationException("El alcance conserva un Permiso Técnico sin identidad válida.");
        var permissionIds = new HashSet<long>(scope?.TechnicalPermissionIds ?? []);
        if (publicIds.Length > 0)
        {
            var resolved = await _db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && publicIds.Contains(x.PublicId))
                .Select(x => x.Id).ToArrayAsync(cancellationToken);
            if (resolved.Length != publicIds.Length)
                throw new InvalidOperationException("No se pudieron resolver todos los Permisos Técnicos del alcance.");
            permissionIds.UnionWith(resolved);
        }
        var candidates = (scope ?? PolicyAccessReconciliationScope.Empty) with { TechnicalPermissionIds = permissionIds.ToArray() };
        var physical = await new PolicyAccessReconciliationScopeMaterializer(_db).MaterializeAsync(candidates, cancellationToken);
        return new(physical.TechnicalRoleIds.ToArray(), physical.TechnicalPermissionIds.ToArray(),
            physical.GrantTechnicalRoleIds, physical.GrantTechnicalPermissionIds);
    }
}
