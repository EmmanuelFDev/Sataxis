using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class AccessImpactService
{
    public async Task<AccessImpactResultDto?> RemoveLaborRoleAssignmentByInternalIdAsync(long personId,
        long assignmentId, AccessImpactRequest request, CancellationToken cancellationToken = default)
    {
        request = Normalize(request);
        if (_applicationConnectorAccountRecipientAccess is null)
            throw new InvalidOperationException("El servicio de Cuentas receptoras es obligatorio para reconciliar asignaciones y conservar su autoridad de acceso.");
        if (!request.Execute || request.DryRun)
            return await ApplyAdditionalLaborRoleRemovalByInternalIdAsync(personId, assignmentId, request, cancellationToken);

        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            AccessChangeEntitySnapshot? checkpoint = null;
            PolicyAccessReconciliationScope? frozenScope = null;
            var expiration = false;
            if (request.InternalOriginExecutionQueueItemId is { } originId)
            {
                var origin = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking()
                    .SingleOrDefaultAsync(x => x.Id == originId && !x.IsDeleted, ct)
                    ?? throw new InvalidOperationException("No existe el trabajo que autoriza la baja del Rol Laboral adicional.");
                expiration = origin.JobType == ExecutionQueueTypes.LaborRoleRemoval
                    && origin.RequestSource == AdditionalLaborRoleRemovalRegistration.ExpirationSource;
                checkpoint = await GovernedLifecycleCheckpoint.ReadAsync(_db, originId,
                    nameof(PersonAdditionalLaborRoleAssignment), assignmentId,
                    expiration ? ExecutionQueueTypes.LaborRoleRemoval : ExecutionQueueTypes.FormalOrganizationLifecycle,
                    expiration ? AdditionalLaborRoleRemovalRegistration.ExpirationVariant : null, ct,
                    expiration ? ExecutionOperationTypes.RemoveRelation : ExecutionOperationTypes.Delete);
                GovernedModelUpdateIntent.RequireSameJson(checkpoint.BeforeJson, checkpoint.AfterJson);
                using var before = JsonDocument.Parse(checkpoint.BeforeJson);
                var access = PolicyAccessReconciliationCheckpoint.Read(origin.ResultJson);
                if (before.RootElement.GetProperty("PersonId").GetInt64() != personId
                    || access is null || access.EntityType != nameof(PersonAdditionalLaborRoleAssignment)
                    || access.EntityId != assignmentId || access.PersonScopes.Count != 1
                    || !access.PersonScopes.TryGetValue(personId, out frozenScope))
                    throw new InvalidOperationException("La baja no conserva la Identidad y los destinos de su solicitud original.");
                if (checkpoint.AppliedAt.HasValue)
                    return BuildResult(true, "La baja del Rol Laboral ya fue aplicada; se conserva su evidencia.", [],
                        new Dictionary<string, object?> { ["personId"] = personId, ["assignmentId"] = assignmentId, ["deleted"] = false, ["alreadyApplied"] = true });
            }

            var assignment = await _db.PersonAdditionalLaborRoleAssignments.AsNoTracking()
                .SingleOrDefaultAsync(x => x.Id == assignmentId && x.PersonId == personId, ct);
            if (assignment is null || !await _db.Persons.AnyAsync(x => x.Id == personId, ct)) return null;
            if (checkpoint is not null)
                GovernedLifecycleCheckpoint.RequireOriginalState(checkpoint, assignment.RowVersion,
                    AdditionalLaborRoleRemovalRegistration.Snapshot(assignment));
            if (expiration && (!assignment.ValidTo.HasValue || assignment.ValidTo > DateTimeOffset.UtcNow))
                throw new InvalidOperationException("La asignación no está vencida; se conserva el Rol Laboral y sus accesos.");
            if (checkpoint is null)
            {
                var tasks = _modelTasks ?? throw new InvalidOperationException("El servicio de gobierno de bajas de Roles Laborales es obligatorio.");
                await PersonDefinitionModelCommand.RequireNoPendingAsync(_db, personId, ct);
                if (await tasks.ResolveActionExecutionModeAsync(nameof(PersonAdditionalLaborRoleAssignment), ExecutionOperationTypes.Delete, ct)
                    != ActionExecutionModes.Immediate)
                {
                    var prepared = await AdditionalLaborRoleRemovalRegistration.PrepareAsync(_db, tasks, assignment,
                        request.Reason ?? string.Empty, ct);
                    if ((int)prepared.Status >= 400 || prepared.Value is not AccessChangeTaskDto task)
                        throw new InvalidOperationException("No se pudo registrar la baja gobernada; la asignación se conservó.");
                    return BuildResult(true, "Se registró la solicitud de baja del Rol Laboral; la asignación se conserva hasta su aplicación.", [],
                        new Dictionary<string, object?> { ["personId"] = personId, ["assignmentId"] = assignmentId, ["deleted"] = false })
                        with { ModelChangeTask = task };
                }
                if (!request.InternalOriginExecutionQueueItemId.HasValue)
                    await ModelChangeAdmissionGuard.RequireWriteAsync(_db, nameof(PersonAdditionalLaborRoleAssignment), assignment.Id, ct);
            }

            var previousDeferral = _db.DeferOrganizationalResults;
            var previousTasks = _db.DeferredOrganizationalResultTasks.ToHashSet();
            Guid[] deferredTasks = [];
            AccessImpactResultDto? result;
            _db.DeferOrganizationalResults = true;
            try
            {
                result = await ApplyAdditionalLaborRoleRemovalByInternalIdAsync(personId, assignmentId,
                    request with { ReconciliationScope = frozenScope ?? request.ReconciliationScope }, ct);
                if (result?.Success == true)
                {
                    await GovernedLifecycleCheckpoint.MarkAppliedAsync(_db, checkpoint, ct);
                    var person = await _db.Persons.SingleAsync(person => person.Id == personId, ct);
                    var noticeOriginId = request.InternalOriginExecutionQueueItemId ?? result.Reconciliation?.InternalOriginExecutionQueueItemId;
                    var pending = result.Reconciliation is { } reconciliation
                        && (reconciliation.Tasks.Count > 0 || reconciliation.MissingRecipients > 0 || reconciliation.Issues.Count > 0);
                    await FormalCatalogNotice.CaptureAsync(_db, person, [ExecutionOperationTypes.RemoveAdditionalLaborRole],
                        pending ? [personId] : [], ct, noticeOriginId,
                        relationship: request.InternalOriginExecutionQueueItemId.HasValue ? assignment : null,
                        scopeTaskIds: !request.InternalOriginExecutionQueueItemId.HasValue && noticeOriginId.HasValue ? [noticeOriginId.Value] : null,
                        factTitle: SATAxis.Application.Notifications.NotificationEventTitles.AdditionalRole(
                            await _db.LaborRoles.IgnoreQueryFilters().Where(role => role.Id == assignment.LaborRoleId).Select(role => role.Name).SingleOrDefaultAsync(ct),
                            person.FullName, true));
                }
            }
            finally
            {
                _db.DeferOrganizationalResults = previousDeferral;
                if (!previousDeferral)
                {
                    deferredTasks = _db.DeferredOrganizationalResultTasks.Except(previousTasks).ToArray();
                    _db.DeferredOrganizationalResultTasks.ExceptWith(deferredTasks);
                }
            }
            if (!previousDeferral && deferredTasks.Length > 0)
            {
                var changes = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking()
                    .Where(task => deferredTasks.Contains(task.PublicId)).ToArrayAsync(ct);
                await OrganizationalNoticeService.PublishChangesAsync(_db, changes, ct);
                await FormalCatalogNotice.PublishChangesAsync(_db, changes, ct);
                await NotificationPublicationPersistence.PublishDeferredGovernedResultsAsync(_db, changes, ct);
                await _db.SaveChangesAsync(ct);
            }
            return result;
        }, cancellationToken, IsolationLevel.Serializable);
    }
}
