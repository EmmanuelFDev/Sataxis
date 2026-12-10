using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class TechnicalCatalogLifecycleService
{
    private async Task RequireConnectorDeletionApplicationVersionAsync(
        BusinessApplicationConnectorSnapshot approved, byte[] currentVersion, CancellationToken ct)
    {
        if (approved.ApplicationRowVersion.AsSpan().SequenceEqual(currentVersion)) return;
        if (approved.DeletionBatchId is not Guid batchId || batchId == Guid.Empty)
        {
            UpdateVersion.RequireMatch(Convert.ToBase64String(approved.ApplicationRowVersion), currentVersion);
            return;
        }

        var batchText = batchId.ToString();
        var applied = await (
            from snapshot in _db.AccessChangeEntitySnapshots.AsNoTracking()
            join task in ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking() on snapshot.ExecutionQueueItemId equals task.Id
            join link in _db.BusinessApplicationConnectors.AsNoTracking().IgnoreQueryFilters() on snapshot.EntityId equals link.Id
            where snapshot.EntityType == nameof(BusinessApplicationConnector) && !snapshot.IsDeleted
                && snapshot.AppliedAt != null && snapshot.RevertedAt == null
                && task.EntityType == snapshot.EntityType && task.EntityId == snapshot.EntityId
                && task.JobType == ExecutionQueueTypes.TechnicalCatalogLifecycle && task.OperationType == ExecutionOperationTypes.Delete
                && link.BusinessApplicationId == approved.BusinessApplicationId && link.Id != approved.Id && link.IsDeleted
                && snapshot.ApplicationCheckpointJson != null && snapshot.ApplicationCheckpointJson.Contains(batchText)
            select new { snapshot.BeforeJson, snapshot.ApplicationCheckpointJson }).ToListAsync(ct);

        var transitions = new List<ApplicationConnectorDeletionCheckpoint>();
        foreach (var item in applied)
        {
            var sibling = JsonSerializer.Deserialize<BusinessApplicationConnectorSnapshot>(item.BeforeJson);
            if (sibling?.DeletionBatchId != batchId || sibling.BusinessApplicationId != approved.BusinessApplicationId
                || !sibling.ApplicationRowVersion.AsSpan().SequenceEqual(approved.ApplicationRowVersion)) continue;
            using var result = JsonDocument.Parse(item.ApplicationCheckpointJson!);
            if (!result.RootElement.TryGetProperty(ApplicationConnectorDeletionCheckpoint.ResultProperty, out var value)) continue;
            var transition = value.Deserialize<ApplicationConnectorDeletionCheckpoint>();
            if (transition?.BatchId == batchId && transition.BusinessApplicationId == approved.BusinessApplicationId
                && transition.BeforeVersion is { Length: 8 } && transition.AfterVersion is { Length: 8 })
                transitions.Add(transition);
        }

        // Toda versión intermedia debe proceder de una baja aplicada del lote.
        // Una edición ajena deja un hueco, aunque posteriormente se deshaga.
        var expected = approved.ApplicationRowVersion;
        while (!expected.AsSpan().SequenceEqual(currentVersion))
        {
            var next = transitions.Where(x => x.BeforeVersion.AsSpan().SequenceEqual(expected)).ToArray();
            if (next.Length != 1) break;
            expected = next[0].AfterVersion;
            transitions.Remove(next[0]);
        }
        UpdateVersion.RequireMatch(Convert.ToBase64String(expected), currentVersion);
    }

    private static void SetConnectorDeletionCheckpoint(AccessChangeEntitySnapshot snapshot,
        ApplicationConnectorDeletionCheckpoint checkpoint)
    {
        var result = JsonNode.Parse(string.IsNullOrWhiteSpace(snapshot.ApplicationCheckpointJson) ? "{}" : snapshot.ApplicationCheckpointJson) as JsonObject
            ?? throw new InvalidOperationException("El resultado de la tarea no contiene un objeto válido.");
        result[ApplicationConnectorDeletionCheckpoint.ResultProperty] = JsonSerializer.SerializeToNode(checkpoint);
        snapshot.ApplicationCheckpointJson = result.ToJsonString();
    }
}
