using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using SATAxis.Application.Access;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Services;

/// <summary>Conserva los destinos del origen cambiado, incluidos sus destinos físicos históricos.</summary>
public sealed class PolicyAccessReconciliationScopeService(SataxisDbContext db)
{
    public async Task<PolicyAccessReconciliationScope> ForAccountOwnershipChangeAsync(
        long personId, long accountId, string payloadJson, CancellationToken cancellationToken,
        bool requireAppliedOwnership = true)
    {
        var account = await db.Accounts.AsNoTracking().IgnoreQueryFilters()
            .SingleOrDefaultAsync(x => !x.IsDeleted && x.Id == accountId, cancellationToken)
            ?? throw new InvalidOperationException("La Cuenta del cambio de titularidad ya no está disponible.");
        using var payload = JsonDocument.Parse(payloadJson);
        using var before = JsonDocument.Parse(payload.RootElement.GetProperty("beforeJson").GetString()!);
        using var after = JsonDocument.Parse(payload.RootElement.GetProperty("afterJson").GetString()!);
        static Guid? PersonId(JsonElement snapshot)
            => snapshot.GetProperty("PersonId").ValueKind == JsonValueKind.Null ? null : snapshot.GetProperty("PersonId").GetGuid();
        var previousPersonId = PersonId(before.RootElement);
        var nextPersonId = PersonId(after.RootElement);
        if (payload.RootElement.GetProperty("operationVariant").GetString() != Infrastructure.Operations.AccountIdentityApplicationService.OperationVariant)
            throw new InvalidOperationException("La causa no corresponde a una propuesta de titularidad de Cuenta.");
        var connectorIds = after.RootElement.GetProperty("ConnectionTargets").EnumerateArray()
            .Select(x => x.GetProperty("ConnectorId").GetInt64()).Distinct().ToArray();
        var currentOwner = await db.Persons.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.Id == account.PersonId).Select(x => (Guid?)x.PublicId).SingleOrDefaultAsync(cancellationToken);
        var affectedPerson = await db.Persons.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.Id == personId && !x.IsDeleted).Select(x => x.PublicId).SingleAsync(cancellationToken);
        var expectedCurrentOwner = requireAppliedOwnership ? nextPersonId : previousPersonId;
        if (before.RootElement.GetProperty("Id").GetGuid() != account.PublicId
            || after.RootElement.GetProperty("Id").GetGuid() != account.PublicId
            || previousPersonId == nextPersonId || currentOwner != expectedCurrentOwner
            || (affectedPerson != previousPersonId && affectedPerson != nextPersonId))
            throw new InvalidOperationException("La titularidad vigente no coincide con las Identidades y la Cuenta conservadas por la causa.");

        // El cambio sólo se admite para una Cuenta sin receptores ni historia de acceso.
        // La Persona anterior no tiene asignaciones de esta Cuenta que deban transferirse o retirarse.
        if (affectedPerson != nextPersonId)
            return new([], [], [], AccountIds: [account.Id], ReconcileAccountSelection: true);
        var calculation = await new EffectiveAccessCalculationService(db).CalculateAsync(personId, DateTimeOffset.UtcNow, cancellationToken)
            ?? throw new InvalidOperationException("No se pudo calcular el acceso esperado del nuevo titular.");
        var expectedRoles = calculation.Roles.Where(x => x.Expected
            && x.ExpectedOrigins.Any(origin => !origin.AccountId.HasValue || origin.AccountId == account.Id)).Select(x => x.AccessId).ToArray();
        var expectedPermissions = calculation.Permissions.Where(x => x.Expected
            && x.ExpectedOrigins.Any(origin => !origin.AccountId.HasValue || origin.AccountId == account.Id)).Select(x => x.AccessId).ToArray();
        var roles = await (from role in db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
            join connector in db.Connectors.AsNoTracking().IgnoreQueryFilters() on role.ConnectorId equals connector.Id
            where !role.IsDeleted && !connector.IsDeleted && expectedRoles.Contains(role.Id)
                && connectorIds.Contains(connector.Id)
            select role.Id).ToArrayAsync(cancellationToken);
        var permissions = await (from permission in db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters()
            join connector in db.Connectors.AsNoTracking().IgnoreQueryFilters() on permission.ConnectorId equals connector.Id
            where !permission.IsDeleted && !connector.IsDeleted && expectedPermissions.Contains(permission.Id)
                && connectorIds.Contains(connector.Id)
            select permission.Id).ToArrayAsync(cancellationToken);
        return new(roles, [], permissions, AccountIds: [account.Id], ReconcileAccountSelection: true);
    }

    // Sin Persona se captura únicamente el delta físico de la definición, para miembros futuros del mismo Rol.
    public async Task<PolicyAccessReconciliationScope> ForLaborRoleChangeAsync(
        long? personId, string payloadJson, CancellationToken cancellationToken)
    {
        using var payload = JsonDocument.Parse(payloadJson);
        static string Snapshot(JsonElement root, string name)
        {
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out var value)
                && value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString()))
                return value.GetString()!;
            throw new InvalidOperationException("La tarea no conserva ambas composiciones del cambio de Rol Laboral.");
        }
        var beforeJson = Snapshot(payload.RootElement, "beforeJson");
        var afterJson = Snapshot(payload.RootElement, "afterJson");
        using var before = JsonDocument.Parse(beforeJson);
        using var after = JsonDocument.Parse(afterJson);
        static string? Status(JsonElement snapshot)
        {
            if (snapshot.ValueKind != JsonValueKind.Object)
                throw new InvalidOperationException("La composición del Rol Laboral no es un objeto válido.");
            foreach (var field in snapshot.EnumerateObject())
                if (field.Name.Equals("Status", StringComparison.OrdinalIgnoreCase)) return field.Value.ToString();
            return null;
        }
        static bool Effective(string? status) => string.IsNullOrWhiteSpace(status)
            || status.Equals("Active", StringComparison.OrdinalIgnoreCase)
            || status.Equals("Activo", StringComparison.OrdinalIgnoreCase);
        var oldComposition = Effective(Status(before.RootElement)) ? beforeJson : "{}";
        var newComposition = Effective(Status(after.RootElement)) ? afterJson : "{}";
        var removedRolePublicIds = AccessModelPermissionDelta.ReadRemovedRoles(oldComposition, newComposition).ToArray();
        var addedRolePublicIds = AccessModelPermissionDelta.ReadRemovedRoles(newComposition, oldComposition).ToArray();
        var removedPermissionPublicIds = AccessModelPermissionDelta.ReadRemovedPermissions(oldComposition, newComposition).ToArray();
        var addedPermissionPublicIds = AccessModelPermissionDelta.ReadRemovedPermissions(newComposition, oldComposition).ToArray();
        var affectedRolePublicIds = addedRolePublicIds.Union(removedRolePublicIds).ToArray();
        var affectedPermissionPublicIds = addedPermissionPublicIds.Union(removedPermissionPublicIds).ToArray();
        var roles = await db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
            .Where(x => affectedRolePublicIds.Contains(x.PublicId) && !x.IsDeleted)
            .Select(x => new { x.Id, x.PublicId }).ToArrayAsync(cancellationToken);
        var permissions = await db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters()
            .Where(x => affectedPermissionPublicIds.Contains(x.PublicId) && !x.IsDeleted)
            .Select(x => new { x.Id, x.PublicId }).ToArrayAsync(cancellationToken);
        if (roles.Length != affectedRolePublicIds.Length || permissions.Length != affectedPermissionPublicIds.Length)
            throw new InvalidOperationException("No se pudieron resolver todos los destinos técnicos del cambio de Rol Laboral.");
        var removedRoleIds = roles.Where(x => removedRolePublicIds.Contains(x.PublicId)).Select(x => x.Id).ToArray();
        var historyRoles = new HashSet<long>();
        var historyPermissions = new HashSet<long>();
        foreach (var roleId in personId.HasValue ? removedRoleIds : [])
        {
            var history = await ForTechnicalRoleAsync(personId!.Value, roleId, cancellationToken);
            historyRoles.UnionWith(history.TechnicalRoleIds);
            historyPermissions.UnionWith(history.TechnicalPermissionIds);
        }
        var materializer = new SATAxis.Infrastructure.Operations.PolicyAccessReconciliationScopeMaterializer(db);
        var grant = await materializer.MaterializeAsync(new(
            roles.Where(x => addedRolePublicIds.Contains(x.PublicId)).Select(x => x.Id).ToArray(), [],
            permissions.Where(x => addedPermissionPublicIds.Contains(x.PublicId)).Select(x => x.Id).ToArray()), cancellationToken);
        var revoke = await materializer.MaterializeAsync(new(removedRoleIds, historyRoles.ToArray(),
            permissions.Where(x => removedPermissionPublicIds.Contains(x.PublicId)).Select(x => x.Id).Union(historyPermissions).ToArray()), cancellationToken);
        return new([], grant.TechnicalRoleIds.Except(revoke.TechnicalRoleIds).Union(revoke.TechnicalRoleIds.Except(grant.TechnicalRoleIds)).ToArray(),
            grant.TechnicalPermissionIds.Except(revoke.TechnicalPermissionIds).Union(revoke.TechnicalPermissionIds.Except(grant.TechnicalPermissionIds)).ToArray(),
            RemovedTechnicalRoleIds: revoke.TechnicalRoleIds.Except(grant.TechnicalRoleIds).ToArray(),
            RemovedTechnicalPermissionIds: revoke.TechnicalPermissionIds.Except(grant.TechnicalPermissionIds).ToArray(),
            GrantTechnicalRoleIds: grant.TechnicalRoleIds.Except(revoke.TechnicalRoleIds).ToArray(),
            GrantTechnicalPermissionIds: grant.TechnicalPermissionIds.Except(revoke.TechnicalPermissionIds).ToArray());
    }
    public async Task<PolicyAccessReconciliationScope> ForTechnicalRoleAsync(
        long personId, long technicalRoleId, CancellationToken cancellationToken)
    {
        // El catálogo puede haber cambiado antes de la aplicación masiva. Conservar también
        // los destinos cuyo camino histórico atravesaba el Rol, incluso desde un contenedor superior.
        var roleSources = await (
            from source in db.AccountTechnicalRoleAssignmentSources.AsNoTracking().IgnoreQueryFilters()
            join assignment in db.AccountTechnicalRoleAssignments.AsNoTracking().IgnoreQueryFilters()
                on source.AccountTechnicalRoleAssignmentId equals assignment.Id
            join account in db.Accounts.AsNoTracking().IgnoreQueryFilters() on assignment.AccountId equals account.Id
            where account.PersonId == personId && source.SourceCategory == TechnicalAccessAssignmentSourceCategories.Justification
            select new { assignment.TechnicalRoleId, source.RequestedTechnicalRoleId, source.ResolutionPathsJson })
            .ToArrayAsync(cancellationToken);
        var permissionSources = await (
            from source in db.AccountTechnicalPermissionAssignmentSources.AsNoTracking().IgnoreQueryFilters()
            join assignment in db.AccountTechnicalPermissionAssignments.AsNoTracking().IgnoreQueryFilters()
                on source.AccountTechnicalPermissionAssignmentId equals assignment.Id
            join account in db.Accounts.AsNoTracking().IgnoreQueryFilters() on assignment.AccountId equals account.Id
            where account.PersonId == personId && source.SourceCategory == TechnicalAccessAssignmentSourceCategories.Justification
            select new { assignment.TechnicalPermissionId, source.RequestedTechnicalRoleId, source.ResolutionPathsJson })
            .ToArrayAsync(cancellationToken);
        var roles = roleSources.Where(x => x.RequestedTechnicalRoleId == technicalRoleId
                || PathContainsRole(x.ResolutionPathsJson, technicalRoleId)).Select(x => x.TechnicalRoleId).Distinct().ToArray();
        var permissions = permissionSources.Where(x => x.RequestedTechnicalRoleId == technicalRoleId
                || PathContainsRole(x.ResolutionPathsJson, technicalRoleId)).Select(x => x.TechnicalPermissionId).Distinct().ToArray();
        return new([technicalRoleId], roles, permissions, RemovedTechnicalRoleIds: roles, RemovedTechnicalPermissionIds: permissions);
    }

    private static bool PathContainsRole(string json, long roleId)
    {
        if (string.IsNullOrWhiteSpace(json)) return false;
        try
        {
            var paths = JsonSerializer.Deserialize<TechnicalRoleResolutionStep[][]>(json)
                ?? throw new JsonException("El camino de resolución no es válido.");
            if (paths.Any(path => path is null || path.Any(step => step is null || step.TechnicalRoleId <= 0)))
                throw new JsonException("El camino de resolución contiene un paso inválido.");
            return paths.Any(path => path.Any(step => step.TechnicalRoleId == roleId));
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException("No se pudo recuperar el alcance histórico del Rol Técnico.", ex);
        }
    }

    public async Task<PolicyAccessReconciliationScope> ForAgileAssignmentsAsync(
        long personId, IReadOnlyCollection<long> assignmentIds, CancellationToken cancellationToken,
        bool includeSourceHistory = true)
    {
        var ids = assignmentIds.Distinct().ToArray();
        // El retiro cambia estado/vigencia antes de reconciliar. Estas relaciones son candidatos,
        // no una afirmación de que el acceso siga esperado ni una observación de la plataforma.
        var configurationIds = await (
            from assignment in db.PersonAgileRoleAssignments.AsNoTracking().IgnoreQueryFilters()
            from configuration in db.AgileStructureRoleConfigurations.AsNoTracking().IgnoreQueryFilters()
            where ids.Contains(assignment.Id) && assignment.PersonId == personId
                  && (includeSourceHistory || !configuration.IsDeleted)
                  && configuration.AgileRoleId == assignment.AgileRoleId
                  && configuration.StructureType == assignment.StructureType
                  && configuration.TribeId == assignment.TribeId
                  && configuration.SquadId == assignment.SquadId
                  && configuration.ChapterId == assignment.ChapterId
                  && configuration.GuildId == assignment.GuildId
            select configuration.Id).Distinct().ToArrayAsync(cancellationToken);
        var roles = await db.AgileStructureRoleTechnicalRoles.AsNoTracking().IgnoreQueryFilters()
            .Where(x => configurationIds.Contains(x.AgileStructureRoleConfigurationId))
            .Select(x => x.TechnicalRoleId).Distinct().ToArrayAsync(cancellationToken);
        var permissions = await db.AgileStructureRoleTechnicalPermissions.AsNoTracking().IgnoreQueryFilters()
            .Where(x => configurationIds.Contains(x.AgileStructureRoleConfigurationId))
            .Select(x => x.TechnicalPermissionId).Distinct().ToArrayAsync(cancellationToken);
        var scope = includeSourceHistory
            ? await IncludeSourceHistoryAsync(personId, TechnicalAccessAssignmentSourceTypes.PersonAgileRoleAssignment,
                ids, roles, permissions, cancellationToken)
            : new PolicyAccessReconciliationScope(roles, [], permissions);
        var removing = await db.PersonAgileRoleAssignments.AsNoTracking().IgnoreQueryFilters()
            .AnyAsync(x => ids.Contains(x.Id) && x.PersonId == personId
                          && (x.RemovalRequestedAt != null || x.IsDeleted || x.Status == "Removido"), cancellationToken);
        return scope with { ReconcileRemovedTargets = removing };
    }

    public async Task<PolicyAccessReconciliationScope> ForAgileActivationAsync(
        long personId, string sourceType, long sourceId, CancellationToken cancellationToken)
    {
        var assignments = AgileAssignmentsForSource(sourceType, sourceId).Where(x => x.PersonId == personId);
        var assignmentRows = await assignments
            .Select(x => new { x.Id, x.Status })
            .ToArrayAsync(cancellationToken);
        var assignmentIds = assignmentRows
            .Where(x => AgileExpirationService.IsActiveAssignmentStatus(x.Status))
            .Select(x => x.Id)
            .ToArray();
        return assignmentIds.Length == 0
            ? PolicyAccessReconciliationScope.Empty
            : await ForAgileAssignmentsAsync(personId, assignmentIds, cancellationToken);
    }

    internal IQueryable<PersonAgileRoleAssignment> AgileAssignmentsForSource(string sourceType, long sourceId)
    {
        var assignments = db.PersonAgileRoleAssignments.AsNoTracking().IgnoreQueryFilters().Where(x => !x.IsDeleted);
        return sourceType switch
        {
            "PersonAgileRoleAssignment" => assignments.Where(x => x.Id == sourceId),
            "AgileStructureRoleConfiguration" => assignments.Where(x =>
                db.AgileStructureRoleConfigurations.AsNoTracking().IgnoreQueryFilters().Any(c =>
                    c.Id == sourceId && c.AgileRoleId == x.AgileRoleId
                    && c.StructureType == x.StructureType && c.TribeId == x.TribeId
                    && c.SquadId == x.SquadId && c.ChapterId == x.ChapterId
                    && c.GuildId == x.GuildId)),
            "AgileRole" => assignments.Where(x => x.AgileRoleId == sourceId),
            "AgileTribe" => assignments.Where(x => x.TribeId == sourceId
                || x.SquadId.HasValue && db.AgileSquads.AsNoTracking().IgnoreQueryFilters()
                    .Any(s => !s.IsDeleted && s.Id == x.SquadId && s.TribeId == sourceId)),
            "AgileSquad" => assignments.Where(x => x.SquadId == sourceId),
            _ => throw new InvalidOperationException(
                $"El tipo de fuente Agile '{sourceType}' no admite un alcance de activación.")
        };
    }

    public async Task<PolicyAccessReconciliationScope> ForAdditionalLaborRoleAsync(
        long personId, long assignmentId, long laborRoleId, CancellationToken cancellationToken)
    {
        var roles = await db.LaborRoleTechnicalRoleRequirements.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.LaborRoleId == laborRoleId)
            .Select(x => x.TechnicalRoleId).Distinct().ToArrayAsync(cancellationToken);
        var permissions = await db.LaborRoleTechnicalPermissionRequirements.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.LaborRoleId == laborRoleId)
            .Select(x => x.TechnicalPermissionId).Distinct().ToArrayAsync(cancellationToken);
        return await IncludeSourceHistoryAsync(personId, TechnicalAccessAssignmentSourceTypes.PersonAdditionalLaborRoleAssignment,
            [assignmentId], roles, permissions, cancellationToken);
    }

    public async Task<PolicyAccessReconciliationScope> ForLaborRoleModelAsync(long laborRoleId, CancellationToken cancellationToken)
    {
        var roles = await db.LaborRoleTechnicalRoleRequirements.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.LaborRoleId == laborRoleId)
            .Select(x => x.TechnicalRoleId).Distinct().ToArrayAsync(cancellationToken);
        var permissions = await db.LaborRoleTechnicalPermissionRequirements.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.LaborRoleId == laborRoleId)
            .Select(x => x.TechnicalPermissionId).Distinct().ToArrayAsync(cancellationToken);
        return new(roles, [], permissions, ReconcileRemovedTargets: true);
    }

    public Task<PolicyAccessReconciliationScope> ForOrganizationalAssignmentAsync(
        long personId, long assignmentId, CancellationToken cancellationToken) =>
        ForOrganizationalAssignmentsAsync(personId, [assignmentId], cancellationToken);

    public async Task<PolicyAccessReconciliationScope> ForFormalStateChangeAsync(
        long personId, string entityType, long entityId, CancellationToken cancellationToken, bool includeGeneralRoles = true)
    {
        var personStatus = await db.Persons.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.Id == personId && !x.IsDeleted).Select(x => x.EmploymentStatus).SingleAsync(cancellationToken);
        if (!EffectiveAccessCalculationService.IsActive(personStatus)) return PolicyAccessReconciliationScope.Empty;
        var now = DateTimeOffset.UtcNow;
        var sources = await (from assignment in db.PersonOrganizationalAssignments.AsNoTracking().IgnoreQueryFilters().OperationallyEffectiveAt(db, now)
            join pair in db.OrganizationUnitPositions.AsNoTracking().IgnoreQueryFilters() on assignment.OrganizationUnitPositionId equals pair.Id
            join unit in db.OrganizationUnits.AsNoTracking().IgnoreQueryFilters() on pair.OrganizationUnitId equals unit.Id
            join position in db.Positions.AsNoTracking().IgnoreQueryFilters() on pair.PositionId equals position.Id
            where assignment.PersonId == personId && !pair.IsDeleted
                && (entityType == nameof(OrganizationUnit) && unit.Id == entityId
                    || entityType == nameof(Position) && position.Id == entityId)
                && (entityType == nameof(OrganizationUnit) || !unit.IsDeleted && (unit.Status == "" || unit.Status == "Active" || unit.Status == "Activo"))
                && (entityType == nameof(Position) || !position.IsDeleted && (position.Status == "" || position.Status == "Active" || position.Status == "Activo"))
            select new { assignment.Id, pair.PositionId, PairId = pair.Id }).ToArrayAsync(cancellationToken);
        var positions = sources.Select(x => x.PositionId).Distinct().ToArray();
        var pairs = sources.Select(x => x.PairId).Distinct().ToArray();
        var ids = (await OrganizationalAssignmentContinuations.ResolveAsync(db, personId,
            sources.Select(x => x.Id).ToArray(), cancellationToken)).Keys.ToArray();
        var general = db.PositionLaborRoles.AsNoTracking().IgnoreQueryFilters()
            .Where(x => includeGeneralRoles && !x.IsDeleted && positions.Contains(x.PositionId) && (x.Status == "" || x.Status == "Active" || x.Status == "Activo"))
            .Select(x => x.LaborRoleId);
        var contextual = db.OrganizationUnitPositionLaborRoles.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && pairs.Contains(x.OrganizationUnitPositionId)
                && (x.Status == "" || x.Status == "Active" || x.Status == "Activo")
                && (!x.ValidFrom.HasValue || x.ValidFrom <= now) && (!x.ValidTo.HasValue || x.ValidTo > now))
            .Select(x => x.LaborRoleId);
        var additional = db.PersonAdditionalLaborRoleAssignments.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.PersonId == personId && x.PersonOrganizationalAssignmentId.HasValue
                && ids.Contains(x.PersonOrganizationalAssignmentId.Value)
                && (x.Status == "" || x.Status == "Active" || x.Status == "Activo")
                && (!x.ValidFrom.HasValue || x.ValidFrom <= now) && (!x.ValidTo.HasValue || x.ValidTo > now))
            .Select(x => x.LaborRoleId);
        var laborRoles = db.LaborRoles.AsNoTracking().IgnoreQueryFilters().OperationallyEffective()
            .Where(x => general.Contains(x.Id) || contextual.Contains(x.Id) || additional.Contains(x.Id)).Select(x => x.Id);
        var roles = await db.LaborRoleTechnicalRoleRequirements.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && laborRoles.Contains(x.LaborRoleId)).Select(x => x.TechnicalRoleId).Distinct().ToArrayAsync(cancellationToken);
        var permissions = await db.LaborRoleTechnicalPermissionRequirements.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && laborRoles.Contains(x.LaborRoleId)).Select(x => x.TechnicalPermissionId).Distinct().ToArrayAsync(cancellationToken);
        return new(roles, [], permissions);
    }

    public async Task<PolicyAccessReconciliationScope> ForOrganizationUnitAsync(
        long personId, long organizationUnitId, CancellationToken cancellationToken)
    {
        var assignmentIds = await (
            from assignment in db.PersonOrganizationalAssignments.AsNoTracking().IgnoreQueryFilters()
            join pair in db.OrganizationUnitPositions.AsNoTracking().IgnoreQueryFilters()
                on assignment.OrganizationUnitPositionId equals pair.Id
            where assignment.PersonId == personId && pair.OrganizationUnitId == organizationUnitId
            select assignment.Id).ToArrayAsync(cancellationToken);
        return await ForOrganizationalAssignmentsAsync(personId, assignmentIds, cancellationToken);
    }

    public async Task<PolicyAccessReconciliationScope> ForOrganizationUnitPositionAsync(
        long personId, long organizationUnitPositionId, CancellationToken cancellationToken)
    {
        var assignmentIds = await db.PersonOrganizationalAssignments.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.PersonId == personId && x.OrganizationUnitPositionId == organizationUnitPositionId)
            .Select(x => x.Id).ToArrayAsync(cancellationToken);
        return await ForOrganizationalAssignmentsAsync(personId, assignmentIds, cancellationToken);
    }

    public Task<PolicyAccessReconciliationScope> ForPositionAsync(
        long personId, long positionId, CancellationToken cancellationToken) =>
        ForPositionsAsync(personId, [positionId], cancellationToken);

    public async Task<PolicyAccessReconciliationScope> ForPositionsAsync(
        long personId, IReadOnlyList<long> positionIds, CancellationToken cancellationToken)
    {
        var assignmentIds = await (
            from assignment in db.PersonOrganizationalAssignments.AsNoTracking().IgnoreQueryFilters()
            join pair in db.OrganizationUnitPositions.AsNoTracking().IgnoreQueryFilters()
                on assignment.OrganizationUnitPositionId equals pair.Id
            where assignment.PersonId == personId && positionIds.Contains(pair.PositionId)
            select assignment.Id).ToArrayAsync(cancellationToken);
        return await ForOrganizationalAssignmentsAsync(personId, assignmentIds, cancellationToken);
    }

    private async Task<PolicyAccessReconciliationScope> ForOrganizationalAssignmentsAsync(
        long personId, IReadOnlyCollection<long> assignmentIds, CancellationToken cancellationToken)
    {
        var positions = await (
            from assignment in db.PersonOrganizationalAssignments.AsNoTracking().IgnoreQueryFilters()
            join pair in db.OrganizationUnitPositions.AsNoTracking().IgnoreQueryFilters()
                on assignment.OrganizationUnitPositionId equals pair.Id
            where assignment.PersonId == personId && assignmentIds.Contains(assignment.Id)
            select new { AssignmentId = assignment.Id, pair.PositionId, UnitPositionId = pair.Id })
            .ToArrayAsync(cancellationToken);
        if (positions.Length == 0)
        {
            return PolicyAccessReconciliationScope.Empty;
        }

        var continuations = await OrganizationalAssignmentContinuations.ResolveAsync(db, personId,
            positions.Select(x => x.AssignmentId).Distinct().ToArray(), cancellationToken);
        var resolvedAssignmentIds = continuations.Keys.ToArray();
        var positionIds = positions.Select(x => x.PositionId).Distinct().ToArray();
        var pairIds = positions.Select(x => x.UnitPositionId).Distinct().ToArray();
        var general = await db.PositionLaborRoles.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && positionIds.Contains(x.PositionId))
            .Select(x => x.LaborRoleId).ToArrayAsync(cancellationToken);
        var contextual = await db.OrganizationUnitPositionLaborRoles.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && pairIds.Contains(x.OrganizationUnitPositionId))
            .Select(x => x.LaborRoleId).ToArrayAsync(cancellationToken);
        var linkedAdditional = await db.PersonAdditionalLaborRoleAssignments.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.PersonId == personId && x.PersonOrganizationalAssignmentId.HasValue
                && resolvedAssignmentIds.Contains(x.PersonOrganizationalAssignmentId.Value))
            .Select(x => new { x.Id, x.LaborRoleId, x.IsDeleted }).ToArrayAsync(cancellationToken);
        var laborRoleIds = general.Concat(contextual)
            .Concat(linkedAdditional.Where(x => !x.IsDeleted).Select(x => x.LaborRoleId)).Distinct().ToArray();
        var roles = await db.LaborRoleTechnicalRoleRequirements.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && laborRoleIds.Contains(x.LaborRoleId))
            .Select(x => x.TechnicalRoleId).Distinct().ToArrayAsync(cancellationToken);
        var permissions = await db.LaborRoleTechnicalPermissionRequirements.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && laborRoleIds.Contains(x.LaborRoleId))
            .Select(x => x.TechnicalPermissionId).Distinct().ToArrayAsync(cancellationToken);
        var scope = await IncludeSourceHistoryAsync(personId, TechnicalAccessAssignmentSourceTypes.PersonOrganizationalAssignment,
            resolvedAssignmentIds, roles, permissions, cancellationToken);
        var additionalScope = await IncludeSourceHistoryAsync(personId, TechnicalAccessAssignmentSourceTypes.PersonAdditionalLaborRoleAssignment,
            linkedAdditional.Select(x => x.Id).ToArray(), [], [], cancellationToken);
        return scope with
        {
            TechnicalRoleIds = scope.TechnicalRoleIds.Union(additionalScope.TechnicalRoleIds).ToArray(),
            TechnicalPermissionIds = scope.TechnicalPermissionIds.Union(additionalScope.TechnicalPermissionIds).ToArray()
        };
    }

    private async Task<PolicyAccessReconciliationScope> IncludeSourceHistoryAsync(
        long personId, string sourceType, IReadOnlyCollection<long> sourceIds,
        IReadOnlyCollection<long> requestedRoles, IReadOnlyCollection<long> permissions,
        CancellationToken cancellationToken)
    {
        var references = sourceIds.Select(x => x.ToString()).ToArray();
        var previousRoles = await (
            from source in db.AccountTechnicalRoleAssignmentSources.AsNoTracking().IgnoreQueryFilters()
            join assignment in db.AccountTechnicalRoleAssignments.AsNoTracking().IgnoreQueryFilters()
                on source.AccountTechnicalRoleAssignmentId equals assignment.Id
            join account in db.Accounts.AsNoTracking().IgnoreQueryFilters() on assignment.AccountId equals account.Id
            where account.PersonId == personId
                  && source.SourceCategory == TechnicalAccessAssignmentSourceCategories.Justification
                  && source.SourceType == sourceType && references.Contains(source.SourceReference)
            select assignment.TechnicalRoleId).Distinct().ToArrayAsync(cancellationToken);
        var previousPermissions = await (
            from source in db.AccountTechnicalPermissionAssignmentSources.AsNoTracking().IgnoreQueryFilters()
            join assignment in db.AccountTechnicalPermissionAssignments.AsNoTracking().IgnoreQueryFilters()
                on source.AccountTechnicalPermissionAssignmentId equals assignment.Id
            join account in db.Accounts.AsNoTracking().IgnoreQueryFilters() on assignment.AccountId equals account.Id
            where account.PersonId == personId
                  && source.SourceCategory == TechnicalAccessAssignmentSourceCategories.Justification
                  && source.SourceType == sourceType && references.Contains(source.SourceReference)
            select assignment.TechnicalPermissionId).Distinct().ToArrayAsync(cancellationToken);
        return new(requestedRoles, previousRoles, permissions.Concat(previousPermissions).Distinct().ToArray());
    }
}
