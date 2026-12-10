using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.LaborRoles;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Infrastructure.Services;

/// <summary>
/// Catálogo técnico paginado utilizado por los editores Enterprise.
/// La búsqueda y la paginación se resuelven en el servidor. El orden por seguimiento
/// combina el catálogo filtrado con las tareas; el navegador recibe sólo la página solicitada.
/// </summary>
public sealed partial class TechnicalAccessCatalogService : ITechnicalAccessCatalogService
{
    private readonly SataxisDbContext _db;

    public TechnicalAccessCatalogService(
        SataxisDbContext db
    )
    {
        _db = db;
    }

    public Task<TechnicalAccessCatalogPage> SearchTechnicalRolesAsync(
        string? search,
        Guid? businessApplicationId,
        Guid? connectorId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default,
        bool includeInactive = false,
        string? sortBy = null,
        string? sortDir = null,
        IReadOnlyCollection<Guid>? selectedIds = null,
        Guid? receivingTechnicalRoleId = null,
        TechnicalAccessCatalogScope? scope = null
    )
    {
        return SearchRolesInternalAsync(search, businessApplicationId, connectorId, page, pageSize,
            cancellationToken, includeInactive, sortBy, sortDir,
            selectedIds: selectedIds, receivingTechnicalRoleId: receivingTechnicalRoleId, scope: scope);
    }

    public Task<TechnicalAccessCatalogPage> SearchTechnicalPermissionsAsync(
        string? search,
        Guid? businessApplicationId,
        Guid? connectorId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default,
        bool includeInactive = false,
        string? sortBy = null,
        string? sortDir = null,
        IReadOnlyCollection<Guid>? selectedIds = null,
        string? technicalAction = null,
        TechnicalAccessCatalogScope? scope = null
    )
    {
        return SearchPermissionsInternalAsync(search, businessApplicationId, connectorId, page, pageSize,
            cancellationToken, includeInactive, sortBy, sortDir, selectedIds: selectedIds,
            technicalAction: technicalAction, scope: scope);
    }

    public async Task<IReadOnlyList<TechnicalAccessScopeOption>> GetScopesAsync(
        CancellationToken cancellationToken = default
    )
    {
        var rows = await (
            from applicationConnector in _db.BusinessApplicationConnectors.AsNoTracking().IgnoreQueryFilters()
            join application in _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters()
                on applicationConnector.BusinessApplicationId equals application.Id
            join connector in _db.Connectors.AsNoTracking().IgnoreQueryFilters()
                on applicationConnector.ConnectorId equals connector.Id
            join technicalPlatform in _db.TechnicalPlatforms.AsNoTracking().IgnoreQueryFilters()
                on connector.TechnicalConnection.TechnicalPlatformId equals technicalPlatform.Id
            where !applicationConnector.IsDeleted && !application.IsDeleted && !technicalPlatform.IsDeleted && !connector.IsDeleted
                  && !SATAxis.Infrastructure.Persistence.ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters().Any(task =>
                      !task.IsDeleted
                      && task.EntityType == ModelActionExecutionPolicies.BusinessApplicationConnectorEntityType
                      && task.OperationType == ExecutionOperationTypes.Delete
                      && task.EntityId == applicationConnector.Id
                      && (task.Status == ExecutionQueueStatuses.Paused
                          || task.Status == ExecutionQueueStatuses.Scheduled
                          || task.Status == ExecutionQueueStatuses.Queued
                          || task.Status == ExecutionQueueStatuses.Retry
                          || task.Status == ExecutionQueueStatuses.Running))
                  && !ModelChangeAdmissionGuard.OpenRequests(_db).Any(task =>
                      task.EntityType == nameof(BusinessApplicationConnector)
                      && task.OperationType == ExecutionOperationTypes.Delete && task.EntityId == applicationConnector.Id)
                  && application.Status == "Active" && !application.CreationPending
                  && (technicalPlatform.Status == "Active" || technicalPlatform.Status == "Activo" || technicalPlatform.Status == "")
                  && (connector.Status == "Active" || connector.Status == "Activo" || connector.Status == "")
            select new
            {
                TechnicalPlatformId = technicalPlatform.PublicId,
                InternalTechnicalPlatformId = technicalPlatform.Id,
                TechnicalPlatformName = technicalPlatform.Name,
                BusinessApplicationId = application.PublicId,
                InternalBusinessApplicationId = application.Id,
                ApplicationName = application.Name,
                ConnectorId = connector.PublicId,
                InternalConnectorId = connector.Id,
                ConnectorName = connector.Name
            })
            .Distinct()
            .OrderBy(item => item.ApplicationName)
            .ThenBy(item => item.ConnectorName)
            .ToListAsync(cancellationToken);

        return rows.Select(item => new TechnicalAccessScopeOption(
            item.TechnicalPlatformId,
            item.TechnicalPlatformName,
            item.BusinessApplicationId,
            item.ApplicationName,
            item.ConnectorId,
            item.ConnectorName,
            item.InternalTechnicalPlatformId,
            item.InternalBusinessApplicationId,
            item.InternalConnectorId)).ToList();
    }

