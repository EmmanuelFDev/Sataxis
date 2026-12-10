using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class AccessImpactService
{
    public Task<AccessImpactResultDto?> ApplyPersonAgileRoleAssignmentByInternalIdAsync(long assignmentId,
        AccessImpactRequest request, CancellationToken cancellationToken = default) =>
        ExecuteAgileAssignmentAsync(assignmentId, request, false, cancellationToken);

    public Task<AccessImpactResultDto?> RemovePersonAgileRoleAssignmentByInternalIdAsync(long assignmentId,
        AccessImpactRequest request, CancellationToken cancellationToken = default) =>
        ExecuteAgileAssignmentAsync(assignmentId, request, true, cancellationToken);

    private async Task<AccessImpactResultDto?> ExecuteAgileAssignmentAsync(long assignmentId,
        AccessImpactRequest request, bool removal, CancellationToken cancellationToken)
    {
        request = Normalize(request);
        if (_applicationConnectorAccountRecipientAccess is null)
            throw new InvalidOperationException("El servicio de Cuentas receptoras es obligatorio para reconciliar asignaciones y conservar su autoridad de acceso.");
        if (!request.Execute || request.DryRun)
            return removal ? await RemovePersonAgileRoleAssignmentCoreAsync(assignmentId, request, cancellationToken)
                : await ApplyPersonAgileRoleAssignmentCoreAsync(assignmentId, request, cancellationToken);
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var row = await _db.PersonAgileRoleAssignments.IgnoreQueryFilters().SingleOrDefaultAsync(x => x.Id == assignmentId, ct);
            if (row is null) return null;
            await PersonFunctionPolicyPersistence.AcquirePersonAsync(_db, row.PersonId, ct);
            await _db.Entry(row).ReloadAsync(ct);
            GovernedCommandApplicationCheckpoint? checkpoint = null;
            if (request.InternalOriginExecutionQueueItemId is { } originId)
            {
                var snapshot = await _db.AccessChangeEntitySnapshots.SingleOrDefaultAsync(x => x.ExecutionQueueItemId == originId
                    && x.EntityType == nameof(PersonAgileRoleAssignment) && x.EntityId == row.Id && !x.IsDeleted, ct)
                    ?? throw new InvalidOperationException("La ejecución Agile no conserva la propuesta que la autoriza.");
                checkpoint = await GovernedCommandApplicationCheckpoint.ReadAsync(_db, originId, nameof(PersonAgileRoleAssignment), row.Id,
                    removal ? ExecutionQueueTypes.PersonAgileRoleAssignmentRemoval : ExecutionQueueTypes.PersonAgileRoleAssignmentApplication,
                    snapshot.AfterJson, [removal ? ExecutionOperationTypes.RemoveRelation : ExecutionOperationTypes.AssignRelation], ct);
                if (checkpoint.Applied)
                    return BuildResult(true, "La operación Agile ya fue aplicada; se conserva su evidencia.", [],
                        new Dictionary<string, object?> { ["assignmentId"] = assignmentId, ["alreadyApplied"] = true });
                checkpoint.RequireVersion(row.RowVersion);
                GovernedModelUpdateIntent.RequireSameJson(snapshot.AfterJson,
                    JsonSerializer.Serialize(AgileAssignmentLifecycleRegistration.Snapshot(row, removal ? "Removido" : "Activo")));
                var origin = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().SingleAsync(x => x.Id == originId, ct);
                var scope = PolicyAccessReconciliationCheckpoint.Read(origin.ResultJson);
                if (scope is null || scope.EntityType != nameof(PersonAgileRoleAssignment) || scope.EntityId != row.Id
                    || scope.PersonScopes.Count != 1 || !scope.PersonScopes.TryGetValue(row.PersonId, out var frozen))
                    throw new InvalidOperationException("La ejecución Agile no conserva la Identidad y los destinos aprobados.");
                if (!removal && AgileAssignmentAccountChoices.Read(origin)?.Exclusions is { } exclusions)
                    await PersonAccessExclusionService.ApplyInitialAsync(_db,
                        await ExclusionContext.AgileAsync(_db, row, ct), exclusions, ct, _audit, originId);
                request = request with { ReconciliationScope = frozen };
            }
            else
            {
                await PersonDefinitionModelCommand.RequireNoPendingAsync(_db, row.PersonId, ct);
                if (row.IsDeleted) return null;
                var active = row.Status is "Active" or "Activo" or "Temporal";
                var immediateRemoval = removal && _modelTasks is not null
                    && await _modelTasks.ResolveActionExecutionModeAsync(nameof(PersonAgileRoleAssignment), ExecutionOperationTypes.RemoveRelation, ct)
                        == ActionExecutionModes.Immediate;
                if ((removal && !immediateRemoval) || (!removal && !active))
                {
                    var task = await AgileAssignmentLifecycleRegistration.PrepareAsync(_db,
                        _modelTasks ?? throw new InvalidOperationException("El servicio de gobierno de asignaciones Agile es obligatorio."),
                        row, removal, request.Reason, ct);
                    return BuildResult(true, "Se conservó la solicitud Agile; el cambio se aplicará cuando cumpla su gobierno.", [],
                        new Dictionary<string, object?> { ["assignmentId"] = assignmentId, ["generatedTasks"] = 0 }) with { ModelChangeTask = task };
                }
                if (await ExecutionQueueDependencyQuery.ReadCommitted(_db).BlockingModelOperations().AsNoTracking().AnyAsync(x => !x.IsDeleted
                    && x.EntityType == nameof(PersonAgileRoleAssignment) && x.EntityId == row.Id
                    && x.Status != ExecutionQueueStatuses.Completed && x.Status != ExecutionQueueStatuses.Cancelled, ct))
                    throw new InvalidOperationException("La asignación Agile tiene una propuesta pendiente; conserve su trabajo original antes de reconciliarla.");
                // Una reconciliación de una fuente efectiva no vuelve a aprobar su alta ni cambia su estado.
            }
            var result = removal ? await RemovePersonAgileRoleAssignmentCoreAsync(assignmentId, request, ct)
                : await ApplyPersonAgileRoleAssignmentCoreAsync(assignmentId, request, ct);
            if (result?.Success == true && checkpoint is not null)
            {
                await checkpoint.CompleteAsync(_db, [row.PersonId], ct);
                await AgileCatalogNotice.CaptureAssignmentAsync(_db, row, request.InternalOriginExecutionQueueItemId!.Value, removal, ct);
                if (!removal)
                    await new AgileExpirationService(_db).RefreshSourceScheduleAsync(nameof(PersonAgileRoleAssignment), row.Id, ct, request.InternalOriginExecutionQueueItemId);
            }
            if (result?.Success == false && checkpoint is not null)
                throw new SataxisExecutionException(removal ? "AGILE_ASSIGNMENT_REMOVAL_FAILED" : "AGILE_ASSIGNMENT_FAILED",
                    result.Message, retryable: result.Operations.Any(x => x.Status == "Failed"),
                    userAction: "Corrija la causa informada y reintente el mismo trabajo; se conservan sus aprobaciones.");
            return result;
        }, cancellationToken, IsolationLevel.Serializable);
    }
}
