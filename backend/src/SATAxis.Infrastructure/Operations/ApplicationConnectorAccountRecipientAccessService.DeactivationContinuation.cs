using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class ApplicationConnectorAccountRecipientAccessService
{
    private const string AccountDeactivationContinuation = "AccountDeactivationContinuation";
    private const string DeactivationCheckpointKey = "accountDeactivationContinuation";
    private sealed record DeactivationContinuationState(string AccountVersion, long[] RecipientIds, DateTimeOffset? ContinuedAt = null);

    private async Task<UseCaseResponse> ApplyImmediateAccountDeactivationAsync(Account account, AccountModelSnapshot before,
        AccountModelSnapshot after, string reason, UpdateIntent? intent, CancellationToken ct)
    {
        var context = await LoadAccountLifecycleContextAsync(before.PersonInternalId, account.Id, ct)
            ?? throw new InvalidOperationException("No se encontró la Cuenta que debe desactivarse.");
        var links = context.Links.Where(link => ActiveEntityStatuses.Contains(link.Status)).ToArray();
        var retirementIds = before.Recipients.Where(row => !after.Recipients.Any(proposed => proposed.RelationshipId == row.RelationshipId))
            .Select(row => row.Id).ToArray();
        var scope = await ReadAccountModelAccessScopeAsync(account, before, after, ct);
        if (!scope.HasTechnicalTargets && retirementIds.Length == 0)
        {
            await ApplyAccountModelCoreAsync(account, before, after, reason, null, intent, ct);
            return UseCaseResponse.Ok(new AccountModelSaveResponse(account.PublicId, true, null));
        }
        var operations = AccountModelOperations(before, after);
        var prepared = await RequireModelTasks().PrepareEntityAsync(new(nameof(Account), account.Id,
            ExecutionQueueTypes.AccessModelReconciliation, operations[0], $"Revisar accesos de la Cuenta desactivada {account.Username}",
            reason, JsonSerializer.Serialize(before), JsonSerializer.Serialize(after), [before.PersonInternalId],
            OperationVariant: AccountDeactivationContinuation, BaseRowVersion: Convert.ToBase64String(account.RowVersion),
            OperationTypes: operations, UpdateIntent: intent), ct);
        var receipt = GovernedCatalogCommand.RequireTask(prepared, "No se pudo registrar la revisión de accesos de la Cuenta.");
        var task = await _db.ExecutionQueueItems.SingleAsync(row => row.PublicId == receipt.Id, ct);
        var snapshot = await _db.AccessChangeEntitySnapshots.SingleAsync(row => row.ExecutionQueueItemId == task.Id, ct);
        snapshot.ApplicationCheckpointJson = await TemporalAccessDestinationBinding.CaptureResultAsync(_db,
            new PolicyAccessReconciliationCheckpoint(nameof(Account), account.Id,
                new Dictionary<long, PolicyAccessReconciliationScope> { [before.PersonInternalId] = scope }).Write(snapshot.ApplicationCheckpointJson ?? "{}"), ct);
        await _db.SaveChangesAsync(ct);
        await ApplyAccountModelCoreAsync(account, before, after, reason, task.Id, intent, ct, deferDeactivation: true);
        snapshot.AppliedAt = DateTimeOffset.UtcNow;
        snapshot.EffectiveSnapshotHash = ExecutionQueueModelRegistration.ComputeCanonicalJsonHash(snapshot.AfterJson);
        var state = string.IsNullOrWhiteSpace(snapshot.ApplicationCheckpointJson) ? new JsonObject()
            : JsonNode.Parse(snapshot.ApplicationCheckpointJson)!.AsObject();
        state[DeactivationCheckpointKey] = JsonSerializer.SerializeToNode(new DeactivationContinuationState(
            Convert.ToBase64String(account.RowVersion), links.Where(link => !retirementIds.Contains(link.Id)).Select(link => link.Id).ToArray()));
        snapshot.ApplicationCheckpointJson = state.ToJsonString();
        await _db.SaveChangesAsync(ct);
        await FormalCatalogNotice.CaptureAsync(_db, account, operations, [before.PersonInternalId], ct, task.Id, retirementRecipientIds: retirementIds);
        return UseCaseResponse.Ok(new AccountModelSaveResponse(account.PublicId, true, receipt));
    }

    private async Task ContinueAccountDeactivationAsync(ExecutionQueueItem task, CancellationToken ct)
    {
        if (task.EntityType != nameof(Account) || task.JobType != ExecutionQueueTypes.AccessModelReconciliation
            || task.Status != ExecutionQueueStatuses.Running || task.EntityId is not > 0)
            throw new InvalidOperationException("La tarea no autoriza continuar la desactivación de Cuenta.");
        var snapshot = await _db.AccessChangeEntitySnapshots.SingleAsync(row => row.ExecutionQueueItemId == task.Id && !row.IsDeleted, ct);
        using var payload = JsonDocument.Parse(task.PayloadJson);
        if (snapshot.EntityType != nameof(Account) || snapshot.EntityId != task.EntityId || !snapshot.AppliedAt.HasValue
            || !SameAccountModelJson(snapshot.AfterJson, payload.RootElement.GetProperty("afterJson").GetString()!)
            || !SameAccountModelJson(snapshot.BeforeJson, payload.RootElement.GetProperty("beforeJson").GetString()!))
            throw new InvalidOperationException("La revisión no conserva la definición aplicada de Cuenta.");
        var checkpoint = JsonNode.Parse(snapshot.ApplicationCheckpointJson ?? "{}")!.AsObject();
        var state = checkpoint[DeactivationCheckpointKey]?.Deserialize<DeactivationContinuationState>()
            ?? throw new InvalidOperationException("La revisión no conserva sus receptores originales.");
        if (state.ContinuedAt.HasValue) return;
        var before = JsonSerializer.Deserialize<AccountModelSnapshot>(snapshot.BeforeJson)!;
        var after = JsonSerializer.Deserialize<AccountModelSnapshot>(snapshot.AfterJson)!;
        ModelChangeOperations.RequireCoverage(payload.RootElement, AccountModelOperations(before, after), task.OperationType);
        await ModelChangeApprovalGate.RequireAsync(_db, task.Id, ct);
        var account = await _db.Accounts.SingleAsync(row => row.Id == task.EntityId && !row.IsDeleted, ct);
        UpdateVersion.RequireMatch(state.AccountVersion, account.RowVersion);
        if (account.Status != "Inactive" || account.PersonId != before.PersonInternalId
            || account.TechnicalPlatformId != before.TechnicalPlatformId || after.Status != "Inactive")
            throw new InvalidOperationException("La Cuenta ya no conserva la desactivación que autoriza esta revisión.");
        var access = await ModelReconciliationCheckpointReader.ReadAsync(_db, task, ct);
        if (access is null || access.EntityType != nameof(Account) || access.EntityId != account.Id
            || access.PersonScopes.Count != 1 || !access.PersonScopes.TryGetValue(before.PersonInternalId, out var scope)
            || scope.AccountIds is null || !scope.AccountIds.SequenceEqual([account.Id])
            || (scope.GrantTechnicalRoleIds?.Count ?? 0) != 0 || (scope.GrantTechnicalPermissionIds?.Count ?? 0) != 0)
            throw new InvalidOperationException("La revisión no conserva el alcance de baja de esta Cuenta.");
        var context = await LoadAccountLifecycleContextAsync(before.PersonInternalId, account.Id, ct)
            ?? throw new InvalidOperationException("No se encontró la Cuenta desactivada.");
        var links = context.Links.Where(link => state.RecipientIds.Contains(link.Id) && ActiveEntityStatuses.Contains(link.Status)).ToArray();
        if (links.Length != state.RecipientIds.Length)
            throw new InvalidOperationException("Los receptores de la Cuenta cambiaron después de la desactivación.");
        var reason = payload.RootElement.GetProperty("reason").GetString() ?? string.Empty;
        var reasonContext = await AccountReasonContextAsync(task.Id, reason, ct);
        var frozen = new ResolvedReconciliationScope(scope.TechnicalRoleIds.ToArray(), scope.TechnicalPermissionIds.ToArray());
        foreach (var link in links)
            await GenerateTasksAsync(context.Person, account, link, reason, ct, originExecutionQueueItemId: task.Id,
                reconciliationScope: frozen, removalCandidates: frozen, reasonContext: reasonContext);
        checkpoint[DeactivationCheckpointKey] = JsonSerializer.SerializeToNode(state with { ContinuedAt = DateTimeOffset.UtcNow });
        snapshot.ApplicationCheckpointJson = checkpoint.ToJsonString();
        await _db.SaveChangesAsync(ct);
    }
}
