using SATAxis.Application.Abstractions;
using SATAxis.Application.Agile;
using SATAxis.Application.Operations;
using SATAxis.Application.Persistence;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Querying;

namespace SATAxis.Infrastructure.Operations;

internal sealed class CertificationWorkbenchCatalogService
{
    private readonly IApplicationDataSession _db;
    private readonly IAgileGovernanceStore _agile;
    private readonly CertificationWorkbenchExpectedAccessResolver _expectedAccessResolver;

    public CertificationWorkbenchCatalogService(
        IApplicationDataSession db,
        IAgileGovernanceStore agile,
        CertificationWorkbenchExpectedAccessResolver expectedAccessResolver
    )
    {
        _db = db;
        _agile = agile;
        _expectedAccessResolver = expectedAccessResolver;
    }

    public async Task<UseCaseResponse> GetAsync(
        CancellationToken cancellationToken
    )
    {
        var technicalPlatformsRaw = await _db.QueryAll<TechnicalPlatform>()
            .Where(x => !x.IsDeleted)
            .OrderBy(x => x.Name)
            .Take(80)
            .Select(x => new
            {
                x.PublicId,
                x.Id,
                x.Code,
                x.Name,
                x.Type,
                x.Status,
                x.Criticality
            })
            .ToListAsync(cancellationToken);
        var technicalPlatformMap = technicalPlatformsRaw.ToDictionary(
            x => x.Id,
            x => x.PublicId
        );
        var technicalPlatforms = technicalPlatformsRaw
            .Select(x => new
            {
                id = x.PublicId,
                code = x.Code,
                name = x.Name,
                type = x.Type,
                status = x.Status,
                criticality = x.Criticality
            })
            .ToList();

        var applicationsRaw = await _db.QueryAll<BusinessApplication>()
            .Where(x => !x.IsDeleted)
            .OrderBy(x => x.Name)
            .Take(250)
            .Select(x => new
            {
                x.PublicId,
                x.Id,
                x.Code,
                x.Name,
                x.Status,
                x.Criticality
            })
            .ToListAsync(cancellationToken);
        var catalogApplicationIds = applicationsRaw
            .Select(x => x.Id)
            .ToArray();
        var applicationPlatforms = await ApplicationPlatformScopeQuery.From(_db.QueryAll<BusinessApplicationConnector>())
            .Where(x =>
                catalogApplicationIds.Contains(x.BusinessApplicationId))
            .OrderBy(x => x.TechnicalPlatformId)
            .Select(x => new
            {
                x.BusinessApplicationId,
                x.TechnicalPlatformId
            })
            .ToListAsync(cancellationToken);
        var applicationPlatformMap = applicationPlatforms
            .GroupBy(x => x.BusinessApplicationId)
            .ToDictionary(
                x => x.Key,
                x => x.Select(item => item.TechnicalPlatformId)
                    .Distinct()
                    .ToArray()
            );
        var applications = applicationsRaw
            .Select(x =>
            {
                var platformIds = applicationPlatformMap.GetValueOrDefault(x.Id)
                    ?? [];
                var platformPublicIds = platformIds
                    .Where(technicalPlatformMap.ContainsKey)
                    .Select(id => technicalPlatformMap[id])
                    .ToArray();
                return new
                {
                    id = x.PublicId,
                    code = x.Code,
                    name = x.Name,
                    technicalPlatformIds = platformPublicIds,
                    status = x.Status,
                    criticality = x.Criticality
                };
            })
            .ToList();

        var positions = await _db.QueryAll<Position>()
            .Where(x => !x.IsDeleted)
            .OrderBy(x => x.Name)
            .Take(250)
            .Select(x => new
            {
                id = x.PublicId,
                code = x.Code,
                name = x.Name,
                status = x.Status,
                criticality = x.Criticality
            })
            .ToListAsync(cancellationToken);
        var organizationUnitsRaw = await (
            from unit in _db.QueryAll<OrganizationUnit>()
            join unitType in _db.QueryAll<OrganizationUnitType>()
                on unit.OrganizationUnitTypeId equals unitType.Id
            where !unit.IsDeleted
                && !unitType.IsDeleted
            orderby unit.Name
            select new
            {
                unit.PublicId,
                unit.Id,
                unit.Code,
                unit.Name,
                Type = unitType.Name,
                TypeCode = unitType.Code,
                OrganizationUnitTypeId = unitType.PublicId,
                ParentId = unit.ParentOrganizationUnitId,
                unit.Status
            }
        )
            .Take(1000)
            .ToListAsync(cancellationToken);
        var organizationUnitMap = organizationUnitsRaw.ToDictionary(
            x => x.Id,
            x => x.PublicId
        );
        var organizationUnits = organizationUnitsRaw
            .Select(x => new
            {
                id = x.PublicId,
                code = x.Code,
                name = x.Name,
                type = x.Type,
                typeCode = x.TypeCode,
                organizationUnitTypeId = x.OrganizationUnitTypeId,
                parentId = x.ParentId.HasValue
                    && organizationUnitMap.TryGetValue(
                        x.ParentId.Value,
                        out var parentId
                    )
                        ? parentId
                        : (Guid?)null,
                status = x.Status
            })
            .ToList();

        var allowedApplicationIds = applicationsRaw
            .Select(x => x.Id)
            .ToList();
        var rolesRaw = await (
            from role in _db.QueryAll<TechnicalRole>()
            join connector in _db.QueryAll<Connector>()
                on role.ConnectorId equals connector.Id into connectorsForRole
            from connector in connectorsForRole.DefaultIfEmpty()
            where !role.IsDeleted
                && (role.MaterializationMode == TechnicalRoleMaterializationModes.LogicalContainer
                    || connector != null && !connector.IsDeleted
                    && role.BusinessApplicationId.HasValue && allowedApplicationIds.Contains(role.BusinessApplicationId.Value))
            orderby role.Name
            select new
            {
                role.PublicId,
                role.Id,
                role.Code,
                role.Name,
                TechnicalPlatformId = connector == null ? (long?)null : connector.TechnicalConnection.TechnicalPlatformId,
                role.BusinessApplicationId,
                role.MaterializationMode,
                role.Status,
                role.Criticality
            }
        )
            .Take(500)
            .ToListAsync(cancellationToken);
        var appMap = applicationsRaw.ToDictionary(
            x => x.Id,
            x => x.PublicId
        );
        var rolePublicIdMap = rolesRaw.ToDictionary(
            x => x.Id,
            x => x.PublicId
        );
        var roles = rolesRaw
            .Select(x => new
            {
                id = x.PublicId,
                code = x.Code,
                name = x.Name,
                technicalPlatformId = x.TechnicalPlatformId is long rolePlatformId && technicalPlatformMap.TryGetValue(
                    rolePlatformId,
                    out var platformId
                )
                    ? platformId
                    : (Guid?)null,
                businessApplicationId = x.BusinessApplicationId is long roleApplicationId && appMap.TryGetValue(
                    roleApplicationId,
                    out var applicationId
                )
                    ? applicationId
                    : (Guid?)null,
                materializationMode = x.MaterializationMode,
                status = x.Status,
                criticality = x.Criticality
            })
            .ToList();

        var permissionsRaw = await (
            from permission in _db.QueryAll<TechnicalPermission>()
            join connector in _db.QueryAll<Connector>()
                on permission.ConnectorId equals connector.Id
            where !permission.IsDeleted
                && !connector.IsDeleted
                && allowedApplicationIds.Contains(permission.BusinessApplicationId)
            orderby permission.Name
            select new
            {
                permission.PublicId,
                permission.Id,
                permission.Code,
                permission.Name,
                connector.TechnicalConnection.TechnicalPlatformId,
                permission.BusinessApplicationId,
                permission.Status,
                permission.Criticality,
                IsCritical = permission.Criticality == "Critical"
                    || permission.Criticality == "Crítico"
                    || permission.Criticality == "Critico"
            }
        )
            .Take(500)
            .ToListAsync(cancellationToken);
        var permissionPublicIdMap = permissionsRaw.ToDictionary(
            x => x.Id,
            x => x.PublicId
        );
        var permissions = permissionsRaw
            .Select(x => new
            {
                id = x.PublicId,
                code = x.Code,
                name = x.Name,
                technicalPlatformId = technicalPlatformMap.TryGetValue(
                    x.TechnicalPlatformId,
                    out var platformId
                )
                    ? platformId
                    : Guid.Empty,
                businessApplicationId = appMap.TryGetValue(
                    x.BusinessApplicationId,
                    out var applicationId
                )
                    ? applicationId
                    : Guid.Empty,
                status = x.Status,
                criticality = x.Criticality,
                isCritical = x.IsCritical
            })
            .ToList();

        var personsRaw = await _db.QueryAll<Person>()
            .Where(x => !x.IsDeleted)
            .OrderBy(x => x.LastName)
            .ThenBy(x => x.FirstName)
            .Take(500)
            .Select(x => new
            {
                x.PublicId,
                x.Id,
                x.EmployeeNumber,
                Name = x.FirstName + " " + x.LastName,
                DisplayName = x.FirstName + " " + x.LastName,
                x.Email,
                Status = x.EmploymentStatus
            })
            .ToListAsync(cancellationToken);
        var personPublicIdMap = personsRaw.ToDictionary(
            x => x.Id,
            x => x.PublicId
        );
        var persons = personsRaw
            .Select(x => new
            {
                id = x.PublicId,
                employeeNumber = x.EmployeeNumber,
                name = x.Name,
                displayName = x.DisplayName,
                email = x.Email,
                status = x.Status
            })
            .ToList();

        var accountsRaw = await _db.QueryAll<Account>()
            .Where(x => !x.IsDeleted)
            .OrderBy(x => x.Username)
            .Take(350)
            .Select(x => new
            {
                x.PublicId,
                x.Id,
                x.Username,
                x.PersonId,
                x.TechnicalPlatformId,
                x.Status,
                x.AccountType,
                x.IsPrivileged
            })
            .ToListAsync(cancellationToken);
        var missingAccountPersonIds = accountsRaw
            .Where(x =>
                x.PersonId.HasValue
                && !personPublicIdMap.ContainsKey(x.PersonId.Value))
            .Select(x => x.PersonId!.Value)
            .Distinct()
            .ToList();
        if (missingAccountPersonIds.Count > 0)
        {
            var missingAccountPersons = await _db.QueryAll<Person>()
                .Where(x =>
                    !x.IsDeleted
                    && missingAccountPersonIds.Contains(x.Id))
                .Select(x => new
                {
                    x.Id,
                    x.PublicId
                })
                .ToListAsync(cancellationToken);
            foreach (var person in missingAccountPersons)
            {
                personPublicIdMap[person.Id] = person.PublicId;
            }
        }

        var catalogAccountIds = accountsRaw
            .Select(x => x.Id)
            .ToList();
        var catalogApplicationConnectorAccountRecipients = await _db
            .QueryAll<ApplicationConnectorAccountRecipient>()
            .Where(x =>
                !x.IsDeleted
                && catalogAccountIds.Contains(x.AccountTechnicalConnection.AccountId))
            .Select(x => new
            {
                AccountId = x.AccountTechnicalConnection.AccountId,
                BusinessApplicationId = x.BusinessApplicationConnector.BusinessApplicationId
            })
            .ToListAsync(cancellationToken);
        var catalogApplicationIdsByAccount = catalogApplicationConnectorAccountRecipients
            .GroupBy(x => x.AccountId)
            .ToDictionary(
                x => x.Key,
                x => x.Select(link =>
                    appMap.TryGetValue(
                        link.BusinessApplicationId,
                        out var applicationPublicId
                    )
                        ? applicationPublicId
                        : Guid.Empty)
                    .Where(applicationPublicId =>
                        applicationPublicId != Guid.Empty)
                    .Distinct()
                    .ToArray()
            );
        var accounts = accountsRaw
            .Select(x =>
            {
                var businessApplicationIds = catalogApplicationIdsByAccount
                    .GetValueOrDefault(x.Id)
                    ?? Array.Empty<Guid>();
                return new
                {
                    id = x.PublicId,
                    username = x.Username,
                    personId = x.PersonId.HasValue
                        && personPublicIdMap.TryGetValue(
                            x.PersonId.Value,
                            out var personId
                        )
                            ? personId
                            : (Guid?)null,
                    technicalPlatformId = technicalPlatformMap.TryGetValue(
                        x.TechnicalPlatformId,
                        out var platformId
                    )
                        ? platformId
                        : Guid.Empty,
                    businessApplicationId = businessApplicationIds.FirstOrDefault(),
                    businessApplicationIds,
                    status = x.Status,
                    accountType = x.AccountType,
                    isPrivileged = x.IsPrivileged
                };
            })
            .ToList();
        var accountPersonMap = accountsRaw
            .Where(x => x.PersonId.HasValue)
            .ToDictionary(
                x => x.Id,
                x => x.PersonId!.Value
            );
        var rolePersonLinksRaw = await _db.QueryAll<AccountTechnicalRoleAssignment>()
            .Where(x =>
                !x.IsDeleted
                && catalogAccountIds.Contains(x.AccountId))
            .Select(x => new
            {
                x.AccountId,
                x.TechnicalRoleId
            })
            .ToListAsync(cancellationToken);
        var permissionPersonLinksRaw = await _db.QueryAll<AccountTechnicalPermissionAssignment>()
            .Where(x =>
                !x.IsDeleted
                && catalogAccountIds.Contains(x.AccountId))
            .Select(x => new
            {
                x.AccountId,
                x.TechnicalPermissionId
            })
            .ToListAsync(cancellationToken);
        var catalogPersonIds = personsRaw
            .Select(x => x.Id)
            .ToList();
        var expectedTechnicalPersonLinks = await _expectedAccessResolver
            .ResolveLinksForPeopleAsync(
                catalogPersonIds,
                cancellationToken
            );
        var technicalPersonLinksInternal = rolePersonLinksRaw
            .Where(x => accountPersonMap.ContainsKey(x.AccountId))
            .Select(x => new
            {
                personId = accountPersonMap[x.AccountId],
                technicalRoleId = (long?)x.TechnicalRoleId,
                technicalPermissionId = (long?)null
            })
            .Concat(permissionPersonLinksRaw
                .Where(x => accountPersonMap.ContainsKey(x.AccountId))
                .Select(x => new
                {
                    personId = accountPersonMap[x.AccountId],
                    technicalRoleId = (long?)null,
                    technicalPermissionId = (long?)x.TechnicalPermissionId
                }))
            .Concat(expectedTechnicalPersonLinks.Select(x => new
            {
                personId = x.PersonId,
                technicalRoleId = x.TechnicalRoleId,
                technicalPermissionId = x.TechnicalPermissionId
            }))
            .Distinct()
            .ToList();
        var technicalPersonLinks = technicalPersonLinksInternal
            .Select(x => new
            {
                personId = personPublicIdMap.GetValueOrDefault(x.personId),
                technicalRoleId = x.technicalRoleId.HasValue
                    && rolePublicIdMap.TryGetValue(
                        x.technicalRoleId.Value,
                        out var roleId
                    )
                        ? roleId
                        : (Guid?)null,
                technicalPermissionId = x.technicalPermissionId.HasValue
                    && permissionPublicIdMap.TryGetValue(
                        x.technicalPermissionId.Value,
                        out var permissionId
                    )
                        ? permissionId
                        : (Guid?)null
            })
            .Where(x => x.personId != Guid.Empty)
            .ToList();

        var laborRoles = await _db.QueryAll<LaborRole>()
            .OperationallyEffective()
            .OrderBy(x => x.Name)
            .Take(300)
            .Select(x => new
            {
                id = x.PublicId,
                code = x.Code,
                name = x.Name,
                status = x.Status,
                criticality = x.Criticality
            })
            .ToListAsync(cancellationToken);
        var connectorsRaw = await _db.QueryAll<Connector>()
            .Where(x => !x.IsDeleted)
            .OrderBy(x => x.Name)
            .Take(120)
            .Select(x => new
            {
                x.PublicId,
                x.Id,
                x.Code,
                x.Name,
                TechnicalPlatformId = x.TechnicalConnection.TechnicalPlatformId,
                Type = x.TechnicalConnection.Type,
                x.Status,
                x.SupportsRemediation
            })
            .ToListAsync(cancellationToken);
        var connectors = connectorsRaw
            .Select(x => new
            {
                id = x.PublicId,
                code = x.Code,
                name = x.Name,
                technicalPlatformId = technicalPlatformMap.TryGetValue(
                    x.TechnicalPlatformId,
                    out var platformId
                )
                    ? platformId
                    : Guid.Empty,
                status = x.Status,
                type = x.Type,
                supportsRemediation = x.SupportsRemediation
            })
            .ToList();
        var sysUsers = await _db.QueryAll<SysUser>()
            .Where(x => !x.IsDeleted)
            .OrderBy(x => x.DisplayName)
            .Take(150)
            .Select(x => new
            {
                id = x.PublicId,
                username = x.Username,
                name = x.DisplayName,
                email = x.Email,
                status = x.IsActive
                    ? "Active"
                    : "Inactive"
            })
            .ToListAsync(cancellationToken);
        var agileCatalog = await LoadAgileCatalogAsync(cancellationToken);

        return UseCaseResponse.Ok(new
        {
            technicalPlatforms,
            applications,
            organizationUnits,
            positions,
            laborRoles,
            roles,
            permissions,
            persons,
            accounts,
            technicalPersonLinks,
            connectors,
            sysUsers,
            tribes = agileCatalog.Tribes,
            squads = agileCatalog.Squads,
            chapters = agileCatalog.Chapters,
            guilds = agileCatalog.Guilds
        });
    }

    private async Task<CertificationWorkbenchAgileCatalog> LoadAgileCatalogAsync(
        CancellationToken cancellationToken
    )
    {
        var tribes = await _agile.QueryAsync(
            AgileReadModel.CertificationTribes,
            cancellationToken: cancellationToken
        );
        var squads = await _agile.QueryAsync(
            AgileReadModel.CertificationSquads,
            cancellationToken: cancellationToken
        );
        var chapters = await _agile.QueryAsync(
            AgileReadModel.CatalogChapters,
            cancellationToken: cancellationToken
        );
        var guilds = await _agile.QueryAsync(
            AgileReadModel.CatalogGuilds,
            cancellationToken: cancellationToken
        );
        return new CertificationWorkbenchAgileCatalog(
            tribes,
            squads,
            chapters,
            guilds
        );
    }
}
