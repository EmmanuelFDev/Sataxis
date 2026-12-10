using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Matrices;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

public sealed class MatrixPublicBoundaryService : IMatrixPublicBoundaryService
{
    private readonly SataxisDbContext _db;

    public MatrixPublicBoundaryService(
        SataxisDbContext db
    )
    {
        _db = db;
    }

    public async Task<OperationResult<MatrixTemplate>> ResolveTemplateWriteAsync(
        SaveMatrixTemplateRequest request,
        CancellationToken cancellationToken = default
    )
   {
        var technicalPlatformId = await PublicEntityIdResolver.ResolveIdAsync<TechnicalPlatform>(_db, request.TechnicalPlatformId, cancellationToken);
       if (Missing(request.TechnicalPlatformId, technicalPlatformId))
        {
            return OperationResult<MatrixTemplate>.NotFound("No se encontró la Plataforma Técnica indicada.");
       }
        var businessApplicationId = await PublicEntityIdResolver.ResolveIdAsync<BusinessApplication>(_db, request.BusinessApplicationId, cancellationToken);
       if (Missing(request.BusinessApplicationId, businessApplicationId))
        {
            return OperationResult<MatrixTemplate>.NotFound("No se encontró la Aplicación de Negocio indicada.");
        }

        return OperationResult<MatrixTemplate>.Success(new MatrixTemplate
        {
            Code = request.Code,
            Name = request.Name,
            Description = request.Description,
            MatrixType = request.MatrixType,
            TechnicalPlatformId = technicalPlatformId,
            BusinessApplicationId = businessApplicationId
        });
    }

    public async Task<MatrixTemplateResponse> ToTemplateResponseAsync(
        MatrixTemplate template,
        CancellationToken cancellationToken = default
    )
    {
        return (await ToTemplateResponsesAsync(new[] { template }, cancellationToken))[0];
    }

    public async Task<IReadOnlyList<MatrixTemplateResponse>> ToTemplateResponsesAsync(
        IReadOnlyCollection<MatrixTemplate> templates,
        CancellationToken cancellationToken = default
    )
    {
        var platforms = await PublicIdsAsync<TechnicalPlatform>(templates.Where(x => x.TechnicalPlatformId.HasValue).Select(x => x.TechnicalPlatformId!.Value), cancellationToken);
        var applications = await PublicIdsAsync<BusinessApplication>(templates.Where(x => x.BusinessApplicationId.HasValue).Select(x => x.BusinessApplicationId!.Value), cancellationToken);
        var auditUsers = await AuditActorPublicIdResolver.ResolveAsync(_db, templates, cancellationToken);
        return templates.Select(x => new MatrixTemplateResponse(
            x.PublicId, x.Code, x.Name, x.Description, x.MatrixType,
            PublicId(x.TechnicalPlatformId, platforms), PublicId(x.BusinessApplicationId, applications),
            x.DeletionPending, x.DeletionTaskId,
            x.CreatedAt, PublicId(x.CreatedBySysUserId, auditUsers), x.UpdatedAt, PublicId(x.UpdatedBySysUserId, auditUsers),
            x.DeletedAt, PublicId(x.DeletedBySysUserId, auditUsers), x.IsDeleted, x.RowVersion)).ToArray();
    }

    public async Task<OperationResult<MatrixTemplateField>> ResolveTemplateFieldWriteAsync(
        SaveMatrixTemplateFieldRequest request,
        CancellationToken cancellationToken = default
    )
   {
        var templateId = await PublicEntityIdResolver.ResolveIdAsync<MatrixTemplate>(_db, request.MatrixTemplateId, cancellationToken);
       if (!templateId.HasValue)
        {
            return OperationResult<MatrixTemplateField>.NotFound("No se encontró la Plantilla de Matriz indicada.");
        }
        return OperationResult<MatrixTemplateField>.Success(new MatrixTemplateField
        {
            MatrixTemplateId = templateId.Value,
            InternalName = request.InternalName,
            DisplayName = request.DisplayName,
            FieldType = request.FieldType,
            IsRequired = request.IsRequired,
            SortOrder = request.SortOrder,
            Description = request.Description
        });
    }

    public async Task<MatrixTemplateFieldResponse> ToTemplateFieldResponseAsync(
        MatrixTemplateField field,
        CancellationToken cancellationToken = default
    )
    {
        return (await ToTemplateFieldResponsesAsync(new[] { field }, cancellationToken))[0];
    }

