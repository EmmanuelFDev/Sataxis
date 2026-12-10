using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

public sealed class AccessCatalogPublicBoundaryService : IAccessCatalogPublicBoundaryService
{
    private readonly SataxisDbContext _db;

    public AccessCatalogPublicBoundaryService(
        SataxisDbContext db
    )
    {
        _db = db;
    }

    public async Task<UseCaseResponse?> ValidateSoDRuleScopeAsync(SoDRule rule, CancellationToken cancellationToken = default)
    {
        var roleIds = new[] { rule.FirstTechnicalRoleId, rule.SecondTechnicalRoleId }.Where(id => id.HasValue).Select(id => id!.Value).ToArray();
        var permissionIds = new[] { rule.FirstTechnicalPermissionId, rule.SecondTechnicalPermissionId }.Where(id => id.HasValue).Select(id => id!.Value).ToArray();
        var roles = await _db.TechnicalRoles.AsNoTracking().Where(role => roleIds.Contains(role.Id) && !role.IsDeleted).ToListAsync(cancellationToken);
        var permissions = await _db.TechnicalPermissions.AsNoTracking().Where(permission => permissionIds.Contains(permission.Id) && !permission.IsDeleted).ToListAsync(cancellationToken);
        if (roles.Count + permissions.Count != 2)
            return new(UseCaseHttpStatus.BadRequest, new { error = "Los dos accesos de la regla deben existir." });
        var destinations = await new TechnicalRoleGraphResolutionService(_db).ResolveDestinationsAsync(roleIds, cancellationToken);
        if ((rule.BusinessApplicationId.HasValue || rule.TechnicalPlatformId.HasValue)
            && roleIds.Any(id => destinations[id].Count == 0))
            return new(UseCaseHttpStatus.BadRequest, new { error = "Un contenedor sin destinos no puede pertenecer al ámbito físico de la regla SoD." });
        var scopes = roleIds.SelectMany(id => destinations[id])
            .Concat(permissions.Select(permission => (ApplicationId: permission.BusinessApplicationId, ConnectorId: permission.ConnectorId)))
            .Distinct().ToArray();
        var connectorIds = scopes.Select(scope => scope.ConnectorId).Distinct().ToArray();
        var platforms = await _db.Connectors.AsNoTracking().Where(connector => connectorIds.Contains(connector.Id) && !connector.IsDeleted)
            .ToDictionaryAsync(connector => connector.Id, connector => connector.TechnicalConnection.TechnicalPlatformId, cancellationToken);
        if (platforms.Count != connectorIds.Length || (rule.BusinessApplicationId.HasValue && scopes.Any(target => target.ApplicationId != rule.BusinessApplicationId)))
            return new(UseCaseHttpStatus.BadRequest, new { error = "Los dos accesos deben existir y pertenecer a la Aplicación indicada." });
        var applications = scopes.Select(target => target.ApplicationId).ToList();
        if (rule.BusinessApplicationId.HasValue) applications.Add(rule.BusinessApplicationId.Value);
        if (rule.TechnicalPlatformId.HasValue)
        {
            if (platforms.Values.Any(platformId => platformId != rule.TechnicalPlatformId))
                return new(UseCaseHttpStatus.BadRequest, new { error = "Los dos accesos deben pertenecer a la Plataforma indicada." });
            var validApplications = await ApplicationPlatformScopeQuery.From(_db.BusinessApplicationConnectors.AsNoTracking().IgnoreQueryFilters())
                .Where(link => link.TechnicalPlatformId == rule.TechnicalPlatformId && applications.Contains(link.BusinessApplicationId))
                .Select(link => link.BusinessApplicationId).Distinct().ToListAsync(cancellationToken);
            if (applications.Any(id => !validApplications.Contains(id)))
                return new(UseCaseHttpStatus.BadRequest, new { error = "Los accesos y la Aplicación deben pertenecer a la Plataforma indicada." });
        }
        return null;
    }

    public async Task<OperationResult<Account>> ResolveAsync(
        SaveAccountRequest request,
        CancellationToken cancellationToken = default
    )
   {
        var platformId = await PublicEntityIdResolver.ResolveIdAsync<TechnicalPlatform>(_db, request.TechnicalPlatformId, cancellationToken);
       if (!platformId.HasValue)
        {
            return OperationResult<Account>.NotFound("No se encontró la Plataforma Técnica indicada.");
       }
        var personId = await PublicEntityIdResolver.ResolveIdAsync<Person>(_db, request.PersonId, cancellationToken);
       if (Missing(request.PersonId, personId))
        {
            return OperationResult<Account>.NotFound("No se encontró la Identidad indicada.");
       }
        var entity = new Account
        {
            PersonId = personId,
            TechnicalPlatformId = platformId.Value,
            Username = request.Username,
            Domain = request.Domain,
            AccountType = request.AccountType,
            Status = request.Status,
            LastLoginAt = request.LastLoginAt,
            CreatedOnPlatformAt = request.CreatedOnPlatformAt,
            ExpiresAt = request.ExpiresAt,
            IsPrivileged = request.IsPrivileged,
            Source = request.Source,
            Notes = request.Notes
        };
        entity.NormalizeUsername();
        return OperationResult<Account>.Success(entity);
    }

    public async Task<IReadOnlyList<AccountResponse>> ToResponsesAsync(
        IReadOnlyCollection<Account> entities,
        CancellationToken cancellationToken = default
    )
    {
        var personIds = entities.Select(x => x.PersonId)
            .Where(x => x.HasValue).Select(x => x!.Value).Distinct().ToArray();
        var platformIds = entities.Select(x => x.TechnicalPlatformId).Distinct().ToArray();
        var personLabels = await _db.Persons.AsNoTracking().IgnoreQueryFilters()
            .Where(x => personIds.Contains(x.Id))
            .Select(x => new { x.Id, x.PublicId, Name = ((x.LastName ?? "") + " " + (x.FirstName ?? "")).Trim(), x.EmployeeNumber })
            .ToDictionaryAsync(x => x.Id, cancellationToken);
        var platformLabels = await _db.TechnicalPlatforms.AsNoTracking().IgnoreQueryFilters()
            .Where(x => platformIds.Contains(x.Id))
            .Select(x => new { x.Id, x.PublicId, x.Name, x.Code })
            .ToDictionaryAsync(x => x.Id, cancellationToken);
        var people = personLabels.ToDictionary(x => x.Key, x => x.Value.PublicId);
        var platforms = platformLabels.ToDictionary(x => x.Key, x => x.Value.PublicId);
        var governedOperations = await GovernedOperationSummaryQuery.LatestByEntityAsync(
            _db,
            ModelActionExecutionPolicies.AccountEntityType,
            entities.ToDictionary(x => x.Id, x => x.PublicId),
            cancellationToken);
        var pendingOperations = await EntityPendingOperationSummaryQuery.VisibleAsync(_db, nameof(Account),
            entities.ToDictionary(x => x.Id, x => x.PublicId), governedOperations, cancellationToken);
        var auditUsers = await AuditActorPublicIdResolver.ResolveAsync(_db, entities, cancellationToken);
        return entities.Select(x =>
        {
            var operations = governedOperations.GetValueOrDefault(x.Id) ?? [];
            var pendingDeletion = operations.FirstOrDefault(operation =>
                operation.OperationType == ExecutionOperationTypes.Delete && operation.IsPending);
            var pendingOwnershipChange = operations.FirstOrDefault(operation =>
                operation.OperationType == ExecutionOperationTypes.UpdateAttributes
                && operation.JobType == ExecutionQueueTypes.AccessModelReconciliation
                && operation.IsPending);
            return new AccountResponse(x.PublicId, PublicId(x.PersonId, people), platforms[x.TechnicalPlatformId], x.Username, x.NormalizedUsername, x.Domain, x.AccountType, x.Status, x.LastLoginAt, x.CreatedOnPlatformAt, x.ExpiresAt, x.IsPrivileged, x.AccountType is "Technical" or "Service", !x.PersonId.HasValue, x.Source, x.Notes, x.CreatedAt, PublicId(x.CreatedBySysUserId, auditUsers), x.UpdatedAt, PublicId(x.UpdatedBySysUserId, auditUsers), x.DeletedAt, PublicId(x.DeletedBySysUserId, auditUsers), x.IsDeleted, pendingDeletion is not null, pendingDeletion?.TaskId, pendingOwnershipChange is not null, pendingOwnershipChange?.TaskId, x.RowVersion)
            {
                TechnicalPlatformName = platformLabels.GetValueOrDefault(x.TechnicalPlatformId)?.Name,
                TechnicalPlatformCode = platformLabels.GetValueOrDefault(x.TechnicalPlatformId)?.Code,
                PersonName = x.PersonId.HasValue ? personLabels.GetValueOrDefault(x.PersonId.Value)?.Name : null,
                PersonEmployeeNumber = x.PersonId.HasValue ? personLabels.GetValueOrDefault(x.PersonId.Value)?.EmployeeNumber : null,
                PendingOperations = pendingOperations.GetValueOrDefault(x.Id) ?? [],
                GovernedOperations = operations
            };
        }).ToArray();
    }

    public async Task<AccountResponse> ToResponseAsync(
        Account entity,
        CancellationToken cancellationToken = default
    )
    {
        return (await ToResponsesAsync(new[] { entity }, cancellationToken))[0];
    }

