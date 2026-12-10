using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Auth;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

public sealed class OrganizationTreeApplicationService : IOrganizationTreeApplicationService
{
    private readonly SataxisDbContext _db;
    private readonly IOrganizationTreeAdministrationService _administration;
    private readonly IResourcePermissionEvaluator? _permissions;

    public OrganizationTreeApplicationService(
        SataxisDbContext db,
        IOrganizationTreeAdministrationService administration,
        IResourcePermissionEvaluator? permissions = null
    )
    {
        _db = db;
        _administration = administration;
        _permissions = permissions;
    }

    public async Task<UseCaseResponse> TreeAsync(
        CancellationToken cancellationToken = default
    )
    {
        var now = DateTimeOffset.UtcNow;
        var companies = await _db.Companies.AsNoTracking()
            .Where(x => !x.IsDeleted)
            .OrderBy(x => x.Name)
            .ToListAsync(cancellationToken);
        var unitRows = await (
            from unit in _db.OrganizationUnits.AsNoTracking()
            join unitType in _db.OrganizationUnitTypes.AsNoTracking() on unit.OrganizationUnitTypeId equals unitType.Id
            where !unit.IsDeleted && !unitType.IsDeleted
                  && (unit.Status == "" || unit.Status == "Active" || unit.Status == "Enabled" || unit.Status == "Activo" || unit.Status == "Activa")
            orderby unit.Name
            select new
            {
                Unit = unit,
                TypeCode = unitType.Code,
                TypeName = unitType.Name
            }).ToListAsync(cancellationToken);

        var canReadPersons = _permissions is null || (await _permissions.ReadCurrentAsync(cancellationToken))
            .Contains(PersonPermissions.Read, StringComparer.Ordinal);
        var directCounts = canReadPersons ? await _db.PersonOrganizationalAssignments.AsNoTracking()
            .OperationallyEffectiveAt(_db, now)
            .Join(_db.OrganizationUnitPositions.AsNoTracking().Where(x => !x.IsDeleted),
                assignment => assignment.OrganizationUnitPositionId,
                pair => pair.Id,
                (assignment, pair) => new { pair.OrganizationUnitId, assignment.PersonId })
            .GroupBy(x => x.OrganizationUnitId)
            .Select(group => new { OrganizationUnitId = group.Key, Persons = group.Select(x => x.PersonId).Distinct().Count() })
            .ToDictionaryAsync(x => x.OrganizationUnitId, x => x.Persons, cancellationToken) : [];

        var unitById = unitRows.ToDictionary(x => x.Unit.Id);
        var unitPublicIds = unitRows.ToDictionary(x => x.Unit.Id, x => x.Unit.PublicId);
        var governedOperations = await GovernedOperationSummaryQuery.LatestByEntityAsync(
            _db,
            ModelActionExecutionPolicies.OrganizationUnitEntityType,
            unitPublicIds,
            cancellationToken);
        var pendingOperations = await EntityPendingOperationSummaryQuery.VisibleAsync(
            _db, nameof(OrganizationUnit), unitPublicIds, governedOperations, cancellationToken);
        var companyPublicIds = companies.ToDictionary(x => x.Id, x => x.PublicId);
        var companyOperations = await GovernedOperationSummaryQuery.LatestByEntityAsync(
            _db, nameof(Company), companyPublicIds, cancellationToken);
        var companyPendingOperations = await EntityPendingOperationSummaryQuery.VisibleAsync(
            _db, nameof(Company), companyPublicIds, companyOperations, cancellationToken);
        TreeNodeDto BuildUnit(
            long unitId,
            HashSet<long> path
        )
        {
            var row = unitById[unitId];
            if (!path.Add(unitId))
            {
                return UnitNode(row.Unit, row.TypeCode, row.TypeName, directCounts.GetValueOrDefault(unitId), new List<TreeNodeDto>(), unitPublicIds, companyPublicIds, governedOperations, pendingOperations);
            }

            var children = unitRows
                .Where(x => x.Unit.ParentOrganizationUnitId == unitId && x.Unit.Id != unitId)
                .OrderBy(x => x.Unit.Name)
                .Select(x => BuildUnit(x.Unit.Id, new HashSet<long>(path)))
                .ToList();
            return UnitNode(row.Unit, row.TypeCode, row.TypeName, directCounts.GetValueOrDefault(unitId), children, unitPublicIds, companyPublicIds, governedOperations, pendingOperations);
        }

        var tree = new List<TreeNodeDto>();
        foreach (var company in companies)
        {
            var companyUnitIds = unitRows.Where(x => x.Unit.CompanyId == company.Id).Select(x => x.Unit.Id).ToHashSet();
            var roots = unitRows
                .Where(x => x.Unit.CompanyId == company.Id && (!x.Unit.ParentOrganizationUnitId.HasValue || !companyUnitIds.Contains(x.Unit.ParentOrganizationUnitId.Value)))
                .OrderBy(x => x.Unit.Name)
                .Select(x => BuildUnit(x.Unit.Id, new HashSet<long>()))
                .ToList();
            tree.Add(new TreeNodeDto
            {
                Key = $"company:{company.PublicId}",
                Id = company.PublicId,
                SourceType = "company",
                Type = "Empresa",
                Code = company.Code,
                Name = company.Name,
                Label = company.Name,
                Status = "Active",
                GovernedOperations = companyOperations.GetValueOrDefault(company.Id) ?? [],
                PendingOperations = companyPendingOperations.GetValueOrDefault(company.Id) ?? [],
                Children = roots,
                Counts = new { units = companyUnitIds.Count, persons = CountPersons(roots) }
            });
        }

        var knownCompanyIds = companies.Select(x => x.Id).ToHashSet();
        var detachedIds = unitRows
            .Where(x => !x.Unit.CompanyId.HasValue || !knownCompanyIds.Contains(x.Unit.CompanyId.Value))
            .Select(x => x.Unit.Id)
            .ToHashSet();
        tree.AddRange(unitRows
            .Where(x => detachedIds.Contains(x.Unit.Id) && (!x.Unit.ParentOrganizationUnitId.HasValue || !detachedIds.Contains(x.Unit.ParentOrganizationUnitId.Value)))
            .OrderBy(x => x.Unit.Name)
            .Select(x => BuildUnit(x.Unit.Id, new HashSet<long>())));

        return UseCaseResponse.Ok(new { tree, data = tree, nodes = tree, items = tree });
    }

