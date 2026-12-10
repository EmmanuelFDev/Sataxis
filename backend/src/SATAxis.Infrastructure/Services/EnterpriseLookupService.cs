using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Lookups;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Services;

public sealed class EnterpriseLookupService : IEnterpriseLookupService
{
    private readonly SataxisDbContext _db;

    public EnterpriseLookupService(
        SataxisDbContext db
    )
    {
        _db = db;
    }

    public async Task<PagedResult<EnterpriseLookupItem>> SearchByPublicIdsAsync(
        string kind,
        string? search,
        int page,
        int pageSize,
        IReadOnlyCollection<Guid>? restrictIds = null,
        CancellationToken cancellationToken = default,
        Guid? technicalPlatformId = null,
        Guid? businessApplicationId = null
    )
    {
        var internalIds = await ResolvePublicIdsAsync(kind, restrictIds, cancellationToken);
        long? internalTechnicalPlatformId = technicalPlatformId.HasValue
            ? await ResolveRequiredInternalIdAsync<TechnicalPlatform>(technicalPlatformId.Value, "Plataforma Técnica", cancellationToken)
            : null;
        long? internalBusinessApplicationId = businessApplicationId.HasValue
            ? await ResolveRequiredInternalIdAsync<BusinessApplication>(businessApplicationId.Value, "Aplicación", cancellationToken)
            : null;
        return await SearchByInternalIdsAsync(
            kind,
            search,
            page,
            pageSize,
            internalIds,
            cancellationToken,
            internalTechnicalPlatformId,
            internalBusinessApplicationId);
    }

    public async Task<IReadOnlyList<EnterpriseLookupItem>> GetByPublicIdsAsync(
        string kind,
        IReadOnlyCollection<Guid> ids,
        CancellationToken cancellationToken = default,
        bool activeOnly = false
    )
    {
        var normalized = ids.Where(id => id != Guid.Empty).Distinct().Take(500).ToArray();
        if (normalized.Length == 0)
        {
            return Array.Empty<EnterpriseLookupItem>();
        }
        var internalIds = await ResolvePublicIdsAsync(kind, normalized, cancellationToken);
        var page = await SearchByInternalIdsAsync(kind, null, 1, internalIds.Length, internalIds, cancellationToken, activeOnly: activeOnly);
        return page.Items.OrderBy(item => Array.IndexOf(normalized, item.Id)).ToArray();
    }

