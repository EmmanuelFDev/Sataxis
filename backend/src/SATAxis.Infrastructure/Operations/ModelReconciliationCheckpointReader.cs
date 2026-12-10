using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Recupera el alcance aplicado sin publicar ni bloquear la reserva del Worker.</summary>
internal static class ModelReconciliationCheckpointReader
{
    public static async Task<PolicyAccessReconciliationCheckpoint?> ReadAsync(
        SataxisDbContext db, ExecutionQueueItem queue, CancellationToken ct)
        => PolicyAccessReconciliationCheckpoint.Read(await ReadResultAsync(db, queue, ct));

    internal static async Task<string> ReadResultAsync(SataxisDbContext db, ExecutionQueueItem queue, CancellationToken ct)
        => UsesModelSnapshot(queue) ? (await ReadResultsAsync(db, [queue], ct))[queue.Id] : queue.ResultJson;

    public static async Task<IReadOnlyDictionary<long, PolicyAccessReconciliationCheckpoint?>> ReadManyAsync(
        SataxisDbContext db, IReadOnlyList<ExecutionQueueItem> queues, CancellationToken ct)
    {
        var results = await ReadResultsAsync(db, queues, ct);
        return results.ToDictionary(x => x.Key, x => PolicyAccessReconciliationCheckpoint.Read(x.Value));
    }

    public static async Task<IReadOnlyDictionary<long, string>> ReadResultsAsync(
        SataxisDbContext db, IReadOnlyList<ExecutionQueueItem> queues, CancellationToken ct)
    {
        var models = queues.Where(UsesModelSnapshot).ToDictionary(x => x.Id);
        var result = models.ToDictionary(x => x.Key, x => x.Value.ResultJson);
        if (models.Count == 0) return result;
        var ids = models.Keys.ToArray();
        var snapshots = await db.AccessChangeEntitySnapshots.AsNoTracking()
            .Where(x => !x.IsDeleted && x.RevertedAt == null && ids.Contains(x.ExecutionQueueItemId)).ToListAsync(ct);
        foreach (var queue in models.Values.Where(queue => snapshots.All(snapshot => snapshot.ExecutionQueueItemId != queue.Id)))
        {
            // Sin fotografía no hay autoridad de modelo, aunque la fila operativa conserve un resultado anterior.
            var operational = JsonNode.Parse(string.IsNullOrWhiteSpace(queue.ResultJson) ? "{}" : queue.ResultJson)!.AsObject();
            operational.Remove(PolicyAccessReconciliationCheckpoint.ResultProperty);
            operational.Remove(PolicyActivationPopulationCheckpoint.ResultProperty);
            operational.Remove(ApplicationConnectorDeletionCheckpoint.ResultProperty);
            result[queue.Id] = operational.ToJsonString();
        }
        foreach (var snapshot in snapshots)
        {
            var queue = models[snapshot.ExecutionQueueItemId];
            if (snapshot.EntityType != queue.EntityType || snapshot.EntityId != queue.EntityId)
                throw new InvalidOperationException("El comprobante de aplicación no corresponde al cambio de modelo.");
            var checkpoint = PolicyAccessReconciliationCheckpoint.Read(snapshot.ApplicationCheckpointJson);
            if ((snapshot.AppliedAt.HasValue && RequiresReconciliationCheckpoint(queue) && checkpoint is null)
                || checkpoint is not null && (!checkpoint.PopulationResolved || checkpoint.EntityType != queue.EntityType
                    || checkpoint.EntityId != queue.EntityId))
                throw new InvalidOperationException("El cambio aplicado no conserva un alcance válido de reconciliación.");
            var activation = PolicyActivationPopulationCheckpoint.Read(snapshot.ApplicationCheckpointJson);
            if (activation is not null && (activation.EntityType != queue.EntityType || activation.EntityId != queue.EntityId))
                throw new InvalidOperationException("La población SoD no corresponde al cambio de modelo.");
            var merged = JsonNode.Parse(string.IsNullOrWhiteSpace(queue.ResultJson) ? "{}" : queue.ResultJson)!.AsObject();
            var application = JsonNode.Parse(string.IsNullOrWhiteSpace(snapshot.ApplicationCheckpointJson) ? "{}" : snapshot.ApplicationCheckpointJson)!.AsObject();
            foreach (var property in new[] { PolicyAccessReconciliationCheckpoint.ResultProperty,
                PolicyActivationPopulationCheckpoint.ResultProperty, ApplicationConnectorDeletionCheckpoint.ResultProperty })
            {
                // En estas operaciones la fotografía del modelo es la única autoridad.
                merged.Remove(property);
                if (application[property] is { } value) merged[property] = value.DeepClone();
            }
            if (application[TemporalAccessDestinationBinding.ResultProperty] is { } bindings)
                merged[TemporalAccessDestinationBinding.ResultProperty] = bindings.DeepClone();
            // El registro permite presentar/validar la propuesta, sin autorizar sus efectos antes de aplicarla.
            if (!snapshot.AppliedAt.HasValue && (IsRelationshipDeletion(queue) || ModelPopulationReconciliationCheckpointService.Handles(queue))
                && PolicyAccessReconciliationCheckpoint.Read(queue.ResultJson) is { } registered)
                result[queue.Id] = (registered with { PopulationResolved = false }).Write(merged.ToJsonString());
            else result[queue.Id] = merged.ToJsonString();
        }
        return result;
    }