    public async Task<IReadOnlyList<MatrixTemplateFieldResponse>> ToTemplateFieldResponsesAsync(
        IReadOnlyCollection<MatrixTemplateField> fields,
        CancellationToken cancellationToken = default
    )
    {
        var templates = await PublicIdsAsync<MatrixTemplate>(fields.Select(x => x.MatrixTemplateId), cancellationToken);
        var auditUsers = await AuditActorPublicIdResolver.ResolveAsync(_db, fields, cancellationToken);
        return fields.Select(x => new MatrixTemplateFieldResponse(
            templates[x.MatrixTemplateId], x.InternalName, x.DisplayName, x.FieldType,
            x.IsRequired, x.SortOrder, x.Description,
            x.CreatedAt, PublicId(x.CreatedBySysUserId, auditUsers), x.UpdatedAt, PublicId(x.UpdatedBySysUserId, auditUsers),
            x.DeletedAt, PublicId(x.DeletedBySysUserId, auditUsers), x.IsDeleted, x.RowVersion)).ToArray();
    }

    public async Task<OperationResult<SecurityMatrix>> ResolveMatrixWriteAsync(
        SaveSecurityMatrixRequest request,
        CancellationToken cancellationToken = default
    )
   {
        var matrixGroupId = await PublicEntityIdResolver.ResolveIdAsync<MatrixGroup>(_db, request.MatrixGroupId, cancellationToken);
       if (!matrixGroupId.HasValue)
        {
            return OperationResult<SecurityMatrix>.NotFound("No se encontró el Grupo de Matrices indicado.");
       }
        var technicalPlatformId = await PublicEntityIdResolver.ResolveIdAsync<TechnicalPlatform>(_db, request.TechnicalPlatformId, cancellationToken);
       if (Missing(request.TechnicalPlatformId, technicalPlatformId))
        {
            return OperationResult<SecurityMatrix>.NotFound("No se encontró la Plataforma Técnica indicada.");
       }
        var businessApplicationId = await PublicEntityIdResolver.ResolveIdAsync<BusinessApplication>(_db, request.BusinessApplicationId, cancellationToken);
       if (Missing(request.BusinessApplicationId, businessApplicationId))
        {
            return OperationResult<SecurityMatrix>.NotFound("No se encontró la Aplicación de Negocio indicada.");
       }
        var organizationUnitId = await PublicEntityIdResolver.ResolveIdAsync<OrganizationUnit>(_db, request.OrganizationUnitId, cancellationToken);
       if (Missing(request.OrganizationUnitId, organizationUnitId))
        {
            return OperationResult<SecurityMatrix>.NotFound("No se encontró la Unidad Organizativa indicada.");
       }
        var ownerPersonId = await PublicEntityIdResolver.ResolveIdAsync<Person>(_db, request.OwnerPersonId, cancellationToken);
       if (Missing(request.OwnerPersonId, ownerPersonId))
        {
            return OperationResult<SecurityMatrix>.NotFound("No se encontró la Identidad responsable indicada.");
        }

        return OperationResult<SecurityMatrix>.Success(new SecurityMatrix
        {
            MatrixGroupId = matrixGroupId.Value,
            Code = request.Code,
            Name = request.Name,
            Description = request.Description,
            MatrixType = request.MatrixType,
            Status = SecurityMatrixStatuses.Draft,
            TechnicalPlatformId = technicalPlatformId,
            BusinessApplicationId = businessApplicationId,
            OrganizationUnitId = organizationUnitId,
            OwnerPersonId = ownerPersonId,
            EffectiveFrom = request.EffectiveFrom,
            EffectiveTo = request.EffectiveTo,
            IsBaseline = false,
            Notes = request.Notes
        });
    }

    public async Task<SecurityMatrixResponse> ToMatrixResponseAsync(
        SecurityMatrix matrix,
        CancellationToken cancellationToken = default
    )
    {
        return (await ToMatrixResponsesAsync(new[] { matrix }, cancellationToken))[0];
    }

