using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Agile;
using SATAxis.Application.Common;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Data;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Services;

public sealed class AgileGovernanceStore : IAgileGovernanceStore
{
    private readonly SataxisDbContext _db;

    public AgileGovernanceStore(
        SataxisDbContext db
    )
    {
        _db = db;
    }

    public Task EnsureSchemaAsync(
        CancellationToken cancellationToken = default
    )
    {
        return AgileRawSqlStore.EnsureSchemaAsync(_db, cancellationToken);
    }

    public async Task<AgileDashboardCounters> GetDashboardCountersAsync(
        CancellationToken cancellationToken = default
    )
    {
        await EnsureSchemaAsync(cancellationToken);
        var assignedPeople = await AgileRawSqlStore.ScalarLongAsync(_db, AgileEffectiveAssignmentQuery.MembershipCte
            + "SELECT COUNT(DISTINCT PersonId) FROM EffectiveAgileMembership;", cancellationToken,
            new Dictionary<string, object?> { ["@effectiveAt"] = DateTimeOffset.UtcNow });
        return new AgileDashboardCounters(
            await AgileRawSqlStore.CountWhereAsync(_db, "AgileTribes", "Status = 'Activo'", cancellationToken),
            await AgileRawSqlStore.CountWhereAsync(_db, "AgileSquads", "Status = 'Activo'", cancellationToken),
            checked((int)assignedPeople),
            await AgileRawSqlStore.SumAsync(_db, "PersonAgileRoleAssignments", "DerivedTechnicalPermissionCount", "Status IN ('Activo','Temporal')", cancellationToken),
            await AgileRawSqlStore.SumAsync(_db, "PersonAgileRoleAssignments", "UnexpectedTechnicalPermissionCount", "Status IN ('Activo','Temporal')", cancellationToken),
            await AgileRawSqlStore.SumAsync(_db, "PersonAgileRoleAssignments", "SoDConflictCount", "Status IN ('Activo','Temporal')", cancellationToken));
    }

    public async Task<IReadOnlyDictionary<string, object?>> GetCatalogAsync(
        CancellationToken cancellationToken = default
    )
    {
        await EnsureSchemaAsync(cancellationToken);

        var organizationUnits = await _db.OrganizationUnits.AsNoTracking().IgnoreQueryFilters().Where(x => !x.IsDeleted).OrderBy(x => x.Name)
            .Select(x => new { x.PublicId, x.Id, x.Code, x.Name, x.OrganizationUnitTypeId, x.ParentOrganizationUnitId }).ToListAsync(cancellationToken);
        var organizationUnitPublicIdMap = organizationUnits.ToDictionary(x => x.Id, x => x.PublicId);
        var organizationUnitTypePublicIdMap = await _db.OrganizationUnitTypes.AsNoTracking().IgnoreQueryFilters().Where(x => !x.IsDeleted)
            .ToDictionaryAsync(x => x.Id, x => x.PublicId, cancellationToken);
        var positions = await _db.Positions.AsNoTracking().IgnoreQueryFilters().Where(x => !x.IsDeleted).OrderBy(x => x.Name)
            .Select(x => new { x.PublicId, x.Id, x.Code, x.Name }).ToListAsync(cancellationToken);
        var peopleRaw = await _db.Persons.AsNoTracking().IgnoreQueryFilters().Where(x => !x.IsDeleted && !x.CreationPending)
            .OrderBy(x => x.LastName).ThenBy(x => x.FirstName).Take(1000)
            .Select(x => new { x.PublicId, x.Id, x.EmployeeNumber, x.FirstName, x.LastName, x.Email })
            .ToListAsync(cancellationToken);
        var primaryAssignments = await (
            from assignment in _db.PersonOrganizationalAssignments.AsNoTracking().IgnoreQueryFilters().OperationallyEffectiveAt(_db, DateTimeOffset.UtcNow)
            join pair in _db.OrganizationUnitPositions.AsNoTracking().IgnoreQueryFilters() on assignment.OrganizationUnitPositionId equals pair.Id
            join unit in _db.OrganizationUnits.AsNoTracking().IgnoreQueryFilters() on pair.OrganizationUnitId equals unit.Id
            join position in _db.Positions.AsNoTracking().IgnoreQueryFilters() on pair.PositionId equals position.Id
            where !pair.IsDeleted && !unit.IsDeleted && !position.IsDeleted && assignment.IsPrimary
            select new { assignment.PersonId, OrganizationUnitId = unit.PublicId, OrganizationUnitName = unit.Name, PositionId = position.PublicId, PositionName = position.Name })
            .ToListAsync(cancellationToken);
        var assignmentByPerson = primaryAssignments.GroupBy(x => x.PersonId).ToDictionary(x => x.Key, x => x.First());
        var persons = peopleRaw.Select(x =>
        {
            var displayName = $"{x.FirstName} {x.LastName}".Trim();
            assignmentByPerson.TryGetValue(x.Id, out var assignment);
            return (IReadOnlyDictionary<string, object?>)Row(
                ("id", x.PublicId), ("code", x.EmployeeNumber),
                ("name", displayName), ("displayName", displayName),
                ("label", $"{displayName} · {x.EmployeeNumber}"),
                ("employeeNumber", x.EmployeeNumber), ("email", x.Email),
                ("organizationUnitId", assignment?.OrganizationUnitId), ("positionId", assignment?.PositionId),
                ("organizationUnitName", assignment?.OrganizationUnitName),
                ("positionName", assignment?.PositionName));
        }).ToList();

        var costCenterEntities = await _db.CostCenters.AsNoTracking().IgnoreQueryFilters().Where(x => !x.IsDeleted).OrderBy(x => x.Name).ToListAsync(cancellationToken);
        var costCenters = costCenterEntities.Select(x => Row(("id", x.PublicId), ("code", x.Code), ("name", x.Name), ("label", x.Name + " · " + x.Code))).ToList();
        var laborRoleEntities = await _db.LaborRoles.AsNoTracking().IgnoreQueryFilters().OperationallyEffective().OrderBy(x => x.Name).ToListAsync(cancellationToken);
        var laborRoles = laborRoleEntities.Select(x => Row(("id", x.PublicId), ("code", x.Code), ("name", x.Name), ("label", x.Name + " · " + x.Code))).ToList();
        var technicalPlatformEntities = await _db.TechnicalPlatforms.AsNoTracking().IgnoreQueryFilters().Where(x => !x.IsDeleted).OrderBy(x => x.Name).ToListAsync(cancellationToken);
        var technicalPlatformPublicIdMap = technicalPlatformEntities.ToDictionary(x => x.Id, x => x.PublicId);
        var technicalPlatforms = technicalPlatformEntities.Select(x => Row(("id", x.PublicId), ("code", x.Code), ("name", x.Name), ("label", x.Name + " · " + x.Code))).ToList();
        var applicationEntities = await _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters().Where(x => !x.IsDeleted).OrderBy(x => x.Name).ToListAsync(cancellationToken);
        var applicationPublicIdMap = applicationEntities.ToDictionary(x => x.Id, x => x.PublicId);
        var applicationIds = applicationEntities.Select(x => x.Id).ToArray();
        var applicationPlatformRows = await ApplicationPlatformScopeQuery.From(_db.BusinessApplicationConnectors.AsNoTracking().IgnoreQueryFilters())
            .Where(x => applicationIds.Contains(x.BusinessApplicationId))
            .OrderBy(x => x.TechnicalPlatformId)
            .Select(x => new { x.BusinessApplicationId, x.TechnicalPlatformId })
            .ToListAsync(cancellationToken);
        var applicationPlatformMap = applicationPlatformRows.GroupBy(x => x.BusinessApplicationId)
            .ToDictionary(x => x.Key, x => x.Select(item => item.TechnicalPlatformId).Distinct().ToArray());
        var applications = applicationEntities.Select(x =>
        {
            var platformPublicIds = (applicationPlatformMap.GetValueOrDefault(x.Id) ?? [])
                .Where(technicalPlatformPublicIdMap.ContainsKey)
                .Select(platformId => technicalPlatformPublicIdMap[platformId])
                .ToArray();
            return Row(("id", x.PublicId), ("code", x.Code), ("name", x.Name), ("label", x.Name + " · " + x.Code), ("technicalPlatformId", platformPublicIds.Length > 0 ? platformPublicIds[0] : (Guid?)null), ("technicalPlatformIds", platformPublicIds));
        }).ToList();
        var roleEntities = await _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters().Where(x => !x.IsDeleted).OrderBy(x => x.Name).ToListAsync(cancellationToken);
        var roleConnectorIds = roleEntities.Select(x => x.ConnectorId).Distinct().ToArray();
        var rolePlatformIds = await _db.Connectors.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && roleConnectorIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => x.TechnicalConnection.TechnicalPlatformId, cancellationToken);
        var roles = roleEntities.Select(x =>
        {
            var platformPublicId = x.ConnectorId is long connectorId && rolePlatformIds.TryGetValue(connectorId, out var platformInternalId)
                && technicalPlatformPublicIdMap.TryGetValue(platformInternalId, out var platformId) ? platformId : (Guid?)null;
            var applicationPublicId = x.BusinessApplicationId is long applicationInternalId
                && applicationPublicIdMap.TryGetValue(applicationInternalId, out var applicationId) ? applicationId : (Guid?)null;
            return Row(("id", x.PublicId), ("code", x.Code), ("name", x.Name), ("label", x.Name + " · " + x.Code), ("technicalPlatformId", platformPublicId), ("businessApplicationId", applicationPublicId));
        }).ToList();
        var permissionEntities = await _db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters().Where(x => !x.IsDeleted).OrderBy(x => x.Name).ToListAsync(cancellationToken);
        var permissionResourceIds = permissionEntities.Select(x => x.TechnicalAccessResourceId).Distinct().ToArray();
        var permissionPlatformIds = await (
            from resource in _db.TechnicalAccessResources.AsNoTracking().IgnoreQueryFilters()
            join connection in _db.TechnicalConnections.AsNoTracking().IgnoreQueryFilters()
                on resource.TechnicalConnectionId equals connection.Id
            where !resource.IsDeleted && permissionResourceIds.Contains(resource.Id)
            select new { resource.Id, connection.TechnicalPlatformId })
            .ToDictionaryAsync(x => x.Id, x => x.TechnicalPlatformId, cancellationToken);
        var permissions = permissionEntities.Select(x =>
        {
            var technicalPlatformId = permissionPlatformIds.GetValueOrDefault(x.TechnicalAccessResourceId);
            return Row(("id", x.PublicId), ("code", x.Code), ("name", x.Name), ("label", x.Name + " · " + x.Code), ("technicalPlatformId", technicalPlatformPublicIdMap.TryGetValue(technicalPlatformId, out var platformId) ? platformId : (Guid?)null), ("businessApplicationId", applicationPublicIdMap.TryGetValue(x.BusinessApplicationId, out var applicationId) ? applicationId : (Guid?)null));
        }).ToList();
        var connectorEntities = await _db.Connectors.AsNoTracking().IgnoreQueryFilters().Where(x => !x.IsDeleted).OrderBy(x => x.Name).ToListAsync(cancellationToken);
        var connectors = connectorEntities.Select(x => Row(("id", x.PublicId), ("code", x.Code), ("name", x.Name), ("label", x.Name + " · " + x.Code), ("type", x.TechnicalConnection.Type), ("supportsRemediation", x.SupportsRemediation))).ToList();

