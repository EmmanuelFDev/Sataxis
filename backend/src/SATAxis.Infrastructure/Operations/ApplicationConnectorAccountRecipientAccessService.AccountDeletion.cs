using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class ApplicationConnectorAccountRecipientAccessService
{
    private async Task<AccountDeletionApproval> RequireAccountDeletionApprovalAsync(long accountId, long taskId, CancellationToken ct)
    {
        var task = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == taskId && !x.IsDeleted, ct)
            ?? throw new InvalidOperationException("No se encontró la tarea de eliminación de la Cuenta.");
        if (task.EntityType != nameof(Account) || task.EntityId != accountId
            || task.JobType != ExecutionQueueTypes.TechnicalCatalogLifecycle
            || task.OperationType != ExecutionOperationTypes.Delete || task.Status != ExecutionQueueStatuses.Running)
            throw new InvalidOperationException("La tarea no autoriza la eliminación de esta Cuenta.");
        var snapshot = await _db.AccessChangeEntitySnapshots.SingleOrDefaultAsync(x => x.ExecutionQueueItemId == taskId && !x.IsDeleted, ct)
            ?? throw new InvalidOperationException("La tarea no conserva la propuesta de eliminación de la Cuenta.");
        using var payload = JsonDocument.Parse(task.PayloadJson);
        var before = JsonSerializer.Deserialize<AccountDeleteSnapshot>(snapshot.BeforeJson)
            ?? throw new InvalidOperationException("La propuesta de eliminación de la Cuenta no es válida.");
        var after = JsonSerializer.Deserialize<AccountDeleteSnapshot>(snapshot.AfterJson);
        if (snapshot.EntityType != nameof(Account) || snapshot.EntityId != accountId || before.Id != accountId || before.IsDeleted
            || after is null || !SameAccountDeletionSnapshot(before with { IsDeleted = true, OwnedRelationsDeleted = true }, after)
            || !payload.RootElement.TryGetProperty("beforeJson", out var payloadBefore)
            || !payload.RootElement.TryGetProperty("afterJson", out var payloadAfter)
            || ExecutionQueueModelRegistration.ComputeCanonicalJsonHash(payloadBefore.GetString()!) != ExecutionQueueModelRegistration.ComputeCanonicalJsonHash(snapshot.BeforeJson)
            || ExecutionQueueModelRegistration.ComputeCanonicalJsonHash(payloadAfter.GetString()!) != ExecutionQueueModelRegistration.ComputeCanonicalJsonHash(snapshot.AfterJson)
            || !payload.RootElement.TryGetProperty("baseRowVersion", out var version) || version.ValueKind != JsonValueKind.String)
            throw new InvalidOperationException("La propuesta no coincide con la eliminación de Cuenta autorizada.");
        ModelChangeOperations.RequireCoverage(payload.RootElement, [ExecutionOperationTypes.Delete], task.OperationType);
        if (!snapshot.AppliedAt.HasValue) await ModelChangeApprovalGate.RequireAsync(_db, taskId, ct);
        var appliedReason = OperationReasonContinuation.FromPayload(task.PayloadJson, task.PublicId)
            ?? throw new InvalidOperationException("La tarea de baja de Cuenta no conserva la procedencia de Motivo.");
        return new(snapshot, before, version.GetString()!, appliedReason.Reason, appliedReason.Context);
    }

    private static bool SameAccountDeletionSnapshot(AccountDeleteSnapshot left, AccountDeleteSnapshot right)
        => ExecutionQueueModelRegistration.ComputeCanonicalJsonHash(JsonSerializer.Serialize(left))
            == ExecutionQueueModelRegistration.ComputeCanonicalJsonHash(JsonSerializer.Serialize(right));

    private sealed record AccountDeletionApproval(AccessChangeEntitySnapshot Snapshot, AccountDeleteSnapshot Before,
        string BaseRowVersion, string Reason, OperationReasonContext ReasonContext);
}
