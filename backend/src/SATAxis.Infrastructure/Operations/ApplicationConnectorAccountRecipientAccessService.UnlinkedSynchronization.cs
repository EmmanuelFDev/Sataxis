using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Access;
using SATAxis.Application.Operations;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class ApplicationConnectorAccountRecipientAccessService
{
    public async Task<int> CompleteUnlinkedPlatformSynchronizationByInternalIdAsync(
        long internalSynchronizationTaskId, CancellationToken cancellationToken = default)
    {
        var generated = 0;
        await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            var query = await _db.AccessRemediationTasks.AsNoTracking().IgnoreQueryFilters()
                .SingleAsync(x => !x.IsDeleted && x.Id == internalSynchronizationTaskId, ct);
            var authority = await ExplicitAccessSynchronizationAuthority.FindAsync(_db, query, ct);
            if (authority is null || query.ApplicationConnectorAccountRecipientId.HasValue
                || query.RemediationType != "GovernedApplicationConnectorAccountRecipientSynchronization")
                throw new InvalidOperationException("La consulta no conserva autoridad para sincronizar una Aplicación sin receptora.");
            var target = authority.Value.Target;
            var person = await _db.Persons.AsNoTracking().IgnoreQueryFilters()
                .SingleAsync(x => !x.IsDeleted && x.Id == query.PersonId, ct);
            var account = await _db.Accounts.AsNoTracking().IgnoreQueryFilters()
                .SingleAsync(x => !x.IsDeleted && x.Id == target.AccountId && x.PersonId == person.Id, ct);
            var connector = await _db.Connectors.AsNoTracking().IgnoreQueryFilters().Include(x => x.TechnicalConnection)
                .SingleAsync(x => !x.IsDeleted && x.Id == target.ConnectorId
                    && x.TechnicalConnectionId == target.TechnicalConnectionId, ct);
            var calculation = await _effectiveAccess.CalculateAsync(person.Id, DateTimeOffset.UtcNow, ct)
                ?? throw new InvalidOperationException("No se pudo comprobar el acceso esperado; no se autoriza revocar por falta de cobertura.");
            var expected = await ResolveExpectedPhysicalAccessForConnectorAsync(calculation, target.BusinessApplicationId,
                account.TechnicalPlatformId, connector.Id, account.Id, TechnicalPermissionOperationTypes.Grant, ct);
            if (expected.HasTargets)
                throw new SataxisExecutionException(AccessRemediationFailureCodes.AccountRecipientRequired,
                    "Falta vincular una Cuenta receptora para el acceso esperado de la Aplicación.",
                    retryable: false,
                    userAction: "Resuelva el vínculo de Cuenta receptora y solicite una nueva sincronización.");
            var scope = authority.Value.Scope;
            var roles = await _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && scope.TechnicalRoleIds.Contains(x.Id)
                    && x.BusinessApplicationId == target.BusinessApplicationId && x.ConnectorId == connector.Id)
                .ToArrayAsync(ct);
            var permissions = await _db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && scope.TechnicalPermissionIds.Contains(x.Id)
                    && x.BusinessApplicationId == target.BusinessApplicationId && x.ConnectorId == connector.Id)
                .ToArrayAsync(ct);
            foreach (var role in roles)
                generated += await AddUnlinkedSynchronizationRevokeAsync(query, person, account, connector,
                    role, null, authority.Value.OriginId, ct) ? 1 : 0;
            foreach (var permission in permissions)
                generated += await AddUnlinkedSynchronizationRevokeAsync(query, person, account, connector,
                    null, permission, authority.Value.OriginId, ct) ? 1 : 0;
        }, cancellationToken);
        return generated;
    }

    private async Task<bool> AddUnlinkedSynchronizationRevokeAsync(
        AccessRemediationTask query, Person person, Account account, Connector connector,
        TechnicalRole? role, TechnicalPermission? permission, long originId, CancellationToken ct)
    {
        var observation = await SynchronizationAccessEvidence.ReadAsync(_db, query, role?.Id, permission?.Id,
            ct, allowRunningQuery: true);
        if (!observation.Valid)
            throw new InvalidOperationException($"No se pudo validar la evidencia del acceso «{role?.Code ?? permission!.Code}»: {observation.Error}");
        if (!observation.Present) return false;
        var roleId = role?.Id;
        var permissionId = permission?.Id;
        var sources = new List<TechnicalAccessAssignmentSourceContext>();
        if (role is not null)
        {
            var assignmentId = await _db.AccountTechnicalRoleAssignments.AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.AccountId == account.Id && x.TechnicalRoleId == role.Id)
                .Select(x => (long?)x.Id).SingleOrDefaultAsync(ct);
            if (assignmentId.HasValue) sources.AddRange(await LoadRoleRevocationSourcesAsync(assignmentId.Value, ct));
        }
        else
        {
            var assignmentId = await _db.AccountTechnicalPermissionAssignments.AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.AccountId == account.Id && x.TechnicalPermissionId == permissionId)
                .Select(x => (long?)x.Id).SingleOrDefaultAsync(ct);
            if (assignmentId.HasValue) sources.AddRange(await LoadPermissionRevocationSourcesAsync(assignmentId.Value, ct));
        }
        var expectedTarget = new ExpectedPhysicalTarget(role is null
            ? TechnicalRoleResolvedKinds.TechnicalPermission : TechnicalRoleResolvedKinds.TechnicalRole,
            roleId ?? permissionId!.Value, sources);
        var policy = role is null
            ? await _governancePolicies.ResolveForTechnicalPermissionAsync(permissionId!.Value, TechnicalPermissionOperationTypes.Revoke, ct)
            : await _governancePolicies.ResolveForTechnicalRoleAsync(role.Id, TechnicalPermissionOperationTypes.Revoke, ct);
        PlannedTechnicalOperation plan;
        if (role is not null)
        {
            var rolePlan = await PlanRoleOperationAsync(role, connector, TechnicalPermissionOperationTypes.Revoke, expectedTarget, ct);
            plan = new(rolePlan.Connector, rolePlan.SnapshotJson, rolePlan.SnapshotHash, rolePlan.CanExecute);
        }
        else
            plan = await PlanPermissionOperationAsync(permission!, connector, TechnicalPermissionOperationTypes.Revoke, expectedTarget, ct);
        var type = role is null ? "GovernedPermissionRevoke" : "GovernedRoleRevoke";
        var reasonContext = OperationReasonContextStorage.Read(query.OperationReasonContextJson);
        var existing = await _db.AccessRemediationTasks.AsNoTracking().IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => !x.IsDeleted && x.PersonId == person.Id && x.AccountId == account.Id
                && x.ConnectorId == connector.Id && x.AccountTechnicalConnectionId == query.AccountTechnicalConnectionId
                && x.BusinessApplicationId == query.BusinessApplicationId && x.ApplicationConnectorAccountRecipientId == null
                && x.TechnicalRoleId == roleId && x.TechnicalPermissionId == permissionId
                && x.RemediationType == type && ActiveTaskStatuses.Contains(x.Status), ct);
        if (existing is not null)
        {
            // La solicitud nueva no altera aprobaciones, definición ni historia de otra tarea activa.
            throw new InvalidOperationException("Ya existe una revocación activa para este acceso. Resuelva esa tarea antes de volver a sincronizarlo.");
        }
        var snapshot = (Json: plan.SnapshotJson, Hash: plan.SnapshotHash);
        if (plan.CanExecute && connector.TechnicalConnection.Type == TechnicalConnectionTypes.GenericOdbc)
        {
            snapshot = await OdbcOperationDestination.FreezeAsync(_db, _secrets, connector, snapshot, ct);
            var destinationEvidence = await SynchronizationAccessEvidence.ReadAsync(_db, query, roleId, permissionId, ct,
                allowRunningQuery: true, requiredOdbcDestination: OdbcOperationDestination.ReadFingerprint(snapshot.Json));
            if (!destinationEvidence.Valid || !destinationEvidence.Present)
                throw new InvalidOperationException(destinationEvidence.Error);
        }
        var task = new AccessRemediationTask
        {
            ApprovalOriginExecutionQueueItemId = originId,
            TaskNumber = $"SYNC-REVOKE-{Guid.NewGuid():N}", RemediationType = type,
            RecommendedAction = role is null ? "Revocar el Permiso Técnico observado de la Cuenta" : "Revocar el Rol Técnico observado de la Cuenta",
            PersonId = person.Id, AccountId = account.Id, TechnicalPlatformId = account.TechnicalPlatformId,
            BusinessApplicationId = query.BusinessApplicationId, ConnectorId = connector.Id,
            AccountTechnicalConnectionId = query.AccountTechnicalConnectionId,
            TechnicalRoleId = roleId, TechnicalPermissionId = permissionId,
            EffectiveOperationSnapshotJson = snapshot.Json, EffectiveOperationHash = snapshot.Hash,
            AssignmentSourcesSnapshotJson = JsonSerializer.Serialize(sources),
            Justification = query.Justification, Comment = query.Comment,
            OperationReasonContextJson = reasonContext is null ? string.Empty
                : OperationReasonContextStorage.Write(reasonContext with { Required = policy.RequiresJustification }),
            IsAutomatic = plan.CanExecute, IsDryRunOnly = !plan.CanExecute,
            Status = ResolveInitialTaskStatus(plan.CanExecute, policy.RequiredApprovalCount)
        };
        ApplyGovernance(task, policy);
        task.AllowRequesterSelfApproval = await AccessRemediationApprovalPolicy.ReadRequesterSelfApprovalAsync(_db, ct);
        _db.AccessRemediationTasks.Add(task);
        await _db.SaveChangesAsync(ct);
        await AccessRemediationTaskOriginRecorder.RecordAsync(_db, task, originId, ct);
        await _automaticRemediation.TryQueueAsync(task, ExplicitSynchronizationSource, ct,
            shouldResolveUndecided: true, originExecutionQueueItemId: originId);
        return true;
    }
}
