using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Access;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Batch;
using SATAxis.Application.Common;
using SATAxis.Application.LaborRoles;
using SATAxis.Application.Operations;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

/// <summary>
/// Ficha transaccional de Roles y Permisos Técnicos. La definición, la composición,
/// las operaciones técnicas, la auditoría y la tarea gobernada se confirman o
/// revierten como una única unidad de trabajo.
/// </summary>
public sealed partial class TechnicalAccessModelService : ITechnicalAccessModelService
{
    private static readonly string[] PendingStatuses =
    {
        ExecutionQueueStatuses.Paused,
        ExecutionQueueStatuses.Queued,
        ExecutionQueueStatuses.Scheduled,
        ExecutionQueueStatuses.Running,
        ExecutionQueueStatuses.Retry
    };

    private static readonly string[] RequiredPermissionOperationTypes =
    {
        TechnicalPermissionOperationTypes.Query,
        TechnicalPermissionOperationTypes.Grant,
        TechnicalPermissionOperationTypes.Revoke,
        TechnicalPermissionOperationTypes.Verify,
        TechnicalPermissionOperationTypes.Rollback
    };

    private readonly SataxisDbContext _db;
    private readonly ITechnicalAccessCatalogService _catalog;
    private readonly IAuditWriter _audit;
    private readonly IAccessChangeTaskApplicationService _tasks;
    private readonly IAccessImpactPopulationQuery _population;
    private readonly IResourcePermissionEvaluator? _permissions;

    public TechnicalAccessModelService(
        SataxisDbContext db,
        ITechnicalAccessCatalogService catalog,
        IAuditWriter audit,
        IAccessChangeTaskApplicationService tasks,
        IAccessImpactPopulationQuery population,
        IResourcePermissionEvaluator? permissions = null
    )
    {
        _db = db;
        _catalog = catalog;
        _audit = audit;
        _tasks = tasks;
        _population = population;
        _permissions = permissions;
    }