    public async Task<TechnicalAccessScope> ValidateApplicationConnectorCandidateScopeByInternalIdsAsync(
        long businessApplicationId,
        long connectorId,
        CancellationToken cancellationToken = default
    )
    {
        if (businessApplicationId <= 0)
        {
            throw new InvalidOperationException("Debe seleccionar una aplicación activa.");
        }
        if (connectorId <= 0)
        {
            throw new InvalidOperationException("Debe seleccionar un conector activo para la aplicación.");
        }

        var scope = await (
            from application in _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters()
            from connector in _db.Connectors.AsNoTracking().IgnoreQueryFilters()
            join technicalPlatform in _db.TechnicalPlatforms.AsNoTracking().IgnoreQueryFilters()
                on connector.TechnicalConnection.TechnicalPlatformId equals technicalPlatform.Id
            where application.Id == businessApplicationId
                  && connector.Id == connectorId
                  && !application.IsDeleted && !technicalPlatform.IsDeleted && !connector.IsDeleted
                  && application.Status == "Active" && !application.CreationPending
                  && (technicalPlatform.Status == "Active" || technicalPlatform.Status == "Activo" || technicalPlatform.Status == "")
                  && (connector.Status == "Active" || connector.Status == "Activo" || connector.Status == "")
            select new TechnicalAccessScope(technicalPlatform.Id, application.Id, connector.Id, connector.TechnicalConnectionId))
            .FirstOrDefaultAsync(cancellationToken);

        return scope ?? throw new InvalidOperationException(
            "La Aplicación, el Conector y la Plataforma del Conector deben estar activos.");
    }

    public async Task<TechnicalAccessScope> ValidateScopeByInternalIdsAsync(
        long businessApplicationId,
        long connectorId,
        CancellationToken cancellationToken = default
    )
    {
        if (businessApplicationId <= 0)
        {
            throw new InvalidOperationException("Debe seleccionar una aplicación activa.");
        }
        if (connectorId <= 0)
        {
            throw new InvalidOperationException("Debe seleccionar un conector activo para la aplicación.");
        }

        var definitionApplicationId = _db.ApplicationDefinitionExecution?.ApplicationId;
        if (definitionApplicationId is null && await SATAxis.Infrastructure.Persistence.ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking()
            .AnyAsync(task => !task.IsDeleted && task.EntityType == nameof(BusinessApplication) && task.EntityId == businessApplicationId
                && (task.Status == ExecutionQueueStatuses.Paused || task.Status == ExecutionQueueStatuses.Queued || task.Status == ExecutionQueueStatuses.Running
                    || task.Status == ExecutionQueueStatuses.Scheduled || task.Status == ExecutionQueueStatuses.Retry || task.Status == ExecutionQueueStatuses.Failed), cancellationToken))
            throw new InvalidOperationException("La Aplicación tiene una definición pendiente o fallida.");
        var scope = await (
            from applicationConnector in _db.BusinessApplicationConnectors.AsNoTracking().IgnoreQueryFilters()
            join application in _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters()
                on applicationConnector.BusinessApplicationId equals application.Id
            join connector in _db.Connectors.AsNoTracking().IgnoreQueryFilters()
                on applicationConnector.ConnectorId equals connector.Id
            join technicalPlatform in _db.TechnicalPlatforms.AsNoTracking().IgnoreQueryFilters()
                on connector.TechnicalConnection.TechnicalPlatformId equals technicalPlatform.Id
            where applicationConnector.BusinessApplicationId == businessApplicationId
                  && applicationConnector.ConnectorId == connectorId
                  && !applicationConnector.IsDeleted && !application.IsDeleted && !technicalPlatform.IsDeleted && !connector.IsDeleted
                  && !SATAxis.Infrastructure.Persistence.ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters().Any(task =>
                      !task.IsDeleted
                      && task.EntityType == ModelActionExecutionPolicies.BusinessApplicationConnectorEntityType
                      && task.OperationType == ExecutionOperationTypes.Delete
                      && task.EntityId == applicationConnector.Id
                      && (task.Status == ExecutionQueueStatuses.Paused
                          || task.Status == ExecutionQueueStatuses.Scheduled
                          || task.Status == ExecutionQueueStatuses.Queued
                          || task.Status == ExecutionQueueStatuses.Retry
                          || task.Status == ExecutionQueueStatuses.Running))
                  && !ModelChangeAdmissionGuard.OpenRequests(_db).Any(task =>
                      task.EntityType == nameof(BusinessApplicationConnector)
                      && task.OperationType == ExecutionOperationTypes.Delete && task.EntityId == applicationConnector.Id)
                  && (application.Status == "Active" || definitionApplicationId.HasValue && application.PublicId == definitionApplicationId.Value)
                  && (!application.CreationPending || definitionApplicationId.HasValue && application.PublicId == definitionApplicationId.Value)
                  && (technicalPlatform.Status == "Active" || technicalPlatform.Status == "Activo" || technicalPlatform.Status == "")
                  && (connector.Status == "Active" || connector.Status == "Activo" || connector.Status == "")
            select new TechnicalAccessScope(technicalPlatform.Id, application.Id, connector.Id, connector.TechnicalConnectionId))
            .FirstOrDefaultAsync(cancellationToken);

        return scope ?? throw new InvalidOperationException(
            "La Aplicación, el Conector y la Plataforma del Conector deben estar activos. La Aplicación debe tener asociado ese Conector sin eliminación pendiente.");
    }

