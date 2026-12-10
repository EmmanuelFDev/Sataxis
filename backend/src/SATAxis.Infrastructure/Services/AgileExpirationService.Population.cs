using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Infrastructure.Services;

public sealed partial class AgileExpirationService
{
    internal async Task<bool> PrepareValidityClaimAsync(ExecutionQueueItem queue, DateTimeOffset now, CancellationToken ct)
    {
        var starting = queue.RequestSource == "SATAxis.AgileValidity";
        if ((!starting && queue.RequestSource != "SATAxis.AgileExpiration") || queue.JobType != ExecutionQueueTypes.AccessModelReconciliation
            || queue.Attempts != 0 || queue.EntityId is not long sourceId)
            return true;

        var definition = ParseObject(queue.PayloadJson);
        var sourceType = ReadString(definition, "sourceType");
        var eventType = starting ? "AgileActivation" : "AgileExpiration";
        if (!SourceTypes.Contains(sourceType, StringComparer.Ordinal)
            || definition.GetValueOrDefault(starting ? "activationAt" : "expirationAt") is not JsonElement { ValueKind: JsonValueKind.String } date
            || !date.TryGetDateTimeOffset(out var boundary)
            || queue.EntityType != $"{eventType}:{sourceType}:{boundary.UtcTicks}")
            return true; // El Worker informa las programaciones inválidas con su validación habitual.

        if (boundary > now) return false;
        var approvalId = starting && sourceType == nameof(PersonAgileRoleAssignment) ? ReadAccountActivationApprovalId(definition) : null;
        var current = approvalId.HasValue
            ? await ReadAccountPreparationStartAsync(sourceId, approvalId.Value, ct)
            : await ReadCurrentBoundaryAsync(sourceType, sourceId, starting, ct);
        if (current != boundary) return false;

        var scopes = await ReadValidityScopesAsync(sourceType, sourceId, boundary, starting, ct);
        if (approvalId.HasValue) scopes = LimitAccountActivationScopes(scopes, queue.ResultJson);
        await RefreshValidityPopulationAsync(queue, sourceId, scopes, ct);
        var personIds = scopes.Keys.Order().ToArray();

        var payload = JsonNode.Parse(queue.PayloadJson)!.AsObject();
        var population = JsonSerializer.SerializeToNode(personIds);
        if (!JsonNode.DeepEquals(payload["personIds"], population))
        {
            payload["personIds"] = population;
            payload["affectedPersons"] = personIds.Length;
            queue.PayloadJson = payload.ToJsonString();
        }
        return true;
    }

    private static IReadOnlyDictionary<long, PolicyAccessReconciliationScope> LimitAccountActivationScopes(
        IReadOnlyDictionary<long, PolicyAccessReconciliationScope> current, string approvedJson)
    {
        var approved = PolicyAccessReconciliationCheckpoint.Read(approvedJson)
            ?? throw new InvalidOperationException("El inicio Agile no conserva sus destinos técnicos aprobados.");
        var result = new Dictionary<long, PolicyAccessReconciliationScope>();
        foreach (var (personId, scope) in current)
        {
            if (!approved.PersonScopes.TryGetValue(personId, out var frozen)) continue;
            var roles = scope.TechnicalRoleIds.Intersect(frozen.TechnicalRoleIds).Order().ToArray();
            var permissions = scope.TechnicalPermissionIds.Intersect(frozen.TechnicalPermissionIds).Order().ToArray();
            result[personId] = scope with { TechnicalRoleIds = roles, TechnicalPermissionIds = permissions,
                GrantTechnicalRoleIds = roles, GrantTechnicalPermissionIds = permissions, AccountIds = frozen.AccountIds };
        }
        return result;
    }

    private async Task<bool> RefreshValidityPopulationAsync(ExecutionQueueItem queue, long sourceId,
        IReadOnlyDictionary<long, PolicyAccessReconciliationScope> current, CancellationToken ct)
    {
        var checkpoint = PolicyAccessReconciliationCheckpoint.Read(queue.ResultJson);
        if (checkpoint is null || checkpoint.EntityType != queue.EntityType || checkpoint.EntityId != sourceId)
            throw new InvalidOperationException("La transición Agile no conserva el alcance de su fuente.");
        var scopes = current.ToDictionary(x => x.Key, x => x.Value with
        {
            AccountIds = checkpoint.PersonScopes.GetValueOrDefault(x.Key)?.AccountIds
        });
        var result = (checkpoint with { PersonScopes = scopes }).Write(queue.ResultJson);
        if (result == queue.ResultJson) return false;
        queue.ResultJson = await TemporalAccessDestinationBinding.AppendMissingAsync(_db, result, ct);
        return true;
    }

