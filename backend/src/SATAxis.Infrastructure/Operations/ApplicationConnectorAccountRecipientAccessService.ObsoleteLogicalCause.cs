using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class ApplicationConnectorAccountRecipientAccessService
{
    private async Task CloseObsoleteLogicalAccountCauseAsync(ExecutionQueueItem registration,
        FormalLogicalAccountCause cause, CancellationToken ct, EffectiveAccessCalculation? current = null)
    {
        var continuationId = FormalLogicalAccountCause.ContinuationId(registration.PublicId);
        if (!await ExecutionQueueDependencyQuery.ReadCommitted(_db).AnyAsync(row => row.PublicId == continuationId, ct))
        {
            var now = DateTimeOffset.UtcNow;
            _db.ExecutionQueueItems.Add(new ExecutionQueueItem
            {
                PublicId = continuationId, QueueName = ExecutionQueueNames.IamAccess,
                JobType = ExecutionQueueTypes.AccessModelReconciliation, OperationType = ExecutionOperationTypes.Grant,
                OperationVersion = FormalLogicalAccountCause.Version, RequestSource = FormalLogicalAccountCause.ContinuationSource,
                EntityType = nameof(Person), EntityId = cause.PersonId, ParentExecutionQueueItemId = registration.Id,
                RequestedBySysUserId = registration.RequestedBySysUserId, CorrelationId = registration.CorrelationId,
                Status = ExecutionQueueStatuses.Completed, StartedAt = now, FinishedAt = now,
                ProgressPercent = 100, ProgressCurrent = 1, ProgressTotal = 1,
                ProgressMessage = "La causa dejó de justificar acceso. Se cerró su continuación sin preparar una Cuenta ni otorgar permisos.",
                ResultJson = new PolicyAccessReconciliationCheckpoint(nameof(Person), cause.PersonId,
                    new Dictionary<long, PolicyAccessReconciliationScope> { [cause.PersonId] = PolicyAccessReconciliationScope.Empty }).Write("{}")
            });
            await _db.SaveChangesAsync(ct);
        }
        if ((await FormalLogicalAccountCause.ReadPendingAsync(_db, cause.PersonId, cause.RelationshipId, ct)).Length > 0) return;
        var target = await _db.BusinessApplicationConnectors.IgnoreQueryFilters().AsNoTracking().Where(row => row.Id == cause.RelationshipId)
            .Select(row => new { row.BusinessApplicationId, row.ConnectorId, row.Connector.TechnicalConnection.TechnicalPlatformId }).SingleOrDefaultAsync(ct);
        if (target is null) return;
        current ??= await _effectiveAccess.CalculateAsync(cause.PersonId, DateTimeOffset.UtcNow, ct);
        if (current is not null && (await ResolveExpectedPhysicalAccessForConnectorAsync(current, target.BusinessApplicationId,
            target.TechnicalPlatformId, target.ConnectorId, null, TechnicalPermissionOperationTypes.Grant, ct)).HasTargets) return;
        var incidents = await _db.AccessDeviations.Where(row => row.PersonId == cause.PersonId
            && row.BusinessApplicationConnectorId == cause.RelationshipId && !row.IsDeleted).ToArrayAsync(ct);
        CloseRecipientAccountDeviations(incidents, cause.RelationshipId,
            "La causa de la necesidad de Cuenta terminó y el destino ya no tiene acceso esperado vigente. No acredita ausencia física.", DateTimeOffset.UtcNow);
        await _db.SaveChangesAsync(ct);
        foreach (var incident in incidents)
            await LogicalAccountRequirementNotice.CaptureAsync(_db, incident, ct);
    }

    private async Task CloseObsoleteLogicalAccountCausesForReturnAsync(long personId,
        UnappliedFormalReturnCompensation.UnappliedReturnAccess skipped, EffectiveAccessCalculation current, CancellationToken ct)
    {
        var permissions = await _db.TechnicalPermissions.AsNoTracking().Where(row => skipped.PermissionIds.Contains(row.Id))
            .Select(row => new { row.BusinessApplicationId, row.ConnectorId }).ToArrayAsync(ct);
        var roles = await _db.TechnicalRoles.AsNoTracking().Where(row => skipped.RoleIds.Contains(row.Id)
            && row.BusinessApplicationId.HasValue && row.ConnectorId.HasValue)
            .Select(row => new { BusinessApplicationId = row.BusinessApplicationId!.Value, ConnectorId = row.ConnectorId!.Value }).ToArrayAsync(ct);
        foreach (var target in permissions.Concat(roles).Distinct())
        {
            var relationshipId = await _db.BusinessApplicationConnectors.Where(row => row.BusinessApplicationId == target.BusinessApplicationId
                && row.ConnectorId == target.ConnectorId).Select(row => row.Id).SingleAsync(ct);
            foreach (var registration in (await FormalLogicalAccountCause.ReadPendingAsync(_db, personId, relationshipId, ct))
                .Where(row => row.ParentExecutionQueueItemId == skipped.SourceExecutionQueueItemId))
            {
                var cause = FormalLogicalAccountCause.Read(registration);
                var origin = await ExecutionQueueDependencyQuery.ReadCommittedForIds(_db, [skipped.SourceExecutionQueueItemId])
                    .AsNoTracking().SingleAsync(ct);
                if (!(await cause.ReadEffectiveScopeAsync(_db, origin, null, ct)).HasTechnicalTargets)
                    await CloseObsoleteLogicalAccountCauseAsync(registration, cause, ct, current);
            }
        }
    }
}
