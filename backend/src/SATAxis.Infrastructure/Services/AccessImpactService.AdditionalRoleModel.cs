using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Domain.Common;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class AccessImpactService
{
    public async Task<IReadOnlyList<LogicalAccountRequirementPreviewDto>?> PreviewLaborRoleAccountsAsync(
        Guid personId, Guid laborRoleId, CancellationToken cancellationToken = default)
    {
        var ids = await (from person in _db.Persons.AsNoTracking().Where(person => !person.CreationPending)
                         from role in _db.LaborRoles.AsNoTracking().OperationallyEffective()
                         where person.PublicId == personId && role.PublicId == laborRoleId
                         select new { PersonId = person.Id, RoleId = role.Id }).SingleOrDefaultAsync(cancellationToken);
        return ids is null ? null : await ReadLaborRoleRequirementsAsync(ids.PersonId, ids.RoleId, DateTimeOffset.UtcNow, cancellationToken);
    }

    private Task<IReadOnlyList<LogicalAccountRequirementPreviewDto>> ReadLaborRoleRequirementsAsync(
        long personId, long roleId, DateTimeOffset at, CancellationToken ct)
        => new LogicalAccountRequirementPlanner(_db).ForRoleAssignmentAsync(personId, at, roleId, null,
            new { LaborRoleId = roleId }, null, ct);

    private Task<AccessImpactResultDto?> AssignAdditionalRoleModelAsync(long personId, long laborRoleId, AccessImpactRequest request, CancellationToken ct)
        => SataxisEfTransaction.ExecuteAsync(_db, async token =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, token);
            var person = await _db.Persons.SingleOrDefaultAsync(x => x.Id == personId, token);
            var role = await _db.LaborRoles.OperationallyEffective().SingleOrDefaultAsync(x => x.Id == laborRoleId, token);
            if (person is null || role is null) return null;
            var now = DateTimeOffset.UtcNow;
            var current = await _db.PersonAdditionalLaborRoleAssignments.Where(x => x.PersonId == personId && x.LaborRoleId == laborRoleId
                && (x.Status == "Active" || x.Status == "Activo" || x.Status == "")
                && (!x.ValidFrom.HasValue || x.ValidFrom <= now) && (!x.ValidTo.HasValue || x.ValidTo > now)).CountAsync(token);
            if (current > 0)
                return BuildResult(current == 1, current == 1 ? "El Rol Laboral ya está asignado; no se creó otra propuesta ni se modificaron sus datos."
                    : "Existen múltiples asignaciones vigentes; deben resolverse antes de continuar.", [], new Dictionary<string, object?>());
            var decisions = request.LogicalAccountDecisions is { } submitted
                ? await LogicalAccountDecisionValidation.AcceptAsync(_db, _currentSysUser?.SysUserPublicId,
                    submitted, await ReadLaborRoleRequirementsAsync(personId, laborRoleId, now, token), token)
                : null;
            await PersonDefinitionModelCommand.RequireNoPendingAsync(_db, person.Id, token);
            if (!await GovernedCatalogCommand.NeedsGovernanceAsync(_db, nameof(PersonAdditionalLaborRoleAssignment), [ExecutionOperationTypes.AssignRelation], token))
            {
                await PersonDefinitionModelCommand.RequireAssignmentAdmissionAsync(_db, person.Id, null, role.PublicId, token);
                using var authority = new PersonDefinitionExecution(_db, person.Id, applying: true, effectiveAt: now);
                var applied = await ApplyLaborRoleDefinitionAsync(personId, laborRoleId, request, token, decisions);
                if (applied is { Success: true } && authority.ContinuationTaskIds.Count > 0)
                    await FormalCatalogNotice.CaptureAsync(_db, person, [ExecutionOperationTypes.AddAdditionalLaborRole], [person.Id], token,
                        authority.ContinuationTaskIds[0], scopeTaskIds: authority.ContinuationTaskIds,
                        factTitle: SATAxis.Application.Notifications.NotificationEventTitles.AdditionalRole(role.Name, person.FullName, false));
                return applied;
            }
            var task = await AdditionalLaborRoleModelRegistration.PrepareAsync(_db,
                _modelTasks ?? throw new InvalidOperationException("El servicio de gobierno de asignaciones es obligatorio."),
                _audit, person, role, now, request.Reason, token, accountDecisions: decisions);
            return BuildResult(true, "Se registró la solicitud de asignación del Rol Laboral adicional.", [], new Dictionary<string, object?>())
                with { ModelChangeTask = task };
        }, ct, IsolationLevel.Serializable);

    public Task ApplyAdditionalLaborRoleDefinitionByInternalTaskIdAsync(long internalTaskId, CancellationToken cancellationToken = default)
        => SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var task = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().SingleAsync(x => x.Id == internalTaskId && !x.IsDeleted, ct);
            using var payload = JsonDocument.Parse(task.PayloadJson);
            if (payload.RootElement.GetProperty("operationVariant").GetString() != PersonDefinitionModelCommand.AdditionalRole)
                throw new InvalidOperationException("La tarea no contiene un alta de Rol Laboral adicional.");
            var snapshot = await _db.AccessChangeEntitySnapshots.AsNoTracking().SingleAsync(x => x.ExecutionQueueItemId == internalTaskId, ct);
            var checkpoint = await GovernedCommandApplicationCheckpoint.ReadAsync(_db, internalTaskId, nameof(Person), task.EntityId ?? 0,
                ExecutionQueueTypes.FormalOrganizationLifecycle, snapshot.AfterJson, [ExecutionOperationTypes.AssignRelation], ct);
            if (checkpoint.Applied) return;
            PersonDefinitionModelCommand.RequireScopes(payload.RootElement, [new(nameof(PersonAdditionalLaborRoleAssignment), ExecutionOperationTypes.AssignRelation)]);
            checkpoint.RequireOperations([ExecutionOperationTypes.AssignRelation]);
            var evidence = JsonSerializer.Deserialize<PersonAssignmentDefinitionEvidence>(
                payload.RootElement.GetProperty("modelDefinitionJson").GetString() ?? "{}", PersonDefinitionModelCommand.Json)
                ?? throw new InvalidOperationException("El comando no conserva su alcance y dependencias originales.");
            var definition = JsonSerializer.Deserialize<AdditionalLaborRoleCreationDefinition>(snapshot.AfterJson, PersonDefinitionModelCommand.Json)!;
            var person = await _db.Persons.SingleAsync(x => x.Id == task.EntityId && x.PublicId == definition.PersonId, ct);
            await _db.Entry(person).ReloadAsync(ct); checkpoint.RequireVersion(person.RowVersion);
            await PersonDefinitionModelCommand.RequireNoPendingAsync(_db, person.Id, ct, internalTaskId);
            GovernedModelUpdateIntent.RequireSameJson(await PersonDefinitionDependencies.AssignmentAsync(_db, person.Id, null, definition.LaborRoleId, ct),
                evidence.Dependencies);
            var role = await _db.LaborRoles.OperationallyEffective().SingleAsync(x => x.PublicId == definition.LaborRoleId, ct);
            using var authority = new PersonDefinitionExecution(_db, person.Id, applying: true, internalTaskId,
                effectiveAt: definition.ValidFrom, accessScope: evidence.AccessScope);
            var result = await ApplyLaborRoleDefinitionAsync(person.Id, role.Id, new AccessImpactRequest(Reason: definition.Reason), ct,
                definition.LogicalAccountDecisions);
            if (result is not { Success: true }) throw new InvalidOperationException("No se pudo aplicar el Rol Laboral adicional aprobado.");
            await checkpoint.CompleteAsync(_db, [person.Id], ct);
            await FormalCatalogNotice.CaptureAsync(_db, person, [ExecutionOperationTypes.AddAdditionalLaborRole], [person.Id], ct, internalTaskId,
                factTitle: SATAxis.Application.Notifications.NotificationEventTitles.AdditionalRole(role.Name, person.FullName, false));
        }, cancellationToken, IsolationLevel.Serializable);
}