    public async Task<IReadOnlyList<TechnicalAccessCatalogItem>> GetTechnicalRolesByInternalIdsAsync(
        IReadOnlyCollection<long> ids,
        CancellationToken cancellationToken = default
    )
    {
        var normalized = NormalizeIds(ids);
        if (normalized.Length == 0)
        {
            return Array.Empty<TechnicalAccessCatalogItem>();
        }

        var rows = await BuildRoleQuery(includeInactive: true)
            .Where(item => normalized.Contains(item.InternalId))
            .OrderBy(item => item.ApplicationName ?? item.TechnicalPlatformName)
            .ThenBy(item => item.Name)
            .ThenBy(item => item.InternalId)
            .ToListAsync(cancellationToken);

        return await WithRoleDestinationsAsync(rows.Select(ToRoleItem).ToArray(), cancellationToken);
    }

    public async Task<IReadOnlyList<TechnicalAccessCatalogItem>> GetTechnicalPermissionsByInternalIdsAsync(
        IReadOnlyCollection<long> ids,
        CancellationToken cancellationToken = default
    )
    {
        var normalized = NormalizeIds(ids);
        if (normalized.Length == 0)
        {
            return Array.Empty<TechnicalAccessCatalogItem>();
        }

        var rows = await BuildPermissionQuery(includeInactive: true)
            .Where(item => normalized.Contains(item.InternalId))
            .OrderBy(item => item.ApplicationName ?? item.TechnicalPlatformName)
            .ThenBy(item => item.Name)
            .ThenBy(item => item.InternalId)
            .ToListAsync(cancellationToken);

        return rows.Select(ToPermissionItem).ToList();
    }

    public async Task<IReadOnlyList<TechnicalAccessCatalogItem>> GetTechnicalRolesByPublicIdsAsync(
        IReadOnlyCollection<Guid> ids,
        CancellationToken cancellationToken = default,
        bool includeInactive = false
    )
    {
        var normalized = NormalizePublicIds(ids);
        if (normalized.Length == 0)
        {
            return Array.Empty<TechnicalAccessCatalogItem>();
        }

        var rows = await BuildRoleQuery(includeInactive)
            .Where(item => normalized.Contains(item.PublicId))
            .Where(item => includeInactive || item.Status == "Active" || item.Status == "Activo" || item.Status == "")
            .OrderBy(item => item.ApplicationName ?? item.TechnicalPlatformName)
            .ThenBy(item => item.Name)
            .ThenBy(item => item.InternalId)
            .ToListAsync(cancellationToken);

        return await WithRoleDestinationsAsync(rows.Select(ToRoleItem).ToArray(), cancellationToken);
    }