    public async Task<UseCaseResponse> DetailAsync(
        string? sourceType,
        Guid? id,
        string? tab,
        CancellationToken cancellationToken = default
    )
    {
        var scope = await ResolveScopeAsync(sourceType, id, cancellationToken);
        if (scope is null)
        {
            return UseCaseResponse.NotFound("No se encontró el nodo organizativo.");
        }

        var normalizedTab = (tab ?? "persons").Trim().ToLowerInvariant();
        var now = DateTimeOffset.UtcNow;
        var assignments = await (
            from assignment in _db.PersonOrganizationalAssignments.AsNoTracking().OperationallyEffectiveAt(_db, now)
            join pair in _db.OrganizationUnitPositions.AsNoTracking() on assignment.OrganizationUnitPositionId equals pair.Id
            join unit in _db.OrganizationUnits.AsNoTracking() on pair.OrganizationUnitId equals unit.Id
            join unitType in _db.OrganizationUnitTypes.AsNoTracking() on unit.OrganizationUnitTypeId equals unitType.Id
            join position in _db.Positions.AsNoTracking() on pair.PositionId equals position.Id
            join person in _db.Persons.AsNoTracking() on assignment.PersonId equals person.Id
            where !pair.IsDeleted && !unit.IsDeleted && !unitType.IsDeleted && !position.IsDeleted && !person.IsDeleted
                  && scope.UnitIds.Contains(unit.Id)
            select new
            {
                assignmentId = assignment.PublicId,
                InternalAssignmentId = assignment.Id,
                assignment.IsPrimary,
                assignment.AssignmentSource,
                Status = "Vigente",
                assignment.ValidFrom,
                assignment.ValidTo,
                organizationUnitPositionId = pair.PublicId,
                InternalOrganizationUnitPositionId = pair.Id,
                organizationUnitId = unit.PublicId,
                organizationUnitCode = unit.Code,
                organizationUnitName = unit.Name,
                organizationUnitTypeCode = unitType.Code,
                organizationUnitTypeName = unitType.Name,
                positionId = position.PublicId,
                InternalPositionId = position.Id,
                positionCode = position.Code,
                positionName = position.Name,
                position.Criticality,
                personId = person.PublicId,
                InternalPersonId = person.Id,
                person.EmployeeNumber,
                person.FirstName,
                person.LastName,
                person.Email,
                person.EmploymentStatus
            }).ToListAsync(cancellationToken);

        var personIds = assignments.Select(x => x.InternalPersonId).Distinct().ToList();
        var accountRows = personIds.Count == 0
            ? new List<AccountDetailRow>()
            : await (
                from account in _db.Accounts.AsNoTracking()
                join technicalPlatform in _db.TechnicalPlatforms.AsNoTracking() on account.TechnicalPlatformId equals technicalPlatform.Id into technicalPlatforms
                from technicalPlatform in technicalPlatforms.DefaultIfEmpty()
                where !account.IsDeleted && account.PersonId.HasValue && personIds.Contains(account.PersonId.GetValueOrDefault())
                select new AccountDetailRow
                {
                    Id = account.PublicId,
                    InternalId = account.Id,
                    InternalPersonId = account.PersonId.GetValueOrDefault(),
                    Username = account.Username,
                    Domain = account.Domain,
                    Status = account.Status,
                    AccountType = account.AccountType,
                    IsPrivileged = account.IsPrivileged,
                    Application = null,
                    TechnicalPlatform = technicalPlatform != null ? technicalPlatform.Name : null
                }).ToListAsync(cancellationToken);
        var accountIds = accountRows.Select(x => x.InternalId).ToList();
        var applicationConnectorAccountRecipientNames = await (
            from relation in _db.ApplicationConnectorAccountRecipients.AsNoTracking()
            join accountTechnicalConnection in _db.AccountTechnicalConnections.AsNoTracking() on relation.AccountTechnicalConnectionId equals accountTechnicalConnection.Id
            join applicationConnector in _db.BusinessApplicationConnectors.AsNoTracking() on relation.BusinessApplicationConnectorId equals applicationConnector.Id
            join application in _db.BusinessApplications.AsNoTracking() on applicationConnector.BusinessApplicationId equals application.Id
            where !relation.IsDeleted && !accountTechnicalConnection.IsDeleted && !applicationConnector.IsDeleted && !application.IsDeleted
                  && accountIds.Contains(accountTechnicalConnection.AccountId)
            select new { accountTechnicalConnection.AccountId, application.Name }).ToListAsync(cancellationToken);
        var applicationsByAccount = applicationConnectorAccountRecipientNames
            .GroupBy(x => x.AccountId)
            .ToDictionary(x => x.Key, x => string.Join(", ", x.Select(item => item.Name).Distinct().OrderBy(name => name)));
        foreach (var accountRow in accountRows)
        {
            accountRow.Application = applicationsByAccount.GetValueOrDefault(accountRow.InternalId);
        }

        var persons = assignments
            .GroupBy(x => x.InternalPersonId)
            .Select(group =>
            {
                var primary = group.OrderByDescending(x => x.IsPrimary).ThenBy(x => x.InternalAssignmentId).First();
                return new
                {
                    id = primary.personId,
                    primary.EmployeeNumber,
                    primary.FirstName,
                    primary.LastName,
                    displayName = (primary.FirstName + " " + primary.LastName).Trim(),
                    primary.Email,
                    primary.EmploymentStatus,
                    organizationUnit = primary.organizationUnitName,
                    organizationUnitType = primary.organizationUnitTypeName,
                    position = primary.positionName,
                    assignmentCount = group.Count()
                };
            })
            .OrderBy(x => x.LastName).ThenBy(x => x.FirstName)
            .ToList();

        var positionPairPublicIds = assignments
            .GroupBy(row => row.InternalOrganizationUnitPositionId)
            .ToDictionary(group => group.Key, group => group.First().organizationUnitPositionId);
        var grants = _permissions is null ? null : await _permissions.ReadCurrentAsync(cancellationToken);
        var canReadPositions = grants is null || grants.Contains(PositionPermissions.Read, StringComparer.Ordinal);
        var canReadPersons = grants is null || grants.Contains(PersonPermissions.Read, StringComparer.Ordinal);
        var canReadLaborRoles = grants is null || grants.Contains(LaborRolePermissions.Read, StringComparer.Ordinal);
        var canReadAccounts = grants is null || grants.Contains(AccountPermissions.Read, StringComparer.Ordinal);
        var positionGovernedOperations = canReadPositions && normalizedTab == "positions"
            ? await GovernedOperationSummaryQuery.LatestByEntityAsync(
                _db,
                ModelActionExecutionPolicies.OrganizationUnitPositionEntityType,
                positionPairPublicIds,
                cancellationToken)
            : new Dictionary<long, IReadOnlyList<GovernedOperationSummaryDto>>();
        var positions = assignments
            .GroupBy(x => x.InternalOrganizationUnitPositionId)
            .Select(group =>
            {
                var row = group.First();
                return new
                {
                    id = row.positionId,
                    row.positionCode,
                    row.positionName,
                    name = row.positionName,
                    code = row.positionCode,
                    row.Criticality,
                    row.organizationUnitId,
                    row.organizationUnitCode,
                    row.organizationUnitName,
                    row.organizationUnitTypeName,
                    persons = canReadPersons ? group.Select(x => x.InternalPersonId).Distinct().Count() : 0,
                    governedOperations = positionGovernedOperations.GetValueOrDefault(
                        row.InternalOrganizationUnitPositionId)
                        ?? Array.Empty<GovernedOperationSummaryDto>()
                };
            })
            .OrderBy(x => x.organizationUnitName).ThenBy(x => x.positionName)
            .ToList();

        var positionIds = assignments.Select(x => x.InternalPositionId).Distinct().ToList();
        var pairIds = assignments.Select(x => x.InternalOrganizationUnitPositionId).Distinct().ToList();
        var baseLaborRoles = positionIds.Count == 0
            ? new List<LaborRoleDetailRow>()
            : await (
                from link in _db.PositionLaborRoles.AsNoTracking()
                join role in _db.LaborRoles.AsNoTracking().OperationallyEffective() on link.LaborRoleId equals role.Id
                where !link.IsDeleted && positionIds.Contains(link.PositionId)
                      && (link.Status == "" || link.Status == "Active" || link.Status == "Activo")
                select new LaborRoleDetailRow { Id = role.PublicId, InternalId = role.Id, Code = role.Code, Name = role.Name, Criticality = role.Criticality, Source = "Posición" })
                .ToListAsync(cancellationToken);
        var contextualLaborRoles = pairIds.Count == 0
            ? new List<LaborRoleDetailRow>()
            : await (
                from link in _db.OrganizationUnitPositionLaborRoles.AsNoTracking()
                join role in _db.LaborRoles.AsNoTracking().OperationallyEffective() on link.LaborRoleId equals role.Id
                where !link.IsDeleted && pairIds.Contains(link.OrganizationUnitPositionId)
                      && (link.Status == "" || link.Status == "Active" || link.Status == "Activo")
                      && (!link.ValidFrom.HasValue || link.ValidFrom <= now)
                      && (!link.ValidTo.HasValue || link.ValidTo >= now)
                select new LaborRoleDetailRow { Id = role.PublicId, InternalId = role.Id, Code = role.Code, Name = role.Name, Criticality = role.Criticality, Source = "Unidad y posición" })
                .ToListAsync(cancellationToken);
        var directLaborRoles = personIds.Count == 0
            ? new List<LaborRoleDetailRow>()
            : await (
                from assignment in _db.PersonAdditionalLaborRoleAssignments.AsNoTracking()
                join role in _db.LaborRoles.AsNoTracking().OperationallyEffective() on assignment.LaborRoleId equals role.Id
                where !assignment.IsDeleted && personIds.Contains(assignment.PersonId)
                      && (assignment.Status == "" || assignment.Status == "Active" || assignment.Status == "Activo")
                      && (!assignment.ValidFrom.HasValue || assignment.ValidFrom <= now)
                      && (!assignment.ValidTo.HasValue || assignment.ValidTo >= now)
                select new LaborRoleDetailRow { Id = role.PublicId, InternalId = role.Id, Code = role.Code, Name = role.Name, Criticality = role.Criticality, Source = "Asignación explícita" })
                .ToListAsync(cancellationToken);
        var laborRoles = baseLaborRoles.Concat(contextualLaborRoles).Concat(directLaborRoles)
            .GroupBy(x => new { x.InternalId, x.Source })
            .Select(x => x.First())
            .OrderBy(x => x.Name).ThenBy(x => x.Source)
            .ToList();

        var technicalRoles = accountIds.Count == 0
            ? new List<TechnicalRoleDetailRow>()
            : await (
                from assignment in _db.AccountTechnicalRoleAssignments.AsNoTracking()
                join role in _db.TechnicalRoles.AsNoTracking() on assignment.TechnicalRoleId equals role.Id
                where !assignment.IsDeleted
                      && assignment.ObservedState == TechnicalAccessAssignmentStates.Present
                      && !role.IsDeleted
                      && accountIds.Contains(assignment.AccountId)
                select new TechnicalRoleDetailRow { Id = role.PublicId, InternalId = role.Id, Code = role.Code, Name = role.Name, Criticality = role.Criticality, Source = assignment.SourceSummary })
                .Distinct()
                .ToListAsync(cancellationToken);
        var directPermissions = accountIds.Count == 0
            ? new List<PermissionDetailRow>()
            : await (
                from assignment in _db.AccountTechnicalPermissionAssignments.AsNoTracking()
                join permission in _db.TechnicalPermissions.AsNoTracking() on assignment.TechnicalPermissionId equals permission.Id
                where !assignment.IsDeleted
                      && assignment.ObservedState == TechnicalAccessAssignmentStates.Present
                      && !permission.IsDeleted
                      && accountIds.Contains(assignment.AccountId)
                select new PermissionDetailRow { Id = permission.PublicId, InternalId = permission.Id, Code = permission.Code, Name = permission.Name, Criticality = permission.Criticality, Source = assignment.SourceSummary })
                .Distinct()
                .ToListAsync(cancellationToken);
        var roleInternalIds = technicalRoles.Select(x => x.InternalId).Distinct().ToList();
        var inheritedPermissions = roleInternalIds.Count == 0
            ? new List<PermissionDetailRow>()
            : await (
                from link in _db.TechnicalRolePermissions.AsNoTracking()
                join permission in _db.TechnicalPermissions.AsNoTracking() on link.TechnicalPermissionId equals permission.Id
                where !permission.IsDeleted && roleInternalIds.Contains(link.TechnicalRoleId)
                select new PermissionDetailRow { Id = permission.PublicId, InternalId = permission.Id, Code = permission.Code, Name = permission.Name, Criticality = permission.Criticality, Source = "Heredado por rol técnico" })
                .Distinct()
                .ToListAsync(cancellationToken);
        var permissions = directPermissions.Concat(inheritedPermissions)
            .GroupBy(x => new { x.InternalId, x.Source })
            .Select(x => x.First())
            .OrderBy(x => x.Name)
            .ToList();

        var agileAssignmentRows = personIds.Count == 0
            ? new List<PersonAgileRoleAssignment>()
            : await AgileEffectiveAssignmentQuery.At(_db, now)
                .Where(x => personIds.Contains(x.PersonId))
                .OrderBy(x => x.PersonDisplayName).ThenBy(x => x.AgileRoleName)
                .ToListAsync(cancellationToken);
        var agileRoleIds = agileAssignmentRows.Select(x => x.AgileRoleId).Distinct().ToArray();
        var tribeIds = agileAssignmentRows.Where(x => x.TribeId.HasValue).Select(x => x.TribeId!.Value).Distinct().ToArray();
        var squadIds = agileAssignmentRows.Where(x => x.SquadId.HasValue).Select(x => x.SquadId!.Value).Distinct().ToArray();
        var chapterIds = agileAssignmentRows.Where(x => x.ChapterId.HasValue).Select(x => x.ChapterId!.Value).Distinct().ToArray();
        var guildIds = agileAssignmentRows.Where(x => x.GuildId.HasValue).Select(x => x.GuildId!.Value).Distinct().ToArray();
        var agileRoles = await _db.AgileRoles.AsNoTracking().Where(x => agileRoleIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.PublicId, cancellationToken);
        var squads = await _db.AgileSquads.AsNoTracking().Where(x => squadIds.Contains(x.Id))
            .Select(x => new { x.Id, x.PublicId, x.TribeId, x.TribeCode, x.TribeName })
            .ToDictionaryAsync(x => x.Id, cancellationToken);
        var allTribeIds = tribeIds.Concat(squads.Values.Select(x => x.TribeId)).Distinct().ToArray();
        var tribes = await _db.AgileTribes.AsNoTracking().Where(x => allTribeIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.PublicId, cancellationToken);
        var chapters = await _db.AgileChapters.AsNoTracking().Where(x => chapterIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.PublicId, cancellationToken);
        var guilds = await _db.AgileGuilds.AsNoTracking().Where(x => guildIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.PublicId, cancellationToken);
        var personPublicIds = assignments.GroupBy(x => x.InternalPersonId).ToDictionary(x => x.Key, x => x.First().personId);
        var personAgileRoleAssignments = agileAssignmentRows.Select(x =>
        {
            var squad = x.SquadId.HasValue ? squads.GetValueOrDefault(x.SquadId.Value) : null;
            var tribeInternalId = x.TribeId ?? squad?.TribeId;
            var tribePublicId = tribeInternalId.HasValue ? tribes.GetValueOrDefault(tribeInternalId.Value) : Guid.Empty;
            return (object)new
            {
                id = x.PublicId,
                personId = personPublicIds.GetValueOrDefault(x.PersonId),
                x.EmployeeNumber,
                personName = x.PersonDisplayName,
                agileRoleId = agileRoles.GetValueOrDefault(x.AgileRoleId),
                x.AgileRoleCode,
                x.AgileRoleName,
                x.StructureType,
                x.AssignmentMode,
                tribeId = tribePublicId == Guid.Empty ? (Guid?)null : tribePublicId,
                tribeCode = x.TribeCode ?? squad?.TribeCode,
                tribeName = x.TribeName ?? squad?.TribeName,
                squadId = x.SquadId.HasValue ? squads.GetValueOrDefault(x.SquadId.Value)?.PublicId : null,
                x.SquadCode,
                x.SquadName,
                chapterId = x.ChapterId.HasValue ? (Guid?)chapters.GetValueOrDefault(x.ChapterId.Value) : null,
                x.ChapterCode,
                x.ChapterName,
                guildId = x.GuildId.HasValue ? (Guid?)guilds.GetValueOrDefault(x.GuildId.Value) : null,
                x.GuildCode,
                x.GuildName,
                x.Status,
                x.StartDate,
                x.EndDate
            };
        }).ToList();

        var counts = new
        {
            persons = canReadPersons ? persons.Count : 0,
            accounts = canReadAccounts ? accountRows.Count : 0,
            positions = canReadPositions ? positions.Count : 0,
            laborRoles = canReadLaborRoles ? laborRoles.Count : 0,
            roles = technicalRoles.Count,
            permissions = permissions.Count,
            tribes = personAgileRoleAssignments.Count
        };
        return UseCaseResponse.Ok(new
        {
            node = new { id = scope.PublicId, sourceType = scope.SourceType, scope.Code, scope.Name, scope.TypeName },
            counts,
            persons = canReadPersons && normalizedTab == "persons" ? persons.Cast<object>().ToList() : new List<object>(),
            accounts = canReadAccounts && normalizedTab == "accounts" ? accountRows : new List<AccountDetailRow>(),
            positions = canReadPositions && normalizedTab == "positions" ? positions.Cast<object>().ToList() : new List<object>(),
            laborRoles = canReadLaborRoles && normalizedTab == "roles" ? laborRoles : new List<LaborRoleDetailRow>(),
            roles = normalizedTab == "roles" ? technicalRoles : new List<TechnicalRoleDetailRow>(),
            permissions = normalizedTab == "roles" ? permissions : new List<PermissionDetailRow>(),
            tribes = normalizedTab == "tribes" ? personAgileRoleAssignments : new List<object>()
        });
    }