    public async Task<IReadOnlyList<AccountGovernedStateDto>> GetAccountGovernedStatesAsync(
        IReadOnlyCollection<Guid> accountIds,
        CancellationToken cancellationToken = default
    )
    {
        var publicIds = accountIds
            .Where(id => id != Guid.Empty)
            .Distinct()
            .ToArray();
        if (publicIds.Length == 0)
            return [];

        var accounts = await _db.Accounts.AsNoTracking().IgnoreQueryFilters()
            .Where(account => publicIds.Contains(account.PublicId))
            .Select(account => new
            {
                account.Id,
                account.PublicId,
                account.Status,
                account.UpdatedAt,
                account.RowVersion,
                account.IsDeleted
            })
            .ToArrayAsync(cancellationToken);
        var operations = await GovernedOperationSummaryQuery.LatestByEntityAsync(
            _db,
            ModelActionExecutionPolicies.AccountEntityType,
            accounts.ToDictionary(account => account.Id, account => account.PublicId),
            cancellationToken);

        var pending = await EntityPendingOperationSummaryQuery.VisibleAsync(_db, nameof(Account),
            accounts.ToDictionary(account => account.Id, account => account.PublicId), operations, cancellationToken);
        return accounts.Select(account => new AccountGovernedStateDto(
            account.PublicId,
            account.Status,
            account.UpdatedAt,
            account.RowVersion,
            account.IsDeleted,
            operations.GetValueOrDefault(account.Id) ?? []) { PendingOperations = pending.GetValueOrDefault(account.Id) ?? [] }).ToArray();
    }

    public async Task<AccountGovernedDetailStateDto?> GetAccountGovernedDetailAsync(
        Guid accountId,
        CancellationToken cancellationToken = default
    )
    {
        var account = await _db.Accounts.AsNoTracking().IgnoreQueryFilters()
            .SingleOrDefaultAsync(entity => entity.PublicId == accountId, cancellationToken);
        if (account is null)
            return null;

        return (await BuildAccountGovernedDetailsAsync([account], cancellationToken)).Single();
    }

    public async Task<IReadOnlyList<AccountGovernedDetailStateDto>?> GetPersonAccountGovernedDetailsAsync(
        Guid personId,
        CancellationToken cancellationToken = default
    )
    {
        var personInternalId = await _db.Persons.AsNoTracking()
            .Where(person => !person.IsDeleted && person.PublicId == personId)
            .Select(person => (long?)person.Id)
            .SingleOrDefaultAsync(cancellationToken);
        if (!personInternalId.HasValue)
            return null;

        var accounts = await _db.Accounts.AsNoTracking().IgnoreQueryFilters()
            .Where(account => !account.IsDeleted && account.PersonId == personInternalId.Value)
            .OrderBy(account => account.Username)
            .ToArrayAsync(cancellationToken);
        return await BuildAccountGovernedDetailsAsync(accounts, cancellationToken);
    }