    public async Task<IReadOnlyList<SecurityMatrixResponse>> ToMatrixResponsesAsync(
        IReadOnlyCollection<SecurityMatrix> matrices,
        CancellationToken cancellationToken = default
    )
    {
        var matrixGroupIds = matrices.Select(x => x.MatrixGroupId).Distinct().ToArray();
        var matrixGroups = await _db.MatrixGroups.AsNoTracking().IgnoreQueryFilters()
            .Where(x => matrixGroupIds.Contains(x.Id))
            .Select(x => new { x.Id, x.PublicId, x.Code })
            .ToDictionaryAsync(x => x.Id, cancellationToken);
        var platforms = await PublicIdsAsync<TechnicalPlatform>(matrices.Where(x => x.TechnicalPlatformId.HasValue).Select(x => x.TechnicalPlatformId!.Value), cancellationToken);
        var applications = await PublicIdsAsync<BusinessApplication>(matrices.Where(x => x.BusinessApplicationId.HasValue).Select(x => x.BusinessApplicationId!.Value), cancellationToken);
        var units = await PublicIdsAsync<OrganizationUnit>(matrices.Where(x => x.OrganizationUnitId.HasValue).Select(x => x.OrganizationUnitId!.Value), cancellationToken);
        var people = await PublicIdsAsync<Person>(matrices.Where(x => x.OwnerPersonId.HasValue).Select(x => x.OwnerPersonId!.Value), cancellationToken);
        var versionIds = matrices.SelectMany(x => new long?[] { x.CurrentVersionId, x.PublishedVersionId }).Where(x => x.HasValue).Select(x => x!.Value);
        var versions = await PublicIdsAsync<SecurityMatrixVersion>(versionIds, cancellationToken);
        var auditUsers = await AuditActorPublicIdResolver.ResolveAsync(_db, matrices, cancellationToken);
        var currentIds = matrices.Where(x => x.CurrentVersionId.HasValue).Select(x => x.CurrentVersionId!.Value).ToArray();
        var draftHeaders = await _db.SecurityMatrixVersions.AsNoTracking().Where(x => currentIds.Contains(x.Id))
            .Select(x => new { x.Id, x.Status, x.DefinitionJson }).ToDictionaryAsync(x => x.Id, cancellationToken);

        return matrices.Select(x =>
        {
            var matrixGroup = matrixGroups[x.MatrixGroupId];
            var response = new SecurityMatrixResponse(
                x.PublicId, matrixGroup.PublicId, matrixGroup.Code, x.Code, x.Name, x.Description, x.MatrixType, x.Status,
                PublicId(x.TechnicalPlatformId, platforms), PublicId(x.BusinessApplicationId, applications),
                PublicId(x.OrganizationUnitId, units), PublicId(x.OwnerPersonId, people),
                PublicId(x.CurrentVersionId, versions), PublicId(x.PublishedVersionId, versions),
                x.EffectiveFrom, x.EffectiveTo, x.IsBaseline, x.Notes,
                x.DeletionPending, x.DeletionTaskId,
                x.CreatedAt, PublicId(x.CreatedBySysUserId, auditUsers), x.UpdatedAt, PublicId(x.UpdatedBySysUserId, auditUsers),
                x.DeletedAt, PublicId(x.DeletedBySysUserId, auditUsers), x.IsDeleted, x.RowVersion)
                { CreationPending = x.CreationPending };
            return x.CurrentVersionId.HasValue && draftHeaders.TryGetValue(x.CurrentVersionId.Value, out var header)
                ? SecurityMatrixDefinitionProjection.Overlay(response, header.DefinitionJson,
                    header.Status is not (SecurityMatrixVersionStatuses.Published or SecurityMatrixVersionStatuses.Archived)) : response;
        }).ToArray();
    }

    public async Task<SecurityMatrixVersionResponse> ToVersionResponseAsync(
        SecurityMatrixVersion version,
        CancellationToken cancellationToken = default
    )
    {
        return (await ToVersionResponsesAsync(new[] { version }, cancellationToken))[0];
    }

    public async Task<IReadOnlyList<SecurityMatrixVersionResponse>> ToVersionResponsesAsync(
        IReadOnlyCollection<SecurityMatrixVersion> versions,
        CancellationToken cancellationToken = default
    )
    {
        var matrices = await PublicIdsAsync<SecurityMatrix>(versions.Select(x => x.SecurityMatrixId), cancellationToken);
        var priorVersions = await PublicIdsAsync<SecurityMatrixVersion>(versions.Where(x => x.CreatedFromVersionId.HasValue).Select(x => x.CreatedFromVersionId!.Value), cancellationToken);
        var sysUserIds = versions.SelectMany(x => new long?[] { x.SubmittedBySysUserId, x.ApprovedBySysUserId, x.PublishedBySysUserId }).Where(x => x.HasValue).Select(x => x!.Value);
        var sysUsers = await PublicIdsAsync<SysUser>(sysUserIds, cancellationToken);
        var auditUsers = await AuditActorPublicIdResolver.ResolveAsync(_db, versions, cancellationToken);
        return versions.Select(x => new SecurityMatrixVersionResponse(
            x.PublicId, matrices[x.SecurityMatrixId], x.VersionNumber, x.Status,
            PublicId(x.CreatedFromVersionId, priorVersions), x.ChangeSummary, x.RowCount, x.Hash,
            x.SubmittedAt, PublicId(x.SubmittedBySysUserId, sysUsers),
            x.ApprovedAt, PublicId(x.ApprovedBySysUserId, sysUsers),
            x.PublishedAt, PublicId(x.PublishedBySysUserId, sysUsers),
            x.CreatedAt, PublicId(x.CreatedBySysUserId, auditUsers), x.UpdatedAt, PublicId(x.UpdatedBySysUserId, auditUsers),
            x.DeletedAt, PublicId(x.DeletedBySysUserId, auditUsers), x.IsDeleted, x.RowVersion)).ToArray();
    }