    public async Task<UseCaseResponse> LookupsAsync(
        CancellationToken cancellationToken = default
    )
    {
        var grants = _permissions is null ? null : await _permissions.ReadCurrentAsync(cancellationToken);
        var companies = grants is null || grants.Contains(CompanyPermissions.Read, StringComparer.Ordinal)
            ? await _db.Companies.AsNoTracking().Where(x => !x.IsDeleted).OrderBy(x => x.Name)
                .Select(x => new { value = x.PublicId.ToString(), label = x.Name + " · " + x.Code, id = x.PublicId }).ToListAsync(cancellationToken)
            : [];
        var unitTypes = grants is null || grants.Contains(OrganizationUnitTypePermissions.Read, StringComparer.Ordinal)
            ? await _db.OrganizationUnitTypes.AsNoTracking().Where(x => !x.IsDeleted).OrderBy(x => x.Name)
            .Select(x => new
            {
                value = x.PublicId.ToString(),
                label = x.Name,
                id = x.PublicId,
                x.Code,
                companyId = x.CompanyId.HasValue
                    ? _db.Companies.Where(company => company.Id == x.CompanyId.Value).Select(company => (Guid?)company.PublicId).FirstOrDefault()
                    : null
            }).ToListAsync(cancellationToken) : [];
        var units = await _db.OrganizationUnits.AsNoTracking().Where(x => !x.IsDeleted).OrderBy(x => x.Name)
            .Select(x => new
            {
                value = x.PublicId.ToString(),
                label = x.Name + " · " + x.Code,
                id = x.PublicId,
                parentId = x.ParentOrganizationUnitId.HasValue
                    ? _db.OrganizationUnits.Where(parent => parent.Id == x.ParentOrganizationUnitId.Value).Select(parent => (Guid?)parent.PublicId).FirstOrDefault()
                    : null,
                companyId = x.CompanyId.HasValue
                    ? _db.Companies.Where(company => company.Id == x.CompanyId.Value).Select(company => (Guid?)company.PublicId).FirstOrDefault()
                    : null,
                organizationUnitTypeId = _db.OrganizationUnitTypes.Where(type => type.Id == x.OrganizationUnitTypeId).Select(type => type.PublicId).FirstOrDefault()
            }).ToListAsync(cancellationToken);
        var persons = grants is null || grants.Contains(PersonPermissions.Read, StringComparer.Ordinal)
            ? await _db.Persons.AsNoTracking().Where(x => !x.IsDeleted).OrderBy(x => x.LastName).ThenBy(x => x.FirstName).Take(1000)
                .Select(x => new { value = x.PublicId.ToString(), label = (x.FirstName + " " + x.LastName + " · " + x.EmployeeNumber).Trim(), id = x.PublicId }).ToListAsync(cancellationToken)
            : [];
        var positions = grants is null || grants.Contains(PositionPermissions.Read, StringComparer.Ordinal)
            ? await _db.Positions.AsNoTracking().Where(x => !x.IsDeleted).OrderBy(x => x.Name)
                .Select(x => new { value = x.PublicId.ToString(), label = x.Name + " · " + x.Code, id = x.PublicId }).ToListAsync(cancellationToken)
            : [];
        var laborRoles = grants is null || grants.Contains(LaborRolePermissions.Read, StringComparer.Ordinal)
            ? await _db.LaborRoles.AsNoTracking().OperationallyEffective().OrderBy(x => x.Name)
                .Select(x => new { value = x.PublicId.ToString(), label = x.Name + " · " + x.Code, id = x.PublicId }).ToListAsync(cancellationToken)
            : [];
        return UseCaseResponse.Ok(new { companies, unitTypes, units, orgUnits = units, persons, positions, laborRoles });
    }

