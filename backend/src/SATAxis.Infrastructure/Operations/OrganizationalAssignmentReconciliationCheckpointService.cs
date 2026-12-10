using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Congela sólo los destinos de los períodos organizativos modificados.</summary>
internal sealed class OrganizationalAssignmentReconciliationCheckpointService(SataxisDbContext db)
{
    public async Task CaptureAsync(ExecutionQueueItem queue, long personId, long assignmentId,
        long? previousAssignmentId, CancellationToken cancellationToken)
    {
        var existing = PolicyAccessReconciliationCheckpoint.Read(queue.ResultJson);
        if (existing is not null)
        {
            if (existing.EntityType != queue.EntityType || existing.EntityId != assignmentId
                || !existing.PersonScopes.ContainsKey(personId))
                throw new InvalidOperationException("El alcance conservado no corresponde al período organizativo.");
            return;
        }
        var source = new PolicyAccessReconciliationScopeService(db);
        var materializer = new PolicyAccessReconciliationScopeMaterializer(db);
        async Task<PolicyAccessReconciliationScope> Resolve(long id)
        {
            if (!await db.PersonOrganizationalAssignments.IgnoreQueryFilters()
                    .AnyAsync(x => x.Id == id && x.PersonId == personId && !x.IsDeleted, cancellationToken))
                throw new InvalidOperationException("La asignación organizativa no corresponde a la Identidad del alcance.");
            return await materializer.MaterializeAsync(
                await source.ForOrganizationalAssignmentAsync(personId, id, cancellationToken), cancellationToken);
        }
        var current = await Resolve(assignmentId);
        var previous = previousAssignmentId.HasValue ? await Resolve(previousAssignmentId.Value)
            : PolicyAccessReconciliationScope.Empty;
        var removal = queue.OperationType is ExecutionOperationTypes.RemoveRelation or ExecutionOperationTypes.Delete;
        var attributes = queue.OperationType == ExecutionOperationTypes.UpdateAttributes;
        var addedRoles = removal || attributes ? [] : current.TechnicalRoleIds.Except(previous.TechnicalRoleIds).ToArray();
        var addedPermissions = removal || attributes ? [] : current.TechnicalPermissionIds.Except(previous.TechnicalPermissionIds).ToArray();
        var removedRoles = removal ? current.TechnicalRoleIds.ToArray() : previous.TechnicalRoleIds.Except(current.TechnicalRoleIds).ToArray();
        var removedPermissions = removal ? current.TechnicalPermissionIds.ToArray() : previous.TechnicalPermissionIds.Except(current.TechnicalPermissionIds).ToArray();
        var scope = current with
        {
            RequestedTechnicalRoleIds = [], RemovedRequestedTechnicalRoleIds = [], ReconcileRemovedTargets = false,
            TechnicalRoleIds = attributes ? current.TechnicalRoleIds : addedRoles.Union(removedRoles).ToArray(),
            TechnicalPermissionIds = attributes ? current.TechnicalPermissionIds : addedPermissions.Union(removedPermissions).ToArray(),
            GrantTechnicalRoleIds = addedRoles, GrantTechnicalPermissionIds = addedPermissions,
            ReconcileAccountSelection = addedRoles.Length > 0 || addedPermissions.Length > 0,
            RemovedTechnicalRoleIds = removedRoles, RemovedTechnicalPermissionIds = removedPermissions
        };
        queue.ResultJson = new PolicyAccessReconciliationCheckpoint(queue.EntityType, assignmentId,
            new Dictionary<long, PolicyAccessReconciliationScope> { [personId] = scope }).Write(queue.ResultJson);
        await TemporalAccessDestinationBinding.CaptureAsync(db, queue, cancellationToken);
    }
}
