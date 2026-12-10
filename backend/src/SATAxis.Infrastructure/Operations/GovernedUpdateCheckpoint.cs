using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

internal static class GovernedUpdateCheckpoint
{
    public static async Task<(AccessChangeEntitySnapshot? Checkpoint, T? Proposal)> ReadAsync<T>(
        SataxisDbContext db, long queueId, string entityType, long entityId,
        string contract, string? expectedAfterJson, CancellationToken cancellationToken,
        Func<string, string>? publicName = null) where T : class
    {
        var checkpoint = await db.Set<AccessChangeEntitySnapshot>().IgnoreQueryFilters()
            .SingleOrDefaultAsync(x => x.ExecutionQueueItemId == queueId && x.EntityType == entityType
                && x.EntityId == entityId && !x.IsDeleted, cancellationToken);
        var task = await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking()
            .SingleAsync(x => x.Id == queueId && !x.IsDeleted, cancellationToken);
        using var payloadDocument = JsonDocument.Parse(string.IsNullOrWhiteSpace(task.PayloadJson) ? "{}" : task.PayloadJson);
        var payload = payloadDocument.RootElement;
        var storedAfter = payload.TryGetProperty("afterJson", out var after)
            ? after.ValueKind == JsonValueKind.String ? after.GetString() : after.GetRawText() : null;
        expectedAfterJson ??= storedAfter;
        var json = checkpoint?.AfterJson ?? expectedAfterJson;
        if (string.IsNullOrWhiteSpace(json))
        {
            if (checkpoint is not null
                || (payload.TryGetProperty("updateIntent", out var missingProposalIntent) && missingProposalIntent.ValueKind != JsonValueKind.Null)
                || (payload.TryGetProperty("baseRowVersion", out var missingProposalVersion) && missingProposalVersion.ValueKind != JsonValueKind.Null))
                throw new InvalidOperationException("La tarea de edición no conserva una propuesta completa para aplicar.");
            return (null, null);
        }
        using var document = JsonDocument.Parse(json);
        using var expected = JsonDocument.Parse(string.IsNullOrWhiteSpace(expectedAfterJson) ? "{}" : expectedAfterJson);
        using var previous = JsonDocument.Parse(string.IsNullOrWhiteSpace(checkpoint?.BeforeJson) ? "{}" : checkpoint.BeforeJson);
        // Las acciones dedicadas de estado conservan su contrato; no son ediciones de ficha.
        if (!document.RootElement.TryGetProperty("Contract", out var marker)
            && !expected.RootElement.TryGetProperty("Contract", out _)
            && !previous.RootElement.TryGetProperty("Contract", out _)
            && (!payload.TryGetProperty("updateIntent", out var claimedIntent) || claimedIntent.ValueKind == JsonValueKind.Null))
            return (null, null);
        if (checkpoint is null || marker.ValueKind != JsonValueKind.String || marker.GetString() != contract
            || task.EntityId != entityId || task.EntityType != entityType
            || checkpoint.AfterJson != storedAfter || checkpoint.AfterJson != expectedAfterJson)
            throw new InvalidOperationException("La propuesta completa no coincide con la fotografía aprobada de la tarea.");
        var intent = document.RootElement.TryGetProperty("UpdateIntent", out var intentElement)
            && intentElement.ValueKind == JsonValueKind.Object ? intentElement.Deserialize<UpdateIntent>() : null;
        if (intent?.RequestedProperties is null || intent.ChangedProperties is null
            || !payload.TryGetProperty("updateIntent", out var taskIntent)
            || !JsonNode.DeepEquals(JsonNode.Parse(intentElement.GetRawText()), JsonNode.Parse(taskIntent.GetRawText())))
            throw new InvalidOperationException("La tarea no conserva la intención aprobada de la edición.");
        var before = JsonNode.Parse(checkpoint.BeforeJson)!.AsObject();
        var proposed = JsonNode.Parse(json)!.AsObject();
        var calculated = GovernedProfileUpdateIntent.Describe(before, proposed, intent.RequestedProperties, publicName);
        if (!calculated.ChangedProperties.SequenceEqual(intent.ChangedProperties, StringComparer.Ordinal)
            || !calculated.RequestedProperties.SequenceEqual(intent.RequestedProperties, StringComparer.Ordinal))
            throw new InvalidOperationException("Los cambios efectivos no coinciden con la intención aprobada.");
        var version = proposed["RowVersion"]?.GetValue<string>();
        if (before["Contract"]?.GetValue<string>() != contract || version is null
            || before["RowVersion"]?.GetValue<string>() != version
            || !payload.TryGetProperty("baseRowVersion", out var baseVersion)
            || baseVersion.ValueKind != JsonValueKind.String || baseVersion.GetString() != version
            || !Convert.TryFromBase64String(version, new byte[8], out var length) || length != 8)
            throw new InvalidOperationException("La tarea no conserva la versión base aprobada de la edición.");
        return (checkpoint, JsonSerializer.Deserialize<T>(json)
            ?? throw new InvalidOperationException("La propuesta completa de actualización no es válida."));
    }

    public static void RequireOriginalVersion(byte[] current, byte[] original)
    {
        if (original is null || !current.AsSpan().SequenceEqual(original))
            throw new SataxisExecutionException("GOVERNED_UPDATE_VERSION_CONFLICT",
                "La entidad cambió después de preparar la propuesta; no se aplicó ningún campo.",
                retryable: false, userAction: "Revisar los datos vigentes y crear una nueva solicitud.");
    }
}