    private static bool RequiresReconciliationCheckpoint(ExecutionQueueItem queue)
        => IsRelationshipDeletion(queue) || IsTechnicalProposal(queue) || IsApplicationDefinition(queue)
            || ModelPopulationReconciliationCheckpointService.Handles(queue);

    private static bool UsesModelSnapshot(ExecutionQueueItem queue)
        => RequiresReconciliationCheckpoint(queue)
            || queue.JobType == ExecutionQueueTypes.TechnicalCatalogLifecycle
                && queue.EntityType == nameof(BusinessApplicationConnector) && queue.OperationType == ExecutionOperationTypes.Delete
            || IsAccountDefinition(queue) || IsAccountCreationPlan(queue);

    internal static bool IsTechnicalProposal(ExecutionQueueItem queue)
    {
        if (!(queue.JobType == ExecutionQueueTypes.RoleModelApplication && queue.EntityType == nameof(TechnicalRole)
            || queue.JobType == ExecutionQueueTypes.PermissionModelApplication && queue.EntityType == nameof(TechnicalPermission))) return false;
        using var payload = JsonDocument.Parse(queue.PayloadJson);
        return payload.RootElement.TryGetProperty("operationVariant", out var variant)
            && variant.GetString() == TechnicalAccessModelService.ModelProposalVariant;
    }

    private static bool IsApplicationDefinition(ExecutionQueueItem queue)
    {
        if (queue.JobType != ExecutionQueueTypes.AccessModelReconciliation || queue.EntityType != nameof(BusinessApplication)) return false;
        using var payload = JsonDocument.Parse(queue.PayloadJson);
        return payload.RootElement.TryGetProperty("operationVariant", out var variant)
            && variant.GetString() == BusinessApplicationManagementService.ModelVariant;
    }

    private static bool IsRelationshipDeletion(ExecutionQueueItem queue)
        => queue.JobType == ExecutionQueueTypes.FormalOrganizationLifecycle && queue.OperationType == ExecutionOperationTypes.Delete
            && queue.EntityType is nameof(PositionLaborRole) or nameof(OrganizationUnitPositionLaborRole);

    private static bool IsAccountDefinition(ExecutionQueueItem queue)
    {
        if (queue.EntityType != nameof(Account) || queue.JobType != ExecutionQueueTypes.AccessModelReconciliation) return false;
        using var payload = JsonDocument.Parse(queue.PayloadJson);
        return payload.RootElement.TryGetProperty("operationVariant", out var variant)
            && variant.GetString() is "AccountModelProposal" or "AccountDeactivationContinuation";
    }

    private static bool IsAccountCreationPlan(ExecutionQueueItem queue)
    {
        if (queue.EntityType != nameof(Person) || queue.JobType != ExecutionQueueTypes.AccessModelReconciliation) return false;
        using var payload = JsonDocument.Parse(queue.PayloadJson);
        return payload.RootElement.TryGetProperty("operationVariant", out var variant)
            && variant.GetString() == ApplicationConnectorAccountRecipientAccessService.AccountCreationVariant;
    }
}
