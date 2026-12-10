using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Persistence;

internal static class ExecutionQueueModelRegistration
{
    public static Task<ExecutionQueueItem> RegisterResourceConstrainedAsync(
        SataxisDbContext db,
        ExecutionQueueItem item,
        IReadOnlyList<ExecutionQueueResourceDescriptor> declaredResources,
        CancellationToken cancellationToken
    )
    {
        return SataxisEfTransaction.ExecuteAsync(db, async ct =>
        {
            if (declaredResources.Count == 0)
            {
                throw new InvalidOperationException("La tarea debe declarar al menos un recurso operativo.");
            }
            if (declaredResources.Any(x => string.IsNullOrWhiteSpace(x.Key) || string.IsNullOrWhiteSpace(x.Description)))
            {
                throw new InvalidOperationException("Cada recurso operativo debe indicar una clave y una descripción segura.");
            }

            var canonicalResources = declaredResources
                .Select(x => (NormalizeDeclaredResourceKey(x.Key), x.Description.Trim(), false))
                .GroupBy(x => x.Item1, StringComparer.Ordinal)
                .Select(x => x.First())
                .OrderBy(x => x.Item1, StringComparer.Ordinal)
                .ToArray();

            if (!string.Equals(item.JobType, ExecutionQueueTypes.AccessRemediationExecution, StringComparison.OrdinalIgnoreCase))
                await AcquireRegistrationLockAsync(db, ct);
            await ExecutionQueueResourceRegistration.AcquireAsync(db, canonicalResources.Select(x => x.Item1), ct);
            if (string.Equals(
                    item.JobType,
                    ExecutionQueueTypes.AccessModelPersonReconciliation,
                    StringComparison.OrdinalIgnoreCase)
                && item.ParentExecutionQueueItemId.HasValue
                && item.EntityId.HasValue)
            {
                var existingChild = await ExecutionQueueDependencyQuery.ReadCommittedForEntity(db, item.EntityType, item.EntityId.Value)
                    .IgnoreQueryFilters()
                    .SingleOrDefaultAsync(x => !x.IsDeleted
                                              && x.JobType == ExecutionQueueTypes.AccessModelPersonReconciliation
                                              && x.ParentExecutionQueueItemId == item.ParentExecutionQueueItemId
                                              && x.EntityType == item.EntityType
                                              && x.EntityId == item.EntityId, ct);
                if (existingChild is not null)
                {
                    RequireSameContinuation(existingChild, item);
                    return existingChild;
                }
            }
            db.ExecutionQueueItems.Add(item);
            await db.SaveChangesAsync(ct);
            await AddResourcesAsync(db, item, canonicalResources, ct);
            await db.SaveChangesAsync(ct);
            return item;
        // La primera escritura materializa la identidad antes de agregar recursos. Si SQL revierte,
        // la misma instancia no puede reproducirse dentro de la estrategia con ese Id ya asignado.
        }, cancellationToken, IsolationLevel.Serializable, retryOperation: false);
    }

    private static readonly JsonSerializerOptions ChildJson = new(JsonSerializerDefaults.Web);

    internal static void RequireSameContinuation(ExecutionQueueItem stored, ExecutionQueueItem requested)
    {
        const string conflict = "La reconciliación existente no coincide con el alcance de la Persona. Revise el trabajo de origen.";
        try
        {
            var before = JsonSerializer.Deserialize<AccessModelPersonReconciliationRequest>(stored.PayloadJson, ChildJson);
            var next = JsonSerializer.Deserialize<AccessModelPersonReconciliationRequest>(requested.PayloadJson, ChildJson);
            if (stored.EntityId is not > 0 || stored.EntityId != requested.EntityId
                || stored.ParentExecutionQueueItemId != requested.ParentExecutionQueueItemId
                || before is null || next is null || before.PersonId != stored.EntityId
                || string.IsNullOrWhiteSpace(before.Operation) || string.IsNullOrWhiteSpace(before.IdempotencyKey)
                || JsonSerializer.Serialize(before with { PersonName = "", Action = "" }, ChildJson)
                    != JsonSerializer.Serialize(next with { PersonName = "", Action = "" }, ChildJson))
                throw new InvalidOperationException(conflict);
        }
        catch (JsonException error) { throw new InvalidOperationException(conflict, error); }
    }