    public async Task<UseCaseResponse> CreateNodeAsync(
        OrganizationNodeCommand request,
        CancellationToken cancellationToken = default
    )
    {
        var resolution = await ResolveCommandAsync(
            request,
            currentId: null,
            cancellationToken);
        if (resolution.Error is not null)
        {
            return resolution.Error;
        }
        return await _administration.CreateAsync(new OrganizationTreeNodeCommand(
            request.Code, request.Name, request.Description, NormalizeStatus(request.Status),
            request.OrganizationUnitTypeId!.Value, request.ParentId, request.CompanyId,
            request.ResponsiblePersonId, OperationReason: request.OperationReason), cancellationToken);
    }

    public async Task<UseCaseResponse> UpdateNodeAsync(
        OrganizationNodeCommand request,
        CancellationToken cancellationToken = default
    )
    {
        if (!request.Id.HasValue || request.Id.Value == Guid.Empty)
        {
            return UseCaseResponse.BadRequest("El identificador público es obligatorio.");
        }
        var entity = await _db.OrganizationUnits.FirstOrDefaultAsync(x => x.PublicId == request.Id.Value && !x.IsDeleted, cancellationToken);
        if (entity is null)
        {
            return UseCaseResponse.NotFound();
        }
        var resolution = await ResolveCommandAsync(
            request,
            entity.Id,
            cancellationToken);
        if (resolution.Error is not null)
        {
            return resolution.Error;
        }
        return await _administration.UpdateAsync("unit", entity.PublicId,
            new OrganizationTreeNodeCommand(request.Code, request.Name, request.Description, request.Status,
                request.OrganizationUnitTypeId!.Value, request.ParentId, request.CompanyId, request.ResponsiblePersonId,
                request.RowVersion, OperationReason: request.OperationReason), cancellationToken);
    }