    public async Task<IReadOnlyList<TechnicalAccessCatalogItem>> GetTechnicalPermissionsByPublicIdsAsync(
        IReadOnlyCollection<Guid> ids,
        CancellationToken cancellationToken = default,
        bool includeInactive = false
    )
    {
        var normalized = NormalizePublicIds(ids);
        if (normalized.Length == 0)
        {
            return Array.Empty<TechnicalAccessCatalogItem>();
        }

        var rows = await BuildPermissionQuery(includeInactive)
            .Where(item => normalized.Contains(item.PublicId))
            .Where(item => includeInactive || item.Status == "Active" || item.Status == "Activo" || item.Status == "")
            .OrderBy(item => item.ApplicationName ?? item.TechnicalPlatformName)
            .ThenBy(item => item.Name)
            .ThenBy(item => item.InternalId)
            .ToListAsync(cancellationToken);

        return rows.Select(ToPermissionItem).ToList();
    }

    private async Task<TechnicalAccessCatalogPage> SearchRolesInternalAsync(
        string? search,
        Guid? businessApplicationId,
        Guid? connectorId,
        int page,
        int pageSize,
        CancellationToken cancellationToken,
        bool includeInactive,
        string? sortBy,
        string? sortDir,
        bool allForTracking = false,
        string? status = null,
        IReadOnlyCollection<Guid>? selectedIds = null,
        Guid? receivingTechnicalRoleId = null,
        TechnicalAccessCatalogScope? scope = null,
        long[]? reportRootIds = null
    )
    {
        (page, pageSize) = NormalizePaging(page, pageSize);
        var term = search?.Trim();
        var query = BuildRoleQuery(includeInactive);
        if (reportRootIds is not null) query = query.Where(item => reportRootIds.Contains(item.InternalId));
        if (string.Equals(status, "Inactive", StringComparison.OrdinalIgnoreCase))
            query = query.Where(item => item.Status == "Inactive" || item.Status == "Inactivo");
        else if (!includeInactive || string.Equals(status, "Active", StringComparison.OrdinalIgnoreCase))
            query = query.Where(item => item.Status == "Active" || item.Status == "Activo" || item.Status == "");

        if (scope?.MatchDeclaredRoleScope == true)
        {
            if (businessApplicationId.HasValue)
                query = query.Where(item => item.BusinessApplicationPublicId == businessApplicationId);
            if (connectorId.HasValue)
                query = query.Where(item => item.ConnectorPublicId == connectorId);
        }
        else if (businessApplicationId.HasValue || connectorId.HasValue)
        {
            if (_db.Database.IsSqlServer())
            {
                var matchingIds = TechnicalRoleDestinationSql.MatchingIds(_db, businessApplicationId, connectorId);
                query = query.Where(item => matchingIds.Contains(item.InternalId));
            }
            else
            {
                var matchingIds = await FindRolesByDestinationAsync(businessApplicationId, connectorId, cancellationToken, reportRootIds);
                query = query.Where(item => matchingIds.Contains(item.InternalId));
            }
        }
        if (scope?.TechnicalPlatformId is Guid platformId)
            query = query.Where(item => item.TechnicalPlatformPublicId == platformId);
        var connectorType = scope?.ConnectorType?.Trim();
        if (!string.IsNullOrEmpty(connectorType))
            query = query.Where(item => item.ConnectorType == connectorType);
        var criticalities = AccessGovernancePolicyScope.CriticalitiesAtOrAbove(scope?.MinimumCriticality);
        if (criticalities.Length > 0)
            query = query.Where(item => criticalities.Contains(item.Criticality.Trim().ToUpper()));
        if (receivingTechnicalRoleId.HasValue)
        {
            var cycleProducingRoleIds = await GetCycleProducingRoleIdsAsync(
                receivingTechnicalRoleId.Value,
                cancellationToken);
            if (cycleProducingRoleIds.Length > 0)
            {
                query = query.Where(item => !cycleProducingRoleIds.Contains(item.InternalId));
            }
        }
        if (!string.IsNullOrWhiteSpace(term))
        {
            query = SqlServerTextSearch.WhereContains(query, term, _db.Database.IsSqlServer(),
                item => item.Name, item => item.Code, item => item.Description,
                item => item.TechnicalPlatformName, item => item.ApplicationName, item => item.ConnectorName);
        }

        var total = await query.CountAsync(cancellationToken);
        var selectedTotal = selectedIds is { Count: > 0 }
            ? await query.CountAsync(item => selectedIds.Contains(item.PublicId), cancellationToken) : 0;
        Expression<Func<RoleCatalogRow, string?>> sortKey = sortBy?.Trim().ToLowerInvariant() switch
        {
            "technicalplatformname" => item => item.TechnicalPlatformName,
            "applicationname" => item => item.ApplicationName,
            "connectorname" => item => item.ConnectorName,
            "criticality" => item => item.Criticality == "High" ? "Alta"
                : item.Criticality == "Low" ? "Baja"
                : item.Criticality == "Critical" ? "Crítica"
                : item.Criticality == "None" ? "Ninguna" : "Media",
            "status" => item => item.Status == "Active" || item.Status == "Activo" || item.Status == "" ? "Activo"
                : item.Status == "Inactive" || item.Status == "Inactivo" ? "Inactivo"
                : item.Status == "Pending" ? "Pendiente" : item.Status,
            _ => item => item.Name,
        };
        var ordered = string.Equals(sortDir, "desc", StringComparison.OrdinalIgnoreCase)
            ? query.OrderByDescending(sortKey) : query.OrderBy(sortKey);
        var rows = await ordered.ThenBy(item => item.Name)
            .ThenBy(item => item.InternalId)
            .Skip(allForTracking ? 0 : (page - 1) * pageSize)
            .Take(allForTracking ? int.MaxValue : pageSize)
            .ToListAsync(cancellationToken);

        return new TechnicalAccessCatalogPage(await WithRoleDestinationsAsync(rows.Select(ToRoleItem).ToArray(), cancellationToken), total, page, pageSize, selectedTotal);
    }