    public static Task<ExecutionQueueItem> RegisterNewAsync(
        SataxisDbContext db,
        ExecutionQueueItem item,
        IReadOnlyList<long>? personIds,
        IReadOnlyList<ExecutionQueueResourceDescriptor>? declaredResources,
        string? baseSnapshotJson,
        CancellationToken cancellationToken,
        bool writeInitialLog = true
    )
    {
        return SataxisEfTransaction.ExecuteAsync(db, async ct =>
        {
            if (!item.EntityId.HasValue || item.EntityId.Value <= 0 || string.IsNullOrWhiteSpace(item.EntityType))
            {
                throw new InvalidOperationException("La tarea gobernada debe declarar la entidad que ordena.");
            }
            if (!ExecutionOperationTypes.All.Contains(item.OperationType, StringComparer.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("La tarea gobernada no declaró un tipo de operación válido.");
            }
            if ((declaredResources ?? Array.Empty<ExecutionQueueResourceDescriptor>()).Any(x =>
                    string.IsNullOrWhiteSpace(x.Key) || string.IsNullOrWhiteSpace(x.Description)))
            {
                throw new InvalidOperationException("Cada recurso adicional debe indicar una clave y una descripción segura.");
            }
            var canonicalResources = BuildCanonicalResources(item, personIds, declaredResources);

            await AcquireRegistrationLockAsync(db, ct);
            await ExecutionQueueResourceRegistration.AcquireAsync(db, canonicalResources.Select(x => x.Key), ct);
            var payloadHash = ComputeCanonicalJsonHash(item.PayloadJson);
            // El applock serializa el registro y la asignación de secuencias.
            // Estas lecturas no deben retener bloqueos sobre otros trabajos en ejecución.
            var activeCandidates = await ExecutionQueueDependencyQuery.ReadCommittedForEntity(db, item.EntityType, item.EntityId.Value)
                .IgnoreQueryFilters()
                .Where(x => !x.IsDeleted
                            && x.JobType == item.JobType
                            && x.EntityType == item.EntityType
                            && x.EntityId == item.EntityId
                            && x.OperationType == item.OperationType
                            && (x.Status == ExecutionQueueStatuses.Paused
                                || x.Status == ExecutionQueueStatuses.Scheduled
                                || x.Status == ExecutionQueueStatuses.Queued
                                || x.Status == ExecutionQueueStatuses.Retry
                                || x.Status == ExecutionQueueStatuses.Running))
                .OrderByDescending(x => x.EntitySequence)
                .ThenByDescending(x => x.Id)
                .ToListAsync(ct);
            var activeCandidateIds = activeCandidates.Select(x => x.Id).ToArray();
            var activeResources = activeCandidateIds.Length == 0
                ? Array.Empty<ExecutionQueueItemResource>()
                : await ExecutionQueueDependencyQuery.ResourcesReadCommittedForTasks(db, activeCandidateIds)
                    .AsNoTracking()
                    .IgnoreQueryFilters()
                    .Where(x => !x.IsDeleted)
                    .ToArrayAsync(ct);
            var desiredResourceKeys = canonicalResources.Select(x => x.Key).ToArray();
            var identical = activeCandidates.FirstOrDefault(x =>
                x.ParentExecutionQueueItemId == item.ParentExecutionQueueItemId
                && ComputeCanonicalJsonHash(x.PayloadJson) == payloadHash
                && activeResources
                    .Where(resource => resource.ExecutionQueueItemId == x.Id)
                    .Select(resource => resource.ResourceKey)
                    .OrderBy(key => key, StringComparer.Ordinal)
                    .SequenceEqual(desiredResourceKeys, StringComparer.Ordinal));
            if (identical is not null)
            {
                return identical;
            }

            var history = await ExecutionQueueDependencyQuery.ReadCommittedForEntity(db, item.EntityType, item.EntityId.Value)
                .IgnoreQueryFilters()
                .Where(x => !x.IsDeleted
                            && x.EntityType == item.EntityType
                            && x.EntityId == item.EntityId
                            && x.EntitySequence.HasValue)
                .OrderByDescending(x => x.EntitySequence)
                .ThenByDescending(x => x.Id)
                .ToListAsync(ct);
            item.EntitySequence = (history.Select(x => x.EntitySequence).Max() ?? 0) + 1;
            item.PredecessorExecutionQueueItemId = history.FirstOrDefault()?.Id;
            item.OperationVersion = Math.Max(1, item.OperationVersion);
            item.BaseSnapshotHash = ComputeCanonicalJsonHash(baseSnapshotJson);
            db.ExecutionQueueItems.Add(item);
            await db.SaveChangesAsync(ct);

            await AddResourcesAsync(db, item, canonicalResources, ct);
            if (writeInitialLog)
            {
                db.ExecutionQueueItemLogs.Add(new ExecutionQueueItemLog
                {
                    ExecutionQueueItemId = item.Id,
                    Level = "Information",
                    Message = string.IsNullOrWhiteSpace(item.ProgressMessage)
                        ? "Solicitud gobernada registrada."
                        : item.ProgressMessage.Trim(),
                    DetailsJson = "{}"
                });
            }
            await db.SaveChangesAsync(ct);
            return item;
        // La tarea, la fotografía y los recursos deben reintentarse desde la operación exterior,
        // no reproduciendo este grafo con identidades materializadas después de un rollback.
        }, cancellationToken, IsolationLevel.Serializable, retryOperation: false);
    }

    public static string ComputeCanonicalJsonHash(
        string? json
    )
    {
        var value = string.IsNullOrWhiteSpace(json) ? "{}" : json.Trim();
        try
        {
            using var document = JsonDocument.Parse(value);
            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream))
            {
                WriteCanonicalJson(writer, document.RootElement);
            }
            return Convert.ToHexString(SHA256.HashData(stream.ToArray()));
        }
        catch (JsonException)
        {
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
        }
    }

    internal static Task AcquireRegistrationLockAsync(
        SataxisDbContext db,
        CancellationToken cancellationToken,
        bool retryBeforeBusiness = false
    )
        => RegistrationSqlLock.AcquireAsync(db, "SATAxis.ExecutionQueue.ModelRegistration", cancellationToken, retryBeforeBusiness);

    internal static Task ReserveDeclaredResourcesAsync(SataxisDbContext db,
        IEnumerable<ExecutionQueueResourceDescriptor> resources, CancellationToken ct)
        => ExecutionQueueResourceRegistration.AcquireAsync(db,
            resources.Select(resource => NormalizeDeclaredResourceKey(resource.Key)), ct);

    private static async Task AddResourcesAsync(
        SataxisDbContext db,
        ExecutionQueueItem item,
        IReadOnlyList<(string Key, string Description, bool IsPrimary)> canonical,
        CancellationToken cancellationToken
    )
    {
        item.ResourceKeysJson = JsonSerializer.Serialize(canonical.Select(x => new
        {
            key = x.Key,
            description = x.Description
        }));

        foreach (var resource in canonical)
        {
            var lastSequence = await ExecutionQueueDependencyQuery.ResourcesReadCommittedForKey(db, resource.Key)
                .IgnoreQueryFilters()
                .Where(x => x.ResourceKey == resource.Key)
                .MaxAsync(x => (long?)x.ResourceSequence, cancellationToken) ?? 0;
            db.ExecutionQueueItemResources.Add(new ExecutionQueueItemResource
            {
                ExecutionQueueItemId = item.Id,
                ResourceKey = resource.Key,
                ResourceSequence = lastSequence + 1,
                AccessMode = ExecutionResourceAccessModes.Exclusive,
                IsPrimary = resource.IsPrimary,
                SafeDescription = resource.Description.Length <= 512
                    ? resource.Description
                    : resource.Description[..512]
            });
        }
    }

    internal static string EntityResourceKey(string entityType, long entityId) =>
        $"model-entity:{NormalizeResourceSegment(entityType)}:{FormatResourceId(entityId)}";

    private static (string Key, string Description, bool IsPrimary)[] BuildCanonicalResources(
        ExecutionQueueItem item,
        IReadOnlyList<long>? personIds,
        IReadOnlyList<ExecutionQueueResourceDescriptor>? declaredResources
    )
    {
        var resources = new List<(string Key, string Description, bool IsPrimary)>
        {
            (EntityResourceKey(item.EntityType, item.EntityId!.Value),
                $"la entidad {item.EntityType} #{item.EntityId.Value}", true)
        };
        if (!ExecutionQueueTypes.UsesPerPersonReconciliationChildren(item.JobType, item.EntityType))
        {
            resources.AddRange((personIds ?? Array.Empty<long>())
                .Where(x => x > 0)
                .Distinct()
                .Select(x => ($"person-access:{FormatResourceId(x)}", $"el acceso efectivo de la Identidad #{x}", false)));
        }
        resources.AddRange((declaredResources ?? Array.Empty<ExecutionQueueResourceDescriptor>())
            .Select(x => (NormalizeDeclaredResourceKey(x.Key), x.Description.Trim(), false)));
        return resources
            .GroupBy(x => x.Key, StringComparer.Ordinal)
            .Select(x => x.OrderByDescending(value => value.IsPrimary).First())
            .OrderBy(x => x.Key, StringComparer.Ordinal)
            .ToArray();
    }

    private static void WriteCanonicalJson(
        Utf8JsonWriter writer,
        JsonElement element
    )
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (var property in element.EnumerateObject().OrderBy(x => x.Name, StringComparer.Ordinal))
                {
                    writer.WritePropertyName(property.Name);
                    WriteCanonicalJson(writer, property.Value);
                }
                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var value in element.EnumerateArray())
                {
                    WriteCanonicalJson(writer, value);
                }
                writer.WriteEndArray();
                break;
            default:
                element.WriteTo(writer);
                break;
        }
    }

    private static string NormalizeDeclaredResourceKey(
        string value
    )
    {
        var normalized = value.Trim().ToLowerInvariant();
        if (normalized.Length is 0 or > 512
            || normalized.Any(x => !(char.IsAsciiLetterOrDigit(x) || x is ':' or '-' or '_' or '.')))
        {
            throw new InvalidOperationException("La clave de recurso adicional contiene caracteres no permitidos.");
        }
        return normalized;
    }

    private static string NormalizeResourceSegment(
        string value
    )
    {
        var normalized = new string(value.Trim().ToLowerInvariant()
            .Select(x => char.IsAsciiLetterOrDigit(x) ? x : '-')
            .ToArray());
        return string.IsNullOrWhiteSpace(normalized) ? "entity" : normalized;
    }

    private static string FormatResourceId(
        long value
    )
    {
        return value.ToString("D20", CultureInfo.InvariantCulture);
    }
}
