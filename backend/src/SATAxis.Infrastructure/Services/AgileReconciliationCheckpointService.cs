using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Configuration;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

/// <summary>Captura el alcance antes de mutar el agregado y lo conserva en la transacción del modelo.</summary>
public sealed class AgileReconciliationCheckpointService(SataxisDbContext db)
{
    public async Task CaptureAsync(long queueId, string entityType, long entityId, string afterJson,
        CancellationToken cancellationToken, bool preparing = false)
    {
        var queue = await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking().IgnoreQueryFilters()
            .SingleAsync(x => x.Id == queueId && !x.IsDeleted, cancellationToken);
        if ((!preparing && queue.Status != ExecutionQueueStatuses.Running
                || preparing && queue.Attempts > 0)
            || queue.EntityType != entityType || queue.EntityId != entityId)
            throw new InvalidOperationException(
                "La tarea en ejecución no corresponde al cambio Agile cuyo alcance debe conservar.");
        var existing = PolicyAccessReconciliationCheckpoint.Read(queue.ResultJson);
        if (existing is not null)
        {
            if (existing.EntityType != entityType || existing.EntityId != entityId)
                throw new InvalidOperationException("El checkpoint de reconciliación corresponde a otro cambio.");
            return;
        }
        if (queue.Attempts > 0)
            throw new InvalidOperationException("La tarea Agile en ejecución no conserva su alcance original; no puede ampliarse al aplicarla.");

        using var payload = JsonDocument.Parse(string.IsNullOrWhiteSpace(queue.PayloadJson) ? "{}" : queue.PayloadJson);
        var beforeJson = ReadValue(payload.RootElement, "beforeJson") ?? "{}";
        using var before = JsonDocument.Parse(beforeJson);
        using var after = JsonDocument.Parse(afterJson);
        var effectiveDate = DateTimeOffset.UtcNow;
        var wasEffective = IsEffective(before.RootElement, effectiveDate);
        var willBeEffective = IsEffective(after.RootElement, effectiveDate);
        var previousEnd = ReadValue(before.RootElement, "ValidTo") ?? ReadValue(before.RootElement, "EndDate");
        var nextEnd = ReadValue(after.RootElement, "ValidTo") ?? ReadValue(after.RootElement, "EndDate");
        var renewed = DateTimeOffset.TryParse(previousEnd, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var oldEnd)
            && (nextEnd is null || DateTimeOffset.TryParse(nextEnd, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var newEnd) && newEnd > oldEnd)
            && EffectiveAccessCalculationService.IsActive(ReadValue(after.RootElement, "Status"));
        var parentChanged = ReadValue(before.RootElement, "TribeId") != ReadValue(after.RootElement, "TribeId");
        var hasAccessChanges = renewed || wasEffective != willBeEffective || parentChanged && (wasEffective || willBeEffective);
        var query = db.PersonAgileRoleAssignments.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.PersonId > 0 && x.Status != "Removido" && x.Status != "Removed");
        query = entityType switch
        {
            "AgileRole" => query.Where(x => x.AgileRoleId == entityId && x.Status != "Cancelado" && x.Status != "Cancelled"),
            "AgileTribe" => query.Where(x => x.TribeId == entityId
                || x.SquadId.HasValue && db.AgileSquads.IgnoreQueryFilters().Any(s => !s.IsDeleted && s.Id == x.SquadId && s.TribeId == entityId)),
            "AgileSquad" => query.Where(x => x.SquadId == entityId),
            "AgileChapter" => query.Where(x => x.ChapterId == entityId),
            "AgileGuild" => query.Where(x => x.GuildId == entityId),
            "AgileStructureRoleConfiguration" => query.Where(x =>
                (x.Status == "Activo" || x.Status == "Active" || x.Status == "Temporal"
                    || x.Status == "Pendiente de baja" || x.Status == "Baja fallida") &&
                db.AgileStructureRoleConfigurations.IgnoreQueryFilters().Any(c => c.Id == entityId
                    && c.AgileRoleId == x.AgileRoleId && c.StructureType == x.StructureType
                    && c.TribeId == x.TribeId && c.SquadId == x.SquadId
                    && c.ChapterId == x.ChapterId && c.GuildId == x.GuildId)),
            _ => throw new InvalidOperationException("El tipo de cambio Agile no admite este checkpoint.")
        };
        // Los metadatos que no cambian acceso no necesitan trabajo por Identidad.
        var assignments = hasAccessChanges || entityType == "AgileStructureRoleConfiguration"
            ? (await query.Select(x => new { x.Id, x.PersonId }).ToArrayAsync(cancellationToken))
                .Select(x => (x.Id, x.PersonId)).ToArray()
            : Array.Empty<(long Id, long PersonId)>();
        var scopes = new Dictionary<long, PolicyAccessReconciliationScope>();
        var scopeService = new PolicyAccessReconciliationScopeService(db);
        var materializer = new PolicyAccessReconciliationScopeMaterializer(db);
        var selection = new AgileReconciliationSourceSelectionService(db);
        var assignmentIds = assignments.Select(x => x.Id).ToArray();
        var eligibleBefore = await selection.GetEligibleAssignmentsAsync(assignmentIds, entityType, entityId,
            before.RootElement, wasEffective, effectiveDate, cancellationToken);
        var eligibleAfter = await selection.GetEligibleAssignmentsAsync(assignmentIds, entityType, entityId,
            after.RootElement, willBeEffective, effectiveDate, cancellationToken);
        foreach (var person in assignments.GroupBy(x => x.PersonId))
        {
            // Una prórroga puede aprobarse después del fin anterior. Conservar sus destinos
            // permite recuperarlos entonces, siempre con la política de acceso que corresponda.
            var previousIds = renewed ? [] : person.Where(x => eligibleBefore.Contains(x.Id)).Select(x => x.Id).ToArray();
            var nextIds = person.Where(x => renewed || eligibleAfter.Contains(x.Id)).Select(x => x.Id).ToArray();
            var effectiveBeforeJson = previousIds.Length > 0 ? beforeJson : "{}";
            var effectiveAfterJson = nextIds.Length > 0 ? afterJson : "{}";
            var scope = entityType == "AgileStructureRoleConfiguration"
                ? AgileConfigurationAccessDelta.Read(effectiveBeforeJson, effectiveAfterJson)
                : PolicyAccessReconciliationScope.Empty;
            var physical = await materializer.MaterializeAsync(scope, cancellationToken);
            if (entityType == "AgileStructureRoleConfiguration")
            {
                var reverse = AgileConfigurationAccessDelta.Read(effectiveAfterJson, effectiveBeforeJson);
                var added = await materializer.MaterializeAsync(new(
                    reverse.RemovedRequestedTechnicalRoleIds ?? [], reverse.RemovedTechnicalRoleIds ?? [],
                    reverse.RemovedTechnicalPermissionIds ?? []), cancellationToken);
                physical = physical with
                {
                    GrantTechnicalRoleIds = added.TechnicalRoleIds.Except(physical.RemovedTechnicalRoleIds ?? []).ToArray(),
                    GrantTechnicalPermissionIds = added.TechnicalPermissionIds.Except(physical.RemovedTechnicalPermissionIds ?? []).ToArray(),
                    RemovedTechnicalRoleIds = (physical.RemovedTechnicalRoleIds ?? []).Except(added.TechnicalRoleIds).ToArray(),
                    RemovedTechnicalPermissionIds = (physical.RemovedTechnicalPermissionIds ?? []).Except(added.TechnicalPermissionIds).ToArray()
                };
                physical = physical with
                {
                    ReconcileRemovedTargets = false,
                    TechnicalRoleIds = physical.GrantTechnicalRoleIds!.Union(physical.RemovedTechnicalRoleIds!).ToArray(),
                    TechnicalPermissionIds = physical.GrantTechnicalPermissionIds!.Union(physical.RemovedTechnicalPermissionIds!).ToArray()
                };
            }
            else
            {
                var previous = hasAccessChanges ? await materializer.MaterializeAsync(
                    await scopeService.ForAgileAssignmentsAsync(person.Key, previousIds, cancellationToken, includeSourceHistory: false), cancellationToken)
                    : PolicyAccessReconciliationScope.Empty;
                var next = hasAccessChanges ? await materializer.MaterializeAsync(
                    await scopeService.ForAgileAssignmentsAsync(person.Key, nextIds, cancellationToken, includeSourceHistory: false), cancellationToken)
                    : PolicyAccessReconciliationScope.Empty;
                var addedRoles = next.TechnicalRoleIds.Except(previous.TechnicalRoleIds).ToArray();
                var addedPermissions = next.TechnicalPermissionIds.Except(previous.TechnicalPermissionIds).ToArray();
                var removedRoles = previous.TechnicalRoleIds.Except(next.TechnicalRoleIds).ToArray();
                var removedPermissions = previous.TechnicalPermissionIds.Except(next.TechnicalPermissionIds).ToArray();
                physical = new([], addedRoles.Union(removedRoles).ToArray(), addedPermissions.Union(removedPermissions).ToArray())
                {
                    GrantTechnicalRoleIds = addedRoles,
                    GrantTechnicalPermissionIds = addedPermissions,
                    ReconcileRemovedTargets = false,
                    RemovedTechnicalRoleIds = removedRoles,
                    RemovedTechnicalPermissionIds = removedPermissions
                };
            }
            if (physical.HasTechnicalTargets)
                scopes[person.Key] = physical with
                {
                    ReconcileAccountSelection = (physical.GrantTechnicalRoleIds?.Count ?? 0) > 0
                        || (physical.GrantTechnicalPermissionIds?.Count ?? 0) > 0
                };
        }
        var tracked = db.ExecutionQueueItems.Local.SingleOrDefault(x => x.Id == queueId);
        if (tracked is null) { db.Attach(queue); tracked = queue; }
        tracked.ResultJson = new PolicyAccessReconciliationCheckpoint(entityType, entityId, scopes).Write(queue.ResultJson);
        await TemporalAccessDestinationBinding.CaptureAsync(db, tracked, cancellationToken);
    }

    private static bool IsEffective(JsonElement snapshot, DateTimeOffset effectiveDate)
    {
        if (!snapshot.EnumerateObject().Any()
            || string.Equals(ReadValue(snapshot, "IsDeleted"), "True", StringComparison.OrdinalIgnoreCase))
            return false;
        DateTimeOffset? Date(string name)
        {
            var value = ReadValue(snapshot, name);
            if (value is null) return null;
            if (!DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var date))
                throw new InvalidOperationException("La vigencia del cambio Agile no contiene una fecha válida.");
            return date;
        }
        return EffectiveAccessCalculationService.IsActive(ReadValue(snapshot, "Status"))
            && EffectiveAccessCalculationService.IsWithin(
                Date("ValidFrom") ?? Date("StartDate"), Date("ValidTo") ?? Date("EndDate"), effectiveDate);
    }

    private static string? ReadValue(JsonElement value, string name)
    {
        if (value.ValueKind != JsonValueKind.Object)
            throw new InvalidOperationException("El snapshot del cambio Agile no es un objeto válido.");
        foreach (var property in value.EnumerateObject())
            if (property.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                return property.Value.ValueKind == JsonValueKind.Null ? null : property.Value.ToString();
        return null;
    }
}