    private async Task<long[]> GetCycleProducingRoleIdsAsync(
        Guid receivingTechnicalRoleId,
        CancellationToken cancellationToken)
    {
        var receivingInternalId = await _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
            .Where(role => !role.IsDeleted && role.PublicId == receivingTechnicalRoleId)
            .Select(role => (long?)role.Id)
            .SingleOrDefaultAsync(cancellationToken);
        if (!receivingInternalId.HasValue)
        {
            return [];
        }

        var edges = await _db.TechnicalRoleCompositions.AsNoTracking().IgnoreQueryFilters()
            .Select(relation => new
            {
                relation.ReceivingTechnicalRoleId,
                relation.ContributingTechnicalRoleId,
            })
            .ToListAsync(cancellationToken);
        var parentsByChild = edges
            .GroupBy(relation => relation.ContributingTechnicalRoleId)
            .ToDictionary(
                group => group.Key,
                group => group.Select(relation => relation.ReceivingTechnicalRoleId).Distinct().ToArray());
        var excluded = new HashSet<long> { receivingInternalId.Value };
        var pending = new Stack<long>();
        pending.Push(receivingInternalId.Value);
        while (pending.Count > 0)
        {
            var current = pending.Pop();
            if (!parentsByChild.TryGetValue(current, out var parents))
            {
                continue;
            }
            foreach (var parent in parents)
            {
                if (excluded.Add(parent))
                {
                    pending.Push(parent);
                }
            }
        }

        return excluded.ToArray();
    }