    public async Task<SecurityMatrixRowResponse> ToRowResponseAsync(
        SecurityMatrixRow row,
        CancellationToken cancellationToken = default
    )
    {
        return (await ToRowResponsesAsync(new[] { row }, cancellationToken))[0];
    }

    public async Task<IReadOnlyList<SecurityMatrixRowResponse>> ToRowResponsesAsync(
        IReadOnlyCollection<SecurityMatrixRow> rows,
        CancellationToken cancellationToken = default
    )
    {
        var versions = await PublicIdsAsync<SecurityMatrixVersion>(rows.Select(x => x.SecurityMatrixVersionId), cancellationToken);
        var people = await PublicIdsAsync<Person>(Values(rows, x => x.PersonId), cancellationToken);
        var accounts = await PublicIdsAsync<Account>(Values(rows, x => x.AccountId), cancellationToken);
        var platforms = await PublicIdsAsync<TechnicalPlatform>(Values(rows, x => x.TechnicalPlatformId), cancellationToken);
        var applications = await PublicIdsAsync<BusinessApplication>(Values(rows, x => x.BusinessApplicationId), cancellationToken);
        var units = await PublicIdsAsync<OrganizationUnit>(Values(rows, x => x.OrganizationUnitId), cancellationToken);
        var positions = await PublicIdsAsync<Position>(Values(rows, x => x.PositionId), cancellationToken);
        var resources = await PublicIdsAsync<TechnicalAccessResource>(Values(rows, x => x.TechnicalAccessResourceId), cancellationToken);
        var roles = await PublicIdsAsync<TechnicalRole>(Values(rows, x => x.TechnicalRoleId), cancellationToken);
        var permissions = await PublicIdsAsync<TechnicalPermission>(Values(rows, x => x.TechnicalPermissionId), cancellationToken);
        var auditUsers = await AuditActorPublicIdResolver.ResolveAsync(_db, rows, cancellationToken);

        return rows.Select(x => new SecurityMatrixRowResponse(
            versions[x.SecurityMatrixVersionId], x.RowNumber,
            PublicId(x.PersonId, people), PublicId(x.AccountId, accounts), PublicId(x.TechnicalPlatformId, platforms),
            PublicId(x.BusinessApplicationId, applications), PublicId(x.OrganizationUnitId, units), PublicId(x.PositionId, positions),
            PublicId(x.TechnicalAccessResourceId, resources), PublicId(x.TechnicalRoleId, roles),
            PublicId(x.TechnicalPermissionId, permissions),
            x.ExpectedAccessType,
            x.ValidFrom, x.ValidTo, x.SourceFile, x.SourceSheet,
            x.MatrixPattern, x.DynamicValuesJson, x.Status,
            x.CreatedAt, PublicId(x.CreatedBySysUserId, auditUsers), x.UpdatedAt, PublicId(x.UpdatedBySysUserId, auditUsers),
            x.DeletedAt, PublicId(x.DeletedBySysUserId, auditUsers), x.IsDeleted, x.RowVersion)).ToArray();
    }

    public async Task<SecurityMatrixApprovalResponse> ToApprovalResponseAsync(
        SecurityMatrixApproval approval,
        CancellationToken cancellationToken = default
    )
    {
        var matrix = await PublicIdAsync<SecurityMatrix>(approval.SecurityMatrixId, cancellationToken);
        var version = await PublicIdAsync<SecurityMatrixVersion>(approval.SecurityMatrixVersionId, cancellationToken);
        var approver = await PublicIdAsync<SysUser>(approval.ApproverSysUserId, cancellationToken);
        return new SecurityMatrixApprovalResponse(matrix, version, approver, approval.Decision, approval.Comment, approval.DecidedAt);
    }

    private async Task<Dictionary<long, Guid>> PublicIdsAsync<TEntity>(
        IEnumerable<long> internalIds,
        CancellationToken cancellationToken
    )
        where TEntity : PublicEntity
    {
        var ids = internalIds.Distinct().ToArray();
        if (ids.Length == 0)
        {
            return new Dictionary<long, Guid>();
        }
        return await _db.Set<TEntity>().AsNoTracking().IgnoreQueryFilters()
            .Where(x => ids.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => x.PublicId, cancellationToken);
    }

    private async Task<Guid> PublicIdAsync<TEntity>(
        long internalId,
        CancellationToken cancellationToken
    )
        where TEntity : PublicEntity

    {
        return await _db.Set<TEntity>().AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.Id == internalId)
            .Select(x => x.PublicId)
            .SingleAsync(cancellationToken);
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

    private static IEnumerable<long> Values<T>(
        IEnumerable<T> values,
        Func<T, long?> selector
    )
    {
        return values.Select(selector).Where(x => x.HasValue).Select(x => x!.Value);
    }
}
