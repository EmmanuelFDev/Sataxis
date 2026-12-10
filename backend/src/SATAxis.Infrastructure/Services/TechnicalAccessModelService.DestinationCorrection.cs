using Microsoft.EntityFrameworkCore;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class TechnicalAccessModelService
{
    // Sólo se sustituye el recurso de la misma operación. El recurso anterior nunca se reescribe.
    private Task<bool> CanCorrectRoleResourceAsync(TechnicalRoleModelReadModel current,
        SaveTechnicalRoleModelRequest request, CancellationToken ct)
        => current.BusinessApplicationId == request.BusinessApplicationId && current.ConnectorId == request.ConnectorId
            && current.MaterializationMode == TechnicalRoleMaterializationModes.Normalize(request.MaterializationMode)
            && current.DefaultTargetScope == TechnicalRoleOperationTargetScopes.Normalize(request.DefaultTargetScope)
            && current.Action == request.Action && current.AccessRight == request.AccessRight
            && current.AccessMechanismId == request.AccessMechanismId
            && current.TechnicalAccessResourceId.HasValue && current.TechnicalAccessResourceId != request.TechnicalAccessResourceId
            ? HasUnappliedDestinationAsync(current.InternalId, true, ct) : Task.FromResult(false);

    private Task<bool> CanCorrectPermissionResourceAsync(TechnicalPermissionModelReadModel current,
        SaveTechnicalPermissionModelRequest request, CancellationToken ct)
        => current.BusinessApplicationId == request.BusinessApplicationId && current.ConnectorId == request.ConnectorId
            && string.Equals(current.Action, request.Action, StringComparison.OrdinalIgnoreCase)
            && string.Equals(current.AccessRight, request.AccessRight, StringComparison.OrdinalIgnoreCase)
            && current.AccessMechanismId == request.AccessMechanismId
            && current.TechnicalAccessResourceId != request.TechnicalAccessResourceId
            ? HasUnappliedDestinationAsync(current.InternalId, false, ct) : Task.FromResult(false);

    private async Task<bool> HasUnappliedDestinationAsync(long id, bool role, CancellationToken ct)
    {
        if (role
            ? await _db.AccountTechnicalRoleAssignments.IgnoreQueryFilters().AnyAsync(x => x.TechnicalRoleId == id
                && (x.IsDeleted || x.AssignedAt.HasValue || x.LastObservedAt.HasValue || x.LastVerifiedAt.HasValue
                    || x.ObservedState != TechnicalAccessAssignmentStates.Unknown || x.EvidenceReference != ""), ct)
            : await _db.AccountTechnicalPermissionAssignments.IgnoreQueryFilters().AnyAsync(x => x.TechnicalPermissionId == id
                && (x.IsDeleted || x.GrantedAt.HasValue || x.LastObservedAt.HasValue || x.LastVerifiedAt.HasValue
                    || x.ObservedState != TechnicalAccessAssignmentStates.Unknown || x.EvidenceReference != ""), ct))
            return false;
        if (await _db.CertificationItems.IgnoreQueryFilters().AnyAsync(x => role ? x.TechnicalRoleId == id : x.TechnicalPermissionId == id, ct)
            || await AccessIdentityCorrectionHistory.IdentityBlockingDeviations(_db)
                .AnyAsync(x => role ? x.TechnicalRoleId == id : x.TechnicalPermissionId == id, ct))
            return false;
        if (await _db.PlatformAccessChangeEvidence.IgnoreQueryFilters().AnyAsync(x =>
            (role ? x.TechnicalRoleId == id : x.TechnicalPermissionId == id) && x.Operation != TechnicalPermissionOperationTypes.Query, ct))
            return false;
        var tasks = await AccessRemediationDependencyQuery.ReadCommitted(_db).IgnoreQueryFilters().AsNoTracking()
            .Where(x => role ? x.TechnicalRoleId == id : x.TechnicalPermissionId == id).ToArrayAsync(ct);
        return (await AccessIdentityCorrectionHistory.BlockingTasksAsync(_db, tasks, ct)).Count == 0;
    }
}
