using System.Data;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Access;
using SATAxis.Application.Certification;
using SATAxis.Application.Common;
using SATAxis.Application.Lookups;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

/// <summary>
/// Resuelve el alcance como una intersección ordenada. Cada dimensión se calcula
/// sobre relaciones persistidas; nunca se asume que una cuenta pertenece a una
/// persona distinta de Account.PersonId.
/// </summary>
public sealed class CertificationScopeResolver : ICertificationScopeResolver
{
    private readonly SataxisDbContext _db;
    private readonly IEnterpriseLookupService _lookups;

    public CertificationScopeResolver(
        SataxisDbContext db,
        IEnterpriseLookupService lookups
    )
    {
        _db = db;
        _lookups = lookups;
    }

    public async Task<PagedResult<EnterpriseLookupItem>> SearchOptionsAsync(
        CertificationScopeOptionsRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var type = NormalizeType(request.Type);
        var previous = await NormalizeDimensionsAsync(request.PreviousDimensions, cancellationToken);
        var page = request.Page <= 0 ? 1 : request.Page;
        var pageSize = Math.Clamp(request.PageSize <= 0 ? 30 : request.PageSize, 1, 100);

        if (IsAgileType(type))
        {
            var restrictToPreviousScope = previous.Count > 0;
            var personIds = restrictToPreviousScope
                ? (await ResolveAsync(previous, cancellationToken)).PersonIds
                : null;
            return await SearchAgileOptionsAsync(
                type,
                request.Search,
                page,
                pageSize,
                personIds,
                restrictToPreviousScope,
                cancellationToken);
        }

        var kind = LookupKind(type);
        if (previous.Count == 0)
        {
            return await _lookups.SearchByInternalIdsAsync(kind, request.Search, page, pageSize, cancellationToken: cancellationToken, activeOnly: true);
        }

        IReadOnlyList<long> allowedIds;
        if (CertificationTechnicalDimensionTypes.IsSupported(type)
            && previous.All(dimension => CertificationTechnicalDimensionTypes.IsSupported(dimension.Type)))
        {
            var selection = new CertificationTechnicalSelection(false, previous.Select(dimension =>
                new CertificationTechnicalDimension(dimension.Type, dimension.Ids)
                {
                    InternalIncludedIds = dimension.InternalIds
                }).ToArray());
            var boundary = await ResolveTechnicalSelectionAsync(selection, cancellationToken);
            allowedIds = (type switch
            {
                CertificationTechnicalDimensionTypes.TechnicalPlatform => boundary.TechnicalPlatformIds,
                CertificationTechnicalDimensionTypes.Application => boundary.BusinessApplicationIds,
                CertificationTechnicalDimensionTypes.Connector => boundary.ConnectorIds,
                CertificationTechnicalDimensionTypes.TechnicalRole => boundary.RoleIds,
                _ => boundary.PermissionIds
            }).OrderBy(id => id).ToArray();
        }
        else
        {
            var resolved = await ResolveAsync(previous, cancellationToken);
            allowedIds = await ResolveOptionIdsForPeopleAsync(type, resolved.PersonIds, cancellationToken);
        }
        if (allowedIds.Count == 0)
        {
            return new PagedResult<EnterpriseLookupItem>(Array.Empty<EnterpriseLookupItem>(), 0, page, pageSize);
        }

        // SQL Server acepta como máximo 2100 parámetros. Para poblaciones amplias
        // la primera dimensión suele equivaler al universo completo: se omite el IN
        // únicamente cuando no reduciría el catálogo. En el resto, se hidrata por
        // lotes y se pagina en memoria sin transferir el catálogo al navegador.
        if (allowedIds.Count <= 1800)
        {
            return await _lookups.SearchByInternalIdsAsync(kind, request.Search, page, pageSize, allowedIds, cancellationToken, activeOnly: true);
        }

        var allIds = allowedIds.OrderBy(x => x).ToArray();
        var hydrated = new List<EnterpriseLookupItem>();
        foreach (var chunk in allIds.Chunk(450))
        {
            hydrated.AddRange(await _lookups.GetByInternalIdsAsync(kind, chunk, cancellationToken, activeOnly: true));
        }
        var term = request.Search?.Trim();
        var filtered = string.IsNullOrWhiteSpace(term)
            ? hydrated
            : hydrated.Where(x => Contains(x, term)).ToList();
        var ordered = filtered.GroupBy(x => x.InternalId).Select(x => x.First())
            .OrderBy(x => x.Name).ThenBy(x => x.Code).ToList();
        return new PagedResult<EnterpriseLookupItem>(
            ordered.Skip((page - 1) * pageSize).Take(pageSize).ToArray(),
            ordered.Count,
            page,
            pageSize);
    }

    public async Task<IReadOnlyList<EnterpriseLookupItem>> GetOptionsByIdsAsync(
        string type,
        IReadOnlyList<Guid>? ids,
        CancellationToken cancellationToken = default
    )
    {
        var selectedIds = (ids ?? Array.Empty<Guid>()).Where(x => x != Guid.Empty).Distinct().ToArray();
        if (selectedIds.Length == 0)
        {
            return Array.Empty<EnterpriseLookupItem>();
        }

        var normalizedType = NormalizeType(type);
        var items = new List<EnterpriseLookupItem>();
        foreach (var chunk in selectedIds.Chunk(450))
        {
            items.AddRange(await _lookups.GetByPublicIdsAsync(LookupKind(normalizedType), chunk, cancellationToken, activeOnly: true));
        }

        var order = selectedIds.Select((id, index) => new { id, index }).ToDictionary(x => x.id, x => x.index);
        return items.GroupBy(x => x.Id).Select(x => x.First())
            .OrderBy(x => order.GetValueOrDefault(x.Id, int.MaxValue)).ToArray();
    }

    public async Task<CertificationResolvedScope> ResolveAsync(
        IReadOnlyList<CertificationScopeDimension>? dimensions,
        CancellationToken cancellationToken = default
    )
    {
        var normalized = await NormalizeDimensionsAsync(dimensions, cancellationToken);
        var allPeople = await _db.Persons.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && (x.EmploymentStatus == "Active" || x.EmploymentStatus == "Activo" || x.EmploymentStatus == ""))
            .Select(x => x.Id)
            .ToListAsync(cancellationToken);
        var current = allPeople.ToHashSet();

        foreach (var dimension in normalized)
        {
            var candidate = await ResolvePeopleForDimensionAsync(dimension, cancellationToken);
            current.IntersectWith(candidate);
            if (current.Count == 0)
            {
                break;
            }
        }

