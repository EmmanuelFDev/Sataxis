using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SATAxis.Application.Batch;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Batch;

public sealed partial class AccessImpactPopulationQuery : IAccessImpactPopulationQuery
{
    private readonly SataxisDbContext _db;

    public AccessImpactPopulationQuery(
        SataxisDbContext db
    )
    {
        _db = db;
    }

    public async Task<PositionImpactPopulation?> GetForPositionByInternalIdAsync(
        long internalPositionId,
        CancellationToken cancellationToken = default
    )
    {
        var positionId = internalPositionId;
        var position = await _db.Positions.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == positionId && !x.IsDeleted, cancellationToken);
        if (position is null)
        {
            return null;
        }

        var personIds = await ResolvePersonsForPositionAsync(positionId, cancellationToken);
        return new PositionImpactPopulation(position.Id, position.Name, personIds);
    }

    public async Task<PositionImpactPopulation?> GetForPositionChangeByInternalIdAsync(
        long internalPositionId, CancellationToken cancellationToken = default)
    {
        var position = await _db.Positions.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.Id == internalPositionId)
            .Select(x => new { x.Id, x.Name }).SingleOrDefaultAsync(cancellationToken);
        if (position is null) return null;
        var people = await (
            from assignment in _db.PersonOrganizationalAssignments.AsNoTracking().IgnoreQueryFilters()
            join pair in _db.OrganizationUnitPositions.AsNoTracking().IgnoreQueryFilters()
                on assignment.OrganizationUnitPositionId equals pair.Id
            join person in _db.Persons.AsNoTracking().IgnoreQueryFilters() on assignment.PersonId equals person.Id
            where pair.PositionId == position.Id && !person.IsDeleted
            select person.Id).Distinct().OrderBy(id => id).ToArrayAsync(cancellationToken);
        return new PositionImpactPopulation(position.Id, position.Name, people);
    }

    public async Task<AccessEntityImpactPopulation?> GetForOrganizationUnitByInternalIdAsync(
        long internalOrganizationUnitId, CancellationToken cancellationToken = default)
    {
        var unit = await _db.OrganizationUnits.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.Id == internalOrganizationUnitId)
            .Select(x => new { x.Id, x.Name }).SingleOrDefaultAsync(cancellationToken);
        if (unit is null) return null;
        var people = await (
            from assignment in _db.PersonOrganizationalAssignments.AsNoTracking().IgnoreQueryFilters()
            join pair in _db.OrganizationUnitPositions.AsNoTracking().IgnoreQueryFilters()
                on assignment.OrganizationUnitPositionId equals pair.Id
            join person in _db.Persons.AsNoTracking().IgnoreQueryFilters() on assignment.PersonId equals person.Id
            where pair.OrganizationUnitId == unit.Id && !person.IsDeleted
            select person.Id).Distinct().OrderBy(id => id).ToArrayAsync(cancellationToken);
        return new AccessEntityImpactPopulation(unit.Id, nameof(OrganizationUnit), unit.Name, people);
    }

    public async Task<AccessEntityImpactPopulation?> GetForOrganizationUnitPositionByInternalIdAsync(
        long internalOrganizationUnitPositionId,
        CancellationToken cancellationToken = default)
    {
        var pair = await (
            from context in _db.OrganizationUnitPositions.AsNoTracking().IgnoreQueryFilters()
            join unit in _db.OrganizationUnits.AsNoTracking().IgnoreQueryFilters() on context.OrganizationUnitId equals unit.Id
            join position in _db.Positions.AsNoTracking().IgnoreQueryFilters() on context.PositionId equals position.Id
            where context.Id == internalOrganizationUnitPositionId
            select new { context.Id, UnitName = unit.Name, PositionName = position.Name })
            .SingleOrDefaultAsync(cancellationToken);
        if (pair is null) return null;

        // La población de impacto incluye vínculos históricos: una fuente vencida o cerrada
        // todavía puede tener destinos que retirar. El acceso esperado se calcula por separado.
        var personIds = await (
            from assignment in _db.PersonOrganizationalAssignments.AsNoTracking().IgnoreQueryFilters()
            join person in _db.Persons.AsNoTracking().IgnoreQueryFilters() on assignment.PersonId equals person.Id
            where assignment.OrganizationUnitPositionId == pair.Id && !person.IsDeleted
            select person.Id).Distinct().OrderBy(id => id).ToArrayAsync(cancellationToken);
        return new AccessEntityImpactPopulation(
            pair.Id, nameof(OrganizationUnitPosition), $"{pair.UnitName} · {pair.PositionName}", personIds);
    }

    public Task<RoleImpactPopulation?> GetForTechnicalRoleByInternalIdAsync(
        long internalTechnicalRoleId,
        CancellationToken cancellationToken = default
    ) => GetTechnicalRolePopulationAsync(internalTechnicalRoleId, includeAncestors: true, cancellationToken);

    private async Task<RoleImpactPopulation?> GetTechnicalRolePopulationAsync(
        long internalTechnicalRoleId, bool includeAncestors, CancellationToken cancellationToken)
    {
        var technicalRoleId = internalTechnicalRoleId;
        var role = await _db.TechnicalRoles.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == technicalRoleId && !x.IsDeleted, cancellationToken);
        if (role is null)
        {
            return null;
        }

        var affectedRoleIds = includeAncestors
            ? await ResolveAffectedRoleTreeAsync(technicalRoleId, cancellationToken)
            : new HashSet<long> { technicalRoleId };
        var now = DateTimeOffset.UtcNow;
        var today = now;
        var laborRoleIds = await (
            from requirement in _db.LaborRoleTechnicalRoleRequirements.AsNoTracking()
            join laborRole in _db.LaborRoles.AsNoTracking().OperationallyEffective()
                on requirement.LaborRoleId equals laborRole.Id
            where !requirement.IsDeleted
                  && affectedRoleIds.Contains(requirement.TechnicalRoleId)
            select requirement.LaborRoleId)
            .Distinct()
            .ToListAsync(cancellationToken);
        var positionIds = await _db.PositionLaborRoles.AsNoTracking()
            .Where(x => !x.IsDeleted
                        && laborRoleIds.Contains(x.LaborRoleId)
                        && (x.Status == "" || x.Status == "Active" || x.Status == "Activo"))
            .Select(x => x.PositionId).Distinct().OrderBy(x => x).ToListAsync(cancellationToken);
        var contextualPairs = await (
            from link in _db.OrganizationUnitPositionLaborRoles.AsNoTracking()
            join pair in _db.OrganizationUnitPositions.AsNoTracking() on link.OrganizationUnitPositionId equals pair.Id
            where !link.IsDeleted && !pair.IsDeleted && laborRoleIds.Contains(link.LaborRoleId)
                  && (link.Status == "" || link.Status == "Active" || link.Status == "Activo")
                  && (!link.ValidFrom.HasValue || link.ValidFrom <= today)
                  && (!link.ValidTo.HasValue || link.ValidTo > today)
            select new { pair.Id, pair.PositionId }).Distinct().ToListAsync(cancellationToken);

        var personIds = new HashSet<long>();
        foreach (var positionId in positionIds)
        {
            foreach (var personId in await ResolvePersonsForPositionAsync(positionId, cancellationToken))
            {
                personIds.Add(personId);
            }
        }
        var contextualPairIds = contextualPairs.Select(pair => pair.Id).ToArray();
        if (contextualPairIds.Length > 0)
            personIds.UnionWith(await (
                from assignment in _db.PersonOrganizationalAssignments.AsNoTracking().OperationallyEffectiveAt(_db, now)
                join person in _db.Persons.AsNoTracking() on assignment.PersonId equals person.Id
                where contextualPairIds.Contains(assignment.OrganizationUnitPositionId)
                      && (person.EmploymentStatus == "Active" || person.EmploymentStatus == "Activo" || person.EmploymentStatus == "")
                select assignment.PersonId).Distinct().ToArrayAsync(cancellationToken));
        foreach (var laborRoleId in laborRoleIds)
        {
            var directPeople = await _db.PersonAdditionalLaborRoleAssignments.AsNoTracking()
                .Where(x => !x.IsDeleted && x.LaborRoleId == laborRoleId
                            && (x.Status == "" || x.Status == "Active" || x.Status == "Activo")
                            && (!x.ValidFrom.HasValue || x.ValidFrom <= today)
                            && (!x.ValidTo.HasValue || x.ValidTo > today))
                .Select(x => x.PersonId).ToListAsync(cancellationToken);
            foreach (var personId in directPeople)
            {
                personIds.Add(personId);
            }
        }
        foreach (var affectedRoleId in affectedRoleIds)
        {
            foreach (var personId in await ResolvePersonsForAgileRoleAsync(affectedRoleId, cancellationToken))
            {
                personIds.Add(personId);
            }
        }

        return new RoleImpactPopulation(
            role.Id,
            role.Name,
            affectedRoleIds.Count,
            positionIds.Concat(contextualPairs.Select(pair => pair.PositionId)).Distinct().Order().ToArray(),
            personIds.OrderBy(x => x).ToArray());
    }

    public async Task<AccessEntityImpactPopulation?> GetForLaborRoleByInternalIdAsync(
        long internalLaborRoleId,
        CancellationToken cancellationToken = default
    )
    {
        var laborRoleId = internalLaborRoleId;
        var laborRole = await _db.LaborRoles.AsNoTracking().IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => x.Id == laborRoleId && !x.IsDeleted, cancellationToken);
        if (laborRole is null)
        {
            return null;
        }

        var now = DateTimeOffset.UtcNow;
        var today = now;
        var direct = await _db.PersonAdditionalLaborRoleAssignments.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && x.LaborRoleId == laborRoleId
                        && (x.Status == "Active" || x.Status == "Activo" || x.Status == "")
                        && (!x.ValidFrom.HasValue || x.ValidFrom <= today)
                        && (!x.ValidTo.HasValue || x.ValidTo > today))
            .Select(x => x.PersonId)
            .ToListAsync(cancellationToken);

        var positionIds = await _db.PositionLaborRoles.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && x.LaborRoleId == laborRoleId
                        && (x.Status == "Active" || x.Status == "Activo" || x.Status == ""))
            .Select(x => x.PositionId)
            .Distinct()
            .ToListAsync(cancellationToken);

        var contextualPairIds = await _db.OrganizationUnitPositionLaborRoles.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.LaborRoleId == laborRoleId
                        && (x.Status == "Active" || x.Status == "Activo" || x.Status == "")
                        && (!x.ValidFrom.HasValue || x.ValidFrom <= today)
                        && (!x.ValidTo.HasValue || x.ValidTo > today))
            .Select(x => x.OrganizationUnitPositionId)
            .Distinct()
            .ToListAsync(cancellationToken);

        var people = new HashSet<long>(direct.Where(x => x > 0));
        foreach (var positionId in positionIds)
        {
            foreach (var personId in await ResolvePersonsForPositionAsync(positionId, cancellationToken))
            {
                people.Add(personId);
            }
        }
        if (contextualPairIds.Count > 0)
        {
            var contextualPeople = await _db.PersonOrganizationalAssignments.AsNoTracking().IgnoreQueryFilters()
                .OperationallyEffectiveAt(_db, now)
                .Where(x => contextualPairIds.Contains(x.OrganizationUnitPositionId))
                .Select(x => x.PersonId).Distinct().ToListAsync(cancellationToken);
            foreach (var personId in contextualPeople)
            {
                people.Add(personId);
            }
        }

        return new AccessEntityImpactPopulation(
            laborRole.Id,
            "LaborRole",
            laborRole.Name,
            people.OrderBy(x => x).ToArray());
    }

    public Task<AccessEntityImpactPopulation?> GetForTechnicalPermissionByInternalIdAsync(
        long internalTechnicalPermissionId,
        CancellationToken cancellationToken = default
    ) => GetTechnicalPermissionPopulationAsync(internalTechnicalPermissionId, includeRelatedRoles: true, cancellationToken);

    private async Task<AccessEntityImpactPopulation?> GetTechnicalPermissionPopulationAsync(
        long internalTechnicalPermissionId, bool includeRelatedRoles, CancellationToken cancellationToken)
    {
        var technicalPermissionId = internalTechnicalPermissionId;
        var permission = await _db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => x.Id == technicalPermissionId && !x.IsDeleted, cancellationToken);
        if (permission is null)
        {
            return null;
        }

        var roleIds = includeRelatedRoles ? await _db.TechnicalRolePermissions.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.TechnicalPermissionId == technicalPermissionId)
            .Select(x => x.TechnicalRoleId)
            .Distinct()
            .ToArrayAsync(cancellationToken) : [];
        var laborRoleIds = await _db.LaborRoleTechnicalPermissionRequirements.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && x.TechnicalPermissionId == technicalPermissionId)
            .Select(x => x.LaborRoleId)
            .Distinct()
            .ToListAsync(cancellationToken);

        var people = new HashSet<long>();
        foreach (var technicalRoleId in roleIds)
        {
            var population = await GetForTechnicalRoleByInternalIdAsync(technicalRoleId, cancellationToken);
            if (population is null)
            {
                continue;
            }
            foreach (var personId in population.PersonIds)
            {
                people.Add(personId);
            }
        }
        foreach (var laborRoleId in laborRoleIds)
        {
            var population = await GetForLaborRoleByInternalIdAsync(laborRoleId, cancellationToken);
            if (population is null)
            {
                continue;
            }
            foreach (var personId in population.PersonIds)
            {
                people.Add(personId);
            }
        }

        foreach (var personId in await ResolvePersonsForAgilePermissionAsync(technicalPermissionId, cancellationToken))
        {
            people.Add(personId);
        }

        return new AccessEntityImpactPopulation(
            permission.Id,
            "TechnicalPermission",
            permission.Name,
            people.OrderBy(x => x).ToArray());
    }

    public async Task<AccessEntityImpactPopulation?> GetForBusinessApplicationByInternalIdAsync(
        long internalBusinessApplicationId,
        CancellationToken cancellationToken = default)
    {
        var application = await _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.Id == internalBusinessApplicationId && !x.IsDeleted)
            .Select(x => new { x.Id, x.Name })
            .SingleOrDefaultAsync(cancellationToken);
        if (application is null) return null;

        var roleIds = await _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.BusinessApplicationId == application.Id && !x.IsDeleted
                        && (x.Status == "" || x.Status == "Active" || x.Status == "Activo"))
            .Select(x => x.Id)
            .ToArrayAsync(cancellationToken);
        var permissionIds = await _db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.BusinessApplicationId == application.Id && !x.IsDeleted
                        && (x.Status == "" || x.Status == "Active" || x.Status == "Activo"))
            .Select(x => x.Id)
            .ToArrayAsync(cancellationToken);
        var people = new HashSet<long>();
        foreach (var roleId in roleIds)
        {
            var population = await GetForTechnicalRoleByInternalIdAsync(roleId, cancellationToken);
            if (population is not null) people.UnionWith(population.PersonIds);
        }
        foreach (var permissionId in permissionIds)
        {
            var population = await GetForTechnicalPermissionByInternalIdAsync(permissionId, cancellationToken);
            if (population is not null) people.UnionWith(population.PersonIds);
        }

        var accountPeople = await _db.Accounts.AsNoTracking().IgnoreQueryFilters()
            .Where(account => !account.IsDeleted && account.PersonId.HasValue && account.PersonId > 0
                              && (_db.AccountTechnicalRoleAssignments.AsNoTracking().IgnoreQueryFilters().Any(assignment =>
                                      !assignment.IsDeleted && assignment.AccountId == account.Id
                                      && roleIds.Contains(assignment.TechnicalRoleId))
                                  || _db.AccountTechnicalPermissionAssignments.AsNoTracking().IgnoreQueryFilters().Any(assignment =>
                                      !assignment.IsDeleted && assignment.AccountId == account.Id
                                      && permissionIds.Contains(assignment.TechnicalPermissionId))))
            .Select(account => account.PersonId!.Value)
            .Distinct()
            .ToArrayAsync(cancellationToken);
        people.UnionWith(accountPeople);

        return new AccessEntityImpactPopulation(
            application.Id,
            nameof(BusinessApplication),
            application.Name,
            people.OrderBy(x => x).ToArray());
    }

    public async Task<AccessEntityImpactPopulation?> GetForAgileRoleByInternalIdAsync(
        long internalAgileRoleId,
        CancellationToken cancellationToken = default
    )
    {
        var name = await _db.AgileRoles.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.Id == internalAgileRoleId && !x.IsDeleted)
            .Select(x => x.Name)
            .SingleOrDefaultAsync(cancellationToken);
        if (name is null)
        {
            return null;
        }

        var people = await _db.PersonAgileRoleAssignments.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.AgileRoleId == internalAgileRoleId
                        && !x.IsDeleted
                        && x.PersonId > 0
                        && x.Status != "Removido"
                        && x.Status != "Removed"
                        && x.Status != "Cancelado"
                        && x.Status != "Cancelled")
            .Select(x => x.PersonId)
            .Distinct()
            .OrderBy(x => x)
            .ToArrayAsync(cancellationToken);
        return new AccessEntityImpactPopulation(internalAgileRoleId, "AgileRole", name, people);
    }

    public async Task<AccessEntityImpactPopulation?> GetForAgileStructureByInternalIdAsync(
        string structureType,
        long internalStructureId,
        CancellationToken cancellationToken = default
    )
    {
        var normalizedType = structureType.Trim().ToUpperInvariant() switch
        {
            "TRIBE" => "Tribe",
            "SQUAD" => "Squad",
            "CHAPTER" => "Chapter",
            "GUILD" => "Guild",
            _ => null
        };
        if (normalizedType is null)
        {
            return null;
        }

        var name = normalizedType switch
        {
            "Tribe" => await _db.AgileTribes.AsNoTracking().IgnoreQueryFilters()
                .Where(x => x.Id == internalStructureId && !x.IsDeleted)
                .Select(x => x.Name)
                .SingleOrDefaultAsync(cancellationToken),
            "Squad" => await _db.AgileSquads.AsNoTracking().IgnoreQueryFilters()
                .Where(x => x.Id == internalStructureId && !x.IsDeleted)
                .Select(x => x.Name)
                .SingleOrDefaultAsync(cancellationToken),
            "Chapter" => await _db.AgileChapters.AsNoTracking().IgnoreQueryFilters()
                .Where(x => x.Id == internalStructureId && !x.IsDeleted)
                .Select(x => x.Name)
                .SingleOrDefaultAsync(cancellationToken),
            _ => await _db.AgileGuilds.AsNoTracking().IgnoreQueryFilters()
                .Where(x => x.Id == internalStructureId && !x.IsDeleted)
                .Select(x => x.Name)
                .SingleOrDefaultAsync(cancellationToken)
        };
        if (name is null)
        {
            return null;
        }

        IQueryable<long> peopleQuery;
        if (normalizedType == "Tribe")
        {
            peopleQuery =
                from assignment in _db.PersonAgileRoleAssignments.AsNoTracking().IgnoreQueryFilters()
                join squad in _db.AgileSquads.AsNoTracking().IgnoreQueryFilters().Where(x => !x.IsDeleted)
                    on assignment.SquadId equals (long?)squad.Id into matchingSquads
                from squad in matchingSquads.DefaultIfEmpty()
                where !assignment.IsDeleted
                      && assignment.PersonId > 0
                      && assignment.Status != "Removido"
                      && assignment.Status != "Removed"
                      && (assignment.TribeId == internalStructureId || squad.TribeId == internalStructureId)
                select assignment.PersonId;
        }
        else
        {
            peopleQuery = _db.PersonAgileRoleAssignments.AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted
                            && x.PersonId > 0
                            && x.Status != "Removido"
                            && x.Status != "Removed"
                            && (normalizedType == "Squad" && x.SquadId == internalStructureId
                                || normalizedType == "Chapter" && x.ChapterId == internalStructureId
                                || normalizedType == "Guild" && x.GuildId == internalStructureId))
                .Select(x => x.PersonId);
        }

        var people = await peopleQuery.Distinct().OrderBy(x => x).ToArrayAsync(cancellationToken);
        return new AccessEntityImpactPopulation(
            internalStructureId,
            $"Agile{normalizedType}",
            name,
            people);
    }

    private Task<IReadOnlyList<long>> ResolvePersonsForAgilePermissionAsync(
        long technicalPermissionId,
        CancellationToken cancellationToken
    )
    {
        return ResolvePersonsForAgileTechnicalAccessAsync(
            technicalPermissionId,
            AgileTechnicalAccessKind.Permission,
            cancellationToken
        );
    }

    private Task<IReadOnlyList<long>> ResolvePersonsForAgileRoleAsync(
        long technicalRoleId,
        CancellationToken cancellationToken
    )
    {
        return ResolvePersonsForAgileTechnicalAccessAsync(
            technicalRoleId,
            AgileTechnicalAccessKind.Role,
            cancellationToken
        );
    }

    private async Task<IReadOnlyList<long>> ResolvePersonsForAgileTechnicalAccessAsync(
        long technicalAccessId,
        AgileTechnicalAccessKind accessKind,
        CancellationToken cancellationToken
    )
    {
        var (
            relationTable,
            technicalIdColumn,
            parameterName
        ) = accessKind switch
        {
            AgileTechnicalAccessKind.Permission => (
                "AgileStructureRoleTechnicalPermission",
                "TechnicalPermissionId",
                "@technicalPermissionId"
            ),
            AgileTechnicalAccessKind.Role => (
                "AgileStructureRoleTechnicalRole",
                "TechnicalRoleId",
                "@technicalRoleId"
            ),
            _ => throw new ArgumentOutOfRangeException(
                nameof(accessKind),
                accessKind,
                "El tipo de acceso técnico Ágil no es válido."
            )
        };

        var effectiveAt = DateTimeOffset.UtcNow;
        var connection = _db.Database.GetDbConnection();
        var shouldCloseConnection = connection.State != System.Data.ConnectionState.Open;
        if (shouldCloseConnection)
        {
            await connection.OpenAsync(cancellationToken);
        }

        try
        {
            await using var command = connection.CreateCommand();
            command.Transaction = _db.Database.CurrentTransaction?.GetDbTransaction();
            command.CommandText = $@"
IF OBJECT_ID(N'sataxis.{relationTable}', N'U') IS NULL
    SELECT CAST(NULL AS bigint) PersonId WHERE 1=0;
ELSE
    SELECT DISTINCT a.PersonId
    FROM sataxis.PersonAgileRoleAssignment a
{AgileEffectiveAssignmentQuery.ContextJoin}
    JOIN sataxis.{relationTable} relation ON relation.AgileStructureRoleConfigurationId=acr.Id
    WHERE relation.{technicalIdColumn}={parameterName} AND a.IsDeleted=0 AND a.PersonId IS NOT NULL
{AgileEffectiveAssignmentQuery.CurrentPredicate};";
            var parameter = command.CreateParameter();
            parameter.ParameterName = parameterName;
            parameter.Value = technicalAccessId;
            command.Parameters.Add(parameter);
            var effectiveAtParameter = command.CreateParameter();
            effectiveAtParameter.ParameterName = "@effectiveAt";
            effectiveAtParameter.Value = effectiveAt;
            command.Parameters.Add(effectiveAtParameter);
            var result = new List<long>();
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                if (!reader.IsDBNull(0))
                {
                    result.Add(reader.GetInt64(0));
                }
            }

            return result
                .Distinct()
                .OrderBy(personId => personId)
                .ToArray();
        }
        finally
        {
            if (shouldCloseConnection)
            {
                await connection.CloseAsync();
            }
        }
    }

    private async Task<List<long>> ResolvePersonsForPositionAsync(
        long positionId,
        CancellationToken cancellationToken
    )
    {
        var now = DateTimeOffset.UtcNow;
        return await (
            from assignment in _db.PersonOrganizationalAssignments.AsNoTracking().OperationallyEffectiveAt(_db, now)
            join pair in _db.OrganizationUnitPositions.AsNoTracking() on assignment.OrganizationUnitPositionId equals pair.Id
            join person in _db.Persons.AsNoTracking() on assignment.PersonId equals person.Id
            where !pair.IsDeleted && !person.IsDeleted && pair.PositionId == positionId
                  && (person.EmploymentStatus == "Active" || person.EmploymentStatus == "Activo" || person.EmploymentStatus == "")
            select assignment.PersonId).Distinct().OrderBy(x => x).ToListAsync(cancellationToken);
    }

    private Task<HashSet<long>> ResolveAffectedRoleTreeAsync(
        long rootRoleId,
        CancellationToken cancellationToken
    ) => new TechnicalRoleGraphResolutionService(_db).FindAffectedRolesAsync([rootRoleId], [], cancellationToken);

    private enum AgileTechnicalAccessKind
    {
        Permission,
        Role
    }
}