        return new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["persons"] = persons,
            ["people"] = persons,
            ["organizationUnits"] = organizationUnits.Select(x => Row(("id", x.PublicId), ("code", x.Code), ("name", x.Name), ("label", x.Name + " · " + x.Code), ("organizationUnitTypeId", organizationUnitTypePublicIdMap.TryGetValue(x.OrganizationUnitTypeId, out var typeId) ? typeId : (Guid?)null), ("parentOrganizationUnitId", x.ParentOrganizationUnitId.HasValue && organizationUnitPublicIdMap.TryGetValue(x.ParentOrganizationUnitId.Value, out var parentId) ? parentId : (Guid?)null))).ToList(),
            ["costCenters"] = costCenters,
            ["positions"] = positions.Select(x => Row(("id", x.PublicId), ("code", x.Code), ("name", x.Name), ("label", x.Name + " · " + x.Code))).ToList(),
            ["laborRoles"] = laborRoles,
            ["technicalPlatforms"] = technicalPlatforms,
            ["applications"] = applications,
            ["roles"] = roles,
            ["permissions"] = permissions,
            ["connectors"] = connectors,
            ["tribes"] = await QueryAsync(AgileReadModel.CatalogTribes, cancellationToken: cancellationToken),
            ["squads"] = await QueryAsync(AgileReadModel.CatalogSquads, cancellationToken: cancellationToken),
            ["chapters"] = await QueryAsync(AgileReadModel.CatalogChapters, cancellationToken: cancellationToken),
            ["guilds"] = await QueryAsync(AgileReadModel.CatalogGuilds, cancellationToken: cancellationToken),
            ["agileRoles"] = await QueryAsync(AgileReadModel.CatalogRoles, cancellationToken: cancellationToken),
            ["roleAssignments"] = await QueryAsync(AgileReadModel.StructureRoleConfigurations, cancellationToken: cancellationToken)
        };
    }

    public async Task<IReadOnlyDictionary<string, object?>> GetLookupsAsync(
        CancellationToken cancellationToken = default
    )
    {
        await EnsureSchemaAsync(cancellationToken);
        return new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["tribes"] = await QueryAsync(AgileReadModel.LookupTribes, cancellationToken: cancellationToken),
            ["squads"] = await QueryAsync(AgileReadModel.LookupSquads, cancellationToken: cancellationToken),
            ["chapters"] = await QueryAsync(AgileReadModel.LookupChapters, cancellationToken: cancellationToken),
            ["guilds"] = await QueryAsync(AgileReadModel.LookupGuilds, cancellationToken: cancellationToken),
            ["agileRoles"] = await QueryAsync(AgileReadModel.LookupRoles, cancellationToken: cancellationToken)
        };
    }

    public async Task<IReadOnlyList<IReadOnlyDictionary<string, object?>>> QueryAsync(
        AgileReadModel model,
        IReadOnlyDictionary<string, object?>? parameters = null,
        CancellationToken cancellationToken = default
    )
    {
        await EnsureSchemaAsync(cancellationToken);
        var sql = model switch
        {
            AgileReadModel.RiskByTribe => AgileEffectiveAssignmentQuery.MembershipCte + "SELECT Code, Name, Status, " +
            "(SELECT COUNT(DISTINCT m.PersonId) FROM EffectiveAgileMembership m WHERE m.TribeId=t.Id) AS AssignedIdentities, " +
            "(SELECT ISNULL(SUM(a.UnexpectedTechnicalPermissionCount),0) FROM sataxis.PersonAgileRoleAssignment a LEFT JOIN sataxis.AgileSquad membershipSquad ON membershipSquad.Id=a.SquadId AND membershipSquad.IsDeleted=0 WHERE (a.TribeId=t.Id OR membershipSquad.TribeId=t.Id) AND a.IsDeleted=0) AS UnexpectedAccesses, " +
            "(SELECT ISNULL(SUM(a.SoDConflictCount),0) FROM sataxis.PersonAgileRoleAssignment a LEFT JOIN sataxis.AgileSquad membershipSquad ON membershipSquad.Id=a.SquadId AND membershipSquad.IsDeleted=0 WHERE (a.TribeId=t.Id OR membershipSquad.TribeId=t.Id) AND a.IsDeleted=0) AS SoDConflicts " +
            "FROM sataxis.AgileTribe t WHERE t.IsDeleted = 0 ORDER BY UnexpectedAccesses DESC, SoDConflicts DESC, Name",
            AgileReadModel.CatalogTribes => "SELECT PublicId AS id, Code AS code, Name AS name, CONCAT(Name, N' · ', Code) AS label FROM sataxis.AgileTribe WHERE IsDeleted = 0 ORDER BY Name",
            AgileReadModel.CatalogSquads => "SELECT PublicId AS id, Code AS code, Name AS name, TribeCode AS tribeCode, CONCAT(Name, N' · ', Code) AS label FROM sataxis.AgileSquad WHERE IsDeleted = 0 ORDER BY Name",
            AgileReadModel.CatalogChapters => "SELECT PublicId AS id, Code AS code, Name AS name, CONCAT(Name, N' · ', Code) AS label FROM sataxis.AgileChapter WHERE IsDeleted = 0 ORDER BY Name",
            AgileReadModel.CatalogGuilds => "SELECT PublicId AS id, Code AS code, Name AS name, CONCAT(Name, N' · ', Code) AS label FROM sataxis.AgileGuild WHERE IsDeleted = 0 ORDER BY Name",
            AgileReadModel.CatalogRoles => "SELECT PublicId AS id, Code AS code, Name AS name, ValidFrom AS validFrom, ValidTo AS validTo, CONCAT(Name, N' · ', Code) AS label FROM sataxis.AgileRole WHERE IsDeleted = 0 ORDER BY Name",
            AgileReadModel.Tribes => AgileEffectiveAssignmentQuery.MembershipCte + "SELECT PublicId AS id, Code, Name, Description, TribeOwnerDisplayName, SponsorOrganizationUnitName, Status, StartDate, EndDate, " +
            "(SELECT COUNT(1) FROM sataxis.AgileSquad s WHERE s.TribeId = t.Id AND s.IsDeleted = 0) AS Squads, " +
            "(SELECT COUNT(DISTINCT m.PersonId) FROM EffectiveAgileMembership m WHERE m.TribeId=t.Id) AS Identities " +
            "FROM sataxis.AgileTribe t WHERE t.IsDeleted = 0 ORDER BY Name",
            AgileReadModel.Squads => AgileEffectiveAssignmentQuery.MembershipCte + "SELECT s.PublicId AS id, s.Code, s.Name, s.TribeCode, t.Name AS TribeName, s.ProductOwnerDisplayName, s.TechnicalLeadDisplayName, s.FunctionalOwnerDisplayName, s.Objective, s.Status, s.StartDate, s.EndDate, " +
            "(SELECT COUNT(DISTINCT m.PersonId) FROM EffectiveAgileMembership m WHERE m.SquadId=s.Id) AS Identities " +
            "FROM sataxis.AgileSquad s INNER JOIN sataxis.AgileTribe t ON t.Id = s.TribeId WHERE s.IsDeleted = 0 ORDER BY t.Name, s.Name",
            AgileReadModel.Chapters => AgileEffectiveAssignmentQuery.MembershipCte + "SELECT c.PublicId AS id, c.Code, c.Name, c.ChapterLeadDisplayName, c.Description, c.Status, " +
            "(SELECT COUNT(DISTINCT m.PersonId) FROM EffectiveAgileMembership m WHERE m.ChapterId=c.Id) AS Identities " +
            "FROM sataxis.AgileChapter c WHERE c.IsDeleted = 0 ORDER BY c.Name",
            AgileReadModel.Roles => @"SELECT r.PublicId AS id, r.Code, r.Name, r.Description, r.Status, r.ValidFrom, r.ValidTo,
                (SELECT STRING_AGG(CONVERT(nvarchar(max), tr.PublicId), N',') FROM sataxis.AgileStructureRoleConfiguration acr JOIN sataxis.AgileStructureRoleTechnicalRole atr ON atr.AgileStructureRoleConfigurationId=acr.Id JOIN sataxis.TechnicalRole tr ON tr.Id=atr.TechnicalRoleId AND tr.IsDeleted=0 WHERE acr.AgileRoleId=r.Id AND acr.IsDeleted=0) AS TechnicalRoleIds,
                (SELECT STRING_AGG(CONVERT(nvarchar(max), tp.PublicId), N',') FROM sataxis.AgileStructureRoleConfiguration acr JOIN sataxis.AgileStructureRoleTechnicalPermission atp ON atp.AgileStructureRoleConfigurationId=acr.Id JOIN sataxis.TechnicalPermission tp ON tp.Id=atp.TechnicalPermissionId AND tp.IsDeleted=0 WHERE acr.AgileRoleId=r.Id AND acr.IsDeleted=0) AS TechnicalPermissionIds,
                (SELECT STRING_AGG(CONCAT(tr.Code, N' · ', tr.Name), N'; ') FROM sataxis.AgileStructureRoleConfiguration acr JOIN sataxis.AgileStructureRoleTechnicalRole atr ON atr.AgileStructureRoleConfigurationId=acr.Id JOIN sataxis.TechnicalRole tr ON tr.Id=atr.TechnicalRoleId WHERE acr.AgileRoleId=r.Id AND acr.IsDeleted=0 AND tr.IsDeleted=0) AS TechnicalRoles,
                (SELECT STRING_AGG(CONCAT(tp.Code, N' · ', tp.Name), N'; ') FROM sataxis.AgileStructureRoleConfiguration acr JOIN sataxis.AgileStructureRoleTechnicalPermission atp ON atp.AgileStructureRoleConfigurationId=acr.Id JOIN sataxis.TechnicalPermission tp ON tp.Id=atp.TechnicalPermissionId WHERE acr.AgileRoleId=r.Id AND acr.IsDeleted=0 AND tp.IsDeleted=0) AS TechnicalPermissions,
                (SELECT COUNT(1) FROM sataxis.AgileStructureRoleConfiguration acr WHERE acr.AgileRoleId=r.Id) AS AssignmentCount
            FROM sataxis.AgileRole r WHERE r.IsDeleted = 0 ORDER BY r.Name",
            AgileReadModel.RoleDetail => @"SELECT r.PublicId AS id, r.Code, r.Name, r.Description, r.Status, r.ValidFrom, r.ValidTo, r.RowVersion,
                (SELECT STRING_AGG(CONVERT(nvarchar(max), atr.TechnicalRoleId), N',') FROM sataxis.AgileStructureRoleConfiguration acr JOIN sataxis.AgileStructureRoleTechnicalRole atr ON atr.AgileStructureRoleConfigurationId=acr.Id WHERE acr.AgileRoleId=r.Id AND acr.IsDeleted=0) AS TechnicalRoleInternalIds,
                (SELECT STRING_AGG(CONVERT(nvarchar(max), atp.TechnicalPermissionId), N',') FROM sataxis.AgileStructureRoleConfiguration acr JOIN sataxis.AgileStructureRoleTechnicalPermission atp ON atp.AgileStructureRoleConfigurationId=acr.Id WHERE acr.AgileRoleId=r.Id AND acr.IsDeleted=0) AS TechnicalPermissionInternalIds,
                (SELECT STRING_AGG(CONCAT(tr.Name, N'|', tr.Code, N'|', tr.PublicId), N';;') FROM sataxis.AgileStructureRoleConfiguration acr JOIN sataxis.AgileStructureRoleTechnicalRole atr ON atr.AgileStructureRoleConfigurationId=acr.Id JOIN sataxis.TechnicalRole tr ON tr.Id=atr.TechnicalRoleId WHERE acr.AgileRoleId=r.Id AND acr.IsDeleted=0 AND tr.IsDeleted=0) AS TechnicalRoleSummary,
                (SELECT STRING_AGG(CONCAT(tp.Name, N'|', tp.Code, N'|', tp.PublicId), N';;') FROM sataxis.AgileStructureRoleConfiguration acr JOIN sataxis.AgileStructureRoleTechnicalPermission atp ON atp.AgileStructureRoleConfigurationId=acr.Id JOIN sataxis.TechnicalPermission tp ON tp.Id=atp.TechnicalPermissionId WHERE acr.AgileRoleId=r.Id AND acr.IsDeleted=0 AND tp.IsDeleted=0) AS TechnicalPermissionSummary,
                (SELECT COUNT(1) FROM sataxis.AgileStructureRoleConfiguration acr WHERE acr.AgileRoleId=r.Id) AS AssignmentCount
            FROM sataxis.AgileRole r WHERE r.Id=@id AND r.IsDeleted=0",
            AgileReadModel.CompatibleRoles => @"DECLARE @structureId BIGINT=NULL;
                IF @structureType=N'Tribe' SET @structureId=(SELECT Id FROM sataxis.AgileTribe WHERE Code=@structureCode AND IsDeleted=0 AND Status IN(N'Activo',N'Active',N'Inactivo',N'Inactive'));
                IF @structureType=N'Squad' SET @structureId=(SELECT s.Id FROM sataxis.AgileSquad s
                    JOIN sataxis.AgileTribe t ON t.Id=s.TribeId AND t.IsDeleted=0 AND t.Status IN(N'Activo',N'Active',N'Inactivo',N'Inactive')
                    WHERE s.Code=@structureCode AND s.IsDeleted=0 AND s.Status IN(N'Activo',N'Active',N'Inactivo',N'Inactive'));
                IF @structureType=N'Chapter' SET @structureId=(SELECT Id FROM sataxis.AgileChapter WHERE Code=@structureCode AND IsDeleted=0 AND Status IN(N'Activo',N'Active',N'Inactivo',N'Inactive'));
                IF @structureType=N'Guild' SET @structureId=(SELECT Id FROM sataxis.AgileGuild WHERE Code=@structureCode AND IsDeleted=0 AND Status IN(N'Activo',N'Active',N'Inactivo',N'Inactive'));
                SELECT r.PublicId AS id, r.Code AS value, r.Code AS code, r.Name AS name, CONCAT(r.Name,N' · ',r.Code) AS label
                FROM sataxis.AgileStructureRoleConfiguration acr
                JOIN sataxis.AgileRole r ON r.Id=acr.AgileRoleId AND r.IsDeleted=0 AND r.Status IN (N'Activo',N'Active')
                WHERE acr.StructureType=@structureType AND acr.StructureId=@structureId
                  AND acr.IsDeleted=0 AND acr.Status IN(N'Activo',N'Active')
                ORDER BY r.Name",
            AgileReadModel.StructureRoleConfigurations => @"SELECT acr.PublicId AS id, acr.StructureType,
                CASE acr.StructureType WHEN N'Tribe' THEN t.PublicId WHEN N'Squad' THEN s.PublicId WHEN N'Chapter' THEN c.PublicId WHEN N'Guild' THEN g.PublicId END AS StructureId,
                r.PublicId AS AgileRoleId, r.Code AS AgileRoleCode, r.Name AS AgileRoleName,
                CASE acr.StructureType WHEN N'Tribe' THEN t.Code WHEN N'Squad' THEN s.Code WHEN N'Chapter' THEN c.Code WHEN N'Guild' THEN g.Code ELSE N'' END AS StructureCode,
                CASE acr.StructureType WHEN N'Tribe' THEN t.Name WHEN N'Squad' THEN s.Name WHEN N'Chapter' THEN c.Name WHEN N'Guild' THEN g.Name ELSE N'' END AS StructureName,
                (SELECT STRING_AGG(CONVERT(nvarchar(max),tr.PublicId),N',') FROM sataxis.AgileStructureRoleTechnicalRole atr JOIN sataxis.TechnicalRole tr ON tr.Id=atr.TechnicalRoleId AND tr.IsDeleted=0 WHERE atr.AgileStructureRoleConfigurationId=acr.Id) AS TechnicalRoleIds,
                (SELECT STRING_AGG(CONVERT(nvarchar(max),tp.PublicId),N',') FROM sataxis.AgileStructureRoleTechnicalPermission atp JOIN sataxis.TechnicalPermission tp ON tp.Id=atp.TechnicalPermissionId AND tp.IsDeleted=0 WHERE atp.AgileStructureRoleConfigurationId=acr.Id) AS TechnicalPermissionIds,
                acr.ValidFrom,acr.ValidTo,acr.Status,acr.CreatedAt
            FROM sataxis.AgileStructureRoleConfiguration acr
            JOIN sataxis.AgileRole r ON r.Id=acr.AgileRoleId AND r.IsDeleted=0
            LEFT JOIN sataxis.AgileTribe t ON acr.StructureType=N'Tribe' AND t.Id=acr.StructureId AND t.IsDeleted=0
            LEFT JOIN sataxis.AgileSquad s ON acr.StructureType=N'Squad' AND s.Id=acr.StructureId AND s.IsDeleted=0
            LEFT JOIN sataxis.AgileChapter c ON acr.StructureType=N'Chapter' AND c.Id=acr.StructureId AND c.IsDeleted=0
            LEFT JOIN sataxis.AgileGuild g ON acr.StructureType=N'Guild' AND g.Id=acr.StructureId AND g.IsDeleted=0
            WHERE acr.IsDeleted=0
            ORDER BY r.Name, acr.StructureType, StructureName",
            AgileReadModel.CertificationView => $@"SELECT TOP (200) person.PublicId AS PersonId, a.EmployeeNumber, a.PersonDisplayName,
formal.OrganizationUnitName, formal.PositionName, COALESCE(a.TribeName,membershipTribe.Name,N'') AS TribeName, a.SquadName, a.AgileRoleName, a.Status,
a.DerivedTechnicalPermissionCount, a.ExpectedTechnicalPermissionCount, a.UnexpectedTechnicalPermissionCount, a.SoDConflictCount
FROM sataxis.PersonAgileRoleAssignment a
{AgileEffectiveAssignmentQuery.ContextJoin}
LEFT JOIN sataxis.Person person ON person.Id=a.PersonId AND person.IsDeleted=0
LEFT JOIN sataxis.AgileSquad membershipSquad ON membershipSquad.Id=a.SquadId AND membershipSquad.IsDeleted=0
LEFT JOIN sataxis.AgileTribe membershipTribe ON membershipTribe.Id=membershipSquad.TribeId AND membershipTribe.IsDeleted=0
OUTER APPLY (
    SELECT TOP (1) ou.Name AS OrganizationUnitName, p.Name AS PositionName
    FROM sataxis.PersonOrganizationalAssignment poa
    JOIN sataxis.OrganizationUnitPosition oup ON oup.Id=poa.OrganizationUnitPositionId AND oup.IsDeleted=0
    JOIN sataxis.OrganizationUnit ou ON ou.Id=oup.OrganizationUnitId AND ou.IsDeleted=0
    JOIN sataxis.Position p ON p.Id=oup.PositionId AND p.IsDeleted=0
    WHERE poa.PersonId=a.PersonId AND person.Id IS NOT NULL
      AND {PersonOrganizationalAssignmentQueries.CurrentOperationalSqlPredicate}
    ORDER BY CASE WHEN poa.IsPrimary=1 THEN 0 ELSE 1 END, poa.ValidFrom DESC, poa.Id DESC
) formal
WHERE a.IsDeleted = 0
{AgileEffectiveAssignmentQuery.CurrentPredicate}
ORDER BY TribeName, a.SquadName, a.PersonDisplayName",
            AgileReadModel.LookupTribes => "SELECT Code AS value, Name + N' · ' + Code AS label, PublicId AS id, Code AS code, Name AS name FROM sataxis.AgileTribe WHERE IsDeleted=0 ORDER BY Name",
            AgileReadModel.LookupSquads => "SELECT Code AS value, Name + N' · ' + Code AS label, PublicId AS id, Code AS code, Name AS name, TribeCode AS tribeCode, TribeName AS tribeName FROM sataxis.AgileSquad WHERE IsDeleted=0 ORDER BY TribeName, Name",
            AgileReadModel.LookupChapters => "SELECT Code AS value, Name + N' · ' + Code AS label, PublicId AS id, Code AS code, Name AS name FROM sataxis.AgileChapter WHERE IsDeleted=0 ORDER BY Name",
            AgileReadModel.LookupGuilds => "SELECT Code AS value, Name + N' · ' + Code AS label, PublicId AS id, Code AS code, Name AS name FROM sataxis.AgileGuild WHERE IsDeleted=0 ORDER BY Name",
            AgileReadModel.LookupRoles => "SELECT Code AS value, Name + N' · ' + Code AS label, PublicId AS id, Code AS code, Name AS name, ValidFrom AS validFrom, ValidTo AS validTo FROM sataxis.AgileRole WHERE IsDeleted=0 ORDER BY Name",
            AgileReadModel.Guilds => AgileEffectiveAssignmentQuery.MembershipCte + "SELECT PublicId AS id, Code, Name, CommunityLeadDisplayName, Description, Status, (SELECT COUNT(DISTINCT m.PersonId) FROM EffectiveAgileMembership m WHERE m.GuildId=g.Id) AS Identities FROM sataxis.AgileGuild g WHERE g.IsDeleted = 0 ORDER BY Name",
            AgileReadModel.FindAssignment => @"
DECLARE @squadId BIGINT = (SELECT TOP (1) Id FROM sataxis.AgileSquad WHERE Code=NULLIF(@squadCode,'') AND IsDeleted=0);
DECLARE @chapterId BIGINT = (SELECT TOP (1) Id FROM sataxis.AgileChapter WHERE Code=NULLIF(@chapterCode,'') AND IsDeleted=0);
DECLARE @tribeId BIGINT = (SELECT TOP (1) Id FROM sataxis.AgileTribe WHERE Code=NULLIF(@tribeCode,'') AND IsDeleted=0);
DECLARE @agileRoleId BIGINT = (SELECT TOP (1) Id FROM sataxis.AgileRole WHERE Code=NULLIF(@agileRoleCode,'') AND IsDeleted=0);
SELECT TOP (1) Id AS internalId, PublicId AS id, EmployeeNumber, TribeCode, SquadCode, ChapterCode, AgileRoleCode, Status
FROM sataxis.PersonAgileRoleAssignment
WHERE EmployeeNumber=@employeeNumber
  AND ISNULL(TribeId,0)=ISNULL(@tribeId,0)
  AND ISNULL(SquadId,0)=ISNULL(@squadId,0)
  AND ISNULL(ChapterId,0)=ISNULL(@chapterId,0)
  AND ISNULL(AgileRoleId,0)=ISNULL(@agileRoleId,0)
  AND IsDeleted=0
ORDER BY Id DESC;
",
            AgileReadModel.CertificationTribes => "SELECT TOP (120) PublicId AS id, Code AS code, Name AS name, Status AS status FROM sataxis.AgileTribe WHERE IsDeleted=0 ORDER BY Name",
            AgileReadModel.CertificationSquads => "SELECT TOP (180) PublicId AS id, Code AS code, Name AS name, TribeCode AS tribeCode, TribeName AS tribeName, Status AS status FROM sataxis.AgileSquad WHERE IsDeleted=0 ORDER BY TribeName, Name",
            AgileReadModel.PersonIdsByScope => $@"SELECT DISTINCT a.PersonId
FROM sataxis.PersonAgileRoleAssignment a
{AgileEffectiveAssignmentQuery.ContextJoin}
LEFT JOIN sataxis.AgileSquad membershipSquad ON membershipSquad.Id=a.SquadId AND membershipSquad.IsDeleted=0
LEFT JOIN sataxis.AgileTribe membershipTribe ON membershipTribe.Id=membershipSquad.TribeId AND membershipTribe.IsDeleted=0
WHERE a.IsDeleted=0 AND a.PersonId IS NOT NULL
  AND (@tribeCode=N'' OR a.TribeCode=@tribeCode OR membershipTribe.Code=@tribeCode)
  AND (@squadCode=N'' OR a.SquadCode=@squadCode)
  AND (@chapterCode=N'' OR a.ChapterCode=@chapterCode)
  AND (@guildCode=N'' OR a.GuildCode=@guildCode)
{AgileEffectiveAssignmentQuery.CurrentPredicate}",
            AgileReadModel.PersonIdsByAgileRole => $@"SELECT DISTINCT a.PersonId
FROM sataxis.PersonAgileRoleAssignment a
{AgileEffectiveAssignmentQuery.ContextJoin}
WHERE a.IsDeleted=0 AND a.PersonId IS NOT NULL AND a.AgileRoleId=@agileRoleId
{AgileEffectiveAssignmentQuery.CurrentPredicate}",
            AgileReadModel.TechnicalAccessByPerson => AgileEffectiveAssignmentQuery.MembershipCte + @"SELECT m.PersonId, atr.TechnicalRoleId, CAST(NULL AS bigint) TechnicalPermissionId
FROM EffectiveAgileMembership m
JOIN sataxis.AgileStructureRoleTechnicalRole atr ON atr.AgileStructureRoleConfigurationId=m.ConfigurationId
UNION
SELECT m.PersonId, CAST(NULL AS bigint) TechnicalRoleId, atp.TechnicalPermissionId
FROM EffectiveAgileMembership m
JOIN sataxis.AgileStructureRoleTechnicalPermission atp ON atp.AgileStructureRoleConfigurationId=m.ConfigurationId",
            _ => throw new ArgumentOutOfRangeException(nameof(model), model, "Read model Agile no soportado.")
        };
        var mutableParameters = parameters is null
            ? new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, object?>(parameters, StringComparer.OrdinalIgnoreCase);
        var effectiveAt = DateTimeOffset.UtcNow;
        mutableParameters["@effectiveAt"] = effectiveAt;
        var rows = await AgileRawSqlStore.QueryAsync(_db, sql, cancellationToken, mutableParameters);
        return rows.Cast<IReadOnlyDictionary<string, object?>>().ToList();
    }

    public async Task<IReadOnlyList<IReadOnlyDictionary<string, object?>>> GetPersonAgileRoleAssignmentsAsync(
        long? personId,
        string? tribe,
        int pageSize,
        CancellationToken cancellationToken = default
    )
    {
        await EnsureSchemaAsync(cancellationToken);
        pageSize = Math.Clamp(pageSize, 1, 500);
        var where = personId.HasValue ? "1 = 1" : "a.IsDeleted = 0";
        var parameters = new Dictionary<string, object?> { ["@take"] = pageSize };
        if (personId.HasValue)
        {
            where += " AND a.PersonId = @personId";
            parameters["@personId"] = personId.Value;
        }
        if (!string.IsNullOrWhiteSpace(tribe))
        {
            where += " AND (a.TribeCode = @tribe OR membershipTribe.Code = @tribe)";
            parameters["@tribe"] = tribe.Trim();
        }
        var sql = "SELECT TOP (@take) a.PublicId AS id, person.PublicId AS PersonId, a.EmployeeNumber, a.PersonDisplayName, formal.OrganizationUnitName, formal.PositionName, " +
                  "COALESCE(assignmentTribe.PublicId,membershipTribe.PublicId) AS TribeId, COALESCE(a.TribeCode,membershipTribe.Code,N'') AS TribeCode, COALESCE(a.TribeName,membershipTribe.Name,N'') AS TribeName, membershipSquad.PublicId AS SquadId, a.SquadCode, a.SquadName, chapter.PublicId AS ChapterId, a.ChapterCode, a.ChapterName, guild.PublicId AS GuildId, a.GuildCode, a.GuildName, " +
                  "agileRole.PublicId AS AgileRoleId, a.AgileRoleCode, a.AgileRoleName, a.StructureType, a.StartDate, a.EndDate, a.Status, " +
                  "a.DerivedTechnicalPermissionCount, a.ExpectedTechnicalPermissionCount, a.UnexpectedTechnicalPermissionCount, a.SoDConflictCount " +
                  @"FROM sataxis.PersonAgileRoleAssignment a
                  LEFT JOIN sataxis.Person person ON person.Id=a.PersonId AND person.IsDeleted=0
                  LEFT JOIN sataxis.AgileSquad membershipSquad ON membershipSquad.Id=a.SquadId
                  LEFT JOIN sataxis.AgileTribe membershipTribe ON membershipTribe.Id=membershipSquad.TribeId
                  LEFT JOIN sataxis.AgileTribe assignmentTribe ON assignmentTribe.Id=a.TribeId
                  LEFT JOIN sataxis.AgileChapter chapter ON chapter.Id=a.ChapterId
                  LEFT JOIN sataxis.AgileGuild guild ON guild.Id=a.GuildId
                  LEFT JOIN sataxis.AgileRole agileRole ON agileRole.Id=a.AgileRoleId
                  OUTER APPLY (
                      SELECT TOP (1) ou.Name AS OrganizationUnitName, p.Name AS PositionName
                      FROM sataxis.PersonOrganizationalAssignment poa
                      JOIN sataxis.OrganizationUnitPosition oup ON oup.Id=poa.OrganizationUnitPositionId AND oup.IsDeleted=0
                      JOIN sataxis.OrganizationUnit ou ON ou.Id=oup.OrganizationUnitId AND ou.IsDeleted=0
                      JOIN sataxis.Position p ON p.Id=oup.PositionId AND p.IsDeleted=0
                      WHERE poa.PersonId=a.PersonId AND person.Id IS NOT NULL AND " + PersonOrganizationalAssignmentQueries.CurrentOperationalSqlPredicate + @"
                      ORDER BY CASE WHEN poa.IsPrimary=1 THEN 0 ELSE 1 END, poa.ValidFrom DESC, poa.Id DESC
                  ) formal WHERE " + where + " ORDER BY TribeName, a.SquadName, a.PersonDisplayName";
        var rows = await AgileRawSqlStore.QueryAsync(_db, sql, cancellationToken, parameters);
        return rows.Cast<IReadOnlyDictionary<string, object?>>().ToList();
    }

    public async Task ExecuteAsync(
        AgileCommand command,
        IReadOnlyDictionary<string, object?> parameters,
        CancellationToken cancellationToken = default
    )
    {
        await EnsureSchemaAsync(cancellationToken);
        // En Tribe y Squad, una fecha inicial nula deja la vigencia sin programar;
        // la cadena vacía conserva el inicio inmediato de las altas habituales.
        var sql = command switch
        {
            AgileCommand.UpsertTribe => @"
IF EXISTS (SELECT 1 FROM sataxis.AgileTribe WHERE Code=@code AND IsDeleted=1) THROW 51030, 'No se puede reutilizar el código de una Tribe eliminada.', 1;
IF EXISTS (SELECT 1 FROM sataxis.AgileTribe WHERE Code=@code AND IsDeleted=0)
UPDATE sataxis.AgileTribe SET Name=@name, Description=@description, TribeOwnerDisplayName=@owner, SponsorOrganizationUnitName=@sponsor, Status=@status, StartDate=CASE WHEN @startDate IS NULL THEN NULL ELSE COALESCE(TRY_CONVERT(datetimeoffset, NULLIF(@startDate,'')), StartDate, SYSDATETIMEOFFSET()) END, EndDate=TRY_CONVERT(datetimeoffset, NULLIF(@endDate,'')), UpdatedAt=SYSDATETIMEOFFSET() WHERE Code=@code AND IsDeleted=0;
ELSE
INSERT INTO sataxis.AgileTribe(PublicId, Code, Name, Description, TribeOwnerDisplayName, SponsorOrganizationUnitName, Status, StartDate, EndDate) VALUES(COALESCE(TRY_CONVERT(uniqueidentifier,@publicId),NEWID()), @code, @name, @description, @owner, @sponsor, @status, CASE WHEN @startDate IS NULL THEN NULL ELSE COALESCE(TRY_CONVERT(datetimeoffset, NULLIF(@startDate,'')), SYSDATETIMEOFFSET()) END, TRY_CONVERT(datetimeoffset, NULLIF(@endDate,'')));
",
            AgileCommand.UpsertSquad => @"
DECLARE @tribeId BIGINT = (SELECT TOP (1) Id FROM sataxis.AgileTribe WHERE Code=@tribeCode AND IsDeleted=0 AND Status IN(N'Activo',N'Active'));
IF @tribeId IS NULL THROW 51001, 'La Tribe seleccionada no existe, está inactiva o fue eliminada.', 1;
DECLARE @tribeName NVARCHAR(180) = (SELECT Name FROM sataxis.AgileTribe WHERE Id=@tribeId);
IF EXISTS (SELECT 1 FROM sataxis.AgileSquad WHERE Code=@code AND IsDeleted=1) THROW 51031, 'No se puede reutilizar el código de un Squad eliminado.', 1;
IF EXISTS (SELECT 1 FROM sataxis.AgileSquad WHERE Code=@code AND IsDeleted=0)
UPDATE sataxis.AgileSquad SET Name=@name, TribeId=@tribeId, TribeCode=@tribeCode, TribeName=@tribeName, ProductOwnerDisplayName=@productOwner, TechnicalLeadDisplayName=@technicalLead, FunctionalOwnerDisplayName=@functionalOwner, Objective=@objective, Status=@status, StartDate=CASE WHEN @startDate IS NULL THEN NULL ELSE COALESCE(TRY_CONVERT(datetimeoffset, NULLIF(@startDate,'')), StartDate, SYSDATETIMEOFFSET()) END, EndDate=TRY_CONVERT(datetimeoffset, NULLIF(@endDate,'')), UpdatedAt=SYSDATETIMEOFFSET() WHERE Code=@code AND IsDeleted=0;
ELSE
INSERT INTO sataxis.AgileSquad(PublicId, Code, Name, TribeId, TribeCode, TribeName, ProductOwnerDisplayName, TechnicalLeadDisplayName, FunctionalOwnerDisplayName, Objective, Status, StartDate, EndDate) VALUES(COALESCE(TRY_CONVERT(uniqueidentifier,@publicId),NEWID()), @code, @name, @tribeId, @tribeCode, @tribeName, @productOwner, @technicalLead, @functionalOwner, @objective, @status, CASE WHEN @startDate IS NULL THEN NULL ELSE COALESCE(TRY_CONVERT(datetimeoffset, NULLIF(@startDate,'')), SYSDATETIMEOFFSET()) END, TRY_CONVERT(datetimeoffset, NULLIF(@endDate,'')));
",
            AgileCommand.UpsertChapter => @"
IF EXISTS (SELECT 1 FROM sataxis.AgileChapter WHERE Code=@code AND IsDeleted=1) THROW 51032, 'No se puede reutilizar el código de un Chapter eliminado.', 1;
IF EXISTS (SELECT 1 FROM sataxis.AgileChapter WHERE Code=@code AND IsDeleted=0)
UPDATE sataxis.AgileChapter SET Name=@name, ChapterLeadDisplayName=@lead, Description=@description, Status=@status, UpdatedAt=SYSDATETIMEOFFSET() WHERE Code=@code AND IsDeleted=0;
ELSE
INSERT INTO sataxis.AgileChapter(PublicId, Code, Name, ChapterLeadDisplayName, Description, Status) VALUES(COALESCE(TRY_CONVERT(uniqueidentifier,@publicId),NEWID()), @code, @name, @lead, @description, @status);
",
            AgileCommand.UpsertGuild => @"
IF EXISTS (SELECT 1 FROM sataxis.AgileGuild WHERE Code=@code AND IsDeleted=1) THROW 51033, 'No se puede reutilizar el código de un Guild eliminado.', 1;
IF EXISTS (SELECT 1 FROM sataxis.AgileGuild WHERE Code=@code AND IsDeleted=0)
UPDATE sataxis.AgileGuild SET Name=@name, CommunityLeadDisplayName=@lead, Description=@description, Status=@status, UpdatedAt=SYSDATETIMEOFFSET() WHERE Code=@code AND IsDeleted=0;
ELSE
INSERT INTO sataxis.AgileGuild(PublicId, Code, Name, CommunityLeadDisplayName, Description, Status) VALUES(COALESCE(TRY_CONVERT(uniqueidentifier,@publicId),NEWID()), @code, @name, @lead, @description, @status);
",
            AgileCommand.UpsertRole => @"
IF EXISTS (SELECT 1 FROM sataxis.AgileRole WHERE Code=@code AND IsDeleted=1) THROW 51034, 'No se puede reutilizar el código de un Rol Agile eliminado.', 1;
IF EXISTS (SELECT 1 FROM sataxis.AgileRole WHERE Code=@code AND IsDeleted=0)
UPDATE sataxis.AgileRole SET Name=@name, Description=@description, Status=@status, ValidFrom=TRY_CONVERT(datetimeoffset, NULLIF(@validFrom,'')), ValidTo=TRY_CONVERT(datetimeoffset, NULLIF(@validTo,'')), UpdatedAt=SYSDATETIMEOFFSET() WHERE Code=@code AND IsDeleted=0;
ELSE
INSERT INTO sataxis.AgileRole(PublicId, Code, Name, Description, Status, ValidFrom, ValidTo) VALUES(COALESCE(TRY_CONVERT(uniqueidentifier,@publicId),NEWID()), @code, @name, @description, @status, TRY_CONVERT(datetimeoffset, NULLIF(@validFrom,'')), TRY_CONVERT(datetimeoffset, NULLIF(@validTo,'')));

",
            AgileCommand.UpsertStructureRoleConfiguration => @"
DECLARE @agileRoleId BIGINT=(SELECT TOP(1) Id FROM sataxis.AgileRole WHERE Code=@agileRoleCode AND IsDeleted=0 AND Status IN(N'Activo',N'Active'));
IF @agileRoleId IS NULL THROW 51020, 'Seleccione un Rol Agile válido.', 1;
DECLARE @normalizedStructureType NVARCHAR(20)=NULLIF(LTRIM(RTRIM(CONVERT(NVARCHAR(20), @structureType))),N'');
IF @normalizedStructureType NOT IN (N'Tribe',N'Squad',N'Chapter',N'Guild') THROW 51021, 'Tipo de estructura Agile inválido.', 1;
DECLARE @structureId BIGINT=NULL;
IF @normalizedStructureType=N'Tribe' SET @structureId=(SELECT TOP(1) Id FROM sataxis.AgileTribe WHERE Code=@structureCode AND IsDeleted=0 AND Status IN(N'Activo',N'Active'));
IF @normalizedStructureType=N'Squad' SET @structureId=(SELECT TOP(1) Id FROM sataxis.AgileSquad WHERE Code=@structureCode AND IsDeleted=0 AND Status IN(N'Activo',N'Active'));
IF @normalizedStructureType=N'Chapter' SET @structureId=(SELECT TOP(1) Id FROM sataxis.AgileChapter WHERE Code=@structureCode AND IsDeleted=0 AND Status IN(N'Activo',N'Active'));
IF @normalizedStructureType=N'Guild' SET @structureId=(SELECT TOP(1) Id FROM sataxis.AgileGuild WHERE Code=@structureCode AND IsDeleted=0 AND Status IN(N'Activo',N'Active'));
IF ISNULL(@structureId,0)=0 THROW 51022, 'Seleccione una estructura Agile válida.', 1;
DECLARE @agileStructureRoleConfigurationId BIGINT=(SELECT TOP(1) Id FROM sataxis.AgileStructureRoleConfiguration WHERE StructureType=@normalizedStructureType AND StructureId=@structureId AND AgileRoleId=@agileRoleId AND IsDeleted=0 ORDER BY Id DESC);
IF @agileStructureRoleConfigurationId IS NULL
BEGIN
 INSERT INTO sataxis.AgileStructureRoleConfiguration(PublicId,StructureType,TribeId,SquadId,ChapterId,GuildId,AgileRoleId)
 VALUES(COALESCE(TRY_CONVERT(uniqueidentifier,@publicId),NEWID()),@normalizedStructureType,
        CASE WHEN @normalizedStructureType=N'Tribe' THEN @structureId END,
        CASE WHEN @normalizedStructureType=N'Squad' THEN @structureId END,
        CASE WHEN @normalizedStructureType=N'Chapter' THEN @structureId END,
        CASE WHEN @normalizedStructureType=N'Guild' THEN @structureId END,
        @agileRoleId);
 SET @agileStructureRoleConfigurationId=CONVERT(bigint,SCOPE_IDENTITY());
END
ELSE
 UPDATE sataxis.AgileStructureRoleConfiguration SET Status=N'Activo',UpdatedAt=SYSDATETIMEOFFSET() WHERE Id=@agileStructureRoleConfigurationId AND IsDeleted=0;
DELETE FROM sataxis.AgileStructureRoleTechnicalRole WHERE AgileStructureRoleConfigurationId=@agileStructureRoleConfigurationId;
INSERT INTO sataxis.AgileStructureRoleTechnicalRole(AgileStructureRoleConfigurationId,TechnicalRoleId)
SELECT @agileStructureRoleConfigurationId,TRY_CONVERT(bigint,LTRIM(RTRIM(value))) FROM STRING_SPLIT(COALESCE(@technicalRoleIds,N''),N',')
WHERE TRY_CONVERT(bigint,LTRIM(RTRIM(value))) IS NOT NULL AND EXISTS(SELECT 1 FROM sataxis.TechnicalRole r WHERE r.Id=TRY_CONVERT(bigint,LTRIM(RTRIM(value))) AND r.IsDeleted=0);
DELETE FROM sataxis.AgileStructureRoleTechnicalPermission WHERE AgileStructureRoleConfigurationId=@agileStructureRoleConfigurationId;
INSERT INTO sataxis.AgileStructureRoleTechnicalPermission(AgileStructureRoleConfigurationId,TechnicalPermissionId)
SELECT @agileStructureRoleConfigurationId,TRY_CONVERT(bigint,LTRIM(RTRIM(value))) FROM STRING_SPLIT(COALESCE(@technicalPermissionIds,N''),N',')
WHERE TRY_CONVERT(bigint,LTRIM(RTRIM(value))) IS NOT NULL AND EXISTS(SELECT 1 FROM sataxis.TechnicalPermission p WHERE p.Id=TRY_CONVERT(bigint,LTRIM(RTRIM(value))) AND p.IsDeleted=0);
",
            AgileCommand.DeleteStructureRoleConfiguration => @"
UPDATE sataxis.AgileStructureRoleConfiguration SET IsDeleted=1,DeletedAt=SYSDATETIMEOFFSET(),Status=N'Retirado',UpdatedAt=SYSDATETIMEOFFSET() WHERE Id=@id;
",
            AgileCommand.UpsertAssignment => @"
DECLARE @normalizedStructureType NVARCHAR(20)=NULLIF(LTRIM(RTRIM(CONVERT(NVARCHAR(20), @structureType))),N'');
IF @normalizedStructureType NOT IN (N'Tribe',N'Squad',N'Chapter',N'Guild') THROW 51023, 'Seleccione un tipo de estructura Agile válido.', 1;
DECLARE @squadId BIGINT=NULL, @chapterId BIGINT=NULL, @guildId BIGINT=NULL, @tribeId BIGINT=NULL, @structureId BIGINT=NULL;
IF @normalizedStructureType=N'Tribe' BEGIN SET @tribeId=(SELECT TOP(1) Id FROM sataxis.AgileTribe WHERE Code=@structureCode AND IsDeleted=0 AND Status IN(N'Activo',N'Active')); SET @structureId=@tribeId; END;
IF @normalizedStructureType=N'Squad' BEGIN SET @squadId=(SELECT TOP(1) Id FROM sataxis.AgileSquad WHERE Code=@structureCode AND IsDeleted=0 AND Status IN(N'Activo',N'Active')); SET @structureId=@squadId; END;
IF @normalizedStructureType=N'Chapter' BEGIN SET @chapterId=(SELECT TOP(1) Id FROM sataxis.AgileChapter WHERE Code=@structureCode AND IsDeleted=0 AND Status IN(N'Activo',N'Active')); SET @structureId=@chapterId; END;
IF @normalizedStructureType=N'Guild' BEGIN SET @guildId=(SELECT TOP(1) Id FROM sataxis.AgileGuild WHERE Code=@structureCode AND IsDeleted=0 AND Status IN(N'Activo',N'Active')); SET @structureId=@guildId; END;
IF ISNULL(@structureId,0)=0 THROW 51024, 'La estructura seleccionada no existe o está inactiva.', 1;
DECLARE @agileRoleId BIGINT=(SELECT TOP(1) Id FROM sataxis.AgileRole WHERE Code=@agileRoleCode AND IsDeleted=0 AND Status IN(N'Activo',N'Active'));
IF @agileRoleId IS NULL THROW 51025, 'Seleccione un Rol Agile válido.', 1;
IF NOT EXISTS(SELECT 1 FROM sataxis.AgileStructureRoleConfiguration WHERE AgileRoleId=@agileRoleId AND StructureType=@normalizedStructureType AND StructureId=@structureId AND IsDeleted=0 AND Status=N'Activo' AND (ValidFrom IS NULL OR ValidFrom<=@effectiveAt) AND (ValidTo IS NULL OR ValidTo>@effectiveAt))
 THROW 51026, 'El Rol Agile no está habilitado para la estructura seleccionada.', 1;
DECLARE @personId BIGINT=(SELECT TOP(1) Id FROM sataxis.Person WHERE EmployeeNumber=@employeeNumber AND IsDeleted=0);
IF @personId IS NULL THROW 51004, 'No existe una identidad activa con el legajo indicado.', 1;
DECLARE @tribeCodeResolved NVARCHAR(64)=(SELECT Code FROM sataxis.AgileTribe WHERE Id=@tribeId), @tribeName NVARCHAR(180)=(SELECT Name FROM sataxis.AgileTribe WHERE Id=@tribeId);
DECLARE @squadCodeResolved NVARCHAR(64)=(SELECT Code FROM sataxis.AgileSquad WHERE Id=@squadId), @squadName NVARCHAR(180)=(SELECT Name FROM sataxis.AgileSquad WHERE Id=@squadId);
DECLARE @chapterCodeResolved NVARCHAR(64)=(SELECT Code FROM sataxis.AgileChapter WHERE Id=@chapterId), @chapterName NVARCHAR(180)=(SELECT Name FROM sataxis.AgileChapter WHERE Id=@chapterId);
DECLARE @guildCodeResolved NVARCHAR(64)=(SELECT Code FROM sataxis.AgileGuild WHERE Id=@guildId), @guildName NVARCHAR(180)=(SELECT Name FROM sataxis.AgileGuild WHERE Id=@guildId);
DECLARE @agileRoleName NVARCHAR(180)=(SELECT Name FROM sataxis.AgileRole WHERE Id=@agileRoleId);
DECLARE @assignmentId BIGINT=(SELECT TOP(1) Id FROM sataxis.PersonAgileRoleAssignment WHERE PersonId=@personId AND AgileRoleId=@agileRoleId AND StructureType=@normalizedStructureType AND ISNULL(TribeId,0)=ISNULL(@tribeId,0) AND ISNULL(SquadId,0)=ISNULL(@squadId,0) AND ISNULL(ChapterId,0)=ISNULL(@chapterId,0) AND ISNULL(GuildId,0)=ISNULL(@guildId,0) AND IsDeleted=0 AND Status NOT IN(N'Removido',N'Removed',N'Cancelado',N'Cancelled') AND ((@publicId IS NOT NULL AND PublicId=TRY_CONVERT(uniqueidentifier,@publicId)) OR (@publicId IS NULL AND ISNULL(StartDate,'00010101')=ISNULL(TRY_CONVERT(datetimeoffset,NULLIF(@startDate,'')),'00010101') AND ISNULL(EndDate,'99991231')=ISNULL(TRY_CONVERT(datetimeoffset,NULLIF(@endDate,'')),'99991231'))) ORDER BY Id DESC);
IF @assignmentId IS NOT NULL
BEGIN
 UPDATE sataxis.PersonAgileRoleAssignment SET PersonDisplayName=@personDisplayName,AgileRoleCode=@agileRoleCode,AgileRoleName=@agileRoleName,StartDate=TRY_CONVERT(datetimeoffset,NULLIF(@startDate,'')),EndDate=TRY_CONVERT(datetimeoffset,NULLIF(@endDate,'')),Status=@status,UpdatedAt=SYSDATETIMEOFFSET() WHERE Id=@assignmentId;
END
ELSE
BEGIN
 INSERT INTO sataxis.PersonAgileRoleAssignment(PublicId,PersonId,EmployeeNumber,PersonDisplayName,TribeId,TribeCode,TribeName,SquadId,SquadCode,SquadName,ChapterId,ChapterCode,ChapterName,GuildId,GuildCode,GuildName,AgileRoleId,AgileRoleCode,AgileRoleName,StartDate,EndDate,Status,StructureType) VALUES(COALESCE(TRY_CONVERT(uniqueidentifier,@publicId),NEWID()),@personId,@employeeNumber,@personDisplayName,@tribeId,@tribeCodeResolved,@tribeName,@squadId,@squadCodeResolved,@squadName,@chapterId,@chapterCodeResolved,@chapterName,@guildId,@guildCodeResolved,@guildName,@agileRoleId,@agileRoleCode,@agileRoleName,TRY_CONVERT(datetimeoffset,NULLIF(@startDate,'')),TRY_CONVERT(datetimeoffset,NULLIF(@endDate,'')),@status,@normalizedStructureType);
END
",
            AgileCommand.RetireTestData => @"
UPDATE sataxis.PersonAgileRoleAssignment SET Status=N'Inactivo', UpdatedAt=SYSDATETIMEOFFSET() WHERE EmployeeNumber LIKE @prefix + N'%' AND IsDeleted=0;
UPDATE sataxis.AgileRole SET Status=N'Inactivo', UpdatedAt=SYSDATETIMEOFFSET() WHERE Code LIKE @prefix + N'%' AND IsDeleted=0;
UPDATE sataxis.AgileSquad SET Status=N'Inactivo', UpdatedAt=SYSDATETIMEOFFSET() WHERE Code LIKE @prefix + N'%' AND IsDeleted=0;
UPDATE sataxis.AgileTribe SET Status=N'Inactivo', UpdatedAt=SYSDATETIMEOFFSET() WHERE Code LIKE @prefix + N'%' AND IsDeleted=0;
UPDATE sataxis.AgileChapter SET Status=N'Inactivo', UpdatedAt=SYSDATETIMEOFFSET() WHERE Code LIKE @prefix + N'%' AND IsDeleted=0;
UPDATE sataxis.AgileGuild SET Status=N'Inactivo', UpdatedAt=SYSDATETIMEOFFSET() WHERE Code LIKE @prefix + N'%' AND IsDeleted=0;
",
            AgileCommand.PurgeTestData => @"
SET NOCOUNT ON;
SET XACT_ABORT ON;

DECLARE @demoPeople TABLE(Id BIGINT PRIMARY KEY);
DECLARE @demoOrganizationUnits TABLE(Id BIGINT PRIMARY KEY);
DECLARE @demoSystems TABLE(Id BIGINT PRIMARY KEY);
DECLARE @demoApplications TABLE(Id BIGINT PRIMARY KEY);
DECLARE @demoRoles TABLE(Id BIGINT PRIMARY KEY);
DECLARE @demoPermissions TABLE(Id BIGINT PRIMARY KEY);
DECLARE @demoTribes TABLE(Id BIGINT PRIMARY KEY);
DECLARE @demoSquads TABLE(Id BIGINT PRIMARY KEY);
DECLARE @demoChapters TABLE(Id BIGINT PRIMARY KEY);
DECLARE @demoGuilds TABLE(Id BIGINT PRIMARY KEY);
DECLARE @demoAgileRoles TABLE(Id BIGINT PRIMARY KEY);
DECLARE @demoAgileStructureRoleConfigurations TABLE(Id BIGINT PRIMARY KEY);

INSERT INTO @demoPeople SELECT Id FROM sataxis.Person WHERE EmployeeNumber LIKE @prefix + N'%';
INSERT INTO @demoOrganizationUnits SELECT Id FROM sataxis.OrganizationUnit WHERE Code LIKE @prefix + N'%';
INSERT INTO @demoSystems SELECT Id FROM sataxis.TechnicalPlatform WHERE Code LIKE @prefix + N'%';
INSERT INTO @demoApplications SELECT Id FROM sataxis.BusinessApplication WHERE Code LIKE @prefix + N'%';
INSERT INTO @demoRoles SELECT Id FROM sataxis.TechnicalRole WHERE Code LIKE @prefix + N'%';
INSERT INTO @demoPermissions SELECT Id FROM sataxis.TechnicalPermission WHERE Code LIKE @prefix + N'%';
INSERT INTO @demoTribes SELECT Id FROM sataxis.AgileTribe WHERE Code LIKE @prefix + N'%';
INSERT INTO @demoSquads SELECT Id FROM sataxis.AgileSquad WHERE Code LIKE @prefix + N'%';
INSERT INTO @demoChapters SELECT Id FROM sataxis.AgileChapter WHERE Code LIKE @prefix + N'%';
INSERT INTO @demoGuilds SELECT Id FROM sataxis.AgileGuild WHERE Code LIKE @prefix + N'%';
INSERT INTO @demoAgileRoles SELECT Id FROM sataxis.AgileRole WHERE Code LIKE @prefix + N'%';
INSERT INTO @demoAgileStructureRoleConfigurations
SELECT Id FROM sataxis.AgileStructureRoleConfiguration
WHERE AgileRoleId IN (SELECT Id FROM @demoAgileRoles)
   OR (StructureType=N'Tribe' AND StructureId IN (SELECT Id FROM @demoTribes))
   OR (StructureType=N'Squad' AND StructureId IN (SELECT Id FROM @demoSquads))
   OR (StructureType=N'Chapter' AND StructureId IN (SELECT Id FROM @demoChapters))
   OR (StructureType=N'Guild' AND StructureId IN (SELECT Id FROM @demoGuilds));

IF OBJECT_ID(N'sataxis.AgileStructureRoleTechnicalRole', N'U') IS NOT NULL
    DELETE FROM sataxis.AgileStructureRoleTechnicalRole
    WHERE AgileStructureRoleConfigurationId IN (SELECT Id FROM @demoAgileStructureRoleConfigurations)
       OR TechnicalRoleId IN (SELECT Id FROM @demoRoles);

IF OBJECT_ID(N'sataxis.AgileStructureRoleTechnicalPermission', N'U') IS NOT NULL
    DELETE FROM sataxis.AgileStructureRoleTechnicalPermission
    WHERE AgileStructureRoleConfigurationId IN (SELECT Id FROM @demoAgileStructureRoleConfigurations)
       OR TechnicalPermissionId IN (SELECT Id FROM @demoPermissions);

IF OBJECT_ID(N'sataxis.AgileStructureRoleConfiguration', N'U') IS NOT NULL
    DELETE FROM sataxis.AgileStructureRoleConfiguration
    WHERE Id IN (SELECT Id FROM @demoAgileStructureRoleConfigurations);

IF OBJECT_ID(N'sataxis.PersonAgileRoleAssignment', N'U') IS NOT NULL
    DELETE FROM sataxis.PersonAgileRoleAssignment
    WHERE EmployeeNumber LIKE @prefix + N'%'
       OR PersonId IN (SELECT Id FROM @demoPeople)
       OR AgileRoleId IN (SELECT Id FROM @demoAgileRoles)
       OR TribeId IN (SELECT Id FROM @demoTribes)
       OR SquadId IN (SELECT Id FROM @demoSquads)
       OR ChapterId IN (SELECT Id FROM @demoChapters)
       OR GuildId IN (SELECT Id FROM @demoGuilds);

UPDATE sataxis.AgileTribe
SET TribeOwnerPersonId=NULL, UpdatedAt=SYSDATETIMEOFFSET()
WHERE TribeOwnerPersonId IN (SELECT Id FROM @demoPeople);
UPDATE sataxis.AgileTribe
SET SponsorOrganizationUnitId=NULL, UpdatedAt=SYSDATETIMEOFFSET()
WHERE SponsorOrganizationUnitId IN (SELECT Id FROM @demoOrganizationUnits);
UPDATE sataxis.AgileSquad
SET ProductOwnerPersonId=CASE WHEN ProductOwnerPersonId IN (SELECT Id FROM @demoPeople) THEN NULL ELSE ProductOwnerPersonId END,
    TechnicalLeadPersonId=CASE WHEN TechnicalLeadPersonId IN (SELECT Id FROM @demoPeople) THEN NULL ELSE TechnicalLeadPersonId END,
    FunctionalOwnerPersonId=CASE WHEN FunctionalOwnerPersonId IN (SELECT Id FROM @demoPeople) THEN NULL ELSE FunctionalOwnerPersonId END,
    UpdatedAt=SYSDATETIMEOFFSET()
WHERE ProductOwnerPersonId IN (SELECT Id FROM @demoPeople)
   OR TechnicalLeadPersonId IN (SELECT Id FROM @demoPeople)
   OR FunctionalOwnerPersonId IN (SELECT Id FROM @demoPeople);
UPDATE sataxis.AgileChapter SET ChapterLeadPersonId=NULL, UpdatedAt=SYSDATETIMEOFFSET() WHERE ChapterLeadPersonId IN (SELECT Id FROM @demoPeople);
UPDATE sataxis.AgileGuild SET CommunityLeadPersonId=NULL, UpdatedAt=SYSDATETIMEOFFSET() WHERE CommunityLeadPersonId IN (SELECT Id FROM @demoPeople);

DELETE FROM sataxis.AgileSquad WHERE Id IN (SELECT Id FROM @demoSquads);
DELETE FROM sataxis.AgileChapter WHERE Id IN (SELECT Id FROM @demoChapters);
DELETE FROM sataxis.AgileGuild WHERE Id IN (SELECT Id FROM @demoGuilds);
DELETE FROM sataxis.AgileTribe WHERE Id IN (SELECT Id FROM @demoTribes);
DELETE FROM sataxis.AgileRole WHERE Id IN (SELECT Id FROM @demoAgileRoles);
",
            _ => throw new ArgumentOutOfRangeException(nameof(command), command, "Comando Agile no soportado.")
        };
        var effectiveParameters = new Dictionary<string, object?>(parameters, StringComparer.OrdinalIgnoreCase);
        var effectiveAt = DateTimeOffset.UtcNow;
        effectiveParameters["@effectiveAt"] = effectiveAt;
        effectiveParameters.TryAdd("@publicId", null);
        // Las autoridades necesitan identidad explícita: un nombre visible no identifica a una Persona.
        sql += command switch
        {
            AgileCommand.UpsertTribe => "\nUPDATE sataxis.AgileTribe SET TribeOwnerPersonId=@ownerPersonId WHERE Code=@code AND IsDeleted=0;",
            AgileCommand.UpsertSquad => "\nUPDATE sataxis.AgileSquad SET ProductOwnerPersonId=@productOwnerPersonId,TechnicalLeadPersonId=@technicalLeadPersonId,FunctionalOwnerPersonId=@functionalOwnerPersonId WHERE Code=@code AND IsDeleted=0;",
            AgileCommand.UpsertChapter => "\nUPDATE sataxis.AgileChapter SET ChapterLeadPersonId=@ownerPersonId WHERE Code=@code AND IsDeleted=0;",
            AgileCommand.UpsertGuild => "\nUPDATE sataxis.AgileGuild SET CommunityLeadPersonId=@ownerPersonId WHERE Code=@code AND IsDeleted=0;",
            _ => string.Empty
        };
        var personParameters = command switch
        {
            AgileCommand.UpsertTribe or AgileCommand.UpsertChapter or AgileCommand.UpsertGuild => new[] { "@ownerPersonId" },
            AgileCommand.UpsertSquad => new[] { "@productOwnerPersonId", "@technicalLeadPersonId", "@functionalOwnerPersonId" },
            _ => Array.Empty<string>()
        };
        if (personParameters.Any(key => !effectiveParameters.ContainsKey(key)))
            throw new InvalidOperationException("La carga de autoridades Agile debe informar los identificadores de las Identidades, no sólo sus nombres.");
        await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await PersonFunctionPolicyPersistence.AcquireHierarchyAsync(_db, ct);
            await AgileRawSqlStore.ExecuteAsync(_db, sql, ct, effectiveParameters);
            var conflicts = await PersonFunctionPolicyPersistence.FindConflictsAsync(_db, null, null, ct);
            if (conflicts.Count > 0)
                throw new PersonFunctionConflictException(await PersonFunctionPolicyPersistence.DescribeAsync(_db, conflicts[0], ct));
        }, cancellationToken);
    }
    private static Dictionary<string, object?> Row(
        params (string Key, object? Value)[] values
    )
    {
        return values.ToDictionary(x => x.Key, x => x.Value, StringComparer.OrdinalIgnoreCase);
    }

}
