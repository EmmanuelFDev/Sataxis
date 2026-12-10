using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class ApplicationConnectorAccountRecipientAccessService
{
    private async Task<Guid[]> ReadLogicalAccountCauseIdsAsync(long personId, long relationshipId, CancellationToken ct)
        => (await FormalLogicalAccountCause.ReadPendingAsync(_db, personId, relationshipId, ct))
            .Select(item => item.PublicId).Order().ToArray();

    private async Task<bool> HasPendingLogicalAccountCauseAsync(long personId, long relationshipId, CancellationToken ct)
        => (await FormalLogicalAccountCause.ReadPendingAsync(_db, personId, relationshipId, ct)).Length > 0;

    private async Task<bool> ContinueFormalLogicalAccountAsync(Person person, Account account,
        ApplicationConnectorAccountRecipient link, long? resolutionTaskId, string resolutionReason,
        OperationReasonContext resolutionContext, CancellationToken ct)
    {
        var registrations = await FormalLogicalAccountCause.ReadPendingAsync(_db, person.Id, link.BusinessApplicationConnectorId, ct);
        foreach (var registration in registrations)
        {
            var continuationId = FormalLogicalAccountCause.ContinuationId(registration.PublicId);
            if (await ExecutionQueueDependencyQuery.ReadCommitted(_db).IgnoreQueryFilters().AnyAsync(item => item.PublicId == continuationId, ct))
                continue;
            var cause = FormalLogicalAccountCause.Read(registration);
            if (cause.PersonId != person.Id || cause.RelationshipId != link.BusinessApplicationConnectorId
                || cause.ConnectorId != link.AccountTechnicalConnection.ConnectorId
                || cause.ConnectionId != link.AccountTechnicalConnection.TechnicalConnectionId)
                throw new InvalidOperationException("El receptor seleccionado cambió respecto del destino conservado por la necesidad de Cuenta.");
            var origin = await ExecutionQueueDependencyQuery.ReadCommittedForIds(_db, [registration.ParentExecutionQueueItemId!.Value])
                .AsNoTracking().SingleOrDefaultAsync(item => !item.IsDeleted, ct)
                ?? throw new InvalidOperationException("La necesidad de Cuenta perdió la operación de origen.");
            var scope = await cause.ReadEffectiveScopeAsync(_db, origin, account.Id, ct);
            var originReason = OperationReasonContextStorage.ReadReason(origin.PayloadJson).Trim();
            var reason = string.IsNullOrEmpty(originReason) ? resolutionReason : originReason;
            var reasonContext = string.IsNullOrEmpty(originReason) ? resolutionContext
                : await OperationReasonContextStorage.FromOriginAsync(_db, origin.Id, originReason, required: false, ct);
            var readyPackage = cause.RequiresPackage && scope.HasTechnicalTargets
                && await LogicalAccountPackageContinuation.PrepareAsync(_db, origin, registration, cause, scope,
                    account, link, reason, reasonContext, ct);
            if (!cause.RequiresPackage && scope.HasTechnicalTargets && PersonIntegralAccountRoutes.ReadGroupId(origin).HasValue)
                await ScheduledLogicalAccountPreparation.RecordRecipientAsync(_db, origin, registration.PublicId, cause.PersonId,
                    cause.RelationshipId, cause.ConnectorId, cause.ConnectionId, link.Id, link.AccountTechnicalConnectionId,
                    account, scope.TechnicalRoleIds.ToArray(), scope.TechnicalPermissionIds.ToArray(), ct);
            var now = DateTimeOffset.UtcNow;
            var continuation = new ExecutionQueueItem
            {
                PublicId = continuationId,
                QueueName = ExecutionQueueNames.IamAccess,
                JobType = ExecutionQueueTypes.AccessModelReconciliation,
                OperationType = ExecutionOperationTypes.Grant,
                OperationVersion = FormalLogicalAccountCause.Version,
                RequestSource = FormalLogicalAccountCause.ContinuationSource,
                ParentExecutionQueueItemId = registration.Id,
                EntityType = nameof(Person), EntityId = person.Id,
                RequestedBySysUserId = origin.RequestedBySysUserId,
                Status = ExecutionQueueStatuses.Completed,
                StartedAt = now, FinishedAt = now, ProgressPercent = 100, ProgressCurrent = 1, ProgressTotal = 1,
                ProgressMessage = !scope.HasTechnicalTargets ? "La causa dejó de justificar acceso. Se cerró su continuación sin otorgamientos."
                    : !cause.RequiresPackage || readyPackage ? "Se planificó la continuación de acceso para la Cuenta seleccionada."
                    : "Cuenta preparada. El paquete de acceso sigue pendiente hasta que todos sus destinos estén disponibles.",
                PayloadJson = JsonSerializer.Serialize(new
                {
                    reason, reasonContext, resolutionReason, resolutionContext, resolutionTaskId
                }, new JsonSerializerOptions(JsonSerializerDefaults.Web))
            };
            var checkpoint = new PolicyAccessReconciliationCheckpoint(nameof(Person), person.Id,
                new Dictionary<long, PolicyAccessReconciliationScope> { [person.Id] = cause.RequiresPackage ? PolicyAccessReconciliationScope.Empty : scope });
            continuation.ResultJson = checkpoint.Write("{}");
            _db.ExecutionQueueItems.Add(continuation);
            await _db.SaveChangesAsync(ct);
            var generated = scope.HasTechnicalTargets && !cause.RequiresPackage ? await GenerateTasksAsync(person, account, link, reason, ct,
                originExecutionQueueItemId: continuation.Id,
                reconciliationScope: new(scope.TechnicalRoleIds.ToArray(), scope.TechnicalPermissionIds.ToArray(),
                    scope.GrantTechnicalRoleIds, scope.GrantTechnicalPermissionIds),
                removalCandidates: new([], []), reasonContext: reasonContext) : 0;
            continuation.ResultJson = checkpoint.Write(JsonSerializer.Serialize(new { generated, message = continuation.ProgressMessage }));
        }
        return registrations.Length > 0;
    }
}