    public async Task<UseCaseResponse> DeleteNodeAsync(
        string type,
        Guid id,
        CancellationToken cancellationToken = default,
        string? operationReason = null
    )
    {
        if (!IsOrganizationUnitType(type))
        {
            return UseCaseResponse.BadRequest("El árbol formal sólo administra unidades organizativas.");
        }
        return await _administration.DeleteAsync("unit", id, cancellationToken, operationReason);
    }

    private async Task<OrganizationNodeCommandResolution> ResolveCommandAsync(
        OrganizationNodeCommand request,
        long? currentId,
        CancellationToken cancellationToken
    )
    {
        if (!IsOrganizationUnitType(request.Type))
        {
            return new(null, UseCaseResponse.BadRequest("El tipo de nodo debe ser unidad organizativa."));
        }
        if (string.IsNullOrWhiteSpace(request.Code) || string.IsNullOrWhiteSpace(request.Name))
        {
            return new(null, UseCaseResponse.BadRequest("Código y nombre son obligatorios."));
        }
        if (!request.OrganizationUnitTypeId.HasValue)
        {
            return new(null, UseCaseResponse.BadRequest("El tipo de unidad organizativa es obligatorio."));
        }

        long? companyId;
        if (!currentId.HasValue)
        {
            if (request.CompanyId.HasValue && request.CompanyId.Value != DefaultCompanyDefinition.PublicId)
            {
                return new(null, UseCaseResponse.BadRequest(
                    "Las nuevas Unidades Organizativas deben usar la Empresa predeterminada de la instalación."));
            }

            companyId = await _db.Companies.AsNoTracking()
                .Where(x => x.PublicId == DefaultCompanyDefinition.PublicId && !x.IsDeleted)
                .Select(x => (long?)x.Id)
                .SingleOrDefaultAsync(cancellationToken);
            if (!companyId.HasValue)
            {
                return new(null, UseCaseResponse.BadRequest(
                    "No existe la Empresa predeterminada de la instalación. No se puede crear la Unidad Organizativa."));
            }
        }
        else if (request.CompanyId.HasValue)
        {
            companyId = await _db.Companies.AsNoTracking()
                .Where(x => x.PublicId == request.CompanyId.Value && !x.IsDeleted)
                .Select(x => (long?)x.Id)
                .FirstOrDefaultAsync(cancellationToken);
            if (!companyId.HasValue)
            {
                return new(null, UseCaseResponse.BadRequest("La Empresa seleccionada no existe."));
            }
        }
        else
        {
            companyId = null;
        }

        var unitType = await _db.OrganizationUnitTypes.AsNoTracking()
            .FirstOrDefaultAsync(x => x.PublicId == request.OrganizationUnitTypeId.Value && !x.IsDeleted, cancellationToken);
        if (unitType is null)
        {
            return new(null, UseCaseResponse.BadRequest("El tipo de unidad organizativa no existe."));
        }
        long? parentId = null;
        if (request.ParentId.HasValue)
        {
            var parent = await _db.OrganizationUnits.AsNoTracking().FirstOrDefaultAsync(x => x.PublicId == request.ParentId.Value && !x.IsDeleted, cancellationToken);
            if (parent is null)
            {
                return new(null, UseCaseResponse.BadRequest("La unidad superior no existe."));
            }
            parentId = parent.Id;
        }
        if (currentId.HasValue && parentId == currentId)
        {
            return new(null, UseCaseResponse.BadRequest("Una unidad no puede ser su propia unidad superior."));
        }
        var code = request.Code.Trim();
        if (await _db.OrganizationUnits.AsNoTracking().AnyAsync(x => !x.IsDeleted && (!currentId.HasValue || x.Id != currentId.Value) && x.CompanyId == companyId && x.Code == code, cancellationToken))
        {
            return new(null, UseCaseResponse.Conflict("Ya existe una unidad vigente con ese código en el ámbito indicado."));
        }
        return new(new ResolvedOrganizationNodeCommand(companyId, parentId, unitType.Id), null);
    }

