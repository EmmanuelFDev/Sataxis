using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Access;
using SATAxis.Application.Configuration;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using RuntimeCommand = SATAxis.Infrastructure.Services.AccessImpactService.TechnicalAccessRuntimeCommand;

namespace SATAxis.Infrastructure.Services;

public sealed partial class AccessRemediationTaskService
{
    public async Task<AccessRemediationTask?> RecalculateAsync(Guid id, string comment, CancellationToken cancellationToken = default)
    {
        var task = await _db.AccessRemediationTasks.SingleOrDefaultAsync(x => x.PublicId == id, cancellationToken);
        if (task is null) return null;

        await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            var reasonMode = await OperationReasonPolicyResolver.ResolveGeneralAsync(_db, ct);
            var recalculationReason = OperationReasonRules.NormalizeAndValidate(comment, reasonMode);
            // Sólo se reserva la definición de negocio. La cola se consulta con READCOMMITTED:
            // no puede retener bloqueos que necesite el heartbeat de otro trabajo.
            if (_db.Database.IsSqlServer())
                await _db.AccessRemediationTasks.FromSqlInterpolated(
                    $"SELECT * FROM sataxis.AccessRemediationTask WITH (UPDLOCK, HOLDLOCK) WHERE Id = {task.Id}")
                    .IgnoreQueryFilters().AsNoTracking().SingleAsync(ct);
            await _db.Entry(task).ReloadAsync(ct);
            EnsureStatus(task, "recalcular", AccessRemediationStatuses.Created);
            if (task.IsDeleted || task.ExecutedAt.HasValue || task.VerifiedAt.HasValue
                || task.RemediationType is not ("GovernedPermissionGrant" or "GovernedPermissionRevoke" or "GovernedRoleGrant" or "GovernedRoleRevoke")
                || task.TechnicalPermissionId.HasValue == task.TechnicalRoleId.HasValue)
                throw new InvalidOperationException("Sólo pueden recalcularse operaciones técnicas solicitadas y todavía no ejecutadas.");
            if (await ExecutionQueueDependencyQuery.ReadCommitted(_db).IgnoreQueryFilters().AsNoTracking()
                .AnyAsync(q => q.EntityType == nameof(AccessRemediationTask) && q.EntityId == task.Id
                    && (q.StartedAt != null || q.Attempts > 0 || !q.IsDeleted && (q.Status == ExecutionQueueStatuses.Queued
                        || q.Status == ExecutionQueueStatuses.Scheduled || q.Status == ExecutionQueueStatuses.Running
                        || q.Status == ExecutionQueueStatuses.Retry || q.Status == ExecutionQueueStatuses.Paused)), ct))
                throw new InvalidOperationException("La operación ya tiene una ejecución reservada o histórica; no se puede reemplazar su plan.");

            var operation = task.RemediationType.EndsWith("Revoke", StringComparison.Ordinal) ? "Revoke" : "Grant";
            var connector = await LoadActiveConnectorAsync(task.ConnectorId
                ?? throw new InvalidOperationException("La operación no identifica su Conector."), ct);
            var connectorOperations = await LoadConnectorOperationsAsync(connector.Id, ct);
            Func<string, RuntimeCommand?> Command;
            EffectiveAccessGovernancePolicyDto policy;
            if (task.TechnicalPermissionId is long permissionId)
            {
                var permission = await _db.TechnicalPermissions.AsNoTracking().SingleAsync(x => x.Id == permissionId, ct);
                if (permission.ConnectorId != connector.Id || permission.BusinessApplicationId != task.BusinessApplicationId)
                    throw new InvalidOperationException("El destino del Permiso cambió; debe sincronizarse su alcance antes de recalcular.");
                var operations = await _db.TechnicalPermissionOperations.AsNoTracking()
                    .Where(x => x.TechnicalPermissionId == permissionId && x.Status == "Active").ToArrayAsync(ct);
                Command = type => AccessImpactService.BuildRuntimeCommand(permission, operations, type, connector, connectorOperations);
                policy = await _governancePolicies.ResolveForTechnicalPermissionAsync(permissionId, operation, ct);
            }
            else
            {
                var roleId = task.TechnicalRoleId!.Value;
                var role = await _db.TechnicalRoles.AsNoTracking().SingleAsync(x => x.Id == roleId, ct);
                if (role.ConnectorId != connector.Id || role.BusinessApplicationId != task.BusinessApplicationId
                    || role.MaterializationMode != TechnicalRoleMaterializationModes.PlatformEntitlement)
                    throw new InvalidOperationException("El destino del Rol cambió; debe sincronizarse su alcance antes de recalcular.");
                var operations = await _db.TechnicalRoleOperations.AsNoTracking()
                    .Where(x => x.TechnicalRoleId == roleId && x.Status == "Active").ToArrayAsync(ct);
                Command = type => AccessImpactService.BuildRuntimeCommand(role, operations, type, connector, connectorOperations);
                policy = await _governancePolicies.ResolveForTechnicalRoleAsync(roleId, operation, ct);
            }
            if (connector.TechnicalConnection.TechnicalPlatformId != task.TechnicalPlatformId)
                throw new InvalidOperationException("La Plataforma del Conector cambió; no se puede trasladar la operación a otro destino.");

            var command = Command(operation);
            var independent = AccessImpactService.RequiresIndependentPermissionVerification(connector);
            var query = independent ? Command("Query") : null;
            var verification = independent ? Command("Verify") : null;
            var canExecute = command is not null && IsProductiveAutomaticCommand(connector, command, operation)
                && (!independent || IsProductiveAutomaticCommand(connector, query, "Query")
                    && IsProductiveAutomaticCommand(connector, verification, "Verify"))
                && connector.SupportsRemediation && !connector.ReadOnlyMode;
            var snapshot = AccessImpactService.BuildEffectiveOperationSnapshot(command, operation, query, verification,
                independent ? Command("Rollback") : null, independent);
            // La configuración del comando cambia; las raíces, rutas y población autorizadas
            // del plan anterior permanecen congeladas y el Worker las vuelve a validar.
            var previous = JsonNode.Parse(task.EffectiveOperationSnapshotJson) as JsonObject
                ?? throw new InvalidOperationException("La operación no conserva un plan válido para recalcular.");
            if (previous.ContainsKey("RoleResolution")) previous["EffectiveOperation"] = JsonNode.Parse(snapshot.Json);
            else previous = JsonNode.Parse(snapshot.Json)!.AsObject();
            var json = previous.ToJsonString();
            var current = OdbcOperationDestination.Preserve(task.EffectiveOperationSnapshotJson,
                (json, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json)))));
            if (canExecute && OdbcOperationDestination.ReadFingerprint(current.Json) is null)
                current = await OdbcOperationDestination.FreezeAsync(_db, _secrets, connector, current, ct);
            (json, var hash) = current;
            var previousHash = task.EffectiveOperationHash;
            var selfApproval = await AccessRemediationApprovalPolicy.ReadRequesterSelfApprovalAsync(_db, ct);
            var currentWorkflow = await _db.ApprovalWorkflows.AsNoTracking().SingleOrDefaultAsync(workflow =>
                workflow.SourceType == "Access" && workflow.SourceId == task.PublicId && workflow.IsCurrent, ct);
            var frozenContext = OperationReasonContextStorage.Read(task.OperationReasonContextJson);
            var frozenLevels = currentWorkflow?.Levels ?? frozenContext?.DeferredApprovalLevels;
            var contextual = currentWorkflow?.Resolution is not null || frozenContext?.DeferredApprovalResolution is not null;
            var configuredCount = frozenLevels?.Count ?? task.RequiredApprovalCount;
            var changed = !AccessOperationAuthorization.HasSameIntent(task.EffectiveOperationSnapshotJson, json)
                || configuredCount != policy.RequiredApprovalCount
                || task.GovernancePolicyIds != string.Join(",", policy.PolicyIds)
                || task.RequiresJustification != policy.RequiresJustification || task.RequiresEvidence != policy.RequiresEvidence
                || task.AllowRequesterSelfApproval != selfApproval
                || frozenLevels is not null && !ApprovalPolicyFlowValidation.SameLevels(frozenLevels, policy.ApprovalLevels ?? []);
            if (contextual && changed)
                throw new InvalidOperationException("Cambió el comando o su política. Si el destino y la operación siguen vigentes, reevalúe los aprobadores desde el detalle.");
            if (changed)
            {
                await ApprovalWorkflowPersistence.SupersedeAsync(_db, "Access", task.PublicId, ct);
                var approvals = await _db.AccessRemediationApprovals.Where(x => x.AccessRemediationTaskId == task.Id).ToArrayAsync(ct);
                foreach (var approval in approvals) { approval.IsDeleted = true; approval.DeletedAt = DateTimeOffset.UtcNow; }
                task.ApprovalCount = 0;
                // La decisión persistida conserva su modo; no se sustituye por el parámetro global.
                var decision = WorkerDispatchMetadata.Read(task.WorkerDispatchMetadataJson);
                task.WorkerDispatchMetadataJson = decision is null ? "{}" : WorkerDispatchMetadata.Serialize(
                    WorkerDispatchMetadata.Create(WorkerDispatchGroups.TechnicalAccessChange, decision.Mode,
                        policy.RequiredApprovalCount > 0 || decision.Mode != WorkerDispatchModes.Manual
                            ? WorkerDispatchStatuses.PendingApproval : WorkerDispatchStatuses.WaitingManual,
                        string.Empty, policy.EffectivePolicyName, 0, policy.RequiredApprovalCount));
            }
            task.EffectiveOperationSnapshotJson = json;
            task.EffectiveOperationHash = hash;
            task.GovernancePolicyIds = string.Join(",", policy.PolicyIds);
            task.EffectiveGovernancePolicyName = policy.EffectivePolicyName;
            if (!contextual) task.RequiredApprovalCount = policy.RequiredApprovalCount;
            task.ApprovalLevelsForNewWorkflow = policy.ApprovalLevels?.ToList();
            task.RequiresJustification = policy.RequiresJustification;
            task.RequiresEvidence = policy.RequiresEvidence;
            task.AllowRequesterSelfApproval = selfApproval;
            task.IsAutomatic = canExecute;
            task.IsDryRunOnly = !task.IsAutomatic;
            var blockReason = (currentWorkflow?.Resolution ?? frozenContext?.DeferredApprovalResolution)?.BlockReason;
            task.Status = !task.IsAutomatic || blockReason is not null || AccessRemediationReasonPending.IsPending(task, frozenContext)
                ? AccessRemediationStatuses.Created
                : task.RequiredApprovalCount > task.ApprovalCount ? AccessRemediationStatuses.PendingApproval
                : AccessRemediationStatuses.PendingExecution;
            task.ErrorMessage = blockReason
                ?? (task.IsAutomatic ? string.Empty : "La configuración vigente todavía no permite ejecutar esta operación.");
            task.UpdatedAt = DateTimeOffset.UtcNow;
            await _db.SaveChangesAsync(ct);
            await _audit.WriteCapturedOperationReasonAsync("RemediationRecalculated", nameof(AccessRemediationTask), task.PublicId,
                oldValues: new { EffectiveOperationHash = previousHash },
                newValues: new { task.Status, task.EffectiveOperationHash, task.IsAutomatic, task.RequiredApprovalCount,
                    AuthorizationPreserved = !changed },
                justification: recalculationReason ?? string.Empty, required: reasonMode == OperationReasonMode.Required,
                cancellationToken: ct, module: "IAM", category: "Remediación",
                message: "Se recalculó la operación con la configuración vigente conservando su destino.");
            return true;
        }, cancellationToken);

        // Publicar en la cola sólo después del commit: no se espera al Worker ni a la plataforma.
        var origin = await ExplicitAccessSynchronizationAuthority.FindAsync(_db, task, cancellationToken);
        await _automaticRemediation.TryQueueAsync(task, "AccessRemediation.Recalculation", cancellationToken,
            shouldResolveUndecided: true, originExecutionQueueItemId: origin?.OriginId);
        return task;
    }
}
