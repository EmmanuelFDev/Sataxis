using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

internal static class TechnicalAccessExpirationRegistration
{
    internal const string Source = "SATAxis.TechnicalAccessExpiration";
    internal const string Entity = "TechnicalAccessExpiration";

    internal static async Task<ExecutionQueueItem> RecordAsync(SataxisDbContext db, long personId, long accountId,
        PolicyAccessReconciliationScope scope, DateTimeOffset now, CancellationToken ct)
    {
        if (scope.ExpiredRoleSourceIds.Count + scope.ExpiredPermissionSourceIds.Count == 0)
            throw new InvalidOperationException("El vencimiento técnico no conserva las fuentes justificantes que finalizaron.");
        var task = new ExecutionQueueItem
        {
            QueueName = ExecutionQueueNames.IamAccess, JobType = ExecutionQueueTypes.AccessModelReconciliation,
            EntityType = Entity, EntityId = accountId,
            OperationType = ExecutionOperationTypes.Expire, RequestSource = Source,
            Status = ExecutionQueueStatuses.Completed, AvailableAt = now, StartedAt = now, FinishedAt = now,
            ProgressPercent = 100, ProgressMessage = "Se aplicó el vencimiento de las fuentes justificantes; la retirada técnica aplica su política de acceso y conserva su ejecución y verificación independientes.",
            PayloadJson = JsonSerializer.Serialize(new { personId, accountId, roleSourceIds = scope.ExpiredRoleSourceIds,
                permissionSourceIds = scope.ExpiredPermissionSourceIds, expirationAt = now }),
            ResultJson = new PolicyAccessReconciliationCheckpoint(Entity,
                accountId, new Dictionary<long, PolicyAccessReconciliationScope> { [personId] = scope with
                    { GrantTechnicalRoleIds = [], GrantTechnicalPermissionIds = [] } }).Write(null)
        };
        task = await ExecutionQueueModelRegistration.RegisterNewAsync(db, task, [personId], null, "{}", ct);
        task.RequestedBySysUserId = await AccessRemediationRequesterResolver.ForOriginAsync(db, task.Id, ct);
        await TemporalAccessDestinationBinding.CaptureAsync(db, task, ct);
        return task;
    }

    internal static bool Matches(ExecutionQueueItem task, string sourceType, long sourceId)
    {
        if (sourceType != nameof(Account) || task.EntityType != Entity || task.EntityId != sourceId
            || task.RequestSource != Source || task.JobType != ExecutionQueueTypes.AccessModelReconciliation
            || task.OperationType != ExecutionOperationTypes.Expire || task.Status != ExecutionQueueStatuses.Completed) return false;
        using var payload = JsonDocument.Parse(task.PayloadJson);
        var value = payload.RootElement;
        var checkpoint = PolicyAccessReconciliationCheckpoint.Read(task.ResultJson);
        return value.GetProperty("accountId").GetInt64() == sourceId
            && value.GetProperty("expirationAt").TryGetDateTimeOffset(out var boundary) && boundary <= DateTimeOffset.UtcNow
            && checkpoint is { EntityType: Entity } && checkpoint.EntityId == sourceId
            && checkpoint.PersonScopes.Count == 1
            && checkpoint.PersonScopes.TryGetValue(value.GetProperty("personId").GetInt64(), out var scope)
            && scope.AccountIds is { Count: 1 } && scope.AccountIds.Single() == sourceId
            && value.GetProperty("roleSourceIds").GetArrayLength() + value.GetProperty("permissionSourceIds").GetArrayLength() > 0;
    }

    internal static async Task CaptureNoticeAsync(SataxisDbContext db, ExecutionQueueItem task, CancellationToken ct)
    {
        var account = await db.Accounts.IgnoreQueryFilters().SingleAsync(x => x.Id == task.EntityId && !x.IsDeleted, ct);
        using var payload = JsonDocument.Parse(task.PayloadJson);
        var personId = payload.RootElement.GetProperty("personId").GetInt64();
        var scope = await OrganizationalNoticeService.ReadBusinessScopeAsync(db, task, [personId], ct);
        await FormalCatalogNotice.CaptureAsync(db, account, [ExecutionOperationTypes.Expire],
            scope.Pending ? [personId] : [], ct, task.Id,
            temporalAction: "Vencimiento de justificaciones de acceso técnico",
            factTitle: SATAxis.Application.Notifications.NotificationEventTitles.Named("Justificaciones de acceso vencidas en Cuenta", account.Username));
    }
}