        var personIds = current.OrderBy(x => x).ToArray();
        var accountIds = await QueryByChunksAsync(personIds, chunk => _db.Accounts.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && x.PersonId.HasValue
                        && chunk.Contains(x.PersonId.Value)
                        && (x.Status == "Active" || x.Status == "Activo" || x.Status == ""))
            .Select(x => x.Id).ToListAsync(cancellationToken));
        var accountRows = accountIds.Count == 0
            ? new List<Account>()
            : await QueryAccountsByChunksAsync(accountIds, chunk => _db.Accounts.AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && chunk.Contains(x.Id)).ToListAsync(cancellationToken));
        var technicalPlatformIds = accountRows.Select(x => x.TechnicalPlatformId).Where(x => x > 0).Distinct().OrderBy(x => x).ToArray();
        var businessApplicationIds = accountIds.Count == 0
            ? Array.Empty<long>()
            : (await QueryByChunksAsync(accountIds, chunk => _db.ApplicationConnectorAccountRecipients.AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && chunk.Contains(x.AccountTechnicalConnection.AccountId))
                .Select(x => x.BusinessApplicationConnector.BusinessApplicationId).Distinct().ToListAsync(cancellationToken)))
                .Distinct().OrderBy(x => x).ToArray();

        var roleIds = await QueryByChunksAsync(accountIds, chunk => _db.AccountTechnicalRoleAssignments.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && chunk.Contains(x.AccountId)
                        && x.ObservedState == TechnicalAccessAssignmentStates.Present)
            .Select(x => x.TechnicalRoleId).Distinct().ToListAsync(cancellationToken));
        var permissionIds = await QueryByChunksAsync(accountIds, chunk => _db.AccountTechnicalPermissionAssignments.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && chunk.Contains(x.AccountId)
                        && x.ObservedState == TechnicalAccessAssignmentStates.Present)
            .Select(x => x.TechnicalPermissionId).Distinct().ToListAsync(cancellationToken));
        var connectorIds = await _db.Connectors.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && technicalPlatformIds.Contains(x.TechnicalConnection.TechnicalPlatformId) && x.Status == "Active")
            .Select(x => x.Id).Distinct().OrderBy(x => x).ToListAsync(cancellationToken);

        var summary = normalized.Count == 0
            ? $"Toda la organización · {personIds.Length} identidades"
            : string.Join(" → ", normalized.Select(x => $"{DisplayType(x.Type)} ({x.Ids?.Count ?? 0})")) + $" · {personIds.Length} identidades";

        return new CertificationResolvedScope(
            personIds,
            accountIds.Distinct().OrderBy(x => x).ToArray(),
            technicalPlatformIds,
            businessApplicationIds,
            roleIds.Distinct().OrderBy(x => x).ToArray(),
            permissionIds.Distinct().OrderBy(x => x).ToArray(),
            connectorIds,
            normalized,
            summary);
    }

    public async Task<CertificationResolvedDefinitionScope> ResolveDefinitionAsync(
        CertificationScopeDefinition definition,
        CancellationToken cancellationToken = default
    )
    {
        var normalized = CertificationScopeDefinitionParser.NormalizeAndValidate(definition);
        var hydrated = await HydrateDefinitionAsync(normalized, cancellationToken);
        var personIds = await ResolveOrganizationalSelectionAsync(hydrated.OrganizationalSelection, cancellationToken);
        var technical = await ResolveTechnicalSelectionAsync(hydrated.TechnicalSelection, cancellationToken);

        var accountIds = personIds.Count == 0 || technical.TechnicalPlatformIds.Count == 0
            ? new List<long>()
            : await QueryByChunksAsync(personIds.ToArray(), chunk => _db.Accounts.AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted
                            && x.PersonId.HasValue
                            && chunk.Contains(x.PersonId.Value)
                            && technical.TechnicalPlatformIds.Contains(x.TechnicalPlatformId)
                            && (x.Status == "Active" || x.Status == "Activo" || x.Status == ""))
                .Select(x => x.Id)
                .Distinct()
                .ToListAsync(cancellationToken));

        var orientation = normalized.Orientation == CertificationScopeOrientations.OrganizationalToTechnical
            ? "Origen organizativo → alcance técnico"
            : "Origen técnico → alcance organizativo";
        var summary = $"{orientation} · {personIds.Count} identidades · {technical.TechnicalPlatformIds.Count} plataformas · {technical.BusinessApplicationIds.Count} aplicaciones · {technical.PermissionIds.Count} permisos";

        return new CertificationResolvedDefinitionScope(
            normalized,
            personIds.OrderBy(x => x).ToArray(),
            accountIds.Distinct().OrderBy(x => x).ToArray(),
            technical.TechnicalPlatformIds.OrderBy(x => x).ToArray(),
            technical.BusinessApplicationIds.OrderBy(x => x).ToArray(),
            technical.RoleIds.OrderBy(x => x).ToArray(),
            technical.PermissionIds.OrderBy(x => x).ToArray(),
            technical.ConnectorIds.OrderBy(x => x).ToArray(),
            summary);
    }

    private async Task<HashSet<long>> ResolveOrganizationalSelectionAsync(
        CertificationOrganizationalSelection selection,
        CancellationToken cancellationToken
    )
    {
        var current = (await _db.Persons.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && (x.EmploymentStatus == "Active" || x.EmploymentStatus == "Activo" || x.EmploymentStatus == ""))
            .Select(x => x.Id)
            .ToListAsync(cancellationToken)).ToHashSet();

        foreach (var dimension in selection.Dimensions ?? Array.Empty<CertificationOrganizationalDimension>())
        {
            if (dimension.InternalIncludedIds.Count > 0)
            {
                var included = await ResolvePeopleForDimensionAsync(
                    new CertificationScopeDimension(dimension.Type, dimension.IncludedIds, dimension.IncludeDescendants)
                    {
                        InternalIds = dimension.InternalIncludedIds
                    },
                    cancellationToken);
                current.IntersectWith(included);
            }

            if (dimension.InternalExcludedIds.Count > 0)
            {
                var excluded = await ResolvePeopleForDimensionAsync(
                    new CertificationScopeDimension(dimension.Type, dimension.ExcludedIds, dimension.IncludeDescendants)
                    {
                        InternalIds = dimension.InternalExcludedIds
                    },
                    cancellationToken);
                current.ExceptWith(excluded);
            }

            if (current.Count == 0)
            {
                break;
            }
        }

        return current;
    }

    private async Task<TechnicalBoundary> ResolveTechnicalSelectionAsync(
        CertificationTechnicalSelection selection,
        CancellationToken cancellationToken
    )
    {
        var platformIds = await _db.TechnicalPlatforms.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && (x.Status == "Active" || x.Status == "Activo" || x.Status == ""))
            .Select(x => x.Id)
            .ToListAsync(cancellationToken);
        var applicationIds = await _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && (x.Status == "Active" || x.Status == "Activo" || x.Status == ""))
            .Select(x => x.Id)
            .ToListAsync(cancellationToken);
        var applicationPlatforms = await ApplicationPlatformScopeQuery.From(_db.BusinessApplicationConnectors.AsNoTracking().IgnoreQueryFilters())
            .Where(x => true)
            .Select(x => new { x.BusinessApplicationId, x.TechnicalPlatformId })
            .ToListAsync(cancellationToken);
        var applicationConnectors = await _db.BusinessApplicationConnectors.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted)
            .Select(x => new { x.BusinessApplicationId, x.ConnectorId })
            .ToListAsync(cancellationToken);
        var roles = await _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.Status == "Active")
            .ToListAsync(cancellationToken);
        var permissions = await _db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.Status == "Active")
            .ToListAsync(cancellationToken);
        var rolePermissions = await _db.TechnicalRolePermissions.AsNoTracking().IgnoreQueryFilters()
            .ToListAsync(cancellationToken);
        var roleCompositions = await _db.TechnicalRoleCompositions.AsNoTracking().IgnoreQueryFilters()
            .ToListAsync(cancellationToken);
        var roleOperations = await _db.TechnicalRoleOperations.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.Status == "Active")
            .ToListAsync(cancellationToken);
        var connectors = await _db.Connectors.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && (x.Status == "Active" || x.Status == "Activo" || x.Status == "")
                && platformIds.Contains(x.TechnicalConnection.TechnicalPlatformId))
            .Select(x => new { x.Id, TechnicalPlatformId = x.TechnicalConnection.TechnicalPlatformId })
            .ToListAsync(cancellationToken);
        var connectorPlatformIds = connectors.ToDictionary(x => x.Id, x => x.TechnicalPlatformId);
        var activeApplicationIds = applicationIds.ToHashSet();
        roles = roles.Where(x => x.MaterializationMode == TechnicalRoleMaterializationModes.LogicalContainer
            || (x.BusinessApplicationId is long applicationId && activeApplicationIds.Contains(applicationId)
                && x.ConnectorId is long connectorId && connectorPlatformIds.ContainsKey(connectorId))).ToList();
        permissions = permissions.Where(x => activeApplicationIds.Contains(x.BusinessApplicationId)
            && connectorPlatformIds.ContainsKey(x.ConnectorId)).ToList();

        var roleExecutionResolver = new TechnicalRoleExecutionResolver();

        void UnionResolvedRoleTargets(
            TechnicalBoundary boundary,
            IEnumerable<long> rootRoleIds
        )
        {
            var roots = rootRoleIds.Where(x => x > 0).Distinct().ToArray();
            if (roots.Length == 0)
            {
                return;
            }
            var reachable = roots.ToHashSet();
            var pending = roots;
            var children = roleCompositions.ToLookup(relation => relation.ReceivingTechnicalRoleId);
            while (pending.Length > 0)
                pending = pending.SelectMany(id => children[id]).Select(relation => relation.ContributingTechnicalRoleId)
                    .Where(reachable.Add).ToArray();
            var links = rolePermissions.Where(link => reachable.Contains(link.TechnicalRoleId)).ToArray();
            var permissionIds = links.Select(link => link.TechnicalPermissionId).ToHashSet();
            var resolution = roleExecutionResolver.Resolve(
                roots,
                TechnicalPermissionOperationTypes.Query,
                roles.Where(role => reachable.Contains(role.Id)).ToArray(),
                permissions.Where(permission => permissionIds.Contains(permission.Id)).ToArray(),
                links,
                roleCompositions.Where(relation => reachable.Contains(relation.ReceivingTechnicalRoleId)).ToArray(),
                roleOperations.Where(operation => reachable.Contains(operation.TechnicalRoleId)).ToArray());
            boundary.RoleIds.UnionWith(resolution.Targets
                .Where(x => x.TargetKind == TechnicalRoleResolvedKinds.TechnicalRole)
                .Select(x => x.TargetId));
            boundary.PermissionIds.UnionWith(resolution.Targets
                .Where(x => x.TargetKind == TechnicalRoleResolvedKinds.TechnicalPermission)
                .Select(x => x.TargetId));
        }

        TechnicalBoundary Build(
            string type,
            IReadOnlyCollection<long> selectedIds
        )
        {
            var selected = selectedIds.Where(x => x > 0).ToHashSet();
            var result = new TechnicalBoundary();
            switch (type)
            {
                case CertificationTechnicalDimensionTypes.TechnicalPlatform:
                    result.TechnicalPlatformIds.UnionWith(platformIds.Where(selected.Contains));
                    result.BusinessApplicationIds.UnionWith(applicationPlatforms
                        .Where(x => result.TechnicalPlatformIds.Contains(x.TechnicalPlatformId))
                        .Select(x => x.BusinessApplicationId)
                        .Where(activeApplicationIds.Contains));
                    result.RoleIds.UnionWith(roles
                        .Where(x => x.ConnectorId is long connectorId && result.TechnicalPlatformIds.Contains(
                            connectorPlatformIds.GetValueOrDefault(connectorId)))
                        .Select(x => x.Id));
                    result.ConnectorIds.UnionWith(connectors
                        .Where(x => result.TechnicalPlatformIds.Contains(x.TechnicalPlatformId))
                        .Select(x => x.Id));
                    result.PermissionIds.UnionWith(permissions
                        .Where(x => result.ConnectorIds.Contains(x.ConnectorId))
                        .Select(x => x.Id));
                    break;

                case CertificationTechnicalDimensionTypes.Application:
                    result.BusinessApplicationIds.UnionWith(applicationIds.Where(selected.Contains));
                    result.TechnicalPlatformIds.UnionWith(applicationPlatforms
                        .Where(x => result.BusinessApplicationIds.Contains(x.BusinessApplicationId))
                        .Select(x => x.TechnicalPlatformId)
                        .Where(platformIds.Contains));
                    var applicationRoleIds = roles
                        .Where(x => x.BusinessApplicationId is long applicationId && result.BusinessApplicationIds.Contains(applicationId))
                        .Select(x => x.Id)
                        .ToArray();
                    UnionResolvedRoleTargets(result, applicationRoleIds);
                    result.PermissionIds.UnionWith(permissions
                        .Where(x => result.BusinessApplicationIds.Contains(x.BusinessApplicationId))
                        .Select(x => x.Id));
                    result.ConnectorIds.UnionWith(permissions
                        .Where(x => result.PermissionIds.Contains(x.Id))
                        .Select(x => x.ConnectorId));
                    result.ConnectorIds.UnionWith(roles
                        .Where(x => result.RoleIds.Contains(x.Id) && x.ConnectorId.HasValue)
                        .Select(x => x.ConnectorId!.Value));
                    result.ConnectorIds.UnionWith(applicationConnectors
                        .Where(x => result.BusinessApplicationIds.Contains(x.BusinessApplicationId)
                            && connectorPlatformIds.ContainsKey(x.ConnectorId))
                        .Select(x => x.ConnectorId));
                    break;

                case CertificationTechnicalDimensionTypes.Connector:
                    result.ConnectorIds.UnionWith(connectors.Where(x => selected.Contains(x.Id)).Select(x => x.Id));
                    result.TechnicalPlatformIds.UnionWith(connectors
                        .Where(x => result.ConnectorIds.Contains(x.Id)).Select(x => x.TechnicalPlatformId));
                    result.BusinessApplicationIds.UnionWith(applicationConnectors
                        .Where(x => result.ConnectorIds.Contains(x.ConnectorId))
                        .Select(x => x.BusinessApplicationId).Where(activeApplicationIds.Contains));
                    UnionResolvedRoleTargets(result, roles
                        .Where(x => x.ConnectorId is long connectorId && result.ConnectorIds.Contains(connectorId))
                        .Select(x => x.Id));
                    result.RoleIds.IntersectWith(roles
                        .Where(x => x.ConnectorId is long connectorId && result.ConnectorIds.Contains(connectorId))
                        .Select(x => x.Id));
                    result.PermissionIds.IntersectWith(permissions
                        .Where(x => result.ConnectorIds.Contains(x.ConnectorId)).Select(x => x.Id));
                    result.PermissionIds.UnionWith(permissions
                        .Where(x => result.ConnectorIds.Contains(x.ConnectorId)).Select(x => x.Id));
                    break;

                case CertificationTechnicalDimensionTypes.TechnicalRole:
                    var selectedRoleIds = roles.Where(x => selected.Contains(x.Id)).Select(x => x.Id).ToArray();
                    UnionResolvedRoleTargets(result, selectedRoleIds);
                    result.BusinessApplicationIds.UnionWith(roles
                        .Where(x => result.RoleIds.Contains(x.Id) && x.BusinessApplicationId.HasValue)
                        .Select(x => x.BusinessApplicationId!.Value));
                    result.BusinessApplicationIds.UnionWith(permissions
                        .Where(x => result.PermissionIds.Contains(x.Id)).Select(x => x.BusinessApplicationId));
                    result.ConnectorIds.UnionWith(permissions
                        .Where(x => result.PermissionIds.Contains(x.Id))
                        .Select(x => x.ConnectorId));
                    result.ConnectorIds.UnionWith(roles
                        .Where(x => result.RoleIds.Contains(x.Id) && x.ConnectorId.HasValue)
                        .Select(x => x.ConnectorId!.Value));
                    result.TechnicalPlatformIds.UnionWith(connectors
                        .Where(x => result.ConnectorIds.Contains(x.Id)).Select(x => x.TechnicalPlatformId));
                    break;

                case CertificationTechnicalDimensionTypes.TechnicalPermission:
                    result.PermissionIds.UnionWith(permissions.Where(x => selected.Contains(x.Id)).Select(x => x.Id));
                    result.BusinessApplicationIds.UnionWith(permissions
                        .Where(x => result.PermissionIds.Contains(x.Id))
                        .Select(x => x.BusinessApplicationId));
                    result.ConnectorIds.UnionWith(permissions
                        .Where(x => result.PermissionIds.Contains(x.Id))
                        .Select(x => x.ConnectorId));
                    result.TechnicalPlatformIds.UnionWith(connectors
                        .Where(x => result.ConnectorIds.Contains(x.Id))
                        .Select(x => x.TechnicalPlatformId));
                    break;
            }

            return result;
        }

        TechnicalBoundary All()
        {
            var all = new TechnicalBoundary(platformIds, applicationIds, Array.Empty<long>(),
                permissions.Select(x => x.Id), connectors.Select(x => x.Id));
            UnionResolvedRoleTargets(all, roles.Select(x => x.Id));
            return all;
        }
        TechnicalBoundary? current = selection.All ? All() : null;

        foreach (var dimension in selection.Dimensions ?? Array.Empty<CertificationTechnicalDimension>())
        {
            if (dimension.InternalIncludedIds.Count > 0)
            {
                var included = Build(dimension.Type, dimension.InternalIncludedIds);
                if (current is null)
                {
                    current = included;
                }
                else
                    current.IntersectWith(included);
            }

            if (dimension.InternalExcludedIds.Count > 0)
            {
                current ??= All();
                current.ExceptWith(dimension.Type, Build(dimension.Type, dimension.InternalExcludedIds));
            }
        }

        return current ?? new TechnicalBoundary();
    }

    private async Task<HashSet<long>> ResolvePeopleForDimensionAsync(
        CertificationScopeDimension dimension,
        CancellationToken cancellationToken
    )
    {
        var ids = dimension.InternalIds.Where(x => x > 0).Distinct().ToArray();
        if (ids.Length == 0)
        {
            return new HashSet<long>();
        }
        var type = NormalizeType(dimension.Type);

        switch (type)
        {
            case "Company":
                return (await _db.Persons.AsNoTracking().IgnoreQueryFilters()
                    .Where(x => !x.IsDeleted && x.CompanyId.HasValue && ids.Contains(x.CompanyId.Value))
                    .Select(x => x.Id).Distinct().ToListAsync(cancellationToken)).ToHashSet();
            case "Person":
                return ids.ToHashSet();
            case "Account":
                return (await _db.Accounts.AsNoTracking().IgnoreQueryFilters()
                    .Where(x => !x.IsDeleted
                                && ids.Contains(x.Id)
                                && x.PersonId.HasValue
                                && (x.Status == "Active" || x.Status == "Activo" || x.Status == ""))
                    .Select(x => x.PersonId!.Value).Distinct().ToListAsync(cancellationToken)).ToHashSet();
            case "Position":
                return (await PersonsForPositionsAsync(ids, cancellationToken)).ToHashSet();
            case "LaborRole":
                return (await PersonsForLaborRolesAsync(ids, cancellationToken)).ToHashSet();
            case "OrganizationUnit":
                return (await PersonsForOrganizationUnitsAsync(ids, dimension.IncludeDescendants, cancellationToken)).ToHashSet();
            case "CostCenter":
                return (await _db.Persons.AsNoTracking().IgnoreQueryFilters()
                    .Where(x => !x.IsDeleted && x.CostCenterId.HasValue && ids.Contains(x.CostCenterId.Value))
                    .Select(x => x.Id).Distinct().ToListAsync(cancellationToken)).ToHashSet();
            case "TechnicalPlatform":
                return (await _db.Accounts.AsNoTracking().IgnoreQueryFilters()
                    .Where(x => !x.IsDeleted
                                && ids.Contains(x.TechnicalPlatformId)
                                && x.PersonId.HasValue
                                && (x.Status == "Active" || x.Status == "Activo" || x.Status == ""))
                    .Select(x => x.PersonId!.Value).Distinct().ToListAsync(cancellationToken)).ToHashSet();
            case "Application":
                return (await (
                    from link in _db.ApplicationConnectorAccountRecipients.AsNoTracking().IgnoreQueryFilters()
                    join accountTechnicalConnection in _db.AccountTechnicalConnections.AsNoTracking().IgnoreQueryFilters() on link.AccountTechnicalConnectionId equals accountTechnicalConnection.Id
                    join account in _db.Accounts.AsNoTracking().IgnoreQueryFilters() on accountTechnicalConnection.AccountId equals account.Id
                    where !link.IsDeleted
                          && !accountTechnicalConnection.IsDeleted
                          && !account.IsDeleted
                          && ids.Contains(link.BusinessApplicationConnector.BusinessApplicationId)
                          && account.PersonId.HasValue
                          && (account.Status == "Active" || account.Status == "Activo" || account.Status == "")
                    select account.PersonId!.Value).Distinct().ToListAsync(cancellationToken)).ToHashSet();
            case "TechnicalRole":
                return (await PersonsForRolesAsync(ids, cancellationToken)).ToHashSet();
            case "TechnicalPermission":
                return (await PersonsForPermissionsAsync(ids, cancellationToken)).ToHashSet();
            case "CriticalPermissions":
            {
                var critical = await _db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters()
                    .Where(x => !x.IsDeleted
                                && (x.Status == "Active" || x.Status == "Activo" || x.Status == "")
                                && (x.Criticality == "Critical" || x.Criticality == "Crítico" || x.Criticality == "Critico"))
                    .Select(x => x.Id).ToListAsync(cancellationToken);
                return (await PersonsForPermissionsAsync(critical, cancellationToken)).ToHashSet();
            }
            case "Tribe":
            case "Squad":
            case "Chapter":
            case "Guild":
            case "AgileRole":
                return (await PersonsForAgileAsync(type, ids, cancellationToken)).ToHashSet();
            default:
                throw new InvalidOperationException($"La dimensión de certificación '{dimension.Type}' no está soportada.");
        }
    }

    private async Task<IReadOnlyList<long>> ResolveOptionIdsForPeopleAsync(
        string type,
        IReadOnlyList<long> personIds,
        CancellationToken cancellationToken
    )
    {
        if (personIds.Count == 0)
        {
            return Array.Empty<long>();
        }
        switch (type)
        {
            case "Company":
                return await QueryByChunksAsync(personIds, chunk => _db.Persons.AsNoTracking().IgnoreQueryFilters()
                    .Where(x => !x.IsDeleted && chunk.Contains(x.Id) && x.CompanyId.HasValue)
                    .Select(x => x.CompanyId!.Value).Distinct().ToListAsync(cancellationToken));
            case "Person": return personIds;
            case "Account":
                return await QueryByChunksAsync(personIds, chunk => _db.Accounts.AsNoTracking().IgnoreQueryFilters()
                    .Where(x => !x.IsDeleted
                                && x.PersonId.HasValue
                                && chunk.Contains(x.PersonId.Value)
                                && (x.Status == "Active" || x.Status == "Activo" || x.Status == ""))
                    .Select(x => x.Id).Distinct().ToListAsync(cancellationToken));
            case "OrganizationUnit":
                return await QueryByChunksAsync(personIds, chunk => (
                    from assignment in _db.PersonOrganizationalAssignments.AsNoTracking().IgnoreQueryFilters().OperationallyEffectiveAt(_db, DateTimeOffset.UtcNow)
                    join pair in _db.OrganizationUnitPositions.AsNoTracking().IgnoreQueryFilters() on assignment.OrganizationUnitPositionId equals pair.Id
                    where !pair.IsDeleted && chunk.Contains(assignment.PersonId)
                    select pair.OrganizationUnitId).Distinct().ToListAsync(cancellationToken));
            case "CostCenter":
                return await QueryByChunksAsync(personIds, chunk => _db.Persons.AsNoTracking().IgnoreQueryFilters()
                    .Where(x => !x.IsDeleted && chunk.Contains(x.Id) && x.CostCenterId.HasValue)
                    .Select(x => x.CostCenterId!.Value).Distinct().ToListAsync(cancellationToken));
            case "Position":
            {
                return await QueryByChunksAsync(personIds, chunk => (
                    from assignment in _db.PersonOrganizationalAssignments.AsNoTracking().IgnoreQueryFilters().OperationallyEffectiveAt(_db, DateTimeOffset.UtcNow)
                    join pair in _db.OrganizationUnitPositions.AsNoTracking().IgnoreQueryFilters() on assignment.OrganizationUnitPositionId equals pair.Id
                    where !pair.IsDeleted && chunk.Contains(assignment.PersonId)
                    select pair.PositionId).Distinct().ToListAsync(cancellationToken));
            }
            case "LaborRole":
            {
                var now = DateTimeOffset.UtcNow;
                var direct = await QueryByChunksAsync(personIds, chunk => _db.PersonAdditionalLaborRoleAssignments.AsNoTracking().IgnoreQueryFilters()
                    .Where(x => !x.IsDeleted
                                && chunk.Contains(x.PersonId)
                                && (x.Status == "Active" || x.Status == "Activo" || x.Status == "")
                                && (!x.ValidFrom.HasValue || x.ValidFrom <= now)
                                && (!x.ValidTo.HasValue || x.ValidTo >= now))
                    .Select(x => x.LaborRoleId).Distinct().ToListAsync(cancellationToken));
                var positions = await ResolveOptionIdsForPeopleAsync("Position", personIds, cancellationToken);
                var viaPosition = await QueryByChunksAsync(positions, chunk => _db.PositionLaborRoles.AsNoTracking().IgnoreQueryFilters()
                    .Where(x => !x.IsDeleted && chunk.Contains(x.PositionId)).Select(x => x.LaborRoleId).Distinct().ToListAsync(cancellationToken));
                var pairs = await QueryByChunksAsync(personIds, chunk => _db.PersonOrganizationalAssignments.AsNoTracking().IgnoreQueryFilters()
                    .OperationallyEffectiveAt(_db, DateTimeOffset.UtcNow)
                    .Where(x => chunk.Contains(x.PersonId)).Select(x => x.OrganizationUnitPositionId).Distinct().ToListAsync(cancellationToken));
                var viaContext = await QueryByChunksAsync(pairs, chunk => _db.OrganizationUnitPositionLaborRoles.AsNoTracking().IgnoreQueryFilters()
                    .Where(x => !x.IsDeleted && chunk.Contains(x.OrganizationUnitPositionId)).Select(x => x.LaborRoleId).Distinct().ToListAsync(cancellationToken));
                return direct.Concat(viaPosition).Concat(viaContext).Distinct().ToArray();
            }
            case "TechnicalPlatform":
                return await QueryByChunksAsync(personIds, chunk => _db.Accounts.AsNoTracking().IgnoreQueryFilters()
                    .Where(x => !x.IsDeleted
                                && x.PersonId.HasValue
                                && chunk.Contains(x.PersonId.Value)
                                && (x.Status == "Active" || x.Status == "Activo" || x.Status == ""))
                    .Select(x => x.TechnicalPlatformId).Distinct().ToListAsync(cancellationToken));
            case "Application":
            {
                var accounts = await ResolveOptionIdsForPeopleAsync("Account", personIds, cancellationToken);
                return await QueryByChunksAsync(accounts, chunk => _db.ApplicationConnectorAccountRecipients.AsNoTracking().IgnoreQueryFilters()
                    .Where(x => !x.IsDeleted && chunk.Contains(x.AccountTechnicalConnection.AccountId))
                    .Select(x => x.BusinessApplicationConnector.BusinessApplicationId).Distinct().ToListAsync(cancellationToken));
            }
            case "TechnicalRole":
            {
                var accounts = await ResolveOptionIdsForPeopleAsync("Account", personIds, cancellationToken);
                return await QueryByChunksAsync(accounts, chunk => _db.AccountTechnicalRoleAssignments.AsNoTracking().IgnoreQueryFilters()
                    .Where(x => !x.IsDeleted
                                && chunk.Contains(x.AccountId)
                                && x.ObservedState == TechnicalAccessAssignmentStates.Present)
                    .Select(x => x.TechnicalRoleId).Distinct().ToListAsync(cancellationToken));
            }
            case "TechnicalPermission":
            {
                var accounts = await ResolveOptionIdsForPeopleAsync("Account", personIds, cancellationToken);
                return await QueryByChunksAsync(accounts, chunk => _db.AccountTechnicalPermissionAssignments.AsNoTracking().IgnoreQueryFilters()
                    .Where(x => !x.IsDeleted
                                && chunk.Contains(x.AccountId)
                                && x.ObservedState == TechnicalAccessAssignmentStates.Present)
                    .Select(x => x.TechnicalPermissionId).Distinct().ToListAsync(cancellationToken));
            }
            case "Connector":
            {
                var technicalPlatforms = await ResolveOptionIdsForPeopleAsync("TechnicalPlatform", personIds, cancellationToken);
                return await QueryByChunksAsync(technicalPlatforms, chunk => _db.Connectors.AsNoTracking().IgnoreQueryFilters()
                    .Where(x => !x.IsDeleted && chunk.Contains(x.TechnicalConnection.TechnicalPlatformId)).Select(x => x.Id).Distinct().ToListAsync(cancellationToken));
            }
            default:
                return Array.Empty<long>();
        }
    }

    private async Task<List<long>> PersonsForPositionsAsync(
        IReadOnlyCollection<long> positionIds,
        CancellationToken cancellationToken
    )
    {
        return await (
            from assignment in _db.PersonOrganizationalAssignments.AsNoTracking().IgnoreQueryFilters().OperationallyEffectiveAt(_db, DateTimeOffset.UtcNow)
            join pair in _db.OrganizationUnitPositions.AsNoTracking().IgnoreQueryFilters() on assignment.OrganizationUnitPositionId equals pair.Id
            join position in _db.Positions.AsNoTracking().IgnoreQueryFilters() on pair.PositionId equals position.Id
            join unit in _db.OrganizationUnits.AsNoTracking().IgnoreQueryFilters() on pair.OrganizationUnitId equals unit.Id
            where !pair.IsDeleted && positionIds.Contains(pair.PositionId)
                && !position.IsDeleted && (position.Status == "Active" || position.Status == "Activo" || position.Status == "")
                && !unit.IsDeleted && (unit.Status == "Active" || unit.Status == "Activo" || unit.Status == "")
            select assignment.PersonId).Distinct().ToListAsync(cancellationToken);
    }

    private async Task<List<long>> PersonsForLaborRolesAsync(
        IReadOnlyCollection<long> laborRoleIds,
        CancellationToken cancellationToken
    )
    {
        var now = DateTimeOffset.UtcNow;
        var effectiveLaborRoleIds = await _db.LaborRoles.AsNoTracking().IgnoreQueryFilters().OperationallyEffective()
            .Where(x => laborRoleIds.Contains(x.Id))
            .Select(x => x.Id)
            .ToListAsync(cancellationToken);
        if (effectiveLaborRoleIds.Count == 0)
        {
            return new List<long>();
        }

        var direct = await _db.PersonAdditionalLaborRoleAssignments.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && effectiveLaborRoleIds.Contains(x.LaborRoleId)
                        && (x.Status == "Active" || x.Status == "Activo" || x.Status == "")
                        && (!x.ValidFrom.HasValue || x.ValidFrom <= now)
                        && (!x.ValidTo.HasValue || x.ValidTo >= now))
            .Select(x => x.PersonId).ToListAsync(cancellationToken);
        var positions = await _db.PositionLaborRoles.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && effectiveLaborRoleIds.Contains(x.LaborRoleId)
                        && (x.Status == "Active" || x.Status == "Activo" || x.Status == ""))
            .Select(x => x.PositionId).Distinct().ToListAsync(cancellationToken);
        var viaPosition = await PersonsForPositionsAsync(positions, cancellationToken);
        var viaContext = await (
            from assignment in _db.PersonOrganizationalAssignments.AsNoTracking().IgnoreQueryFilters().OperationallyEffectiveAt(_db, DateTimeOffset.UtcNow)
            join link in _db.OrganizationUnitPositionLaborRoles.AsNoTracking().IgnoreQueryFilters() on assignment.OrganizationUnitPositionId equals link.OrganizationUnitPositionId
            where !link.IsDeleted && effectiveLaborRoleIds.Contains(link.LaborRoleId)
                  && (link.Status == "Active" || link.Status == "Activo" || link.Status == "")
                  && (!link.ValidFrom.HasValue || link.ValidFrom <= now)
                  && (!link.ValidTo.HasValue || link.ValidTo >= now)
            select assignment.PersonId).Distinct().ToListAsync(cancellationToken);
        return direct.Concat(viaPosition).Concat(viaContext).Distinct().ToList();
    }

    private async Task<List<long>> PersonsForOrganizationUnitsAsync(
        IReadOnlyCollection<long> roots,
        bool includeDescendants,
        CancellationToken cancellationToken
    )
    {
        var unitIds = roots.ToHashSet();
        if (includeDescendants)
        {
            var frontier = roots.ToArray();
            var guard = 0;
            while (frontier.Length > 0 && guard++ < 64)
            {
                var children = await _db.OrganizationUnits.AsNoTracking().IgnoreQueryFilters()
                    .Where(x => !x.IsDeleted && (x.Status == "Active" || x.Status == "Activo" || x.Status == "")
                        && x.ParentOrganizationUnitId.HasValue && frontier.Contains(x.ParentOrganizationUnitId.Value))
                    .Select(x => x.Id).ToListAsync(cancellationToken);
                frontier = children.Where(unitIds.Add).ToArray();
            }
        }
        return await (
            from assignment in _db.PersonOrganizationalAssignments.AsNoTracking().IgnoreQueryFilters().OperationallyEffectiveAt(_db, DateTimeOffset.UtcNow)
            join pair in _db.OrganizationUnitPositions.AsNoTracking().IgnoreQueryFilters() on assignment.OrganizationUnitPositionId equals pair.Id
            join unit in _db.OrganizationUnits.AsNoTracking().IgnoreQueryFilters() on pair.OrganizationUnitId equals unit.Id
            join position in _db.Positions.AsNoTracking().IgnoreQueryFilters() on pair.PositionId equals position.Id
            where !pair.IsDeleted && unitIds.Contains(pair.OrganizationUnitId)
                && !unit.IsDeleted && (unit.Status == "Active" || unit.Status == "Activo" || unit.Status == "")
                && !position.IsDeleted && (position.Status == "Active" || position.Status == "Activo" || position.Status == "")
            select assignment.PersonId).Distinct().ToListAsync(cancellationToken);
    }

    private async Task<List<long>> PersonsForRolesAsync(
        IReadOnlyCollection<long> roleIds,
        CancellationToken cancellationToken
    )
    {
        var expanded = await ExpandParentRolesAsync(roleIds, cancellationToken);
        var accountIds = await _db.AccountTechnicalRoleAssignments.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && expanded.Contains(x.TechnicalRoleId)
                        && x.ObservedState == TechnicalAccessAssignmentStates.Present)
            .Select(x => x.AccountId).ToListAsync(cancellationToken);
        var actual = await _db.Accounts.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && accountIds.Contains(x.Id)
                        && x.PersonId.HasValue
                        && (x.Status == "Active" || x.Status == "Activo" || x.Status == ""))
            .Select(x => x.PersonId!.Value).ToListAsync(cancellationToken);
        var laborRoles = await _db.LaborRoleTechnicalRoleRequirements.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && expanded.Contains(x.TechnicalRoleId))
            .Select(x => x.LaborRoleId).Distinct().ToListAsync(cancellationToken);
        var viaLabor = await PersonsForLaborRolesAsync(laborRoles, cancellationToken);
        var viaAgile = await PersonsForAgileTechnicalAsync("TechnicalRole", expanded, cancellationToken);
        return actual.Concat(viaLabor).Concat(viaAgile).Distinct().ToList();
    }

    private async Task<List<long>> PersonsForPermissionsAsync(
        IReadOnlyCollection<long> permissionIds,
        CancellationToken cancellationToken
    )
    {
        var accountIds = await _db.AccountTechnicalPermissionAssignments.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && permissionIds.Contains(x.TechnicalPermissionId)
                        && x.ObservedState == TechnicalAccessAssignmentStates.Present)
            .Select(x => x.AccountId).ToListAsync(cancellationToken);
        var actual = await _db.Accounts.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && accountIds.Contains(x.Id)
                        && x.PersonId.HasValue
                        && (x.Status == "Active" || x.Status == "Activo" || x.Status == ""))
            .Select(x => x.PersonId!.Value).ToListAsync(cancellationToken);
        var roleIds = await _db.TechnicalRolePermissions.AsNoTracking().IgnoreQueryFilters()
            .Where(x => permissionIds.Contains(x.TechnicalPermissionId)).Select(x => x.TechnicalRoleId).Distinct().ToListAsync(cancellationToken);
        var viaRoles = await PersonsForRolesAsync(roleIds, cancellationToken);
        var laborRoles = await _db.LaborRoleTechnicalPermissionRequirements.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && permissionIds.Contains(x.TechnicalPermissionId))
            .Select(x => x.LaborRoleId).Distinct().ToListAsync(cancellationToken);
        var viaLabor = await PersonsForLaborRolesAsync(laborRoles, cancellationToken);
        var viaAgile = await PersonsForAgileTechnicalAsync("TechnicalPermission", permissionIds, cancellationToken);
        return actual.Concat(viaRoles).Concat(viaLabor).Concat(viaAgile).Distinct().ToList();
    }

    private async Task<HashSet<long>> ExpandParentRolesAsync(
        IReadOnlyCollection<long> roleIds,
        CancellationToken cancellationToken
    )
    {
        var result = roleIds.Where(x => x > 0).ToHashSet();
        var frontier = result.ToArray();
        var guard = 0;
        while (frontier.Length > 0 && guard++ < 32)
        {
            var parents = await _db.TechnicalRoleCompositions.AsNoTracking().IgnoreQueryFilters()
                .Where(x => frontier.Contains(x.ContributingTechnicalRoleId))
                .Select(x => x.ReceivingTechnicalRoleId).Distinct().ToListAsync(cancellationToken);
            frontier = parents.Where(result.Add).ToArray();
        }
        return result;
    }

    private async Task<List<long>> PersonsForAgileAsync(
        string type,
        IReadOnlyCollection<long> ids,
        CancellationToken cancellationToken
    )
    {
        if (type == "Tribe")
        {
            var tribeIds = string.Join(",", ids.Where(x => x > 0).Distinct());
            if (tribeIds.Length == 0)
            {
                return new List<long>();
            }
            return await ExecuteIdQueryAsync($@"SELECT DISTINCT a.PersonId
FROM sataxis.PersonAgileRoleAssignment a
{AgileEffectiveAssignmentQuery.ContextJoin}
LEFT JOIN sataxis.AgileSquad squad ON squad.Id=a.SquadId AND squad.IsDeleted=0
WHERE a.IsDeleted=0 AND a.PersonId IS NOT NULL
  AND (a.TribeId IN ({tribeIds}) OR squad.TribeId IN ({tribeIds}))
{AgileEffectiveAssignmentQuery.CurrentPredicate};", cancellationToken);
        }
        var column = type switch
        {
            "Squad" => "SquadId",
            "Chapter" => "ChapterId",
            "Guild" => "GuildId",
            "AgileRole" => "AgileRoleId",
            _ => throw new InvalidOperationException("Tipo Agile inválido.")
        };
        return await QueryAgilePersonIdsAsync($"a.{column}", ids, cancellationToken);
    }

    private async Task<List<long>> PersonsForAgileTechnicalAsync(
        string kind,
        IReadOnlyCollection<long> ids,
        CancellationToken cancellationToken
    )
    {
        if (ids.Count == 0)
        {
            return new List<long>();
        }
        var values = string.Join(",", ids.Where(x => x > 0).Distinct());
        if (values.Length == 0)
        {
            return new List<long>();
        }
        var linkTable = kind == "TechnicalRole" ? "AgileStructureRoleTechnicalRole" : "AgileStructureRoleTechnicalPermission";
        var column = kind == "TechnicalRole" ? "TechnicalRoleId" : "TechnicalPermissionId";
        var sql = $@"SELECT DISTINCT a.PersonId
FROM sataxis.PersonAgileRoleAssignment a
{AgileEffectiveAssignmentQuery.ContextJoin}
JOIN sataxis.{linkTable} l ON l.AgileStructureRoleConfigurationId=acr.Id
WHERE a.IsDeleted=0 AND a.PersonId IS NOT NULL AND l.{column} IN ({values})
{AgileEffectiveAssignmentQuery.CurrentPredicate};";
        return await ExecuteIdQueryAsync(sql, cancellationToken);
    }

    private async Task<List<long>> QueryAgilePersonIdsAsync(
        string column,
        IReadOnlyCollection<long> ids,
        CancellationToken cancellationToken
    )
    {
        var values = string.Join(",", ids.Where(x => x > 0).Distinct());
        if (values.Length == 0)
        {
            return new List<long>();
        }
        return await ExecuteIdQueryAsync($@"SELECT DISTINCT a.PersonId FROM sataxis.PersonAgileRoleAssignment a
{AgileEffectiveAssignmentQuery.ContextJoin}
WHERE a.IsDeleted=0 AND a.PersonId IS NOT NULL AND {column} IN ({values})
{AgileEffectiveAssignmentQuery.CurrentPredicate};", cancellationToken);
    }

    private async Task<PagedResult<EnterpriseLookupItem>> SearchAgileOptionsAsync(
        string type,
        string? search,
        int page,
        int pageSize,
        IReadOnlyList<long>? personIds,
        bool restrictToPreviousScope,
        CancellationToken cancellationToken
    )
    {
        var (table, assignmentPredicate, kind) = type switch
        {
            "Tribe" => ("AgileTribe", "(a.TribeId=x.Id OR EXISTS (SELECT 1 FROM sataxis.AgileSquad membershipSquad WHERE membershipSquad.Id=a.SquadId AND membershipSquad.TribeId=x.Id AND membershipSquad.IsDeleted=0))", "Tribe"),
            "Squad" => ("AgileSquad", "a.SquadId=x.Id", "Squad"),
            "Chapter" => ("AgileChapter", "a.ChapterId=x.Id", "Chapter"),
            "Guild" => ("AgileGuild", "a.GuildId=x.Id", "Guild"),
            "AgileRole" => ("AgileRole", "a.AgileRoleId=x.Id", "AgileRole"),
            _ => throw new InvalidOperationException("Tipo Agile inválido.")
        };

        if (restrictToPreviousScope && (personIds is null || personIds.Count == 0))
        {
            return new PagedResult<EnterpriseLookupItem>(Array.Empty<EnterpriseLookupItem>(), 0, page, pageSize);
        }

        var activePredicate = type is "Tribe" or "Squad"
            ? "AND x.Status IN (N'',N'Activo',N'Active',N'Pendiente de baja',N'Baja fallida') AND (x.StartDate IS NULL OR x.StartDate<=@effectiveAt) AND (x.EndDate IS NULL OR x.EndDate>@effectiveAt)"
            : type == "AgileRole"
                ? "AND x.Status IN (N'',N'Activo',N'Active',N'Pendiente de baja',N'Baja fallida') AND (x.ValidFrom IS NULL OR x.ValidFrom<=@effectiveAt) AND (x.ValidTo IS NULL OR x.ValidTo>@effectiveAt)"
                : "AND x.Status IN (N'',N'Activo',N'Active',N'Pendiente de baja',N'Baja fallida')";
        if (type == "Squad")
            activePredicate += " AND EXISTS (SELECT 1 FROM sataxis.AgileTribe t WHERE t.Id=x.TribeId AND t.IsDeleted=0"
                + " AND t.Status IN (N'',N'Activo',N'Active',N'Pendiente de baja',N'Baja fallida')"
                + " AND (t.StartDate IS NULL OR t.StartDate<=@effectiveAt) AND (t.EndDate IS NULL OR t.EndDate>@effectiveAt))";

        var sql = $@"
DECLARE @effectiveAt datetimeoffset(7)=SYSUTCDATETIME();
DECLARE @Pattern nvarchar(520)=CASE WHEN @Search=N'' THEN N'' ELSE N'%' + REPLACE(REPLACE(REPLACE(@Search,N'~',N'~~'),N'%',N'~%'),N'_',N'~_') + N'%' END;

SELECT x.Id,x.PublicId,x.Code,x.Name,COALESCE(x.Status,N'Activo') Status
FROM sataxis.{table} x
WHERE x.IsDeleted=0
  {activePredicate}
  AND (@Search=N'' OR x.Code COLLATE Modern_Spanish_100_CI_AI LIKE @Pattern ESCAPE N'~'
      OR x.Name COLLATE Modern_Spanish_100_CI_AI LIKE @Pattern ESCAPE N'~')
  AND
  (
      @Restrict=0
      OR EXISTS
      (
          SELECT 1
          FROM sataxis.PersonAgileRoleAssignment a
          {AgileEffectiveAssignmentQuery.ContextJoin}
          INNER JOIN OPENJSON(@PersonIdsJson) WITH (Id bigint '$') scoped ON scoped.Id=a.PersonId
          WHERE a.IsDeleted=0
            AND {assignmentPredicate}
            {AgileEffectiveAssignmentQuery.CurrentPredicate}
      )
  )
ORDER BY x.Name,x.Code,x.Id
OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY;

SELECT COUNT_BIG(1)
FROM sataxis.{table} x
WHERE x.IsDeleted=0
  {activePredicate}
  AND (@Search=N'' OR x.Code COLLATE Modern_Spanish_100_CI_AI LIKE @Pattern ESCAPE N'~'
      OR x.Name COLLATE Modern_Spanish_100_CI_AI LIKE @Pattern ESCAPE N'~')
  AND
  (
      @Restrict=0
      OR EXISTS
      (
          SELECT 1
          FROM sataxis.PersonAgileRoleAssignment a
          {AgileEffectiveAssignmentQuery.ContextJoin}
          INNER JOIN OPENJSON(@PersonIdsJson) WITH (Id bigint '$') scoped ON scoped.Id=a.PersonId
          WHERE a.IsDeleted=0
            AND {assignmentPredicate}
            {AgileEffectiveAssignmentQuery.CurrentPredicate}
      )
  );";

        var connection = _db.Database.GetDbConnection();
        var close = connection.State != ConnectionState.Open;
        if (close)
        {
            await connection.OpenAsync(cancellationToken);
        }
        try
        {
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            AddParameter(command, "@Search", (search ?? string.Empty).Trim());
            AddParameter(command, "@Restrict", restrictToPreviousScope ? 1 : 0);
            AddParameter(command, "@PersonIdsJson", System.Text.Json.JsonSerializer.Serialize(personIds ?? Array.Empty<long>()));
            AddParameter(command, "@Offset", (page - 1) * pageSize);
            AddParameter(command, "@PageSize", pageSize);

            var items = new List<EnterpriseLookupItem>();
            using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                items.Add(new EnterpriseLookupItem(
                    Convert.ToInt64(reader.GetValue(0)),
                    reader.IsDBNull(1) ? Guid.Empty : reader.GetGuid(1),
                    reader.IsDBNull(2) ? string.Empty : reader.GetString(2),
                    reader.IsDBNull(3) ? string.Empty : reader.GetString(3),
                    DisplayType(type),
                    string.Empty,
                    reader.IsDBNull(4) ? "Activo" : reader.GetString(4),
                    kind,
                    null,
                    null,
                    null,
                    null));
            }
            await reader.NextResultAsync(cancellationToken);
            var total = await reader.ReadAsync(cancellationToken) ? Convert.ToInt32(reader.GetValue(0)) : items.Count;
            return new PagedResult<EnterpriseLookupItem>(items, total, page, pageSize);
        }
        finally
        {
            if (close)
            {
                await connection.CloseAsync();
            }
        }
    }

    private async Task<IReadOnlyList<EnterpriseLookupItem>> GetAgileOptionsByIdsAsync(
        string type,
        IReadOnlyList<long> ids,
        CancellationToken cancellationToken
    )
    {
        var (table, kind) = type switch
        {
            "Tribe" => ("AgileTribe", "Tribe"),
            "Squad" => ("AgileSquad", "Squad"),
            "Chapter" => ("AgileChapter", "Chapter"),
            "Guild" => ("AgileGuild", "Guild"),
            "AgileRole" => ("AgileRole", "AgileRole"),
            _ => throw new InvalidOperationException("Tipo Agile inválido.")
        };

        var sql = $@"
SELECT x.Id,x.PublicId,x.Code,x.Name,COALESCE(x.Status,N'Activo') Status
FROM sataxis.{table} x
INNER JOIN OPENJSON(@IdsJson) WITH (Id bigint '$') selected ON selected.Id=x.Id
WHERE x.IsDeleted=0
ORDER BY x.Name,x.Code,x.Id;";

        var connection = _db.Database.GetDbConnection();
        var close = connection.State != ConnectionState.Open;
        if (close)
        {
            await connection.OpenAsync(cancellationToken);
        }
        try
        {
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            AddParameter(command, "@IdsJson", System.Text.Json.JsonSerializer.Serialize(ids));

            var items = new List<EnterpriseLookupItem>();
            using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                items.Add(new EnterpriseLookupItem(
                    Convert.ToInt64(reader.GetValue(0)),
                    reader.IsDBNull(1) ? Guid.Empty : reader.GetGuid(1),
                    reader.IsDBNull(2) ? string.Empty : reader.GetString(2),
                    reader.IsDBNull(3) ? string.Empty : reader.GetString(3),
                    DisplayType(type),
                    string.Empty,
                    reader.IsDBNull(4) ? "Activo" : reader.GetString(4),
                    kind,
                    null,
                    null,
                    null,
                    null));
            }
            return items;
        }
        finally
        {
            if (close)
            {
                await connection.CloseAsync();
            }
        }
    }

    private static void AddParameter(
        System.Data.Common.DbCommand command,
        string name,
        object value
    )
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value;
        command.Parameters.Add(parameter);
    }

    private async Task<List<long>> ExecuteIdQueryAsync(
        string sql,
        CancellationToken cancellationToken
    )
    {
        var connection = _db.Database.GetDbConnection();
        var close = connection.State != ConnectionState.Open;
        if (close)
        {
            await connection.OpenAsync(cancellationToken);
        }
        try
        {
            using var command = connection.CreateCommand();
            command.CommandText = "DECLARE @effectiveAt datetimeoffset(7)=SYSUTCDATETIME();\n" + sql;
            var result = new List<long>();
            using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                if (!reader.IsDBNull(0))
            {
                result.Add(Convert.ToInt64(reader.GetValue(0)));
            }
            }
            return result.Distinct().ToList();
        }
        finally
        {
            if (close)
            {
                await connection.CloseAsync();
            }
        }
    }

    private static async Task<List<long>> QueryByChunksAsync(
        IReadOnlyList<long> ids,
        Func<long[], Task<List<long>>> query
    )
    {
        var result = new HashSet<long>();
        foreach (var chunk in ids.Where(x => x > 0).Distinct().Chunk(900))
        {
            foreach (var id in await query(chunk))
            {
                result.Add(id);
            }
        }
        return result.OrderBy(x => x).ToList();
    }

    private static async Task<List<Account>> QueryAccountsByChunksAsync(
        IReadOnlyList<long> ids,
        Func<long[], Task<List<Account>>> query
    )
    {
        var result = new Dictionary<long, Account>();
        foreach (var chunk in ids.Where(x => x > 0).Distinct().Chunk(900))
        {
            foreach (var item in await query(chunk))
            {
                result[item.Id] = item;
            }
        }
        return result.Values.ToList();
    }

    private sealed class TechnicalBoundary
    {
        public TechnicalBoundary()
            : this(Array.Empty<long>(), Array.Empty<long>(), Array.Empty<long>(), Array.Empty<long>(), Array.Empty<long>())
        {
        }

        public TechnicalBoundary(
            IEnumerable<long> technicalPlatformIds,
            IEnumerable<long> businessApplicationIds,
            IEnumerable<long> roleIds,
            IEnumerable<long> permissionIds,
            IEnumerable<long> connectorIds
        )
        {
            TechnicalPlatformIds = technicalPlatformIds.ToHashSet();
            BusinessApplicationIds = businessApplicationIds.ToHashSet();
            RoleIds = roleIds.ToHashSet();
            PermissionIds = permissionIds.ToHashSet();
            ConnectorIds = connectorIds.ToHashSet();
        }

        public HashSet<long> TechnicalPlatformIds { get; }
        public HashSet<long> BusinessApplicationIds { get; }
        public HashSet<long> RoleIds { get; }
        public HashSet<long> PermissionIds { get; }
        public HashSet<long> ConnectorIds { get; }

        public void IntersectWith(
            TechnicalBoundary other
        )
        {
            TechnicalPlatformIds.IntersectWith(other.TechnicalPlatformIds);
            BusinessApplicationIds.IntersectWith(other.BusinessApplicationIds);
            RoleIds.IntersectWith(other.RoleIds);
            PermissionIds.IntersectWith(other.PermissionIds);
            ConnectorIds.IntersectWith(other.ConnectorIds);
        }

        public void ExceptWith(
            string dimensionType,
            TechnicalBoundary other
        )
        {
            switch (dimensionType)
            {
                case CertificationTechnicalDimensionTypes.TechnicalPlatform:
                    TechnicalPlatformIds.ExceptWith(other.TechnicalPlatformIds);
                    BusinessApplicationIds.ExceptWith(other.BusinessApplicationIds);
                    RoleIds.ExceptWith(other.RoleIds);
                    PermissionIds.ExceptWith(other.PermissionIds);
                    ConnectorIds.ExceptWith(other.ConnectorIds);
                    break;
                case CertificationTechnicalDimensionTypes.Application:
                    BusinessApplicationIds.ExceptWith(other.BusinessApplicationIds);
                    RoleIds.ExceptWith(other.RoleIds);
                    PermissionIds.ExceptWith(other.PermissionIds);
                    break;
                case CertificationTechnicalDimensionTypes.TechnicalRole:
                    RoleIds.ExceptWith(other.RoleIds);
                    PermissionIds.ExceptWith(other.PermissionIds);
                    break;
                case CertificationTechnicalDimensionTypes.Connector:
                    ConnectorIds.ExceptWith(other.ConnectorIds);
                    RoleIds.ExceptWith(other.RoleIds);
                    PermissionIds.ExceptWith(other.PermissionIds);
                    break;
                case CertificationTechnicalDimensionTypes.TechnicalPermission:
                    PermissionIds.ExceptWith(other.PermissionIds);
                    break;
            }
        }
    }

    private async Task<IReadOnlyList<CertificationScopeDimension>> NormalizeDimensionsAsync(
        IReadOnlyList<CertificationScopeDimension>? dimensions,
        CancellationToken cancellationToken
    )
    {
        var normalized = (dimensions ?? Array.Empty<CertificationScopeDimension>())
            .Where(x => !string.IsNullOrWhiteSpace(x.Type) && x.Ids is { Count: > 0 })
            .Select(x => new CertificationScopeDimension(
                NormalizeType(x.Type),
                x.Ids!.Where(id => id != Guid.Empty).Distinct().ToArray(),
                x.IncludeDescendants))
            .Where(x => x.Ids is { Count: > 0 })
            .Take(8)
            .ToArray();
        var result = new List<CertificationScopeDimension>(normalized.Length);
        foreach (var dimension in normalized)
        {
            result.Add(dimension with
            {
                InternalIds = await ResolveInternalIdsAsync(dimension.Type, dimension.Ids!, cancellationToken)
            });
        }
        return result;
    }

    private async Task<CertificationScopeDefinition> HydrateDefinitionAsync(
        CertificationScopeDefinition definition,
        CancellationToken cancellationToken
    )
    {
        var organizational = new List<CertificationOrganizationalDimension>();
        foreach (var dimension in definition.OrganizationalSelection.Dimensions ?? Array.Empty<CertificationOrganizationalDimension>())
        {
            organizational.Add(dimension with
            {
                InternalIncludedIds = await ResolveInternalIdsAsync(dimension.Type, dimension.IncludedIds, cancellationToken),
                InternalExcludedIds = await ResolveInternalIdsAsync(dimension.Type, dimension.ExcludedIds, cancellationToken)
            });
        }

        var technical = new List<CertificationTechnicalDimension>();
        foreach (var dimension in definition.TechnicalSelection.Dimensions ?? Array.Empty<CertificationTechnicalDimension>())
        {
            technical.Add(dimension with
            {
                InternalIncludedIds = await ResolveInternalIdsAsync(dimension.Type, dimension.IncludedIds, cancellationToken),
                InternalExcludedIds = await ResolveInternalIdsAsync(dimension.Type, dimension.ExcludedIds, cancellationToken)
            });
        }

        return definition with
        {
            OrganizationalSelection = definition.OrganizationalSelection with { Dimensions = organizational },
            TechnicalSelection = definition.TechnicalSelection with { Dimensions = technical }
        };
    }

    private async Task<long[]> ResolveInternalIdsAsync(
        string type,
        IReadOnlyCollection<Guid>? publicIds,
        CancellationToken cancellationToken
    )
    {
        var normalized = (publicIds ?? Array.Empty<Guid>())
            .Where(id => id != Guid.Empty)
            .Distinct()
            .ToArray();
        if (normalized.Length == 0)
        {
            return Array.Empty<long>();
        }

        return NormalizeType(type) switch
        {
            "Company" => await ResolveInternalIdsAsync<Company>(normalized, "Empresas", cancellationToken),
            "Person" => await ResolveInternalIdsAsync<Person>(normalized, "Identidades", cancellationToken),
            "Account" => await ResolveInternalIdsAsync<Account>(normalized, "Cuentas", cancellationToken),
            "OrganizationUnit" => await ResolveInternalIdsAsync<OrganizationUnit>(normalized, "Unidades Organizativas", cancellationToken),
            "CostCenter" => await ResolveInternalIdsAsync<CostCenter>(normalized, "Centros de costo", cancellationToken),
            "Position" => await ResolveInternalIdsAsync<Position>(normalized, "Posiciones", cancellationToken),
            "LaborRole" => await ResolveInternalIdsAsync<LaborRole>(normalized, "Roles Laborales", cancellationToken),
            "TechnicalRole" => await ResolveInternalIdsAsync<TechnicalRole>(normalized, "Roles Técnicos", cancellationToken),
            "TechnicalPermission" or "CriticalPermissions" => await ResolveInternalIdsAsync<TechnicalPermission>(normalized, "Permisos Técnicos", cancellationToken),
            "TechnicalPlatform" => await ResolveInternalIdsAsync<TechnicalPlatform>(normalized, "Plataformas Técnicas", cancellationToken),
            "Application" => await ResolveInternalIdsAsync<BusinessApplication>(normalized, "Aplicaciones", cancellationToken),
            "Connector" => await ResolveInternalIdsAsync<Connector>(normalized, "Conectores", cancellationToken),
            "Tribe" => await ResolveInternalIdsAsync<AgileTribe>(normalized, "Tribes", cancellationToken),
            "Squad" => await ResolveInternalIdsAsync<AgileSquad>(normalized, "Squads", cancellationToken),
            "Chapter" => await ResolveInternalIdsAsync<AgileChapter>(normalized, "Chapters", cancellationToken),
            "Guild" => await ResolveInternalIdsAsync<AgileGuild>(normalized, "Guilds", cancellationToken),
            "AgileRole" => await ResolveInternalIdsAsync<AgileRole>(normalized, "Roles Agile", cancellationToken),
            var invalid => throw new InvalidOperationException($"La dimensión '{invalid}' no tiene resolución de identificadores.")
        };
    }

    private async Task<long[]> ResolveInternalIdsAsync<TEntity>(
        Guid[] publicIds,
        string label,
        CancellationToken cancellationToken
    )
        where TEntity : PublicEntity
    {
        var query = _db.Set<TEntity>().AsNoTracking().IgnoreQueryFilters()
            .Where(entity => publicIds.Contains(entity.PublicId) && !entity.IsDeleted);
        if (typeof(TEntity) == typeof(Person))
        {
            query = query.Where(entity => EF.Property<string>(entity, "EmploymentStatus") == "Active"
                || EF.Property<string>(entity, "EmploymentStatus") == "Activo"
                || EF.Property<string>(entity, "EmploymentStatus") == "");
        }
        else if (typeof(TEntity) == typeof(LaborRole)
            || typeof(TEntity) == typeof(TechnicalRole)
            || typeof(TEntity) == typeof(TechnicalPermission))
        {
            query = query.Where(entity => EF.Property<string>(entity, "Status") == "Active");
        }
        else if (typeof(TEntity) == typeof(AgileTribe)
            || typeof(TEntity) == typeof(AgileSquad)
            || typeof(TEntity) == typeof(AgileChapter)
            || typeof(TEntity) == typeof(AgileGuild)
            || typeof(TEntity) == typeof(AgileRole))
        {
            query = query.Where(entity => EF.Property<string>(entity, "Status") == ""
                || EF.Property<string>(entity, "Status") == "Active"
                || EF.Property<string>(entity, "Status") == "Activo"
                || EF.Property<string>(entity, "Status") == "Pendiente de baja"
                || EF.Property<string>(entity, "Status") == "Baja fallida");
            var today = DateTimeOffset.UtcNow;
            if (typeof(TEntity) == typeof(AgileTribe) || typeof(TEntity) == typeof(AgileSquad))
            {
                query = query.Where(entity =>
                    (!EF.Property<DateTimeOffset?>(entity, "StartDate").HasValue
                        || EF.Property<DateTimeOffset?>(entity, "StartDate") <= today)
                    && (!EF.Property<DateTimeOffset?>(entity, "EndDate").HasValue
                        || EF.Property<DateTimeOffset?>(entity, "EndDate") > today));
                if (typeof(TEntity) == typeof(AgileSquad))
                {
                    var activeTribes = AgileEffectiveAssignmentQuery.TribesAt(_db, today);
                    query = query.Where(entity => activeTribes.Any(tribe => tribe.Id == EF.Property<long>(entity, "TribeId")));
                }
            }
            else if (typeof(TEntity) == typeof(AgileRole))
            {
                query = query.Where(entity =>
                    (!EF.Property<DateTimeOffset?>(entity, "ValidFrom").HasValue
                        || EF.Property<DateTimeOffset?>(entity, "ValidFrom") <= today)
                    && (!EF.Property<DateTimeOffset?>(entity, "ValidTo").HasValue
                        || EF.Property<DateTimeOffset?>(entity, "ValidTo") > today));
            }
        }
        else if (typeof(TEntity) != typeof(Company))
        {
            query = query.Where(entity => EF.Property<string>(entity, "Status") == "Active"
                || EF.Property<string>(entity, "Status") == "Activo"
                || EF.Property<string>(entity, "Status") == "");
        }
        var resolved = await query
            .Select(entity => new { entity.PublicId, entity.Id })
            .ToDictionaryAsync(entity => entity.PublicId, entity => entity.Id, cancellationToken);
        if (resolved.Count != publicIds.Length)
        {
            throw new InvalidOperationException($"Uno o más elementos de {label} no existen, están eliminados o no están activos.");
        }
        return publicIds.Select(id => resolved[id]).ToArray();
    }

    private static bool Contains(
        EnterpriseLookupItem item,
        string term
    )
    {
        return AccentInsensitiveText.Contains(item.Name, term)
           || AccentInsensitiveText.Contains(item.Code, term)
           || AccentInsensitiveText.Contains(item.Secondary, term)
           || AccentInsensitiveText.Contains(item.Description, term);
    }

    private static bool IsAgileType(
        string type
    )
    {
        return type is "Tribe" or "Squad" or "Chapter" or "Guild" or "AgileRole";
    }

    private static string LookupKind(
        string type
    )
    {
        return type switch
    {
        "Company" => "companies",
        "Person" => "persons",
        "Account" => "accounts",
        "OrganizationUnit" => "organization-units",
        "CostCenter" => "costcenters",
        "Position" => "positions",
        "LaborRole" => "laborroles",
        "TechnicalRole" => "roles",
        "TechnicalPermission" or "CriticalPermissions" => "permissions",
        "TechnicalPlatform" => "technicalplatforms",
        "Application" => "applications",
        "Connector" => "connectors",
        "Tribe" => "agile-tribes",
        "Squad" => "agile-squads",
        "Chapter" => "agile-chapters",
        "Guild" => "agile-guilds",
        "AgileRole" => "agile-roles",
        _ => throw new InvalidOperationException($"La dimensión '{type}' no tiene catálogo.")
    };
    }

    private static string NormalizeType(
        string value
    )
    {
        return CertificationScope.NormalizeDimensionType(value);
    }

    private static string DisplayType(
        string type
    )
    {
        return type switch
    {
        "Person" => "Identidad",
        "Account" => "Cuenta",
        "OrganizationUnit" => "Unidad organizativa",
        "CostCenter" => "Centro de costo",
        "Position" => "Posición laboral",
        "LaborRole" => "Rol laboral",
        "TechnicalRole" => "Rol técnico",
        "TechnicalPermission" => "Permiso técnico",
        "CriticalPermissions" => "Permisos críticos",
        "TechnicalPlatform" => "Plataforma Técnica",
        "Application" => "Aplicación",
        "Connector" => "Conector",
        "AgileRole" => "Rol Agile",
        _ => type
    };
    }
}