    public async Task<PagedResult<EnterpriseLookupItem>> SearchByInternalIdsAsync(
        string kind,
        string? search,
        int page,
        int pageSize,
        IReadOnlyCollection<long>? internalRestrictIds = null,
        CancellationToken cancellationToken = default,
        long? internalTechnicalPlatformId = null,
        long? internalBusinessApplicationId = null,
        bool activeOnly = false
    )
    {
        page = page <= 0 ? 1 : page;
        var normalized = EnterpriseLookupKind.Normalize(kind);
        var term = search?.Trim() ?? string.Empty;
        var ids = (internalRestrictIds ?? Array.Empty<long>()).Where(x => x > 0).Distinct().Take(500).ToArray();
        pageSize = Math.Clamp(pageSize <= 0 ? 30 : pageSize, 1, ids.Length > 0 ? 500 : 100);

        if (normalized.StartsWith("agile-", StringComparison.OrdinalIgnoreCase))
        {
            return await SearchAgileAsync(normalized, term, page, pageSize, ids, cancellationToken, activeOnly);
        }

        IQueryable<EnterpriseLookupItem> query = normalized switch
        {
            "companies" => CompanyQuery(term, ids),
            "persons" => PersonQuery(term, ids, activeOnly),
            "accounts" => AccountQuery(term, ids, activeOnly),
            "organization-units" => OrganizationUnitQuery(term, ids, activeOnly),
            "costcenters" => CostCenterQuery(term, ids, activeOnly),
            "positions" => PositionQuery(term, ids, activeOnly),
            "laborroles" => LaborRoleQuery(term, ids),
            "roles" => RoleQuery(term, ids, activeOnly),
            "permissions" => PermissionQuery(term, ids, activeOnly),
            "technicalaccessresources" => TechnicalAccessResourceQuery(term, ids),
            "technicalplatforms" => TechnicalPlatformQuery(term, ids, activeOnly),
            "applications" => ApplicationQuery(term, ids, internalTechnicalPlatformId, activeOnly),
            "connectors" => ConnectorQuery(term, ids, internalTechnicalPlatformId, internalBusinessApplicationId, activeOnly),
            _ => throw new InvalidOperationException($"El catálogo '{kind}' no está soportado.")
        };

        var total = await query.CountAsync(cancellationToken);
        // Cada catálogo ordena su entidad origen antes de proyectar el record.
        // SQL Server/EF Core no debe ordenar sobre el constructor del record
        // EnterpriseLookupItem, porque esa composición puede quedar fuera del
        // árbol traducible y producir InvalidOperationException en runtime.
        var items = await query
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);
        return new PagedResult<EnterpriseLookupItem>(items, total, page, pageSize);
    }

    public async Task<IReadOnlyList<EnterpriseLookupItem>> GetByInternalIdsAsync(
        string kind,
        IReadOnlyCollection<long> internalIds,
        CancellationToken cancellationToken = default,
        bool activeOnly = false
    )
    {
        var normalizedIds = internalIds.Where(x => x > 0).Distinct().Take(500).ToArray();
        if (normalizedIds.Length == 0)
        {
            return Array.Empty<EnterpriseLookupItem>();
        }
        var page = await SearchByInternalIdsAsync(kind, null, 1, normalizedIds.Length, normalizedIds, cancellationToken, activeOnly: activeOnly);
        return page.Items.OrderBy(x => Array.IndexOf(normalizedIds, x.InternalId)).ToArray();
    }

    private IQueryable<EnterpriseLookupItem> CompanyQuery(
        string term,
        long[] ids
    )
    {
        var query = _db.Companies.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && !x.CreationPending);
        if (ids.Length > 0)
        {
            query = query.Where(x => ids.Contains(x.Id));
        }
        if (term.Length > 0)
        {
            query = SqlServerTextSearch.WhereContains(query, term, _db.Database.IsSqlServer(),
                x => x.Code, x => x.Name, x => x.LegalName, x => x.Description);
        }
        return query.OrderBy(x => x.Name).ThenBy(x => x.Code).ThenBy(x => x.Id)
            .Select(x => new EnterpriseLookupItem(
                x.Id,
                x.PublicId,
                x.Code,
                x.Name,
                "Empresa",
                x.Description,
                "Activo",
                "Company",
                null,
                null,
                null,
                null));
    }

    private IQueryable<EnterpriseLookupItem> PersonQuery(
        string term,
        long[] ids,
        bool activeOnly
    )
    {
        var formalAssignments =
            from assignment in _db.PersonOrganizationalAssignments.AsNoTracking().IgnoreQueryFilters().OperationallyEffectiveAt(_db, DateTimeOffset.UtcNow)
            join pair in _db.OrganizationUnitPositions.AsNoTracking().IgnoreQueryFilters() on assignment.OrganizationUnitPositionId equals pair.Id
            join unit in _db.OrganizationUnits.AsNoTracking().IgnoreQueryFilters() on pair.OrganizationUnitId equals unit.Id
            join position in _db.Positions.AsNoTracking().IgnoreQueryFilters() on pair.PositionId equals position.Id
            where !pair.IsDeleted && !unit.IsDeleted && !position.IsDeleted && assignment.IsPrimary
            select new { assignment.PersonId, UnitName = unit.Name, PositionName = position.Name };
        var query = from person in _db.Persons.AsNoTracking().IgnoreQueryFilters().Where(person => !person.CreationPending)
                    join formal in formalAssignments on person.Id equals formal.PersonId into formalRows
                    from formal in formalRows.DefaultIfEmpty()
                    where !person.IsDeleted
                    select new
                    {
                        person,
                        PositionName = (string?)formal.PositionName,
                        UnitName = (string?)formal.UnitName
                    };
        if (ids.Length > 0)
        {
            query = query.Where(x => ids.Contains(x.person.Id));
        }
        if (activeOnly)
        {
            query = query.Where(x => x.person.EmploymentStatus == "Active" || x.person.EmploymentStatus == "Activo" || x.person.EmploymentStatus == "");
        }
        if (term.Length > 0)
        {
            query = SqlServerTextSearch.WhereContains(query, term, _db.Database.IsSqlServer(),
                x => x.person.FirstName, x => x.person.LastName,
                x => x.person.FirstName + " " + x.person.LastName,
                x => x.person.LastName + " " + x.person.FirstName,
                x => x.person.Email, x => x.person.EmployeeNumber, x => x.PositionName, x => x.UnitName);
        }
        return query.OrderBy(x => x.person.LastName).ThenBy(x => x.person.FirstName).ThenBy(x => x.person.EmployeeNumber).ThenBy(x => x.person.Id).Select(x => new EnterpriseLookupItem(
            x.person.Id,
            x.person.PublicId,
            x.person.EmployeeNumber,
            (x.person.FirstName + " " + x.person.LastName).Trim(),
            x.person.Email,
            ((x.PositionName ?? "Sin posición")
             + " · " + (x.UnitName ?? "Sin unidad organizativa")),
            x.person.EmploymentStatus,
            "Person",
            null,
            null,
            null,
            x.person.Id)
        {
            PersonId = x.person.PublicId
        });
    }

    private IQueryable<EnterpriseLookupItem> AccountQuery(
        string term,
        long[] ids,
        bool activeOnly
    )
    {
        var query = from account in _db.Accounts.AsNoTracking().IgnoreQueryFilters()
                    join person in _db.Persons.AsNoTracking().IgnoreQueryFilters() on account.PersonId equals person.Id into persons
                    from person in persons.DefaultIfEmpty()
                    join technicalPlatform in _db.TechnicalPlatforms.AsNoTracking().IgnoreQueryFilters() on account.TechnicalPlatformId equals technicalPlatform.Id into technicalPlatforms
                    from technicalPlatform in technicalPlatforms.DefaultIfEmpty()
                    where !account.IsDeleted
                    select new { account, person, technicalPlatform };
        if (ids.Length > 0)
        {
            query = query.Where(x => ids.Contains(x.account.Id));
        }
        if (activeOnly)
        {
            query = query.Where(x => x.account.Status == "Active" || x.account.Status == "Activo" || x.account.Status == "");
        }
        if (term.Length > 0)
        {
            var directMatches = SqlServerTextSearch.WhereContains(query, term, _db.Database.IsSqlServer(),
                x => x.account.Username, x => x.account.Domain,
                x => x.person == null ? null : x.person.EmployeeNumber,
                x => x.person == null ? null : x.person.FirstName,
                x => x.person == null ? null : x.person.LastName,
                x => x.person == null ? null : x.person.FirstName + " " + x.person.LastName,
                x => x.person == null ? null : x.person.LastName + " " + x.person.FirstName,
                x => x.technicalPlatform == null ? null : x.technicalPlatform.Name)
                .Select(x => x.account.Id);
            var applicationRecipients =
                from relation in _db.ApplicationConnectorAccountRecipients.AsNoTracking().IgnoreQueryFilters()
                join application in _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters()
                    on relation.BusinessApplicationConnector.BusinessApplicationId equals application.Id
                where !relation.IsDeleted && !application.IsDeleted
                select new { relation.AccountTechnicalConnection.AccountId, application.Name };
            var applicationMatches = SqlServerTextSearch.WhereContains(
                    applicationRecipients, term, _db.Database.IsSqlServer(), x => x.Name)
                .Select(x => x.AccountId);
            query = query.Where(x => directMatches.Concat(applicationMatches).Contains(x.account.Id));
        }
        return query.OrderBy(x => x.account.Username).ThenBy(x => x.account.Id).Select(x => new EnterpriseLookupItem(
            x.account.Id,
            x.account.PublicId,
            x.account.Username,
            x.account.Username,
            (x.account.Domain ?? string.Empty) + (x.account.IsPrivileged ? " · Privilegiada" : string.Empty),
            (x.person == null ? "Sin identidad vinculada" : (x.person.FirstName + " " + x.person.LastName).Trim())
            + " · " + (x.technicalPlatform == null ? "Sin plataforma técnica" : x.technicalPlatform.Name)
            + (_db.ApplicationConnectorAccountRecipients.AsNoTracking().IgnoreQueryFilters().Any(relation =>
                !relation.IsDeleted && relation.AccountTechnicalConnection.AccountId == x.account.Id) ? " · Con aplicaciones asociadas" : string.Empty),
            x.account.Status,
            "Account",
            null,
            x.account.TechnicalPlatformId,
            null,
            x.account.PersonId)
        {
            TechnicalPlatformId = x.technicalPlatform == null ? null : x.technicalPlatform.PublicId,
            PersonId = x.person == null ? null : x.person.PublicId
        });
    }

    private IQueryable<EnterpriseLookupItem> OrganizationUnitQuery(
        string term,
        long[] ids,
        bool activeOnly
    )
    {
        var query = from unit in _db.OrganizationUnits.AsNoTracking().IgnoreQueryFilters()
                    join unitType in _db.OrganizationUnitTypes.AsNoTracking().IgnoreQueryFilters() on unit.OrganizationUnitTypeId equals unitType.Id
                    join parent in _db.OrganizationUnits.AsNoTracking().IgnoreQueryFilters() on unit.ParentOrganizationUnitId equals (long?)parent.Id into parents
                    from parent in parents.DefaultIfEmpty()
                    where !unit.IsDeleted && !unitType.IsDeleted
                    select new { unit, unitType, parent };
        if (ids.Length > 0)
        {
            query = query.Where(x => ids.Contains(x.unit.Id));
        }
        if (activeOnly)
        {
            query = query.Where(x => x.unit.Status == "Active" || x.unit.Status == "Activo" || x.unit.Status == "");
        }
        if (term.Length > 0)
        {
            query = SqlServerTextSearch.WhereContains(query, term, _db.Database.IsSqlServer(),
                x => x.unit.Code, x => x.unit.Name, x => x.unitType.Name);
        }
        return query.OrderBy(x => x.unit.Name).ThenBy(x => x.unit.Code).ThenBy(x => x.unit.Id).Select(x => new EnterpriseLookupItem(
            x.unit.Id,
            x.unit.PublicId,
            x.unit.Code,
            x.unit.Name,
            x.unitType.Name,
            x.unit.Description,
            x.unit.Status,
            "OrganizationUnit",
            x.unit.ParentOrganizationUnitId,
            null,
            null,
            null)
        {
            ParentId = x.parent == null ? null : x.parent.PublicId
        });
    }

    private IQueryable<EnterpriseLookupItem> CostCenterQuery(
        string term,
        long[] ids,
        bool activeOnly
    )
    {
        var query = from costCenter in _db.CostCenters.AsNoTracking().IgnoreQueryFilters()
                    join company in _db.Companies.AsNoTracking().IgnoreQueryFilters() on costCenter.CompanyId equals company.Id into companies
                    from company in companies.DefaultIfEmpty()
                    where !costCenter.IsDeleted
                    select new { costCenter, company };
        if (ids.Length > 0)
        {
            query = query.Where(x => ids.Contains(x.costCenter.Id));
        }
        if (activeOnly)
        {
            query = query.Where(x => x.costCenter.Status == "Active" || x.costCenter.Status == "Activo" || x.costCenter.Status == "");
        }
        if (term.Length > 0)
        {
            query = SqlServerTextSearch.WhereContains(query, term, _db.Database.IsSqlServer(),
                x => x.costCenter.Code, x => x.costCenter.Name);
        }
        return query.OrderBy(x => x.costCenter.Name).ThenBy(x => x.costCenter.Code).ThenBy(x => x.costCenter.Id)
            .Select(x => new EnterpriseLookupItem(
                x.costCenter.Id,
                x.costCenter.PublicId,
                x.costCenter.Code,
                x.costCenter.Name,
                "Centro de costo",
                string.Empty,
                x.costCenter.Status,
                "CostCenter",
                x.costCenter.CompanyId,
                null,
                null,
                null)
            {
                ParentId = x.company == null ? null : x.company.PublicId
            });
    }

    private IQueryable<EnterpriseLookupItem> PositionQuery(
        string term,
        long[] ids,
        bool activeOnly
    )
    {
        var query = _db.Positions.AsNoTracking().IgnoreQueryFilters().Where(x => !x.IsDeleted);
        if (ids.Length > 0)
        {
            query = query.Where(x => ids.Contains(x.Id));
        }
        if (activeOnly)
        {
            query = query.Where(x => x.Status == "Active" || x.Status == "Activo" || x.Status == "");
        }
        if (term.Length > 0)
        {
            query = SqlServerTextSearch.WhereContains(query, term, _db.Database.IsSqlServer(),
                x => x.Code, x => x.Name, x => x.Description);
        }
        return query.OrderBy(x => x.Name).ThenBy(x => x.Code).ThenBy(x => x.Id).Select(x => new EnterpriseLookupItem(
            x.Id,
            x.PublicId,
            x.Code,
            x.Name,
            x.Criticality,
            x.Description,
            x.Status,
            "Position",
            null,
            null,
            null,
            null));
    }

    private IQueryable<EnterpriseLookupItem> LaborRoleQuery(
        string term,
        long[] ids
    )
    {
        var query = _db.LaborRoles.AsNoTracking().IgnoreQueryFilters().OperationallyEffective();
        if (ids.Length > 0)
        {
            query = query.Where(x => ids.Contains(x.Id));
        }
        if (term.Length > 0)
        {
            query = SqlServerTextSearch.WhereContains(query, term, _db.Database.IsSqlServer(),
                x => x.Code, x => x.Name, x => x.Description);
        }
        return query.OrderBy(x => x.Name).ThenBy(x => x.Code).ThenBy(x => x.Id)
            .Select(x => new EnterpriseLookupItem(x.Id, x.PublicId, x.Code, x.Name, x.Criticality, x.Description, x.Status, "LaborRole", null, null, null, null));
    }

    private IQueryable<EnterpriseLookupItem> RoleQuery(
        string term,
        long[] ids,
        bool activeOnly
    )
    {
        var query = from role in _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
                    join app in _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters() on role.BusinessApplicationId equals app.Id into apps
                    from app in apps.DefaultIfEmpty()
                    join connector in _db.Connectors.AsNoTracking().IgnoreQueryFilters() on role.ConnectorId equals connector.Id into connectors
                    from connector in connectors.DefaultIfEmpty()
                    join technicalPlatform in _db.TechnicalPlatforms.AsNoTracking().IgnoreQueryFilters() on connector.TechnicalConnection.TechnicalPlatformId equals technicalPlatform.Id into technicalPlatforms
                    from technicalPlatform in technicalPlatforms.DefaultIfEmpty()
                    where !role.IsDeleted
                    select new { role, technicalPlatform, app, connector };
        if (ids.Length > 0)
        {
            query = query.Where(x => ids.Contains(x.role.Id));
        }
        if (activeOnly)
            query = query.Where(x => x.role.Status == "Active");
        else if (ids.Length == 0)
            query = query.Where(x => x.role.Status == "Active" || x.role.Status == "Activo" || x.role.Status == "");
        if (term.Length > 0)
        {
            query = SqlServerTextSearch.WhereContains(query, term, _db.Database.IsSqlServer(),
                x => x.role.Code, x => x.role.Name, x => x.role.Description,
                x => x.technicalPlatform == null ? null : x.technicalPlatform.Name,
                x => x.app == null ? null : x.app.Name,
                x => x.connector == null ? null : x.connector.Name);
        }
        return query.OrderBy(x => x.role.Name).ThenBy(x => x.role.Code).ThenBy(x => x.role.Id).Select(x => new EnterpriseLookupItem(
            x.role.Id, x.role.PublicId, x.role.Code, x.role.Name,
            (x.role.MaterializationMode == TechnicalRoleMaterializationModes.LogicalContainer ? "Contenedor global"
                : x.app == null ? (x.technicalPlatform == null ? string.Empty : x.technicalPlatform.Name) : x.app.Name)
            + (x.connector == null ? string.Empty : " · " + x.connector.Name),
            x.role.Description, x.role.Status, "TechnicalRole", null, x.technicalPlatform == null ? null : x.technicalPlatform.Id, x.role.BusinessApplicationId, null)
        {
            TechnicalPlatformId = x.technicalPlatform == null ? null : x.technicalPlatform.PublicId,
            BusinessApplicationId = x.app == null ? null : x.app.PublicId
        });
    }

    private IQueryable<EnterpriseLookupItem> PermissionQuery(
        string term,
        long[] ids,
        bool activeOnly
    )
    {
        var query = from permission in _db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters()
                    join connector in _db.Connectors.AsNoTracking().IgnoreQueryFilters() on permission.ConnectorId equals connector.Id
                    join technicalPlatform in _db.TechnicalPlatforms.AsNoTracking().IgnoreQueryFilters() on connector.TechnicalConnection.TechnicalPlatformId equals technicalPlatform.Id into technicalPlatforms
                    from technicalPlatform in technicalPlatforms.DefaultIfEmpty()
                    join app in _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters() on permission.BusinessApplicationId equals app.Id into apps
                    from app in apps.DefaultIfEmpty()
                    join resource in _db.TechnicalAccessResources.AsNoTracking().IgnoreQueryFilters() on permission.TechnicalAccessResourceId equals resource.Id into resources
                    from resource in resources.DefaultIfEmpty()
                    where !permission.IsDeleted && !connector.IsDeleted
                    select new { permission, technicalPlatform, app, connector, resource };
        if (ids.Length > 0)
        {
            query = query.Where(x => ids.Contains(x.permission.Id));
        }
        if (activeOnly)
            query = query.Where(x => x.permission.Status == "Active");
        else if (ids.Length == 0)
            query = query.Where(x => x.permission.Status == "Active" || x.permission.Status == "Activo" || x.permission.Status == "");
        if (term.Length > 0)
        {
            query = SqlServerTextSearch.WhereContains(query, term, _db.Database.IsSqlServer(),
                x => x.permission.Code, x => x.permission.Name, x => x.permission.Description,
                x => x.resource == null ? null : x.resource.ExternalReference,
                x => x.resource == null ? null : x.resource.ResourcePath,
                x => x.technicalPlatform == null ? null : x.technicalPlatform.Name,
                x => x.app == null ? null : x.app.Name,
                x => x.connector == null ? null : x.connector.Name);
        }
        return query.OrderBy(x => x.permission.Name)
            .ThenBy(x => x.permission.Code)
            .ThenBy(x => x.permission.Id)
            .Select(x => new EnterpriseLookupItem(
                x.permission.Id,
                x.permission.PublicId,
                x.permission.Code,
                x.permission.Name,
                (x.app == null ? (x.technicalPlatform == null ? string.Empty : x.technicalPlatform.Name) : x.app.Name)
                + (x.connector == null ? string.Empty : " · " + x.connector.Name),
                x.permission.Description,
                x.permission.Status,
                "TechnicalPermission",
                null,
                x.connector!.TechnicalConnection.TechnicalPlatformId,
                x.permission.BusinessApplicationId,
                null)
            {
                TechnicalPlatformId = x.technicalPlatform == null ? null : x.technicalPlatform.PublicId,
                BusinessApplicationId = x.app == null ? null : x.app.PublicId
            });
    }

    private IQueryable<EnterpriseLookupItem> TechnicalPlatformQuery(
        string term,
        long[] ids,
        bool activeOnly
    )
    {
        var query = _db.TechnicalPlatforms.AsNoTracking().IgnoreQueryFilters().Where(x => !x.IsDeleted && !x.CreationPending);
        if (ids.Length > 0)
        {
            query = query.Where(x => ids.Contains(x.Id));
        }
        if (activeOnly)
        {
            query = query.Where(x => x.Status == "Active" || x.Status == "Activo" || x.Status == "");
        }
        if (term.Length > 0)
        {
            query = SqlServerTextSearch.WhereContains(query, term, _db.Database.IsSqlServer(),
                x => x.Code, x => x.Name, x => x.Description, x => x.Type);
        }
        return query.OrderBy(x => x.Name).ThenBy(x => x.Code).ThenBy(x => x.Id).Select(x => new EnterpriseLookupItem(
            x.Id,
            x.PublicId,
            x.Code,
            x.Name,
            x.Type + " · " + x.Environment,
            x.Description,
            x.Status,
            "TechnicalPlatform",
            null,
            x.Id,
            null,
            null)
        {
            TechnicalPlatformId = x.PublicId
        });
    }

    private IQueryable<EnterpriseLookupItem> TechnicalAccessResourceQuery(
        string term,
        long[] ids
    )
    {
         var query = from resource in _db.TechnicalAccessResources.AsNoTracking().IgnoreQueryFilters()
                     join technicalConnection in _db.TechnicalConnections.AsNoTracking().IgnoreQueryFilters() on resource.TechnicalConnectionId equals technicalConnection.Id
                     join technicalPlatform in _db.TechnicalPlatforms.AsNoTracking().IgnoreQueryFilters() on technicalConnection.TechnicalPlatformId equals technicalPlatform.Id into technicalPlatforms
                    from technicalPlatform in technicalPlatforms.DefaultIfEmpty()
                    join app in _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters() on resource.BusinessApplicationId equals app.Id into apps
                    from app in apps.DefaultIfEmpty()
                    join parent in _db.TechnicalAccessResources.AsNoTracking().IgnoreQueryFilters() on resource.ParentTechnicalAccessResourceId equals (long?)parent.Id into parents
                    from parent in parents.DefaultIfEmpty()
                    where !resource.IsDeleted
                     select new { resource, technicalConnection, technicalPlatform, app, parent };
        if (ids.Length > 0)
        {
            query = query.Where(x => ids.Contains(x.resource.Id));
        }
        if (term.Length > 0)
        {
            query = SqlServerTextSearch.WhereContains(query, term, _db.Database.IsSqlServer(),
                x => x.resource.Code, x => x.resource.ExternalReference, x => x.resource.ExternalScope,
                x => x.resource.ResourcePath,
                x => x.technicalPlatform == null ? null : x.technicalPlatform.Name,
                x => x.app == null ? null : x.app.Name);
        }
        return query.OrderBy(x => x.resource.ExternalReference).ThenBy(x => x.resource.Code).ThenBy(x => x.resource.Id).Select(x => new EnterpriseLookupItem(
            x.resource.Id, x.resource.PublicId, x.resource.Code, x.resource.ExternalReference != "" ? x.resource.ExternalReference : x.resource.Code,
            (x.app == null ? (x.technicalPlatform == null ? string.Empty : x.technicalPlatform.Name) : x.app.Name)
            + (string.IsNullOrWhiteSpace(x.resource.ExternalScope) ? string.Empty : " · " + x.resource.ExternalScope),
            string.Empty, "Active", "TechnicalAccessResource", x.resource.ParentTechnicalAccessResourceId,
             x.technicalConnection.TechnicalPlatformId, x.resource.BusinessApplicationId, null)
        {
            ParentId = x.parent == null ? null : x.parent.PublicId,
            TechnicalPlatformId = x.technicalPlatform == null ? null : x.technicalPlatform.PublicId,
            BusinessApplicationId = x.app == null ? null : x.app.PublicId
        });
    }

    private IQueryable<EnterpriseLookupItem> ApplicationQuery(
        string term,
        long[] ids,
        long? technicalPlatformId,
        bool activeOnly
    )
    {
        var query = from app in _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters()
                    from technicalPlatform in _db.TechnicalPlatforms.AsNoTracking().IgnoreQueryFilters()
                        .Where(platform => technicalPlatformId.HasValue && platform.Id == technicalPlatformId.Value && !platform.IsDeleted)
                        .DefaultIfEmpty()
                    where !app.IsDeleted && !app.CreationPending
                    select new { app, technicalPlatform };
        if (ids.Length > 0)
        {
            query = query.Where(x => ids.Contains(x.app.Id));
        }
        if (activeOnly)
        {
            query = query.Where(x => x.app.Status == "Active" || x.app.Status == "Activo" || x.app.Status == "");
        }
        if (technicalPlatformId is > 0)
        {
            var platformId = technicalPlatformId.Value;
            query = query.Where(x => ApplicationPlatformScopeQuery.From(_db.BusinessApplicationConnectors.AsNoTracking().IgnoreQueryFilters())
                .Any(relation => relation.BusinessApplicationId == x.app.Id
                                 && relation.TechnicalPlatformId == platformId));
        }
        if (term.Length > 0)
        {
            query = SqlServerTextSearch.WhereContains(query, term, _db.Database.IsSqlServer(),
                x => x.app.Code, x => x.app.Name, x => x.app.Description,
                x => x.technicalPlatform == null ? null : x.technicalPlatform.Name);
        }
        return query.OrderBy(x => x.app.Name).ThenBy(x => x.app.Code).ThenBy(x => x.app.Id).Select(x => new EnterpriseLookupItem(
            x.app.Id,
            x.app.PublicId,
            x.app.Code,
            x.app.Name,
            x.technicalPlatform == null ? string.Empty : x.technicalPlatform.Name,
            x.app.Description,
            x.app.Status,
            "Application",
            null,
            x.technicalPlatform == null ? null : x.technicalPlatform.Id,
            x.app.Id,
            null)
        {
            TechnicalPlatformId = x.technicalPlatform == null ? null : x.technicalPlatform.PublicId,
            BusinessApplicationId = x.app.PublicId
        });
    }

    private IQueryable<EnterpriseLookupItem> ConnectorQuery(
        string term,
        long[] ids,
        long? technicalPlatformId,
        long? businessApplicationId,
        bool activeOnly
    )
    {
        var query = from connector in _db.Connectors.AsNoTracking().IgnoreQueryFilters()
                    join technicalPlatform in _db.TechnicalPlatforms.AsNoTracking().IgnoreQueryFilters() on connector.TechnicalConnection.TechnicalPlatformId equals technicalPlatform.Id into technicalPlatforms
                    from technicalPlatform in technicalPlatforms.DefaultIfEmpty()
                    where !connector.IsDeleted
                    select new { connector, technicalPlatform };
        if (ids.Length > 0)
        {
            query = query.Where(x => ids.Contains(x.connector.Id));
        }
        if (activeOnly)
        {
            query = query.Where(x => x.connector.Status == "Active" || x.connector.Status == "Activo" || x.connector.Status == "");
        }
        if (technicalPlatformId is > 0)
        {
            var platformId = technicalPlatformId.Value;
            query = query.Where(x => x.connector.TechnicalConnection.TechnicalPlatformId == platformId);
        }
        if (businessApplicationId is > 0)
        {
            var applicationId = businessApplicationId.Value;
            query = query.Where(x => _db.BusinessApplicationConnectors.AsNoTracking().IgnoreQueryFilters()
                .Any(relation => !relation.IsDeleted
                                 && relation.BusinessApplicationId == applicationId
                                 && relation.ConnectorId == x.connector.Id));
        }
        if (term.Length > 0)
        {
            query = SqlServerTextSearch.WhereContains(query, term, _db.Database.IsSqlServer(),
                x => x.connector.Code, x => x.connector.Name, x => x.connector.TechnicalConnection.Type,
                x => x.technicalPlatform == null ? null : x.technicalPlatform.Name);
        }
        return query.OrderBy(x => x.connector.Name).ThenBy(x => x.connector.Code).ThenBy(x => x.connector.Id).Select(x => new EnterpriseLookupItem(
            x.connector.Id,
            x.connector.PublicId,
            x.connector.Code,
            x.connector.Name,
            x.connector.TechnicalConnection.Type,
            x.technicalPlatform == null ? x.connector.Description : x.technicalPlatform.Name + " · " + x.connector.Description,
            x.connector.Status,
            "Connector",
            null,
            x.connector.TechnicalConnection.TechnicalPlatformId,
            null,
            null)
        {
            TechnicalPlatformId = x.technicalPlatform == null ? null : x.technicalPlatform.PublicId
        });
    }


    private async Task<PagedResult<EnterpriseLookupItem>> SearchAgileAsync(
        string normalized,
        string term,
        int page,
        int pageSize,
        IReadOnlyCollection<long> restrictIds,
        CancellationToken cancellationToken,
        bool activeOnly
    )
    {
        var (table, kind, joins, secondary, description, parent, parentPublic) = normalized switch
        {
            "agile-tribes" => (
                "AgileTribe", "AgileTribe",
                "LEFT JOIN sataxis.Person p ON p.Id=s.TribeOwnerPersonId AND p.IsDeleted=0",
                "COALESCE(NULLIF(LTRIM(RTRIM(p.FirstName+N' '+p.LastName)),N''),s.TribeOwnerDisplayName,N'Responsable no asignado')",
                "COALESCE(s.Description,N'')",
                "CAST(NULL AS bigint)",
                "CAST(NULL AS uniqueidentifier)"),
            "agile-squads" => (
                "AgileSquad", "AgileSquad",
                "LEFT JOIN sataxis.AgileTribe t ON t.Id=s.TribeId AND t.IsDeleted=0 LEFT JOIN sataxis.Person p ON p.Id=s.ProductOwnerPersonId AND p.IsDeleted=0",
                "COALESCE(t.Name,N'Sin Tribe')+N' · '+COALESCE(NULLIF(LTRIM(RTRIM(p.FirstName+N' '+p.LastName)),N''),s.ProductOwnerDisplayName,N'Responsable no asignado')",
                "COALESCE(s.Objective,N'')",
                "s.TribeId",
                "t.PublicId"),
            "agile-chapters" => (
                "AgileChapter", "AgileChapter",
                "LEFT JOIN sataxis.Person p ON p.Id=s.ChapterLeadPersonId AND p.IsDeleted=0",
                "COALESCE(NULLIF(LTRIM(RTRIM(p.FirstName+N' '+p.LastName)),N''),s.ChapterLeadDisplayName,N'Responsable no asignado')",
                "COALESCE(s.Description,N'')",
                "CAST(NULL AS bigint)",
                "CAST(NULL AS uniqueidentifier)"),
            "agile-guilds" => (
                "AgileGuild", "AgileGuild",
                "LEFT JOIN sataxis.Person p ON p.Id=s.CommunityLeadPersonId AND p.IsDeleted=0",
                "COALESCE(NULLIF(LTRIM(RTRIM(p.FirstName+N' '+p.LastName)),N''),s.CommunityLeadDisplayName,N'Responsable no asignado')",
                "COALESCE(s.Description,N'')",
                "CAST(NULL AS bigint)",
                "CAST(NULL AS uniqueidentifier)"),
            "agile-roles" => (
                "AgileRole", "AgileRole",
                string.Empty,
                "N'Rol Agile'",
                "COALESCE(s.Description,N'')",
                "CAST(NULL AS bigint)",
                "CAST(NULL AS uniqueidentifier)"),
            _ => throw new InvalidOperationException($"El catálogo '{normalized}' no está soportado.")
        };

        var idFilter = restrictIds.Count == 0
            ? string.Empty
            : $" AND s.Id IN ({string.Join(',', restrictIds.Where(x => x > 0).Distinct())})";
        const string activeStatus = "s.Status IN (N'',N'Activo',N'Active',N'Pendiente de baja',N'Baja fallida')";
        const string structureValidity = "(s.StartDate IS NULL OR s.StartDate<=@effectiveAt) AND (s.EndDate IS NULL OR s.EndDate>@effectiveAt)";
        var activeFilter = activeOnly
            ? normalized switch
            {
                "agile-tribes" => $" AND {activeStatus} AND {structureValidity}",
                "agile-squads" => $" AND {activeStatus} AND {structureValidity} AND t.Id IS NOT NULL"
                    + " AND t.Status IN (N'',N'Activo',N'Active',N'Pendiente de baja',N'Baja fallida')"
                    + " AND (t.StartDate IS NULL OR t.StartDate<=@effectiveAt) AND (t.EndDate IS NULL OR t.EndDate>@effectiveAt)",
                "agile-roles" => $" AND {activeStatus} AND (s.ValidFrom IS NULL OR s.ValidFrom<=@effectiveAt) AND (s.ValidTo IS NULL OR s.ValidTo>@effectiveAt)",
                _ => $" AND {activeStatus}"
            }
            : string.Empty;
        var where = $"s.IsDeleted=0{idFilter}{activeFilter} AND (@search=N'' OR s.Code COLLATE Modern_Spanish_100_CI_AI LIKE N'%' + @search + N'%' OR s.Name COLLATE Modern_Spanish_100_CI_AI LIKE N'%' + @search + N'%' OR ({description}) COLLATE Modern_Spanish_100_CI_AI LIKE N'%' + @search + N'%')";
        var parameters = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["@search"] = term,
            ["@offset"] = (page - 1) * pageSize,
            ["@take"] = pageSize,
            ["@effectiveAt"] = DateTimeOffset.UtcNow
        };
        var total = await AgileRawSqlStore.ScalarLongAsync(
            _db,
            $"SELECT COUNT_BIG(1) FROM sataxis.{table} s {joins} WHERE {where};",
            cancellationToken,
            parameters);
        var rows = await AgileRawSqlStore.QueryAsync(
            _db,
            $"""
SELECT s.Id InternalId,s.PublicId,s.Code,s.Name,{secondary} Secondary,{description} Description,
       COALESCE(s.Status,N'Activo') Status,N'{kind}' Kind,{parent} ParentId,{parentPublic} ParentPublicId
FROM sataxis.{table} s {joins}
WHERE {where}
ORDER BY s.Name,s.Code,s.Id
OFFSET @offset ROWS FETCH NEXT @take ROWS ONLY;
""",
            cancellationToken,
            parameters);
        var items = rows.Select(row =>
        {
            var parentPublicId = ReadGuid(row, "ParentPublicId");
            return new EnterpriseLookupItem(
                ReadLong(row, "InternalId"),
                ReadGuid(row, "PublicId"),
                ReadString(row, "Code"),
                ReadString(row, "Name"),
                ReadString(row, "Secondary"),
                ReadString(row, "Description"),
                ReadString(row, "Status"),
                ReadString(row, "Kind"),
                ReadNullableLong(row, "ParentId"),
                null,
                null,
                null)
            {
                ParentId = parentPublicId == Guid.Empty ? null : parentPublicId
            };
        })
            .ToArray();
        return new PagedResult<EnterpriseLookupItem>(items, checked((int)Math.Min(int.MaxValue, total)), page, pageSize);
    }

    private async Task<long[]> ResolvePublicIdsAsync(
        string kind,
        IReadOnlyCollection<Guid>? publicIds,
        CancellationToken cancellationToken
    )
    {
        var normalized = (publicIds ?? Array.Empty<Guid>())
            .Where(id => id != Guid.Empty)
            .Distinct()
            .Take(500)
            .ToArray();
        if (normalized.Length == 0)
        {
            return Array.Empty<long>();
        }

        return EnterpriseLookupKind.Normalize(kind) switch
        {
            "companies" => await ResolvePublicIdsAsync<Company>(normalized, "Empresas", cancellationToken),
            "persons" => await ResolvePublicIdsAsync<Person>(normalized, "Identidades", cancellationToken),
            "accounts" => await ResolvePublicIdsAsync<Account>(normalized, "Cuentas", cancellationToken),
            "organization-units" => await ResolvePublicIdsAsync<OrganizationUnit>(normalized, "Unidades Organizativas", cancellationToken),
            "costcenters" => await ResolvePublicIdsAsync<CostCenter>(normalized, "Centros de costo", cancellationToken),
            "positions" => await ResolvePublicIdsAsync<Position>(normalized, "Posiciones", cancellationToken),
            "laborroles" => await ResolvePublicIdsAsync<LaborRole>(normalized, "Roles Laborales", cancellationToken),
            "roles" => await ResolvePublicIdsAsync<TechnicalRole>(normalized, "Roles Técnicos", cancellationToken),
            "permissions" => await ResolvePublicIdsAsync<TechnicalPermission>(normalized, "Permisos Técnicos", cancellationToken),
            "technicalaccessresources" => await ResolvePublicIdsAsync<TechnicalAccessResource>(normalized, "Recursos Técnicos", cancellationToken),
            "technicalplatforms" => await ResolvePublicIdsAsync<TechnicalPlatform>(normalized, "Plataformas Técnicas", cancellationToken),
            "applications" => await ResolvePublicIdsAsync<BusinessApplication>(normalized, "Aplicaciones", cancellationToken),
            "connectors" => await ResolvePublicIdsAsync<Connector>(normalized, "Conectores", cancellationToken),
            "agile-tribes" => await ResolvePublicIdsAsync<AgileTribe>(normalized, "Tribes", cancellationToken),
            "agile-squads" => await ResolvePublicIdsAsync<AgileSquad>(normalized, "Squads", cancellationToken),
            "agile-chapters" => await ResolvePublicIdsAsync<AgileChapter>(normalized, "Chapters", cancellationToken),
            "agile-guilds" => await ResolvePublicIdsAsync<AgileGuild>(normalized, "Guilds", cancellationToken),
            "agile-roles" => await ResolvePublicIdsAsync<AgileRole>(normalized, "Roles Agile", cancellationToken),
            var normalizedKind => throw new InvalidOperationException($"El catálogo '{normalizedKind}' no está soportado.")
        };
    }

    private async Task<long[]> ResolvePublicIdsAsync<TEntity>(
        Guid[] publicIds,
        string label,
        CancellationToken cancellationToken
    )
        where TEntity : PublicEntity
    {
        var query = _db.Set<TEntity>().AsNoTracking().IgnoreQueryFilters();
        if (typeof(TEntity) == typeof(TechnicalPlatform))
            query = query.Where(entity => !EF.Property<bool>(entity, nameof(TechnicalPlatform.CreationPending)));
        if (typeof(TEntity) == typeof(BusinessApplication))
            query = query.Where(entity => !EF.Property<bool>(entity, nameof(BusinessApplication.CreationPending)));
        var resolved = await query
            .Where(entity => publicIds.Contains(entity.PublicId) && !entity.IsDeleted)
            .Select(entity => new { entity.PublicId, entity.Id })
            .ToDictionaryAsync(entity => entity.PublicId, entity => entity.Id, cancellationToken);
        if (resolved.Count != publicIds.Length)
        {
            throw new InvalidOperationException($"Uno o más elementos de {label} no existen o están eliminados.");
        }
        return publicIds.Select(id => resolved[id]).ToArray();
    }

    private async Task<long> ResolveRequiredInternalIdAsync<TEntity>(
        Guid publicId,
        string label,
        CancellationToken cancellationToken
    )
        where TEntity : PublicEntity

    {
        if (typeof(TEntity) == typeof(TechnicalPlatform) || typeof(TEntity) == typeof(BusinessApplication))
            return await PublicEntityIdResolver.ResolveRequiredIdAsync<TEntity>(_db, publicId, label, cancellationToken);
        return await _db.Set<TEntity>().AsNoTracking().IgnoreQueryFilters()
               .Where(entity => entity.PublicId == publicId && !entity.IsDeleted)
               .Select(entity => (long?)entity.Id)
               .SingleOrDefaultAsync(cancellationToken)
           ?? throw new InvalidOperationException($"No se encontró {label} con el identificador público indicado.");
    }

    private static long ReadLong(
        IReadOnlyDictionary<string, object?> row,
        string name
    )
    {
        return row.TryGetValue(name, out var value) && value is not null && value is not DBNull ? Convert.ToInt64(value) : 0L;
    }

    private static long? ReadNullableLong(
        IReadOnlyDictionary<string, object?> row,
        string name
    )
    {
        return row.TryGetValue(name, out var value) && value is not null && value is not DBNull ? Convert.ToInt64(value) : null;
    }

    private static string ReadString(
        IReadOnlyDictionary<string, object?> row,
        string name
    )
    {
        return row.TryGetValue(name, out var value) && value is not null && value is not DBNull ? Convert.ToString(value) ?? string.Empty : string.Empty;
    }

    private static Guid ReadGuid(
        IReadOnlyDictionary<string, object?> row,
        string name
    )
    {
        return row.TryGetValue(name, out var value) && value is Guid guid
            ? guid
            : Guid.TryParse(Convert.ToString(value), out var parsed) ? parsed : Guid.Empty;
    }

}