    private async Task<ScopeSelection?> ResolveScopeAsync(
        string? sourceType,
        Guid? publicId,
        CancellationToken cancellationToken
    )
    {
        if (!publicId.HasValue || publicId.Value == Guid.Empty)
        {
            return null;
        }
        var type = NormalizeSourceType(sourceType);
        if (type == "company")
        {
            var company = await _db.Companies.AsNoTracking().FirstOrDefaultAsync(x => x.PublicId == publicId.Value && !x.IsDeleted, cancellationToken);
            if (company is null)
            {
                return null;
            }
            var ids = await _db.OrganizationUnits.AsNoTracking().Where(x => !x.IsDeleted && x.CompanyId == company.Id).Select(x => x.Id).ToListAsync(cancellationToken);
            return new ScopeSelection { SourceType = "company", PublicId = company.PublicId, Code = company.Code, Name = company.Name, TypeName = "Empresa", CompanyId = company.Id, UnitIds = ids };
        }

        var unit = await _db.OrganizationUnits.AsNoTracking().FirstOrDefaultAsync(x => x.PublicId == publicId.Value && !x.IsDeleted, cancellationToken);
        if (unit is null)
        {
            return null;
        }
        var typeName = await _db.OrganizationUnitTypes.AsNoTracking().Where(x => x.Id == unit.OrganizationUnitTypeId && !x.IsDeleted).Select(x => x.Name).FirstOrDefaultAsync(cancellationToken) ?? "Unidad organizativa";
        var allUnits = await _db.OrganizationUnits.AsNoTracking().Where(x => !x.IsDeleted).Select(x => new { x.Id, x.ParentOrganizationUnitId }).ToListAsync(cancellationToken);
        var idsInScope = new List<long> { unit.Id };
        for (var index = 0; index < idsInScope.Count; index++)
        {
            var parentId = idsInScope[index];
            foreach (var childId in allUnits.Where(x => x.ParentOrganizationUnitId == parentId).Select(x => x.Id))
            {
                if (!idsInScope.Contains(childId))
                {
                    idsInScope.Add(childId);
                }
            }
        }
        return new ScopeSelection { SourceType = "organizationUnit", PublicId = unit.PublicId, Code = unit.Code, Name = unit.Name, TypeName = typeName, CompanyId = unit.CompanyId, UnitIds = idsInScope };
    }

