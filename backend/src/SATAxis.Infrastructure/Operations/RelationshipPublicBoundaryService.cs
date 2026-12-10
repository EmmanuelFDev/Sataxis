using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed class RelationshipPublicBoundaryService : IRelationshipPublicBoundaryService
{
    private readonly SataxisDbContext _db;

    public RelationshipPublicBoundaryService(
        SataxisDbContext db
    )
    {
        _db = db;
    }

    public async Task<IReadOnlyList<OrganizationUnitPositionResponse>> ToResponsesAsync(
        IReadOnlyCollection<OrganizationUnitPosition> entities,
        CancellationToken cancellationToken = default
    )
    {
        var units = await PublicIdsAsync<OrganizationUnit>(entities.Select(x => x.OrganizationUnitId), cancellationToken);
        var positions = await PublicIdsAsync<Position>(entities.Select(x => x.PositionId), cancellationToken);
        var references = await LoadBoundaryReferencesAsync(
            entities,
            ModelActionExecutionPolicies.OrganizationUnitPositionEntityType,
            cancellationToken
        );
        var governedOperations = await GovernedOperationSummaryQuery.LatestByEntityAsync(
            _db,
            ModelActionExecutionPolicies.OrganizationUnitPositionEntityType,
            entities.ToDictionary(entity => entity.Id, entity => entity.PublicId),
            cancellationToken);
        return entities.Select(x => new OrganizationUnitPositionResponse(
            x.PublicId,
            units[x.OrganizationUnitId],
            positions[x.PositionId],
            x.CreatedAt,
            references.AuditUserPublicId(x.CreatedBySysUserId),
            x.UpdatedAt,
            references.AuditUserPublicId(x.UpdatedBySysUserId),
            x.DeletedAt,
            references.AuditUserPublicId(x.DeletedBySysUserId),
            x.IsDeleted,
            references.HasPendingDeletion(x.Id),
            references.PendingDeletionTaskId(x.Id),
            governedOperations.GetValueOrDefault(x.Id)
                ?? Array.Empty<GovernedOperationSummaryDto>(),
            x.RowVersion
        )).ToArray();
    }

    public async Task<OrganizationUnitPositionResponse> ToResponseAsync(
        OrganizationUnitPosition entity,
        CancellationToken cancellationToken = default
    )
    {
        return (await ToResponsesAsync(
            new[]
            {
                entity
            },
            cancellationToken
        ))[0];
    }

    public async Task<IReadOnlyList<PositionResponse>> ToResponsesAsync(
        IReadOnlyCollection<Position> entities,
        CancellationToken cancellationToken = default
    )
    {
        var references = await LoadBoundaryReferencesAsync(
            entities,
            ModelActionExecutionPolicies.PositionEntityType,
            cancellationToken
        );
        var governedOperations = await GovernedOperationSummaryQuery.LatestByEntityAsync(
            _db,
            ModelActionExecutionPolicies.PositionEntityType,
            entities.ToDictionary(entity => entity.Id, entity => entity.PublicId),
            cancellationToken);
        var pendingOperations = await EntityPendingOperationSummaryQuery.VisibleAsync(
            _db, nameof(Position), entities.ToDictionary(entity => entity.Id, entity => entity.PublicId), governedOperations, cancellationToken);
        var responsibles = await _db.Persons.AsNoTracking().IgnoreQueryFilters()
            .Where(person => entities.Select(x => x.ResponsiblePersonId).Contains(person.Id))
            .ToDictionaryAsync(person => person.Id, cancellationToken);
        return entities.Select(x => new PositionResponse(
            x.PublicId,
            x.Code,
            x.Name,
            x.Description,
            x.Criticality,
            x.Status,
            x.CreatedAt,
            references.AuditUserPublicId(x.CreatedBySysUserId),
            x.UpdatedAt,
            references.AuditUserPublicId(x.UpdatedBySysUserId),
            x.DeletedAt,
            references.AuditUserPublicId(x.DeletedBySysUserId),
            x.IsDeleted,
            references.HasPendingDeletion(x.Id),
            references.PendingDeletionTaskId(x.Id),
            references.HasPendingChange(x.Id),
            references.PendingChangeTaskId(x.Id),
            governedOperations.GetValueOrDefault(x.Id)
                ?? Array.Empty<GovernedOperationSummaryDto>(),
            x.RowVersion
        )
        {
            ResponsiblePersonId = x.ResponsiblePersonId is long personId ? responsibles.GetValueOrDefault(personId)?.PublicId : null,
            ResponsiblePersonName = x.ResponsiblePersonId is long ownerId ? responsibles.GetValueOrDefault(ownerId)?.FullName : null,
            PendingOperations = pendingOperations.GetValueOrDefault(x.Id) ?? []
        }).ToArray();
    }

    public async Task<PositionResponse> ToResponseAsync(
        Position entity,
        CancellationToken cancellationToken = default
    )
    {
        return (await ToResponsesAsync(
            new[]
            {
                entity
            },
            cancellationToken
        ))[0];
    }

    public async Task<OperationResult<CostCenter>> ResolveAsync(
        SaveCostCenterRequest request,
        CancellationToken cancellationToken = default
    )
   {
        var companyId = await PublicEntityIdResolver.ResolveIdAsync<Company>(_db, request.CompanyId, cancellationToken);
        if (Missing(request.CompanyId, companyId))
        {
            return OperationResult<CostCenter>.NotFound("No se encontró la Empresa indicada.");
        }
        return OperationResult<CostCenter>.Success(new CostCenter
        {
            Code = request.Code,
            Name = request.Name,
            CompanyId = companyId,
            Status = request.Status
        });
    }

    public async Task<IReadOnlyList<CostCenterResponse>> ToResponsesAsync(
        IReadOnlyCollection<CostCenter> entities,
        CancellationToken cancellationToken = default
    )
    {
        var companies = await PublicIdsAsync<Company>(NonNullIds(entities, x => x.CompanyId), cancellationToken);
        var references = await LoadBoundaryReferencesAsync(
            entities,
            ModelActionExecutionPolicies.CostCenterEntityType,
            cancellationToken
        );
        var governedOperations = await GovernedOperationSummaryQuery.LatestByEntityAsync(
            _db,
            ModelActionExecutionPolicies.CostCenterEntityType,
            entities.ToDictionary(entity => entity.Id, entity => entity.PublicId),
            cancellationToken);
        var pendingOperations = await EntityPendingOperationSummaryQuery.VisibleAsync(
            _db, nameof(CostCenter), entities.ToDictionary(entity => entity.Id, entity => entity.PublicId), governedOperations, cancellationToken);
        return entities.Select(x => new CostCenterResponse(
            x.PublicId,
            x.Code,
            x.Name,
            PublicId(x.CompanyId, companies),
            x.Status,
            x.CreatedAt,
            references.AuditUserPublicId(x.CreatedBySysUserId),
            x.UpdatedAt,
            references.AuditUserPublicId(x.UpdatedBySysUserId),
            x.DeletedAt,
            references.AuditUserPublicId(x.DeletedBySysUserId),
            x.IsDeleted,
            references.HasPendingDeletion(x.Id),
            references.PendingDeletionTaskId(x.Id),
            governedOperations.GetValueOrDefault(x.Id)
                ?? Array.Empty<GovernedOperationSummaryDto>(),
            x.RowVersion
        ) { PendingOperations = pendingOperations.GetValueOrDefault(x.Id) ?? [], CreationPending = x.CreationPending }).ToArray();
    }

    public async Task<CostCenterResponse> ToResponseAsync(
        CostCenter entity,
        CancellationToken cancellationToken = default
    )
    {
        return (await ToResponsesAsync(
            new[]
            {
                entity
            },
            cancellationToken
        ))[0];
    }

    public Task<OperationResult<TechnicalAccessResource>> ResolveAsync(
        SaveTechnicalAccessResourceRequest request,
        CancellationToken cancellationToken = default
    )
    {
        return ResolveTechnicalAccessResourceAsync(request, null, cancellationToken);
    }

    public async Task<OperationResult<TechnicalAccessResource>> ResolveTechnicalAccessResourceAsync(
        SaveTechnicalAccessResourceRequest request,
        Guid? currentId,
        CancellationToken cancellationToken = default
    )
    {
        var connection = await _db.TechnicalConnections.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.PublicId == request.TechnicalConnectionId && !x.IsDeleted)
            .Select(x => new { x.Id, x.TechnicalPlatformId, x.Status })
            .SingleOrDefaultAsync(cancellationToken);
        if (connection is null)
        {
            return OperationResult<TechnicalAccessResource>.NotFound("No se encontró la Conexión Técnica indicada.");
        }
        if (connection.Status != "Active")
        {
            return OperationResult<TechnicalAccessResource>.Validation("La Conexión Técnica debe estar activa.");
        }
        var platformId = connection.TechnicalPlatformId;
        var platformIsActive = await _db.TechnicalPlatforms.AsNoTracking()
            .AnyAsync(x => x.Id == platformId && x.Status == "Active", cancellationToken);
        if (!platformIsActive)
        {
            return OperationResult<TechnicalAccessResource>.Validation("La Plataforma Técnica debe estar activa.");
        }
        var applicationId = await PublicEntityIdResolver.ResolveIdAsync<BusinessApplication>(_db, request.BusinessApplicationId, cancellationToken);
        if (Missing(request.BusinessApplicationId, applicationId))
        {
            return OperationResult<TechnicalAccessResource>.NotFound("No se encontró la Aplicación de Negocio indicada.");
        }
        var parentId = await PublicEntityIdResolver.ResolveIdAsync<TechnicalAccessResource>(_db, request.ParentTechnicalAccessResourceId, cancellationToken);
        if (Missing(request.ParentTechnicalAccessResourceId, parentId))
        {
            return OperationResult<TechnicalAccessResource>.NotFound("No se encontró el Recurso Técnico de Acceso superior indicado.");
        }
        if (applicationId.HasValue)
        {
            var applicationBelongsToPlatform = await ApplicationPlatformScopeQuery.From(_db.BusinessApplicationConnectors.AsNoTracking().IgnoreQueryFilters())
                .AsNoTracking()
                .AnyAsync(x => x.BusinessApplicationId == applicationId.Value
                               && x.TechnicalPlatformId == platformId,
                    cancellationToken);
            if (!applicationBelongsToPlatform)
            {
                return OperationResult<TechnicalAccessResource>.Validation("La Aplicación no pertenece a la Plataforma Técnica indicada.");
            }
        }

        long? currentInternalId = null;
        if (currentId.HasValue)
        {
            currentInternalId = await _db.TechnicalAccessResources.AsNoTracking()
                .Where(x => x.PublicId == currentId.Value)
                .Select(x => (long?)x.Id)
                .SingleOrDefaultAsync(cancellationToken);
            if (!currentInternalId.HasValue)
            {
                return OperationResult<TechnicalAccessResource>.NotFound("No se encontró el Recurso Técnico que se desea modificar.");
            }
        }

        if (parentId.HasValue)
        {
            if (parentId == currentInternalId)
            {
                return OperationResult<TechnicalAccessResource>.Validation("Un Recurso Técnico no puede ser su propio recurso superior.");
            }
            var parent = await _db.TechnicalAccessResources.AsNoTracking()
                .SingleAsync(x => x.Id == parentId.Value, cancellationToken);
            if (parent.TechnicalConnectionId != connection.Id)
            {
                return OperationResult<TechnicalAccessResource>.Validation("El recurso superior debe pertenecer a la misma Conexión Técnica.");
            }
            if (parent.BusinessApplicationId.HasValue
                && parent.BusinessApplicationId != applicationId)
            {
                return OperationResult<TechnicalAccessResource>.Validation("El recurso superior pertenece a otra Aplicación.");
            }
            if (currentInternalId.HasValue
                && await ParentChainContainsAsync(parent.Id, currentInternalId.Value, cancellationToken))
            {
                return OperationResult<TechnicalAccessResource>.Validation("La relación con el recurso superior produciría un ciclo jerárquico.");
            }
        }
        return OperationResult<TechnicalAccessResource>.Success(new TechnicalAccessResource
        {
            TechnicalConnectionId = connection.Id,
            BusinessApplicationId = applicationId,
            ParentTechnicalAccessResourceId = parentId,
            Code = request.Code,
            ResourceType = request.ResourceType,
            ExternalReference = request.ExternalReference,
            ExternalReferenceType = request.ExternalReferenceType,
            ExternalScope = request.ExternalScope,
            ResourcePath = request.ResourcePath
        });
    }

    private async Task<bool> ParentChainContainsAsync(
        long parentId,
        long targetId,
        CancellationToken cancellationToken
    )
    {
        var visited = new HashSet<long>();
        long? cursor = parentId;
        while (cursor.HasValue)
        {
            if (!visited.Add(cursor.Value) || cursor.Value == targetId)
            {
                return true;
            }
            cursor = await _db.TechnicalAccessResources.AsNoTracking()
                .Where(x => x.Id == cursor.Value)
                .Select(x => x.ParentTechnicalAccessResourceId)
                .SingleOrDefaultAsync(cancellationToken);
        }
        return false;
    }

    public async Task<IReadOnlyList<TechnicalAccessResourceResponse>> ToResponsesAsync(
        IReadOnlyCollection<TechnicalAccessResource> entities,
        CancellationToken cancellationToken = default
    )
    {
        var connectionIds = entities.Select(x => x.TechnicalConnectionId).Distinct().ToArray();
        var connections = await _db.TechnicalConnections.AsNoTracking().IgnoreQueryFilters()
            .Where(x => connectionIds.Contains(x.Id))
            .Select(x => new { x.Id, x.PublicId, x.TechnicalPlatformId })
            .ToDictionaryAsync(x => x.Id, cancellationToken);
        var platforms = await PublicIdsAsync<TechnicalPlatform>(connections.Values.Select(x => x.TechnicalPlatformId), cancellationToken);
        var applications = await PublicIdsAsync<BusinessApplication>(NonNullIds(entities, x => x.BusinessApplicationId), cancellationToken);
        var parents = await PublicIdsAsync<TechnicalAccessResource>(NonNullIds(entities, x => x.ParentTechnicalAccessResourceId), cancellationToken);
        var references = await LoadBoundaryReferencesAsync(
            entities,
            null,
            cancellationToken
        );
        return entities.Select(x => new TechnicalAccessResourceResponse(
            x.PublicId,
            x.Code,
            connections[x.TechnicalConnectionId].PublicId,
            platforms[connections[x.TechnicalConnectionId].TechnicalPlatformId],
            PublicId(x.BusinessApplicationId, applications),
            PublicId(x.ParentTechnicalAccessResourceId, parents),
            x.ResourceType,
            x.ExternalReference,
            x.ExternalReferenceType,
            x.ExternalScope,
            x.ResourcePath,
            x.ResolvedExternalReference,
            x.ResolvedExternalReferenceType,
            x.ResolvedResourcePath,
            x.CreatedAt,
            references.AuditUserPublicId(x.CreatedBySysUserId),
            x.UpdatedAt,
            references.AuditUserPublicId(x.UpdatedBySysUserId),
            x.DeletedAt,
            references.AuditUserPublicId(x.DeletedBySysUserId),
            x.IsDeleted,
            x.RowVersion
        )).ToArray();
    }

    public async Task<TechnicalAccessResourceResponse> ToResponseAsync(
        TechnicalAccessResource entity,
        CancellationToken cancellationToken = default
    )
    {
        return (await ToResponsesAsync(
            new[]
            {
                entity
            },
            cancellationToken
        ))[0];
    }

    public async Task<IReadOnlyList<PersonAdditionalLaborRoleAssignmentResponse>> ToResponsesAsync(
        IReadOnlyCollection<PersonAdditionalLaborRoleAssignment> entities,
        CancellationToken cancellationToken = default
    )
    {
        var people = await PublicIdsAsync<Person>(entities.Select(x => x.PersonId), cancellationToken);
        var laborRoles = await PublicIdsAsync<LaborRole>(entities.Select(x => x.LaborRoleId), cancellationToken);
        var assignments = await PublicIdsAsync<PersonOrganizationalAssignment>(NonNullIds(entities, x => x.PersonOrganizationalAssignmentId), cancellationToken);
        var versions = await PublicIdsAsync<SecurityMatrixVersion>(NonNullIds(entities, x => x.SourceMatrixVersionId), cancellationToken);
        var references = await LoadBoundaryReferencesAsync(
            entities,
            ModelActionExecutionPolicies.PersonAdditionalLaborRoleAssignmentEntityType,
            cancellationToken
        );
        var governedOperations = await GovernedOperationSummaryQuery.LatestByEntityAsync(
            _db,
            ModelActionExecutionPolicies.PersonAdditionalLaborRoleAssignmentEntityType,
            entities.ToDictionary(entity => entity.Id, entity => entity.PublicId),
            cancellationToken);
        return entities.Select(x => new PersonAdditionalLaborRoleAssignmentResponse(
            x.PublicId,
            people[x.PersonId],
            laborRoles[x.LaborRoleId],
            PublicId(x.PersonOrganizationalAssignmentId, assignments),
            x.ValidFrom,
            x.ValidTo,
            x.AssignmentSource,
            PublicId(x.SourceMatrixVersionId, versions),
            x.AssignmentReason,
            x.Status,
            x.Notes,
            x.CreatedAt,
            references.AuditUserPublicId(x.CreatedBySysUserId),
            x.UpdatedAt,
            references.AuditUserPublicId(x.UpdatedBySysUserId),
            x.DeletedAt,
            references.AuditUserPublicId(x.DeletedBySysUserId),
            x.IsDeleted,
            references.HasPendingDeletion(x.Id),
            references.PendingDeletionTaskId(x.Id),
            governedOperations.GetValueOrDefault(x.Id)
                ?? Array.Empty<GovernedOperationSummaryDto>(),
            x.RowVersion
        )).ToArray();
    }

    public async Task<PersonAdditionalLaborRoleAssignmentResponse> ToResponseAsync(
        PersonAdditionalLaborRoleAssignment entity,
        CancellationToken cancellationToken = default
    )
    {
        return (await ToResponsesAsync(
            new[]
            {
                entity
            },
            cancellationToken
        ))[0];
    }

    public async Task<OperationResult<PositionLaborRole>> ResolveAsync(
        SavePositionLaborRoleRequest request,
        CancellationToken cancellationToken = default
    )
   {
        var positionId = await PublicEntityIdResolver.ResolveIdAsync<Position>(_db, request.PositionId, cancellationToken);
       if (!positionId.HasValue)
        {
            return OperationResult<PositionLaborRole>.NotFound("No se encontró la Posición indicada.");
       }
        var laborRoleId = await PublicEntityIdResolver.ResolveIdAsync<LaborRole>(_db, request.LaborRoleId, cancellationToken);
       return laborRoleId.HasValue
            ? OperationResult<PositionLaborRole>.Success(new PositionLaborRole
            {
                PositionId = positionId.Value,
                LaborRoleId = laborRoleId.Value,
                Status = request.Status
            })
            : OperationResult<PositionLaborRole>.NotFound("No se encontró el Rol Laboral indicado.");
    }

    public async Task<IReadOnlyList<PositionLaborRoleResponse>> ToResponsesAsync(
        IReadOnlyCollection<PositionLaborRole> entities,
        CancellationToken cancellationToken = default
    )
    {
        var positions = await PublicIdsAsync<Position>(entities.Select(x => x.PositionId), cancellationToken);
        var laborRoles = await PublicIdsAsync<LaborRole>(entities.Select(x => x.LaborRoleId), cancellationToken);
        var references = await LoadBoundaryReferencesAsync(
            entities,
            ModelActionExecutionPolicies.PositionLaborRoleEntityType,
            cancellationToken
        );
        return entities.Select(x => new PositionLaborRoleResponse(
            x.PublicId,
            positions[x.PositionId],
            laborRoles[x.LaborRoleId],
            x.Status,
            x.CreatedAt,
            references.AuditUserPublicId(x.CreatedBySysUserId),
            x.UpdatedAt,
            references.AuditUserPublicId(x.UpdatedBySysUserId),
            x.DeletedAt,
            references.AuditUserPublicId(x.DeletedBySysUserId),
            x.IsDeleted,
            references.HasPendingDeletion(x.Id),
            references.PendingDeletionTaskId(x.Id),
            references.HasPendingChange(x.Id),
            references.PendingChangeTaskId(x.Id),
            x.RowVersion
        )).ToArray();
    }

    public async Task<PositionLaborRoleResponse> ToResponseAsync(
        PositionLaborRole entity,
        CancellationToken cancellationToken = default
    )
    {
        return (await ToResponsesAsync(
            new[]
            {
                entity
            },
            cancellationToken
        ))[0];
    }

    public async Task<IReadOnlyList<LaborRoleResponse>> ToResponsesAsync(
        IReadOnlyCollection<LaborRole> entities,
        CancellationToken cancellationToken = default
    )
    {
        var references = await LoadBoundaryReferencesAsync(
            entities,
            ModelActionExecutionPolicies.LaborRoleEntityType,
            cancellationToken
        );
        var governedOperations = await GovernedOperationSummaryQuery.LatestByEntityAsync(
            _db,
            ModelActionExecutionPolicies.LaborRoleEntityType,
            entities.ToDictionary(entity => entity.Id, entity => entity.PublicId),
            cancellationToken);
        var pendingOperations = await EntityPendingOperationSummaryQuery.VisibleAsync(
            _db, nameof(LaborRole), entities.ToDictionary(entity => entity.Id, entity => entity.PublicId), governedOperations, cancellationToken);
        return entities.Select(x => new LaborRoleResponse(
            x.PublicId,
            x.Code,
            x.Name,
            x.Description,
            x.Criticality,
            x.Status,
            x.CreatedAt,
            references.AuditUserPublicId(x.CreatedBySysUserId),
            x.UpdatedAt,
            references.AuditUserPublicId(x.UpdatedBySysUserId),
            x.DeletedAt,
            references.AuditUserPublicId(x.DeletedBySysUserId),
            x.IsDeleted,
            references.HasPendingDeletion(x.Id),
            references.PendingDeletionTaskId(x.Id),
            references.HasPendingChange(x.Id),
            references.PendingChangeTaskId(x.Id),
            governedOperations.GetValueOrDefault(x.Id)
                ?? Array.Empty<GovernedOperationSummaryDto>(),
            x.RowVersion
        ) { PendingOperations = pendingOperations.GetValueOrDefault(x.Id) ?? [] }).ToArray();
    }

    public async Task<LaborRoleResponse> ToResponseAsync(
        LaborRole entity,
        CancellationToken cancellationToken = default
    )
    {
        return (await ToResponsesAsync(
            new[]
            {
                entity
            },
            cancellationToken
        ))[0];
    }

    public async Task<OperationResult<OrganizationUnitType>> ResolveAsync(
        SaveOrganizationUnitTypeRequest request,
        CancellationToken cancellationToken = default
    )
   {
        var companyId = await PublicEntityIdResolver.ResolveIdAsync<Company>(_db, request.CompanyId, cancellationToken);
       if (Missing(request.CompanyId, companyId))
        {
            return OperationResult<OrganizationUnitType>.NotFound("No se encontró la Empresa indicada.");
        }
        return OperationResult<OrganizationUnitType>.Success(new OrganizationUnitType
        {
            CompanyId = companyId,
            Code = request.Code,
            Name = request.Name,
            Description = request.Description,
            Status = request.Status
        });
    }

    public async Task<IReadOnlyList<OrganizationUnitTypeResponse>> ToResponsesAsync(
        IReadOnlyCollection<OrganizationUnitType> entities,
        CancellationToken cancellationToken = default
    )
    {
        var companies = await PublicIdsAsync<Company>(NonNullIds(entities, x => x.CompanyId), cancellationToken);
        var references = await LoadBoundaryReferencesAsync(
            entities,
            ModelActionExecutionPolicies.OrganizationUnitTypeEntityType,
            cancellationToken
        );
        var governedOperations = await GovernedOperationSummaryQuery.LatestByEntityAsync(
            _db,
            ModelActionExecutionPolicies.OrganizationUnitTypeEntityType,
            entities.ToDictionary(entity => entity.Id, entity => entity.PublicId),
            cancellationToken);
        var pendingOperations = await EntityPendingOperationSummaryQuery.VisibleAsync(
            _db, nameof(OrganizationUnitType), entities.ToDictionary(entity => entity.Id, entity => entity.PublicId), governedOperations, cancellationToken);
        return entities.Select(x => new OrganizationUnitTypeResponse(
            x.PublicId,
            PublicId(x.CompanyId, companies),
            x.Code,
            x.Name,
            x.Description,
            x.Status,
            x.CreatedAt,
            references.AuditUserPublicId(x.CreatedBySysUserId),
            x.UpdatedAt,
            references.AuditUserPublicId(x.UpdatedBySysUserId),
            x.DeletedAt,
            references.AuditUserPublicId(x.DeletedBySysUserId),
            x.IsDeleted,
            references.HasPendingDeletion(x.Id),
            references.PendingDeletionTaskId(x.Id),
            governedOperations.GetValueOrDefault(x.Id)
                ?? Array.Empty<GovernedOperationSummaryDto>(),
            x.RowVersion
        ) { PendingOperations = pendingOperations.GetValueOrDefault(x.Id) ?? [], CreationPending = x.CreationPending }).ToArray();
    }

    public async Task<OrganizationUnitTypeResponse> ToResponseAsync(
        OrganizationUnitType entity,
        CancellationToken cancellationToken = default
    )
    {
        return (await ToResponsesAsync(
            new[]
            {
                entity
            },
            cancellationToken
        ))[0];
    }

    public async Task<OperationResult<BusinessProcess>> ResolveAsync(
        SaveBusinessProcessRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var code = request.Code?.Trim() ?? string.Empty;
        var name = request.Name?.Trim() ?? string.Empty;
        var description = request.Description?.Trim() ?? string.Empty;
        var requestedStatus = string.IsNullOrWhiteSpace(request.Status) ? "Active" : request.Status.Trim();
        if (code.Length is 0 or > 64)
        {
            return OperationResult<BusinessProcess>.Validation("El Código es obligatorio y admite hasta 64 caracteres.");
        }
        if (name.Length is 0 or > 160)
        {
            return OperationResult<BusinessProcess>.Validation("El Nombre es obligatorio y admite hasta 160 caracteres.");
        }
        if (description.Length > 1000)
        {
            return OperationResult<BusinessProcess>.Validation("La Descripción admite hasta 1000 caracteres.");
        }
        var status = requestedStatus.Equals("Active", StringComparison.OrdinalIgnoreCase)
            ? "Active"
            : requestedStatus.Equals("Inactive", StringComparison.OrdinalIgnoreCase)
                ? "Inactive"
                : null;
        if (status is null)
        {
            return OperationResult<BusinessProcess>.Validation("El Estado debe ser Active o Inactive.");
        }

        var companyId = await PublicEntityIdResolver.ResolveIdAsync<Company>(_db, request.CompanyId, cancellationToken);
        if (Missing(request.CompanyId, companyId))
        {
            return OperationResult<BusinessProcess>.NotFound("No se encontró la Empresa indicada.");
        }
        return OperationResult<BusinessProcess>.Success(new BusinessProcess
        {
            CompanyId = companyId,
            Code = code,
            Name = name,
            Description = description,
            Status = status
        });
    }

    public async Task<IReadOnlyList<BusinessProcessResponse>> ToResponsesAsync(
        IReadOnlyCollection<BusinessProcess> entities,
        CancellationToken cancellationToken = default
    )
    {
        var companies = await PublicIdsAsync<Company>(NonNullIds(entities, x => x.CompanyId), cancellationToken);
        var references = await LoadBoundaryReferencesAsync(
            entities,
            ModelActionExecutionPolicies.BusinessProcessEntityType,
            cancellationToken
        );
        var governedOperations = await GovernedOperationSummaryQuery.LatestByEntityAsync(
            _db,
            ModelActionExecutionPolicies.BusinessProcessEntityType,
            entities.ToDictionary(entity => entity.Id, entity => entity.PublicId),
            cancellationToken);
        var pendingOperations = await EntityPendingOperationSummaryQuery.VisibleAsync(
            _db, nameof(BusinessProcess), entities.ToDictionary(entity => entity.Id, entity => entity.PublicId), governedOperations, cancellationToken);
        return entities.Select(x => new BusinessProcessResponse(
            x.PublicId,
            PublicId(x.CompanyId, companies),
            x.Code,
            x.Name,
            x.Description,
            x.Status,
            x.CreatedAt,
            references.AuditUserPublicId(x.CreatedBySysUserId),
            x.UpdatedAt,
            references.AuditUserPublicId(x.UpdatedBySysUserId),
            x.DeletedAt,
            references.AuditUserPublicId(x.DeletedBySysUserId),
            x.IsDeleted,
            references.HasPendingDeletion(x.Id),
            references.PendingDeletionTaskId(x.Id),
            governedOperations.GetValueOrDefault(x.Id)
                ?? Array.Empty<GovernedOperationSummaryDto>(),
            x.RowVersion
        ) { PendingOperations = pendingOperations.GetValueOrDefault(x.Id) ?? [], CreationPending = x.CreationPending }).ToArray();
    }

    public async Task<BusinessProcessResponse> ToResponseAsync(
        BusinessProcess entity,
        CancellationToken cancellationToken = default
    )
    {
        return (await ToResponsesAsync(new[] { entity }, cancellationToken))[0];
    }

    private async Task<BoundaryReferences> LoadBoundaryReferencesAsync<TEntity>(
        IReadOnlyCollection<TEntity> entities,
        string? deletionEntityType,
        CancellationToken cancellationToken
    ) where TEntity : BaseEntity
    {
        var pendingDeletionTasks = deletionEntityType is null
            ? new Dictionary<long, Guid?>()
            : await PendingTasksAsync(
                deletionEntityType,
                entities.Select(entity => entity.Id),
                deletion: true, cancellationToken
            );
        var auditUserPublicIds = await AuditActorPublicIdResolver.ResolveAsync(
            _db,
            entities,
            cancellationToken
        );
        var pendingChangeTasks = deletionEntityType is null
            ? new Dictionary<long, Guid?>()
            : await PendingTasksAsync(
                deletionEntityType,
                entities.Select(entity => entity.Id),
                deletion: false, cancellationToken
            );

        return new BoundaryReferences(
            pendingDeletionTasks,
            pendingChangeTasks,
            auditUserPublicIds
        );
    }

    private async Task<IReadOnlyDictionary<long, Guid?>> PendingTasksAsync(
        string entityType, IEnumerable<long> internalIds, bool deletion, CancellationToken cancellationToken)
    {
        var entityIds = internalIds.Distinct().ToArray();
        if (entityIds.Length == 0) return new Dictionary<long, Guid?>();

        var jobs = ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.EntityType == entityType
                && (x.OperationType == ExecutionOperationTypes.Delete) == deletion
                && (x.Status == ExecutionQueueStatuses.Paused
                    || x.Status == ExecutionQueueStatuses.Scheduled
                    || x.Status == ExecutionQueueStatuses.Queued
                    || x.Status == ExecutionQueueStatuses.Retry
                    || x.Status == ExecutionQueueStatuses.Running));
        var pending = await CatalogDeletionDisplayQuery.IncludeRequests(_db, jobs, entityType, deletion)
            .Where(x => entityIds.Contains(x.EntityId))
            .OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
            .Select(x => new { x.EntityId, x.PublicId })
            .ToListAsync(cancellationToken);
        return pending.GroupBy(x => x.EntityId).ToDictionary(x => x.Key, x => (Guid?)x.First().PublicId);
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
        return await _db.Set<TEntity>().AsNoTracking().IgnoreQueryFilters().Where(x => values.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.PublicId, cancellationToken);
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

    private static IEnumerable<long> NonNullIds<T>(
        IEnumerable<T> values,
        Func<T, long?> selector
    )
    {
        return values.Select(selector).Where(x => x.HasValue).Select(x => x!.Value);
    }

    private sealed record BoundaryReferences(
        IReadOnlyDictionary<long, Guid?> PendingDeletionTasks,
        IReadOnlyDictionary<long, Guid?> PendingChangeTasks,
        IReadOnlyDictionary<long, Guid> AuditUserPublicIds
    )
    {
        public bool HasPendingDeletion(
            long entityId
        )
        {
            return PendingDeletionTasks.ContainsKey(entityId);
        }

        public Guid? PendingDeletionTaskId(
            long entityId
        )
        {
            return PendingDeletionTasks.GetValueOrDefault(entityId);
        }

        public bool HasPendingChange(long entityId)
        {
            return PendingChangeTasks.ContainsKey(entityId);
        }

        public Guid? PendingChangeTaskId(long entityId)
        {
            return PendingChangeTasks.GetValueOrDefault(entityId);
        }

        public Guid? AuditUserPublicId(
            long? internalId
        )
        {
            return RelationshipPublicBoundaryService.PublicId(
                internalId,
                AuditUserPublicIds
            );
        }
    }

}