    private async Task<IReadOnlyList<AccountGovernedDetailStateDto>> BuildAccountGovernedDetailsAsync(
        IReadOnlyCollection<Account> accounts,
        CancellationToken cancellationToken
    )
    {
        if (accounts.Count == 0)
            return [];

        var responses = await ToResponsesAsync(accounts, cancellationToken);
        var accountIds = accounts.Select(account => account.Id).ToArray();
        var connectionRows = await (
            from relation in _db.AccountTechnicalConnections.AsNoTracking().IgnoreQueryFilters()
            join connection in _db.TechnicalConnections.AsNoTracking().IgnoreQueryFilters()
                on relation.TechnicalConnectionId equals connection.Id
            where accountIds.Contains(relation.AccountId) && !relation.IsDeleted
            orderby connection.Name, connection.Code
            select new
            {
                relation.Id,
                relation.AccountId,
                relation.ExternalAccountId,
                relation.ExternalAccountIdType,
                relation.ExternalScope,
                relation.ObservedAccountName,
                relation.ObservedStatus,
                relation.ResolutionStatus,
                relation.Source,
                relation.LastReconciledAt,
                relation.LastOperationStatus,
                relation.IsDeleted,
                ConnectorId = relation.Connector!.PublicId,
                ConnectorName = relation.Connector.Name,
                TechnicalConnectionId = connection.PublicId,
                TechnicalConnectionInternalId = connection.Id,
                TechnicalConnectionCode = connection.Code,
                TechnicalConnectionName = connection.Name
            }).ToArrayAsync(cancellationToken);
        var relationOperations = await GovernedOperationSummaryQuery.LatestByEntityAsync(
            _db,
            ModelActionExecutionPolicies.AccountTechnicalConnectionEntityType,
            connectionRows.ToDictionary(row => row.Id, row => row.TechnicalConnectionId),
            cancellationToken);
        var connectionsByAccount = connectionRows
            .GroupBy(row => row.AccountId)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyList<AccountTechnicalConnectionGovernedStateDto>)group.Select(row =>
                    new AccountTechnicalConnectionGovernedStateDto(
                        row.TechnicalConnectionId,
                        row.TechnicalConnectionCode,
                        row.TechnicalConnectionName,
                        row.ConnectorId,
                        row.ConnectorName,
                        row.ExternalAccountId,
                        row.ExternalAccountIdType,
                        row.ExternalScope,
                        row.ObservedAccountName,
                        row.ObservedStatus,
                        row.ResolutionStatus,
                        row.Source,
                        row.LastReconciledAt,
                        row.LastOperationStatus,
                        row.IsDeleted,
                        relationOperations.GetValueOrDefault(row.Id) ?? []))
                    .ToArray());
        var accountByPublicId = accounts.ToDictionary(account => account.PublicId);

        return responses.Select(response =>
        {
            var account = accountByPublicId[response.Id];
            return new AccountGovernedDetailStateDto(
                response,
                connectionsByAccount.GetValueOrDefault(account.Id) ?? []);
        }).ToArray();
    }

    public async Task<OperationResult<TechnicalPlatform>> ResolveAsync(
        SaveTechnicalPlatformRequest request,
        CancellationToken cancellationToken = default
    )
   {
        var technicalOwnerId = await PublicEntityIdResolver.ResolveIdAsync<Person>(_db, request.TechnicalOwnerPersonId, cancellationToken);
       if (Missing(request.TechnicalOwnerPersonId, technicalOwnerId))
        {
            return OperationResult<TechnicalPlatform>.NotFound("No se encontró la Identidad responsable técnica indicada.");
       }
        var functionalOwnerId = await PublicEntityIdResolver.ResolveIdAsync<Person>(_db, request.FunctionalOwnerPersonId, cancellationToken);
       if (Missing(request.FunctionalOwnerPersonId, functionalOwnerId))
        {
            return OperationResult<TechnicalPlatform>.NotFound("No se encontró la Identidad responsable funcional indicada.");
       }
        var securityOwnerId = await PublicEntityIdResolver.ResolveIdAsync<Person>(_db, request.SecurityOwnerPersonId, cancellationToken);
       if (Missing(request.SecurityOwnerPersonId, securityOwnerId))
        {
            return OperationResult<TechnicalPlatform>.NotFound("No se encontró la Identidad responsable de seguridad indicada.");
        }
        return OperationResult<TechnicalPlatform>.Success(new TechnicalPlatform
        {
            Code = request.Code, Name = request.Name, Type = request.Type, Description = request.Description, Criticality = request.Criticality,
            TechnicalOwnerPersonId = technicalOwnerId, FunctionalOwnerPersonId = functionalOwnerId, SecurityOwnerPersonId = securityOwnerId,
            Environment = request.Environment, Status = request.Status
        });
    }

    public async Task<IReadOnlyList<TechnicalPlatformResponse>> ToResponsesAsync(
        IReadOnlyCollection<TechnicalPlatform> entities,
        CancellationToken cancellationToken = default
    )
    {
        var personIds = entities.SelectMany(x => new[] { x.TechnicalOwnerPersonId, x.FunctionalOwnerPersonId, x.SecurityOwnerPersonId })
            .Where(x => x.HasValue).Select(x => x!.Value).Distinct().ToArray();
        var personLabels = await _db.Persons.AsNoTracking().IgnoreQueryFilters().Where(x => personIds.Contains(x.Id))
            .Select(x => new { x.Id, x.PublicId, Name = ((x.FirstName ?? "") + " " + (x.LastName ?? "")).Trim(), x.EmployeeNumber })
            .ToDictionaryAsync(x => x.Id, cancellationToken);
        var people = personLabels.ToDictionary(x => x.Key, x => x.Value.PublicId);
        var governedOperations = await GovernedOperationSummaryQuery.LatestByEntityAsync(
            _db,
            ModelActionExecutionPolicies.TechnicalPlatformEntityType,
            entities.ToDictionary(x => x.Id, x => x.PublicId),
            cancellationToken);
        var auditUsers = await AuditActorPublicIdResolver.ResolveAsync(_db, entities, cancellationToken);
        var pendingOperations = await EntityPendingOperationSummaryQuery.VisibleAsync(_db, nameof(TechnicalPlatform),
            entities.ToDictionary(x => x.Id, x => x.PublicId), governedOperations, cancellationToken);
        return entities.Select(x =>
        {
            var operations = governedOperations.GetValueOrDefault(x.Id) ?? [];
            var pendingDeletion = operations.FirstOrDefault(operation =>
                operation.OperationType == ExecutionOperationTypes.Delete && operation.IsPending);
            return new TechnicalPlatformResponse(x.PublicId, x.Code, x.Name, x.Type, x.Description, x.Criticality, PublicId(x.TechnicalOwnerPersonId, people), PublicId(x.FunctionalOwnerPersonId, people), PublicId(x.SecurityOwnerPersonId, people), x.Environment, x.Status, x.CreatedAt, PublicId(x.CreatedBySysUserId, auditUsers), x.UpdatedAt, PublicId(x.UpdatedBySysUserId, auditUsers), x.DeletedAt, PublicId(x.DeletedBySysUserId, auditUsers), x.IsDeleted, pendingDeletion is not null, pendingDeletion?.TaskId, x.RowVersion)
            {
                CreationPending = x.CreationPending,
                FunctionalOwnerName = x.FunctionalOwnerPersonId.HasValue ? personLabels.GetValueOrDefault(x.FunctionalOwnerPersonId.Value)?.Name : null,
                FunctionalOwnerEmployeeNumber = x.FunctionalOwnerPersonId.HasValue ? personLabels.GetValueOrDefault(x.FunctionalOwnerPersonId.Value)?.EmployeeNumber : null,
                TechnicalOwnerName = x.TechnicalOwnerPersonId.HasValue ? personLabels.GetValueOrDefault(x.TechnicalOwnerPersonId.Value)?.Name : null,
                TechnicalOwnerEmployeeNumber = x.TechnicalOwnerPersonId.HasValue ? personLabels.GetValueOrDefault(x.TechnicalOwnerPersonId.Value)?.EmployeeNumber : null,
                SecurityOwnerName = x.SecurityOwnerPersonId.HasValue ? personLabels.GetValueOrDefault(x.SecurityOwnerPersonId.Value)?.Name : null,
                SecurityOwnerEmployeeNumber = x.SecurityOwnerPersonId.HasValue ? personLabels.GetValueOrDefault(x.SecurityOwnerPersonId.Value)?.EmployeeNumber : null,
                PendingOperations = pendingOperations.GetValueOrDefault(x.Id) ?? [],
                GovernedOperations = operations,
            };
        }).ToArray();
    }

    public async Task<TechnicalPlatformResponse> ToResponseAsync(
        TechnicalPlatform entity,
        CancellationToken cancellationToken = default
    )
    {
        return (await ToResponsesAsync(new[] { entity }, cancellationToken))[0];
    }

    public async Task<OperationResult<TechnicalRole>> ResolveAsync(
        SaveTechnicalRoleRequest request,
        CancellationToken cancellationToken = default
    )
   {
        if (!SATAxis.Application.TechnicalAccess.TechnicalAccessConfiguredStatuses.IsValid(request.Status))
        {
            return OperationResult<TechnicalRole>.Validation(
                "El estado configurado debe ser Active, Inactive, Activo o Inactivo.");
        }
        var isLogical = TechnicalRoleMaterializationModes.Normalize(request.MaterializationMode) == TechnicalRoleMaterializationModes.LogicalContainer;
        if (isLogical && (request.BusinessApplicationId.HasValue || request.ConnectorId.HasValue
            || request.TechnicalAccessResourceId.HasValue || request.AccessMechanismId.HasValue
            || !string.IsNullOrWhiteSpace(request.Action) || !string.IsNullOrWhiteSpace(request.AccessRight)))
            return OperationResult<TechnicalRole>.Validation("Un contenedor lógico no define destino ni operación física propios.");
        var applicationId = await PublicEntityIdResolver.ResolveIdAsync<BusinessApplication>(_db, request.BusinessApplicationId, cancellationToken);
       if (!isLogical && !applicationId.HasValue)
        {
            return OperationResult<TechnicalRole>.NotFound("No se encontró la Aplicación de Negocio indicada.");
       }
        var connectorId = await PublicEntityIdResolver.ResolveIdAsync<Connector>(_db, request.ConnectorId, cancellationToken);
       if (!isLogical && !connectorId.HasValue)
        {
            return OperationResult<TechnicalRole>.NotFound("No se encontró el Conector indicado.");
       }
        var resourceId = await PublicEntityIdResolver.ResolveIdAsync<TechnicalAccessResource>(_db, request.TechnicalAccessResourceId, cancellationToken);
       if (Missing(request.TechnicalAccessResourceId, resourceId))
        {
            return OperationResult<TechnicalRole>.NotFound("No se encontró el Recurso Técnico indicado.");
        }
        return OperationResult<TechnicalRole>.Success(new TechnicalRole
        {
            Code = request.Code, Name = request.Name, MaterializationMode = request.MaterializationMode, DefaultTargetScope = request.DefaultTargetScope,
            BusinessApplicationId = applicationId, ConnectorId = connectorId,
            TechnicalAccessResourceId = resourceId, Action = request.Action, AccessRight = request.AccessRight, AccessMechanismId = request.AccessMechanismId, Description = request.Description, Criticality = request.Criticality, Status = request.Status
        });
    }

    public async Task<IReadOnlyList<TechnicalRoleResponse>> ToResponsesAsync(
        IReadOnlyCollection<TechnicalRole> entities,
        CancellationToken cancellationToken = default
    )
    {
        var connectorIds = entities.Select(x => x.ConnectorId).Distinct().ToArray();
        var platformIdsByConnector = await _db.Connectors.AsNoTracking().IgnoreQueryFilters()
            .Where(x => connectorIds.Contains(x.Id) && !x.IsDeleted)
            .ToDictionaryAsync(x => x.Id, x => x.TechnicalConnection.TechnicalPlatformId, cancellationToken);
        var platforms = await PublicIdsAsync<TechnicalPlatform>(platformIdsByConnector.Values, cancellationToken);
        var applications = await PublicIdsAsync<BusinessApplication>(Values(entities, x => x.BusinessApplicationId), cancellationToken);
        var connectors = await PublicIdsAsync<Connector>(Values(entities, x => x.ConnectorId), cancellationToken);
        var resources = await PublicIdsAsync<TechnicalAccessResource>(Values(entities, x => x.TechnicalAccessResourceId), cancellationToken);
        var auditUsers = await AuditActorPublicIdResolver.ResolveAsync(_db, entities, cancellationToken);
        return entities.Select(x => new TechnicalRoleResponse(x.PublicId, x.Code, x.Name, x.MaterializationMode, x.DefaultTargetScope,
            x.ConnectorId is long connectorId && platformIdsByConnector.TryGetValue(connectorId, out var platformId) ? platforms[platformId] : null,
            PublicId(x.BusinessApplicationId, applications), PublicId(x.ConnectorId, connectors), PublicId(x.TechnicalAccessResourceId, resources), x.Description, x.Criticality, x.Status, x.CreatedAt, PublicId(x.CreatedBySysUserId, auditUsers), x.UpdatedAt, PublicId(x.UpdatedBySysUserId, auditUsers), x.DeletedAt, PublicId(x.DeletedBySysUserId, auditUsers), x.IsDeleted, x.RowVersion) { AccessMechanismId = x.AccessMechanismId, Action = x.Action, AccessRight = x.AccessRight }).ToArray();
    }

    public async Task<TechnicalRoleResponse> ToResponseAsync(
        TechnicalRole entity,
        CancellationToken cancellationToken = default
    )
    {
        return (await ToResponsesAsync(new[] { entity }, cancellationToken))[0];
    }

    public async Task<OperationResult<TechnicalPermission>> ResolveAsync(
        SaveTechnicalPermissionRequest request,
        CancellationToken cancellationToken = default
    )
   {
        if (!SATAxis.Application.TechnicalAccess.TechnicalAccessConfiguredStatuses.IsValid(request.Status))
        {
            return OperationResult<TechnicalPermission>.Validation(
                "El estado configurado debe ser Active, Inactive, Activo o Inactivo.");
        }
        var applicationId = await PublicEntityIdResolver.ResolveIdAsync<BusinessApplication>(_db, request.BusinessApplicationId, cancellationToken);
       if (!applicationId.HasValue)
        {
            return OperationResult<TechnicalPermission>.NotFound("No se encontró la Aplicación de Negocio indicada.");
       }
        var connectorId = await PublicEntityIdResolver.ResolveIdAsync<Connector>(_db, request.ConnectorId, cancellationToken);
       if (!connectorId.HasValue)
        {
            return OperationResult<TechnicalPermission>.NotFound("No se encontró el Conector indicado.");
       }
        var resourceId = await PublicEntityIdResolver.ResolveIdAsync<TechnicalAccessResource>(_db, request.TechnicalAccessResourceId, cancellationToken);
       if (!resourceId.HasValue)
        {
            return OperationResult<TechnicalPermission>.NotFound("No se encontró el Recurso Técnico indicado.");
        }
        return OperationResult<TechnicalPermission>.Success(new TechnicalPermission
        {
            Code = request.Code, Name = request.Name, BusinessApplicationId = applicationId.Value, ConnectorId = connectorId.Value,
            TechnicalAccessResourceId = resourceId.Value, Action = request.Action, AccessRight = request.AccessRight, AccessMechanismId = request.AccessMechanismId, Description = request.Description,
            Criticality = request.Criticality, Status = request.Status
        });
    }

    public async Task<IReadOnlyList<TechnicalPermissionResponse>> ToResponsesAsync(
        IReadOnlyCollection<TechnicalPermission> entities,
        CancellationToken cancellationToken = default
    )
    {
        var applications = await PublicIdsAsync<BusinessApplication>(entities.Select(x => x.BusinessApplicationId), cancellationToken);
        var connectors = await PublicIdsAsync<Connector>(entities.Select(x => x.ConnectorId), cancellationToken);
        var resources = await PublicIdsAsync<TechnicalAccessResource>(entities.Select(x => x.TechnicalAccessResourceId), cancellationToken);
        var auditUsers = await AuditActorPublicIdResolver.ResolveAsync(_db, entities, cancellationToken);
        return entities.Select(x => new TechnicalPermissionResponse(x.PublicId, x.Code, x.Name, applications[x.BusinessApplicationId], connectors[x.ConnectorId], resources[x.TechnicalAccessResourceId], x.Action, x.Description, x.Criticality, x.Status, x.CreatedAt, PublicId(x.CreatedBySysUserId, auditUsers), x.UpdatedAt, PublicId(x.UpdatedBySysUserId, auditUsers), x.DeletedAt, PublicId(x.DeletedBySysUserId, auditUsers), x.IsDeleted, x.RowVersion) { AccessRight = x.AccessRight, AccessMechanismId = x.AccessMechanismId }).ToArray();
    }

    public async Task<TechnicalPermissionResponse> ToResponseAsync(
        TechnicalPermission entity,
        CancellationToken cancellationToken = default
    )
    {
        return (await ToResponsesAsync(new[] { entity }, cancellationToken))[0];
    }

    public async Task<OperationResult<SoDRule>> ResolveAsync(
        SaveSoDRuleRequest request,
        CancellationToken cancellationToken = default
    )
   {
        if (request.ValidFrom.HasValue && request.ValidTo.HasValue && request.ValidTo.Value < request.ValidFrom.Value)
        {
            return OperationResult<SoDRule>.Validation("La fecha de fin de vigencia no puede ser anterior a la fecha de inicio.");
        }
        var platformId = await PublicEntityIdResolver.ResolveIdAsync<TechnicalPlatform>(_db, request.TechnicalPlatformId, cancellationToken);
       if (Missing(request.TechnicalPlatformId, platformId))
        {
            return OperationResult<SoDRule>.NotFound("No se encontró la Plataforma Técnica indicada.");
       }
        var applicationId = await PublicEntityIdResolver.ResolveIdAsync<BusinessApplication>(_db, request.BusinessApplicationId, cancellationToken);
       if (Missing(request.BusinessApplicationId, applicationId))
        {
            return OperationResult<SoDRule>.NotFound("No se encontró la Aplicación de Negocio indicada.");
       }
        var firstRoleId = await PublicEntityIdResolver.ResolveIdAsync<TechnicalRole>(_db, request.FirstTechnicalRoleId, cancellationToken);
       if (Missing(request.FirstTechnicalRoleId, firstRoleId))
        {
            return OperationResult<SoDRule>.NotFound("No se encontró el primer Rol Técnico indicado.");
       }
        var secondRoleId = await PublicEntityIdResolver.ResolveIdAsync<TechnicalRole>(_db, request.SecondTechnicalRoleId, cancellationToken);
       if (Missing(request.SecondTechnicalRoleId, secondRoleId))
        {
            return OperationResult<SoDRule>.NotFound("No se encontró el segundo Rol Técnico indicado.");
       }
        var firstPermissionId = await PublicEntityIdResolver.ResolveIdAsync<TechnicalPermission>(_db, request.FirstTechnicalPermissionId, cancellationToken);
       if (Missing(request.FirstTechnicalPermissionId, firstPermissionId))
        {
            return OperationResult<SoDRule>.NotFound("No se encontró el primer Permiso Técnico indicado.");
       }
        var secondPermissionId = await PublicEntityIdResolver.ResolveIdAsync<TechnicalPermission>(_db, request.SecondTechnicalPermissionId, cancellationToken);
       if (Missing(request.SecondTechnicalPermissionId, secondPermissionId))
        {
            return OperationResult<SoDRule>.NotFound("No se encontró el segundo Permiso Técnico indicado.");
       }
        var matrixVersionId = await PublicEntityIdResolver.ResolveIdAsync<SecurityMatrixVersion>(_db, request.SuggestedBySecurityMatrixVersionId, cancellationToken);
       if (Missing(request.SuggestedBySecurityMatrixVersionId, matrixVersionId))
        {
            return OperationResult<SoDRule>.NotFound("No se encontró la Versión de Matriz indicada.");
        }
        return OperationResult<SoDRule>.Success(new SoDRule
        {
            Code = request.Code, Name = request.Name, Description = request.Description, TechnicalPlatformId = platformId, BusinessApplicationId = applicationId,
            FirstTechnicalRoleId = firstRoleId, SecondTechnicalRoleId = secondRoleId, FirstTechnicalPermissionId = firstPermissionId, SecondTechnicalPermissionId = secondPermissionId,
            IncompatibilityType = request.IncompatibilityType, DefinitionSource = request.DefinitionSource, SuggestedBySecurityMatrixVersionId = matrixVersionId,
            Severity = request.Severity, RequiresAccessException = request.RequiresAccessException, ValidFrom = request.ValidFrom, ValidTo = request.ValidTo, Status = request.Status
        });
    }

    public async Task<IReadOnlyList<SoDRuleResponse>> ToResponsesAsync(
        IReadOnlyCollection<SoDRule> entities,
        CancellationToken cancellationToken = default
    )
    {
        var platformIds = Values(entities, x => x.TechnicalPlatformId).Distinct().ToArray();
        var platformLabels = await _db.TechnicalPlatforms.AsNoTracking().IgnoreQueryFilters().Where(x => platformIds.Contains(x.Id))
            .Select(x => new { x.Id, x.PublicId, x.Name, x.Code }).ToDictionaryAsync(x => x.Id, cancellationToken);
        var platforms = platformLabels.ToDictionary(x => x.Key, x => x.Value.PublicId);
        var applications = await PublicIdsAsync<BusinessApplication>(Values(entities, x => x.BusinessApplicationId), cancellationToken);
        var roles = await PublicIdsAsync<TechnicalRole>(entities.SelectMany(x => new[] { x.FirstTechnicalRoleId, x.SecondTechnicalRoleId }).Where(x => x.HasValue).Select(x => x!.Value), cancellationToken);
        var permissions = await PublicIdsAsync<TechnicalPermission>(entities.SelectMany(x => new[] { x.FirstTechnicalPermissionId, x.SecondTechnicalPermissionId }).Where(x => x.HasValue).Select(x => x!.Value), cancellationToken);
        var versions = await PublicIdsAsync<SecurityMatrixVersion>(Values(entities, x => x.SuggestedBySecurityMatrixVersionId), cancellationToken);
        var operationsByEntity = await GovernedOperationSummaryQuery.LatestByEntityAsync(
            _db,
            ModelActionExecutionPolicies.SoDRuleEntityType,
            entities.ToDictionary(entity => entity.Id, entity => entity.PublicId),
            cancellationToken);
        var auditUsers = await AuditActorPublicIdResolver.ResolveAsync(_db, entities, cancellationToken);
        return entities.Select(x =>
        {
            var operations = operationsByEntity.GetValueOrDefault(x.Id) ?? [];
            var deletion = operations.FirstOrDefault(operation =>
                operation.OperationType == ExecutionOperationTypes.Delete
                && (operation.BlocksEntityOperations));
            return new SoDRuleResponse(x.PublicId, x.Code, x.Name, x.Description, PublicId(x.TechnicalPlatformId, platforms), PublicId(x.BusinessApplicationId, applications), PublicId(x.FirstTechnicalRoleId, roles), PublicId(x.SecondTechnicalRoleId, roles), PublicId(x.FirstTechnicalPermissionId, permissions), PublicId(x.SecondTechnicalPermissionId, permissions), x.IncompatibilityType, x.DefinitionSource, PublicId(x.SuggestedBySecurityMatrixVersionId, versions), x.Severity, x.RequiresAccessException, x.ValidFrom, x.ValidTo, x.Status, x.CreatedAt, PublicId(x.CreatedBySysUserId, auditUsers), x.UpdatedAt, PublicId(x.UpdatedBySysUserId, auditUsers), x.DeletedAt, PublicId(x.DeletedBySysUserId, auditUsers), x.IsDeleted, deletion is not null, deletion?.TaskId, x.RowVersion)
            {
                TechnicalPlatformName = x.TechnicalPlatformId.HasValue ? platformLabels.GetValueOrDefault(x.TechnicalPlatformId.Value)?.Name : null,
                TechnicalPlatformCode = x.TechnicalPlatformId.HasValue ? platformLabels.GetValueOrDefault(x.TechnicalPlatformId.Value)?.Code : null,
                GovernedOperations = operations
            };
        }).ToArray();
    }

    public async Task<SoDRuleResponse> ToResponseAsync(
        SoDRule entity,
        CancellationToken cancellationToken = default
    )
    {
        return (await ToResponsesAsync(new[] { entity }, cancellationToken))[0];
    }

    public async Task<OperationResult<AccessGovernancePolicy>> ResolveAsync(
        SaveAccessGovernancePolicyRequest request,
        CancellationToken cancellationToken = default
    )
   {
        var platformId = await PublicEntityIdResolver.ResolveIdAsync<TechnicalPlatform>(_db, request.TechnicalPlatformId, cancellationToken);
       if (Missing(request.TechnicalPlatformId, platformId))
        {
            return OperationResult<AccessGovernancePolicy>.NotFound("No se encontró la Plataforma Técnica indicada.");
       }
        var applicationId = await PublicEntityIdResolver.ResolveIdAsync<BusinessApplication>(_db, request.BusinessApplicationId, cancellationToken);
       if (Missing(request.BusinessApplicationId, applicationId))
        {
            return OperationResult<AccessGovernancePolicy>.NotFound("No se encontró la Aplicación de Negocio indicada.");
       }
        var roleId = await PublicEntityIdResolver.ResolveIdAsync<TechnicalRole>(_db, request.TechnicalRoleId, cancellationToken);
       if (Missing(request.TechnicalRoleId, roleId))
        {
            return OperationResult<AccessGovernancePolicy>.NotFound("No se encontró el Rol Técnico indicado.");
       }
        var permissionId = await PublicEntityIdResolver.ResolveIdAsync<TechnicalPermission>(_db, request.TechnicalPermissionId, cancellationToken);
       if (Missing(request.TechnicalPermissionId, permissionId))
        {
            return OperationResult<AccessGovernancePolicy>.NotFound("No se encontró el Permiso Técnico indicado.");
        }
        var connectorId = await PublicEntityIdResolver.ResolveIdAsync<Connector>(_db, request.ConnectorId, cancellationToken);
        if (Missing(request.ConnectorId, connectorId))
            return OperationResult<AccessGovernancePolicy>.NotFound("No se encontró el Conector indicado.");
        return OperationResult<AccessGovernancePolicy>.Success(new AccessGovernancePolicy
        {
            Code = request.Code, Name = request.Name, RequiredApprovalCount = request.RequiredApprovalCount,
            Flows = request.Flows is { Count: > 0 } ? request.Flows : ApprovalPolicyFlows.FromSharedLevels(request.ApprovalLevels ?? []),
            RequiresEvidence = request.RequiresEvidence, AppliesToGrant = request.AppliesToGrant, AppliesToRevoke = request.AppliesToRevoke,
            MinimumCriticality = request.MinimumCriticality, TechnicalPlatformId = platformId, BusinessApplicationId = applicationId,
            ConnectorId = connectorId, ConnectorType = request.ConnectorType, TechnicalAction = request.TechnicalAction, TechnicalRoleId = roleId, TechnicalPermissionId = permissionId, Status = request.Status
        });
    }

    public async Task<IReadOnlyList<AccessGovernancePolicyResponse>> ToResponsesAsync(
        IReadOnlyCollection<AccessGovernancePolicy> entities,
        CancellationToken cancellationToken = default
    )
    {
        var platforms = await PublicIdsAsync<TechnicalPlatform>(Values(entities, x => x.TechnicalPlatformId), cancellationToken);
        var applications = await PublicIdsAsync<BusinessApplication>(Values(entities, x => x.BusinessApplicationId), cancellationToken);
        var roles = await PublicIdsAsync<TechnicalRole>(Values(entities, x => x.TechnicalRoleId), cancellationToken);
        var permissions = await PublicIdsAsync<TechnicalPermission>(Values(entities, x => x.TechnicalPermissionId), cancellationToken);
        var auditUsers = await AuditActorPublicIdResolver.ResolveAsync(_db, entities, cancellationToken);
        var connectors = await PublicIdsAsync<Connector>(Values(entities, x => x.ConnectorId), cancellationToken);
        return entities.Select(x => new AccessGovernancePolicyResponse(x.PublicId, x.Code, x.Name, x.RequiredApprovalCount, x.RequiresEvidence, x.AppliesToGrant, x.AppliesToRevoke, x.MinimumCriticality, PublicId(x.TechnicalPlatformId, platforms), PublicId(x.BusinessApplicationId, applications), x.ConnectorType, x.TechnicalAction, PublicId(x.TechnicalRoleId, roles), PublicId(x.TechnicalPermissionId, permissions), x.Status, x.CreatedAt, PublicId(x.CreatedBySysUserId, auditUsers), x.UpdatedAt, PublicId(x.UpdatedBySysUserId, auditUsers), x.DeletedAt, PublicId(x.DeletedBySysUserId, auditUsers), x.IsDeleted, x.RowVersion, PublicId(x.ConnectorId, connectors), x.ApprovalLevels.ToList()) { Flows = x.Flows.ToList() }).ToArray();
    }

    public async Task<AccessGovernancePolicyResponse> ToResponseAsync(
        AccessGovernancePolicy entity,
        CancellationToken cancellationToken = default
    )
    {
        return (await ToResponsesAsync(new[] { entity }, cancellationToken))[0];
    }

    public async Task<IReadOnlyList<AccessDeviationResponse>> ToResponsesAsync(
        IReadOnlyCollection<AccessDeviation> entities,
        CancellationToken cancellationToken = default
    )
    {
        var runs = await PublicIdsAsync<AccessReconciliationRun>(Values(entities, x => x.AccessReconciliationRunId), cancellationToken);
        var campaigns = await PublicIdsAsync<CertificationCampaign>(Values(entities, x => x.CertificationCampaignId), cancellationToken);
        var items = await PublicIdsAsync<CertificationItem>(Values(entities, x => x.CertificationItemId), cancellationToken);
        var people = await PublicIdsAsync<Person>(Values(entities, x => x.PersonId), cancellationToken);
        var accounts = await PublicIdsAsync<Account>(Values(entities, x => x.AccountId), cancellationToken);
        var platforms = await PublicIdsAsync<TechnicalPlatform>(Values(entities, x => x.TechnicalPlatformId), cancellationToken);
        var applications = await PublicIdsAsync<BusinessApplication>(Values(entities, x => x.BusinessApplicationId), cancellationToken);
        var applicationConnectorIds = Values(entities, x => x.BusinessApplicationConnectorId).ToArray();
        var applicationConnectors = await _db.BusinessApplicationConnectors.AsNoTracking().IgnoreQueryFilters()
            .Where(x => applicationConnectorIds.Contains(x.Id))
            .Select(x => new { x.Id, x.ConnectorId })
            .ToDictionaryAsync(x => x.Id, x => x.ConnectorId, cancellationToken);
        var connectors = await PublicIdsAsync<Connector>(applicationConnectors.Values.Concat(Values(entities, x => x.ConnectorId)), cancellationToken);
        var roles = await PublicIdsAsync<TechnicalRole>(Values(entities, x => x.TechnicalRoleId), cancellationToken);
        var permissions = await PublicIdsAsync<TechnicalPermission>(Values(entities, x => x.TechnicalPermissionId), cancellationToken);
        var users = await PublicIdsAsync<SysUser>(Values(entities, x => x.AssignedSysUserId), cancellationToken);
        var auditUsers = await AuditActorPublicIdResolver.ResolveAsync(_db, entities, cancellationToken);
        Guid? ConnectorPublicId(
            AccessDeviation deviation
        )
        {
            if (deviation.ConnectorId.HasValue) return PublicId(deviation.ConnectorId, connectors);
            return deviation.BusinessApplicationConnectorId.HasValue
               && applicationConnectors.TryGetValue(deviation.BusinessApplicationConnectorId.Value, out var connectorId)
                ? PublicId(connectorId, connectors)
                : null;
        }
        var personLabels = await _db.Persons.AsNoTracking().IgnoreQueryFilters().Where(x => people.Keys.Contains(x.Id))
            .Select(x => new { x.Id, Label = x.FirstName + " " + x.LastName })
            .ToDictionaryAsync(x => x.Id, x => x.Label, cancellationToken);
        var accountLabels = await _db.Accounts.AsNoTracking().IgnoreQueryFilters().Where(x => accounts.Keys.Contains(x.Id))
            .Select(x => new { x.Id, x.Username })
            .ToDictionaryAsync(x => x.Id, x => x.Username, cancellationToken);
        var applicationLabels = await _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters().Where(x => applications.Keys.Contains(x.Id))
            .Select(x => new { x.Id, x.Name })
            .ToDictionaryAsync(x => x.Id, x => x.Name, cancellationToken);
        var platformLabels = await _db.TechnicalPlatforms.AsNoTracking().IgnoreQueryFilters().Where(x => platforms.Keys.Contains(x.Id))
            .Select(x => new { x.Id, x.Name })
            .ToDictionaryAsync(x => x.Id, x => x.Name, cancellationToken);
        var roleLabels = await _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters().Where(x => roles.Keys.Contains(x.Id))
            .Select(x => new { x.Id, x.Name })
            .ToDictionaryAsync(x => x.Id, x => x.Name, cancellationToken);
        var permissionLabels = await _db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters().Where(x => permissions.Keys.Contains(x.Id))
            .Select(x => new { x.Id, x.Name })
            .ToDictionaryAsync(x => x.Id, x => x.Name, cancellationToken);
        var userLabels = users.Count == 0
            ? new Dictionary<long, string>()
            : await _db.SysUsers.AsNoTracking().IgnoreQueryFilters().Where(x => users.Keys.Contains(x.Id))
                .Select(x => new { x.Id, x.DisplayName, x.Username })
                .ToDictionaryAsync(x => x.Id, x => !string.IsNullOrWhiteSpace(x.DisplayName) ? x.DisplayName : x.Username, cancellationToken);
        var caseIds = Values(entities, x => x.AccessDeviationCaseId).ToArray();
        var cases = await _db.AccessDeviationCases.AsNoTracking().IgnoreQueryFilters().Where(x => caseIds.Contains(x.Id))
            .Select(x => new { x.Id, x.PublicId, x.CaseNumber, x.Category, x.DetectionCount,
                x.FirstDetectedAt, x.LastDetectedAt, x.ResolvedAt }).ToDictionaryAsync(x => x.Id, cancellationToken);
        var governedOperations = await GovernedOperationSummaryQuery.LatestByEntityAsync(_db, nameof(AccessDeviation),
            entities.ToDictionary(item => item.Id, item => item.PublicId), cancellationToken);
        var pendingOperations = await EntityPendingOperationSummaryQuery.VisibleAsync(_db, nameof(AccessDeviation),
            entities.ToDictionary(item => item.Id, item => item.PublicId), governedOperations, cancellationToken);
        return entities.Select(x =>
        {
            var current = x.AccessDeviationCaseId.HasValue ? cases.GetValueOrDefault(x.AccessDeviationCaseId.Value) : null;
            return new AccessDeviationResponse(x.PublicId, x.DeviationNumber, PublicId(x.AccessReconciliationRunId, runs), PublicId(x.CertificationCampaignId, campaigns), PublicId(x.CertificationItemId, items), x.DeviationType, x.Status, x.Severity, PublicId(x.PersonId, people), PublicId(x.AccountId, accounts), PublicId(x.TechnicalPlatformId, platforms), PublicId(x.BusinessApplicationId, applications), PublicId(x.TechnicalRoleId, roles), PublicId(x.TechnicalPermissionId, permissions), PublicId(x.AssignedSysUserId, users), x.DueDate, x.Description, x.RecommendedAction, x.ResolutionNotes, x.CreatedAt, PublicId(x.CreatedBySysUserId, auditUsers), x.UpdatedAt, PublicId(x.UpdatedBySysUserId, auditUsers), x.DeletedAt, PublicId(x.DeletedBySysUserId, auditUsers), x.IsDeleted, x.RowVersion, ConnectorPublicId(x))
            {
                PersonLabel = x.PersonId.HasValue ? personLabels.GetValueOrDefault(x.PersonId.Value) : null,
                AccountLabel = x.AccountId.HasValue ? accountLabels.GetValueOrDefault(x.AccountId.Value) : null,
                ApplicationLabel = x.BusinessApplicationId.HasValue ? applicationLabels.GetValueOrDefault(x.BusinessApplicationId.Value) : null,
                TechnicalPlatformLabel = x.TechnicalPlatformId.HasValue ? platformLabels.GetValueOrDefault(x.TechnicalPlatformId.Value) : null,
                RoleLabel = x.TechnicalRoleId.HasValue ? roleLabels.GetValueOrDefault(x.TechnicalRoleId.Value) : null,
                PermissionLabel = x.TechnicalPermissionId.HasValue ? permissionLabels.GetValueOrDefault(x.TechnicalPermissionId.Value) : null,
                AssignedSysUserLabel = x.AssignedSysUserId.HasValue ? userLabels.GetValueOrDefault(x.AssignedSysUserId.Value) : null,
                GovernedOperations = governedOperations.GetValueOrDefault(x.Id) ?? [],
                PendingOperations = pendingOperations.GetValueOrDefault(x.Id) ?? [],
                CaseId = current?.PublicId, CaseNumber = current?.CaseNumber ?? x.DeviationNumber,
                Category = current?.Category ?? "Other", DetectionCount = current?.DetectionCount ?? 0,
                FirstDetectedAt = current?.FirstDetectedAt, LastDetectedAt = current?.LastDetectedAt, ResolvedAt = current?.ResolvedAt
            };
        }).ToArray();
    }

    public async Task<AccessDeviationResponse> ToResponseAsync(
        AccessDeviation entity,
        CancellationToken cancellationToken = default
    )
    {
        var response = (await ToResponsesAsync(new[] { entity }, cancellationToken))[0];
        if (!entity.AccessDeviationCaseId.HasValue) return response;
        var history = await _db.AccessDeviationCases.AsNoTracking().Where(x => x.Id == entity.AccessDeviationCaseId)
            .Select(x => x.StateHistoryJson).SingleOrDefaultAsync(cancellationToken);
        return response with { StateHistory = JsonSerializer.Deserialize<AccessDeviationStateChange[]>(history ?? "[]") ?? [] };
    }

    public async Task<OperationResult<AccessPolicyException>> ResolveAsync(
        SaveAccessPolicyExceptionRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var justification = (request.Justification ?? string.Empty).Trim();
        if (justification.Length == 0)
        {
            return OperationResult<AccessPolicyException>.Validation("Ingresá la justificación de la excepción de acceso.");
        }
        if (justification.Length > 4000)
        {
            return OperationResult<AccessPolicyException>.Validation("La justificación de la excepción de acceso no puede superar 4000 caracteres.");
        }
        if (request.ExpiresAt <= DateTimeOffset.UtcNow)
        {
            return OperationResult<AccessPolicyException>.Validation("El vencimiento de la excepción de acceso debe ser futuro.");
        }
        var campaignId = await PublicEntityIdResolver.ResolveHistoricalCampaignIdAsync(_db, request.CertificationCampaignId, cancellationToken);
       if (Missing(request.CertificationCampaignId, campaignId))
        {
            return OperationResult<AccessPolicyException>.NotFound("No se encontró la Campaña de Certificación indicada.");
       }
        var itemId = await PublicEntityIdResolver.ResolveIdAsync<CertificationItem>(_db, request.CertificationItemId, cancellationToken);
       if (Missing(request.CertificationItemId, itemId))
        {
            return OperationResult<AccessPolicyException>.NotFound("No se encontró el Ítem de Certificación indicado.");
       }
        var deviationId = await PublicEntityIdResolver.ResolveIdAsync<AccessDeviation>(_db, request.AccessDeviationId, cancellationToken);
       if (Missing(request.AccessDeviationId, deviationId))
        {
            return OperationResult<AccessPolicyException>.NotFound("No se encontró el Desvío de Acceso indicado.");
       }
        return OperationResult<AccessPolicyException>.Success(new AccessPolicyException
        {
            CertificationCampaignId = campaignId, CertificationItemId = itemId, AccessDeviationId = deviationId,
            Justification = justification, ExpiresAt = request.ExpiresAt, ApprovedBySysUserId = null, Status = "PendingApproval"
        });
    }

    public async Task<PagedResult<AccessPolicyExceptionResponse>> ListExceptionsByVisibleStatusAsync(
        PagedRequest request, CancellationToken cancellationToken = default)
    {
        var pageSize = request.PageSize is <= 0 or > 1000 ? 50 : request.PageSize;
        var query = _db.AccessPolicyExceptions.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            query = SqlServerTextSearch.WhereContains(query, request.Search, _db.Database.IsSqlServer(),
                x => x.Justification,
                x => x.Status);
        }
        var total = await query.CountAsync(cancellationToken);
        var page = Math.Clamp(request.Page, 1, Math.Max(1, (int)Math.Ceiling((double)total / pageSize)));
        var now = DateTimeOffset.UtcNow;
        var pending = PendingExceptionTasksQuery();
        var projected = query.Select(x => new
        {
            Entity = x,
            VisibleStatus = pending.Any(task => task.EntityId == x.Id && task.OperationType == ExecutionOperationTypes.Revoke) ? "Revocación pendiente"
                : pending.Any(task => task.EntityId == x.Id && task.OperationType == ExecutionOperationTypes.ExtendValidity) ? "Prórroga pendiente"
                : pending.Any(task => task.EntityId == x.Id && task.OperationType == ExecutionOperationTypes.UpdateAttributes) ? "Modificación pendiente"
                : pending.Any(task => task.EntityId == x.Id && task.OperationType == ExecutionOperationTypes.Grant) ? "Concesión pendiente"
                : x.Status.ToLower() == "revoked" ? "Revocada"
                : x.Status.ToLower() != "revocada" && x.ExpiresAt <= now ? "Vencida"
                : x.Status.ToLower() != "revocada" && x.ExpiresAt > now && x.ApprovedBySysUserId.HasValue
                    && (x.Status.Trim() == "" || x.Status.ToLower() == "active" || x.Status.ToLower() == "activo" || x.Status.ToLower() == "approved") ? "Vigente"
                : x.Status != "" ? x.Status : "No efectiva"
        });
        var ordered = string.Equals(request.SortDir, "desc", StringComparison.OrdinalIgnoreCase)
            ? projected.OrderByDescending(x => x.VisibleStatus).ThenBy(x => x.Entity.Id)
            : projected.OrderBy(x => x.VisibleStatus).ThenBy(x => x.Entity.Id);
        var entities = await ordered.Skip((page - 1) * pageSize).Take(pageSize).Select(x => x.Entity).ToListAsync(cancellationToken);
        return new(await ToExceptionResponsesAsync(entities, now, cancellationToken), total, page, pageSize);
    }

    public Task<IReadOnlyList<AccessPolicyExceptionResponse>> ToResponsesAsync(
        IReadOnlyCollection<AccessPolicyException> entities,
        CancellationToken cancellationToken = default
    )
        => ToExceptionResponsesAsync(entities, DateTimeOffset.UtcNow, cancellationToken);

    private async Task<IReadOnlyList<AccessPolicyExceptionResponse>> ToExceptionResponsesAsync(
        IReadOnlyCollection<AccessPolicyException> entities, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var campaigns = await PublicIdsAsync<CertificationCampaign>(Values(entities, x => x.CertificationCampaignId), cancellationToken);
        var items = await PublicIdsAsync<CertificationItem>(Values(entities, x => x.CertificationItemId), cancellationToken);
        var deviations = await PublicIdsAsync<AccessDeviation>(Values(entities, x => x.AccessDeviationId), cancellationToken);
        var users = await PublicIdsAsync<SysUser>(Values(entities, x => x.ApprovedBySysUserId), cancellationToken);
        var auditUsers = await AuditActorPublicIdResolver.ResolveAsync(_db, entities, cancellationToken);
        var operationsByEntity = await GovernedOperationSummaryQuery.LatestByEntityAsync(
            _db,
            ModelActionExecutionPolicies.AccessPolicyExceptionEntityType,
            entities.ToDictionary(entity => entity.Id, entity => entity.PublicId),
            cancellationToken);
        var pendingOperations = await EntityPendingOperationSummaryQuery.VisibleAsync(_db, nameof(AccessPolicyException),
            entities.ToDictionary(item => item.Id, item => item.PublicId), operationsByEntity, cancellationToken);
        var exceptionIds = entities.Select(x => x.Id).ToArray();
        var lastImpactTaskIds = _db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.EntityId.HasValue && exceptionIds.Contains(x.EntityId.Value)
                && x.JobType == ExecutionQueueTypes.AccessModelReconciliation
                && (x.EntityType == nameof(AccessPolicyException) || x.EntityType.StartsWith("AccessPolicyExceptionExpiration:")))
            .GroupBy(x => new { x.EntityId, Expiration = x.EntityType.StartsWith("AccessPolicyExceptionExpiration:") })
            .Select(group => group.Max(x => x.Id));
        var impactTasks = await _db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters()
            .Where(x => lastImpactTaskIds.Contains(x.Id))
            .Select(x => new { x.EntityId, x.PublicId, x.EntityType }).ToArrayAsync(cancellationToken);
        return entities.Select(x =>
        {
            var revoked = string.Equals(x.Status, "Revoked", StringComparison.OrdinalIgnoreCase)
                          || string.Equals(x.Status, "Revocada", StringComparison.OrdinalIgnoreCase);
            var expired = !revoked && x.ExpiresAt <= now;
            var operations = operationsByEntity.GetValueOrDefault(x.Id) ?? [];
            var pendingTask = operations.FirstOrDefault(operation =>
                operation.BlocksEntityOperations);
            var pending = pendingTask is not null;
            var revocationPending = string.Equals(
                pendingTask?.OperationType,
                ExecutionOperationTypes.Revoke,
                StringComparison.OrdinalIgnoreCase);
            var effectiveStatus = string.IsNullOrWhiteSpace(x.Status)
                                  || string.Equals(x.Status, "Active", StringComparison.OrdinalIgnoreCase)
                                  || string.Equals(x.Status, "Activo", StringComparison.OrdinalIgnoreCase)
                                  || string.Equals(x.Status, "Approved", StringComparison.OrdinalIgnoreCase);
            var effective = !x.IsDeleted && !expired && !revoked && effectiveStatus && x.ApprovedBySysUserId.HasValue;
            var canRevoke = !x.IsDeleted && !expired && !revoked && !pending && effective;
            var blockReason = pending
                ? "La excepción tiene una operación pendiente de aplicación."
                : revoked
                    ? "La excepción ya fue revocada."
                    : expired
                        ? "La excepción ya venció automáticamente."
                        : x.IsDeleted
                            ? "La excepción no está disponible."
                            : string.Empty;
            return new AccessPolicyExceptionResponse(
                x.PublicId,
                PublicId(x.CertificationCampaignId, campaigns),
                PublicId(x.CertificationItemId, items),
                PublicId(x.AccessDeviationId, deviations),
                x.Justification,
                x.ExpiresAt,
                PublicId(x.ApprovedBySysUserId, users),
                x.Status,
                x.CreatedAt,
                PublicId(x.CreatedBySysUserId, auditUsers),
                x.UpdatedAt,
                PublicId(x.UpdatedBySysUserId, auditUsers),
                x.DeletedAt,
                PublicId(x.DeletedBySysUserId, auditUsers),
                x.IsDeleted,
                x.RowVersion,
                expired,
                effective,
                revocationPending,
                revocationPending ? pendingTask!.TaskId : null,
                pending,
                pendingTask?.TaskId,
                pendingTask?.OperationType,
                canRevoke,
                blockReason,
                impactTasks.Where(task => task.EntityId == x.Id && task.EntityType == nameof(AccessPolicyException))
                    .Select(task => (Guid?)task.PublicId).SingleOrDefault(),
                impactTasks.Where(task => task.EntityId == x.Id && task.EntityType.StartsWith("AccessPolicyExceptionExpiration:"))
                    .Select(task => (Guid?)task.PublicId).SingleOrDefault())
            {
                GovernedOperations = operations,
                PendingOperations = pendingOperations.GetValueOrDefault(x.Id) ?? []
            };
        }).ToArray();
    }

    public async Task<AccessPolicyExceptionResponse> ToResponseAsync(
        AccessPolicyException entity,
        CancellationToken cancellationToken = default
    )
    {
        return (await ToResponsesAsync(new[] { entity }, cancellationToken))[0];
    }

    public async Task<OperationResult<SoDViolation>> ResolveAsync(
        SaveSoDViolationRequest request,
        CancellationToken cancellationToken = default
    )
   {
        var ruleId = await PublicEntityIdResolver.ResolveIdAsync<SoDRule>(_db, request.SoDRuleId, cancellationToken);
       if (!ruleId.HasValue)
        {
            return OperationResult<SoDViolation>.NotFound("No se encontró la Regla SoD indicada.");
       }
        var personId = await PublicEntityIdResolver.ResolveIdAsync<Person>(_db, request.PersonId, cancellationToken);
       if (Missing(request.PersonId, personId))
        {
            return OperationResult<SoDViolation>.NotFound("No se encontró la Identidad indicada.");
       }
        var accountId = await PublicEntityIdResolver.ResolveIdAsync<Account>(_db, request.AccountId, cancellationToken);
       if (Missing(request.AccountId, accountId))
        {
            return OperationResult<SoDViolation>.NotFound("No se encontró la Cuenta indicada.");
       }
        var platformId = await PublicEntityIdResolver.ResolveIdAsync<TechnicalPlatform>(_db, request.TechnicalPlatformId, cancellationToken);
       if (Missing(request.TechnicalPlatformId, platformId))
        {
            return OperationResult<SoDViolation>.NotFound("No se encontró la Plataforma Técnica indicada.");
       }
        var applicationId = await PublicEntityIdResolver.ResolveIdAsync<BusinessApplication>(_db, request.BusinessApplicationId, cancellationToken);
       if (Missing(request.BusinessApplicationId, applicationId))
        {
            return OperationResult<SoDViolation>.NotFound("No se encontró la Aplicación de Negocio indicada.");
       }
        var deviationId = await PublicEntityIdResolver.ResolveIdAsync<AccessDeviation>(_db, request.AccessDeviationId, cancellationToken);
       if (Missing(request.AccessDeviationId, deviationId))
        {
            return OperationResult<SoDViolation>.NotFound("No se encontró el Desvío de Acceso indicado.");
        }
        return OperationResult<SoDViolation>.Success(new SoDViolation
        {
            SoDRuleId = ruleId.Value, PersonId = personId, AccountId = accountId, TechnicalPlatformId = platformId,
            BusinessApplicationId = applicationId, Status = request.Status, Severity = request.Severity, Details = request.Details,
            AccessDeviationId = deviationId, DetectedAt = request.DetectedAt
        });
    }

    public async Task<IReadOnlyList<SoDViolationResponse>> ToResponsesAsync(
        IReadOnlyCollection<SoDViolation> entities,
        CancellationToken cancellationToken = default
    )
    {
        var rules = await PublicIdsAsync<SoDRule>(entities.Select(x => x.SoDRuleId), cancellationToken);
        var people = await PublicIdsAsync<Person>(Values(entities, x => x.PersonId), cancellationToken);
        var accounts = await PublicIdsAsync<Account>(Values(entities, x => x.AccountId), cancellationToken);
        var platforms = await PublicIdsAsync<TechnicalPlatform>(Values(entities, x => x.TechnicalPlatformId), cancellationToken);
        var applications = await PublicIdsAsync<BusinessApplication>(Values(entities, x => x.BusinessApplicationId), cancellationToken);
        var deviations = await PublicIdsAsync<AccessDeviation>(Values(entities, x => x.AccessDeviationId), cancellationToken);
        var auditUsers = await AuditActorPublicIdResolver.ResolveAsync(_db, entities, cancellationToken);
        return entities.Select(x => new SoDViolationResponse(x.PublicId, rules[x.SoDRuleId], PublicId(x.PersonId, people), PublicId(x.AccountId, accounts), PublicId(x.TechnicalPlatformId, platforms), PublicId(x.BusinessApplicationId, applications), x.Status, x.Severity, x.Details, PublicId(x.AccessDeviationId, deviations), x.DetectedAt, x.CreatedAt, PublicId(x.CreatedBySysUserId, auditUsers), x.UpdatedAt, PublicId(x.UpdatedBySysUserId, auditUsers), x.DeletedAt, PublicId(x.DeletedBySysUserId, auditUsers), x.IsDeleted, x.RowVersion)).ToArray();
    }

    public async Task<SoDViolationResponse> ToResponseAsync(
        SoDViolation entity,
        CancellationToken cancellationToken = default
    )
    {
        return (await ToResponsesAsync(new[] { entity }, cancellationToken))[0];
    }

    public async Task<AccessImpactResultResponse> ToResponseAsync(
        AccessImpactResultDto result,
        CancellationToken cancellationToken = default
    )
    {
        var roles = await PublicIdsAsync<TechnicalRole>(Values(result.Operations, x => x.InternalTechnicalRoleId), cancellationToken);
        var accounts = await PublicIdsAsync<Account>(Values(result.Operations, x => x.InternalAccountId), cancellationToken);
        var connectors = await PublicIdsAsync<Connector>(Values(result.Operations, x => x.InternalConnectorId), cancellationToken);
        var tasks = await PublicIdsAsync<AccessRemediationTask>(Values(result.Operations, x => x.InternalAccessRemediationTaskId), cancellationToken);
        return new AccessImpactResultResponse(
            result.Success,
            result.Message,
            result.Operations.Select(x => new AccessImpactOperationResponse(
                x.Operation, PublicId(x.InternalTechnicalRoleId, roles), x.RoleCode, x.RoleName,
                PublicId(x.InternalAccountId, accounts), x.Username, PublicId(x.InternalConnectorId, connectors), x.ConnectorCode,
                x.PlatformType, x.Planned, x.Executed, x.Verified, x.DryRun, x.Status, x.Message, x.RenderedCommand,
                PublicId(x.InternalAccessRemediationTaskId, tasks), x.EvidenceReference)).ToArray(),
            PublicDetails(result.Details),
            result.Reconciliation,
            result.ModelChangeTask);
    }

    public async Task<IReadOnlyList<AccountTechnicalPermissionAssignmentResponse>> ToResponsesAsync(
        IReadOnlyCollection<AccountTechnicalPermissionAssignment> entities,
        CancellationToken cancellationToken = default
    )
    {
        var accounts = await PublicIdsAsync<Account>(entities.Select(x => x.AccountId), cancellationToken);
        var permissions = await PublicIdsAsync<TechnicalPermission>(entities.Select(x => x.TechnicalPermissionId), cancellationToken);
        var auditUsers = await AuditActorPublicIdResolver.ResolveAsync(_db, entities, cancellationToken);
        return entities.Select(x => new AccountTechnicalPermissionAssignmentResponse(
            x.PublicId, accounts[x.AccountId], permissions[x.TechnicalPermissionId], x.SourceSummary,
            x.GrantedAt, x.DesiredState, x.ObservedState, x.LastObservedAt, x.LastVerifiedAt, x.EvidenceReference, x.Status,
            x.CreatedAt, PublicId(x.CreatedBySysUserId, auditUsers), x.UpdatedAt, PublicId(x.UpdatedBySysUserId, auditUsers), x.DeletedAt, PublicId(x.DeletedBySysUserId, auditUsers), x.IsDeleted, x.RowVersion)).ToArray();
    }

    public async Task<AccountTechnicalPermissionAssignmentResponse> ToResponseAsync(
        AccountTechnicalPermissionAssignment entity,
        CancellationToken cancellationToken = default
    )
    {
        return (await ToResponsesAsync(new[] { entity }, cancellationToken))[0];
    }

    public async Task<IReadOnlyList<AccountTechnicalRoleAssignmentResponse>> ToResponsesAsync(
        IReadOnlyCollection<AccountTechnicalRoleAssignment> entities,
        CancellationToken cancellationToken = default
    )
    {
        var accounts = await PublicIdsAsync<Account>(entities.Select(x => x.AccountId), cancellationToken);
        var roles = await PublicIdsAsync<TechnicalRole>(entities.Select(x => x.TechnicalRoleId), cancellationToken);
        var auditUsers = await AuditActorPublicIdResolver.ResolveAsync(_db, entities, cancellationToken);
        return entities.Select(x => new AccountTechnicalRoleAssignmentResponse(
            x.PublicId, accounts[x.AccountId], roles[x.TechnicalRoleId], x.SourceSummary,
            x.AssignedAt, x.DesiredState, x.ObservedState, x.LastObservedAt, x.LastVerifiedAt, x.EvidenceReference, x.Status,
            x.CreatedAt, PublicId(x.CreatedBySysUserId, auditUsers), x.UpdatedAt, PublicId(x.UpdatedBySysUserId, auditUsers), x.DeletedAt, PublicId(x.DeletedBySysUserId, auditUsers), x.IsDeleted, x.RowVersion)).ToArray();
    }

    public async Task<AccountTechnicalRoleAssignmentResponse> ToResponseAsync(
        AccountTechnicalRoleAssignment entity,
        CancellationToken cancellationToken = default
    )
    {
        return (await ToResponsesAsync(new[] { entity }, cancellationToken))[0];
    }

    private async Task<Dictionary<long, Guid>> PublicIdsAsync<TEntity>(
        IEnumerable<long> ids,
        CancellationToken cancellationToken
    )
        where TEntity : PublicEntity
    {
        var values = ids.Distinct().ToArray();
        if (values.Length == 0)
        {
            return new Dictionary<long, Guid>();
        }
        return await _db.Set<TEntity>().AsNoTracking().IgnoreQueryFilters().Where(x => values.Contains(x.Id))
            .Select(x => new { x.Id, x.PublicId }).ToDictionaryAsync(x => x.Id, x => x.PublicId, cancellationToken);
    }

    private static Guid? PublicId(
        long? internalId,
        IReadOnlyDictionary<long, Guid> publicIds
    )
    {
        return internalId.HasValue && publicIds.TryGetValue(internalId.Value, out var publicId) ? publicId : null;
    }

    private static bool Missing(
        Guid? publicId,
        long? internalId
    )
    {
        return publicId.HasValue && publicId.Value != Guid.Empty && !internalId.HasValue;
    }

    private IQueryable<ExecutionQueueItem> PendingExceptionTasksQuery()
        => _db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                && x.JobType == ExecutionQueueTypes.OperationalCatalogLifecycle
                && x.EntityType == ModelActionExecutionPolicies.AccessPolicyExceptionEntityType
                && x.EntityId.HasValue
                && (x.OperationType == ExecutionOperationTypes.Grant
                    || x.OperationType == ExecutionOperationTypes.UpdateAttributes
                    || x.OperationType == ExecutionOperationTypes.ExtendValidity
                    || x.OperationType == ExecutionOperationTypes.Revoke)
                && (x.Status == ExecutionQueueStatuses.Paused || x.Status == ExecutionQueueStatuses.Scheduled
                    || x.Status == ExecutionQueueStatuses.Queued || x.Status == ExecutionQueueStatuses.Retry
                    || x.Status == ExecutionQueueStatuses.Running));

    private static IEnumerable<long> Values<T>(
        IEnumerable<T> values,
        Func<T, long?> selector
    )
    {
        return values.Select(selector).Where(x => x.HasValue).Select(x => x!.Value);
    }

    private static IReadOnlyDictionary<string, object?> PublicDetails(
        IReadOnlyDictionary<string, object?> details
    )
    {
        return details
            .Where(x => !IsIdentifierKey(x.Key))
            .ToDictionary(x => x.Key, x => PublicDetailValue(x.Value), StringComparer.Ordinal);
    }

    private static object? PublicDetailValue(
        object? value
    )
    {
        if (value is null || value is string || value is bool || value is Guid || value is DateTime || value is DateTimeOffset)
        {
            return value;
        }
        return PublicDetailElement(JsonSerializer.SerializeToElement(value));
    }

    private static object? PublicDetailElement(
        JsonElement element
    )
    {
        return element.ValueKind switch
        {
            JsonValueKind.Object => element.EnumerateObject()
                .Where(x => !IsIdentifierKey(x.Name))
                .ToDictionary(x => x.Name, x => PublicDetailElement(x.Value), StringComparer.Ordinal),
            JsonValueKind.Array => element.EnumerateArray().Select(PublicDetailElement).ToArray(),
            JsonValueKind.String => element.GetString(),
            JsonValueKind.Number when element.TryGetInt64(out var integer) => integer,
            JsonValueKind.Number => element.GetDouble(),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => null
        };
    }

    private static bool IsIdentifierKey(
        string key
    )
    {
        return key.Equals("Id", StringComparison.OrdinalIgnoreCase)
            || key.EndsWith("Id", StringComparison.OrdinalIgnoreCase)
            || key.EndsWith("Ids", StringComparison.OrdinalIgnoreCase)
            || key.Contains("InternalId", StringComparison.OrdinalIgnoreCase);
    }
}