    public async Task<BusinessApplicationTechnicalAccessModel?> GetBusinessApplicationModelAsync(
        Guid businessApplicationId,
        CancellationToken cancellationToken = default
    )
    {
        var internalApplicationId = await TryResolveInternalIdAsync<BusinessApplication>(businessApplicationId, cancellationToken);
        if (!internalApplicationId.HasValue)
        {
            return null;
        }

        var roleRows = await _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.BusinessApplicationId == internalApplicationId.Value && !x.IsDeleted)
            .OrderBy(x => x.Name).ThenBy(x => x.Code).ThenBy(x => x.Id)
            .Select(x => new { x.Id, x.PublicId })
            .ToListAsync(cancellationToken);
        var permissionRows = await _db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.BusinessApplicationId == internalApplicationId.Value && !x.IsDeleted)
            .OrderBy(x => x.Name).ThenBy(x => x.Code).ThenBy(x => x.Id)
            .Select(x => new { x.Id, x.PublicId })
            .ToListAsync(cancellationToken);
        var roleSummaries = await GovernedOperationSummaryQuery.LatestByEntityAsync(
            _db,
            ModelActionExecutionPolicies.TechnicalRoleEntityType,
            roleRows.ToDictionary(row => row.Id, row => row.PublicId),
            cancellationToken);
        var permissionSummaries = await GovernedOperationSummaryQuery.LatestByEntityAsync(
            _db,
            ModelActionExecutionPolicies.TechnicalPermissionEntityType,
            permissionRows.ToDictionary(row => row.Id, row => row.PublicId),
            cancellationToken);

        var pendingRoles = await EntityPendingOperationSummaryQuery.VisibleAsync(_db, nameof(TechnicalRole),
            roleRows.ToDictionary(row => row.Id, row => row.PublicId), roleSummaries, cancellationToken);
        var pendingPermissions = await EntityPendingOperationSummaryQuery.VisibleAsync(_db, nameof(TechnicalPermission),
            permissionRows.ToDictionary(row => row.Id, row => row.PublicId), permissionSummaries, cancellationToken);
        var roles = new List<TechnicalRoleModelReadModel>(roleRows.Count);
        foreach (var roleId in roleRows.Select(row => row.Id))
        {
            var role = await GetTechnicalRoleByInternalIdAsync(
                roleId,
                cancellationToken,
                roleSummaries, pendingRoles);
            if (role is not null)
            {
                roles.Add(role);
            }
        }

        var permissions = new List<TechnicalPermissionModelReadModel>(permissionRows.Count);
        foreach (var permissionId in permissionRows.Select(row => row.Id))
        {
            var permission = await GetTechnicalPermissionByInternalIdAsync(
                permissionId,
                cancellationToken,
                permissionSummaries, pendingPermissions);
            if (permission is not null)
            {
                permissions.Add(permission);
            }
        }

        return new BusinessApplicationTechnicalAccessModel(businessApplicationId, roles, permissions);
    }

    public async Task<TechnicalRoleModelReadModel?> GetTechnicalRoleAsync(
        Guid technicalRoleId,
        CancellationToken cancellationToken = default
    )
    {
        var internalId = await TryResolveInternalIdAsync<TechnicalRole>(technicalRoleId, cancellationToken);
        return internalId.HasValue
            ? await GetTechnicalRoleByInternalIdAsync(internalId.Value, cancellationToken)
            : null;
    }

    private async Task<TechnicalRoleModelReadModel?> GetTechnicalRoleByInternalIdAsync(
        long technicalRoleId,
        CancellationToken cancellationToken,
        IReadOnlyDictionary<long, IReadOnlyList<GovernedOperationSummaryDto>>? summaries = null,
        IReadOnlyDictionary<long, IReadOnlyList<GovernedOperationSummaryDto>>? pendingSummaries = null
    )
    {
        var role = await _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => x.Id == technicalRoleId && !x.IsDeleted, cancellationToken);
        if (role is null)
        {
            return null;
        }
        var publicScope = await (
            from platform in _db.TechnicalPlatforms.AsNoTracking().IgnoreQueryFilters()
            from application in _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters()
            from scopedConnector in _db.Connectors.AsNoTracking().IgnoreQueryFilters()
            where platform.Id == scopedConnector.TechnicalConnection.TechnicalPlatformId
                  && application.Id == role.BusinessApplicationId
                  && scopedConnector.Id == role.ConnectorId
                  && !platform.IsDeleted
                  && !application.IsDeleted
                  && !scopedConnector.IsDeleted
            select new
            {
                TechnicalPlatformId = platform.PublicId,
                BusinessApplicationId = application.PublicId,
                ConnectorId = scopedConnector.PublicId,
                ApplicationStatus = application.Status,
                ApplicationLabel = application.Code + " · " + application.Name
            }).SingleOrDefaultAsync(cancellationToken);
        var isPhysical = role.MaterializationMode == TechnicalRoleMaterializationModes.PlatformEntitlement;
        if (isPhysical && publicScope is null)
            throw new InvalidOperationException("El destino físico del Rol Técnico no pudo resolverse.");

        var permissionIds = await _db.TechnicalRolePermissions.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.TechnicalRoleId == technicalRoleId)
            .OrderBy(x => x.Id)
            .Select(x => x.TechnicalPermissionId)
            .Distinct()
            .ToListAsync(cancellationToken);
        var relations = await _db.TechnicalRoleCompositions.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.ReceivingTechnicalRoleId == technicalRoleId)
            .OrderBy(x => x.Id)
            .ToListAsync(cancellationToken);
        var childIds = relations.Select(x => x.ContributingTechnicalRoleId).Distinct().ToArray();
        var includedRoles = await ReadRoleModelItemsAsync(childIds, cancellationToken);
        var includedRolesById = includedRoles.ToDictionary(x => x.InternalId);
        var operations = await _db.TechnicalRoleOperations.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.TechnicalRoleId == technicalRoleId && !x.IsDeleted)
            .OrderBy(x => x.OperationType)
            .ThenBy(x => x.Id)
            .ToListAsync(cancellationToken);
        var connector = isPhysical
            ? await _db.Connectors.AsNoTracking().IgnoreQueryFilters()
                .FirstAsync(x => x.Id == role.ConnectorId && !x.IsDeleted, cancellationToken)
            : null;
        var connectorOperations = await _db.ConnectorOperationConfigurations.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.ConnectorId == role.ConnectorId
                && !x.IsDeleted)
            .ToListAsync(cancellationToken);
        var resource = role.TechnicalAccessResourceId.HasValue
            ? await _db.TechnicalAccessResources.AsNoTracking().IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => x.Id == role.TechnicalAccessResourceId.Value && !x.IsDeleted, cancellationToken)
            : null;
        if (resource is not null)
        {
            ValidateResourceReadScope(
                resource,
                connector?.TechnicalConnectionId ?? throw new InvalidOperationException("Un contenedor lógico no puede tener Recurso Técnico propio."),
                role.BusinessApplicationId ?? throw new InvalidOperationException("El Rol Técnico físico requiere Aplicación."));
        }

        var population = await _population.GetForTechnicalRoleByInternalIdAsync(technicalRoleId, cancellationToken);
        var governedOperations = summaries?.GetValueOrDefault(technicalRoleId)
            ?? (await GovernedOperationSummaryQuery.LatestByEntityAsync(
                _db,
                ModelActionExecutionPolicies.TechnicalRoleEntityType,
                new Dictionary<long, Guid> { [role.Id] = role.PublicId },
                cancellationToken)).GetValueOrDefault(role.Id)
            ?? [];
        var pending = governedOperations.Count(IsActiveGovernedOperation);
        var destinations = await new TechnicalAccessCatalogService(_db).ReadRoleDestinationsAsync([technicalRoleId], cancellationToken);
        var deletionTaskId = governedOperations.FirstOrDefault(operation =>
            operation.OperationType == ExecutionOperationTypes.Delete
            && IsActiveGovernedOperation(operation))?.TaskId;
        var model = new TechnicalRoleModelReadModel(
            role.PublicId,
            role.Code,
            role.Name,
            publicScope?.TechnicalPlatformId,
            publicScope?.BusinessApplicationId,
            publicScope?.ConnectorId,
            role.Description,
            role.Criticality,
            role.Status,
            EncodeRowVersion(role.RowVersion),
            await ReadPermissionModelItemsAsync(permissionIds, cancellationToken),
            includedRoles,
            population?.PersonIds.Count ?? 0,
            pending,
            role.MaterializationMode,
            role.DefaultTargetScope,
            resource?.PublicId,
            resource is null ? null : ToResourceModel(resource, false),
            relations.Select(relation => new TechnicalRoleRelationModel(
                    includedRolesById[relation.ContributingTechnicalRoleId].Id,
                    includedRolesById.GetValueOrDefault(relation.ContributingTechnicalRoleId))
                {
                    InternalContributingTechnicalRoleId = relation.ContributingTechnicalRoleId
                })
                .ToArray(),
            TechnicalRoleMaterializationModes.Normalize(role.MaterializationMode) == TechnicalRoleMaterializationModes.LogicalContainer
                ? Array.Empty<TechnicalRoleOperationModel>()
                : ToRoleOperationModels(role, operations, connector!, connectorOperations),
            deletionTaskId.HasValue,
            deletionTaskId)
        {
            AllowedActions = connector is null ? [] : ConnectorOperationConfigurationService.SupportedActions(connector.TechnicalConnection.Type),
            Destinations = destinations[technicalRoleId],
            InternalId = role.Id,
            AccessMechanismId = role.AccessMechanismId, Action = role.Action, AccessRight = role.AccessRight,
            ModelChangeTaskId = governedOperations.FirstOrDefault(operation =>
                operation.JobType == ExecutionQueueTypes.RoleModelApplication
                && (IsActiveGovernedOperation(operation)
                    || operation.Status == ExecutionQueueStatuses.Failed && operation.OperationalRecovery == null))?.TaskId,
            GovernedOperations = governedOperations,
            PendingOperations = pendingSummaries?.GetValueOrDefault(role.Id)
                ?? await EntityPendingOperationSummaryQuery.ForEntityAsync(_db, nameof(TechnicalRole), role.Id, role.PublicId, governedOperations, cancellationToken),
            InternalTechnicalPlatformId = connector?.TechnicalConnection.TechnicalPlatformId,
            InternalBusinessApplicationId = role.BusinessApplicationId,
            InternalConnectorId = role.ConnectorId,
            InternalTechnicalAccessResourceId = role.TechnicalAccessResourceId,
            EffectiveState = BuildTechnicalEffectiveness(
                role.Status,
                nameof(TechnicalRole),
                role.PublicId,
                $"{role.Code} · {role.Name}",
                publicScope?.ApplicationStatus,
                publicScope?.BusinessApplicationId,
                publicScope?.ApplicationLabel)
        };
        return await RecoverReservedRoleDefinitionAsync(model, cancellationToken);
    }

    public async Task<TechnicalRoleResolutionPreviewModel> PreviewTechnicalRoleAsync(
        Guid? technicalRoleId,
        string operationType,
        SaveTechnicalRoleModelRequest request,
        CancellationToken cancellationToken = default
    )
    {
        long? internalId = technicalRoleId.HasValue
            ? await ResolveRequiredInternalIdAsync<TechnicalRole>(technicalRoleId.Value, "Rol Técnico", cancellationToken)
            : null;
        if (internalId.HasValue && await HasPendingDeletionAsync(
                ModelActionExecutionPolicies.TechnicalRoleEntityType,
                internalId.Value,
                cancellationToken))
        {
            throw new InvalidOperationException("El Rol Técnico tiene una eliminación pendiente y no puede modificarse.");
        }
        var internalRequest = await ResolveRoleRequestAsync(request, cancellationToken);
        return await PreviewTechnicalRoleByInternalIdAsync(internalId, operationType, internalRequest, cancellationToken);
    }

    private async Task<TechnicalRoleResolutionPreviewModel> PreviewTechnicalRoleByInternalIdAsync(
        long? technicalRoleId,
        string operationType,
        SaveTechnicalRoleModelRequest request,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(request);
        TechnicalAccessConfiguredStatuses.EnsureValid(Clean(request.Status, "Active"));
        var normalizedOperationType = NormalizeOperationType(operationType);
        var code = Required(request.Code, "Código", 64);
        var name = Required(request.Name, "Nombre", 180);
        var materializationMode = TechnicalRoleMaterializationModes.Normalize(request.MaterializationMode);
        var defaultTargetScope = materializationMode == TechnicalRoleMaterializationModes.LogicalContainer
            ? TechnicalRoleOperationTargetScopes.ContentsOnly
            : TechnicalRoleOperationTargetScopes.Normalize(request.DefaultTargetScope);

        var permissionIds = NormalizeIds(request.InternalTechnicalPermissionIds, 1000, "permisos técnicos");
        var requestedRelations = ResolveRoleRelations(request);
        var contributingRoleIds = requestedRelations.Select(x => x.InternalContributingTechnicalRoleId).ToArray();
        if (technicalRoleId.HasValue && contributingRoleIds.Contains(technicalRoleId.Value))
        {
            throw new InvalidOperationException("Un Rol Técnico no puede relacionarse consigo mismo.");
        }

        var scope = await ResolveRoleScopeAsync(request, cancellationToken);
        await ValidateRoleTargetsAsync(permissionIds, contributingRoleIds, scope, cancellationToken);
        await ValidateRoleCompositionAsync(technicalRoleId, request, cancellationToken);

        var connector = scope is null ? null : await _db.Connectors.AsNoTracking().IgnoreQueryFilters()
            .FirstAsync(x => x.Id == scope.ConnectorId && !x.IsDeleted, cancellationToken);
        var operationRequests = request.Operations?.ToArray() ?? Array.Empty<TechnicalRoleOperationModel>();
        ValidateRoleOperations(operationRequests, connector?.TechnicalConnection.Type ?? string.Empty, materializationMode);
        if (scope is not null) await ValidatePreviewRoleResourceAsync(
            request,
            scope,
            connector!.TechnicalConnection.Type,
            materializationMode,
            code,
            name,
            cancellationToken);

        var previewRootId = technicalRoleId ?? -1L;
        if (technicalRoleId.HasValue && !await _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
                .AnyAsync(x => x.Id == technicalRoleId.Value && !x.IsDeleted, cancellationToken))
        {
            throw new InvalidOperationException("No se encontró el Rol Técnico seleccionado.");
        }
        var proposedRole = new TechnicalRole
        {
            Id = previewRootId,
            Code = code,
            Name = name,
            BusinessApplicationId = scope?.BusinessApplicationId,
            ConnectorId = scope?.ConnectorId,
            Description = Clean(request.Description),
            Criticality = Clean(request.Criticality, "Medium"),
            Status = Clean(request.Status, "Active"),
            MaterializationMode = materializationMode,
            DefaultTargetScope = defaultTargetScope,
            TechnicalAccessResourceId = request.InternalTechnicalAccessResourceId,
            AccessMechanismId = request.AccessMechanismId, Action = request.Action, AccessRight = request.AccessRight
        };
        var proposedRelations = requestedRelations.Select(relation => new TechnicalRoleComposition
        {
            ReceivingTechnicalRoleId = previewRootId,
            ContributingTechnicalRoleId = relation.InternalContributingTechnicalRoleId
        }).ToArray();
        var graph = await new TechnicalRoleGraphResolutionService(_db).LoadGraphAsync(
            [previewRootId], role => !role.IsDeleted && (normalizedOperationType == TechnicalPermissionOperationTypes.Revoke
                || IsConfiguredActive(role.Status)), cancellationToken, proposedRole, permissionIds, proposedRelations);
        var roles = graph.Roles;
        var permissions = graph.Permissions;
        var roleIds = roles.Select(x => x.Id).ToArray();

        var roleOperations = await _db.TechnicalRoleOperations.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && roleIds.Contains(x.TechnicalRoleId))
            .ToListAsync(cancellationToken);
        roleOperations.RemoveAll(x => x.TechnicalRoleId == previewRootId);
        roleOperations.AddRange(operationRequests
            .Where(operation => NormalizeOperationType(operation.OperationType) == normalizedOperationType
                && (TechnicalRoleOperationConfigurationSources.Normalize(operation.ConfigurationSource) != TechnicalRoleOperationConfigurationSources.Inherited
                    || !string.IsNullOrWhiteSpace(operation.TargetScope)))
            .Select(operation => ToPreviewRoleOperation(previewRootId, operation)));

        var resolution = new TechnicalRoleExecutionResolver().Resolve(
            new[] { previewRootId },
            normalizedOperationType,
            roles,
            permissions,
            graph.Links,
            graph.Relations,
            roleOperations);

        var connectorIds = roles.Where(role => role.ConnectorId.HasValue).Select(role => role.ConnectorId!.Value)
            .Concat(permissions.Select(permission => permission.ConnectorId)).Distinct().ToArray();
        var connectors = await _db.Connectors.AsNoTracking().IgnoreQueryFilters()
            .Where(value => connectorIds.Contains(value.Id) && !value.IsDeleted).ToDictionaryAsync(value => value.Id, cancellationToken);
        var connectorOperations = await _db.ConnectorOperationConfigurations.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && connectorIds.Contains(x.ConnectorId) && x.OperationType == normalizedOperationType)
            .ToListAsync(cancellationToken);
        var previewPermissionIds = permissionIds
            .Concat(resolution.EffectiveCapabilities.Select(x => x.TechnicalPermissionId))
            .Distinct()
            .ToArray();
        var permissionOperations = await _db.TechnicalPermissionOperations.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                && x.OperationType == normalizedOperationType
                && previewPermissionIds.Contains(x.TechnicalPermissionId))
            .ToListAsync(cancellationToken);

        var rolesById = roles.ToDictionary(x => x.Id);
        var permissionsById = permissions.ToDictionary(x => x.Id);
        var targetDestinations = resolution.Targets.Select(target => target.TargetKind == TechnicalRoleResolvedKinds.TechnicalRole
            ? (ApplicationId: rolesById[target.TargetId].BusinessApplicationId!.Value, ConnectorId: rolesById[target.TargetId].ConnectorId!.Value)
            : (ApplicationId: permissionsById[target.TargetId].BusinessApplicationId, ConnectorId: permissionsById[target.TargetId].ConnectorId)).ToHashSet();
        var applicationIds = targetDestinations.Select(destination => destination.ApplicationId).Distinct().ToArray();
        var applications = await _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters()
            .Where(application => applicationIds.Contains(application.Id) && !application.IsDeleted)
            .ToDictionaryAsync(application => application.Id, cancellationToken);
        var platformIds = connectors.Values.Select(value => value.TechnicalConnection.TechnicalPlatformId).Distinct().ToArray();
        var platforms = await _db.TechnicalPlatforms.AsNoTracking().IgnoreQueryFilters()
            .Where(platform => platformIds.Contains(platform.Id) && !platform.IsDeleted).ToDictionaryAsync(platform => platform.Id, cancellationToken);
        var warnings = resolution.Warnings.ToList();
        var targets = resolution.Targets.Select(target =>
        {
            var targetConnectorId = target.TargetKind == TechnicalRoleResolvedKinds.TechnicalRole
                ? rolesById[target.TargetId].ConnectorId ?? throw new InvalidOperationException("El Rol Técnico físico requiere Conector.")
                : permissionsById[target.TargetId].ConnectorId;
            if (!connectors.TryGetValue(targetConnectorId, out var targetConnector))
                throw new InvalidOperationException("No pudo resolverse el Conector de uno de los destinos del contenedor.");
            var effective = ResolvePreviewTargetOperation(
                target,
                normalizedOperationType,
                targetConnector,
                connectorOperations.Where(operation => operation.ConnectorId == targetConnectorId).ToArray(),
                roleOperations,
                permissionOperations,
                target.TargetKind == TechnicalRoleResolvedKinds.TechnicalRole
                    ? rolesById[target.TargetId].AccessMechanismId : permissionsById[target.TargetId].AccessMechanismId);
            if (effective.ExecutionMode == TechnicalPermissionExecutionModes.Unavailable)
            {
                warnings.Add($"El objetivo {target.TargetKind} {target.TargetId} no tiene disponible la operación {normalizedOperationType}.");
            }

            var role = target.TargetKind == TechnicalRoleResolvedKinds.TechnicalRole
                ? rolesById.GetValueOrDefault(target.TargetId)
                : null;
            var permission = target.TargetKind == TechnicalRoleResolvedKinds.TechnicalPermission
                ? permissionsById.GetValueOrDefault(target.TargetId)
                : null;
            if (!applications.TryGetValue((role?.BusinessApplicationId ?? permission!.BusinessApplicationId), out var targetApplication)
                || !platforms.TryGetValue(targetConnector.TechnicalConnection.TechnicalPlatformId, out var targetPlatform))
                throw new InvalidOperationException("No pudo resolverse la Aplicación o Plataforma de uno de los destinos del contenedor.");
            return new TechnicalRoleResolutionPreviewTargetModel(
                target.TargetKind,
                target.TargetId == previewRootId && !technicalRoleId.HasValue
                    ? null
                    : role?.PublicId ?? permission?.PublicId,
                role?.Code ?? permission?.Code ?? target.TargetId.ToString(),
                role?.Name ?? permission?.Name ?? "Objetivo técnico",
                effective.ExecutionMode,
                effective.Source,
                ToPreviewPaths(target.Paths, rolesById, previewRootId, technicalRoleId.HasValue),
                new TechnicalAccessDestination(targetApplication.PublicId, targetApplication.Name, targetConnector.PublicId,
                    targetConnector.Name, targetPlatform.PublicId, targetPlatform.Name));
        }).ToArray();

        var capabilities = resolution.EffectiveCapabilities.Select(capability =>
        {
            var permission = permissionsById[capability.TechnicalPermissionId];
            return new TechnicalRoleResolutionPreviewCapabilityModel(
                permission.PublicId,
                permission.Code,
                permission.Name,
                ToPreviewPaths(capability.Paths, rolesById, previewRootId, technicalRoleId.HasValue));
        }).ToArray();

        var population = technicalRoleId.HasValue
            ? await _population.GetForTechnicalRoleByInternalIdAsync(technicalRoleId.Value, cancellationToken)
            : null;
        var personIds = population?.PersonIds.Distinct().ToArray() ?? Array.Empty<long>();
        var recipientAccounts = await (from recipient in _db.ApplicationConnectorAccountRecipients.AsNoTracking().IgnoreQueryFilters()
            join association in _db.BusinessApplicationConnectors.AsNoTracking().IgnoreQueryFilters() on recipient.BusinessApplicationConnectorId equals association.Id
            join identity in _db.AccountTechnicalConnections.AsNoTracking().IgnoreQueryFilters() on recipient.AccountTechnicalConnectionId equals identity.Id
            join account in _db.Accounts.AsNoTracking().IgnoreQueryFilters() on identity.AccountId equals account.Id
            join connection in _db.TechnicalConnections.AsNoTracking().IgnoreQueryFilters() on identity.TechnicalConnectionId equals connection.Id
            where !recipient.IsDeleted && !association.IsDeleted && !identity.IsDeleted && !account.IsDeleted
                && !connection.IsDeleted
                && personIds.Contains(recipient.PersonId) && account.PersonId == recipient.PersonId
                && identity.ConnectorId == association.ConnectorId && account.TechnicalPlatformId == connection.TechnicalPlatformId
                && applicationIds.Contains(association.BusinessApplicationId) && connectorIds.Contains(association.ConnectorId)
            select new { AccountId = account.Id, association.BusinessApplicationId, association.ConnectorId }).ToArrayAsync(cancellationToken);
        var impactedAccounts = recipientAccounts.Where(account => targetDestinations.Contains((account.BusinessApplicationId, account.ConnectorId)))
            .Select(account => account.AccountId).Distinct().Count();

        return new TechnicalRoleResolutionPreviewModel(
            normalizedOperationType,
            resolution.ResolutionFingerprint,
            targets,
            capabilities,
            personIds.Length,
            impactedAccounts,
            warnings.Distinct(StringComparer.Ordinal).ToArray());
    }

    public async Task<TechnicalRoleModelReadModel> SaveTechnicalRoleAsync(
        Guid? technicalRoleId,
        SaveTechnicalRoleModelRequest request,
        CancellationToken cancellationToken = default
    )
    {
        long? internalId = technicalRoleId.HasValue
            ? await ResolveRequiredInternalIdAsync<TechnicalRole>(technicalRoleId.Value, "Rol Técnico", cancellationToken)
            : null;
        var current = internalId.HasValue
            ? await GetTechnicalRoleByInternalIdAsync(internalId.Value, cancellationToken) : null;
        var internalRequest = await ResolveRoleRequestAsync(request, cancellationToken, current);
        return await SaveTechnicalRoleByInternalIdAsync(internalId, internalRequest, cancellationToken,
            applyProposal: _db.ApplicationDefinitionExecution is { Applying: true } scope && request.BusinessApplicationId == scope.ApplicationId,
            operationReason: _db.ApplicationDefinitionExecution?.OperationReason);
    }

    private async Task<TechnicalRoleModelReadModel> SaveTechnicalRoleByInternalIdAsync(
        long? technicalRoleId,
        SaveTechnicalRoleModelRequest request,
        CancellationToken cancellationToken,
        bool applyProposal = false,
        OperationReasonContinuation? operationReason = null
    )
    {
        ArgumentNullException.ThrowIfNull(request);
        TechnicalAccessConfiguredStatuses.EnsureValid(Clean(request.Status, "Active"));
        var code = Required(request.Code, "Código", 64);
        var name = Required(request.Name, "Nombre", 180);
        var materializationMode = TechnicalRoleMaterializationModes.Normalize(request.MaterializationMode);
        var defaultTargetScope = materializationMode == TechnicalRoleMaterializationModes.LogicalContainer
            ? TechnicalRoleOperationTargetScopes.ContentsOnly
            : TechnicalRoleOperationTargetScopes.Normalize(request.DefaultTargetScope);
        var permissionIds = NormalizeIds(request.InternalTechnicalPermissionIds, 1000, "permisos técnicos");
        var roleRelations = ResolveRoleRelations(request);
        var childIds = roleRelations.Select(x => x.InternalContributingTechnicalRoleId).ToArray();
        var operationRequests = request.Operations?.ToArray() ?? Array.Empty<TechnicalRoleOperationModel>();
        if (!technicalRoleId.HasValue && !applyProposal)
            await CatalogResourcePermissions.RequireAsync(SubmissionPermissions, nameof(TechnicalRole),
                TechnicalCreationActions(HasCustomOperations(operationRequests), permissionIds.Length > 0 || roleRelations.Length > 0), cancellationToken);
        if (technicalRoleId.HasValue && childIds.Contains(technicalRoleId.Value))
        {
            throw new InvalidOperationException("Un Rol Técnico no puede relacionarse consigo mismo.");
        }

        var before = technicalRoleId.HasValue ? await GetTechnicalRoleByInternalIdAsync(technicalRoleId.Value, cancellationToken) : null;
        if (technicalRoleId.HasValue && before is null)
        {
            throw new InvalidOperationException("No se encontró el Rol Técnico seleccionado.");
        }

        if (before is not null && !applyProposal)
        {
            if (before.Status == "Pending") UpdateVersion.RequireMatch(request.RowVersion, Convert.FromBase64String(before.RowVersion));
            return await ProposeTechnicalRoleAsync(before, request, before.Status == "Pending", cancellationToken);
        }
        if (before is not null && PreservesLegacyRoleDestination(before, request))
            return await ApplyLegacyRoleProfileAsync(before, request, operationReason, cancellationToken);
        if (before is not null && applyProposal
            && (before.BusinessApplicationId != request.BusinessApplicationId || before.ConnectorId != request.ConnectorId
                || before.MaterializationMode != materializationMode
                || before.Action != request.Action || before.AccessRight != request.AccessRight
                || before.AccessMechanismId != request.AccessMechanismId
                || before.TechnicalAccessResourceId != request.TechnicalAccessResourceId)
            && await HasRoleDestinationDependenciesAsync(before.InternalId, cancellationToken)
            && !await CanCorrectRoleResourceAsync(before, request, cancellationToken))
            throw new InvalidOperationException("El Rol Técnico adquirió dependencias que impiden aplicar el cambio de destino físico.");

        var savedId = 0L;
        await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var scope = await ResolveRoleScopeAsync(request, ct);
            await ValidateRoleTargetsAsync(permissionIds, childIds, scope, ct);
            await ValidateNoRoleCycleAsync(technicalRoleId, childIds, ct);
            await ValidateRoleCompositionAsync(technicalRoleId, request, ct);
            var connector = scope is null ? null : await _db.Connectors.IgnoreQueryFilters()
                .FirstAsync(x => x.Id == scope.ConnectorId && !x.IsDeleted, ct);
            ValidateRoleOperations(operationRequests, connector?.TechnicalConnection.Type ?? string.Empty, materializationMode);

            TechnicalAccessResource? technicalAccessResource = null;
            if (materializationMode == TechnicalRoleMaterializationModes.LogicalContainer)
            {
                if (request.InternalTechnicalAccessResourceId.HasValue || request.ResolvedResource is not null)
                {
                    throw new InvalidOperationException("Un Rol Técnico que sólo es contenedor lógico no debe definir un Recurso Técnico propio.");
                }
            }
            else
            {
                technicalAccessResource = request.ResolvedResource is not null
                    ? await ResolveOrCreateTechnicalAccessResourceAsync(
                        request.ResolvedResource,
                        scope!,
                        connector!.TechnicalConnection.Type,
                        code,
                        name,
                        ct)
                    : await ResolveSelectedTechnicalAccessResourceAsync(request.InternalTechnicalAccessResourceId, scope!, ct);
                ValidateResourceLocator(connector!.TechnicalConnection.Type, technicalAccessResource);
            }

            var duplicate = await _db.TechnicalRoles.IgnoreQueryFilters()
                .AnyAsync(x => x.BusinessApplicationId == request.InternalBusinessApplicationId
                               && x.ConnectorId == request.InternalConnectorId
                               && x.Code == code
                               && (!technicalRoleId.HasValue || x.Id != technicalRoleId.Value), ct);
            if (duplicate)
            {
                throw new InvalidOperationException("Ya existe un Rol Técnico con el mismo código.");
            }

            TechnicalRole role;
            if (technicalRoleId.HasValue)
            {
                role = await _db.TechnicalRoles.IgnoreQueryFilters()
                    .FirstAsync(x => x.Id == technicalRoleId.Value && !x.IsDeleted, ct);
                ApplyRowVersion(_db.Entry(role), request.RowVersion);
            }
            else
            {
                role = new TechnicalRole();
                _db.TechnicalRoles.Add(role);
            }

            role.Code = code;
            role.Name = name;
            role.MaterializationMode = materializationMode;
            role.DefaultTargetScope = defaultTargetScope;
            role.BusinessApplicationId = scope?.BusinessApplicationId;
            role.ConnectorId = scope?.ConnectorId;
            if (connector is not null) ConnectorAccessMechanisms.Resolve(connector, request.AccessMechanismId, request.Action);
            if (materializationMode == TechnicalRoleMaterializationModes.LogicalContainer && request.AccessMechanismId.HasValue)
                throw new InvalidOperationException("Un Rol lógico no utiliza un mecanismo físico.");
            role.AccessMechanismId = request.AccessMechanismId;
            role.Action = request.Action;
            role.AccessRight = request.AccessRight;
            role.TechnicalAccessResourceId = technicalAccessResource?.Id;
            role.Description = Clean(request.Description);
            role.Criticality = Clean(request.Criticality, "Medium");
            role.Status = applyProposal ? Clean(request.Status, "Active") : "Pending";
            role.UpdatedAt = DateTimeOffset.UtcNow;
            await _db.SaveChangesAsync(ct);
            savedId = role.Id;

            if (applyProposal)
            {
                await SyncRolePermissionsAsync(role, permissionIds, ct);
                await SyncRoleRelationsAsync(role, roleRelations, ct);
                await UpsertRoleOperationsAsync(
                role,
                materializationMode == TechnicalRoleMaterializationModes.LogicalContainer
                    ? Array.Empty<TechnicalRoleOperationModel>()
                    : operationRequests,
                connector?.TechnicalConnection.Type ?? string.Empty,
                    ct);
            }
            await _db.SaveChangesAsync(ct);

            var after = new
            {
                role.Id,
                role.Code,
                role.Name,
                role.Action, role.AccessRight,
                role.MaterializationMode,
                role.DefaultTargetScope,
                TechnicalPlatformId = scope?.TechnicalPlatformId,
                role.BusinessApplicationId,
                role.ConnectorId,
                role.TechnicalAccessResourceId,
                role.Description,
                role.Criticality,
                role.Status,
                TechnicalPermissionIds = permissionIds,
                RoleRelations = roleRelations,
                Operations = materializationMode == TechnicalRoleMaterializationModes.LogicalContainer
                    ? Array.Empty<TechnicalRoleOperationModel>()
                    : operationRequests
            };
            var currentModel = await GetTechnicalRoleByInternalIdAsync(role.Id, ct)
                ?? throw new InvalidOperationException("El Rol Técnico se guardó, pero no pudo obtenerse su fotografía efectiva.");

            if (!applyProposal)
            {
                if (technicalAccessResource is not null)
                    request = request with
                    {
                        TechnicalAccessResourceId = technicalAccessResource.PublicId,
                        InternalTechnicalAccessResourceId = technicalAccessResource.Id,
                        Resource = PutTechnicalRoleResourceRequest.From(ToResourceModel(technicalAccessResource, true)),
                        ResolvedResource = ToResourceModel(technicalAccessResource, true)
                    };
                await ProposeTechnicalRoleAsync(currentModel, request, true, ct);
                return;
            }

            var appliedReason = operationReason
                ?? throw new InvalidOperationException("La aplicación del Rol Técnico no conserva la procedencia de Motivo.");
            await _audit.WriteOperationReasonAsync(
                technicalRoleId.HasValue ? "UpdateTechnicalRoleModel" : "CreateTechnicalRoleModel",
                nameof(TechnicalRole),
                role.PublicId,
                before,
                after,
                appliedReason.Reason, appliedReason.Context, ct,
                module: "Catálogo funcional",
                category: "Modelo de acceso",
                severity: "Information",
                eventType: "TechnicalRoleModelChanged",
                message: "Propuesta del Rol Técnico aplicada al modelo interno; falta reconciliar y verificar sus destinos.");

        }, cancellationToken, IsolationLevel.Serializable);

        return await GetTechnicalRoleByInternalIdAsync(savedId, cancellationToken)
               ?? throw new InvalidOperationException("El Rol Técnico se guardó, pero no pudo recuperarse.");
    }

    public async Task<TechnicalPermissionModelReadModel?> GetTechnicalPermissionAsync(
        Guid technicalPermissionId,
        CancellationToken cancellationToken = default
    )
    {
        var internalId = await TryResolveInternalIdAsync<TechnicalPermission>(technicalPermissionId, cancellationToken);
        return internalId.HasValue
            ? await GetTechnicalPermissionByInternalIdAsync(internalId.Value, cancellationToken)
            : null;
    }

    private async Task<TechnicalPermissionModelReadModel?> GetTechnicalPermissionByInternalIdAsync(
        long technicalPermissionId,
        CancellationToken cancellationToken,
        IReadOnlyDictionary<long, IReadOnlyList<GovernedOperationSummaryDto>>? summaries = null,
        IReadOnlyDictionary<long, IReadOnlyList<GovernedOperationSummaryDto>>? pendingSummaries = null
    )
    {
        var permission = await _db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => x.Id == technicalPermissionId && !x.IsDeleted, cancellationToken);
        if (permission is null)
        {
            return null;
        }
        var operations = await _db.TechnicalPermissionOperations.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.TechnicalPermissionId == technicalPermissionId && !x.IsDeleted)
            .OrderBy(x => x.OperationType)
            .ThenBy(x => x.Id)
            .ToListAsync(cancellationToken);
        var resource = await _db.TechnicalAccessResources.AsNoTracking().IgnoreQueryFilters()
            .FirstAsync(x => x.Id == permission.TechnicalAccessResourceId && !x.IsDeleted, cancellationToken);
        var connector = await _db.Connectors.AsNoTracking().IgnoreQueryFilters()
            .FirstAsync(x => x.Id == permission.ConnectorId && !x.IsDeleted, cancellationToken);
        var technicalPlatform = await (
                from connection in _db.TechnicalConnections.AsNoTracking().IgnoreQueryFilters()
                join platform in _db.TechnicalPlatforms.AsNoTracking().IgnoreQueryFilters()
                    on connection.TechnicalPlatformId equals platform.Id
                where connection.Id == connector.TechnicalConnectionId
                      && !connection.IsDeleted
                      && !platform.IsDeleted
                select new { InternalId = platform.Id, platform.PublicId })
            .SingleAsync(cancellationToken);
        ValidateResourceReadScope(resource, connector.TechnicalConnectionId, permission.BusinessApplicationId);
        var application = await _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.Id == permission.BusinessApplicationId && !x.IsDeleted)
            .Select(x => new { x.PublicId, x.Status, Label = x.Code + " · " + x.Name })
            .SingleAsync(cancellationToken);
        var connectorOperations = await _db.ConnectorOperationConfigurations.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.ConnectorId == connector.Id
                && !x.IsDeleted)
            .ToListAsync(cancellationToken);
        var technicalRoleIds = await (
                from relation in _db.TechnicalRolePermissions.AsNoTracking().IgnoreQueryFilters()
                join role in _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
                    on relation.TechnicalRoleId equals role.Id
                where relation.TechnicalPermissionId == technicalPermissionId
                      && !role.IsDeleted
                orderby role.Name, role.Code, role.Id
                select role.PublicId)
            .Distinct()
            .ToListAsync(cancellationToken);
        var population = await _population.GetForTechnicalPermissionByInternalIdAsync(technicalPermissionId, cancellationToken);
        var governedOperations = summaries?.GetValueOrDefault(technicalPermissionId)
            ?? (await GovernedOperationSummaryQuery.LatestByEntityAsync(
                _db,
                ModelActionExecutionPolicies.TechnicalPermissionEntityType,
                new Dictionary<long, Guid> { [permission.Id] = permission.PublicId },
                cancellationToken)).GetValueOrDefault(permission.Id)
            ?? [];
        var pending = governedOperations.Count(IsActiveGovernedOperation);
        var deletionTaskId = governedOperations.FirstOrDefault(operation =>
            operation.OperationType == ExecutionOperationTypes.Delete
            && IsActiveGovernedOperation(operation))?.TaskId;
        var model = ToPermissionModel(permission, resource, technicalPlatform.PublicId, application.PublicId,
                application.Status, application.Label, connector, connectorOperations, operations, technicalRoleIds,
                population?.PersonIds.Count ?? 0, pending, deletionTaskId)
            with
            {
                ModelChangeTaskId = governedOperations.FirstOrDefault(operation =>
                    operation.JobType == ExecutionQueueTypes.PermissionModelApplication
                    && (IsActiveGovernedOperation(operation)
                        || operation.Status == ExecutionQueueStatuses.Failed && operation.OperationalRecovery == null))?.TaskId,
                GovernedOperations = governedOperations,
                PendingOperations = pendingSummaries?.GetValueOrDefault(permission.Id)
                    ?? await EntityPendingOperationSummaryQuery.ForEntityAsync(_db, nameof(TechnicalPermission), permission.Id, permission.PublicId, governedOperations, cancellationToken)
            };
        return await RecoverReservedPermissionDefinitionAsync(model, cancellationToken);
    }

    public async Task<TechnicalPermissionModelReadModel> SaveTechnicalPermissionAsync(
        Guid? technicalPermissionId,
        SaveTechnicalPermissionModelRequest request,
        CancellationToken cancellationToken = default
    )
    {
        long? internalId = technicalPermissionId.HasValue
            ? await ResolveRequiredInternalIdAsync<TechnicalPermission>(technicalPermissionId.Value, "Permiso Técnico", cancellationToken)
            : null;
        if (internalId.HasValue && await HasPendingDeletionAsync(
                ModelActionExecutionPolicies.TechnicalPermissionEntityType,
                internalId.Value,
                cancellationToken))
        {
            throw new InvalidOperationException("El Permiso Técnico tiene una eliminación pendiente y no puede modificarse.");
        }
        if (internalId is long existingId && _db.ApplicationDefinitionExecution is { Applying: true, LocalTechnicalProfiles: true } local
            && request.BusinessApplicationId == local.ApplicationId)
            return await ApplyAggregatePermissionProfileAsync(existingId, request, local.OperationReason, cancellationToken);
        var internalRequest = await ResolvePermissionRequestAsync(request, cancellationToken);
        return await SaveTechnicalPermissionByInternalIdAsync(internalId, internalRequest, cancellationToken,
            applyProposal: _db.ApplicationDefinitionExecution is { Applying: true } scope && request.BusinessApplicationId == scope.ApplicationId,
            operationReason: _db.ApplicationDefinitionExecution?.OperationReason);
    }

    private async Task<TechnicalPermissionModelReadModel> SaveTechnicalPermissionByInternalIdAsync(
        long? technicalPermissionId,
        SaveTechnicalPermissionModelRequest request,
        CancellationToken cancellationToken,
        bool applyProposal = false,
        OperationReasonContinuation? operationReason = null
    )
    {
        ArgumentNullException.ThrowIfNull(request);
        TechnicalAccessConfiguredStatuses.EnsureValid(Clean(request.Status, "Active"));
        var code = Required(request.Code, "Código", 64);
        var name = Required(request.Name, "Nombre", 180);
        if (!technicalPermissionId.HasValue && !applyProposal)
            await CatalogResourcePermissions.RequireAsync(SubmissionPermissions, nameof(TechnicalPermission),
                TechnicalCreationActions(HasCustomOperations(request.Operations)), cancellationToken);
        var before = technicalPermissionId.HasValue ? await GetTechnicalPermissionByInternalIdAsync(technicalPermissionId.Value, cancellationToken) : null;
        if (technicalPermissionId.HasValue && before is null)
        {
            throw new InvalidOperationException("No se encontró el Permiso Técnico seleccionado.");
        }

        if (before is not null && !applyProposal)
        {
            if (before.Status == "Pending") UpdateVersion.RequireMatch(request.RowVersion, Convert.FromBase64String(before.RowVersion));
            return await ProposeTechnicalPermissionAsync(before, request, before.Status == "Pending", cancellationToken);
        }
        if (before is not null && applyProposal
            && (before.BusinessApplicationId != request.BusinessApplicationId || before.ConnectorId != request.ConnectorId
                || before.TechnicalAccessResourceId != request.TechnicalAccessResourceId
                || !string.Equals(before.Action, request.Action, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(before.AccessRight, request.AccessRight, StringComparison.OrdinalIgnoreCase)
                || before.AccessMechanismId != request.AccessMechanismId)
            && await HasPermissionDestinationDependenciesAsync(before.InternalId, cancellationToken)
            && !await CanCorrectPermissionResourceAsync(before, request, cancellationToken))
            throw new InvalidOperationException("El Permiso Técnico adquirió dependencias que impiden aplicar el cambio de destino físico.");

        var savedId = 0L;
        await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var operationRequests = ResolveOperationRequests(request);
            var connectorId = PositiveOrNull(request.InternalConnectorId);
            if (!connectorId.HasValue)
            {
                throw new InvalidOperationException("El Permiso Técnico debe tener un conector operativo.");
            }
            var scope = await ResolveTechnicalAccessScopeAsync(request.InternalBusinessApplicationId, connectorId.Value, ct);
            var connector = await _db.Connectors.IgnoreQueryFilters()
                .FirstAsync(x => x.Id == scope.ConnectorId && !x.IsDeleted, ct);
            var action = ConnectorOperationConfigurationService.NormalizePermissionAction(connector.TechnicalConnection.Type, request.Action);
            ValidateOperations(operationRequests, connector.TechnicalConnection.Type);
            var technicalAccessResource = request.ResolvedResource is not null
                ? await ResolveOrCreateTechnicalAccessResourceAsync(request.ResolvedResource, scope, connector.TechnicalConnection.Type, code, name, ct)
                : await ResolveSelectedTechnicalAccessResourceAsync(request.InternalTechnicalAccessResourceId, scope, ct);
            ValidateResourceLocator(connector.TechnicalConnection.Type, technicalAccessResource);

            var duplicate = await _db.TechnicalPermissions.IgnoreQueryFilters()
                .AnyAsync(x => !x.IsDeleted
                               && x.BusinessApplicationId == scope.BusinessApplicationId
                               && x.ConnectorId == scope.ConnectorId
                               && x.Code == code
                               && (!technicalPermissionId.HasValue || x.Id != technicalPermissionId.Value), ct);
            if (duplicate)
            {
                throw new InvalidOperationException("Ya existe un Permiso Técnico con el mismo código.");
            }

            TechnicalPermission permission;
            if (technicalPermissionId.HasValue)
            {
                permission = await _db.TechnicalPermissions.IgnoreQueryFilters()
                    .FirstAsync(x => x.Id == technicalPermissionId.Value && !x.IsDeleted, ct);
                ApplyRowVersion(_db.Entry(permission), request.RowVersion);
            }
            else
            {
                permission = new TechnicalPermission();
                _db.TechnicalPermissions.Add(permission);
            }

            permission.Code = code;
            permission.Name = name;
            permission.BusinessApplicationId = scope.BusinessApplicationId;
            permission.ConnectorId = scope.ConnectorId;
            ConnectorAccessMechanisms.Resolve(connector, request.AccessMechanismId, action);
            permission.AccessMechanismId = request.AccessMechanismId;
            permission.TechnicalAccessResourceId = technicalAccessResource.Id;
            permission.Action = action;
            permission.AccessRight = NormalizeAccessRight(action, request.AccessRight);
            permission.Description = Clean(request.Description);
            permission.Criticality = Clean(request.Criticality, "Medium");
            permission.Status = applyProposal ? Clean(request.Status, "Active") : "Pending";
            permission.UpdatedAt = DateTimeOffset.UtcNow;
            await _db.SaveChangesAsync(ct);
            savedId = permission.Id;

            var operations = applyProposal
                ? await UpsertOperationsAsync(permission, operationRequests, ct)
                : new List<TechnicalPermissionOperation>();
            await _db.SaveChangesAsync(ct);

            var connectorOperations = await _db.ConnectorOperationConfigurations.AsNoTracking().IgnoreQueryFilters()
                .Where(x => x.ConnectorId == connector.Id
                    && !x.IsDeleted)
                .ToListAsync(ct);

            var after = new
            {
                permission.Id,
                permission.Code,
                permission.Name,
                permission.BusinessApplicationId,
                permission.ConnectorId,
                permission.TechnicalAccessResourceId,
                permission.Action,
                permission.AccessRight,
                permission.Description,
                permission.Criticality,
                permission.Status,
                Resource = ToResourceModel(technicalAccessResource, false),
                Operations = ToOperationModels(operations, connector, connectorOperations, permission.AccessMechanismId)
            };
            var currentModel = await GetTechnicalPermissionByInternalIdAsync(permission.Id, ct)
                ?? throw new InvalidOperationException("El Permiso Técnico se guardó, pero no pudo obtenerse su fotografía efectiva.");

            if (!applyProposal)
            {
                request = request with
                {
                    TechnicalAccessResourceId = technicalAccessResource.PublicId,
                    InternalTechnicalAccessResourceId = technicalAccessResource.Id,
                    Resource = PutTechnicalPermissionResourceRequest.From(ToResourceModel(technicalAccessResource, true)),
                    ResolvedResource = ToResourceModel(technicalAccessResource, true)
                };
                await ProposeTechnicalPermissionAsync(currentModel, request, true, ct);
                return;
            }

            var appliedReason = operationReason
                ?? throw new InvalidOperationException("La aplicación del Permiso Técnico no conserva la procedencia de Motivo.");
            await _audit.WriteOperationReasonAsync(
                technicalPermissionId.HasValue ? "UpdateTechnicalPermissionModel" : "CreateTechnicalPermissionModel",
                nameof(TechnicalPermission),
                permission.PublicId,
                before,
                after,
                appliedReason.Reason, appliedReason.Context, ct,
                module: "Catálogo funcional",
                category: "Implementación técnica",
                severity: IsCritical(permission.Criticality) ? "Warning" : "Information",
                eventType: "TechnicalPermissionModelChanged",
                message: "Propuesta del Permiso Técnico aplicada al modelo interno; falta reconciliar y verificar sus destinos.");

        }, cancellationToken, IsolationLevel.Serializable);

        return await GetTechnicalPermissionByInternalIdAsync(savedId, cancellationToken)
               ?? throw new InvalidOperationException("El Permiso Técnico se guardó, pero no pudo recuperarse.");
    }

    private async Task<TechnicalAccessScope> ResolveTechnicalAccessScopeAsync(
        long businessApplicationId,
        long connectorId,
        CancellationToken cancellationToken
    )
    {
        var scope = await _catalog.ValidateScopeByInternalIdsAsync(
            PositiveOrNull(businessApplicationId) ?? 0,
            PositiveOrNull(connectorId) ?? 0,
            cancellationToken);
        return scope;
    }

    private async Task<TechnicalAccessResource> ResolveSelectedTechnicalAccessResourceAsync(
        long? technicalAccessResourceId,
        TechnicalAccessScope scope,
        CancellationToken cancellationToken
    )
    {
        var resourceId = PositiveOrNull(technicalAccessResourceId)
            ?? throw new InvalidOperationException("El acceso técnico físico debe definir su Recurso Técnico.");
        var resource = await _db.TechnicalAccessResources.IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => x.Id == resourceId && !x.IsDeleted, cancellationToken)
            ?? throw new InvalidOperationException("No se encontró el recurso técnico indicado.");
        await ValidateResourceScopeAsync(resource, scope, cancellationToken);
        _ = TechnicalAccessResourceTypes.Normalize(resource.ResourceType);
        return resource;
    }

    private async Task<TechnicalAccessResource> ResolveOrCreateTechnicalAccessResourceAsync(
        TechnicalAccessResourceDefinitionModel definition,
        TechnicalAccessScope scope,
        string connectorType,
        string permissionCode,
        string permissionName,
        CancellationToken cancellationToken
    )
    {
        var isActiveDirectory = connectorType == TechnicalConnectionTypes.ActiveDirectoryLdap;
        var externalReference = Clean(definition.ExternalReference);
        var externalReferenceType = Clean(definition.ExternalReferenceType);
        var externalScope = NullIfEmpty(definition.ExternalScope);
        var resourcePath = NullIfEmpty(definition.ResourcePath);
        if (isActiveDirectory)
        {
            externalReference = NormalizeActiveDirectoryGroupReference(
                externalReference.Length > 0 ? externalReference : resourcePath);
            ValidateActiveDirectorySamAccountName(externalReference);
            externalReferenceType = "SamAccountName";
            externalScope = null;
            resourcePath = null;
        }

        // El código identifica la fila interna; una identidad externa coincidente se reutiliza antes del alta.
        var code = string.IsNullOrWhiteSpace(definition.Code)
            ? "RES-" + Guid.NewGuid().ToString("N")
            : Required(definition.Code, "ID interno del destino", 64);
        var resourceType = isActiveDirectory
            ? TechnicalAccessResourceTypes.ActiveDirectoryGroup
            : TechnicalAccessResourceTypes.Normalize(definition.ResourceType);
        if (externalReference.Length > 0 && externalReferenceType.Length == 0)
        {
            throw new InvalidOperationException("Debe indicar el tipo del ID externo del recurso.");
        }
        if (externalReference.Length == 0 && externalReferenceType.Length > 0)
        {
            throw new InvalidOperationException("El tipo de ID externo sólo puede informarse cuando existe un ID externo.");
        }

        TechnicalAccessResource? resource = null;
        if (definition.InternalId is > 0)
        {
            resource = await _db.TechnicalAccessResources.IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => x.Id == definition.InternalId.Value, cancellationToken)
                ?? throw new InvalidOperationException("No se encontró el recurso técnico indicado por la ficha.");
            if (resource.IsDeleted)
            {
                throw new InvalidOperationException("El recurso técnico indicado está eliminado y no puede reutilizarse.");
            }
            if (!string.IsNullOrWhiteSpace(definition.Code) && !resource.Code.Equals(code, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("El ID interno de un Recurso Técnico existente no puede modificarse desde la ficha de acceso.");
            }
        }

        resource ??= await _db.TechnicalAccessResources.IgnoreQueryFilters()
            .FirstOrDefaultAsync(x =>
                x.TechnicalConnectionId == scope.TechnicalConnectionId
                && x.BusinessApplicationId == scope.BusinessApplicationId
                && x.Code == code, cancellationToken);

        if (resource is not null)
        {
            _ = TechnicalAccessResourceTypes.Normalize(resource.ResourceType);
            if (resource.IsDeleted)
            {
                throw new InvalidOperationException("Ya existe un recurso técnico eliminado con el mismo ID interno. Debe utilizar otro ID.");
            }
            await ValidateResourceScopeAsync(resource, scope, cancellationToken);
            if (isActiveDirectory
                && resource.ResourceType.Equals(resourceType, StringComparison.OrdinalIgnoreCase)
                && NormalizeActiveDirectoryGroupReference(resource.ExternalReference).Equals(externalReference, StringComparison.OrdinalIgnoreCase))
            {
                // Reutilizar un recurso no modifica su definición ni la versión de otros accesos que lo referencian.
                return resource;
            }
            if (!SameIdentity(resource, resourceType, externalReference, externalReferenceType, externalScope, resourcePath))
            {
                throw new InvalidOperationException("El ID interno del recurso ya existe con otra identidad externa, tipo o ruta. Revise el Recurso Técnico existente antes de guardar el acceso.");
            }
            return resource;
        }

        await RejectDuplicateResourceAsync(definition, scope, isActiveDirectory, externalReference, externalReferenceType, externalScope, cancellationToken);

        resource = new TechnicalAccessResource
        {
            Code = code,
            TechnicalConnectionId = scope.TechnicalConnectionId,
            BusinessApplicationId = null,
            ResourceType = resourceType,
            ExternalReference = externalReference,
            ExternalReferenceType = externalReferenceType,
            ExternalScope = externalScope,
            ResourcePath = resourcePath
        };
        _db.TechnicalAccessResources.Add(resource);
        await _db.SaveChangesAsync(cancellationToken);
        return resource;
    }

    private static void ValidateResourceReadScope(
        TechnicalAccessResource resource,
        long technicalConnectionId,
        long businessApplicationId
    )
    {
        if (resource.TechnicalConnectionId != technicalConnectionId)
        {
            throw new InvalidOperationException("El Recurso Técnico no pertenece a la Conexión Técnica resuelta por el Conector.");
        }
        if (resource.BusinessApplicationId.HasValue
            && resource.BusinessApplicationId.Value != businessApplicationId)
        {
            throw new InvalidOperationException("El Recurso Técnico no pertenece a la Aplicación del acceso.");
        }
    }

    private static void ValidateResourceLocator(
        string connectorType,
        TechnicalAccessResource resource
    )
    {
        _ = TechnicalAccessResourceTypes.Normalize(resource.ResourceType);
        if (connectorType != TechnicalConnectionTypes.ActiveDirectoryLdap)
        {
            return;
        }
        if (resource.ResourceType != TechnicalAccessResourceTypes.ActiveDirectoryGroup)
        {
            throw new InvalidOperationException("Un Recurso Técnico de Active Directory debe ser un grupo de Active Directory.");
        }
        if (!string.IsNullOrWhiteSpace(resource.ExternalReference)
            && resource.ExternalReferenceType.Equals("SamAccountName", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        throw new InvalidOperationException(
            "El Recurso Técnico de Active Directory debe indicar el sAMAccountName exacto del grupo.");
    }

    private static string NormalizeActiveDirectoryGroupReference(
        string? value
    )
    {
        return Clean(value)
            .Replace("AD:GROUPS:", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("AD:", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Trim();
    }

    private static void ValidateActiveDirectorySamAccountName(
        string value
    )
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidOperationException("Debe indicar el sAMAccountName exacto del grupo de Active Directory.");
        }
        if (value.StartsWith("S-1-", StringComparison.OrdinalIgnoreCase)
            || Guid.TryParse(value.Trim('{', '}', '(', ')'), out _)
            || (value.Contains("CN=", StringComparison.OrdinalIgnoreCase)
                && value.Contains("DC=", StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException("El grupo de Active Directory debe indicarse mediante su sAMAccountName, no mediante SID, ObjectGuid ni DN.");
        }
    }

    private static string BuildActiveDirectoryResourceCode(
        string permissionCode
    )
    {
        var value = $"RES-{permissionCode}";
        return value.Length <= 64 ? value : value[..64];
    }

    private static bool SameIdentity(
        TechnicalAccessResource resource,
        string resourceType,
        string externalReference,
        string externalReferenceType,
        string? externalScope,
        string? resourcePath
    )
    {
        return resource.ResourceType.Equals(resourceType, StringComparison.OrdinalIgnoreCase)
           && resource.ExternalReference.Equals(externalReference, StringComparison.OrdinalIgnoreCase)
           && resource.ExternalReferenceType.Equals(externalReferenceType, StringComparison.OrdinalIgnoreCase)
           && string.Equals(resource.ExternalScope, externalScope, StringComparison.OrdinalIgnoreCase)
           && string.Equals(resource.ResourcePath, resourcePath, StringComparison.OrdinalIgnoreCase);
    }

    private async Task ValidateRoleTargetsAsync(
        long[] permissionIds,
        long[] childIds,
        TechnicalAccessScope? scope,
        CancellationToken cancellationToken
    )
    {
        if (permissionIds.Length > 0)
        {
            var valid = await _db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters()
                .CountAsync(x => permissionIds.Contains(x.Id)
                    && !x.IsDeleted
                    && _db.TechnicalAccessResources.Any(resource => resource.Id == x.TechnicalAccessResourceId
                        && !resource.IsDeleted
                        && x.Connector != null && !x.Connector.IsDeleted
                        && resource.TechnicalConnectionId == x.Connector.TechnicalConnectionId)
                    && (scope == null || (x.BusinessApplicationId == scope.BusinessApplicationId
                        && x.ConnectorId == scope.ConnectorId))
                    && (x.Status == "Active" || x.Status == "Activo" || x.Status == ""
                        || (x.Status == "Pending" && _applicationDraftPermissionIds.Contains(x.Id))), cancellationToken);
            if (valid != permissionIds.Length)
            {
                throw new InvalidOperationException("Los Permisos Técnicos incluidos deben estar activos, tener un destino válido y respetar el destino del Rol Técnico físico cuando corresponda.");
            }
        }
        if (childIds.Length > 0)
        {
            var valid = await _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
                .CountAsync(x => childIds.Contains(x.Id)
                    && !x.IsDeleted
                    && (x.MaterializationMode == TechnicalRoleMaterializationModes.LogicalContainer || _db.Connectors.AsNoTracking().IgnoreQueryFilters().Any(connector =>
                        connector.Id == x.ConnectorId
                        && !connector.IsDeleted
                        && (scope == null || (connector.Id == scope.ConnectorId && x.BusinessApplicationId == scope.BusinessApplicationId))))
                    && (x.Status == "Active" || x.Status == "Activo" || x.Status == ""
                        || (x.Status == "Pending" && _applicationDraftRoleIds.Contains(x.Id))), cancellationToken);
            if (valid != childIds.Length)
            {
                throw new InvalidOperationException("Los Roles Técnicos incluidos deben estar activos y tener un destino válido. La composición completa debe respetar el destino de sus padres físicos.");
            }
        }
    }

    private async Task ValidateNoRoleCycleAsync(
        long? parentTechnicalRoleId,
        long[] childIds,
        CancellationToken cancellationToken
    )
    {
        if (!parentTechnicalRoleId.HasValue || childIds.Length == 0)
        {
            return;
        }
        var edges = await _db.TechnicalRoleCompositions.AsNoTracking().IgnoreQueryFilters()
            .Select(x => new { x.ReceivingTechnicalRoleId, x.ContributingTechnicalRoleId })
            .ToListAsync(cancellationToken);
        var byParent = edges
            .Where(x => x.ReceivingTechnicalRoleId != parentTechnicalRoleId.Value)
            .GroupBy(x => x.ReceivingTechnicalRoleId)
            .ToDictionary(x => x.Key, x => x.Select(y => y.ContributingTechnicalRoleId).Distinct().ToArray());
        foreach (var childId in childIds)
        {
            var visited = new HashSet<long>();
            var pending = new Stack<long>();
            pending.Push(childId);
            while (pending.Count > 0)
            {
                var current = pending.Pop();
                if (!visited.Add(current))
                {
                    continue;
                }
                if (current == parentTechnicalRoleId.Value)
                {
                    throw new InvalidOperationException("La composición solicitada crea un ciclo entre Roles Técnicos.");
                }
                if (byParent.TryGetValue(current, out var children))
                {
                    foreach (var next in children)
                    {
                        pending.Push(next);
                    }
                }
            }
        }
    }

    private async Task SyncRolePermissionsAsync(
        TechnicalRole role,
        IReadOnlyCollection<long> desiredIds,
        CancellationToken cancellationToken
    )
    {
        var rows = await _db.TechnicalRolePermissions.AsNoTracking()
            .Where(x => x.TechnicalRoleId == role.Id)
            .OrderBy(x => x.Id)
            .ToListAsync(cancellationToken);
        var desired = desiredIds.ToHashSet();
        var retainedKeys = new HashSet<long>();
        var deleteIds = new List<long>();
        foreach (var group in rows.GroupBy(x => x.TechnicalPermissionId))
        {
            if (!desired.Contains(group.Key))
            {
                deleteIds.AddRange(group.Select(x => x.Id));
                continue;
            }

            retainedKeys.Add(group.Key);
            deleteIds.AddRange(group.Skip(1).Select(x => x.Id));
        }
        var newPermissionIds = desired.Except(retainedKeys).ToArray();
        if (newPermissionIds.Length > 0
            && !string.IsNullOrWhiteSpace(role.Status)
            && !string.Equals(role.Status, "Active", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(role.Status, "Activo", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Un Rol Técnico receptor debe estar activo para agregar Permisos Técnicos.");
        }
        await _db.HardDeleteAsync<TechnicalRolePermission>(deleteIds, cancellationToken);
        foreach (var id in newPermissionIds)
        {
            _db.TechnicalRolePermissions.Add(new TechnicalRolePermission { TechnicalRoleId = role.Id, TechnicalPermissionId = id });
        }
    }

    private async Task SyncRoleRelationsAsync(
        TechnicalRole role,
        IReadOnlyCollection<TechnicalRoleRelationModel> desiredRelations,
        CancellationToken cancellationToken
    )
    {
        var rows = await _db.TechnicalRoleCompositions.AsNoTracking()
            .Where(x => x.ReceivingTechnicalRoleId == role.Id)
            .OrderBy(x => x.Id)
            .ToListAsync(cancellationToken);
        var desiredByChild = desiredRelations.ToDictionary(x => x.InternalContributingTechnicalRoleId);
        var desiredIds = desiredByChild.Keys.ToArray();
        var retainedByChild = new Dictionary<long, long>();
        var deleteIds = new List<long>();
        foreach (var group in rows.GroupBy(x => x.ContributingTechnicalRoleId))
        {
            if (!desiredByChild.ContainsKey(group.Key))
            {
                deleteIds.AddRange(group.Select(x => x.Id));
                continue;
            }

            retainedByChild[group.Key] = group.First().Id;
            deleteIds.AddRange(group.Skip(1).Select(x => x.Id));
        }
        var newRelationIds = desiredIds.Where(id => !retainedByChild.ContainsKey(id)).ToArray();
        if (newRelationIds.Length > 0
            && !string.IsNullOrWhiteSpace(role.Status)
            && !string.Equals(role.Status, "Active", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(role.Status, "Activo", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Un Rol Técnico receptor debe estar activo para agregar Roles Técnicos incluidos.");
        }
        await _db.HardDeleteAsync<TechnicalRoleComposition>(deleteIds, cancellationToken);

        foreach (var id in newRelationIds)
        {
            _db.TechnicalRoleCompositions.Add(new TechnicalRoleComposition
            {
                ReceivingTechnicalRoleId = role.Id,
                ContributingTechnicalRoleId = id
            });
        }
    }

    private async Task<List<TechnicalPermissionOperation>> UpsertOperationsAsync(
        TechnicalPermission permission,
        IReadOnlyList<TechnicalPermissionOperationModel> requests,
        CancellationToken cancellationToken,
        bool replaceAll = true
    )
    {
        var rows = await _db.TechnicalPermissionOperations
            .Where(x => x.TechnicalPermissionId == permission.Id)
            .OrderBy(x => x.Id)
            .ToListAsync(cancellationToken);
        var saved = new List<TechnicalPermissionOperation>(RequiredPermissionOperationTypes.Length);
        var now = DateTimeOffset.UtcNow;

        foreach (var request in requests)
        {
            var operationType = NormalizeOperationType(request.OperationType);
            var candidates = rows
                .Where(x => x.OperationType.Equals(operationType, StringComparison.OrdinalIgnoreCase))
                .OrderBy(x => x.Id)
                .ToList();
            var operation = candidates.FirstOrDefault() ?? new TechnicalPermissionOperation();
            if (operation.Id == 0)
            {
                _db.TechnicalPermissionOperations.Add(operation);
            }

            operation.TechnicalPermissionId = permission.Id;
            operation.OperationType = operationType;
            operation.ExecutionMode = NormalizeExecutionMode(request.ExecutionMode);
            var inherits = operation.ExecutionMode == TechnicalPermissionExecutionModes.InheritConnector;
            operation.CommandTemplate = inherits || string.IsNullOrWhiteSpace(request.CommandTemplate) ? null : request.CommandTemplate.Trim();
            operation.TimeoutSeconds = inherits || !request.TimeoutSeconds.HasValue
                ? null
                : Math.Clamp(request.TimeoutSeconds.Value, 5, 3600);
            operation.MaxRetries = inherits || !request.MaxRetries.HasValue
                ? null
                : Math.Clamp(request.MaxRetries.Value, 0, 10);
            operation.IdempotencyMode = inherits
                ? null
                : ConnectorOperationConfigurationService.NormalizeIdempotencyMode(request.IdempotencyMode);
            operation.Status = Clean(request.Status, "Active");
            operation.UpdatedAt = now;
            saved.Add(operation);

            foreach (var duplicate in candidates.Skip(1).Where(x => !x.IsDeleted))
            {
                duplicate.IsDeleted = true;
                duplicate.DeletedAt = now;
                duplicate.UpdatedAt = now;
            }
        }

        foreach (var obsolete in rows.Where(x => replaceAll && !x.IsDeleted && saved.All(savedOperation => savedOperation.Id != x.Id)))
        {
            obsolete.IsDeleted = true;
            obsolete.DeletedAt = now;
            obsolete.UpdatedAt = now;
        }
        return saved;
    }

    private async Task UpsertRoleOperationsAsync(
        TechnicalRole role,
        IReadOnlyList<TechnicalRoleOperationModel> requests,
        string connectorType,
        CancellationToken cancellationToken,
        bool replaceAll = true
    )
    {
        var rows = await _db.TechnicalRoleOperations
            .Where(x => x.TechnicalRoleId == role.Id)
            .OrderBy(x => x.Id)
            .ToListAsync(cancellationToken);
        var now = DateTimeOffset.UtcNow;
        var persistedIds = new HashSet<long>();

        foreach (var request in requests)
        {
            var operationType = NormalizeOperationType(request.OperationType);
            var source = TechnicalRoleOperationConfigurationSources.Normalize(request.ConfigurationSource);
            var targetScope = string.IsNullOrWhiteSpace(request.TargetScope)
                ? null
                : TechnicalRoleOperationTargetScopes.Normalize(request.TargetScope);
            var candidates = rows
                .Where(x => x.OperationType.Equals(operationType, StringComparison.OrdinalIgnoreCase))
                .OrderBy(x => x.Id)
                .ToList();
            var requiresRow = source != TechnicalRoleOperationConfigurationSources.Inherited || targetScope is not null;
            if (!requiresRow)
            {
                foreach (var candidate in candidates.Where(x => !x.IsDeleted))
                {
                    SoftDelete(candidate);
                }
                continue;
            }

            var operation = candidates.FirstOrDefault() ?? new TechnicalRoleOperation();
            if (operation.Id == 0)
            {
                _db.TechnicalRoleOperations.Add(operation);
            }
            operation.TechnicalRoleId = role.Id;
            operation.OperationType = operationType;
            operation.ConfigurationSource = source;
            operation.ExecutionMode = source == TechnicalRoleOperationConfigurationSources.Override
                ? NormalizeRoleExecutionMode(request.ExecutionMode)
                : null;
            operation.TargetScope = source == TechnicalRoleOperationConfigurationSources.Disabled ? null : targetScope;
            operation.CommandTemplate = source == TechnicalRoleOperationConfigurationSources.Override
                ? ConnectorOperationConfigurationService.NormalizeCommandTemplate(connectorType, request.CommandTemplate)
                : null;
            operation.TimeoutSeconds = source == TechnicalRoleOperationConfigurationSources.Override && request.TimeoutSeconds.HasValue
                ? Math.Clamp(request.TimeoutSeconds.Value, 5, 3600)
                : null;
            operation.MaxRetries = source == TechnicalRoleOperationConfigurationSources.Override && request.MaxRetries.HasValue
                ? Math.Clamp(request.MaxRetries.Value, 0, 10)
                : null;
            operation.IdempotencyMode = source == TechnicalRoleOperationConfigurationSources.Override
                ? ConnectorOperationConfigurationService.NormalizeIdempotencyMode(request.IdempotencyMode)
                : null;
            operation.Status = Clean(request.Status, "Active");
            operation.UpdatedAt = now;
            if (operation.Id > 0)
            {
                persistedIds.Add(operation.Id);
            }

            foreach (var duplicate in candidates.Skip(1).Where(x => !x.IsDeleted))
            {
                SoftDelete(duplicate);
            }
        }

        var requestedTypes = requests.Select(x => NormalizeOperationType(x.OperationType)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var obsolete in rows.Where(x => replaceAll && !x.IsDeleted
                     && (!requestedTypes.Contains(x.OperationType) || (x.Id > 0 && !persistedIds.Contains(x.Id)))))
        {
            SoftDelete(obsolete);
        }
    }

    private static IReadOnlyList<TechnicalRoleOperationModel> ToRoleOperationModels(
        TechnicalRole role,
        IReadOnlyList<TechnicalRoleOperation> operations,
        Connector connector,
        IReadOnlyList<ConnectorOperationConfiguration> connectorOperations
    )
    {
        if (TechnicalRoleMaterializationModes.Normalize(role.MaterializationMode)
            == TechnicalRoleMaterializationModes.LogicalContainer)
        {
            return Array.Empty<TechnicalRoleOperationModel>();
        }

        return RequiredPermissionOperationTypes
            .Select(operationType =>
            {
                var operation = operations.FirstOrDefault(x =>
                    x.OperationType.Equals(operationType, StringComparison.OrdinalIgnoreCase));
                var effectiveInput = operation ?? new TechnicalRoleOperation
                {
                    TechnicalRoleId = role.Id,
                    OperationType = operationType,
                    ConfigurationSource = TechnicalRoleOperationConfigurationSources.Inherited,
                    Status = "Active"
                };
                var source = TechnicalRoleOperationConfigurationSources.Normalize(effectiveInput.ConfigurationSource);
                var connectorOperation = connectorOperations.FirstOrDefault(x =>
                    x.OperationType.Equals(operationType, StringComparison.OrdinalIgnoreCase));
                var effective = ConnectorOperationConfigurationService.Resolve(connector, connectorOperation, effectiveInput, role.AccessMechanismId);
                var effectiveTargetScope = source == TechnicalRoleOperationConfigurationSources.Disabled
                    ? null
                    : TechnicalRoleOperationTargetScopes.Normalize(effectiveInput.TargetScope ?? role.DefaultTargetScope);

                return new TechnicalRoleOperationModel(
                    operation?.Id,
                    operationType,
                    source,
                    effectiveInput.ExecutionMode,
                    effectiveInput.TargetScope,
                    effectiveInput.CommandTemplate,
                    effectiveInput.TimeoutSeconds,
                    effectiveInput.MaxRetries,
                    effectiveInput.IdempotencyMode,
                    effectiveInput.Status,
                    effective.ExecutionMode,
                    effectiveTargetScope,
                    effective.CommandTemplate,
                    effective.TimeoutSeconds,
                    effective.MaxRetries,
                    effective.IdempotencyMode,
                    effective.Source,
                    effective.SupportsCommandTemplate,
                    effective.ExecutorKind);
            })
            .ToArray();
    }

    private static TechnicalPermissionModelReadModel ToPermissionModel(
        TechnicalPermission permission,
        TechnicalAccessResource resource,
        Guid technicalPlatformPublicId,
        Guid applicationPublicId,
        string applicationStatus,
        string applicationLabel,
        Connector connector,
        IReadOnlyList<ConnectorOperationConfiguration> connectorOperations,
        IReadOnlyList<TechnicalPermissionOperation> operations,
        IReadOnlyList<Guid> technicalRoleIds,
        int people,
        int pending,
        Guid? deletionTaskId
    )
    {
        return new(
            permission.PublicId,
            permission.Code,
            permission.Name,
            applicationPublicId,
            connector.PublicId,
            resource.PublicId,
            ToResourceModel(resource, false),
            permission.Action,
            permission.Description,
            permission.Criticality,
            permission.Status,
            EncodeRowVersion(permission.RowVersion),
            people,
            pending,
            ConnectorOperationConfigurationService.SupportedActions(connector.TechnicalConnection.Type),
            technicalRoleIds,
            ToOperationModels(operations, connector, connectorOperations, permission.AccessMechanismId),
            deletionTaskId.HasValue,
            deletionTaskId)
        {
            TechnicalPlatformId = technicalPlatformPublicId,
            AccessRight = permission.AccessRight,
            AccessMechanismId = permission.AccessMechanismId,
            EffectiveState = BuildTechnicalEffectiveness(
                permission.Status,
                nameof(TechnicalPermission),
                permission.PublicId,
                $"{permission.Code} · {permission.Name}",
                applicationStatus,
                applicationPublicId,
                applicationLabel),
            InternalId = permission.Id,
            InternalBusinessApplicationId = permission.BusinessApplicationId,
            InternalConnectorId = permission.ConnectorId,
            InternalTechnicalAccessResourceId = permission.TechnicalAccessResourceId
        };
    }

    private static ConfiguredEffectiveState BuildTechnicalEffectiveness(
        string configuredStatus,
        string entityType,
        Guid entityId,
        string entityLabel,
        string? applicationStatus,
        Guid? applicationId,
        string? applicationLabel)
    {
        var blockers = new List<EffectivenessBlockingReason>();
        if (!IsConfiguredActive(configuredStatus))
            blockers.Add(new("ConfiguredInactive", $"{entityLabel} está configurado como inactivo.",
                entityType, entityId, entityLabel));
        if (applicationId.HasValue && !IsConfiguredActive(applicationStatus ?? string.Empty))
            blockers.Add(new("BusinessApplicationInactive", $"La Aplicación {applicationLabel} está inactiva.",
                nameof(BusinessApplication), applicationId, applicationLabel));
        return new ConfiguredEffectiveState(
            configuredStatus,
            blockers.Count == 0 ? "Active" : "Inactive",
            blockers);
    }

    private static bool IsConfiguredActive(string? status) =>
        string.IsNullOrWhiteSpace(status)
        || status.Equals("Active", StringComparison.OrdinalIgnoreCase)
        || status.Equals("Activo", StringComparison.OrdinalIgnoreCase)
        || status.Equals("Approved", StringComparison.OrdinalIgnoreCase)
        || status.Equals("Aprobado", StringComparison.OrdinalIgnoreCase);

    private static IReadOnlyList<TechnicalPermissionOperationModel> ToOperationModels(
        IReadOnlyList<TechnicalPermissionOperation> operations,
        Connector connector,
        IReadOnlyList<ConnectorOperationConfiguration> connectorOperations, Guid? mechanismId
    )
    {
        return RequiredPermissionOperationTypes
            .Select(operationType => FindOperation(operations, operationType))
            .Where(operation => operation is not null)
            .Select(operation =>
            {
                var connectorOperation = connectorOperations.FirstOrDefault(x =>
                    x.OperationType.Equals(operation!.OperationType, StringComparison.OrdinalIgnoreCase));
                var effective = ConnectorOperationConfigurationService.Resolve(connector, connectorOperation, operation!, mechanismId);
                return new TechnicalPermissionOperationModel(
                    operation!.Id,
                    operation.OperationType,
                    operation.ExecutionMode,
                    operation.CommandTemplate,
                    operation.TimeoutSeconds,
                    operation.MaxRetries,
                    operation.IdempotencyMode,
                    operation.Status,
                    effective.ExecutionMode,
                    effective.CommandTemplate,
                    effective.TimeoutSeconds,
                    effective.MaxRetries,
                    effective.IdempotencyMode,
                    effective.Source,
                    effective.SupportsCommandTemplate,
                    effective.ExecutorKind);
            })
            .ToArray();
    }

    private static TechnicalAccessResourceDefinitionModel ToResourceModel(
        TechnicalAccessResource resource,
        bool wasReused
    )
    {
        return new(
            resource.PublicId,
            resource.Code,
            resource.ResourceType,
            resource.ExternalReference,
            resource.ExternalReferenceType,
            resource.ExternalScope,
            resource.ResourcePath,
            wasReused,
            resource.ResolvedExternalReference,
            resource.ResolvedExternalReferenceType,
            resource.ResolvedResourcePath,
            Shared: resource.BusinessApplicationId is null)
        {
            InternalId = resource.Id
        };
    }

    private static TechnicalPermissionOperation? FindOperation(
        IReadOnlyList<TechnicalPermissionOperation> operations,
        string operationType
    )
    {
        return operations.FirstOrDefault(x => x.OperationType.Equals(operationType, StringComparison.OrdinalIgnoreCase));
    }

    private static IReadOnlyList<TechnicalPermissionOperationModel> ResolveOperationRequests(
        SaveTechnicalPermissionModelRequest request
    )
    {
        return request.Operations is { Count: > 0 }
            ? request.Operations
            : throw new InvalidOperationException(
                "El Permiso Técnico debe definir sus operaciones de consulta, asignación, revocación, verificación y reversión.");
    }

    private async Task ValidatePreviewRoleResourceAsync(
        SaveTechnicalRoleModelRequest request,
        TechnicalAccessScope scope,
        string connectorType,
        string materializationMode,
        string roleCode,
        string roleName,
        CancellationToken cancellationToken
    )
    {
        if (materializationMode == TechnicalRoleMaterializationModes.LogicalContainer)
        {
            if (request.InternalTechnicalAccessResourceId.HasValue || request.ResolvedResource is not null)
            {
                throw new InvalidOperationException("Un Rol Técnico que sólo es contenedor lógico no debe definir un Recurso Técnico propio.");
            }
            return;
        }

        await ValidateResourceDefinitionAsync(request.ResolvedResource, request.InternalTechnicalAccessResourceId, scope,
            connectorType, roleCode, roleName, cancellationToken);
    }

    private async Task ValidateResourceDefinitionAsync(TechnicalAccessResourceDefinitionModel? definition, long? selectedResourceId,
        TechnicalAccessScope scope, string connectorType, string accessCode, string accessName, CancellationToken cancellationToken)
    {
        if (definition is null)
        {
            var selected = await ResolveSelectedTechnicalAccessResourceAsync(selectedResourceId, scope, cancellationToken);
            ValidateResourceLocator(connectorType, selected);
            return;
        }

        if (definition.InternalId is > 0)
        {
            var existing = await _db.TechnicalAccessResources.AsNoTracking().IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => x.Id == definition.InternalId.Value && !x.IsDeleted, cancellationToken)
                ?? throw new InvalidOperationException("No se encontró el recurso técnico indicado por la ficha.");
            await ValidateResourceScopeAsync(existing, scope, cancellationToken);
            if (!string.IsNullOrWhiteSpace(definition.Code) && !existing.Code.Equals(Clean(definition.Code), StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("El ID interno de un Recurso Técnico existente no puede modificarse desde la ficha de acceso.");
            }
        }

        var externalReference = Clean(definition.ExternalReference);
        var externalReferenceType = Clean(definition.ExternalReferenceType);
        if (connectorType == TechnicalConnectionTypes.ActiveDirectoryLdap)
        {
            externalReference = NormalizeActiveDirectoryGroupReference(
                externalReference.Length > 0 ? externalReference : definition.ResourcePath);
            ValidateActiveDirectorySamAccountName(externalReference);
            await RejectDuplicateResourceAsync(definition, scope, true, externalReference, "SamAccountName", null, cancellationToken);
            return;
        }

        _ = TechnicalAccessResourceTypes.Normalize(definition.ResourceType);
        if (externalReference.Length > 0 && externalReferenceType.Length == 0)
        {
            throw new InvalidOperationException("Debe indicar el tipo del ID externo del recurso.");
        }
        if (externalReference.Length == 0 && externalReferenceType.Length > 0)
        {
            throw new InvalidOperationException("El tipo de ID externo sólo puede informarse cuando existe un ID externo.");
        }
        await RejectDuplicateResourceAsync(definition, scope, false, externalReference, externalReferenceType,
            NullIfEmpty(definition.ExternalScope), cancellationToken);
    }

    private static TechnicalRoleOperation ToPreviewRoleOperation(
        long technicalRoleId,
        TechnicalRoleOperationModel request
    )
    {
        var source = TechnicalRoleOperationConfigurationSources.Normalize(request.ConfigurationSource);
        var targetScope = string.IsNullOrWhiteSpace(request.TargetScope)
            ? null
            : TechnicalRoleOperationTargetScopes.Normalize(request.TargetScope);
        return new TechnicalRoleOperation
        {
            TechnicalRoleId = technicalRoleId,
            OperationType = NormalizeOperationType(request.OperationType),
            ConfigurationSource = source,
            ExecutionMode = source == TechnicalRoleOperationConfigurationSources.Override
                ? NormalizeRoleExecutionMode(request.ExecutionMode)
                : null,
            TargetScope = source == TechnicalRoleOperationConfigurationSources.Disabled ? null : targetScope,
            CommandTemplate = source == TechnicalRoleOperationConfigurationSources.Override
                ? NullIfEmpty(request.CommandTemplate)
                : null,
            TimeoutSeconds = source == TechnicalRoleOperationConfigurationSources.Override && request.TimeoutSeconds.HasValue
                ? Math.Clamp(request.TimeoutSeconds.Value, 5, 3600)
                : null,
            MaxRetries = source == TechnicalRoleOperationConfigurationSources.Override && request.MaxRetries.HasValue
                ? Math.Clamp(request.MaxRetries.Value, 0, 10)
                : null,
            IdempotencyMode = source == TechnicalRoleOperationConfigurationSources.Override
                ? ConnectorOperationConfigurationService.NormalizeIdempotencyMode(request.IdempotencyMode)
                : null,
            Status = Clean(request.Status, "Active")
        };
    }

    private static ConnectorOperationConfigurationModel ResolvePreviewTargetOperation(
        TechnicalRoleResolvedTarget target,
        string operationType,
        Connector connector,
        IReadOnlyList<ConnectorOperationConfiguration> connectorOperations,
        IReadOnlyList<TechnicalRoleOperation> roleOperations,
        IReadOnlyList<TechnicalPermissionOperation> permissionOperations,
        Guid? mechanismId
    )
    {
        if (target.TargetKind == TechnicalRoleResolvedKinds.TechnicalRole)
        {
            var operation = roleOperations.FirstOrDefault(x => x.TechnicalRoleId == target.TargetId
                && x.OperationType.Equals(operationType, StringComparison.OrdinalIgnoreCase))
                ?? new TechnicalRoleOperation
                {
                    TechnicalRoleId = target.TargetId,
                    OperationType = operationType,
                    ConfigurationSource = TechnicalRoleOperationConfigurationSources.Inherited,
                    Status = "Active"
                };
            var connectorOperation = connectorOperations.FirstOrDefault(x =>
                x.OperationType.Equals(operationType, StringComparison.OrdinalIgnoreCase));
            return ConnectorOperationConfigurationService.Resolve(connector, connectorOperation, operation, mechanismId);
        }

        var permissionOperation = permissionOperations.FirstOrDefault(x => x.TechnicalPermissionId == target.TargetId
            && x.OperationType.Equals(operationType, StringComparison.OrdinalIgnoreCase))
            ?? new TechnicalPermissionOperation
            {
                TechnicalPermissionId = target.TargetId,
                OperationType = operationType,
                ExecutionMode = TechnicalPermissionExecutionModes.InheritConnector,
                Status = "Active"
            };
        var permissionConnectorOperation = connectorOperations.FirstOrDefault(x =>
            x.OperationType.Equals(operationType, StringComparison.OrdinalIgnoreCase));
        return ConnectorOperationConfigurationService.Resolve(connector, permissionConnectorOperation, permissionOperation, mechanismId);
    }

    private static IReadOnlyList<TechnicalRoleResolutionPreviewPathModel> ToPreviewPaths(
        IReadOnlyList<IReadOnlyList<TechnicalRoleResolutionStep>> paths,
        IReadOnlyDictionary<long, TechnicalRole> rolesById,
        long previewRootId,
        bool rootIsPersisted
    )
    {
        return paths.Select(path => new TechnicalRoleResolutionPreviewPathModel(
            path.Select(step =>
            {
                var role = rolesById[step.TechnicalRoleId];
                return new TechnicalRoleResolutionPreviewPathStepModel(
                    step.TechnicalRoleId == previewRootId && !rootIsPersisted ? null : role.PublicId,
                    role.Code,
                    role.Name,
                    step.RelationKindToNext);
            }).ToArray())).ToArray();
    }

    private static TechnicalRoleRelationModel[] ResolveRoleRelations(
        SaveTechnicalRoleModelRequest request
    )
    {
        var relations = (request.RoleRelations ?? [])
            .Where(x => x.InternalContributingTechnicalRoleId > 0)
            .Select(x => new TechnicalRoleRelationModel(
                x.ContributingTechnicalRoleId,
                x.Role)
            {
                InternalContributingTechnicalRoleId = x.InternalContributingTechnicalRoleId
            })
            .ToArray();

        if (relations.Length > 500)
        {
            throw new InvalidOperationException("No pueden seleccionarse más de 500 Roles Técnicos relacionados en una operación.");
        }
        var duplicate = relations.GroupBy(x => x.InternalContributingTechnicalRoleId).FirstOrDefault(x => x.Count() > 1);
        if (duplicate is not null)
        {
            throw new InvalidOperationException(
                $"El Rol Técnico {duplicate.Key} está incluido más de una vez en la composición.");
        }
        return relations.OrderBy(x => x.InternalContributingTechnicalRoleId).ToArray();
    }

    private async Task<int> CountPendingAsync(
        string entityType,
        long entityId,
        CancellationToken cancellationToken
    )
    {
        return await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters()
            .CountAsync(x => !x.IsDeleted && x.EntityType == entityType && x.EntityId == entityId && PendingStatuses.Contains(x.Status), cancellationToken);
    }

    private static bool IsActiveGovernedOperation(GovernedOperationSummaryDto operation) =>
        operation.BlocksEntityOperations;

    private async Task<bool> HasPendingDeletionAsync(
        string entityType,
        long entityId,
        CancellationToken cancellationToken
    )
    {
        return (await PendingDeletionTaskIdAsync(entityType, entityId, cancellationToken)).HasValue;
    }

    private async Task<Guid?> PendingDeletionTaskIdAsync(
        string entityType,
        long entityId,
        CancellationToken cancellationToken
    )
    {
        return await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && x.EntityType == entityType
                        && x.EntityId == entityId
                        && x.OperationType == ExecutionOperationTypes.Delete
                        && PendingStatuses.Contains(x.Status))
            .OrderByDescending(x => x.Id)
            .Select(x => (Guid?)x.PublicId)
            .FirstOrDefaultAsync(cancellationToken);
    }

    private static void ValidateOperations(
        IReadOnlyList<TechnicalPermissionOperationModel> operations,
        string connectorType
    )
    {
        var normalizedTypes = operations.Select(x => NormalizeOperationType(x.OperationType)).ToArray();
        var duplicates = normalizedTypes.GroupBy(x => x, StringComparer.OrdinalIgnoreCase).Where(x => x.Count() > 1).Select(x => x.Key).ToArray();
        if (duplicates.Length > 0)
        {
            throw new InvalidOperationException($"Hay operaciones técnicas duplicadas: {string.Join(", ", duplicates)}.");
        }
        var missing = RequiredPermissionOperationTypes.Except(normalizedTypes, StringComparer.OrdinalIgnoreCase).ToArray();
        if (missing.Length > 0)
        {
            throw new InvalidOperationException($"Faltan operaciones técnicas obligatorias: {string.Join(", ", missing)}.");
        }

        foreach (var operation in operations)
        {
            var mode = NormalizeExecutionMode(operation.ExecutionMode);
            if (mode == TechnicalPermissionExecutionModes.InheritConnector
                && (!string.IsNullOrWhiteSpace(operation.CommandTemplate)
                    || operation.TimeoutSeconds.HasValue
                    || operation.MaxRetries.HasValue
                    || !string.IsNullOrWhiteSpace(operation.IdempotencyMode)))
            {
                throw new InvalidOperationException("Una operación que hereda del Conector no puede guardar valores propios.");
            }
            ConnectorOperationConfigurationService.NormalizeCommandTemplate(connectorType, operation.CommandTemplate);
            if (mode != TechnicalPermissionExecutionModes.InheritConnector)
            {
                var maxRetries = Math.Clamp(operation.MaxRetries ?? 0, 0, 10);
                var idempotencyMode = ConnectorOperationConfigurationService.NormalizeIdempotencyMode(operation.IdempotencyMode);
                ConnectorOperationConfigurationService.ValidateRetryConfiguration(maxRetries, idempotencyMode);
            }
        }
    }

    private static void ValidateRoleOperations(
        IReadOnlyList<TechnicalRoleOperationModel> operations,
        string connectorType,
        string materializationMode
    )
    {
        if (materializationMode == TechnicalRoleMaterializationModes.LogicalContainer)
        {
            if (operations.Count > 0)
            {
                throw new InvalidOperationException(
                    "Un Rol Técnico que sólo es contenedor lógico no admite operaciones propias; sus contenidos se procesan siempre de forma implícita.");
            }
            return;
        }

        var normalizedTypes = operations.Select(x => NormalizeOperationType(x.OperationType)).ToArray();
        var duplicates = normalizedTypes
            .GroupBy(x => x, StringComparer.OrdinalIgnoreCase)
            .Where(x => x.Count() > 1)
            .Select(x => x.Key)
            .ToArray();
        if (duplicates.Length > 0)
        {
            throw new InvalidOperationException($"Hay operaciones del Rol Técnico duplicadas: {string.Join(", ", duplicates)}.");
        }

        foreach (var operation in operations)
        {
            var source = TechnicalRoleOperationConfigurationSources.Normalize(operation.ConfigurationSource);
            var targetScope = string.IsNullOrWhiteSpace(operation.TargetScope)
                ? null
                : TechnicalRoleOperationTargetScopes.Normalize(operation.TargetScope);
            if (source == TechnicalRoleOperationConfigurationSources.Inherited)
            {
                if (!string.IsNullOrWhiteSpace(operation.ExecutionMode)
                    || !string.IsNullOrWhiteSpace(operation.CommandTemplate)
                    || operation.TimeoutSeconds.HasValue
                    || operation.MaxRetries.HasValue
                    || !string.IsNullOrWhiteSpace(operation.IdempotencyMode))
                {
                    throw new InvalidOperationException("Una operación heredada del Conector sólo puede reemplazar el alcance de objetivos.");
                }
                continue;
            }

            if (source == TechnicalRoleOperationConfigurationSources.Disabled)
            {
                if (!string.IsNullOrWhiteSpace(operation.ExecutionMode)
                    || targetScope is not null
                    || !string.IsNullOrWhiteSpace(operation.CommandTemplate)
                    || operation.TimeoutSeconds.HasValue
                    || operation.MaxRetries.HasValue
                    || !string.IsNullOrWhiteSpace(operation.IdempotencyMode))
                {
                    throw new InvalidOperationException("Una operación deshabilitada no puede conservar valores de ejecución ni alcance.");
                }
                continue;
            }

            NormalizeRoleExecutionMode(operation.ExecutionMode);
            ConnectorOperationConfigurationService.NormalizeCommandTemplate(connectorType, operation.CommandTemplate);
            var maxRetries = Math.Clamp(operation.MaxRetries ?? 0, 0, 10);
            var idempotencyMode = ConnectorOperationConfigurationService.NormalizeIdempotencyMode(operation.IdempotencyMode);
            ConnectorOperationConfigurationService.ValidateRetryConfiguration(maxRetries, idempotencyMode);
        }
    }

    private static string NormalizeOperationType(
        string value
    )
    {
        var match = RequiredPermissionOperationTypes.FirstOrDefault(x => x.Equals(value?.Trim(), StringComparison.OrdinalIgnoreCase));
        return match ?? throw new InvalidOperationException($"Tipo de operación técnica no válido: {value}.");
    }

    private static string NormalizeExecutionMode(
        string? value
    )
    {
        var requested = Clean(value, TechnicalPermissionExecutionModes.InheritConnector);
        var modes = new[]
        {
            TechnicalPermissionExecutionModes.InheritConnector,
            TechnicalPermissionExecutionModes.Automatic,
            TechnicalPermissionExecutionModes.Unavailable
        };
        var match = modes.FirstOrDefault(x => x.Equals(requested, StringComparison.OrdinalIgnoreCase));
        return match ?? throw new InvalidOperationException($"Modo de ejecución técnica no válido: {requested}.");
    }

    private static string NormalizeRoleExecutionMode(
        string? value
    )
    {
        var requested = Clean(value);
        return TechnicalPermissionExecutionModes.Automatic.Equals(requested, StringComparison.OrdinalIgnoreCase)
            ? TechnicalPermissionExecutionModes.Automatic
            : throw new InvalidOperationException("Una operación propia de Rol Técnico debe usar ejecución automática.");
    }

    private async Task<SaveTechnicalRoleModelRequest> ResolveRoleRequestAsync(
        SaveTechnicalRoleModelRequest request,
        CancellationToken cancellationToken,
        TechnicalRoleModelReadModel? current = null
    )
    {
        ArgumentNullException.ThrowIfNull(request);
        var relations = request.RoleRelations?.ToArray();
        var relationIds = relations?.Select(x => x.ContributingTechnicalRoleId).ToArray() ?? Array.Empty<Guid>();
        var internalRelationIds = await ResolveInternalIdsAsync<TechnicalRole>(relationIds, "Roles Técnicos relacionados", cancellationToken);
        var hydratedRelations = relations?.Select((relation, index) => relation with
        {
            InternalContributingTechnicalRoleId = internalRelationIds[index]
        }).ToArray();
        long? internalResourceId = request.TechnicalAccessResourceId.HasValue
            ? await ResolveRequiredInternalIdAsync<TechnicalAccessResource>(request.TechnicalAccessResourceId.Value, "Recurso Técnico", cancellationToken)
            : null;
        var resource = request.Resource?.ToModel(request.TechnicalAccessResourceId);
        if (resource is not null)
        {
            resource = resource with { InternalId = internalResourceId };
        }

        var mode = TechnicalRoleMaterializationModes.Normalize(request.MaterializationMode);
        var preservesLegacyDestination = false;
        long? internalConnectorId = null;
        if (mode == TechnicalRoleMaterializationModes.LogicalContainer)
        {
            if (request.BusinessApplicationId.HasValue || request.ConnectorId.HasValue)
                throw new InvalidOperationException("Un contenedor lógico no define una Aplicación ni un Conector propios.");
            if (!string.IsNullOrWhiteSpace(request.Action) || !string.IsNullOrWhiteSpace(request.AccessRight)
                || request.AccessMechanismId.HasValue || internalResourceId.HasValue || resource is not null)
                throw new InvalidOperationException("Un Rol lógico no define tipo de acceso, derecho SQL, recurso ni mecanismo físico.");
            request = request with { Action = string.Empty, AccessRight = string.Empty };
        }
        else
        {
            if (!request.BusinessApplicationId.HasValue || !request.ConnectorId.HasValue)
                throw new InvalidOperationException("Un Rol Técnico físico requiere Aplicación y Conector.");
            var connector = await _db.Connectors.AsNoTracking().Include(value => value.TechnicalConnection)
                .SingleAsync(value => value.PublicId == request.ConnectorId && !value.IsDeleted, cancellationToken);
            internalConnectorId = connector.Id;
            var action = ConnectorOperationConfigurationService.NormalizePermissionAction(connector.TechnicalConnection.Type, request.Action);
            request = request with { Action = action, AccessRight = NormalizeAccessRight(action, request.AccessRight) };
            preservesLegacyDestination = PreservesLegacyRoleDestination(current, request);
            resource = preservesLegacyDestination ? null
                : await NormalizeMechanismResourceAsync(connector, request.BusinessApplicationId.Value, request.AccessMechanismId,
                    action, resource, internalResourceId, request.Code, request.Name, cancellationToken);
        }

        if (mode == TechnicalRoleMaterializationModes.PlatformEntitlement && !preservesLegacyDestination)
            await ValidateScopedSqlOperationsAsync(request.ConnectorId!.Value, request.AccessMechanismId, resource, internalResourceId,
                null, request.Operations, cancellationToken);

        return request with
        {
            InternalBusinessApplicationId = request.BusinessApplicationId.HasValue
                ? await ResolveRequiredInternalIdAsync<BusinessApplication>(request.BusinessApplicationId.Value, "Aplicación", cancellationToken) : null,
            InternalConnectorId = internalConnectorId,
            InternalTechnicalPermissionIds = await ResolveInternalIdsAsync<TechnicalPermission>(request.TechnicalPermissionIds, "Permisos Técnicos", cancellationToken),
            InternalTechnicalAccessResourceId = internalResourceId,
            ResolvedResource = resource,
            RoleRelations = hydratedRelations,
            MaterializationMode = mode,
            Description = Clean(request.Description),
            Criticality = Clean(request.Criticality, "Medium"),
            Status = Clean(request.Status, "Active")
        };
    }

    private async Task<SaveTechnicalPermissionModelRequest> ResolvePermissionRequestAsync(
        SaveTechnicalPermissionModelRequest request,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(request);
        long? internalResourceId = request.TechnicalAccessResourceId.HasValue
            ? await ResolveRequiredInternalIdAsync<TechnicalAccessResource>(request.TechnicalAccessResourceId.Value, "Recurso Técnico", cancellationToken)
            : null;
        var resource = request.Resource?.ToModel(request.TechnicalAccessResourceId);
        if (resource is not null)
        {
            resource = resource with { InternalId = internalResourceId };
        }

        var connector = await _db.Connectors.AsNoTracking().Include(value => value.TechnicalConnection)
            .SingleAsync(value => value.PublicId == request.ConnectorId && !value.IsDeleted, cancellationToken);
        var action = ConnectorOperationConfigurationService.NormalizePermissionAction(connector.TechnicalConnection.Type, request.Action);
        resource = await NormalizeMechanismResourceAsync(connector, request.BusinessApplicationId, request.AccessMechanismId, action, resource, internalResourceId,
            request.Code, request.Name, cancellationToken);

        await ValidateScopedSqlOperationsAsync(request.ConnectorId, request.AccessMechanismId, resource, internalResourceId,
            request.Operations, null, cancellationToken);

        return request with
        {
            InternalBusinessApplicationId = await ResolveRequiredInternalIdAsync<BusinessApplication>(request.BusinessApplicationId, "Aplicación", cancellationToken),
            InternalConnectorId = connector.Id,
            InternalTechnicalAccessResourceId = internalResourceId,
            ResolvedResource = resource,
            Action = action,
            AccessRight = NormalizeAccessRight(action, request.AccessRight),
            Description = Clean(request.Description),
            Criticality = Clean(request.Criticality, "Medium"),
            Status = Clean(request.Status, "Active")
        };
    }

    private async Task<long?> TryResolveInternalIdAsync<TEntity>(
        Guid publicId,
        CancellationToken cancellationToken
    )
        where TEntity : PublicEntity
    {
        if (publicId == Guid.Empty)
        {
            return null;
        }
        return await _db.Set<TEntity>().AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.PublicId == publicId && !x.IsDeleted)
            .Select(x => (long?)x.Id)
            .SingleOrDefaultAsync(cancellationToken);
    }

    private async Task<long> ResolveRequiredInternalIdAsync<TEntity>(
        Guid publicId,
        string label,
        CancellationToken cancellationToken
    )
        where TEntity : PublicEntity

    {
        return await TryResolveInternalIdAsync<TEntity>(publicId, cancellationToken)
           ?? throw new InvalidOperationException($"No se encontró {label} con el identificador público indicado.");
    }

    private async Task<long[]> ResolveInternalIdsAsync<TEntity>(
        IReadOnlyCollection<Guid>? publicIds,
        string label,
        CancellationToken cancellationToken
    )
        where TEntity : PublicEntity
    {
        var normalized = (publicIds ?? Array.Empty<Guid>())
            .Where(id => id != Guid.Empty)
            .Distinct()
            .ToArray();
        if (normalized.Length == 0)
        {
            return Array.Empty<long>();
        }
        var resolved = await _db.Set<TEntity>().AsNoTracking().IgnoreQueryFilters()
            .Where(x => normalized.Contains(x.PublicId) && !x.IsDeleted)
            .Select(x => new { x.PublicId, x.Id })
            .ToDictionaryAsync(x => x.PublicId, x => x.Id, cancellationToken);
        if (resolved.Count != normalized.Length)
        {
            throw new InvalidOperationException($"Uno o más {label} no existen o están eliminados.");
        }
        return normalized.Select(id => resolved[id]).ToArray();
    }

    private static long[] NormalizeIds(
        IReadOnlyList<long>? values,
        int maximum,
        string label
    )
    {
        var result = (values ?? Array.Empty<long>()).Where(x => x > 0).Distinct().OrderBy(x => x).ToArray();
        if (result.Length > maximum)
        {
            throw new InvalidOperationException($"No pueden seleccionarse más de {maximum} {label} en una operación.");
        }
        return result;
    }

    private static void ApplyRowVersion(
        Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry entry,
        string? value
    )
    {
        var property = entry.Property(nameof(SATAxis.Domain.Common.BaseEntity.RowVersion));
        var version = UpdateVersion.RequireMatch(value, (byte[])property.CurrentValue!);
        UpdateVersion.RequireMatch(value, (byte[])property.OriginalValue!);
        property.OriginalValue = version;
    }

    private static string EncodeRowVersion(
        byte[]? value
    )
    {
        return value is { Length: > 0 } ? Convert.ToBase64String(value) : string.Empty;
    }

    private static string Required(
        string? value,
        string label,
        int maximum
    )
    {
        var clean = (value ?? string.Empty).Trim();
        if (clean.Length == 0)
        {
            throw new InvalidOperationException($"{label} es obligatorio.");
        }
        if (clean.Length > maximum)
        {
            throw new InvalidOperationException($"{label} no puede superar {maximum} caracteres.");
        }
        return clean;
    }

    private static string Clean(
        string? value,
        string fallback = ""
    )
    {
        return string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
    }

    private static string? NullIfEmpty(
        string? value
    )
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    internal static bool IsCritical(
        string? criticality
    )
    {
        return criticality?.Trim() is "Critical" or "Crítico" or "Critico";
    }

    private static long? PositiveOrNull(
        long? value
    )
    {
        return value is > 0 ? value : null;
    }

    private static void SoftDelete(
        SATAxis.Domain.Common.BaseEntity entity
    )
    {
        entity.IsDeleted = true;
        entity.DeletedAt = DateTimeOffset.UtcNow;
        entity.UpdatedAt = DateTimeOffset.UtcNow;
    }

}
