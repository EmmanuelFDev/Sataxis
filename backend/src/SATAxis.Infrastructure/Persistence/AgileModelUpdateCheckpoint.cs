using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Agile;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Infrastructure.Persistence;

/// <summary>Autoridad, concurrencia e idempotencia de altas, ediciones y bajas de raíces Agile.</summary>
internal sealed class AgileModelUpdateCheckpoint
{
    private readonly AccessChangeEntitySnapshot _snapshot;
    private readonly UpdateIntent? _intent;
    private readonly string? _baseRowVersion;
    private readonly GovernedCommandApplicationCheckpoint? _lifecycle;
    private readonly OperationReasonContinuation _reason;
    private IReadOnlyCollection<long> _personIds = [];
    private Guid _publicId;
    private CatalogResponsibilityNotice.Snapshot? _noticeBefore;
    private AgileModelUpdateCheckpoint(AccessChangeEntitySnapshot snapshot, UpdateIntent intent, string baseRowVersion,
        OperationReasonContinuation reason)
    { _snapshot = snapshot; _intent = intent; _baseRowVersion = baseRowVersion; _reason = reason; }

    private AgileModelUpdateCheckpoint(AccessChangeEntitySnapshot snapshot, GovernedCommandApplicationCheckpoint lifecycle,
        OperationReasonContinuation reason)
    { _snapshot = snapshot; _lifecycle = lifecycle; _reason = reason; }

    public bool Applied => _snapshot.AppliedAt.HasValue;

