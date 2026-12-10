using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Agile;
using SATAxis.Application.Configuration;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Services;

public sealed partial class EffectiveAccessCalculationService : IEffectiveAccessCalculationService
{
    private readonly SataxisDbContext _db;
    internal IReadOnlyList<PersonAccessExclusion>? ProposedExclusions { get; init; }

    public EffectiveAccessCalculationService(
        SataxisDbContext db
    )
    {
        _db = db;
    }

    public Task<EffectiveAccessCalculation?> CalculateAsync(
        long personId,
        DateTimeOffset effectiveAt,
        CancellationToken cancellationToken = default
    )
        => CalculateAsync(personId, effectiveAt, null, cancellationToken);

    // El reporte resuelve los destinos físicos una vez para todas sus raíces.
    // Expandir aquí cada Persona repetiría ese mismo grafo antes de descartarlo.
    internal sealed record RootAccess(bool IsRole, long AccessId, IReadOnlyList<EffectiveAccessOrigin> ExpectedOrigins);

    internal async Task<IReadOnlyList<RootAccess>?> CalculateRootsForReportAsync(long personId,
        DateTimeOffset effectiveAt, CancellationToken cancellationToken)
    {
        var data = await CalculateDataAsync(personId, effectiveAt, null, cancellationToken,
            expandExpectedRoles: false, includeObservedDetails: false);
        return data is null ? null : data.ExpectedRoles.Select(pair => new RootAccess(true, pair.Key, pair.Value))
            .Concat(data.ExpectedPermissions.Select(pair => new RootAccess(false, pair.Key, pair.Value))).ToArray();
    }

    internal Task<EffectiveAccessCalculation?> CalculateForPersonStateAsync(
        long personId,
        DateTimeOffset effectiveAt,
        bool personIsActive,
        CancellationToken cancellationToken = default
    )
        => CalculateAsync(personId, effectiveAt, personIsActive, cancellationToken);

    internal Task<EffectiveAccessCalculation?> CalculateExpectedForFormalProposalAsync(
        long personId, DateTimeOffset effectiveAt, ProposedFormalAssignment? assignment, CancellationToken cancellationToken)
        => CalculateAsync(personId, effectiveAt, null, cancellationToken, assignment, includeObserved: false);

    internal Task<EffectiveAccessCalculation?> CalculateExpectedForRoleProposalAsync(
        long personId, DateTimeOffset effectiveAt, long? additionalLaborRoleId, PersonAgileRoleAssignment? agileAssignment,
        CancellationToken ct, long? replacedAgileAssignmentId = null)
        => CalculateAsync(personId, effectiveAt, null, ct, includeObserved: false,
            proposedAdditionalLaborRoleId: additionalLaborRoleId, proposedAgileAssignment: agileAssignment,
            replacedAgileAssignmentId: replacedAgileAssignmentId);

    internal Task<EffectiveAccessCalculation?> CalculateExpectedForNewIdentityAsync(Person identity, DateTimeOffset effectiveAt,
        ProposedFormalAssignment? formal, long? laborRoleId, PersonAgileRoleAssignment? agile, CancellationToken ct)
        => CalculateAsync(0, effectiveAt, null, ct, formal, includeObserved: false,
            proposedAdditionalLaborRoleId: laborRoleId, proposedAgileAssignment: agile, proposedPerson: identity);

    private async Task<EffectiveAccessCalculation?> CalculateAsync(
        long personId,
        DateTimeOffset effectiveAt,
        bool? personIsActiveOverride,
        CancellationToken cancellationToken,
        ProposedFormalAssignment? proposedAssignment = null,
        bool includeObserved = true,
        long? proposedAdditionalLaborRoleId = null,
        PersonAgileRoleAssignment? proposedAgileAssignment = null,
        long? replacedAgileAssignmentId = null,
        Person? proposedPerson = null
    )
    {
        var data = await CalculateDataAsync(personId, effectiveAt, personIsActiveOverride, cancellationToken,
            proposedAssignment, includeObserved, proposedAdditionalLaborRoleId, proposedAgileAssignment,
            replacedAgileAssignmentId, proposedPerson);
        if (data is null) return null;
        var person = data.Person;
        var personIsActive = data.PersonIsActive;
        var roles = data.Roles;
        var permissions = data.Permissions;
        var expectedRoles = data.ExpectedRoles;
        var expectedPermissions = data.ExpectedPermissions;
        var observedRoles = data.ObservedRoles;
        var observedPermissions = data.ObservedPermissions;

        var roleConnectorIds = roles.Values.Select(x => x.ConnectorId).Distinct().ToArray();
        var rolePlatformIds = await _db.Connectors.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && roleConnectorIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => x.TechnicalConnection.TechnicalPlatformId, cancellationToken);
        var permissionResourceIds = permissions.Values.Select(x => x.TechnicalAccessResourceId).Distinct().ToArray();
        var permissionPlatformIds = await (
            from resource in _db.TechnicalAccessResources.AsNoTracking().IgnoreQueryFilters()
            join connection in _db.TechnicalConnections.AsNoTracking().IgnoreQueryFilters()
                on resource.TechnicalConnectionId equals connection.Id
            where !resource.IsDeleted && permissionResourceIds.Contains(resource.Id)
            select new { resource.Id, connection.TechnicalPlatformId })
            .ToDictionaryAsync(x => x.Id, x => x.TechnicalPlatformId, cancellationToken);

