using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Confirma población y destinos del cambio formal sin escribir la reserva del Worker.</summary>
internal sealed class ModelPopulationReconciliationCheckpointService(SataxisDbContext db)
{
    public async Task<(ExecutionQueueItem Queue, AccessChangeEntitySnapshot Snapshot)> ReadCommandAsync(
        long queueId, string entityType, long entityId, CancellationToken ct)
    {
        var queue = await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking().IgnoreQueryFilters()
            .SingleOrDefaultAsync(x => x.Id == queueId && !x.IsDeleted, ct);
        if (queue is null || queue.EntityType != entityType || queue.EntityId != entityId
            || !Handles(queue) || queue.Status != ExecutionQueueStatuses.Running
            || queue.OperationType is not (ExecutionOperationTypes.Create or ExecutionOperationTypes.UpdateAttributes
                or ExecutionOperationTypes.ChangeTechnicalComposition or ExecutionOperationTypes.Activate or ExecutionOperationTypes.Deactivate
                or ExecutionOperationTypes.Move or ExecutionOperationTypes.Delete
                or ExecutionOperationTypes.AddPosition or ExecutionOperationTypes.RemovePosition
                or ExecutionOperationTypes.AddContextualLaborRole or ExecutionOperationTypes.RemoveContextualLaborRole
                or ExecutionOperationTypes.AddLaborRole or ExecutionOperationTypes.RemoveLaborRole))
            throw new InvalidOperationException("La tarea no puede aplicar esta propuesta de modelo formal.");
        using var document = JsonDocument.Parse(queue.PayloadJson);
        var payload = document.RootElement;
        if (payload.GetProperty("entityType").GetString() != queue.EntityType
            || payload.GetProperty("entityId").GetInt64() != entityId
            || payload.GetProperty("operationType").GetString() != queue.OperationType
            || payload.GetProperty("operationVariant").GetString() != ExpectedVariant(queue)
            || !IsPositionReconciliation(queue) && (!payload.GetProperty("execute").GetBoolean() || payload.GetProperty("dryRun").GetBoolean()))
            throw new InvalidOperationException("La definición de la tarea no corresponde al cambio aprobado del modelo formal.");
        var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == queueId
            && x.EntityType == entityType && x.EntityId == entityId && !x.IsDeleted && x.RevertedAt == null, ct);
        await db.Entry(snapshot).ReloadAsync(ct);
        GovernedModelUpdateIntent.RequireSameJson(payload.GetProperty("beforeJson").GetString(), snapshot.BeforeJson);
        GovernedModelUpdateIntent.RequireSameJson(payload.GetProperty("afterJson").GetString(), snapshot.AfterJson);
        return (queue, snapshot);
    }

    public static bool Handles(ExecutionQueueItem queue)
    {
        if (queue.EntityType == nameof(LaborRole) && queue.JobType == ExecutionQueueTypes.LaborRoleModelApplication) return true;
        if (queue.EntityType == nameof(OrganizationUnitPosition) && queue.JobType == ExecutionQueueTypes.AccessModelReconciliation
            && queue.OperationType == ExecutionOperationTypes.UpdateAttributes) return true;
        if (!(queue.EntityType == nameof(Position) && queue.JobType == ExecutionQueueTypes.PositionModelApplication
            || queue.EntityType is nameof(PositionLaborRole) or nameof(OrganizationUnit)
                && queue.JobType == ExecutionQueueTypes.AccessModelReconciliation)) return false;
        try
        {
            using var payload = JsonDocument.Parse(queue.PayloadJson);
            if (payload.RootElement.ValueKind != JsonValueKind.Object
                || !payload.RootElement.TryGetProperty("operationVariant", out var variant)) return false;
            if (queue.EntityType == nameof(OrganizationUnit)
                && queue.OperationType is ExecutionOperationTypes.Activate or ExecutionOperationTypes.Deactivate
                && variant.ValueKind == JsonValueKind.Null) return true;
            return variant.ValueKind == JsonValueKind.String && variant.GetString() == ExpectedVariant(queue);
        }
        catch (JsonException) { return false; }
    }

    private static string? ExpectedVariant(ExecutionQueueItem queue) => queue.EntityType switch
    {
        nameof(Position) => IsPositionReconciliation(queue) ? FormalOrganizationModelProposalVariants.PositionReconciliation : FormalOrganizationModelProposalVariants.Position,
        nameof(PositionLaborRole) => FormalOrganizationModelProposalVariants.PositionLaborRole,
        nameof(OrganizationUnit) => IsUnitModel(queue) ? OrganizationTreeAdministrationService.ModelOperationVariant : null,
        _ => null
    };

    private static bool IsPositionReconciliation(ExecutionQueueItem queue)
    {
        using var payload = JsonDocument.Parse(queue.PayloadJson);
        return queue.EntityType == nameof(Position) && payload.RootElement.TryGetProperty("operationVariant", out var variant)
            && variant.GetString() == FormalOrganizationModelProposalVariants.PositionReconciliation;
    }

    private static bool IsUnitModel(ExecutionQueueItem queue)
    {
        using var payload = JsonDocument.Parse(queue.PayloadJson);
        return payload.RootElement.TryGetProperty("operationVariant", out var variant)
            && variant.GetString() == OrganizationTreeAdministrationService.ModelOperationVariant;
    }

    public async Task PrepareActivationAsync(long queueId, string entityType, long entityId, CancellationToken ct)
    {
        var (queue, snapshot) = await ReadCommandAsync(queueId, entityType, entityId, ct);
        if (snapshot.AppliedAt.HasValue)
        {
            RequireAppliedScope(queue, snapshot);
            return;
        }
        await ModelChangeApprovalGate.RequireAsync(db, queueId, ct);
        if (PolicyActivationPopulationCheckpoint.Read(snapshot.ApplicationCheckpointJson) is { } existing)
        {
            RequireActivationIdentity(existing, queue);
            return;
        }
        var checkpoint = await ResolvePopulationAsync(queue, ct);
        snapshot.ApplicationCheckpointJson = new PolicyActivationPopulationCheckpoint(entityType, entityId,
            checkpoint.PersonScopes.Keys.Order().ToArray()).Write(snapshot.ApplicationCheckpointJson);
        await db.SaveChangesAsync(ct);
    }

    public async Task ResolveAsync(ExecutionQueueItem queue, AccessChangeEntitySnapshot snapshot, CancellationToken ct)
    {
        if (snapshot.AppliedAt.HasValue) { RequireAppliedScope(queue, snapshot); return; }
        var checkpoint = await ResolvePopulationAsync(queue, ct);
        var activation = PolicyActivationPopulationCheckpoint.Read(snapshot.ApplicationCheckpointJson);
        if (activation is not null)
        {
            RequireActivationIdentity(activation, queue);
            checkpoint = checkpoint with { PersonScopes = activation.PersonIds.ToDictionary(id => id,
                id => checkpoint.PersonScopes.TryGetValue(id, out var scope) ? scope
                    : throw new InvalidOperationException("La población SoD no conserva el alcance individual confirmado.")) };
        }
        // La población SoD puede incluir personas sin destinos operativos en este cambio.
        checkpoint = checkpoint with { PersonScopes = checkpoint.PersonScopes
            .Where(pair => pair.Value.HasTechnicalTargets || pair.Value.ReconcileAccountSelection)
            .ToDictionary(pair => pair.Key, pair => pair.Value) };
        var scopes = checkpoint.PersonScopes.ToDictionary(entry => entry.Key, entry => entry.Value with
        {
            ReconcileAccountSelection = entry.Value.ReconcileAccountSelection || (entry.Value.GrantTechnicalRoleIds?.Count ?? 0) > 0
                || (entry.Value.GrantTechnicalPermissionIds?.Count ?? 0) > 0
        });
        snapshot.ApplicationCheckpointJson = await TemporalAccessDestinationBinding.CaptureResultAsync(db,
            (checkpoint with { PersonScopes = scopes }).Write(snapshot.ApplicationCheckpointJson), ct);
        await db.SaveChangesAsync(ct);
    }

    public static PolicyAccessReconciliationCheckpoint RequireAppliedScope(ExecutionQueueItem queue, AccessChangeEntitySnapshot snapshot)
    {
        var checkpoint = PolicyAccessReconciliationCheckpoint.Read(snapshot.ApplicationCheckpointJson);
        if (checkpoint is null || !checkpoint.PopulationResolved || checkpoint.EntityType != queue.EntityType
            || checkpoint.EntityId != queue.EntityId)
            throw new InvalidOperationException("El modelo aplicado no conserva su alcance confirmado; el reintento no puede ampliarlo.");
        return checkpoint;
    }

    private async Task<PolicyAccessReconciliationCheckpoint> ResolvePopulationAsync(ExecutionQueueItem queue, CancellationToken ct)
    {
        var checkpoint = PolicyAccessReconciliationCheckpoint.Read(queue.ResultJson)
            ?? throw new InvalidOperationException("La tarea no conserva su alcance técnico; el modelo no puede aplicarse ni programar reconciliaciones sin él.");
        if (checkpoint.EntityType != queue.EntityType || checkpoint.EntityId != queue.EntityId)
            throw new InvalidOperationException("El alcance conservado no corresponde a la entidad de esta tarea.");
        if (await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking().IgnoreQueryFilters()
                .AnyAsync(x => x.ParentExecutionQueueItemId == queue.Id, ct))
            throw new InvalidOperationException("La tarea ya tiene hijos y no conserva su población confirmada; no se permite resolverla nuevamente.");
        var scope = checkpoint.PopulationScope
            ?? throw new InvalidOperationException("La tarea no conserva los destinos del cambio para resolver su población vigente.");
        if (scope.RequestedTechnicalRoleIds.Count > 0 || (scope.RemovedRequestedTechnicalRoleIds?.Count ?? 0) > 0)
            throw new InvalidOperationException("Los destinos físicos del cambio no están capturados; no se permite reconstruirlos al ejecutar.");
        var current = await CurrentScopeAsync(queue, null, ct);
        bool Matches(IReadOnlyCollection<long> original, IReadOnlyCollection<long> actual) => queue.EntityType == nameof(LaborRole)
            ? SameTargets(original, actual) : !actual.Except(original).Any();
        if (!Matches(scope.TechnicalRoleIds, current.TechnicalRoleIds)
            || !Matches(scope.TechnicalPermissionIds, current.TechnicalPermissionIds)
            || !Matches(scope.RemovedTechnicalRoleIds ?? [], current.RemovedTechnicalRoleIds ?? [])
            || !Matches(scope.RemovedTechnicalPermissionIds ?? [], current.RemovedTechnicalPermissionIds ?? [])
            || !Matches(scope.GrantTechnicalRoleIds ?? [], current.GrantTechnicalRoleIds ?? [])
            || !Matches(scope.GrantTechnicalPermissionIds ?? [], current.GrantTechnicalPermissionIds ?? []))
            throw new InvalidOperationException("La composición física de los destinos cambió desde la propuesta; revise y genere un cambio con el alcance vigente.");
        var hasTargets = scope.TechnicalRoleIds.Count > 0 || scope.TechnicalPermissionIds.Count > 0
            || checkpoint.PersonScopes.Values.Any(existing =>
                existing.TechnicalRoleIds.Count > 0 || existing.TechnicalPermissionIds.Count > 0);
        var query = new AccessImpactPopulationQuery(db);
        var unitScopes = queue.EntityType == nameof(OrganizationUnit) && IsUnitModel(queue)
            ? await new OrganizationTreeAdministrationService(db, null!, null!).CurrentModelScopesAsync(queue.PayloadJson, ct) : null;
        IReadOnlyList<long>? people = !hasTargets ? [] : queue.EntityType switch
        {
            nameof(Position) => (await query.GetForPositionChangeByInternalIdAsync(queue.EntityId!.Value, ct))?.PersonIds,
            nameof(OrganizationUnitPosition) => (await query.GetForOrganizationUnitPositionByInternalIdAsync(queue.EntityId!.Value, ct))?.PersonIds,
            nameof(PositionLaborRole) => await RelationshipPeopleAsync(queue, query, ct),
            nameof(OrganizationUnit) => unitScopes is not null ? unitScopes.Keys.Order().ToArray()
                : (await query.GetForOrganizationUnitByInternalIdAsync(queue.EntityId!.Value, ct))?.PersonIds,
            _ => (await query.GetForLaborRoleByInternalIdAsync(queue.EntityId!.Value, ct))?.PersonIds
        };
        if (people is null) throw new InvalidOperationException("No se pudo resolver la población vigente del cambio formal.");
        var authorized = checkpoint.PersonScopes.Values.Append(scope).ToArray();
        var roles = authorized.SelectMany(x => x.TechnicalRoleIds).ToHashSet();
        var permissions = authorized.SelectMany(x => x.TechnicalPermissionIds).ToHashSet();
        var grants = authorized.SelectMany(x => x.GrantTechnicalRoleIds ?? []).ToHashSet();
        var permissionGrants = authorized.SelectMany(x => x.GrantTechnicalPermissionIds ?? []).ToHashSet();
        var removals = authorized.SelectMany(x => x.RemovedTechnicalRoleIds ?? []).ToHashSet();
        var permissionRemovals = authorized.SelectMany(x => x.RemovedTechnicalPermissionIds ?? []).ToHashSet();
        var scopes = new Dictionary<long, PolicyAccessReconciliationScope>();
        foreach (var personId in people.Where(id => id > 0).Distinct().Order())
        {
            if (queue.EntityType != nameof(LaborRole))
            {
                var individual = unitScopes is not null ? unitScopes[personId] : await CurrentScopeAsync(queue, personId, ct);
                if (individual.TechnicalRoleIds.Except(roles).Any()
                    || individual.TechnicalPermissionIds.Except(permissions).Any()
                    || (individual.GrantTechnicalRoleIds ?? []).Except(grants).Any()
                    || (individual.GrantTechnicalPermissionIds ?? []).Except(permissionGrants).Any()
                    || (individual.RemovedTechnicalRoleIds ?? []).Except(removals).Any()
                    || (individual.RemovedTechnicalPermissionIds ?? []).Except(permissionRemovals).Any())
                    throw new InvalidOperationException("La Persona requiere destinos fuera del alcance registrado del modelo formal; revise la propuesta.");
                scopes[personId] = individual;
            }
            else scopes[personId] = checkpoint.PersonScopes.TryGetValue(personId, out var existing) ? existing : scope;
        }
        return checkpoint with { PersonScopes = scopes, PopulationResolved = true };
    }

    private Task<PolicyAccessReconciliationScope> CurrentScopeAsync(ExecutionQueueItem queue, long? personId, CancellationToken ct)
        => queue.EntityType switch
        {
            nameof(Position) => IsPositionReconciliation(queue)
                ? new FormalAssignmentReconciliationCheckpointService(db).ForPositionReconciliationAsync(personId, queue.EntityId!.Value, ct)
                : new FormalAssignmentReconciliationCheckpointService(db).ForPositionChangeAsync(personId, queue.EntityId!.Value, queue.PayloadJson, ct),
            nameof(OrganizationUnitPosition) => new FormalAssignmentReconciliationCheckpointService(db).ForContextualModelChangeAsync(personId, queue.EntityId!.Value, queue.PayloadJson, ct),
            nameof(PositionLaborRole) => new FormalAssignmentReconciliationCheckpointService(db).ForPositionRoleChangeAsync(personId, queue.PayloadJson, ct),
            nameof(OrganizationUnit) => IsUnitModel(queue)
                ? new OrganizationTreeAdministrationService(db, null!, null!).CurrentModelPopulationScopeAsync(queue.PayloadJson, ct)
                : new FormalAssignmentReconciliationCheckpointService(db).ForUnitStateChangeAsync(personId, queue.EntityId!.Value, queue.PayloadJson, ct),
            _ => new PolicyAccessReconciliationScopeService(db).ForLaborRoleChangeAsync(personId, queue.PayloadJson, ct)
        };

    private static async Task<IReadOnlyList<long>> RelationshipPeopleAsync(ExecutionQueueItem queue, AccessImpactPopulationQuery query, CancellationToken ct)
    {
        using var payload = JsonDocument.Parse(queue.PayloadJson);
        var positions = FormalRoleLinkChangeScope.ReadPositionIds(payload.RootElement.GetProperty("beforeJson").GetString()!,
            payload.RootElement.GetProperty("afterJson").GetString()!);
        var people = new HashSet<long>();
        foreach (var positionId in positions)
            people.UnionWith((await query.GetForPositionChangeByInternalIdAsync(positionId, ct)
                ?? throw new InvalidOperationException("No se pudo resolver una Posición del cambio de vínculo.")).PersonIds);
        return people.Order().ToArray();
    }

    private static bool SameTargets(IReadOnlyCollection<long> left, IReadOnlyCollection<long> right)
        => left.ToHashSet().SetEquals(right);

    private static void RequireActivationIdentity(PolicyActivationPopulationCheckpoint checkpoint, ExecutionQueueItem queue)
    {
        if (checkpoint.EntityType != queue.EntityType || checkpoint.EntityId != queue.EntityId)
            throw new InvalidOperationException("La población SoD no corresponde a la entidad de esta tarea.");
    }
}