    public static async Task<AgileModelUpdateCheckpoint?> ReadAsync(SataxisDbContext db, string entityType, long entityId,
        string afterJson, long? taskId, CancellationToken cancellationToken)
    {
        if (!taskId.HasValue) throw new InvalidOperationException("La aplicación del modelo Agile necesita su tarea gobernada.");
        var task = await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking()
            .SingleAsync(value => value.Id == taskId.Value && !value.IsDeleted, cancellationToken);
        var reason = OperationReasonContinuation.FromPayload(task.PayloadJson, task.PublicId)
            ?? throw new InvalidOperationException("La tarea Agile no conserva la procedencia de Motivo.");
        using var payload = JsonDocument.Parse(task.PayloadJson);
        var isVersionedUpdate = task.OperationType is ExecutionOperationTypes.UpdateAttributes
            or ExecutionOperationTypes.Activate
            or ExecutionOperationTypes.Deactivate;
        if (!isVersionedUpdate)
        {
            if ((payload.RootElement.TryGetProperty("updateIntent", out var otherIntent) && otherIntent.ValueKind != JsonValueKind.Null)
                || (payload.RootElement.TryGetProperty("baseRowVersion", out var otherVersion) && otherVersion.ValueKind != JsonValueKind.Null))
                throw new InvalidOperationException("Una propuesta de edición Agile no puede ejecutarse como otra operación.");
            // Retirar ambos metadatos tampoco convierte una edición persistida en un alta o una baja.
            if (task.OperationType == ExecutionOperationTypes.Create)
            {
                var existing = await db.AccessChangeEntitySnapshots.AsNoTracking().SingleOrDefaultAsync(
                    value => value.ExecutionQueueItemId == task.Id && !value.IsDeleted, cancellationToken);
                if (existing is not null)
                {
                    using var before = JsonDocument.Parse(existing.BeforeJson);
                    if (before.RootElement.ValueKind != JsonValueKind.Object || before.RootElement.EnumerateObject().Any())
                        throw new InvalidOperationException("Una edición Agile con estado anterior no puede aplicarse como un alta.");
                }
            }
            if (task.OperationType == ExecutionOperationTypes.Delete)
            {
                using var proposed = JsonDocument.Parse(afterJson);
                if (proposed.RootElement.EnumerateObject().Any()
                    && (!proposed.RootElement.TryGetProperty("IsDeleted", out var deleted) || deleted.ValueKind != JsonValueKind.True))
                    throw new InvalidOperationException("La propuesta Agile no corresponde a una baja.");
            }
            var lifecycle = await GovernedCommandApplicationCheckpoint.ReadAsync(db, taskId, entityType, entityId,
                entityType == nameof(AgileRole) ? ExecutionQueueTypes.AgileRoleModelApplication : ExecutionQueueTypes.AgileStructureModelApplication,
                afterJson, [ExecutionOperationTypes.Create, ExecutionOperationTypes.Delete], cancellationToken);
            var lifecycleSnapshot = await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == task.Id
                && x.EntityType == entityType && x.EntityId == entityId && !x.IsDeleted, cancellationToken);
            var result = new AgileModelUpdateCheckpoint(lifecycleSnapshot, lifecycle, reason);
            if (result.Applied) return result;
            result._publicId = await RequireLifecycleVersionAsync(db, entityType, entityId, lifecycle, cancellationToken);
            var scope = PolicyAccessReconciliationCheckpoint.Read(task.ResultJson);
            if (scope is null || scope.EntityType != entityType || scope.EntityId != entityId)
                throw new InvalidOperationException("El comando Agile no conserva su población y sus destinos originales.");
            result._personIds = scope.PersonScopes.Keys.ToArray();
            if (task.OperationType != ExecutionOperationTypes.Create)
                result._noticeBefore = await AgileCatalogNotice.ReadAudienceAsync(db, await AgileCatalogNotice.EntityAsync(db, entityType, entityId, cancellationToken), cancellationToken);
            return result;
        }
        var expectedJob = entityType == nameof(AgileRole) ? ExecutionQueueTypes.AgileRoleModelApplication : ExecutionQueueTypes.AgileStructureModelApplication;
        if (task.EntityType != entityType || task.EntityId != entityId || task.Status != ExecutionQueueStatuses.Running || task.JobType != expectedJob)
            throw new InvalidOperationException("La tarea no puede aplicar esta propuesta Agile.");
        var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync(value => value.ExecutionQueueItemId == task.Id
            && value.EntityType == entityType && value.EntityId == entityId && !value.IsDeleted, cancellationToken);
        await db.Entry(snapshot).ReloadAsync(cancellationToken);
        GovernedModelUpdateIntent.RequireSameJson(afterJson, snapshot.AfterJson);
        var update = entityType switch
        {
            nameof(AgileTribe) => GovernedModelUpdateIntent.Require<PutAgileTribeRequest>(task, snapshot, payload.RootElement, "reason"),
            nameof(AgileSquad) => GovernedModelUpdateIntent.Require<PutAgileSquadRequest>(task, snapshot, payload.RootElement, "reason"),
            nameof(AgileChapter) => GovernedModelUpdateIntent.Require<PutAgileChapterRequest>(task, snapshot, payload.RootElement, "reason"),
            nameof(AgileGuild) => GovernedModelUpdateIntent.Require<PutAgileGuildRequest>(task, snapshot, payload.RootElement, "reason"),
            nameof(AgileRole) => GovernedModelUpdateIntent.Require<PutAgileRoleRequest>(task, snapshot, payload.RootElement, "reason"),
            _ => throw new InvalidOperationException("El tipo de edición Agile no es válido.")
        };
        RequireOperationMatchesStatusTransition(task.OperationType, snapshot.BeforeJson, snapshot.AfterJson);
        ModelChangeOperations.RequireCoverage(payload.RootElement, ModelChangeOperations.ForLifecycleUpdate(update.Intent,
            IsActiveStatus(ReadStatus(snapshot.BeforeJson)), IsActiveStatus(ReadStatus(snapshot.AfterJson))), task.OperationType);
        var checkpoint = new AgileModelUpdateCheckpoint(snapshot, update.Intent!, update.Version!, reason);
        if (checkpoint.Applied) return checkpoint;
        await SATAxis.Infrastructure.Operations.ModelChangeApprovalGate.RequireAsync(db, task.Id, cancellationToken);
        var version = update.Version;
        checkpoint._publicId = entityType switch
        {
            nameof(AgileTribe) => await RequireVersionAsync<AgileTribe>(db, entityId, version, cancellationToken),
            nameof(AgileSquad) => await RequireVersionAsync<AgileSquad>(db, entityId, version, cancellationToken),
            nameof(AgileChapter) => await RequireVersionAsync<AgileChapter>(db, entityId, version, cancellationToken),
            nameof(AgileGuild) => await RequireVersionAsync<AgileGuild>(db, entityId, version, cancellationToken),
            nameof(AgileRole) => await RequireVersionAsync<AgileRole>(db, entityId, version, cancellationToken),
            _ => throw new InvalidOperationException("El tipo de edición Agile no es válido.")
        };
        checkpoint._noticeBefore = await AgileCatalogNotice.ReadAudienceAsync(db,
            await AgileCatalogNotice.EntityAsync(db, entityType, entityId, cancellationToken), cancellationToken);
        return checkpoint;
    }

    private static void RequireOperationMatchesStatusTransition(string operationType, string beforeJson, string afterJson)
    {
        var wasActive = IsActiveStatus(ReadStatus(beforeJson));
        var willBeActive = IsActiveStatus(ReadStatus(afterJson));

        if (operationType == ExecutionOperationTypes.Activate && (wasActive || !willBeActive))
            throw new InvalidOperationException("La propuesta Agile de activación no cambia el estado de inactivo a activo.");
        if (operationType == ExecutionOperationTypes.Deactivate && (!wasActive || willBeActive))
            throw new InvalidOperationException("La propuesta Agile de desactivación no cambia el estado de activo a inactivo.");
        if (operationType == ExecutionOperationTypes.UpdateAttributes && wasActive != willBeActive)
            throw new InvalidOperationException("Una propuesta Agile que cambia el estado activo debe ejecutarse como Activar o Desactivar.");
    }

    private static string ReadStatus(string json)
    {
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (property.Name.Equals("Status", StringComparison.OrdinalIgnoreCase)
                    && property.Value.ValueKind == JsonValueKind.String)
                    return property.Value.GetString() ?? string.Empty;
            }
        }
        throw new InvalidOperationException("La propuesta Agile no contiene un estado válido.");
    }

    private static bool IsActiveStatus(string status) =>
        status.Equals("Activo", StringComparison.OrdinalIgnoreCase)
        || status.Equals("Active", StringComparison.OrdinalIgnoreCase);

    private static async Task<Guid> RequireVersionAsync<T>(SataxisDbContext db, long id, string? version, CancellationToken cancellationToken)
        where T : PublicEntity
    {
        var fresh = await db.Set<T>().AsNoTracking().SingleAsync(value => value.Id == id && !value.IsDeleted, cancellationToken);
        UpdateVersion.RequireMatch(version, fresh.RowVersion);
        var tracked = await db.Set<T>().SingleAsync(value => value.Id == id && !value.IsDeleted, cancellationToken);
        db.Entry(tracked).Property(value => value.RowVersion).OriginalValue = UpdateVersion.RequireMatch(version, tracked.RowVersion);
        return fresh.PublicId;
    }

    public async Task CompleteAsync(SataxisDbContext db, IAuditWriter audit, string afterJson, CancellationToken cancellationToken)
    {
        if (_lifecycle is not null) await _lifecycle.CompleteAsync(db, _personIds, cancellationToken);
        _snapshot.AppliedAt = DateTimeOffset.UtcNow;
        _snapshot.EffectiveSnapshotHash = ExecutionQueueModelRegistration.ComputeCanonicalJsonHash(afterJson);
        await db.SaveChangesAsync(cancellationToken);
        await audit.WriteOperationReasonAsync("ApplyAgileModelChange", _snapshot.EntityType, _publicId,
            JsonSerializer.Deserialize<JsonElement>(_snapshot.BeforeJson),
            new { _snapshot.ExecutionQueueItemId, BaseRowVersion = _baseRowVersion,
                Profile = JsonSerializer.Deserialize<JsonElement>(afterJson), Intent = _intent },
            _reason.Reason, _reason.Context, cancellationToken,
            module: "Organización Agile", category: "Modelo de acceso",
            message: "El Worker aplicó la propuesta Agile conservando su versión base y su intención de edición.");
        await AgileCatalogNotice.CaptureRootAsync(db, _snapshot.EntityType, _snapshot.EntityId,
            _snapshot.ExecutionQueueItemId, _noticeBefore, cancellationToken);
    }

    private static Task<Guid> RequireLifecycleVersionAsync(SataxisDbContext db, string entityType, long entityId,
        GovernedCommandApplicationCheckpoint command, CancellationToken ct) => entityType switch
    {
        nameof(AgileTribe) => RequireLifecycleVersionAsync<AgileTribe>(db, entityId, command, ct),
        nameof(AgileSquad) => RequireLifecycleVersionAsync<AgileSquad>(db, entityId, command, ct),
        nameof(AgileChapter) => RequireLifecycleVersionAsync<AgileChapter>(db, entityId, command, ct),
        nameof(AgileGuild) => RequireLifecycleVersionAsync<AgileGuild>(db, entityId, command, ct),
        nameof(AgileRole) => RequireLifecycleVersionAsync<AgileRole>(db, entityId, command, ct),
        _ => throw new InvalidOperationException("El tipo del comando Agile no es válido.")
    };

    private static async Task<Guid> RequireLifecycleVersionAsync<T>(SataxisDbContext db, long id,
        GovernedCommandApplicationCheckpoint command, CancellationToken ct) where T : PublicEntity
    {
        var entity = await db.Set<T>().IgnoreQueryFilters().SingleAsync(x => x.Id == id, ct);
        await db.Entry(entity).ReloadAsync(ct);
        command.RequireVersion(entity.RowVersion);
        return entity.PublicId;
    }
}
