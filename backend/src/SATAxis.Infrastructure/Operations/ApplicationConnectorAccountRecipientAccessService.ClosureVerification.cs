using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class ApplicationConnectorAccountRecipientAccessService
{
    private async Task QueueRecipientClosureVerificationAsync(ApplicationConnectorAccountRecipient link, Account account,
        BusinessApplicationConnector target, AccountTechnicalConnection relation, Connector connector,
        IReadOnlyDictionary<long, TechnicalAccessResource> resources,
        IReadOnlyList<long> roles, IReadOnlyList<long> permissions, CancellationToken ct, long? reviewOriginId = null)
    {
        if (_executionQueue is null) return;
        var causes = new[] { "GovernedRoleRevoke", "GovernedPermissionRevoke",
            "GovernedApplicationConnectorAccountRecipientSynchronization" };
        var cause = await _db.AccessRemediationTasks.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && !x.IsDryRunOnly && x.ApplicationConnectorAccountRecipientId == link.Id
                && x.AccountId == account.Id && x.PersonId == link.PersonId && x.ConnectorId == target.ConnectorId
                && x.BusinessApplicationId == target.BusinessApplicationId && x.AccountTechnicalConnectionId == link.AccountTechnicalConnectionId
                && x.Status == AccessRemediationStatuses.Verified && causes.Contains(x.RemediationType))
            .OrderByDescending(x => x.VerifiedAt).ThenByDescending(x => x.Id).FirstOrDefaultAsync(ct);
        // Una preparación vacía sin una causa de cierre no inicia consultas.
        var review = reviewOriginId.HasValue
            ? await AccountRecipientRetentionReviewService.AuthorizedOriginAsync(_db, reviewOriginId.Value, link.Id, target.ConnectorId, ct)
            : null;
        if (cause is null && review is null) return;
        var causeId = cause?.Id;
        var causePublicId = review?.PublicId ?? cause!.PublicId;
        var parent = await _db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.EntityType == nameof(AccessRemediationTask) && x.EntityId == causeId
                && x.JobType == ExecutionQueueTypes.AccessRemediationExecution)
            .OrderByDescending(x => x.Id).Select(x => new { x.Id, x.Status }).FirstOrDefaultAsync(ct);
        // Una tarea de acceso verificada puede conservar una ejecución fallida.
        // No crear una consulta que quedaría bloqueada para siempre por ese padre.
        if (review is null && parent is not null && parent.Status != ExecutionQueueStatuses.Completed) return;
        var parentId = review?.Id ?? parent?.Id;
        var resource = AccessRemediationQueueResources.ForConnection(link.AccountTechnicalConnectionId);
        var version = JsonSerializer.Serialize(new
        {
            relation.ExternalAccountId, relation.ExternalAccountIdType, relation.ExternalScope,
            connector.CreatedAt, connector.UpdatedAt,
            connectionCreatedAt = connector.TechnicalConnection.CreatedAt, connectionUpdatedAt = connector.TechnicalConnection.UpdatedAt,
            resources = resources.Values.OrderBy(x => x.Id).Select(x => new
            {
                x.Id, x.ExternalReference, x.ExternalReferenceType, x.ExternalScope, x.ResourcePath,
                x.ResolvedExternalReference, x.ResolvedExternalReferenceType, x.ResolvedResourcePath
            })
        });
        var roleIds = roles.Distinct().Order().ToArray();
        var permissionIds = permissions.Distinct().Order().ToArray();
        if (roleIds.Length + permissionIds.Length == 0) return;
        var key = JsonSerializer.Serialize(new { causeId = causePublicId, recipientId = link.Id, roleIds, permissionIds, version });
        var number = "CIERRE-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..32];
        // Idempotencia por causa, vínculo y conjunto de destinos. Un fallo o cancelación
        // conserva su historia; completar otro trabajo no crea un bucle.
        if (await _db.AccessRemediationTasks.IgnoreQueryFilters().AnyAsync(x => x.TaskNumber == number, ct)) return;
        var task = new AccessRemediationTask
        {
            TaskNumber = number, RemediationType = AccessRemediationTypes.RecipientClosureVerification,
            RecommendedAction = "Consulta física para completar el retiro del vínculo",
            PersonId = link.PersonId, AccountId = account.Id, TechnicalPlatformId = account.TechnicalPlatformId,
            BusinessApplicationId = target.BusinessApplicationId, ConnectorId = target.ConnectorId,
            AccountTechnicalConnectionId = link.AccountTechnicalConnectionId, ApplicationConnectorAccountRecipientId = link.Id,
            TechnicalRoleId = roleIds.Length == 1 && permissionIds.Length == 0 ? roleIds[0] : null,
            TechnicalPermissionId = permissionIds.Length == 1 && roleIds.Length == 0 ? permissionIds[0] : null,
            Status = AccessRemediationStatuses.PendingExecution, IsAutomatic = true, IsDryRunOnly = false,
            Justification = cause?.Justification ?? "Revisión de vínculos existentes solicitada al cambiar la configuración.",
            OperationReasonContextJson = cause?.OperationReasonContextJson ?? "{}",
            Comment = $"Verificación automática de {roleIds.Length + permissionIds.Length} destinos pendientes antes de retirar el vínculo por fin de necesidad."
        };
        _db.AccessRemediationTasks.Add(task);
        await _db.SaveChangesAsync(ct);
        await _executionQueue.EnqueueAsync(new(ExecutionQueueTypes.AccessRemediationExecution,
            QueueName: ExecutionQueueNames.IamAccess,
            PayloadJson: JsonSerializer.Serialize(new { accessRemediationTaskId = task.Id, isDryRun = false }),
            RequestSource: "SATAxis.VerificacionCierreReceptor", EntityType: nameof(AccessRemediationTask),
            InternalEntityId: task.Id, MaxAttempts: 1, InternalParentExecutionQueueItemId: parentId,
            OperationType: ExecutionOperationTypes.Query, Resources: [new(resource.ResourceKey, resource.SafeDescription)]), ct);
        var queue = await _db.ExecutionQueueItems.SingleAsync(x => !x.IsDeleted
            && x.EntityType == nameof(AccessRemediationTask) && x.EntityId == task.Id, ct);
        var scope = new PolicyAccessReconciliationScope([], roleIds, permissionIds,
            AccountIds: [account.Id], GrantTechnicalRoleIds: [], GrantTechnicalPermissionIds: [],
            SynchronizationTargets: [new(account.Id, relation.Id, relation.TechnicalConnectionId,
                connector.Id, target.BusinessApplicationId, link.Id)]);
        queue.ResultJson = new PolicyAccessReconciliationCheckpoint(nameof(AccessRemediationTask), task.Id,
            new Dictionary<long, PolicyAccessReconciliationScope> { [link.PersonId] = scope }).Write(queue.ResultJson);
        await _db.SaveChangesAsync(ct);
        await AccessRemediationTaskOriginRecorder.RecordAsync(_db, task, queue.Id, ct);
        await _audit.WriteAsync("RecipientClosureVerificationQueued", nameof(AccessRemediationTask), task.PublicId,
            newValues: new { causeTaskId = causePublicId, recipientId = link.Id,
                technicalRoleIds = roleIds, technicalPermissionIds = permissionIds },
            cancellationToken: ct, module: "IAM", category: "Gobierno de accesos",
            message: "Se encoló una única tarea para consultar los destinos sin evidencia suficiente antes de retirar el vínculo.");
    }
}