    private async Task<IReadOnlyDictionary<long, PolicyAccessReconciliationScope>> ReadValidityScopesAsync(
        string sourceType, long sourceId, DateTimeOffset boundary, bool starting, CancellationToken ct)
    {
        if (!starting && boundary == DateTimeOffset.MinValue) return new Dictionary<long, PolicyAccessReconciliationScope>();
        var rows = await ReadValidityAssignmentScopesAsync(
            new PolicyAccessReconciliationScopeService(_db).AgileAssignmentsForSource(sourceType, sourceId),
            boundary, starting, includeAgilePlans: sourceType != nameof(PersonAgileRoleAssignment), ct);
        return MergeValidityPersonScopes(rows, starting);
    }

    private sealed record ValidityAssignmentScope(long AssignmentId, long PersonId, PolicyAccessReconciliationScope Scope);

    // La misma autoridad y el mismo cálculo que la lectura individual. Sólo cambia
    // la cantidad de asignaciones leídas por viaje; no se amplía ningún destino.
    private async Task<IReadOnlyDictionary<long, IReadOnlyDictionary<long, PolicyAccessReconciliationScope>>>
        ReadAssignmentExpirationScopesAsync(long[] assignmentIds, DateTimeOffset boundary, CancellationToken ct)
    {
        var source = _db.PersonAgileRoleAssignments.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && assignmentIds.Contains(x.Id));
        var rows = await ReadValidityAssignmentScopesAsync(source, boundary, starting: false, includeAgilePlans: false, ct);
        var byAssignment = rows.ToLookup(row => row.AssignmentId);
        return assignmentIds.ToDictionary(id => id, id => MergeValidityPersonScopes(byAssignment[id], starting: false));
    }

    private async Task<IReadOnlyList<ValidityAssignmentScope>> ReadValidityAssignmentScopesAsync(
        IQueryable<PersonAgileRoleAssignment> sourceAssignments, DateTimeOffset boundary, bool starting,
        bool includeAgilePlans, CancellationToken ct)
    {
        if (!starting && boundary == DateTimeOffset.MinValue) return [];
        // El inicio pertenece al intervalo. El fin se evalúa inmediatamente antes de alcanzarlo.
        var effectiveAt = starting ? boundary : boundary.ToUniversalTime().AddTicks(-1);
        var assignments = AgileEffectiveAssignmentQuery.DeclaredAt(sourceAssignments, effectiveAt)
            .Where(x => x.CreatedAt <= effectiveAt && !_db.AccessChangeEntitySnapshots.AsNoTracking().Any(snapshot =>
                snapshot.ExecutionQueueItemId == x.ExecutionQueueItemId && snapshot.EntityType == nameof(PersonAgileRoleAssignment)
                && snapshot.EntityId == x.Id && !snapshot.IsDeleted && snapshot.RevertedAt == null && snapshot.AppliedAt > effectiveAt));
        // La composición actual sólo prueba el alcance de la transición si ya existía en el instante evaluado.
        var configurations = _db.AgileStructureRoleConfigurations.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.CreatedAt <= effectiveAt && (!x.UpdatedAt.HasValue || x.UpdatedAt <= effectiveAt)
                && (!x.ValidFrom.HasValue || x.ValidFrom <= effectiveAt) && (!x.ValidTo.HasValue || x.ValidTo > effectiveAt));
        var rows = await (
            from assignment in assignments
            from configuration in configurations
            where configuration.AgileRoleId == assignment.AgileRoleId
                && configuration.StructureType == assignment.StructureType
                && configuration.TribeId == assignment.TribeId && configuration.SquadId == assignment.SquadId
                && configuration.ChapterId == assignment.ChapterId && configuration.GuildId == assignment.GuildId
            select new
            {
                AssignmentId = assignment.Id, assignment.PersonId, assignment.StructureType, ConfigurationId = configuration.Id, configuration.Status,
                Role = assignment.AgileRole, assignment.Tribe, assignment.Squad, ParentTribe = assignment.Squad!.Tribe,
                assignment.Chapter, assignment.Guild
            }).ToArrayAsync(ct);
        var eligible = rows.Where(x => x.Role is { IsDeleted: false } && Active(x.Role.Status)
                && EffectiveAccessCalculationService.IsWithin(x.Role.ValidFrom, x.Role.ValidTo, effectiveAt) && Active(x.Status)
                && EffectiveAccessCalculationService.ResolveActiveStructure(x.StructureType, effectiveAt,
                    x.Tribe is { IsDeleted: false } ? x.Tribe : null, x.Squad is { IsDeleted: false } ? x.Squad : null,
                    x.ParentTribe is { IsDeleted: false } ? x.ParentTribe : null,
                    x.Chapter is { IsDeleted: false } ? x.Chapter : null, x.Guild is { IsDeleted: false } ? x.Guild : null) is not null)
            .ToArray();
        if (starting && eligible.Length > 0)
        {
            var plans = await ReadAssignmentsWithOwnActivationAsync(eligible.Select(x => x.AssignmentId).Distinct().ToArray(), boundary,
                includeAgilePlans, ct);
            eligible = eligible.Where(row => !plans.Contains(row.AssignmentId)).ToArray();
        }
        var configurationIds = eligible.Select(x => x.ConfigurationId).Distinct().ToArray();
        if (configurationIds.Length == 0) return [];

        var confirmedConfigurations = configurations.Where(x => configurationIds.Contains(x.Id)).Select(x => x.Id);
        var roleLinks = await _db.AgileStructureRoleTechnicalRoles.AsNoTracking()
            .Where(x => confirmedConfigurations.Contains(x.AgileStructureRoleConfigurationId) && !x.TechnicalRole!.IsDeleted)
            .Select(x => new { x.AgileStructureRoleConfigurationId, x.TechnicalRoleId, x.TechnicalRole!.Status })
            .ToArrayAsync(ct);
        var permissionLinks = await _db.AgileStructureRoleTechnicalPermissions.AsNoTracking()
            .Where(x => confirmedConfigurations.Contains(x.AgileStructureRoleConfigurationId) && !x.TechnicalPermission!.IsDeleted)
            .Select(x => new { x.AgileStructureRoleConfigurationId, x.TechnicalPermissionId, x.TechnicalPermission!.Status })
            .ToArrayAsync(ct);
        var roles = roleLinks.Where(x => Active(x.Status)).ToLookup(x => x.AgileStructureRoleConfigurationId, x => x.TechnicalRoleId);
        var permissions = permissionLinks.Where(x => Active(x.Status))
            .ToLookup(x => x.AgileStructureRoleConfigurationId, x => x.TechnicalPermissionId);
        var materializer = new PolicyAccessReconciliationScopeMaterializer(_db);
        var targets = new Dictionary<long, PolicyAccessReconciliationScope>();
        foreach (var id in configurationIds)
            targets[id] = await materializer.MaterializeAsync(new(roles[id].ToArray(), [], permissions[id].ToArray()), ct);

        return eligible.Select(row => new ValidityAssignmentScope(row.AssignmentId, row.PersonId, targets[row.ConfigurationId])).ToArray();

        static bool Active(string? status) => EffectiveAccessCalculationService.IsActive(status);
    }

    private static IReadOnlyDictionary<long, PolicyAccessReconciliationScope> MergeValidityPersonScopes(
        IEnumerable<ValidityAssignmentScope> rows, bool starting)
    {
        // El historial de justificaciones vencidas se procesa por su propia fecha técnica.
        return rows.GroupBy(x => x.PersonId).OrderBy(x => x.Key).ToDictionary(x => x.Key, group =>
        {
            var personScopes = group.Select(x => x.Scope).ToArray();
            var roleIds = personScopes.SelectMany(x => x.TechnicalRoleIds).Distinct().Order().ToArray();
            var permissionIds = personScopes.SelectMany(x => x.TechnicalPermissionIds).Distinct().Order().ToArray();
            return starting
                ? new PolicyAccessReconciliationScope([], roleIds, permissionIds, RemovedRequestedTechnicalRoleIds: [],
                    RemovedTechnicalRoleIds: [], RemovedTechnicalPermissionIds: [],
                    ReconcileAccountSelection: true, GrantTechnicalRoleIds: roleIds, GrantTechnicalPermissionIds: permissionIds)
                : new PolicyAccessReconciliationScope([], roleIds, permissionIds, RemovedRequestedTechnicalRoleIds: [],
                RemovedTechnicalRoleIds: roleIds, RemovedTechnicalPermissionIds: permissionIds,
                GrantTechnicalRoleIds: [], GrantTechnicalPermissionIds: []);
        });
    }

    // El inicio de una configuración, Rol o estructura puede coincidir con la misma asignación programada.
    private async Task<HashSet<long>> ReadAssignmentsWithOwnActivationAsync(long[] assignmentIds, DateTimeOffset boundary,
        bool includeAgilePlans, CancellationToken ct)
    {
        var entityType = $"AgileActivation:{nameof(PersonAgileRoleAssignment)}:{boundary.UtcTicks}";
        var planned = await Persistence.ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking()
            .Where(row => !row.IsDeleted && row.EntityId.HasValue && assignmentIds.Contains(row.EntityId.Value)
                && (includeAgilePlans && row.RequestSource == "SATAxis.AgileValidity" && row.EntityType == entityType
                    || row.RequestSource == PersonDefinitionContinuation.Source && row.EntityType == nameof(PersonAgileRoleAssignment)
                        && row.AvailableAt == boundary)
                && row.Status != ExecutionQueueStatuses.Cancelled && row.Status != ExecutionQueueStatuses.Rejected).ToListAsync(ct);
        var result = new HashSet<long>();
        foreach (var row in planned)
        {
            var assignmentId = row.EntityId!.Value;
            if (PersonIntegralAccountRoutes.ReadGroupId(row).HasValue
                || ReadAccountActivationApprovalId(ParseObject(row.PayloadJson)) is long approvalId
                    && await ReadAccountPreparationStartAsync(assignmentId, approvalId, ct) == boundary)
                result.Add(assignmentId);
        }
        return result;
    }

    private async Task<DateTimeOffset?> ReadCurrentBoundaryAsync(string sourceType, long id, bool starting, CancellationToken ct)
    {
        var source = sourceType switch
        {
            nameof(AgileTribe) => await _db.AgileTribes.AsNoTracking().IgnoreQueryFilters().Where(x => x.Id == id && !x.IsDeleted)
                .Select(x => new { x.Status, Date = starting ? x.StartDate : x.EndDate }).SingleOrDefaultAsync(ct),
            nameof(AgileSquad) => await _db.AgileSquads.AsNoTracking().IgnoreQueryFilters().Where(x => x.Id == id && !x.IsDeleted)
                .Select(x => new { x.Status, Date = starting ? x.StartDate : x.EndDate }).SingleOrDefaultAsync(ct),
            nameof(AgileRole) => await _db.AgileRoles.AsNoTracking().IgnoreQueryFilters().Where(x => x.Id == id && !x.IsDeleted)
                .Select(x => new { x.Status, Date = starting ? x.ValidFrom : x.ValidTo }).SingleOrDefaultAsync(ct),
            nameof(AgileStructureRoleConfiguration) => await _db.AgileStructureRoleConfigurations.AsNoTracking().IgnoreQueryFilters()
                .Where(x => x.Id == id && !x.IsDeleted).Select(x => new { x.Status, Date = starting ? x.ValidFrom : x.ValidTo }).SingleOrDefaultAsync(ct),
            nameof(PersonAgileRoleAssignment) => await _db.PersonAgileRoleAssignments.AsNoTracking().IgnoreQueryFilters()
                .Where(x => x.Id == id && !x.IsDeleted).Select(x => new { x.Status, Date = starting ? x.StartDate : x.EndDate }).SingleOrDefaultAsync(ct),
            _ => null
        };
        if (source is null) return null;
        var enabled = sourceType == nameof(PersonAgileRoleAssignment)
            ? IsActiveAssignmentStatus(source.Status)
            : IsActiveModelStatus(source.Status);
        return enabled ? source.Date : null;
    }
}