    private async Task<TechnicalAccessCatalogPage> SearchPermissionsInternalAsync(
        string? search,
        Guid? businessApplicationId,
        Guid? connectorId,
        int page,
        int pageSize,
        CancellationToken cancellationToken,
        bool includeInactive,
        string? sortBy,
        string? sortDir,
        bool allForTracking = false,
        string? status = null,
        IReadOnlyCollection<Guid>? selectedIds = null,
        string? technicalAction = null,
        TechnicalAccessCatalogScope? scope = null,
        long[]? reportRootIds = null
    )
    {
        (page, pageSize) = NormalizePaging(page, pageSize);
        var term = search?.Trim();
        var query = BuildPermissionQuery(includeInactive);
        if (reportRootIds is not null) query = query.Where(item => reportRootIds.Contains(item.InternalId));
        if (string.Equals(status, "Inactive", StringComparison.OrdinalIgnoreCase))
            query = query.Where(item => item.Status == "Inactive" || item.Status == "Inactivo");
        else if (!includeInactive || string.Equals(status, "Active", StringComparison.OrdinalIgnoreCase))
            query = query.Where(item => item.Status == "Active" || item.Status == "Activo" || item.Status == "");

        query = FilterPermissionScope(query, businessApplicationId, connectorId, scope);
        var normalizedAction = technicalAction?.Trim();
        if (!string.IsNullOrWhiteSpace(normalizedAction))
        {
            query = query.Where(item => item.Action == normalizedAction);
        }
        if (!string.IsNullOrWhiteSpace(term))
        {
            query = SqlServerTextSearch.WhereContains(query, term, _db.Database.IsSqlServer(),
                item => item.Name, item => item.Code, item => item.Description, item => item.Action,
                item => item.ObjectPath, item => item.TechnicalPlatformName,
                item => item.ApplicationName, item => item.ConnectorName);
        }

        var total = await query.CountAsync(cancellationToken);
        var selectedTotal = selectedIds is { Count: > 0 }
            ? await query.CountAsync(item => selectedIds.Contains(item.PublicId), cancellationToken) : 0;
        Expression<Func<PermissionCatalogRow, string?>> sortKey = sortBy?.Trim().ToLowerInvariant() switch
        {
            "technicalplatformname" => item => item.TechnicalPlatformName,
            "applicationname" => item => item.ApplicationName,
            "connectorname" => item => item.ConnectorName,
            "criticality" => item => item.Criticality == "High" ? "Alta"
                : item.Criticality == "Low" ? "Baja"
                : item.Criticality == "Critical" ? "Crítica"
                : item.Criticality == "None" ? "Ninguna" : "Media",
            "status" => item => item.Status == "Active" || item.Status == "Activo" || item.Status == "" ? "Activo"
                : item.Status == "Inactive" || item.Status == "Inactivo" ? "Inactivo"
                : item.Status == "Pending" ? "Pendiente" : item.Status,
            _ => item => item.Name,
        };
        var ordered = string.Equals(sortDir, "desc", StringComparison.OrdinalIgnoreCase)
            ? query.OrderByDescending(sortKey) : query.OrderBy(sortKey);
        var rows = await ordered.ThenBy(item => item.Name)
            .ThenBy(item => item.InternalId)
            .Skip(allForTracking ? 0 : (page - 1) * pageSize)
            .Take(allForTracking ? int.MaxValue : pageSize)
            .ToListAsync(cancellationToken);

        return new TechnicalAccessCatalogPage(rows.Select(ToPermissionItem).ToList(), total, page, pageSize, selectedTotal);
    }

    internal async Task<IReadOnlyList<string>> SearchTechnicalActionsAsync(
        Guid? businessApplicationId, Guid? connectorId, TechnicalAccessCatalogScope scope, CancellationToken cancellationToken)
        => await FilterPermissionScope(BuildPermissionQuery(), businessApplicationId, connectorId, scope)
            .Where(item => (item.Status == "Active" || item.Status == "Activo" || item.Status == "") && item.Action != "")
            .Select(item => item.Action).Distinct().OrderBy(action => action).ToArrayAsync(cancellationToken);

    private static IQueryable<PermissionCatalogRow> FilterPermissionScope(
        IQueryable<PermissionCatalogRow> query, Guid? businessApplicationId, Guid? connectorId, TechnicalAccessCatalogScope? scope)
    {
        if (businessApplicationId.HasValue)
            query = query.Where(item => item.BusinessApplicationPublicId == businessApplicationId);
        if (connectorId.HasValue)
            query = query.Where(item => item.ConnectorPublicId == connectorId);
        if (scope?.TechnicalPlatformId is Guid platformId)
            query = query.Where(item => item.TechnicalPlatformPublicId == platformId);
        var connectorType = scope?.ConnectorType?.Trim();
        if (!string.IsNullOrEmpty(connectorType))
            query = query.Where(item => item.ConnectorType == connectorType);
        var criticalities = AccessGovernancePolicyScope.CriticalitiesAtOrAbove(scope?.MinimumCriticality);
        if (criticalities.Length > 0)
            query = query.Where(item => criticalities.Contains(item.Criticality.Trim().ToUpper()));
        return query;
    }

