using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Notifications;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

internal static class OrganizationalNoticeMetadata
{
    internal const string ProposalKey = OrganizationalNoticeContext.ProposalPayloadKey;
    internal static OrganizationalNoticeContext? ReadProposal(ExecutionQueueItem item)
    {
        if (!item.PayloadJson.Contains("\"" + ProposalKey + "\"", StringComparison.Ordinal)) return null;
        using var json = JsonDocument.Parse(item.PayloadJson);
        return json.RootElement.TryGetProperty(ProposalKey, out var value) ? value.Deserialize<OrganizationalNoticeContext>() : null;
    }

    internal static void WriteProposal(ExecutionQueueItem item, OrganizationalNoticeContext context)
    {
        var payload = JsonNode.Parse(item.PayloadJson)!.AsObject();
        payload[ProposalKey] = JsonSerializer.SerializeToNode(context);
        item.PayloadJson = payload.ToJsonString();
    }

    internal static OrganizationalNoticeContext? Read(ExecutionQueueItem item)
    {
        if (!item.PayloadJson.Contains("\"" + OrganizationalNoticeContext.PayloadKey + "\"", StringComparison.Ordinal)) return null;
        using var json = JsonDocument.Parse(item.PayloadJson);
        if (!json.RootElement.TryGetProperty(OrganizationalNoticeContext.PayloadKey, out var value)) return null;
        var context = value.Deserialize<OrganizationalNoticeContext>()
            ?? throw new InvalidOperationException("El contexto del evento organizativo está incompleto.");
        if (context.Version != 1) throw new InvalidOperationException("La versión del evento organizativo no es compatible.");
        _ = context.Label;
        return context;
    }

    internal static void Write(ExecutionQueueItem item, OrganizationalNoticeContext context)
    {
        var payload = JsonNode.Parse(item.PayloadJson)!.AsObject();
        payload[OrganizationalNoticeContext.PayloadKey] = JsonSerializer.SerializeToNode(context);
        item.PayloadJson = payload.ToJsonString();
    }

    internal static OrganizationalNoticeContext? ReadCheckpoint(string? json)
    {
        if (string.IsNullOrWhiteSpace(json) || !json.Contains("\"" + OrganizationalNoticeContext.PayloadKey + "\"", StringComparison.Ordinal)) return null;
        using var document = JsonDocument.Parse(json);
        if (!document.RootElement.TryGetProperty(OrganizationalNoticeContext.PayloadKey, out var value)) return null;
        var context = value.Deserialize<OrganizationalNoticeContext>()
            ?? throw new InvalidOperationException("El contexto del evento organizativo está incompleto.");
        if (context.Version != 1) throw new InvalidOperationException("La versión del evento organizativo no es compatible.");
        _ = context.Label;
        return context;
    }

    internal static async Task<OrganizationalNoticeContext?> ReadAppliedAsync(SataxisDbContext db, ExecutionQueueItem task, CancellationToken ct)
    {
        if (Read(task) is { } context) return context;
        if (task.JobType != ExecutionQueueTypes.FormalOrganizationLifecycle) return null;
        var checkpoint = db.AccessChangeEntitySnapshots.Local.FirstOrDefault(row => row.ExecutionQueueItemId == task.Id);
        var json = checkpoint is not null ? checkpoint.ApplicationCheckpointJson
            : await db.AccessChangeEntitySnapshots.AsNoTracking().Where(row => row.ExecutionQueueItemId == task.Id)
                .Select(row => row.ApplicationCheckpointJson).SingleOrDefaultAsync(ct);
        return ReadCheckpoint(json);
    }

    internal static async Task WriteAppliedAsync(SataxisDbContext db, ExecutionQueueItem task, OrganizationalNoticeContext context, CancellationToken ct)
    {
        if (task.JobType != ExecutionQueueTypes.FormalOrganizationLifecycle) { Write(task, context); return; }
        // El resultado de negocio conserva su contexto sin escribir la fila de cola principal:
        // el heartbeat del Worker debe poder avanzar mientras esa transacción sigue abierta.
        var checkpoint = db.AccessChangeEntitySnapshots.Local.FirstOrDefault(row => row.ExecutionQueueItemId == task.Id)
            ?? await db.AccessChangeEntitySnapshots.SingleAsync(row => row.ExecutionQueueItemId == task.Id, ct);
        var outcome = string.IsNullOrWhiteSpace(checkpoint.ApplicationCheckpointJson) ? new JsonObject()
            : JsonNode.Parse(checkpoint.ApplicationCheckpointJson)!.AsObject();
        outcome[OrganizationalNoticeContext.PayloadKey] = JsonSerializer.SerializeToNode(context);
        checkpoint.ApplicationCheckpointJson = outcome.ToJsonString();
    }

    internal static bool IsOrganizational(NotificationOccurrence notice) =>
        notice.Kind == OrganizationalNoticeContext.Kind && notice.SourceType == OrganizationalNoticeContext.SourceType;

    internal static async Task<bool> OwnsStagesAsync(SataxisDbContext db, ExecutionQueueItem item, CancellationToken ct)
    {
        // El alta conjunta de Identidad también puede crear Usuario y asignaciones de otros
        // ámbitos. El aviso de su Posición no reemplaza el resultado de esa operación mayor.
        if (item.JobType == ExecutionQueueTypes.FormalOrganizationLifecycle && item.EntityType == nameof(Person)
            && item.PayloadJson.Contains(PersonDefinitionModelCommand.Creation, StringComparison.Ordinal))
        {
            using var payload = JsonDocument.Parse(item.PayloadJson);
            if (payload.RootElement.TryGetProperty("operationVariant", out var variant)
                && variant.GetString() == PersonDefinitionModelCommand.Creation) return false;
        }
        if (db.ExecutionQueueItems.Local.Any(child => child.ParentExecutionQueueItemId == item.Id
            && !child.IsDeleted && Read(child) is not null)) return true;
        return await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking().IgnoreQueryFilters()
            .AnyAsync(child => child.ParentExecutionQueueItemId == item.Id && !child.IsDeleted
                && child.PayloadJson.Contains("\"" + OrganizationalNoticeContext.PayloadKey + "\""), ct);
    }

    internal static string ResultOutcome(NotificationOccurrence notice)
    {
        var parts = notice.EventKey.Split(':');
        if (!IsOrganizational(notice) || parts.Length != 5 || parts[0] != "org" || parts[2] != "result"
            || !Guid.TryParse(parts[1], out var source) || source != notice.SourceId
            || parts[3] is not (ExecutionQueueStatuses.Completed or ExecutionQueueStatuses.Failed
                or ExecutionQueueStatuses.Rejected or ExecutionQueueStatuses.Cancelled))
            throw new InvalidOperationException("El evento no conserva un resultado organizativo válido.");
        return parts[3];
    }
}