        var technicalPlatformIds = expectedRoles.Keys.Concat(observedRoles.Keys)
            .Where(id => roles.TryGetValue(id, out var role) && role.ConnectorId.HasValue)
            .Select(id => rolePlatformIds.GetValueOrDefault(roles[id].ConnectorId!.Value))
            .Concat(expectedPermissions.Keys.Concat(observedPermissions.Keys)
                .Where(permissions.ContainsKey)
                .Select(id => permissionPlatformIds.GetValueOrDefault(permissions[id].TechnicalAccessResourceId)))
            .Distinct().ToArray();
        var businessApplicationIds = expectedRoles.Keys.Concat(observedRoles.Keys)
            .Where(roles.ContainsKey).Select(id => roles[id].BusinessApplicationId).OfType<long>()
            .Concat(expectedPermissions.Keys.Concat(observedPermissions.Keys)
                .Where(permissions.ContainsKey).Select(id => permissions[id].BusinessApplicationId))
            .Distinct().ToArray();
        var technicalPlatforms = await _db.TechnicalPlatforms.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && technicalPlatformIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => x.Name, cancellationToken);
        var applications = await _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && businessApplicationIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => x.Name, cancellationToken);

        return new EffectiveAccessCalculation(
            person.Id,
            effectiveAt,
            personIsActive,
            BuildRoleResults(roles, rolePlatformIds, technicalPlatforms, applications, expectedRoles, observedRoles),
            BuildPermissionResults(permissions, permissionPlatformIds, technicalPlatforms, applications, expectedPermissions, observedPermissions));
    }

    private async Task<CalculationData?> CalculateDataAsync(
        long personId,
        DateTimeOffset effectiveAt,
        bool? personIsActiveOverride,
        CancellationToken cancellationToken,
        ProposedFormalAssignment? proposedAssignment = null,
        bool includeObserved = true,
        long? proposedAdditionalLaborRoleId = null,
        PersonAgileRoleAssignment? proposedAgileAssignment = null,
        long? replacedAgileAssignmentId = null,
        Person? proposedPerson = null,
        bool expandExpectedRoles = true,
        bool includeObservedDetails = true
    )
    {
        var person = proposedPerson ?? await _db.Persons.AsNoTracking().IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => x.Id == personId && !x.IsDeleted && !x.CreationPending, cancellationToken);
        if (person is null)
        {
            return null;
        }

        // Cada origen incorpora sólo sus destinos. El catálogo completo puede ser
        // grande y calcular acceso para una Persona no necesita materializarlo.
        var roles = new Dictionary<long, TechnicalRole>();
        var permissions = new Dictionary<long, TechnicalPermission>();

        var expectedRoles = new Dictionary<long, List<EffectiveAccessOrigin>>();
        var expectedPermissions = new Dictionary<long, List<EffectiveAccessOrigin>>();
        var observedRoles = new Dictionary<long, List<EffectiveAccessOrigin>>();
        var observedPermissions = new Dictionary<long, List<EffectiveAccessOrigin>>();
        var personIsActive = personIsActiveOverride ?? IsActive(person.EmploymentStatus);

        if (personIsActive)
        {
            var laborRoleOrigins = await LoadFormalLaborRoleOriginsAsync(personId, effectiveAt, cancellationToken, proposedAssignment, proposedAdditionalLaborRoleId);
            await AddFormalExpectedAccessAsync(
                laborRoleOrigins,
                roles,
                permissions,
                expectedRoles,
                expectedPermissions,
                cancellationToken);
            await AddAgileExpectedAccessAsync(
                personId,
                effectiveAt,
                roles,
                permissions,
                expectedRoles,
                expectedPermissions,
                cancellationToken,
                proposedAgileAssignment,
                replacedAgileAssignmentId);
            var exclusions = ProposedExclusions ?? await AccessExclusionRules.AtAsync(_db, personId, effectiveAt, cancellationToken);
            AccessExclusionRules.Filter(expectedRoles, exclusions, true);
            AccessExclusionRules.Filter(expectedPermissions, exclusions, false);
            await AddAuthorizedExceptionsAsync(
                personId,
                effectiveAt,
                roles,
                permissions,
                expectedRoles,
                expectedPermissions,
                cancellationToken);
        }

        if (includeObserved && (includeObservedDetails || personIsActive))
        {
            await LoadObservedAccessAsync(
                personId,
                effectiveAt,
                roles,
                permissions,
                expectedRoles,
                expectedPermissions,
                observedRoles,
                observedPermissions,
                personIsActive,
                cancellationToken,
                includeObservedDetails);
        }
        if (personIsActive)
        {
            if (expandExpectedRoles)
                await ExpandExpectedRoleTreeAsync(
                    roles,
                    permissions,
                    expectedRoles,
                    expectedPermissions,
                    cancellationToken);
            await ApplyBusinessApplicationGateAsync(
                roles,
                permissions,
                expectedRoles,
                expectedPermissions,
                cancellationToken);
        }

        return new(person, personIsActive, roles, permissions, expectedRoles, expectedPermissions, observedRoles, observedPermissions);
    }

    private sealed record CalculationData(Person Person, bool PersonIsActive,
        Dictionary<long, TechnicalRole> Roles, Dictionary<long, TechnicalPermission> Permissions,
        Dictionary<long, List<EffectiveAccessOrigin>> ExpectedRoles, Dictionary<long, List<EffectiveAccessOrigin>> ExpectedPermissions,
        Dictionary<long, List<EffectiveAccessOrigin>> ObservedRoles, Dictionary<long, List<EffectiveAccessOrigin>> ObservedPermissions);

    private async Task IncludeRolesAsync(
        IEnumerable<long> ids,
        Dictionary<long, TechnicalRole> catalog,
        CancellationToken cancellationToken)
    {
        foreach (var missingIds in ids.Where(x => x > 0).Distinct().Except(catalog.Keys).Chunk(1000))
        {
            var rows = await _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && missingIds.Contains(x.Id))
                .ToListAsync(cancellationToken);
            foreach (var row in rows)
                catalog[row.Id] = row;
        }
    }

    private async Task IncludePermissionsAsync(
        IEnumerable<long> ids,
        Dictionary<long, TechnicalPermission> catalog,
        CancellationToken cancellationToken)
    {
        foreach (var missingIds in ids.Where(x => x > 0).Distinct().Except(catalog.Keys).Chunk(1000))
        {
            var rows = await _db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && missingIds.Contains(x.Id))
                .ToListAsync(cancellationToken);
            foreach (var row in rows)
                catalog[row.Id] = row;
        }
    }

    private async Task<Dictionary<long, List<EffectiveAccessOrigin>>> LoadFormalLaborRoleOriginsAsync(
        long personId,
        DateTimeOffset effectiveAt,
        CancellationToken cancellationToken,
        ProposedFormalAssignment? proposedAssignment,
        long? proposedAdditionalLaborRoleId
    )
    {
        var result = new Dictionary<long, List<EffectiveAccessOrigin>>();
        var activePairs =
            from pair in _db.OrganizationUnitPositions.AsNoTracking().IgnoreQueryFilters()
            join unit in _db.OrganizationUnits.AsNoTracking().IgnoreQueryFilters() on pair.OrganizationUnitId equals unit.Id
            join position in _db.Positions.AsNoTracking().IgnoreQueryFilters() on pair.PositionId equals position.Id
            where !pair.IsDeleted && !unit.IsDeleted && !position.IsDeleted
                && (unit.Status == "" || unit.Status == "Active" || unit.Status == "Activo")
                && (position.Status == "" || position.Status == "Active" || position.Status == "Activo")
            select new { pair.Id, UnitId = unit.Id, UnitName = unit.Name, PositionId = position.Id, PositionName = position.Name };
        var replacedId = proposedAssignment?.ReplacedAssignmentId;
        var organizationalAssignments = await (
                from assignment in _db.PersonOrganizationalAssignments.AsNoTracking().IgnoreQueryFilters().OperationallyEffectiveAt(_db, effectiveAt)
                join pair in activePairs on assignment.OrganizationUnitPositionId equals pair.Id
                where assignment.PersonId == personId && (!replacedId.HasValue || assignment.Id != replacedId.Value)
                select new EffectiveFormalAssignment(assignment.Id, pair.Id, assignment.ValidTo,
                    pair.UnitId, pair.UnitName, pair.PositionId, pair.PositionName))
            .ToListAsync(cancellationToken);
        if (proposedAssignment is not null)
        {
            var proposedPair = await activePairs.SingleOrDefaultAsync(
                pair => pair.Id == proposedAssignment.OrganizationUnitPositionId, cancellationToken);
            if (proposedPair is not null)
                organizationalAssignments.Add(new(proposedAssignment.ContinuingAssignmentId ?? 0L, proposedPair.Id,
                    proposedAssignment.ValidTo, proposedPair.UnitId, proposedPair.UnitName,
                    proposedPair.PositionId, proposedPair.PositionName));
        }

        var positionIds = organizationalAssignments.Select(x => x.PositionId).Distinct().ToArray();
        var unitPositionIds = organizationalAssignments.Select(x => x.OrganizationUnitPositionId).Distinct().ToArray();
        var assignmentIds = organizationalAssignments.Select(x => x.AssignmentId).Where(id => id > 0).ToHashSet();
        var continuations = await OrganizationalAssignmentContinuations.ResolveAsync(_db, personId, assignmentIds, cancellationToken);

        var generalRelations = await _db.PositionLaborRoles.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && positionIds.Contains(x.PositionId)
                        && (x.Status == "" || x.Status == "Active" || x.Status == "Activo"))
            .ToListAsync(cancellationToken);
        var contextualRelations = await _db.OrganizationUnitPositionLaborRoles.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && unitPositionIds.Contains(x.OrganizationUnitPositionId)
                        && (x.Status == "" || x.Status == "Active" || x.Status == "Activo")
                        && (!x.ValidFrom.HasValue || x.ValidFrom <= effectiveAt)
                        && (!x.ValidTo.HasValue || x.ValidTo > effectiveAt))
            .ToListAsync(cancellationToken);
        var directAssignments = await _db.PersonAdditionalLaborRoleAssignments.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.PersonId == personId
                        && (x.Status == "" || x.Status == "Active" || x.Status == "Activo")
                        && (!x.ValidFrom.HasValue || x.ValidFrom <= effectiveAt)
                        && (!x.ValidTo.HasValue || x.ValidTo > effectiveAt))
            .ToListAsync(cancellationToken);

        if (proposedAdditionalLaborRoleId is long roleId)
            directAssignments.Add(new PersonAdditionalLaborRoleAssignment { LaborRoleId = roleId });

        var laborRoleIds = generalRelations.Select(x => x.LaborRoleId)
            .Concat(contextualRelations.Select(x => x.LaborRoleId))
            .Concat(directAssignments.Select(x => x.LaborRoleId))
            .Distinct().ToArray();
        var laborRoles = await _db.LaborRoles.AsNoTracking().IgnoreQueryFilters().OperationallyEffective()
            .Where(x => laborRoleIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, cancellationToken);

        foreach (var assignment in organizationalAssignments)
        {
            foreach (var relation in generalRelations.Where(x => x.PositionId == assignment.PositionId))
            {
                if (!laborRoles.TryGetValue(relation.LaborRoleId, out var laborRole))
                {
                    continue;
                }
                AddOrigin(result, laborRole.Id, new EffectiveAccessOrigin(
                    "FormalPositionRole", relation.Id, $"{assignment.PositionName} / {laborRole.Name}",
                    $"La posición {assignment.PositionName} deriva el rol laboral {laborRole.Name}.",
                    assignment.AssignmentId, assignment.OrganizationUnitId, assignment.OrganizationUnitPositionId,
                    assignment.PositionId, laborRole.Id,
                    ValidTo: assignment.ValidTo));
            }

            foreach (var relation in contextualRelations.Where(x => x.OrganizationUnitPositionId == assignment.OrganizationUnitPositionId))
            {
                if (!laborRoles.TryGetValue(relation.LaborRoleId, out var laborRole))
                {
                    continue;
                }
                AddOrigin(result, laborRole.Id, new EffectiveAccessOrigin(
                    "FormalContextualRole", relation.Id, $"{assignment.OrganizationUnitName} / {assignment.PositionName} / {laborRole.Name}",
                    $"La combinación {assignment.OrganizationUnitName} + {assignment.PositionName} deriva el rol laboral {laborRole.Name}.",
                    assignment.AssignmentId, assignment.OrganizationUnitId, assignment.OrganizationUnitPositionId,
                    assignment.PositionId, laborRole.Id,
                    ValidTo: MinValidTo(assignment.ValidTo, relation.ValidTo)));
            }
        }

        foreach (var assignment in directAssignments)
        {
            if (assignment.PersonOrganizationalAssignmentId.HasValue
                && !continuations.ContainsKey(assignment.PersonOrganizationalAssignmentId.Value))
            {
                continue;
            }
            if (!laborRoles.TryGetValue(assignment.LaborRoleId, out var laborRole))
            {
                continue;
            }
            var parent = assignment.PersonOrganizationalAssignmentId.HasValue
                ? organizationalAssignments.FirstOrDefault(x => x.AssignmentId == continuations[assignment.PersonOrganizationalAssignmentId.Value])
                : null;
            AddOrigin(result, laborRole.Id, new EffectiveAccessOrigin(
                "FormalAdditionalRole", assignment.Id, laborRole.Name,
                string.IsNullOrWhiteSpace(assignment.AssignmentReason)
                    ? $"Rol laboral adicional {laborRole.Name} asignado a la Identidad."
                    : assignment.AssignmentReason,
                parent?.AssignmentId,
                parent?.OrganizationUnitId,
                parent?.OrganizationUnitPositionId,
                parent?.PositionId,
                LaborRoleId: laborRole.Id,
                PersonAdditionalLaborRoleAssignmentId: assignment.Id,
                ValidTo: MinValidTo(assignment.ValidTo, parent?.ValidTo)));
        }

        return result;
    }

    internal sealed record ProposedFormalAssignment(long OrganizationUnitPositionId, DateTimeOffset? ValidTo,
        long? ReplacedAssignmentId = null, long? ContinuingAssignmentId = null);

    private sealed record EffectiveFormalAssignment(long AssignmentId, long OrganizationUnitPositionId,
        DateTimeOffset? ValidTo, long OrganizationUnitId, string OrganizationUnitName, long PositionId, string PositionName);

    private async Task AddFormalExpectedAccessAsync(
        IReadOnlyDictionary<long, List<EffectiveAccessOrigin>> laborRoleOrigins,
        Dictionary<long, TechnicalRole> roles,
        Dictionary<long, TechnicalPermission> permissions,
        Dictionary<long, List<EffectiveAccessOrigin>> expectedRoles,
        Dictionary<long, List<EffectiveAccessOrigin>> expectedPermissions,
        CancellationToken cancellationToken
    )
    {
        var laborRoleIds = laborRoleOrigins.Keys.ToArray();
        if (laborRoleIds.Length == 0)
        {
            return;
        }

        var roleRequirements = await _db.LaborRoleTechnicalRoleRequirements.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && laborRoleIds.Contains(x.LaborRoleId))
            .ToListAsync(cancellationToken);
        await IncludeRolesAsync(roleRequirements.Select(x => x.TechnicalRoleId), roles, cancellationToken);
        foreach (var requirement in roleRequirements)
        {
            if (!roles.TryGetValue(requirement.TechnicalRoleId, out var role) || !IsActive(role.Status))
            {
                continue;
            }
            foreach (var origin in laborRoleOrigins[requirement.LaborRoleId])
            {
                AddOrigin(expectedRoles, role.Id, origin with
                {
                    LaborRoleCompositionId = requirement.Id,
                    Reason = $"{origin.Reason} Su composición incluye el rol técnico {role.Name}."
                });
            }
        }

        var permissionRequirements = await _db.LaborRoleTechnicalPermissionRequirements.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && laborRoleIds.Contains(x.LaborRoleId))
            .ToListAsync(cancellationToken);
        await IncludePermissionsAsync(permissionRequirements.Select(x => x.TechnicalPermissionId), permissions, cancellationToken);
        foreach (var requirement in permissionRequirements)
        {
            if (!permissions.TryGetValue(requirement.TechnicalPermissionId, out var permission) || !IsActive(permission.Status))
            {
                continue;
            }
            foreach (var origin in laborRoleOrigins[requirement.LaborRoleId])
            {
                AddOrigin(expectedPermissions, permission.Id, origin with
                {
                    LaborRoleCompositionId = requirement.Id,
                    Reason = $"{origin.Reason} Su composición incluye el permiso técnico {permission.Name}."
                });
            }
        }
    }

    private sealed record AgileContainerDefinition(long Id, long AgileRoleId, string StructureType,
        long StructureId, string Status, DateTimeOffset? ValidFrom, DateTimeOffset? ValidTo);

    private sealed record AgileContainerContext(AgileContainerDefinition Container,
        PersonAgileRoleAssignment Assignment, string Type, long Id, string Name, AgileValidityPeriod Validity);

    private static Dictionary<long, AgileContainerContext> ResolveAgileContainers(
        IEnumerable<PersonAgileRoleAssignment> assignments, IReadOnlyDictionary<long, AgileRole> agileRoles,
        IReadOnlyList<AgileContainerDefinition> containerRoles, IReadOnlyDictionary<long, AgileTribe> tribes,
        IReadOnlyDictionary<long, AgileSquad> squads, IReadOnlyDictionary<long, AgileChapter> chapters,
        IReadOnlyDictionary<long, AgileGuild> guilds, DateTimeOffset effectiveDate)
    {
        var validContainers = new Dictionary<long, AgileContainerContext>();
        foreach (var assignment in assignments)
        {
            if (!agileRoles.TryGetValue(assignment.AgileRoleId, out var agileRole)
                || !IsActive(agileRole.Status)
                || !IsWithin(agileRole.ValidFrom, agileRole.ValidTo, effectiveDate))
            {
                continue;
            }
            var structure = ResolveActiveStructure(assignment, effectiveDate, tribes, squads, chapters, guilds);
            if (structure is null)
            {
                continue;
            }
            var container = containerRoles.FirstOrDefault(x =>
                x.AgileRoleId == assignment.AgileRoleId
                && x.StructureType.Equals(structure.Value.Type, StringComparison.OrdinalIgnoreCase)
                && x.StructureId == structure.Value.Id
                && IsActive(x.Status)
                && IsWithin(x.ValidFrom, x.ValidTo, effectiveDate));
            if (container is null)
            {
                continue;
            }
            var validity = new AgileValidityPeriod(assignment.StartDate, assignment.EndDate)
                .Intersect(new(agileRole.ValidFrom, agileRole.ValidTo))
                .Intersect(new(container.ValidFrom, container.ValidTo))
                .Intersect(structure.Value.Validity);
            validContainers[container.Id] = new(container, assignment, structure.Value.Type, structure.Value.Id, structure.Value.Name, validity);
        }
        return validContainers;
    }

    private async Task AddAgileExpectedAccessAsync(
        long personId,
        DateTimeOffset effectiveAt,
        Dictionary<long, TechnicalRole> roles,
        Dictionary<long, TechnicalPermission> permissions,
        Dictionary<long, List<EffectiveAccessOrigin>> expectedRoles,
        Dictionary<long, List<EffectiveAccessOrigin>> expectedPermissions,
        CancellationToken cancellationToken,
        PersonAgileRoleAssignment? proposedAssignment,
        long? replacedAgileAssignmentId
    )
    {
        var effectiveDate = effectiveAt;
        var assignments = await AgileEffectiveAssignmentQuery.DeclaredAt(_db.PersonAgileRoleAssignments.AsNoTracking().IgnoreQueryFilters()
                .Where(x => x.PersonId == personId && (!replacedAgileAssignmentId.HasValue || x.Id != replacedAgileAssignmentId)), effectiveDate)
            .ToListAsync(cancellationToken);
        if (proposedAssignment is not null)
            assignments.Add(proposedAssignment);
        if (assignments.Count == 0)
        {
            return;
        }

        var agileRoleIds = assignments.Select(x => x.AgileRoleId).Distinct().ToArray();
        var assignedStructureIds = assignments.SelectMany(x => new long?[] { x.TribeId, x.SquadId, x.ChapterId, x.GuildId })
            .OfType<long>().Distinct().ToArray();
        var agileRoles = await _db.AgileRoles.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && agileRoleIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, cancellationToken);
        var containerRoles = await _db.AgileStructureRoleConfigurations.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && agileRoleIds.Contains(x.AgileRoleId) && assignedStructureIds.Contains(x.StructureId))
            .Select(x => new AgileContainerDefinition(x.Id, x.AgileRoleId, x.StructureType, x.StructureId, x.Status, x.ValidFrom, x.ValidTo))
            .ToListAsync(cancellationToken);

        // La vigencia de un Squad también depende de su Tribe padre. Cargar
        // esa ascendencia exacta conserva la regla sin leer todo el catálogo.
        var squadIds = assignments.Select(x => x.SquadId).OfType<long>().Distinct().ToArray();
        var squads = await _db.AgileSquads.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && squadIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, cancellationToken);
        var tribeIds = assignments.Select(x => x.TribeId).OfType<long>()
            .Concat(squads.Values.Select(x => x.TribeId)).Distinct().ToArray();
        var tribes = await _db.AgileTribes.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && tribeIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, cancellationToken);
        var chapterIds = assignments.Select(x => x.ChapterId).OfType<long>().Distinct().ToArray();
        var chapters = await _db.AgileChapters.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && chapterIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, cancellationToken);
        var guildIds = assignments.Select(x => x.GuildId).OfType<long>().Distinct().ToArray();
        var guilds = await _db.AgileGuilds.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && guildIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, cancellationToken);

        var validContainers = ResolveAgileContainers(assignments, agileRoles, containerRoles,
            tribes, squads, chapters, guilds, effectiveDate);
        if (validContainers.Count == 0)
        {
            return;
        }

        var structureIds = validContainers.Keys.ToArray();
        var technicalRoles = await _db.AgileStructureRoleTechnicalRoles.AsNoTracking()
            .Where(x => structureIds.Contains(x.AgileStructureRoleConfigurationId))
            .ToListAsync(cancellationToken);
        await IncludeRolesAsync(technicalRoles.Select(x => x.TechnicalRoleId), roles, cancellationToken);
        foreach (var mapping in technicalRoles)
        {
            if (!roles.TryGetValue(mapping.TechnicalRoleId, out var role) || !IsActive(role.Status))
            {
                continue;
            }
            var context = validContainers[mapping.AgileStructureRoleConfigurationId];
            var agileRole = agileRoles[context.Assignment.AgileRoleId];
            AddOrigin(expectedRoles, role.Id, new EffectiveAccessOrigin(
                "PersonAgileRoleAssignment", context.Assignment.Id,
                $"{context.Type} {context.Name} / {agileRole.Name}",
                $"La asignación Agile en {context.Type} {context.Name} con rol {agileRole.Name} incluye el rol técnico {role.Name}.",
                PersonAgileRoleAssignmentId: context.Assignment.Id,
                AgileStructureRoleConfigurationId: context.Container.Id,
                AgileRoleId: agileRole.Id,
                StructureType: context.Type,
                StructureId: context.Id,
                StructureName: context.Name,
                AgileTechnicalCompositionId: mapping.Id,
                ValidTo: context.Validity.ValidTo));
        }

        var technicalPermissions = await _db.AgileStructureRoleTechnicalPermissions.AsNoTracking()
            .Where(x => structureIds.Contains(x.AgileStructureRoleConfigurationId))
            .ToListAsync(cancellationToken);
        await IncludePermissionsAsync(technicalPermissions.Select(x => x.TechnicalPermissionId), permissions, cancellationToken);
        foreach (var mapping in technicalPermissions)
        {
            if (!permissions.TryGetValue(mapping.TechnicalPermissionId, out var permission) || !IsActive(permission.Status))
            {
                continue;
            }
            var context = validContainers[mapping.AgileStructureRoleConfigurationId];
            var agileRole = agileRoles[context.Assignment.AgileRoleId];
            AddOrigin(expectedPermissions, permission.Id, new EffectiveAccessOrigin(
                "PersonAgileRoleAssignment", context.Assignment.Id,
                $"{context.Type} {context.Name} / {agileRole.Name}",
                $"La asignación Agile en {context.Type} {context.Name} con rol {agileRole.Name} incluye el permiso técnico {permission.Name}.",
                PersonAgileRoleAssignmentId: context.Assignment.Id,
                AgileStructureRoleConfigurationId: context.Container.Id,
                AgileRoleId: agileRole.Id,
                StructureType: context.Type,
                StructureId: context.Id,
                StructureName: context.Name,
                AgileTechnicalCompositionId: mapping.Id,
                ValidTo: context.Validity.ValidTo));
        }
    }

    private async Task AddAuthorizedExceptionsAsync(
        long personId,
        DateTimeOffset effectiveAt,
        Dictionary<long, TechnicalRole> roles,
        Dictionary<long, TechnicalPermission> permissions,
        Dictionary<long, List<EffectiveAccessOrigin>> expectedRoles,
        Dictionary<long, List<EffectiveAccessOrigin>> expectedPermissions,
        CancellationToken cancellationToken
    )
    {
        var personItemIds = _db.CertificationItems.AsNoTracking().IgnoreQueryFilters()
            .Where(item => !item.IsDeleted && item.PersonId == personId).Select(item => item.Id);
        var personDeviationIds = _db.AccessDeviations.AsNoTracking().IgnoreQueryFilters()
            .Where(deviation => !deviation.IsDeleted && deviation.PersonId == personId).Select(deviation => deviation.Id);
        var exceptions = await _db.AccessPolicyExceptions.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.ApprovedBySysUserId.HasValue && x.ExpiresAt >= effectiveAt
                        && (x.Status == "" || x.Status == "Active" || x.Status == "Activo" || x.Status == "Approved")
                        && ((x.CertificationItemId.HasValue && personItemIds.Contains(x.CertificationItemId.Value))
                            || (x.AccessDeviationId.HasValue && personDeviationIds.Contains(x.AccessDeviationId.Value))))
            .Select(x => new { x.Id, x.CertificationItemId, x.AccessDeviationId, x.Justification, x.ExpiresAt })
            .ToListAsync(cancellationToken);
        if (exceptions.Count == 0)
        {
            return;
        }

        var itemIds = exceptions.Where(x => x.CertificationItemId.HasValue)
            .Select(x => x.CertificationItemId!.Value).Distinct().ToArray();
        var deviationIds = exceptions.Where(x => x.AccessDeviationId.HasValue)
            .Select(x => x.AccessDeviationId!.Value).Distinct().ToArray();
        var items = await _db.CertificationItems.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && itemIds.Contains(x.Id) && x.PersonId == personId)
            .Select(x => new { x.Id, x.TechnicalRoleId, x.TechnicalPermissionId, x.AccountId, x.AccessDisplayName })
            .ToDictionaryAsync(x => x.Id, cancellationToken);
        var accessDeviations = await _db.AccessDeviations.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && deviationIds.Contains(x.Id) && x.PersonId == personId)
            .Select(x => new { x.Id, x.TechnicalRoleId, x.TechnicalPermissionId, x.AccountId, x.DeviationNumber })
            .ToDictionaryAsync(x => x.Id, cancellationToken);

        await IncludeRolesAsync(items.Values.Select(x => x.TechnicalRoleId)
            .Concat(accessDeviations.Values.Select(x => x.TechnicalRoleId))
            .Where(x => x.HasValue).Select(x => x!.Value), roles, cancellationToken);
        await IncludePermissionsAsync(items.Values.Select(x => x.TechnicalPermissionId)
            .Concat(accessDeviations.Values.Select(x => x.TechnicalPermissionId))
            .Where(x => x.HasValue).Select(x => x!.Value), permissions, cancellationToken);

        foreach (var exception in exceptions)
        {
            if (exception.CertificationItemId.HasValue && items.TryGetValue(exception.CertificationItemId.Value, out var item))
            {
                if ((item.TechnicalRoleId.HasValue || item.TechnicalPermissionId.HasValue) && item.AccountId is not > 0)
                    throw new InvalidOperationException("La excepción de acceso no identifica la Cuenta del ítem; no puede extender su autoridad a otra Cuenta ni inferirse ausencia.");
                var origin = new EffectiveAccessOrigin(
                    "AuthorizedException", exception.Id, item.AccessDisplayName,
                    string.IsNullOrWhiteSpace(exception.Justification) ? "Excepción de acceso autorizada." : exception.Justification,
                    AccessPolicyExceptionId: exception.Id,
                    CertificationItemId: item.Id,
                    AccountId: item.AccountId,
                    ValidTo: exception.ExpiresAt);
                if (item.TechnicalRoleId is long technicalRoleId && roles.TryGetValue(technicalRoleId, out var role) && IsActive(role.Status))
                {
                    AddOrigin(expectedRoles, technicalRoleId, origin);
                }
                if (item.TechnicalPermissionId is long technicalPermissionId && permissions.TryGetValue(technicalPermissionId, out var permission) && IsActive(permission.Status))
                {
                    AddOrigin(expectedPermissions, technicalPermissionId, origin);
                }
            }
            else if (exception.AccessDeviationId.HasValue && accessDeviations.TryGetValue(exception.AccessDeviationId.Value, out var deviation)
                     && (deviation.TechnicalRoleId.HasValue || deviation.TechnicalPermissionId.HasValue))
            {
                if (deviation.AccountId is not > 0)
                    throw new InvalidOperationException("La excepción de acceso no identifica la Cuenta del desvío; no puede extender su autoridad a otra Cuenta ni inferirse ausencia.");
                var origin = new EffectiveAccessOrigin(
                    "AuthorizedException", exception.Id, deviation.DeviationNumber,
                    string.IsNullOrWhiteSpace(exception.Justification) ? "Excepción de acceso autorizada." : exception.Justification,
                    AccessPolicyExceptionId: exception.Id,
                    AccessDeviationId: deviation.Id,
                    AccountId: deviation.AccountId,
                    ValidTo: exception.ExpiresAt);
                if (deviation.TechnicalRoleId is long roleId && roles.TryGetValue(roleId, out var role) && IsActive(role.Status))
                    AddOrigin(expectedRoles, roleId, origin with { SourceName = role.Name });
                if (deviation.TechnicalPermissionId is long permissionId && permissions.TryGetValue(permissionId, out var permission) && IsActive(permission.Status))
                    AddOrigin(expectedPermissions, permissionId, origin with { SourceName = permission.Name });
            }
        }
    }

    private async Task ExpandExpectedRoleTreeAsync(
        Dictionary<long, TechnicalRole> roles,
        Dictionary<long, TechnicalPermission> permissions,
        Dictionary<long, List<EffectiveAccessOrigin>> expectedRoles,
        Dictionary<long, List<EffectiveAccessOrigin>> expectedPermissions,
        CancellationToken cancellationToken
    )
    {
        var roleRelations = new List<TechnicalRoleComposition>();
        var reachable = new HashSet<long>(expectedRoles.Keys);
        var frontier = new Queue<long>(reachable);
        while (frontier.Count > 0)
        {
            var parentIds = new List<long>(1000);
            while (frontier.Count > 0 && parentIds.Count < 1000)
                parentIds.Add(frontier.Dequeue());
            var relations = await _db.TechnicalRoleCompositions.AsNoTracking().IgnoreQueryFilters()
                .Where(x => parentIds.Contains(x.ReceivingTechnicalRoleId))
                .ToListAsync(cancellationToken);
            roleRelations.AddRange(relations);
            foreach (var relation in relations)
                if (reachable.Add(relation.ContributingTechnicalRoleId))
                    frontier.Enqueue(relation.ContributingTechnicalRoleId);
        }
        var relationsByParent = roleRelations.ToLookup(x => x.ReceivingTechnicalRoleId);
        await IncludeRolesAsync(reachable, roles, cancellationToken);
        // Un mismo nodo puede recibirse por varios caminos. Visitarlo una vez por origen,
        // incluso si se alcanzó después de haber procesado otra raíz.
        var queue = new Queue<(long Id, EffectiveAccessOrigin Root, EffectiveAccessOrigin Current)>(
            expectedRoles.SelectMany(pair => pair.Value.Select(origin => (pair.Key, origin, origin))));
        var expanded = new HashSet<(long, EffectiveAccessOrigin)>();
        while (queue.TryDequeue(out var entry))
        {
            if (!expanded.Add((entry.Id, entry.Root))) continue;
            foreach (var relation in relationsByParent[entry.Id])
            {
                if (!roles.TryGetValue(relation.ContributingTechnicalRoleId, out var child) || !IsActive(child.Status)
                    || entry.Root.ExcludedRoles?.Contains(child.Id) == true
                    || expanded.Contains((child.Id, entry.Root))) continue;
                var inherited = entry.Current with
                {
                    ParentTechnicalRoleId = entry.Id,
                    TechnicalCompositionId = relation.Id,
                    Reason = $"{entry.Current.Reason} El rol técnico incluye el subrol {child.Name}."
                };
                AddOrigin(expectedRoles, child.Id, inherited);
                queue.Enqueue((child.Id, entry.Root, inherited));
            }
        }

        var roleIds = expectedRoles.Keys.ToArray();
        var technicalRolePermissions = await _db.TechnicalRolePermissions.AsNoTracking().IgnoreQueryFilters()
            .Where(x => roleIds.Contains(x.TechnicalRoleId))
            .ToListAsync(cancellationToken);
        await IncludePermissionsAsync(technicalRolePermissions.Select(x => x.TechnicalPermissionId), permissions, cancellationToken);
        foreach (var mapping in technicalRolePermissions)
        {
            if (!permissions.TryGetValue(mapping.TechnicalPermissionId, out var permission) || !IsActive(permission.Status))
            {
                continue;
            }
            foreach (var origin in expectedRoles[mapping.TechnicalRoleId])
            {
                if (origin.ExcludedPermissions?.Contains(permission.Id) == true) continue;
                AddOrigin(expectedPermissions, permission.Id, origin with
                {
                    ParentTechnicalRoleId = mapping.TechnicalRoleId,
                    TechnicalCompositionId = mapping.Id,
                    Reason = $"{origin.Reason} El rol técnico hereda el permiso {permission.Name}."
                });
            }
        }
    }

    private async Task LoadObservedAccessAsync(
        long personId,
        DateTimeOffset effectiveAt,
        Dictionary<long, TechnicalRole> roles,
        Dictionary<long, TechnicalPermission> permissions,
        Dictionary<long, List<EffectiveAccessOrigin>> expectedRoles,
        Dictionary<long, List<EffectiveAccessOrigin>> expectedPermissions,
        Dictionary<long, List<EffectiveAccessOrigin>> observedRoles,
        Dictionary<long, List<EffectiveAccessOrigin>> observedPermissions,
        bool includePolicyExpected,
        CancellationToken cancellationToken,
        bool includeObservedDetails = true
    )
    {
        var accounts = await _db.Accounts.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.PersonId == personId)
            .ToDictionaryAsync(x => x.Id, cancellationToken);
        if (accounts.Count == 0)
        {
            return;
        }
        var accountIds = accounts.Keys.ToArray();

        var roleAssignments = await _db.AccountTechnicalRoleAssignments.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && accountIds.Contains(x.AccountId))
            .ToListAsync(cancellationToken);
        await IncludeRolesAsync(roleAssignments.Select(x => x.TechnicalRoleId), roles, cancellationToken);
        var roleAssignmentIds = roleAssignments.Select(x => x.Id).ToArray();
        List<AccountTechnicalRoleAssignmentSource> roleSources = roleAssignmentIds.Length == 0
            ? []
            : await _db.AccountTechnicalRoleAssignmentSources.AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted
                            && roleAssignmentIds.Contains(x.AccountTechnicalRoleAssignmentId)
                            && x.SourceCategory == TechnicalAccessAssignmentSourceCategories.Justification
                            && x.Status == TechnicalAccessAssignmentSourceStatuses.Active
                            && x.ClosedAt == null
                            && x.ValidFrom <= effectiveAt
                            && (!x.ValidUntil.HasValue || x.ValidUntil > effectiveAt))
                .ToListAsync(cancellationToken);
        var roleSourcesByAssignment = roleSources.ToLookup(x => x.AccountTechnicalRoleAssignmentId);
        foreach (var assignment in roleAssignments)
        {
            if (!roles.TryGetValue(assignment.TechnicalRoleId, out var role))
            {
                continue;
            }
            var account = accounts[assignment.AccountId];
            if (includeObservedDetails && assignment.ObservedState == TechnicalAccessAssignmentStates.Present)
            {
                AddOrigin(observedRoles, role.Id, new EffectiveAccessOrigin(
                    "ObservedRoleAssignment", assignment.Id, account.Username,
                    $"Rol observado directamente en la cuenta {account.Username}. Fuentes vigentes: {assignment.SourceSummary}.",
                    AccountId: account.Id, AccountName: account.Username));
            }
            if (!includePolicyExpected)
            {
                continue;
            }
            if (!IsActive(role.Status))
            {
                continue;
            }
            foreach (var source in roleSourcesByAssignment[assignment.Id])
            {
                if (IsModelManagedAssignmentSource(source.SourceType))
                {
                    continue;
                }
                AddOrigin(expectedRoles, role.Id, new EffectiveAccessOrigin(
                    "TechnicalAssignmentSource", source.Id, source.SourceName,
                    string.IsNullOrWhiteSpace(source.Reason)
                        ? $"La fuente {source.SourceName} justifica el Rol Técnico en la cuenta {account.Username}."
                        : source.Reason,
                    AccountId: account.Id, AccountName: account.Username, ValidTo: source.ValidUntil));
            }
        }

        var permissionAssignments = await _db.AccountTechnicalPermissionAssignments.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && accountIds.Contains(x.AccountId))
            .ToListAsync(cancellationToken);
        await IncludePermissionsAsync(permissionAssignments.Select(x => x.TechnicalPermissionId), permissions, cancellationToken);
        var permissionAssignmentIds = permissionAssignments.Select(x => x.Id).ToArray();
        List<AccountTechnicalPermissionAssignmentSource> permissionSources = permissionAssignmentIds.Length == 0
            ? []
            : await _db.AccountTechnicalPermissionAssignmentSources.AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted
                            && permissionAssignmentIds.Contains(x.AccountTechnicalPermissionAssignmentId)
                            && x.SourceCategory == TechnicalAccessAssignmentSourceCategories.Justification
                            && x.Status == TechnicalAccessAssignmentSourceStatuses.Active
                            && x.ClosedAt == null
                            && x.ValidFrom <= effectiveAt
                            && (!x.ValidUntil.HasValue || x.ValidUntil > effectiveAt))
                .ToListAsync(cancellationToken);
        var permissionSourcesByAssignment = permissionSources.ToLookup(x => x.AccountTechnicalPermissionAssignmentId);
        foreach (var assignment in permissionAssignments)
        {
            if (!permissions.TryGetValue(assignment.TechnicalPermissionId, out var permission))
            {
                continue;
            }
            var account = accounts[assignment.AccountId];
            if (includeObservedDetails && assignment.ObservedState == TechnicalAccessAssignmentStates.Present)
            {
                AddOrigin(observedPermissions, permission.Id, new EffectiveAccessOrigin(
                    "ObservedPermissionAssignment", assignment.Id, account.Username,
                    $"Permiso observado directamente en la cuenta {account.Username}. Fuentes vigentes: {assignment.SourceSummary}.",
                    AccountId: account.Id, AccountName: account.Username));
            }
            if (!includePolicyExpected)
            {
                continue;
            }
            if (!IsActive(permission.Status))
            {
                continue;
            }
            foreach (var source in permissionSourcesByAssignment[assignment.Id])
            {
                if (IsModelManagedAssignmentSource(source.SourceType))
                {
                    continue;
                }
                AddOrigin(expectedPermissions, permission.Id, new EffectiveAccessOrigin(
                    "TechnicalAssignmentSource", source.Id, source.SourceName,
                    string.IsNullOrWhiteSpace(source.Reason)
                        ? $"La fuente {source.SourceName} justifica el Permiso Técnico en la cuenta {account.Username}."
                        : source.Reason,
                    AccountId: account.Id, AccountName: account.Username, ValidTo: source.ValidUntil));
            }
        }

        if (!includeObservedDetails) return;
        var observedRoleIds = observedRoles.Keys.ToArray();
        var inheritedPermissions = await _db.TechnicalRolePermissions.AsNoTracking().IgnoreQueryFilters()
            .Where(x => observedRoleIds.Contains(x.TechnicalRoleId))
            .ToListAsync(cancellationToken);
        await IncludePermissionsAsync(inheritedPermissions.Select(x => x.TechnicalPermissionId), permissions, cancellationToken);
        foreach (var mapping in inheritedPermissions)
        {
            if (!permissions.TryGetValue(mapping.TechnicalPermissionId, out var permission))
            {
                continue;
            }
            foreach (var origin in observedRoles[mapping.TechnicalRoleId])
            {
                AddOrigin(observedPermissions, permission.Id, origin with
                {
                    SourceType = "ObservedInheritedPermission",
                    ParentTechnicalRoleId = mapping.TechnicalRoleId,
                    TechnicalCompositionId = mapping.Id,
                    Reason = $"Permiso {permission.Name} observado por herencia del rol técnico. {origin.Reason}"
                });
            }
        }
    }

    private async Task ApplyBusinessApplicationGateAsync(
        IReadOnlyDictionary<long, TechnicalRole> roles,
        IReadOnlyDictionary<long, TechnicalPermission> permissions,
        Dictionary<long, List<EffectiveAccessOrigin>> expectedRoles,
        Dictionary<long, List<EffectiveAccessOrigin>> expectedPermissions,
        CancellationToken cancellationToken)
    {
        var applicationIds = expectedRoles.Keys
            .Where(roles.ContainsKey)
            .Select(id => roles[id].BusinessApplicationId).OfType<long>()
            .Concat(expectedPermissions.Keys.Where(permissions.ContainsKey)
                .Select(id => permissions[id].BusinessApplicationId))
            .Where(id => id > 0)
            .Distinct()
            .ToArray();
        if (applicationIds.Length == 0) return;

        var activeApplicationIds = (await _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters()
            .Where(application => applicationIds.Contains(application.Id)
                                  && !application.IsDeleted
                                  && application.Status == "Active")
            .Select(application => application.Id)
            .ToArrayAsync(cancellationToken)).ToHashSet();

        foreach (var roleId in expectedRoles.Keys
                     .Where(roles.ContainsKey)
                     .Where(id => roles[id].BusinessApplicationId is long applicationId
                                  && !activeApplicationIds.Contains(applicationId))
                     .ToArray())
            expectedRoles.Remove(roleId);
        foreach (var permissionId in expectedPermissions.Keys
                     .Where(permissions.ContainsKey)
                     .Where(id => permissions[id].BusinessApplicationId > 0
                                  && !activeApplicationIds.Contains(permissions[id].BusinessApplicationId))
                     .ToArray())
            expectedPermissions.Remove(permissionId);
    }

    private static IReadOnlyList<EffectiveTechnicalAccess> BuildRoleResults(
        IReadOnlyDictionary<long, TechnicalRole> catalog,
        IReadOnlyDictionary<long, long> rolePlatformIds,
        IReadOnlyDictionary<long, string> technicalPlatforms,
        IReadOnlyDictionary<long, string> applications,
        IReadOnlyDictionary<long, List<EffectiveAccessOrigin>> expected,
        IReadOnlyDictionary<long, List<EffectiveAccessOrigin>> observed
    )
    {
        return expected.Keys.Concat(observed.Keys).Distinct()
            .Where(catalog.ContainsKey)
            .Select(id => BuildAccess("TechnicalRole", catalog[id].Id, catalog[id].PublicId, catalog[id].Code, catalog[id].Name,
                catalog[id].ConnectorId is long connectorId && rolePlatformIds.TryGetValue(connectorId, out var platformId) ? platformId : null,
                catalog[id].BusinessApplicationId, technicalPlatforms, applications, expected, observed)
                with { ConfiguredStatus = catalog[id].Status, MaterializationMode = catalog[id].MaterializationMode })
            .OrderBy(x => x.TechnicalPlatformName).ThenBy(x => x.ApplicationName).ThenBy(x => x.Name).ToArray();
    }

    private static IReadOnlyList<EffectiveTechnicalAccess> BuildPermissionResults(
        IReadOnlyDictionary<long, TechnicalPermission> catalog,
        IReadOnlyDictionary<long, long> permissionPlatformIds,
        IReadOnlyDictionary<long, string> technicalPlatforms,
        IReadOnlyDictionary<long, string> applications,
        IReadOnlyDictionary<long, List<EffectiveAccessOrigin>> expected,
        IReadOnlyDictionary<long, List<EffectiveAccessOrigin>> observed
    )
    {
        return expected.Keys.Concat(observed.Keys).Distinct()
            .Where(catalog.ContainsKey)
            .Select(id => BuildAccess("TechnicalPermission", catalog[id].Id, catalog[id].PublicId, catalog[id].Code, catalog[id].Name,
                permissionPlatformIds.GetValueOrDefault(catalog[id].TechnicalAccessResourceId), catalog[id].BusinessApplicationId, technicalPlatforms, applications, expected, observed)
                with { ConfiguredStatus = catalog[id].Status })
            .OrderBy(x => x.TechnicalPlatformName).ThenBy(x => x.ApplicationName).ThenBy(x => x.Name).ToArray();
    }

    private static EffectiveTechnicalAccess BuildAccess(
        string type,
        long id,
        Guid publicId,
        string code,
        string name,
        long? technicalPlatformId,
        long? businessApplicationId,
        IReadOnlyDictionary<long, string> technicalPlatforms,
        IReadOnlyDictionary<long, string> applications,
        IReadOnlyDictionary<long, List<EffectiveAccessOrigin>> expected,
        IReadOnlyDictionary<long, List<EffectiveAccessOrigin>> observed
    )
    {
        var isExpected = expected.ContainsKey(id);
        var isObserved = observed.ContainsKey(id);
        var classification = isExpected && isObserved
            ? EffectiveAccessClassifications.Ok
            // La falta de una observación no prueba ausencia física. La comparación
            // confirmada por Cuenta se calcula con evidencia de su Conector.
            : isExpected ? EffectiveAccessClassifications.Unknown : EffectiveAccessClassifications.Excess;
        return new EffectiveTechnicalAccess(
            type, id, publicId, code, name, technicalPlatformId,
            technicalPlatformId.HasValue ? technicalPlatforms.GetValueOrDefault(technicalPlatformId.Value, "Sin plataforma técnica") : string.Empty,
            businessApplicationId, businessApplicationId.HasValue ? applications.GetValueOrDefault(businessApplicationId.Value) : null,
            isExpected, isObserved, classification,
            expected.GetValueOrDefault(id, []).Distinct().ToArray(),
            observed.GetValueOrDefault(id, []).Distinct().ToArray());
    }

    internal static (string Type, long Id, string Name, AgileValidityPeriod Validity)? ResolveActiveStructure(
        PersonAgileRoleAssignment assignment,
        DateTimeOffset effectiveDate,
        IReadOnlyDictionary<long, AgileTribe> tribes,
        IReadOnlyDictionary<long, AgileSquad> squads,
        IReadOnlyDictionary<long, AgileChapter> chapters,
        IReadOnlyDictionary<long, AgileGuild> guilds
    )
    {
        var squad = squads.GetValueOrDefault(assignment.SquadId ?? 0);
        return ResolveActiveStructure(assignment.StructureType, effectiveDate,
            tribes.GetValueOrDefault(assignment.TribeId ?? 0), squad,
            tribes.GetValueOrDefault(squad?.TribeId ?? 0),
            chapters.GetValueOrDefault(assignment.ChapterId ?? 0), guilds.GetValueOrDefault(assignment.GuildId ?? 0));
    }

    internal static (string Type, long Id, string Name, AgileValidityPeriod Validity)? ResolveActiveStructure(
        string? structureType, DateTimeOffset effectiveDate, AgileTribe? tribe, AgileSquad? squad,
        AgileTribe? parentTribe, AgileChapter? chapter, AgileGuild? guild)
    {
        var type = structureType?.Trim();
        if (type?.Equals("Tribe", StringComparison.OrdinalIgnoreCase) == true && tribe is not null
            && IsActive(tribe.Status) && IsWithin(tribe.StartDate, tribe.EndDate, effectiveDate))
        {
            return ("Tribe", tribe.Id, tribe.Name, new(tribe.StartDate, tribe.EndDate));
        }
        if (type?.Equals("Squad", StringComparison.OrdinalIgnoreCase) == true && squad is not null
            && IsActive(squad.Status) && IsWithin(squad.StartDate, squad.EndDate, effectiveDate)
            && parentTribe is not null
            && IsActive(parentTribe.Status) && IsWithin(parentTribe.StartDate, parentTribe.EndDate, effectiveDate))
        {
            var validity = new AgileValidityPeriod(squad.StartDate, squad.EndDate)
                .Intersect(new(parentTribe.StartDate, parentTribe.EndDate));
            return ("Squad", squad.Id, squad.Name, validity);
        }
        if (type?.Equals("Chapter", StringComparison.OrdinalIgnoreCase) == true && chapter is not null && IsActive(chapter.Status))
        {
            return ("Chapter", chapter.Id, chapter.Name, default);
        }
        if (type?.Equals("Guild", StringComparison.OrdinalIgnoreCase) == true && guild is not null && IsActive(guild.Status))
        {
            return ("Guild", guild.Id, guild.Name, default);
        }
        return null;
    }

    internal static bool IsActive(
        string? status
    )
    {
        return string.IsNullOrWhiteSpace(status)
           || status.Equals("Active", StringComparison.OrdinalIgnoreCase)
           || status.Equals("Activo", StringComparison.OrdinalIgnoreCase)
           || status.Equals("Pendiente de baja", StringComparison.OrdinalIgnoreCase)
           || status.Equals("Baja fallida", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsWithin(
        DateTimeOffset? from,
        DateTimeOffset? to,
        DateTimeOffset effectiveDate
    )
        => new AgileValidityPeriod(from, to).Contains(effectiveDate);

    private static DateTimeOffset? MinValidTo(
        params DateTimeOffset?[] values
    )
    {
        var definedValues = values.Where(x => x.HasValue).Select(x => x!.Value).ToArray();
        return definedValues.Length == 0 ? null : definedValues.Min();
    }

    private static bool IsModelManagedAssignmentSource(string sourceType)
    {
        // Estas fuentes guardan la justificación aplicada a la Cuenta. El modelo
        // organizativo y Agile ya aportó su origen esperado en este cálculo.
        return sourceType.Equals(TechnicalAccessAssignmentSourceTypes.PersonOrganizationalAssignment, StringComparison.OrdinalIgnoreCase)
               || sourceType.Equals(TechnicalAccessAssignmentSourceTypes.PersonAdditionalLaborRoleAssignment, StringComparison.OrdinalIgnoreCase)
               || sourceType.Equals(TechnicalAccessAssignmentSourceTypes.PersonAgileRoleAssignment, StringComparison.OrdinalIgnoreCase)
               || sourceType.Equals(TechnicalAccessAssignmentSourceTypes.EffectiveAccessOrigin, StringComparison.OrdinalIgnoreCase);
    }

    private static void AddOrigin(
        Dictionary<long, List<EffectiveAccessOrigin>> target,
        long accessId,
        EffectiveAccessOrigin origin
    )
    {
        if (!target.TryGetValue(accessId, out var origins))
        {
            origins = [];
            target[accessId] = origins;
        }
        if (!origins.Contains(origin))
        {
            origins.Add(origin);
        }
    }
}