    private static TreeNodeDto UnitNode(
        OrganizationUnit unit,
        string typeCode,
        string typeName,
        int persons,
        List<TreeNodeDto> children,
        IReadOnlyDictionary<long, Guid> unitPublicIds,
        IReadOnlyDictionary<long, Guid> companyPublicIds,
        IReadOnlyDictionary<long, IReadOnlyList<GovernedOperationSummaryDto>> governedOperations,
        IReadOnlyDictionary<long, IReadOnlyList<GovernedOperationSummaryDto>> pendingOperations
    )
    {
        return new()
        {
            Key = $"organizationUnit:{unit.PublicId}",
            Id = unit.PublicId,
            ParentKey = unit.ParentOrganizationUnitId.HasValue && unitPublicIds.TryGetValue(unit.ParentOrganizationUnitId.Value, out var parentPublicId)
                ? $"organizationUnit:{parentPublicId}"
                : unit.CompanyId.HasValue && companyPublicIds.TryGetValue(unit.CompanyId.Value, out var companyPublicId)
                    ? $"company:{companyPublicId}"
                    : null,
            SourceType = "organizationUnit",
            Type = typeName,
            TypeCode = typeCode,
            Code = unit.Code,
            Name = unit.Name,
            Label = unit.Name,
            Status = unit.Status,
            PendingOperations = pendingOperations.GetValueOrDefault(unit.Id) ?? [],
            GovernedOperations = governedOperations.GetValueOrDefault(unit.Id)
                ?? Array.Empty<GovernedOperationSummaryDto>(),
            Children = children,
            Counts = new { persons, children = children.Count }
        };
    }

