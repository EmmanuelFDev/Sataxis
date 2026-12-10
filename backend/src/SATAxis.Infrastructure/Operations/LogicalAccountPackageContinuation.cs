using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

internal static class LogicalAccountPackageContinuation
{
    internal const string Source = "SATAxis.LogicalAccountPackageContinuation";

    internal static async Task<bool> PrepareAsync(SataxisDbContext db, ExecutionQueueItem origin, ExecutionQueueItem registration,
        FormalLogicalAccountCause cause, PolicyAccessReconciliationScope pair, Account account,
        ApplicationConnectorAccountRecipient link, string reason, OperationReasonContext? context, CancellationToken ct)
    {
        await ScheduledLogicalAccountPreparation.RecordRecipientAsync(db, origin, registration.PublicId, cause.PersonId,
            cause.RelationshipId, cause.ConnectorId, cause.ConnectionId, link.Id, link.AccountTechnicalConnectionId, account,
            pair.TechnicalRoleIds.ToArray(), pair.TechnicalPermissionIds.ToArray(), ct);
        var whole = await ReadOriginalScopeAsync(db, origin, cause.PersonId, ct);
        if (!whole.HasTechnicalTargets || (await new TechnicalRolePackagePreflightService(db)
                .ValidateFrozenScopeAsync(cause.PersonId, whole, false, ct)).Count > 0) return false;
        var key = Id(origin, cause.PersonId);
        if (await ExecutionQueueDependencyQuery.ReadCommitted(db).AnyAsync(item => item.PublicId == key, ct)) return true;
        var continuation = new ExecutionQueueItem
        {
            PublicId = key, RequestSource = Source, QueueName = ExecutionQueueNames.IamAccess,
            JobType = ExecutionQueueTypes.AccessModelReconciliation, OperationType = ExecutionOperationTypes.UpdateAttributes,
            OperationVersion = FormalLogicalAccountCause.Version,
            EntityType = nameof(Person), EntityId = cause.PersonId, ParentExecutionQueueItemId = origin.Id,
            RequestedBySysUserId = origin.RequestedBySysUserId, CorrelationId = origin.CorrelationId,
            Status = ExecutionQueueStatuses.Queued, AvailableAt = DateTimeOffset.UtcNow, MaxAttempts = 3,
            ProgressMessage = "Paquete listo para reevaluar todos sus destinos autorizados.",
            PayloadJson = JsonSerializer.Serialize(new
            {
                entityType = nameof(Person), entityId = cause.PersonId, personIds = new[] { cause.PersonId },
                execute = true, dryRun = false, reason, reasonContext = context
            }, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
            ResultJson = new PolicyAccessReconciliationCheckpoint(nameof(Person), cause.PersonId,
                new Dictionary<long, PolicyAccessReconciliationScope> { [cause.PersonId] = whole }).Write("{}")
        };
        await ExecutionQueueModelRegistration.RegisterNewAsync(db, continuation, [cause.PersonId], null, "{}", ct);
        return true;
    }

    internal static async Task<PolicyAccessReconciliationScope> ReadScopeAsync(SataxisDbContext db, ExecutionQueueItem continuation,
        long personId, CancellationToken ct)
    {
        if (continuation.JobType != ExecutionQueueTypes.AccessModelReconciliation || continuation.EntityType != nameof(Person)
            || continuation.EntityId != personId || continuation.OperationVersion != FormalLogicalAccountCause.Version
            || continuation.ParentExecutionQueueItemId is not long originId)
            throw new InvalidOperationException("La continuación del paquete no identifica la causa y la Identidad originales.");
        if (continuation.Status is ExecutionQueueStatuses.Cancelled or ExecutionQueueStatuses.Rejected)
            return PolicyAccessReconciliationScope.Empty;
        var parent = await ExecutionQueueDependencyQuery.ReadCommittedForIds(db, [originId]).AsNoTracking()
            .SingleAsync(item => !item.IsDeleted, ct);
        if (continuation.PublicId != Id(parent, personId))
            throw new InvalidOperationException("La continuación no coincide con la autoridad original del paquete.");
        return await ReadOriginalScopeAsync(db, parent, personId, ct);
    }

    private static async Task<PolicyAccessReconciliationScope> ReadOriginalScopeAsync(SataxisDbContext db, ExecutionQueueItem origin,
        long personId, CancellationToken ct)
    {
        if (origin.Status is not (ExecutionQueueStatuses.Completed or ExecutionQueueStatuses.Failed)
            || FormalLogicalAccountCause.ReadAssignmentType(origin) is not { } type)
            return PolicyAccessReconciliationScope.Empty;
        var checkpoint = await ModelReconciliationCheckpointReader.ReadAsync(db, origin, ct);
        if (checkpoint is null || !checkpoint.PersonScopes.TryGetValue(personId, out var original))
            return PolicyAccessReconciliationScope.Empty;
        var current = await new LogicalAccountRequirementPlanner(db)
            .ReadCurrentAssignmentGrantTargetsAsync(personId, type, origin.EntityId!.Value, DateTimeOffset.UtcNow, ct);
        var grantRoles = original.GrantTechnicalRoleIds ?? original.TechnicalRoleIds;
        var grantPermissions = original.GrantTechnicalPermissionIds ?? original.TechnicalPermissionIds;
        if (!current.HasTechnicalTargets || grantRoles.Except(current.TechnicalRoleIds).Any()
            || grantPermissions.Except(current.TechnicalPermissionIds).Any())
            return PolicyAccessReconciliationScope.Empty;
        var result = await ModelReconciliationCheckpointReader.ReadResultAsync(db, origin, ct);
        await TemporalAccessDestinationBinding.RequireUnchangedAsync(db, result, original, ct, "continuación de paquete de acceso");
        return await ScheduledLogicalAccountPreparation.ReadPreparedScopeAsync(db, origin, personId, original, ct);
    }

    private static Guid Id(ExecutionQueueItem origin, long personId)
        => FormalLogicalAccountCause.StableId(Source, origin.PublicId, personId.ToString(CultureInfo.InvariantCulture));
}