    private IQueryable<RoleCatalogRow> BuildRoleQuery(bool includeInactive = false)
    {
        var physical = from role in _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
           where !role.IsDeleted && role.MaterializationMode == TechnicalRoleMaterializationModes.PlatformEntitlement
           join application in _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters()
               on role.BusinessApplicationId equals (long?)application.Id
           join connector in _db.Connectors.AsNoTracking().IgnoreQueryFilters()
               on role.ConnectorId equals (long?)connector.Id
           join technicalPlatform in _db.TechnicalPlatforms.AsNoTracking().IgnoreQueryFilters()
               on connector.TechnicalConnection.TechnicalPlatformId equals (long?)technicalPlatform.Id
           where !technicalPlatform.IsDeleted && !application.IsDeleted && !connector.IsDeleted
                 && (includeInactive || technicalPlatform.Status == "Active" || technicalPlatform.Status == "Activo" || technicalPlatform.Status == "")
                 && (includeInactive || application.Status == "Active")
                 && (includeInactive || connector.Status == "Active" || connector.Status == "Activo" || connector.Status == "")
                 && _db.BusinessApplicationConnectors.AsNoTracking().IgnoreQueryFilters().Any(applicationConnector =>
                     !applicationConnector.IsDeleted
                     && applicationConnector.BusinessApplicationId == application.Id
                     && applicationConnector.ConnectorId == connector.Id)
           select new RoleCatalogRow
           {
               InternalId = role.Id,
               PublicId = role.PublicId,
               Code = role.Code,
               Name = role.Name,
               Description = role.Description,
               Status = role.Status,
               Criticality = role.Criticality,
               MaterializationMode = role.MaterializationMode,
                TechnicalPlatformId = technicalPlatform.Id,
                TechnicalPlatformPublicId = technicalPlatform.PublicId,
               TechnicalPlatformName = technicalPlatform.Name,
                BusinessApplicationId = role.BusinessApplicationId,
                BusinessApplicationPublicId = application.PublicId,
               ApplicationName = application.Name,
                ConnectorId = role.ConnectorId,
                ConnectorPublicId = connector.PublicId,
               ConnectorName = connector.Name,
               ConnectorType = connector.TechnicalConnection.Type
           };
        var logical = from role in _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
            where !role.IsDeleted && role.MaterializationMode == TechnicalRoleMaterializationModes.LogicalContainer
            select new RoleCatalogRow
            {
                InternalId = role.Id, PublicId = role.PublicId, Code = role.Code, Name = role.Name,
                Description = role.Description, Status = role.Status, Criticality = role.Criticality,
                MaterializationMode = role.MaterializationMode,
                TechnicalPlatformId = null, TechnicalPlatformPublicId = null, TechnicalPlatformName = null,
                BusinessApplicationId = null, BusinessApplicationPublicId = null, ApplicationName = null,
                ConnectorId = null, ConnectorPublicId = null, ConnectorName = null, ConnectorType = null
            };
        return physical.Concat(logical);
    }

    private IQueryable<PermissionCatalogRow> BuildPermissionQuery(bool includeInactive = false)
    {
        return from permission in _db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters()
           where !permission.IsDeleted
           join application in _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters()
               on permission.BusinessApplicationId equals (long?)application.Id
           join connector in _db.Connectors.AsNoTracking().IgnoreQueryFilters()
               on permission.ConnectorId equals (long?)connector.Id
           join technicalPlatform in _db.TechnicalPlatforms.AsNoTracking().IgnoreQueryFilters()
               on connector.TechnicalConnection.TechnicalPlatformId equals (long?)technicalPlatform.Id
           join resource in _db.TechnicalAccessResources.AsNoTracking().IgnoreQueryFilters()
               on permission.TechnicalAccessResourceId equals resource.Id
           where !technicalPlatform.IsDeleted && !application.IsDeleted && !connector.IsDeleted && !resource.IsDeleted
                  && resource.TechnicalConnectionId == connector.TechnicalConnectionId
                 && (includeInactive || technicalPlatform.Status == "Active" || technicalPlatform.Status == "Activo" || technicalPlatform.Status == "")
                 && (includeInactive || application.Status == "Active")
                 && (includeInactive || connector.Status == "Active" || connector.Status == "Activo" || connector.Status == "")
                 && _db.BusinessApplicationConnectors.AsNoTracking().IgnoreQueryFilters().Any(applicationConnector =>
                     !applicationConnector.IsDeleted
                     && applicationConnector.BusinessApplicationId == application.Id
                     && applicationConnector.ConnectorId == connector.Id)
           select new PermissionCatalogRow
           {
               InternalId = permission.Id,
               PublicId = permission.PublicId,
               Code = permission.Code,
               Name = permission.Name,
               Description = permission.Description,
               Status = permission.Status,
               Criticality = permission.Criticality,
               Action = permission.Action,
               ObjectPath = resource.ResourcePath ?? string.Empty,
                TechnicalPlatformId = connector.TechnicalConnection.TechnicalPlatformId,
                TechnicalPlatformPublicId = technicalPlatform.PublicId,
               TechnicalPlatformName = technicalPlatform.Name,
                BusinessApplicationId = permission.BusinessApplicationId,
                BusinessApplicationPublicId = application.PublicId,
               ApplicationName = application.Name,
                ConnectorId = permission.ConnectorId,
                ConnectorPublicId = connector.PublicId,
               ConnectorName = connector.Name,
               ConnectorType = connector.TechnicalConnection.Type
           };
    }