    private static int CountPersons(
        IEnumerable<TreeNodeDto> nodes
    )
    {
        return nodes.Sum(x => ReadPersonCount(x.Counts) + CountPersons(x.Children));
    }

    private static int ReadPersonCount(
        object? counts
    )
    {
        return counts?.GetType().GetProperty("persons")?.GetValue(counts) is int value ? value : 0;
    }

    private static string NormalizeSourceType(
        string? type
    )
    {
        var value = (type ?? string.Empty).Trim().ToLowerInvariant();
        return value.Contains("company") || value.Contains("empresa") ? "company" : "organizationUnit";
    }

    private static bool IsOrganizationUnitType(
        string? type
    )
    {
        var value = (type ?? string.Empty).Trim().ToLowerInvariant();
        return string.IsNullOrWhiteSpace(value)
               || value.Contains("organizationunit")
               || value.Contains("orgunit")
               || value == "unit"
               || value == "area"
               || value == "department";
    }

    private static string NormalizeStatus(
        string? status
    )
    {
        return string.IsNullOrWhiteSpace(status)
           || status.Equals("Active", StringComparison.OrdinalIgnoreCase)
           || status.Equals("Activo", StringComparison.OrdinalIgnoreCase)
            ? "Active"
            : "Inactive";
    }

    private sealed class TreeNodeDto
    {
        public string Key { get; init; } = string.Empty;
        public Guid Id { get; init; }
        public string? ParentKey { get; init; }
        public string SourceType { get; init; } = "organizationUnit";
        public string Type { get; init; } = string.Empty;
        public string? TypeCode { get; init; }
        public string Code { get; init; } = string.Empty;
        public string Name { get; init; } = string.Empty;
        public string Label { get; init; } = string.Empty;
        public string Status { get; init; } = string.Empty;
        public IReadOnlyList<GovernedOperationSummaryDto> GovernedOperations { get; init; }
            = Array.Empty<GovernedOperationSummaryDto>();
        public IReadOnlyList<GovernedOperationSummaryDto> PendingOperations { get; init; } = [];
        public object? Counts { get; init; }
        public List<TreeNodeDto> Children { get; init; } = new();
    }

    private sealed class ScopeSelection
    {
        public string SourceType { get; init; } = string.Empty;
        public Guid PublicId { get; init; }
        public string Code { get; init; } = string.Empty;
        public string Name { get; init; } = string.Empty;
        public string TypeName { get; init; } = string.Empty;
        public long? CompanyId { get; init; }
        public List<long> UnitIds { get; init; } = new();
    }

    private sealed record ResolvedOrganizationNodeCommand(
        long? CompanyId,
        long? ParentId,
        long OrganizationUnitTypeId
    );

    private sealed record OrganizationNodeCommandResolution(
        ResolvedOrganizationNodeCommand? Command,
        UseCaseResponse? Error
    );

    private sealed class AccountDetailRow
    {
        public Guid Id { get; init; }
        [JsonIgnore]
        public long InternalId { get; init; }
        [JsonIgnore]
        public long InternalPersonId { get; init; }
        public string Username { get; init; } = string.Empty;
        public string? Domain { get; init; }
        public string Status { get; init; } = string.Empty;
        public string AccountType { get; init; } = string.Empty;
        public bool IsPrivileged { get; init; }
        public string? Application { get; set; }
        public string? TechnicalPlatform { get; init; }
    }

    private sealed class LaborRoleDetailRow
    {
        public Guid Id { get; init; }
        [JsonIgnore]
        public long InternalId { get; init; }
        public string Code { get; init; } = string.Empty;
        public string Name { get; init; } = string.Empty;
        public string Criticality { get; init; } = string.Empty;
        public string Source { get; init; } = string.Empty;
    }

    private sealed class TechnicalRoleDetailRow
    {
        public Guid Id { get; init; }
        [JsonIgnore]
        public long InternalId { get; init; }
        public string Code { get; init; } = string.Empty;
        public string Name { get; init; } = string.Empty;
        public string Criticality { get; init; } = string.Empty;
        public string Source { get; init; } = string.Empty;
    }

    private sealed class PermissionDetailRow
    {
        public Guid Id { get; init; }
        [JsonIgnore]
        public long InternalId { get; init; }
        public string Code { get; init; } = string.Empty;
        public string Name { get; init; } = string.Empty;
        public string Criticality { get; init; } = string.Empty;
        public string Source { get; init; } = string.Empty;
    }
}
