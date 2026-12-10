using System.Data;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Batch;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class BusinessApplicationManagementService : IBusinessApplicationManagementService
{
    private static readonly string[] ConfiguredActiveStatuses = ["Active"];
    private static readonly string[] ActiveStatuses = ["Active", "Activo"];
    private readonly SataxisDbContext _db;
    private readonly IAuditWriter _audit;
    private readonly IAccessChangeTaskApplicationService? _tasks;
    private readonly IAccessImpactPopulationQuery? _population;
    private readonly IResourcePermissionEvaluator? _permissions;

    public BusinessApplicationManagementService(
        SataxisDbContext db,
        IAuditWriter audit,
        IAccessChangeTaskApplicationService? tasks = null,
        IAccessImpactPopulationQuery? population = null,
        IResourcePermissionEvaluator? permissions = null
    )
    {
        _db = db;
        _audit = audit;
        _tasks = tasks;
        _population = population;
        _permissions = permissions;
    }

    public async Task<PagedResult<BusinessApplication>> ListAsync(
        PagedRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var page = Math.Max(1, request.Page);
        var pageSize = request.PageSize is <= 0 or > 1000 ? 50 : request.PageSize;
        var query = _db.BusinessApplications.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var term = request.Search.Trim();
            query = _db.Database.IsSqlServer()
                ? query.Where(x => EF.Functions.Collate(x.Code, SqlServerTextSearch.SpanishAccentInsensitiveCollation).Contains(term)
                    || EF.Functions.Collate(x.Name, SqlServerTextSearch.SpanishAccentInsensitiveCollation).Contains(term))
                : query.Where(x => x.Code.Contains(term) || x.Name.Contains(term));
        }
        if (request.Filters is { Count: > 0 })
        {
            foreach (var filter in request.Filters)
            {
                if (filter.Key.Equals("businessProcessId", StringComparison.OrdinalIgnoreCase))
                {
                    if (Guid.TryParse(filter.Value, out var processPublicId) && processPublicId != Guid.Empty)
                    {
                        query = query.Where(application =>
                            _db.BusinessApplicationBusinessProcesses.IgnoreQueryFilters().Any(link =>
                                !link.IsDeleted
                                && link.BusinessApplicationId == application.Id
                                && _db.BusinessProcesses.IgnoreQueryFilters().Any(process =>
                                    process.Id == link.BusinessProcessId
                                    && process.PublicId == processPublicId
                                    && !process.IsDeleted)));
                    }
                    continue;
                }
                if (filter.Key.Equals("status", StringComparison.OrdinalIgnoreCase))
                {
                    query = query.Where(x => x.Status == filter.Value);
                }
                else if (filter.Key.Equals("criticality", StringComparison.OrdinalIgnoreCase))
                {
                    query = query.Where(x => x.Criticality == filter.Value);
                }
                else if (filter.Key.Equals("certificationFrequency", StringComparison.OrdinalIgnoreCase))
                {
                    query = query.Where(x => x.CertificationFrequency == filter.Value);
                }
            }
        }

        if (string.Equals(request.SortBy, "governance", StringComparison.OrdinalIgnoreCase))
        {
            if (_db.Database.IsSqlServer())
                return await SataxisEfTransaction.ExecuteReadOnlyAsync(_db, async ct =>
                {
                    var keys = await new ReportService(_db).ReadGovernanceKeyPageAsync(nameof(BusinessApplication),
                        query.Select(application => new { application.Id, application.PublicId, application.Name }),
                        page, pageSize, request.SortDir, ct);
                    var found = await query.Where(application => keys.Ids.Contains(application.Id))
                        .ToDictionaryAsync(application => application.Id, ct);
                    var selected = keys.Ids.Where(found.ContainsKey).Select(id => found[id]).ToArray();
                    await HydratePublicIdentifiersAsync(selected, ct);
                    return new PagedResult<BusinessApplication>(selected, keys.Total, keys.Page, pageSize);
                }, cancellationToken, IsolationLevel.Snapshot);
            var identities = await query.Select(x => new { x.Id, x.PublicId, x.Name }).ToArrayAsync(cancellationToken);
            var summaries = await GovernedOperationSummaryQuery.LatestByEntityAsync(_db, nameof(BusinessApplication),
                identities.ToDictionary(x => x.Id, x => x.PublicId), cancellationToken);
            var labels = identities.Select(x => new { x.Id, x.Name,
                Label = GovernedOperationPresentation.Label(summaries.GetValueOrDefault(x.Id)?.FirstOrDefault()) });
            var comparer = StringComparer.Create(System.Globalization.CultureInfo.GetCultureInfo("es"), true);
            var ordered = string.Equals(request.SortDir, "desc", StringComparison.OrdinalIgnoreCase)
                ? labels.OrderBy(x => x.Label.Length == 0).ThenByDescending(x => x.Label, comparer)
                    .ThenBy(x => x.Name, comparer).ThenBy(x => x.Id)
                : labels.OrderBy(x => x.Label.Length == 0).ThenBy(x => x.Label, comparer)
                    .ThenBy(x => x.Name, comparer).ThenBy(x => x.Id);
            page = Math.Min(page, Math.Max(1, (int)Math.Ceiling((double)identities.Length / pageSize)));
            var ids = ordered.Skip((page - 1) * pageSize).Take(pageSize).Select(x => x.Id).ToArray();
            var found = await query.Where(x => ids.Contains(x.Id)).ToDictionaryAsync(x => x.Id, cancellationToken);
            var trackedItems = ids.Where(found.ContainsKey).Select(id => found[id]).ToArray();
            await HydratePublicIdentifiersAsync(trackedItems, cancellationToken);
            return new(trackedItems, identities.Length, page, pageSize);
        }
        var descending = string.Equals(request.SortDir, "desc", StringComparison.OrdinalIgnoreCase);
        query = request.SortBy?.Trim().ToLowerInvariant() switch
        {
            "code" => descending ? query.OrderByDescending(x => x.Code) : query.OrderBy(x => x.Code),
            "status" => OrderByVisibleStatus(query, descending),
            "criticality" => CatalogLevelDisplayOrdering.Apply(query, nameof(BusinessApplication.Criticality), descending),
            _ => descending
                ? query.OrderBy(x => x.Name == null || x.Name == "").ThenByDescending(x => x.Name)
                    .ThenBy(x => x.Code == null || x.Code == "").ThenByDescending(x => x.Code).ThenBy(x => x.Id)
                : query.OrderBy(x => x.Name == null || x.Name == "").ThenBy(x => x.Name)
                    .ThenBy(x => x.Code == null || x.Code == "").ThenBy(x => x.Code).ThenBy(x => x.Id)
        };
        var total = await query.CountAsync(cancellationToken);
        page = Math.Min(page, Math.Max(1, (int)Math.Ceiling((double)total / pageSize)));
        var items = await query.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);
        await HydratePublicIdentifiersAsync(items, cancellationToken);
        return new PagedResult<BusinessApplication>(items, total, page, pageSize);
    }

    public async Task HydratePublicIdentifiersAsync(
        IReadOnlyCollection<BusinessApplication> applications,
        CancellationToken cancellationToken = default
    )
    {
        if (applications.Count == 0)
        {
            return;
        }

        var applicationIds = applications.Select(x => x.Id).Distinct().ToArray();
        var platformIds = await (
                from link in ApplicationPlatformScopeQuery.From(_db.BusinessApplicationConnectors.AsNoTracking().IgnoreQueryFilters())
                join platform in _db.TechnicalPlatforms.AsNoTracking().IgnoreQueryFilters()
                    on link.TechnicalPlatformId equals platform.Id
                where applicationIds.Contains(link.BusinessApplicationId)
                orderby platform.Name, platform.Id
                select new { link.BusinessApplicationId, platform.PublicId })
            .ToListAsync(cancellationToken);
        var processIds = await (
                from link in _db.BusinessApplicationBusinessProcesses.AsNoTracking().IgnoreQueryFilters()
                join process in _db.BusinessProcesses.AsNoTracking().IgnoreQueryFilters()
                    on link.BusinessProcessId equals process.Id
                where applicationIds.Contains(link.BusinessApplicationId)
                      && !link.IsDeleted
                orderby process.Name, process.Code, link.Id
                select new { link.BusinessApplicationId, process.PublicId })
            .ToListAsync(cancellationToken);
        var personIds = applications
            .SelectMany(x => new[] { x.FunctionalOwnerPersonId, x.TechnicalOwnerPersonId })
            .Where(x => x.HasValue)
            .Select(x => x!.Value)
            .Distinct()
            .ToArray();
        var people = personIds.Length == 0
            ? new Dictionary<long, Guid>()
            : await _db.Persons.AsNoTracking().IgnoreQueryFilters()
                .Where(x => personIds.Contains(x.Id))
                .ToDictionaryAsync(x => x.Id, x => x.PublicId, cancellationToken);
        var pendingTasks = await PendingApplicationDeletions()
            .Where(x => applicationIds.Contains(x.EntityId!.Value))
            .OrderByDescending(x => x.Id)
            .Select(x => new { EntityId = x.EntityId!.Value, x.PublicId })
            .ToListAsync(cancellationToken);
        var pendingByApplication = pendingTasks
            .GroupBy(x => x.EntityId)
            .ToDictionary(x => x.Key, x => (Guid?)x.First().PublicId);
        var pendingStateTasks = await PendingApplicationStateChanges()
            .Where(x => applicationIds.Contains(x.EntityId!.Value))
            .OrderByDescending(x => x.Id)
            .Select(x => new { EntityId = x.EntityId!.Value, x.PublicId, x.OperationType })
            .ToListAsync(cancellationToken);
        var pendingStateByApplication = pendingStateTasks
            .GroupBy(x => x.EntityId)
            .ToDictionary(x => x.Key, x => x.First());

        var modelOperations = await GovernedOperationSummaryQuery.LatestByEntityAsync(_db, nameof(BusinessApplication),
            applications.ToDictionary(x => x.Id, x => x.PublicId), cancellationToken);
        foreach (var application in applications)
        {
            var modelOperation = modelOperations.GetValueOrDefault(application.Id)?.FirstOrDefault(x => x.IsPending || x.ChildSummary.Active > 0);
            application.ModelChangeTaskId = modelOperation?.TaskId;
            application.ModelChangeStatus = modelOperation?.WorkerDispatch?.Status ?? modelOperation?.PresentationState;
            application.TechnicalPlatformPublicIds = platformIds
                .Where(x => x.BusinessApplicationId == application.Id)
                .Select(x => x.PublicId)
                .Distinct()
                .ToArray();
            application.BusinessProcessPublicIds = processIds
                .Where(x => x.BusinessApplicationId == application.Id)
                .Select(x => x.PublicId)
                .Distinct()
                .ToArray();
            application.FunctionalOwnerPersonPublicId = application.FunctionalOwnerPersonId.HasValue
                && people.TryGetValue(application.FunctionalOwnerPersonId.Value, out var functionalOwnerId)
                    ? functionalOwnerId
                    : null;
            application.TechnicalOwnerPersonPublicId = application.TechnicalOwnerPersonId.HasValue
                && people.TryGetValue(application.TechnicalOwnerPersonId.Value, out var technicalOwnerId)
                    ? technicalOwnerId
                    : null;
            application.DeletionPending = pendingByApplication.ContainsKey(application.Id);
            application.DeletionTaskId = pendingByApplication.GetValueOrDefault(application.Id);
            var pendingState = pendingStateByApplication.GetValueOrDefault(application.Id);
            application.StateChangePending = pendingState is not null;
            application.StateChangeTaskId = pendingState?.PublicId;
            application.PendingStateOperation = pendingState?.OperationType;
            var configuredIsActive = ConfiguredActiveStatuses.Contains(application.Status);
            application.EffectiveState = configuredIsActive
                ? new(application.Status, "Active", [])
                : new(application.Status, "Inactive",
                    [new("ConfiguredInactive", $"La Aplicación {application.Code} · {application.Name} está configurada como inactiva.",
                        nameof(BusinessApplication), application.PublicId, $"{application.Code} · {application.Name}")]);
        }
    }

    private IQueryable<ExecutionQueueItem> PendingApplicationDeletions() =>
        CatalogDeletionDisplayQuery.PendingJobs(_db, ModelActionExecutionPolicies.BusinessApplicationEntityType);

    private IQueryable<BusinessApplication> OrderByVisibleStatus(IQueryable<BusinessApplication> query, bool descending)
    {
        var rows = query.Where(x => !x.IsDeleted).Select(x => new
        {
            Entity = x,
            Label = x.Status == "Active" ? "Activo" : "Inactivo"
        });
        var ordered = descending
            ? rows.OrderBy(x => x.Label == null || x.Label == "").ThenByDescending(x => x.Label).ThenBy(x => x.Entity.Id)
            : rows.OrderBy(x => x.Label == null || x.Label == "").ThenBy(x => x.Label).ThenBy(x => x.Entity.Id);
        return ordered.Select(x => x.Entity);
    }

    private IQueryable<ExecutionQueueItem> PendingApplicationStateChanges() =>
        ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                && x.EntityType == ModelActionExecutionPolicies.BusinessApplicationEntityType
                && (x.OperationType == ExecutionOperationTypes.Activate
                    || x.OperationType == ExecutionOperationTypes.Deactivate)
                && x.EntityId.HasValue
                && (x.Status == ExecutionQueueStatuses.Paused || x.Status == ExecutionQueueStatuses.Scheduled
                    || x.Status == ExecutionQueueStatuses.Queued || x.Status == ExecutionQueueStatuses.Retry
                    || x.Status == ExecutionQueueStatuses.Running));

    public async Task<BusinessApplication?> GetAsync(
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        var application = await _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters()
            .SingleOrDefaultAsync(x => x.PublicId == id && !x.IsDeleted, cancellationToken);
        if (application is not null)
        {
            await HydratePublicIdentifiersAsync([application], cancellationToken);
        }
        return application;
    }

    public Task<IReadOnlyList<GovernedEntityStateDto>> GetGovernedStatesAsync(
        CancellationToken cancellationToken = default
    ) => GovernedOperationSummaryQuery.LatestStatesByEntityAsync<BusinessApplication>(
        _db,
        ModelActionExecutionPolicies.BusinessApplicationEntityType,
        cancellationToken);

    public async Task<BusinessApplicationGovernedDetailStateDto?> GetGovernedDetailStateAsync(
        Guid id,
        string scope,
        CancellationToken cancellationToken = default
    )
    {
        var application = await _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters()
            .Where(item => item.PublicId == id && !item.IsDeleted)
            .Select(item => new { item.Id, item.PublicId })
            .SingleOrDefaultAsync(cancellationToken);
        if (application is null)
            return null;

        IReadOnlyList<GovernedEntityStateDto> connectorLinks = [];
        IReadOnlyList<GovernedEntityStateDto> technicalRoles = [];
        IReadOnlyList<GovernedEntityStateDto> technicalPermissions = [];

        if (scope == "connectors")
        {
            var rows = await (
                    from link in _db.BusinessApplicationConnectors.AsNoTracking().IgnoreQueryFilters()
                    join connector in _db.Connectors.AsNoTracking().IgnoreQueryFilters()
                        on link.ConnectorId equals connector.Id
                    where link.BusinessApplicationId == application.Id
                    select new GovernedEntityProjection(link.Id, connector.PublicId, link.IsDeleted))
                .ToArrayAsync(cancellationToken);
            connectorLinks = await ToGovernedStatesAsync(
                ModelActionExecutionPolicies.BusinessApplicationConnectorEntityType,
                rows,
                cancellationToken);
        }
        else if (scope == "accessmodel")
        {
            var roleRows = await _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
                .Where(item => item.BusinessApplicationId == application.Id)
                .Select(item => new GovernedEntityProjection(item.Id, item.PublicId, item.IsDeleted))
                .ToArrayAsync(cancellationToken);
            var permissionRows = await _db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters()
                .Where(item => item.BusinessApplicationId == application.Id)
                .Select(item => new GovernedEntityProjection(item.Id, item.PublicId, item.IsDeleted))
                .ToArrayAsync(cancellationToken);
            technicalRoles = await ToGovernedStatesAsync(
                ModelActionExecutionPolicies.TechnicalRoleEntityType,
                roleRows,
                cancellationToken);
            technicalPermissions = await ToGovernedStatesAsync(
                ModelActionExecutionPolicies.TechnicalPermissionEntityType,
                permissionRows,
                cancellationToken);
        }

        return new BusinessApplicationGovernedDetailStateDto(
            application.PublicId,
            connectorLinks,
            technicalRoles,
            technicalPermissions);
    }

    private async Task<IReadOnlyList<GovernedEntityStateDto>> ToGovernedStatesAsync(
        string entityType,
        IReadOnlyCollection<GovernedEntityProjection> entities,
        CancellationToken cancellationToken)
    {
        var entityPublicIds = entities.ToDictionary(item => item.InternalId, item => item.PublicId);
        var summaries = await GovernedOperationSummaryQuery.LatestByEntityAsync(
            _db,
            entityType,
            entityPublicIds,
            cancellationToken);
        return entities
            .Select(entity => new GovernedEntityStateDto(
                entity.PublicId,
                entity.IsDeleted,
                summaries.GetValueOrDefault(entity.InternalId) ?? []))
            .Where(state => state.GovernedOperations.Count > 0)
            .ToArray();
    }

    public async Task<IReadOnlyList<BusinessApplicationConnectorResponse>?> GetConnectorsAsync(
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        var exists = await _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters()
            .AnyAsync(x => x.PublicId == id && !x.IsDeleted, cancellationToken);
        if (!exists)
        {
            return null;
        }

        var rows = await (
                from application in _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters()
                join link in _db.BusinessApplicationConnectors.AsNoTracking().IgnoreQueryFilters()
                    on application.Id equals link.BusinessApplicationId
                join connector in _db.Connectors.AsNoTracking().IgnoreQueryFilters()
                    on link.ConnectorId equals connector.Id
                where application.PublicId == id
                      && !application.IsDeleted
                      && !link.IsDeleted
                      && !connector.IsDeleted
                orderby connector.Name, connector.Code
                select new BusinessApplicationConnectorRow(
                    link.Id,
                    connector.PublicId,
                    application.PublicId,
                    connector.PublicId,
                    application.RowVersion,
                    link.RowVersion,
                    link.ExternalApplicationIdentifier,
                    _db.TechnicalRoles.IgnoreQueryFilters().Any(access => !access.IsDeleted
                        && access.BusinessApplicationId == application.Id && access.ConnectorId == connector.Id)
                    || _db.TechnicalPermissions.IgnoreQueryFilters().Any(access => !access.IsDeleted
                        && access.BusinessApplicationId == application.Id && access.ConnectorId == connector.Id)))
            .ToListAsync(cancellationToken);
        return await ToConnectorResponsesAsync(rows, cancellationToken);
    }

    public async Task<IReadOnlyList<BusinessApplicationConnectorResponse>> GetAllConnectorsAsync(
        CancellationToken cancellationToken = default
    )
    {
        var rows = await (
                from application in _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters()
                join link in _db.BusinessApplicationConnectors.AsNoTracking().IgnoreQueryFilters()
                    on application.Id equals link.BusinessApplicationId
                join connector in _db.Connectors.AsNoTracking().IgnoreQueryFilters()
                    on link.ConnectorId equals connector.Id
                where !application.IsDeleted
                      && !link.IsDeleted
                      && !connector.IsDeleted
                      && ConfiguredActiveStatuses.Contains(application.Status)
                      && ActiveStatuses.Contains(connector.Status)
                orderby application.Name, connector.Name, connector.Code
                select new BusinessApplicationConnectorRow(
                    link.Id,
                    connector.PublicId,
                    application.PublicId,
                    connector.PublicId,
                    application.RowVersion,
                    link.RowVersion,
                    link.ExternalApplicationIdentifier,
                    _db.TechnicalRoles.IgnoreQueryFilters().Any(access => !access.IsDeleted
                        && access.BusinessApplicationId == application.Id && access.ConnectorId == connector.Id)
                    || _db.TechnicalPermissions.IgnoreQueryFilters().Any(access => !access.IsDeleted
                        && access.BusinessApplicationId == application.Id && access.ConnectorId == connector.Id)))
            .ToListAsync(cancellationToken);
        return await ToConnectorResponsesAsync(rows, cancellationToken);
    }

    public async Task<BusinessApplicationEffectiveAccessResponse?> GetEffectiveAccessAsync(
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        var applicationId = await _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.PublicId == id && !x.IsDeleted)
            .Select(x => (long?)x.Id)
            .SingleOrDefaultAsync(cancellationToken);
        if (!applicationId.HasValue)
        {
            return null;
        }

        var platformIds = await ApplicationPlatformScopeQuery.From(_db.BusinessApplicationConnectors.AsNoTracking().IgnoreQueryFilters())
            .Where(x => x.BusinessApplicationId == applicationId.Value)
            .Select(x => x.TechnicalPlatformId)
            .Distinct()
            .ToArrayAsync(cancellationToken);
        var accountEntities = await _db.Accounts.AsNoTracking().IgnoreQueryFilters()
            .Where(x => platformIds.Contains(x.TechnicalPlatformId) && !x.IsDeleted)
            .OrderBy(x => x.Username).ThenBy(x => x.Id)
            .ToListAsync(cancellationToken);
        var personIds = accountEntities.Where(x => x.PersonId.HasValue).Select(x => x.PersonId!.Value).Distinct().ToArray();
        var people = personIds.Length == 0
            ? []
            : await _db.Persons.AsNoTracking().IgnoreQueryFilters()
                .Where(x => personIds.Contains(x.Id) && !x.IsDeleted)
                .Select(x => new { x.Id, x.PublicId, x.EmployeeNumber, x.FirstName, x.LastName, x.Email, x.EmploymentStatus })
                .ToArrayAsync(cancellationToken);
        var personPublicIds = people.ToDictionary(x => x.Id, x => x.PublicId);
        var platforms = platformIds.Length == 0
            ? new Dictionary<long, Guid>()
            : await _db.TechnicalPlatforms.AsNoTracking().IgnoreQueryFilters()
                .Where(x => platformIds.Contains(x.Id) && !x.IsDeleted)
                .ToDictionaryAsync(x => x.Id, x => x.PublicId, cancellationToken);
        var accounts = accountEntities
            .Where(x => platforms.ContainsKey(x.TechnicalPlatformId))
            .Select(x => new BusinessApplicationAccountResponse(
                x.PublicId,
                x.PersonId.HasValue && personPublicIds.TryGetValue(x.PersonId.Value, out var personPublicId) ? personPublicId : null,
                platforms[x.TechnicalPlatformId],
                x.Username,
                x.Source,
                x.Domain ?? string.Empty,
                x.Status))
            .ToArray();

        var accountIds = accountEntities.Select(x => x.Id).ToArray();
        var roleAssignments = await (
                from assignment in _db.AccountTechnicalRoleAssignments.AsNoTracking().IgnoreQueryFilters()
                join account in _db.Accounts.AsNoTracking().IgnoreQueryFilters() on assignment.AccountId equals account.Id
                join role in _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters() on assignment.TechnicalRoleId equals role.Id
                where accountIds.Contains(assignment.AccountId)
                      && role.BusinessApplicationId == applicationId.Value
                      && !assignment.IsDeleted
                      && !account.IsDeleted
                      && !role.IsDeleted
                select new BusinessApplicationAccountTechnicalRoleResponse(account.PublicId, role.PublicId))
            .Distinct()
            .ToListAsync(cancellationToken);
        var permissionAssignments = await (
                from assignment in _db.AccountTechnicalPermissionAssignments.AsNoTracking().IgnoreQueryFilters()
                join account in _db.Accounts.AsNoTracking().IgnoreQueryFilters() on assignment.AccountId equals account.Id
                join permission in _db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters() on assignment.TechnicalPermissionId equals permission.Id
                where accountIds.Contains(assignment.AccountId)
                      && permission.BusinessApplicationId == applicationId.Value
                      && !assignment.IsDeleted
                      && !account.IsDeleted
                      && !permission.IsDeleted
                select new BusinessApplicationAccountTechnicalPermissionResponse(account.PublicId, permission.PublicId))
            .Distinct()
            .ToListAsync(cancellationToken);

        var personSummaries = people.Select(x => new PersonSummaryResponse(
            x.PublicId, x.EmployeeNumber, x.FirstName, x.LastName,
            string.Join(' ', new[] { x.FirstName, x.LastName }.Where(name => !string.IsNullOrWhiteSpace(name))),
            x.Email, x.EmploymentStatus)).ToArray();
        return new BusinessApplicationEffectiveAccessResponse(id, accounts, roleAssignments, permissionAssignments, personSummaries);
    }

    public Task<BusinessApplicationConnectorResponse?> CreateConnectorAsync(
        Guid id, SaveBusinessApplicationConnectorRequest request, CancellationToken cancellationToken = default
    ) => _db.ApplicationDefinitionExecution is null ? AssignConnectorModelAsync(id, request, cancellationToken)
        : SataxisEfTransaction.ExecuteAsync(_db, async ct =>
    {
        var application = await _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.PublicId == id && !x.IsDeleted)
            .Select(x => new { x.Id, x.PublicId })
            .SingleOrDefaultAsync(ct);
        if (application is null) return null;
        if (await PendingApplicationDeletions().AnyAsync(task => task.EntityId == application.Id, ct))
            throw new ResourceVersionConflictException("La Aplicación tiene una eliminación pendiente.");

        var connector = await _db.Connectors.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.PublicId == request.ConnectorId && !x.IsDeleted)
            .Select(x => new { x.Id, TechnicalPlatformId = x.TechnicalConnection.TechnicalPlatformId })
            .SingleOrDefaultAsync(ct)
            ?? throw new InvalidOperationException("No se encontró el Conector seleccionado.");
        if (await _db.BusinessApplicationConnectors.IgnoreQueryFilters()
                .AnyAsync(x => x.BusinessApplicationId == application.Id && x.ConnectorId == connector.Id && !x.IsDeleted, ct))
            throw new InvalidOperationException("El Conector ya está asociado con la Aplicación.");

        // Una nueva incorporación conserva la relación anterior para sus referencias históricas.
        _db.BusinessApplicationConnectors.Add(new BusinessApplicationConnector
        {
            BusinessApplicationId = application.Id,
            ConnectorId = connector.Id
        });
        await _db.SaveChangesAsync(ct);
        var response = await GetConnectorResponseAsync(application.Id, connector.Id, ct)
            ?? throw new InvalidOperationException("El vínculo se guardó, pero no pudo recuperarse.");
        await _audit.WriteChangeAsync("BusinessApplicationConnectorCreated", nameof(BusinessApplicationConnector),
            application.PublicId, before: null, after: response, context: new { },
            cancellationToken: ct, module: "IAM", category: "Aplicaciones",
            message: "Conector asociado a la Aplicación");
        return response;
    }, cancellationToken, IsolationLevel.Serializable);

    public async Task<long?> ResolveConnectorLinkInternalIdAsync(
        Guid id,
        Guid connectorId,
        CancellationToken cancellationToken = default
    )
    {
        return await (
                from application in _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters()
                join connector in _db.Connectors.AsNoTracking().IgnoreQueryFilters() on connectorId equals connector.PublicId
                join link in _db.BusinessApplicationConnectors.AsNoTracking().IgnoreQueryFilters()
                    on new { BusinessApplicationId = application.Id, ConnectorId = connector.Id }
                    equals new { link.BusinessApplicationId, link.ConnectorId }
                where application.PublicId == id
                      && !application.IsDeleted
                      && !connector.IsDeleted
                      && !link.IsDeleted
                select (long?)link.Id)
            .SingleOrDefaultAsync(cancellationToken);
    }

    private async Task<BusinessApplicationConnectorResponse?> GetConnectorResponseAsync(
        long applicationId,
        long connectorId,
        CancellationToken cancellationToken
    )
    {
        var row = await (
                from application in _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters()
                join link in _db.BusinessApplicationConnectors.AsNoTracking().IgnoreQueryFilters()
                    on application.Id equals link.BusinessApplicationId
                join connector in _db.Connectors.AsNoTracking().IgnoreQueryFilters()
                    on link.ConnectorId equals connector.Id
                where application.Id == applicationId
                      && connector.Id == connectorId
                      && !application.IsDeleted
                      && !link.IsDeleted
                      && !connector.IsDeleted
                select new BusinessApplicationConnectorRow(
                    link.Id,
                    connector.PublicId,
                    application.PublicId,
                    connector.PublicId,
                    application.RowVersion,
                    link.RowVersion,
                    link.ExternalApplicationIdentifier,
                    _db.TechnicalRoles.IgnoreQueryFilters().Any(access => !access.IsDeleted
                        && access.BusinessApplicationId == application.Id && access.ConnectorId == connector.Id)
                    || _db.TechnicalPermissions.IgnoreQueryFilters().Any(access => !access.IsDeleted
                        && access.BusinessApplicationId == application.Id && access.ConnectorId == connector.Id)))
            .SingleOrDefaultAsync(cancellationToken);
        if (row is null)
        {
            return null;
        }
        return (await ToConnectorResponsesAsync([row], cancellationToken))[0];
    }

    private async Task<IReadOnlyList<BusinessApplicationConnectorResponse>> ToConnectorResponsesAsync(
        IReadOnlyList<BusinessApplicationConnectorRow> rows,
        CancellationToken cancellationToken
    )
    {
        if (rows.Count == 0)
        {
            return Array.Empty<BusinessApplicationConnectorResponse>();
        }
        var governedOperations = await GovernedOperationSummaryQuery.LatestByEntityAsync(
            _db,
            ModelActionExecutionPolicies.BusinessApplicationConnectorEntityType,
            rows.ToDictionary(row => row.InternalId, row => row.Id),
            cancellationToken);

        return rows.Select(row =>
        {
            var operations = governedOperations.GetValueOrDefault(row.InternalId) ?? [];
            var pendingDeletion = operations.FirstOrDefault(operation =>
                operation.OperationType == ExecutionOperationTypes.Delete
                && (operation.BlocksEntityOperations));
            return new BusinessApplicationConnectorResponse(
                row.Id,
                row.BusinessApplicationId,
                row.ConnectorId,
                pendingDeletion is not null,
                pendingDeletion?.TaskId)
            {
                RowVersion = row.RowVersion.ToArray(),
                ConfigurationRowVersion = row.ConfigurationRowVersion.ToArray(),
                ExternalApplicationIdentifier = row.ExternalApplicationIdentifier,
                HasTechnicalAccesses = row.HasTechnicalAccesses,
                GovernedOperations = operations
            };
        }).ToList();
    }

    public Task<BusinessApplication> CreateAsync(
        SaveBusinessApplicationRequest request,
        CancellationToken cancellationToken = default
    )
    {
        if (_db.ApplicationDefinitionExecution is null) return CreateModelAsync(request, cancellationToken);
        var connectorIds = request.ConnectorIds?.ToArray() ?? [];
        if (connectorIds.Any(id => id == Guid.Empty))
            throw new InvalidOperationException("Seleccione Conectores válidos para la Aplicación.");
        if (connectorIds.Distinct().Count() != connectorIds.Length)
            throw new InvalidOperationException("No se puede seleccionar el mismo Conector más de una vez.");
        if (connectorIds.Length == 0) return SaveAsync(null, request, cancellationToken);

        return SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            var application = await SaveAsync(null, request, ct);
            foreach (var connectorId in connectorIds)
                await CreateConnectorAsync(application.PublicId, new(connectorId), ct);

            return await GetAsync(application.PublicId, ct)
                ?? throw new InvalidOperationException("No se pudo recuperar la Aplicación creada.");
        }, cancellationToken, IsolationLevel.Serializable);
    }

    public async Task<BusinessApplication?> UpdateAsync(
        Guid id,
        PutBusinessApplicationRequest request,
        CancellationToken cancellationToken = default
    )
    {
        Validator.ValidateObject(request, new ValidationContext(request), validateAllProperties: true);
        request = request.Normalize();
        if (_db.ApplicationDefinitionExecution is null)
        {
            if (await GetAsync(id, cancellationToken) is null) return null;
            // PUT y POST reemplazan el contrato público del perfil. La composición de
            // Conectores pertenece al agregado y no forma parte de esos formularios.
            var result = await SaveDefinitionModelAsync(id, new(request.ToSaveRequest(), Convert.ToBase64String(request.RowVersion), [], [], request.OperationReason)
            {
                RequestedProperties = request.RequestedProperties
                    ?? PartialUpdateContract<PutBusinessApplicationRequest>.EditablePropertyNames(ModelJson).ToArray()
            }, CreateTechnicalModels(), CreateLifecycle(), cancellationToken);
            return result.Application;
        }
        var internalId = await _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.PublicId == id && !x.IsDeleted)
            .Select(x => (long?)x.Id)
            .SingleOrDefaultAsync(cancellationToken);
        if (!internalId.HasValue) return null;
        try
        {
            return await SaveAsync(internalId.Value, request.ToSaveRequest(), cancellationToken, request);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new ResourceVersionConflictException("La Aplicación cambió. Recargue y revise la edición.");
        }
    }

    private Task<BusinessApplication> SaveAsync(
        long? id,
        SaveBusinessApplicationRequest request,
        CancellationToken cancellationToken,
        PutBusinessApplicationRequest? update = null
    ) => SataxisEfTransaction.ExecuteAsync(_db,
        ct => SaveCoreAsync(id, request, ct, update), cancellationToken, IsolationLevel.Serializable);

    private async Task<BusinessApplication> SaveCoreAsync(
        long? id,
        SaveBusinessApplicationRequest request,
        CancellationToken cancellationToken,
        PutBusinessApplicationRequest? update
    )
    {
        BusinessApplication? before = null;
        UpdateIntent? intent = null;
        var requestedStatus = Default(request.Status, "Active");
        BusinessApplicationConfiguredStatuses.EnsureValid(requestedStatus);
        if (id.HasValue)
        {
            before = await _db.BusinessApplications.AsNoTracking().SingleAsync(x => x.Id == id.Value, cancellationToken);
            await HydratePublicIdentifiersAsync([before], cancellationToken);
            if (update is null || !before.RowVersion.SequenceEqual(update.RowVersion))
                throw new ResourceVersionConflictException("La Aplicación cambió. Recargue y revise la edición.");
            var tracked = _db.BusinessApplications.Local.FirstOrDefault(application => application.Id == id.Value);
            if (tracked is not null && !tracked.RowVersion.SequenceEqual(update.RowVersion))
                throw new ResourceVersionConflictException("La Aplicación cambió. Recargue y revise la edición.");
            if (before.DeletionPending)
                throw new ResourceVersionConflictException("La Aplicación tiene una eliminación pendiente.");
            intent = PartialUpdateContract<PutBusinessApplicationRequest>.Describe(
                PutBusinessApplicationRequest.From(before).Normalize(), update, new(JsonSerializerDefaults.Web),
                _db.ApplicationDefinitionExecution?.RequestedProperties ?? update.RequestedProperties);

        }
        var requestedProcessPublicIds = request.BusinessProcessIds?
            .Where(x => x != Guid.Empty)
            .Distinct()
            .ToArray();
        var processIds = Array.Empty<long>();
        if (requestedProcessPublicIds is not null)
        {
            var availableProcesses = await _db.BusinessProcesses.AsNoTracking().IgnoreQueryFilters()
                .Where(x => requestedProcessPublicIds.Contains(x.PublicId) && !x.IsDeleted && !x.CreationPending)
                .Select(x => new { x.Id, x.PublicId, x.Status })
                .ToListAsync(cancellationToken);
            if (availableProcesses.Count != requestedProcessPublicIds.Length)
            {
                throw new InvalidOperationException("Uno o más Procesos de Negocio no existen o fueron eliminados.");
            }

            var existingProcessPublicIds = id.HasValue
                ? await (
                        from link in _db.BusinessApplicationBusinessProcesses.AsNoTracking().IgnoreQueryFilters()
                        join process in _db.BusinessProcesses.AsNoTracking().IgnoreQueryFilters()
                            on link.BusinessProcessId equals process.Id
                        where link.BusinessApplicationId == id.Value && !link.IsDeleted && !process.IsDeleted
                        select process.PublicId)
                    .ToArrayAsync(cancellationToken)
                : Array.Empty<Guid>();
            if (availableProcesses.Any(x => !ActiveStatuses.Contains(x.Status) && !existingProcessPublicIds.Contains(x.PublicId)))
            {
                throw new InvalidOperationException("No se puede agregar un Proceso de Negocio inactivo a la Aplicación.");
            }
            var internalProcessByPublicId = availableProcesses.ToDictionary(x => x.PublicId, x => x.Id);
            processIds = requestedProcessPublicIds.Select(x => internalProcessByPublicId[x]).ToArray();
        }
        var functionalOwnerId = await ResolvePersonIdAsync(request.FunctionalOwnerPersonId, "responsable funcional", cancellationToken);
        var technicalOwnerId = await ResolvePersonIdAsync(request.TechnicalOwnerPersonId, "responsable técnico", cancellationToken);

        if (await _db.BusinessApplications.IgnoreQueryFilters().AnyAsync(x => !x.IsDeleted && x.Code == request.Code.Trim()
            && (!id.HasValue || x.Id != id.Value), cancellationToken))
            throw new InvalidOperationException(DuplicateApplicationCodeMessage);
        if (intent is not null && intent.ChangedProperties.Count == 0 && _db.ApplicationDefinitionExecution is not { Creating: true }) return before!;

        BusinessApplication? saved = null;
        await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            saved = id.HasValue
                ? await _db.BusinessApplications.IgnoreQueryFilters().SingleAsync(x => x.Id == id.Value && !x.IsDeleted, ct)
                : new BusinessApplication();

            if (update is not null && !saved.RowVersion.SequenceEqual(update.RowVersion))
                throw new ResourceVersionConflictException("La Aplicación cambió. Recargue y revise la edición.");

            saved.Code = Required(request.Code, "Código", 64);
            saved.Name = Required(request.Name, "Nombre", 180);
            saved.Description = request.Description?.Trim() ?? string.Empty;
            saved.Criticality = Default(request.Criticality, "Medium");
            saved.FunctionalOwnerPersonId = functionalOwnerId;
            saved.TechnicalOwnerPersonId = technicalOwnerId;
            saved.Status = requestedStatus;
            if (_db.ApplicationDefinitionExecution is { Applying: true }) saved.CreationPending = false;
            saved.CertificationFrequency = Default(request.CertificationFrequency, "Quarterly");
            if (id.HasValue) saved.UpdatedAt = DateTimeOffset.UtcNow;
            if (!id.HasValue)
            {
                _db.BusinessApplications.Add(saved);
            }
            try { await _db.SaveChangesAsync(ct); }
            catch (DbUpdateException error) when (IsUniqueIndexViolation(error, "IX_BusinessApplication_Code"))
            {
                throw new InvalidOperationException(DuplicateApplicationCodeMessage);
            }

            if (requestedProcessPublicIds is not null)
            {
                var processLinks = await _db.BusinessApplicationBusinessProcesses.IgnoreQueryFilters()
                    .Where(x => x.BusinessApplicationId == saved.Id)
                    .ToListAsync(ct);
                foreach (var link in processLinks.Where(x => !processIds.Contains(x.BusinessProcessId) && !x.IsDeleted))
                {
                    _db.BusinessApplicationBusinessProcesses.Remove(link);
                }
                foreach (var processId in processIds)
                {
                    if (processLinks.All(x => x.BusinessProcessId != processId || x.IsDeleted))
                    {
                        _db.BusinessApplicationBusinessProcesses.Add(new BusinessApplicationBusinessProcess
                        {
                            BusinessApplicationId = saved.Id,
                            BusinessProcessId = processId
                        });
                    }
                }
            }

            await _db.SaveChangesAsync(ct);
            saved.BusinessProcessIds = processIds;
            saved.BusinessProcessPublicIds = requestedProcessPublicIds ?? [];
            saved.FunctionalOwnerPersonPublicId = request.FunctionalOwnerPersonId;
            saved.TechnicalOwnerPersonPublicId = request.TechnicalOwnerPersonId;
        }, cancellationToken);

        if (requestedProcessPublicIds is null)
        {
            await HydratePublicIdentifiersAsync(new[] { saved! }, cancellationToken);
        }

        var savedApplication = saved ?? throw new InvalidOperationException("No se conservó la Aplicación guardada.");
        var auditAction = id.HasValue && _db.ApplicationDefinitionExecution is not { Creating: true }
            ? "BusinessApplicationUpdated" : "BusinessApplicationCreated";
        var auditBefore = before is null ? null : PutBusinessApplicationRequest.From(before);
        var auditAfter = PutBusinessApplicationRequest.From(savedApplication);
        var auditContext = new { Intent = intent };
        if (_db.ApplicationDefinitionExecution?.OperationReason is { } appliedReason)
            await _audit.WriteOperationChangeAsync(auditAction, nameof(BusinessApplication), savedApplication.PublicId,
                auditBefore, auditAfter, auditContext, appliedReason.Reason, appliedReason.Context, cancellationToken,
                module: "IAM", category: "Aplicaciones", message: "Aplicación y Procesos de Negocio guardados");
        else if (_db.ApplicationDefinitionExecution?.CapturedReason is { } capturedReason)
            await _audit.WriteCapturedChangeAsync(auditAction, nameof(BusinessApplication), savedApplication.PublicId,
                auditBefore, auditAfter, auditContext, capturedReason, _db.ApplicationDefinitionExecution.CapturedReasonRequired,
                cancellationToken, module: "IAM", category: "Aplicaciones", message: "Aplicación y Procesos de Negocio guardados");
        else
            await _audit.WriteChangeAsync(auditAction, nameof(BusinessApplication), savedApplication.PublicId,
                auditBefore, auditAfter, auditContext, cancellationToken: cancellationToken,
                module: "IAM", category: "Aplicaciones", message: "Aplicación y Procesos de Negocio guardados");

        return await GetAsync(savedApplication.PublicId, cancellationToken)
            ?? throw new InvalidOperationException("No se pudo recuperar la Aplicación guardada.");
    }

    public async Task<BusinessApplicationStateImpactPreview?> PreviewStateChangeAsync(
        Guid id,
        string operation,
        CancellationToken cancellationToken = default)
    {
        var normalizedOperation = operation.Trim();
        if (normalizedOperation is not (ExecutionOperationTypes.Activate or ExecutionOperationTypes.Deactivate))
            throw new ValidationException("La operación debe ser Activate o Deactivate.");
        var application = await _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters()
            .SingleOrDefaultAsync(x => x.PublicId == id && !x.IsDeleted, cancellationToken);
        if (application is null) return null;

        var populationQuery = _population
            ?? throw new InvalidOperationException("No está disponible el servicio que calcula la población de impacto.");
        var population = await populationQuery.GetForBusinessApplicationByInternalIdAsync(application.Id, cancellationToken)
            ?? throw new InvalidOperationException("No se pudo resolver la población afectada por la Aplicación.");
        var roleIds = await _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.BusinessApplicationId == application.Id && !x.IsDeleted
                        && ActiveStatuses.Contains(x.Status))
            .Select(x => x.Id).ToArrayAsync(cancellationToken);
        var permissionIds = await _db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.BusinessApplicationId == application.Id && !x.IsDeleted
                        && ActiveStatuses.Contains(x.Status))
            .Select(x => x.Id).ToArrayAsync(cancellationToken);
        var recipientAccountIds = await (
            from recipient in _db.ApplicationConnectorAccountRecipients.AsNoTracking().IgnoreQueryFilters()
            join link in _db.BusinessApplicationConnectors.AsNoTracking().IgnoreQueryFilters()
                on recipient.BusinessApplicationConnectorId equals link.Id
            join accountConnection in _db.AccountTechnicalConnections.AsNoTracking().IgnoreQueryFilters()
                on recipient.AccountTechnicalConnectionId equals accountConnection.Id
            join account in _db.Accounts.AsNoTracking().IgnoreQueryFilters()
                on accountConnection.AccountId equals account.Id
            where link.BusinessApplicationId == application.Id
                  && !recipient.IsDeleted && !link.IsDeleted && !accountConnection.IsDeleted && !account.IsDeleted
            select account.Id).Distinct().ToArrayAsync(cancellationToken);
        var assignedAccountIds = await _db.AccountTechnicalRoleAssignments.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && roleIds.Contains(x.TechnicalRoleId))
            .Select(x => x.AccountId)
            .Concat(_db.AccountTechnicalPermissionAssignments.AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && permissionIds.Contains(x.TechnicalPermissionId))
                .Select(x => x.AccountId))
            .Distinct().ToArrayAsync(cancellationToken);
        var targetCount = roleIds.Length + permissionIds.Length;
        var activating = normalizedOperation == ExecutionOperationTypes.Activate;
        return new BusinessApplicationStateImpactPreview(
            application.PublicId,
            application.Code,
            application.Name,
            normalizedOperation,
            application.Status,
            activating ? "Active" : "Inactive",
            population.PersonIds.Count,
            recipientAccountIds.Union(assignedAccountIds).Count(),
            roleIds.Length,
            permissionIds.Length,
            activating ? targetCount : 0,
            activating ? 0 : targetCount,
            activating
                ? ["La política SoD se valida antes de aplicar. Un conflicto bloqueante mantiene la Aplicación inactiva.",
                    "Sólo se conceden accesos actualmente esperados; no se restauran fotografías antiguas."]
                : ["Sólo se revocan destinos de esta Aplicación que no sigan requeridos por otra fuente vigente."]);
    }

    public async Task ApplyStateChangeByInternalIdAsync(
        long internalBusinessApplicationId,
        string afterJson,
        long executionQueueItemId,
        CancellationToken cancellationToken = default)
    {
        await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            var task = await _db.ExecutionQueueItems.IgnoreQueryFilters()
                .SingleOrDefaultAsync(x => x.Id == executionQueueItemId && !x.IsDeleted, ct)
                ?? throw new InvalidOperationException("No se encontró la tarea de estado de la Aplicación.");
            if (task.EntityType != nameof(BusinessApplication)
                || task.EntityId != internalBusinessApplicationId
                || task.JobType != ExecutionQueueTypes.AccessModelReconciliation
                || task.Status != ExecutionQueueStatuses.Running
                || task.OperationType is not (ExecutionOperationTypes.Activate or ExecutionOperationTypes.Deactivate))
                throw new InvalidOperationException("La tarea no puede aplicar el cambio de estado de la Aplicación.");
            var snapshot = await _db.AccessChangeEntitySnapshots.SingleAsync(x =>
                x.ExecutionQueueItemId == task.Id
                && x.EntityType == nameof(BusinessApplication)
                && x.EntityId == internalBusinessApplicationId
                && !x.IsDeleted, ct);
            GovernedModelUpdateIntent.RequireSameJson(afterJson, snapshot.AfterJson);
            if (snapshot.AppliedAt.HasValue) return;

            using var beforeDocument = JsonDocument.Parse(snapshot.BeforeJson);
            using var afterDocument = JsonDocument.Parse(snapshot.AfterJson);
            var beforeStatus = ReadStateStatus(beforeDocument.RootElement);
            var desiredStatus = ReadStateStatus(afterDocument.RootElement);
            var desiredIsActive = ConfiguredActiveStatuses.Contains(desiredStatus);
            if (desiredIsActive != (task.OperationType == ExecutionOperationTypes.Activate))
                throw new InvalidOperationException("La operación no coincide con el estado aprobado de la Aplicación.");

            var application = await _db.BusinessApplications.IgnoreQueryFilters()
                .SingleOrDefaultAsync(x => x.Id == internalBusinessApplicationId && !x.IsDeleted, ct)
                ?? throw new InvalidOperationException("La Aplicación ya no está disponible.");
            if (!string.Equals(application.Status, beforeStatus, StringComparison.OrdinalIgnoreCase))
                throw new DbUpdateConcurrencyException("La Aplicación cambió de estado desde la solicitud. No se aplicó la operación.");
            using var payload = JsonDocument.Parse(task.PayloadJson);
            var baseRowVersion = payload.RootElement.TryGetProperty("baseRowVersion", out var version)
                && version.ValueKind == JsonValueKind.String
                ? version.GetString()
                : null;
            UpdateVersion.RequireMatch(baseRowVersion, application.RowVersion);

            application.Status = desiredStatus;
            application.UpdatedAt = DateTimeOffset.UtcNow;
            snapshot.AppliedAt = DateTimeOffset.UtcNow;
            snapshot.EffectiveSnapshotHash = ExecutionQueueModelRegistration.ComputeCanonicalJsonHash(snapshot.AfterJson);
            await _db.SaveChangesAsync(ct);
            await _audit.WriteAsync(
                desiredIsActive ? "BusinessApplicationActivated" : "BusinessApplicationDeactivated",
                nameof(BusinessApplication),
                application.PublicId,
                oldValues: new { Status = beforeStatus },
                newValues: new { Status = desiredStatus, ExecutionQueueItemId = task.PublicId },
                cancellationToken: ct,
                module: "IAM",
                category: "Aplicaciones",
                message: desiredIsActive
                    ? "El Worker reactivó la Aplicación; sus fuentes se conservaron y el acceso esperado se recalcula con el estado vigente."
                    : "El Worker desactivó la Aplicación sin borrar sus fuentes; se reconcilian sólo sus destinos técnicos.");
            var scope = PolicyAccessReconciliationCheckpoint.Read(task.ResultJson);
            await FormalCatalogNotice.CaptureAsync(_db, application, [task.OperationType], scope?.PersonScopes.Keys.ToArray() ?? [], ct, task.Id,
                contextualRecipients: await CatalogResponsibilityNotice.RecipientsAsync(_db, null,
                    await CatalogResponsibilityNotice.ReadApplicationAsync(_db, application, true, ct), ct));
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private static string ReadStateStatus(JsonElement snapshot)
    {
        if (snapshot.ValueKind != JsonValueKind.Object)
            throw new InvalidOperationException("La fotografía de estado de la Aplicación no es válida.");
        foreach (var property in snapshot.EnumerateObject())
            if (property.Name.Equals("Status", StringComparison.OrdinalIgnoreCase)
                && property.Value.ValueKind == JsonValueKind.String
                && !string.IsNullOrWhiteSpace(property.Value.GetString()))
                return property.Value.GetString()!.Trim();
        throw new InvalidOperationException("La fotografía no conserva el estado de la Aplicación.");
    }

    private async Task<long?> ResolvePersonIdAsync(
        Guid? publicId,
        string label,
        CancellationToken cancellationToken
    )
    {
        if (!publicId.HasValue)
        {
            return null;
        }
        var internalId = await _db.Persons.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.PublicId == publicId.Value && !x.IsDeleted && !x.CreationPending)
            .Select(x => (long?)x.Id)
            .SingleOrDefaultAsync(cancellationToken);
        return internalId ?? throw new InvalidOperationException($"No se encontró la Identidad seleccionada como {label}.");
    }

    private static string Required(
        string? value,
        string label,
        int maxLength
    )
    {
        var normalized = value?.Trim() ?? string.Empty;
        if (normalized.Length == 0)
        {
            throw new InvalidOperationException($"{label} es obligatorio.");
        }
        if (normalized.Length > maxLength)
        {
            throw new InvalidOperationException($"{label} no puede superar {maxLength} caracteres.");
        }
        return normalized;
    }

    private static string Default(
        string? value,
        string fallback
    )
    {
        return string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
    }

    private sealed record BusinessApplicationConnectorRow(
        long InternalId,
        Guid Id,
        Guid BusinessApplicationId,
        Guid ConnectorId,
        byte[] RowVersion,
        byte[] ConfigurationRowVersion,
        string ExternalApplicationIdentifier,
        bool HasTechnicalAccesses
    );

    private sealed record GovernedEntityProjection(
        long InternalId,
        Guid PublicId,
        bool IsDeleted
    );
}