    private static TechnicalAccessCatalogItem ToRoleItem(
        RoleCatalogRow item
    )
    {
        return new(
            item.PublicId,
            item.Code,
            item.Name,
            item.Description,
            item.Status,
            item.Criticality,
            item.TechnicalPlatformPublicId,
            item.TechnicalPlatformName,
            item.BusinessApplicationPublicId,
            item.ApplicationName,
            item.ConnectorPublicId,
            item.ConnectorName,
            "TechnicalRole",
            item.InternalId,
            item.TechnicalPlatformId,
            item.BusinessApplicationId,
            item.ConnectorId) { MaterializationMode = item.MaterializationMode };
    }

    private static TechnicalAccessCatalogItem ToPermissionItem(
        PermissionCatalogRow item
    )
    {
        return new(
            item.PublicId,
            item.Code,
            item.Name,
            item.Description,
            item.Status,
            item.Criticality,
            item.TechnicalPlatformPublicId,
            item.TechnicalPlatformName,
            item.BusinessApplicationPublicId,
            item.ApplicationName,
            item.ConnectorPublicId,
            item.ConnectorName,
            "TechnicalPermission",
            item.InternalId,
            item.TechnicalPlatformId,
            item.BusinessApplicationId,
            item.ConnectorId) { Action = item.Action };
    }

    private static long[] NormalizeIds(
        IEnumerable<long> ids
    )
    {
        var normalized = ids.Where(id => id > 0).Distinct().ToArray();
        if (normalized.Length > 1000)
        {
            throw new InvalidOperationException("No pueden recuperarse más de 1000 identificadores técnicos por operación.");
        }
        return normalized;
    }

    private static Guid[] NormalizePublicIds(
        IEnumerable<Guid> ids
    )
    {
        var normalized = ids.Where(id => id != Guid.Empty).Distinct().ToArray();
        if (normalized.Length > 1000)
        {
            throw new InvalidOperationException("No pueden recuperarse más de 1000 identificadores técnicos por operación.");
        }
        return normalized;
    }

    private static (int Page, int PageSize) NormalizePaging(
        int page,
        int pageSize
    )
    {
        return (page <= 0 ? 1 : page, Math.Clamp(pageSize, 10, 100));
    }

    private sealed class RoleCatalogRow
    {
        public string MaterializationMode { get; init; } = string.Empty;
        public long InternalId { get; init; }
        public Guid PublicId { get; init; }
        public string Code { get; init; } = string.Empty;
        public string Name { get; init; } = string.Empty;
        public string Description { get; init; } = string.Empty;
        public string Status { get; init; } = string.Empty;
        public string Criticality { get; init; } = string.Empty;
        public long? TechnicalPlatformId { get; init; }
        public Guid? TechnicalPlatformPublicId { get; init; }
        public string? TechnicalPlatformName { get; init; }
        public long? BusinessApplicationId { get; init; }
        public Guid? BusinessApplicationPublicId { get; init; }
        public string? ApplicationName { get; init; }
        public long? ConnectorId { get; init; }
        public Guid? ConnectorPublicId { get; init; }
        public string? ConnectorName { get; init; }
        public string? ConnectorType { get; init; }
    }

    private sealed class PermissionCatalogRow
    {
        public long InternalId { get; init; }
        public Guid PublicId { get; init; }
        public string Code { get; init; } = string.Empty;
        public string Name { get; init; } = string.Empty;
        public string Description { get; init; } = string.Empty;
        public string Status { get; init; } = string.Empty;
        public string Criticality { get; init; } = string.Empty;
        public string Action { get; init; } = string.Empty;
        public string ObjectPath { get; init; } = string.Empty;
        public long? TechnicalPlatformId { get; init; }
        public Guid? TechnicalPlatformPublicId { get; init; }
        public string? TechnicalPlatformName { get; init; }
        public long? BusinessApplicationId { get; init; }
        public Guid? BusinessApplicationPublicId { get; init; }
        public string? ApplicationName { get; init; }
        public long? ConnectorId { get; init; }
        public Guid? ConnectorPublicId { get; init; }
        public string? ConnectorName { get; init; }
        public string? ConnectorType { get; init; }
    }
}
