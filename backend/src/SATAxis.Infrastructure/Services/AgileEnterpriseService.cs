using System.Data;
using System.Data.Common;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Auth;
using SATAxis.Application.Agile;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class AgileEnterpriseService : IAgileEnterpriseService
{
    private readonly SataxisDbContext _db;
    private readonly IAccessChangeTaskApplicationService _tasks;
    private readonly IAuditWriter? _audit;
    private readonly ICurrentSysUserService? _currentSysUser;
    private readonly IResourcePermissionEvaluator? _permissions;

    public AgileEnterpriseService(
        SataxisDbContext db,
        IAccessChangeTaskApplicationService tasks,
        IAuditWriter? audit = null,
        ICurrentSysUserService? currentSysUser = null,
        IResourcePermissionEvaluator? permissions = null
    )
    {
        _db = db;
        _tasks = tasks;
        _audit = audit;
        _currentSysUser = currentSysUser;
        _permissions = permissions;
    }

    public Task<PagedResult<AgileStructureListItem>> SearchStructuresAsync(
        string kind, string? search, int page, int pageSize, CancellationToken cancellationToken = default,
        Guid? businessProcessId = null, string? status = null, string? sortBy = null, string? sortDir = null,
        Guid? tribeId = null, string? validityBucket = null)
        => SearchStructuresPageAsync(kind, search, page, pageSize, cancellationToken, businessProcessId, status, sortBy, sortDir, tribeId, validityBucket);

    private async Task<PagedResult<AgileStructureListItem>> SearchStructuresPageAsync(
        string kind,
        string? search,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default,
        Guid? businessProcessId = null,
        string? status = null,
        string? sortBy = null,
        string? sortDir = null,
        Guid? tribeId = null,
        string? validityBucket = null,
        long[]? rootIds = null
    )
    {
        var normalized = AgileStructureKinds.Normalize(kind);
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize <= 0 ? 30 : pageSize, 1, 100);
        var term = search?.Trim() ?? string.Empty;
        var normalizedStatus = NormalizeStatusFilter(status);
        var where = "s.IsDeleted=0 AND (@status=N'' OR s.Status=@status) AND (@search=N'' OR s.Code COLLATE Modern_Spanish_100_CI_AI LIKE N'%' + @search + N'%' OR s.Name COLLATE Modern_Spanish_100_CI_AI LIKE N'%' + @search + N'%')";
        if (rootIds is not null)
            where += " AND s.Id IN(SELECT [value] FROM OPENJSON(@rootIds) WITH([value] bigint '$'))";
        if (normalized == AgileStructureKinds.Tribe && businessProcessId.HasValue)
        {
            where += " AND EXISTS (SELECT 1 FROM sataxis.AgileTribeBusinessProcess processLink INNER JOIN sataxis.BusinessProcess process ON process.Id=processLink.BusinessProcessId AND process.IsDeleted=0 WHERE processLink.AgileTribeId=s.Id AND processLink.IsDeleted=0 AND process.PublicId=@businessProcessId)";
        }
        if (normalized == AgileStructureKinds.Squad && tribeId.HasValue)
        {
            where += " AND EXISTS (SELECT 1 FROM sataxis.AgileTribe tribe WHERE tribe.Id=s.TribeId AND tribe.IsDeleted=0 AND tribe.PublicId=@tribeId)";
        }
        var bucket = (validityBucket ?? string.Empty).Trim().ToLowerInvariant();
        if (bucket.Length > 0)
        {
            if (normalized is not (AgileStructureKinds.Tribe or AgileStructureKinds.Squad))
            {
                throw new ValidationException("La clasificación por vigencia sólo corresponde a Tribes y Squads.");
            }
            where += bucket switch
            {
                "current" => " AND s.Status IN (N'Activo',N'Active') AND (s.StartDate IS NULL OR s.StartDate<=@effectiveAt) AND (s.EndDate IS NULL OR s.EndDate>@effectiveAt)",
                "scheduled" => " AND s.Status IN (N'Activo',N'Active') AND s.StartDate>@effectiveAt",
                "history" => " AND (s.Status IN (N'Inactivo',N'Inactive') OR s.EndDate<=@effectiveAt)",
                _ => throw new ValidationException("La vigencia solicitada no es válida.")
            };
        }
        var table = Table(normalized);
        var direction = string.Equals(sortDir, "desc", StringComparison.OrdinalIgnoreCase) ? "DESC" : "ASC";
        var ownerColumn = normalized switch
        {
            AgileStructureKinds.Tribe => "TribeOwnerDisplayName",
            AgileStructureKinds.Squad => "ProductOwnerDisplayName",
            AgileStructureKinds.Chapter => "ChapterLeadDisplayName",
            _ => "CommunityLeadDisplayName"
        };
        var ownerNameSql = $"COALESCE(p.FirstName+N' '+p.LastName,s.{ownerColumn},N'')";
        const string technicalLeadNameSql = "COALESCE(tl.FirstName+N' '+tl.LastName,s.TechnicalLeadDisplayName,N'')";
        const string functionalOwnerNameSql = "COALESCE(fo.FirstName+N' '+fo.LastName,s.FunctionalOwnerDisplayName,N'')";
        var orderBy = sortBy?.Trim().ToLowerInvariant() switch
        {
            "name" => $"s.Name {direction},s.Code,s.Id",
            "code" => $"s.Code {direction},s.Name,s.Id",
            "tribe" when normalized == AgileStructureKinds.Squad => $"t.Name {direction},s.Name,s.Code,s.Id",
            "ownername" => $"CASE WHEN NULLIF(LTRIM(RTRIM({ownerNameSql})),N'') IS NULL THEN 1 ELSE 0 END,OwnerName {direction},s.Name,s.Code,s.Id",
            "productownername" when normalized == AgileStructureKinds.Squad => $"CASE WHEN NULLIF(LTRIM(RTRIM({ownerNameSql})),N'') IS NULL THEN 1 ELSE 0 END,LTRIM(RTRIM({ownerNameSql})) {direction},s.Name,s.Code,s.Id",
            "technicalleadname" when normalized == AgileStructureKinds.Squad => $"CASE WHEN NULLIF(LTRIM(RTRIM({technicalLeadNameSql})),N'') IS NULL THEN 1 ELSE 0 END,LTRIM(RTRIM({technicalLeadNameSql})) {direction},s.Name,s.Code,s.Id",
            "functionalownername" when normalized == AgileStructureKinds.Squad => $"CASE WHEN NULLIF(LTRIM(RTRIM({functionalOwnerNameSql})),N'') IS NULL THEN 1 ELSE 0 END,LTRIM(RTRIM({functionalOwnerNameSql})) {direction},s.Name,s.Code,s.Id",
            "membercount" => $"MemberCount {direction},s.Name,s.Code,s.Id",
            "status" => $"s.Status {direction},s.Name,s.Code,s.Id",
            _ => normalized == AgileStructureKinds.Squad ? "t.Name,s.Name,s.Code,s.Id" : "s.Name,s.Code,s.Id"
        };
        var parameters = Params(("@search", term), ("@status", normalizedStatus), ("@businessProcessId", businessProcessId), ("@tribeId", tribeId), ("@effectiveAt", ReportReadScope.EffectiveAt ?? DateTimeOffset.UtcNow), ("@offset", (page - 1) * pageSize), ("@take", pageSize));
        if (rootIds is not null) parameters["@rootIds"] = JsonSerializer.Serialize(rootIds);
        var total = await AgileRawSqlStore.ScalarLongAsync(
            _db,
            $"SELECT COUNT_BIG(1) FROM sataxis.{table} s WHERE {where};",
            cancellationToken,
            parameters);

        var sql = normalized switch
        {
            AgileStructureKinds.Tribe => $"""
SELECT s.Id InternalId,s.PublicId,N'Tribe' Kind,s.Code,s.Name,N'' ParentName,
       COALESCE(p.FirstName+N' '+p.LastName,s.TribeOwnerDisplayName,N'') OwnerName,s.Status,s.StartDate ValidFrom,s.EndDate ValidTo,
       CAST(NULL AS nvarchar(200)) ProductOwnerName, CAST(NULL AS nvarchar(200)) TechnicalLeadName, CAST(NULL AS nvarchar(200)) FunctionalOwnerName,
       COALESCE(memberCounts.MemberCount,0) MemberCount,
       (SELECT COUNT(1) FROM sataxis.AgileStructureRoleConfiguration r WHERE r.StructureType=N'Tribe' AND r.StructureId=s.Id AND ISNULL(r.IsDeleted,0)=0) StructureRoleConfigurationCount,
       CAST(0 AS int) PendingChangeCount
FROM sataxis.{table} s LEFT JOIN EffectiveAgileMemberCounts memberCounts ON memberCounts.EntityId=s.Id LEFT JOIN sataxis.Person p ON p.Id=s.TribeOwnerPersonId AND p.IsDeleted=0
WHERE {where}
ORDER BY {orderBy} OFFSET @offset ROWS FETCH NEXT @take ROWS ONLY;
""",
            AgileStructureKinds.Squad => $"""
SELECT s.Id InternalId,s.PublicId,N'Squad' Kind,s.Code,s.Name,COALESCE(t.Name,N'') ParentName,
       COALESCE(p.FirstName+N' '+p.LastName,s.ProductOwnerDisplayName,N'') OwnerName,s.Status,s.StartDate ValidFrom,s.EndDate ValidTo,
       COALESCE(p.FirstName+N' '+p.LastName,s.ProductOwnerDisplayName,N'') ProductOwnerName,
       COALESCE(tl.FirstName+N' '+tl.LastName,s.TechnicalLeadDisplayName,N'') TechnicalLeadName,
       COALESCE(fo.FirstName+N' '+fo.LastName,s.FunctionalOwnerDisplayName,N'') FunctionalOwnerName,
       COALESCE(memberCounts.MemberCount,0) MemberCount,
       (SELECT COUNT(1) FROM sataxis.AgileStructureRoleConfiguration r WHERE r.StructureType=N'Squad' AND r.StructureId=s.Id AND ISNULL(r.IsDeleted,0)=0) StructureRoleConfigurationCount,
       CAST(0 AS int) PendingChangeCount
FROM sataxis.{table} s LEFT JOIN EffectiveAgileMemberCounts memberCounts ON memberCounts.EntityId=s.Id
LEFT JOIN sataxis.AgileTribe t ON t.Id=s.TribeId AND t.IsDeleted=0
LEFT JOIN sataxis.Person p ON p.Id=s.ProductOwnerPersonId AND p.IsDeleted=0
LEFT JOIN sataxis.Person tl ON tl.Id=s.TechnicalLeadPersonId AND tl.IsDeleted=0
LEFT JOIN sataxis.Person fo ON fo.Id=s.FunctionalOwnerPersonId AND fo.IsDeleted=0
WHERE {where}
ORDER BY {orderBy} OFFSET @offset ROWS FETCH NEXT @take ROWS ONLY;
""",
            AgileStructureKinds.Chapter => $"""
SELECT s.Id InternalId,s.PublicId,N'Chapter' Kind,s.Code,s.Name,N'' ParentName,
       COALESCE(p.FirstName+N' '+p.LastName,s.ChapterLeadDisplayName,N'') OwnerName,s.Status,CAST(NULL AS datetimeoffset) ValidFrom,CAST(NULL AS datetimeoffset) ValidTo,
       CAST(NULL AS nvarchar(200)) ProductOwnerName, CAST(NULL AS nvarchar(200)) TechnicalLeadName, CAST(NULL AS nvarchar(200)) FunctionalOwnerName,
       COALESCE(memberCounts.MemberCount,0) MemberCount,
       (SELECT COUNT(1) FROM sataxis.AgileStructureRoleConfiguration r WHERE r.StructureType=N'Chapter' AND r.StructureId=s.Id AND ISNULL(r.IsDeleted,0)=0) StructureRoleConfigurationCount,
       CAST(0 AS int) PendingChangeCount
FROM sataxis.{table} s LEFT JOIN EffectiveAgileMemberCounts memberCounts ON memberCounts.EntityId=s.Id LEFT JOIN sataxis.Person p ON p.Id=s.ChapterLeadPersonId AND p.IsDeleted=0
WHERE {where}
ORDER BY {orderBy} OFFSET @offset ROWS FETCH NEXT @take ROWS ONLY;
""",
            _ => $"""
SELECT s.Id InternalId,s.PublicId,N'Guild' Kind,s.Code,s.Name,N'' ParentName,
       COALESCE(p.FirstName+N' '+p.LastName,s.CommunityLeadDisplayName,N'') OwnerName,s.Status,CAST(NULL AS datetimeoffset) ValidFrom,CAST(NULL AS datetimeoffset) ValidTo,
       CAST(NULL AS nvarchar(200)) ProductOwnerName, CAST(NULL AS nvarchar(200)) TechnicalLeadName, CAST(NULL AS nvarchar(200)) FunctionalOwnerName,
       COALESCE(memberCounts.MemberCount,0) MemberCount,
       (SELECT COUNT(1) FROM sataxis.AgileStructureRoleConfiguration r WHERE r.StructureType=N'Guild' AND r.StructureId=s.Id AND ISNULL(r.IsDeleted,0)=0) StructureRoleConfigurationCount,
       CAST(0 AS int) PendingChangeCount
FROM sataxis.{table} s LEFT JOIN EffectiveAgileMemberCounts memberCounts ON memberCounts.EntityId=s.Id LEFT JOIN sataxis.Person p ON p.Id=s.CommunityLeadPersonId AND p.IsDeleted=0
WHERE {where}
ORDER BY {orderBy} OFFSET @offset ROWS FETCH NEXT @take ROWS ONLY;
"""
        };
        parameters["@effectiveAt"] = ReportReadScope.EffectiveAt ?? DateTimeOffset.UtcNow;
        var rows = await AgileRawSqlStore.QueryAsync(_db, AgileEffectiveAssignmentQuery.WithMemberCounts(normalized + "Id") + sql, cancellationToken, parameters);
        var rawItems = rows.Select(MapStructureList).ToArray();
        var governedOperations = await GovernedOperationSummaryQuery.LatestByEntityAsync(
            _db,
            $"Agile{normalized}",
            rawItems.ToDictionary(item => item.InternalId, item => item.Id),
            cancellationToken);
        var pendingOperations = await EntityPendingOperationSummaryQuery.VisibleAsync(
            _db, $"Agile{normalized}", rawItems.ToDictionary(item => item.InternalId, item => item.Id), governedOperations, cancellationToken);
        var items = rawItems.Select(item =>
        {
            var operations = governedOperations.GetValueOrDefault(item.InternalId) ?? [];
            return item with
            {
                PendingChangeCount = operations.Count(IsActiveGovernedOperation),
                PendingOperations = pendingOperations.GetValueOrDefault(item.InternalId) ?? [],
                GovernedOperations = operations
            };
        }).ToArray();
        return new PagedResult<AgileStructureListItem>(items, checked((int)Math.Min(int.MaxValue, total)), page, pageSize);
    }

    public async Task<AgileStructureModel?> GetStructureAsync(
        string kind,
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        var normalized = AgileStructureKinds.Normalize(kind);
        var internalId = await ResolveStructureInternalIdAsync(normalized, id, cancellationToken);
        return internalId.HasValue
            ? await GetStructureByInternalIdAsync(normalized, internalId.Value, cancellationToken)
            : null;
    }

    private async Task<AgileStructureModel?> GetStructureByInternalIdAsync(
        string kind,
        long id,
        CancellationToken cancellationToken = default
    )
    {
        if (id <= 0)
        {
            return null;
        }
        var normalized = AgileStructureKinds.Normalize(kind);
        var table = Table(normalized);
        var sql = normalized switch
        {
            AgileStructureKinds.Tribe => $"""
SELECT s.Id,s.PublicId,s.Code,s.Name,s.Description,CAST(N'' AS nvarchar(max)) Objective,s.Status,s.StartDate,s.EndDate,
       CAST(NULL AS bigint) TribeId,CAST(NULL AS uniqueidentifier) TribePublicId,CAST(N'' AS nvarchar(180)) TribeName,s.TribeOwnerPersonId OwnerPersonId,p.PublicId OwnerPersonPublicId,
       COALESCE(p.FirstName+N' '+p.LastName,s.TribeOwnerDisplayName,N'') OwnerPersonDisplayName,
       CAST(NULL AS bigint) ProductOwnerPersonId,CAST(NULL AS uniqueidentifier) ProductOwnerPersonPublicId,CAST(N'' AS nvarchar(220)) ProductOwnerDisplayName,
       CAST(NULL AS bigint) TechnicalLeadPersonId,CAST(NULL AS uniqueidentifier) TechnicalLeadPersonPublicId,CAST(N'' AS nvarchar(220)) TechnicalLeadDisplayName,
       CAST(NULL AS bigint) FunctionalOwnerPersonId,CAST(NULL AS uniqueidentifier) FunctionalOwnerPersonPublicId,CAST(N'' AS nvarchar(220)) FunctionalOwnerDisplayName,
       s.SponsorOrganizationUnitId,a.PublicId SponsorOrganizationUnitPublicId,COALESCE(a.Name,s.SponsorOrganizationUnitName,N'') SponsorOrganizationUnitName,
       s.RowVersion
FROM sataxis.{table} s LEFT JOIN sataxis.Person p ON p.Id=s.TribeOwnerPersonId AND p.IsDeleted=0 LEFT JOIN sataxis.OrganizationUnit a ON a.Id=s.SponsorOrganizationUnitId AND a.IsDeleted=0
WHERE s.Id=@id AND s.IsDeleted=0;
""",
            AgileStructureKinds.Squad => $"""
SELECT s.Id,s.PublicId,s.Code,s.Name,CAST(N'' AS nvarchar(max)) Description,s.Objective,s.Status,s.StartDate,s.EndDate,
       s.TribeId,t.PublicId TribePublicId,COALESCE(t.Name,s.TribeName,N'') TribeName,CAST(NULL AS bigint) OwnerPersonId,CAST(NULL AS uniqueidentifier) OwnerPersonPublicId,CAST(N'' AS nvarchar(220)) OwnerPersonDisplayName,
       s.ProductOwnerPersonId,po.PublicId ProductOwnerPersonPublicId,COALESCE(po.FirstName+N' '+po.LastName,s.ProductOwnerDisplayName,N'') ProductOwnerDisplayName,
       s.TechnicalLeadPersonId TechnicalLeadPersonId,tl.PublicId TechnicalLeadPersonPublicId,COALESCE(tl.FirstName+N' '+tl.LastName,s.TechnicalLeadDisplayName,N'') TechnicalLeadDisplayName,
       s.FunctionalOwnerPersonId,fo.PublicId FunctionalOwnerPersonPublicId,COALESCE(fo.FirstName+N' '+fo.LastName,s.FunctionalOwnerDisplayName,N'') FunctionalOwnerDisplayName,
       CAST(NULL AS bigint) SponsorOrganizationUnitId,CAST(NULL AS uniqueidentifier) SponsorOrganizationUnitPublicId,CAST(N'' AS nvarchar(180)) SponsorOrganizationUnitName,
       s.RowVersion
FROM sataxis.{table} s LEFT JOIN sataxis.AgileTribe t ON t.Id=s.TribeId AND t.IsDeleted=0
LEFT JOIN sataxis.Person po ON po.Id=s.ProductOwnerPersonId AND po.IsDeleted=0 LEFT JOIN sataxis.Person tl ON tl.Id=s.TechnicalLeadPersonId AND tl.IsDeleted=0 LEFT JOIN sataxis.Person fo ON fo.Id=s.FunctionalOwnerPersonId AND fo.IsDeleted=0
WHERE s.Id=@id AND s.IsDeleted=0;
""",
            AgileStructureKinds.Chapter => $"""
SELECT s.Id,s.PublicId,s.Code,s.Name,s.Description,CAST(N'' AS nvarchar(max)) Objective,s.Status,CAST(NULL AS date) StartDate,CAST(NULL AS date) EndDate,
       CAST(NULL AS bigint) TribeId,CAST(NULL AS uniqueidentifier) TribePublicId,CAST(N'' AS nvarchar(180)) TribeName,s.ChapterLeadPersonId OwnerPersonId,p.PublicId OwnerPersonPublicId,COALESCE(p.FirstName+N' '+p.LastName,s.ChapterLeadDisplayName,N'') OwnerPersonDisplayName,
       CAST(NULL AS bigint) ProductOwnerPersonId,CAST(NULL AS uniqueidentifier) ProductOwnerPersonPublicId,CAST(N'' AS nvarchar(220)) ProductOwnerDisplayName,CAST(NULL AS bigint) TechnicalLeadPersonId,CAST(NULL AS uniqueidentifier) TechnicalLeadPersonPublicId,CAST(N'' AS nvarchar(220)) TechnicalLeadDisplayName,
       CAST(NULL AS bigint) FunctionalOwnerPersonId,CAST(NULL AS uniqueidentifier) FunctionalOwnerPersonPublicId,CAST(N'' AS nvarchar(220)) FunctionalOwnerDisplayName,CAST(NULL AS bigint) SponsorOrganizationUnitId,CAST(NULL AS uniqueidentifier) SponsorOrganizationUnitPublicId,CAST(N'' AS nvarchar(180)) SponsorOrganizationUnitName,
       s.RowVersion
FROM sataxis.{table} s LEFT JOIN sataxis.Person p ON p.Id=s.ChapterLeadPersonId AND p.IsDeleted=0
WHERE s.Id=@id AND s.IsDeleted=0;
""",
            _ => $"""
SELECT s.Id,s.PublicId,s.Code,s.Name,s.Description,CAST(N'' AS nvarchar(max)) Objective,s.Status,CAST(NULL AS date) StartDate,CAST(NULL AS date) EndDate,
       CAST(NULL AS bigint) TribeId,CAST(NULL AS uniqueidentifier) TribePublicId,CAST(N'' AS nvarchar(180)) TribeName,s.CommunityLeadPersonId OwnerPersonId,p.PublicId OwnerPersonPublicId,COALESCE(p.FirstName+N' '+p.LastName,s.CommunityLeadDisplayName,N'') OwnerPersonDisplayName,
       CAST(NULL AS bigint) ProductOwnerPersonId,CAST(NULL AS uniqueidentifier) ProductOwnerPersonPublicId,CAST(N'' AS nvarchar(220)) ProductOwnerDisplayName,CAST(NULL AS bigint) TechnicalLeadPersonId,CAST(NULL AS uniqueidentifier) TechnicalLeadPersonPublicId,CAST(N'' AS nvarchar(220)) TechnicalLeadDisplayName,
       CAST(NULL AS bigint) FunctionalOwnerPersonId,CAST(NULL AS uniqueidentifier) FunctionalOwnerPersonPublicId,CAST(N'' AS nvarchar(220)) FunctionalOwnerDisplayName,CAST(NULL AS bigint) SponsorOrganizationUnitId,CAST(NULL AS uniqueidentifier) SponsorOrganizationUnitPublicId,CAST(N'' AS nvarchar(180)) SponsorOrganizationUnitName,
       s.RowVersion
FROM sataxis.{table} s LEFT JOIN sataxis.Person p ON p.Id=s.CommunityLeadPersonId AND p.IsDeleted=0
WHERE s.Id=@id AND s.IsDeleted=0;
"""
        };
        var rows = await AgileRawSqlStore.QueryAsync(_db, sql, cancellationToken, Params(("@id", id)));
        if (rows.Count == 0)
        {
            return null;
        }
        return await MapStructureModelAsync(normalized, rows[0], cancellationToken);
    }

    public async Task<AgileStructureModel> SaveStructureAsync(string kind, Guid? id, SaveAgileStructureRequest request, CancellationToken cancellationToken = default)
    {
        var submissionKey = LocalModelChangeCatalog.SubmissionKey(_tasks);
        var model = await ExecuteModelRegistrationAsync(ct => SaveStructureCoreAsync(kind, id, request, submissionKey, ct), cancellationToken);
        if (model.GovernedTask is not { ApplicationStatus: ModelChangeRequestStatuses.Accepted } receipt) return model;
        var applied = AgileStructureKinds.Normalize(kind) is AgileStructureKinds.Tribe or AgileStructureKinds.Squad
            ? await GovernedCatalogCommand.ApplyAcceptedAsync(_db, _tasks, receipt, ApplyLocalStructureProfileAsync, cancellationToken)
            : await LocalDescriptiveModelChange.CompleteAsync(_db, _tasks, _audit!, receipt, cancellationToken);
        var effective = await GetStructureAsync(kind, model.Id, cancellationToken)
            ?? throw new InvalidOperationException("No se pudo recuperar la estructura Agile.");
        return effective with { GovernedTask = applied };
    }

    private async Task<AgileStructureModel> SaveStructureCoreAsync(
        string kind,
        Guid? id,
        SaveAgileStructureRequest request,
        Guid? submissionKey,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);
        var normalized = AgileStructureKinds.Normalize(kind);
        AgileModelStatuses.EnsureValid(request.Status);
        ValidateStructureRequest(normalized, request);
        var internalId = id.HasValue ? await ResolveStructureInternalIdAsync(normalized, id.Value, cancellationToken) : null;
        request = await ResolveStructureRequestAsync(normalized, request, internalId, cancellationToken);
        var before = internalId.HasValue ? await GetStructureByInternalIdAsync(normalized, internalId.Value, cancellationToken) : null;
        if (id.HasValue && before is null)
        {
            throw new InvalidOperationException("No se encontró la estructura Agile seleccionada.");
        }
        UpdateIntent? intent = null;
        if (before is not null)
        {
            UpdateVersion.RequireMatch(request.RowVersion, Convert.FromBase64String(before.RowVersion));
            intent = AgileStructureUpdateContract.Describe(normalized, before, request);
            if (intent.ChangedProperties.Count == 0) return before;
        }
        // El contador incluye propuestas locales. Comparar sus campos bajo el mismo
        // bloqueo de registro que usa la aprobación. El trabajo de cola se comprueba aparte.
        var localDelta = submissionKey.HasValue && _audit is not null
            && ModelFieldDelta.ProfileFields("Agile" + normalized) is { } labels
            && intent is { ChangedProperties.Count: > 0 } && intent.ChangedProperties.All(labels.Contains);
        if (before?.PendingChangeCount > 0 && !localDelta)
        {
            throw new InvalidOperationException("La estructura Agile ya tiene una tarea pendiente. Complete o revierta esa tarea antes de modificarla.");
        }
        var resultingStatus = Clean(request.Status, before?.Status ?? "Activo");

        await ValidateReferencesAsync(normalized, request, cancellationToken);
        var code = request.Code.Trim();
        var name = request.Name.Trim();
        var entityId = internalId ?? 0;
        AccessChangeTaskDto? local = null;
        await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            var dbTransaction = _db.Database.CurrentTransaction?.GetDbTransaction()
                ?? throw new InvalidOperationException("No se pudo iniciar la transacción gobernada de la estructura Agile.");
            await PersonFunctionPolicyPersistence.AcquireHierarchyAsync(_db, ct);
            var duplicate = await ScalarLongAsync(
                $"SELECT COUNT_BIG(1) FROM sataxis.{Table(normalized)} WHERE Code=@code AND (@id=0 OR Id<>@id);",
                dbTransaction,
                ct,
                Params(("@code", code), ("@id", entityId)));
            if (duplicate > 0)
            {
                throw new InvalidOperationException("El código ya fue utilizado por otra estructura Agile del mismo tipo y no puede reutilizarse.");
            }

            if (entityId > 0)
            {
                var locked = await ScalarLongAsync(
                    $"SELECT COUNT_BIG(1) FROM sataxis.{Table(normalized)} WITH (UPDLOCK,HOLDLOCK) WHERE Id=@id AND IsDeleted=0 AND RowVersion=@rowVersion;",
                    dbTransaction, ct, Params(("@id", entityId), ("@rowVersion", DecodeRowVersion(request.RowVersion))));
                if (locked == 0)
                {
                    throw new ResourceVersionConflictException("La estructura fue modificada por otro administrador. Recargue la ficha antes de guardar.");
                }
                await ModelChangeAdmissionGuard.RequireWriteAsync(_db, "Agile" + normalized, entityId, ct, localDelta ? intent : null);
                var pending = await ActiveModelTasks("Agile" + normalized, entityId).AnyAsync(ct);
                if (pending)
                {
                    throw new InvalidOperationException("La estructura Agile ya tiene una tarea activa. Complétela o cancélela antes de registrar otro cambio.");
                }
            }

            if (entityId == 0)
            {
                entityId = await UpsertStructureAsync(normalized, entityId, request with { Status = "Pendiente" }, dbTransaction, ct);
            }

            if (before is not null && submissionKey is Guid profileKey && _audit is not null
                && IsLocalStructureProfile($"Agile{normalized}", intent))
            {
                local = await PrepareLocalStructureProfileAsync(normalized, entityId, before, request, intent!, profileKey, ct);
                return;
            }

            if (before is not null && submissionKey is Guid key && _audit is not null
                && LocalDescriptiveModelChange.Matches($"Agile{normalized}", intent))
            {
                local = await (normalized switch
                {
                    AgileStructureKinds.Chapter => PrepareProfileAsync<AgileChapter>(),
                    AgileStructureKinds.Guild => PrepareProfileAsync<AgileGuild>(),
                    _ => throw new InvalidOperationException("La estructura Agile no admite edición descriptiva.")
                });
                return;

                async Task<AccessChangeTaskDto> PrepareProfileAsync<T>() where T : SATAxis.Domain.Common.PublicEntity
                {
                    var entity = await _db.Set<T>().SingleAsync(x => x.Id == entityId, ct);
                    var receipt = await LocalDescriptiveModelChange.PrepareAgileProfileAsync(_db, _tasks!, _audit, entity,
                        code, name, request.Description?.Trim() ?? "", request.OwnerPersonId, intent!, request.Reason, key, ct);
                    if (intent!.ChangedProperties.Contains("ownerPersonId") && request.InternalOwnerPersonId is long owner)
                        await PersonFunctionPolicyPersistence.ValidatePersonAsync(_db, owner, ct);
                    return receipt;
                }
            }

            var people = await ResolvePeopleForStructureAsync(normalized, entityId, ct);
            var technicalAccess = await LoadStructureRoleConfigurationTechnicalAccessAsync(normalized, entityId, null, ct);
            var beforeRoleIds = before is not null && IsActive(before.Status) ? technicalAccess.RoleIds : Array.Empty<long>();
            var beforePermissionIds = before is not null && IsActive(before.Status) ? technicalAccess.PermissionIds : Array.Empty<long>();
            var afterHasAccess = before is not null && IsActive(resultingStatus);
            var accessDiff = await BuildTechnicalAccessDiffAsync(
                beforeRoleIds, afterHasAccess ? technicalAccess.RoleIds : Array.Empty<long>(),
                beforePermissionIds, afterHasAccess ? technicalAccess.PermissionIds : Array.Empty<long>(),
                ct);
            var afterSnapshot = BuildStructureSnapshot(normalized, entityId, request, resultingStatus, false);
            await QueueAsync(
                $"Agile{normalized}", entityId, ExecutionQueueTypes.AgileStructureModelApplication,
                before is null
                    ? ExecutionOperationTypes.Create
                    : ResolveUpdateOperation(before.Status, resultingStatus),
                $"Aplicar cambio de {normalized} '{name}'", request.Reason,
                before is null ? "{}" : JsonSerializer.Serialize(BuildStructureSnapshot(before, false)),
                JsonSerializer.Serialize(afterSnapshot), people, ct,
                addedRoles: accessDiff.AddedRoles,
                removedRoles: accessDiff.RemovedRoles,
                addedPermissions: accessDiff.AddedPermissions,
                removedPermissions: accessDiff.RemovedPermissions,
                updateIntent: intent, baseRowVersion: before is null ? null : request.RowVersion,
                operationTypes: before is null ? null : ModelChangeOperations.ForLifecycleUpdate(intent,
                    IsActive(before.Status), IsActive(resultingStatus)));
        }, cancellationToken);

        var model = await GetStructureByInternalIdAsync(normalized, entityId, cancellationToken)
            ?? throw new InvalidOperationException("La estructura se guardó, pero no pudo recuperarse.");
        return local is null ? model : model with { GovernedTask = local };
    }

    public Task DeleteStructureAsync(string kind, Guid id, string? reason, CancellationToken cancellationToken = default)
        => ExecuteModelRegistrationAsync(ct => DeleteStructureCoreAsync(kind, id, reason, ct), cancellationToken);

    private async Task DeleteStructureCoreAsync(
        string kind,
        Guid id,
        string? reason,
        CancellationToken cancellationToken = default
    )
    {
        var normalized = AgileStructureKinds.Normalize(kind);
        var internalId = await ResolveStructureInternalIdAsync(normalized, id, cancellationToken)
            ?? throw new InvalidOperationException("No se encontró la estructura Agile seleccionada.");
        var before = await GetStructureByInternalIdAsync(normalized, internalId, cancellationToken)
            ?? throw new InvalidOperationException("No se encontró la estructura Agile seleccionada.");
        if (before.PendingChangeCount > 0)
        {
            throw new InvalidOperationException("La estructura Agile ya tiene una tarea pendiente. Complete o revierta esa tarea antes de eliminarla.");
        }
        var people = await ResolvePeopleForStructureAsync(normalized, internalId, cancellationToken);

        await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            var dbTransaction = _db.Database.CurrentTransaction?.GetDbTransaction()
                ?? throw new InvalidOperationException("No se pudo iniciar la transacción gobernada de baja de la estructura Agile.");
            if (normalized == AgileStructureKinds.Tribe)
            {
                var squads = await ScalarLongAsync(
                    "SELECT COUNT_BIG(1) FROM sataxis.AgileSquad WHERE TribeId=@id AND IsDeleted=0;",
                    dbTransaction,
                    ct,
                    Params(("@id", internalId)));
                if (squads > 0)
                {
                    throw new InvalidOperationException("Elimine primero los Squads relacionados con la Tribe.");
                }
            }

            var locked = await ScalarLongAsync(
                $"SELECT COUNT_BIG(1) FROM sataxis.{Table(normalized)} WITH (UPDLOCK,HOLDLOCK) WHERE Id=@id AND IsDeleted=0 AND RowVersion=@rowVersion;",
                dbTransaction, ct, Params(("@id", internalId), ("@rowVersion", DecodeRowVersion(before.RowVersion))));
            if (locked == 0)
            {
                throw new InvalidOperationException("La estructura fue modificada por otro administrador. Recargue la ficha antes de eliminarla.");
            }
            var pending = await GovernedCatalogCommand.PendingAsync(_db, "Agile" + normalized, internalId, ct);
            if (pending)
            {
                throw new InvalidOperationException("La estructura Agile tiene una tarea pendiente o fallida. Resuélvala antes de eliminarla.");
            }

            var technicalAccess = await LoadStructureRoleConfigurationTechnicalAccessAsync(normalized, internalId, null, ct);
            var accessDiff = await BuildTechnicalAccessDiffAsync(
                IsActive(before.Status) ? technicalAccess.RoleIds : Array.Empty<long>(), Array.Empty<long>(),
                IsActive(before.Status) ? technicalAccess.PermissionIds : Array.Empty<long>(), Array.Empty<long>(),
                ct);
            await QueueAsync(
                $"Agile{normalized}", internalId, ExecutionQueueTypes.AgileStructureModelApplication, ExecutionOperationTypes.Delete,
                $"Eliminar {normalized} '{before.Name}' y reconciliar accesos", reason,
                JsonSerializer.Serialize(BuildStructureSnapshot(before, false)),
                JsonSerializer.Serialize(BuildStructureSnapshot(before, true)),
                people, ct,
                addedRoles: accessDiff.AddedRoles,
                removedRoles: accessDiff.RemovedRoles,
                addedPermissions: accessDiff.AddedPermissions,
                removedPermissions: accessDiff.RemovedPermissions);
        }, cancellationToken);
    }

    public async Task<AgileTransverseOverview> GetOverviewAsync(
        string? search,
        CancellationToken cancellationToken = default,
        string? status = null,
        int page = 1,
        int pageSize = 10,
        string? kind = null,
        string? sortBy = null,
        string? sortDir = null
    )
    {
        if (_db.Database.IsSqlServer() && _db.Database.CurrentTransaction is null)
            return await SataxisEfTransaction.ExecuteReadOnlyAsync(_db,
                ct => GetOverviewAsync(search, ct, status, page, pageSize, kind, sortBy, sortDir), cancellationToken, IsolationLevel.Snapshot);
        pageSize = Math.Clamp(pageSize <= 0 ? 10 : pageSize, 1, 100);
        var selected = await ReadOverviewKeyPageAsync(search, status, kind, sortBy, sortDir, page, pageSize, cancellationToken);
        var nodes = new Dictionary<string, AgileTransverseNode>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in selected.Keys.GroupBy(key => key.Kind))
        {
            foreach (var window in group.Chunk(100))
            {
                var result = await SearchStructuresPageAsync(group.Key, search, 1, 100, cancellationToken,
                    status: status, rootIds: window.Select(key => key.InternalId).ToArray());
                var parents = window.ToDictionary(key => key.PublicId, key => key.ParentKey);
                foreach (var x in result.Items)
                {
                    var key = $"{x.Kind}:{x.Id}";
                    nodes[key] = new AgileTransverseNode(key, x.Kind, x.Id, x.Code, x.Name, parents[x.Id],
                        x.OwnerName, x.Status, x.MemberCount, x.StructureRoleConfigurationCount, x.PendingChangeCount)
                    { GovernedOperations = x.GovernedOperations, PendingOperations = x.PendingOperations };
                }
            }
        }
        var assignedPeople = await AgileRawSqlStore.ScalarLongAsync(_db, AgileEffectiveAssignmentQuery.MembershipCte
            + "SELECT COUNT(DISTINCT PersonId) FROM EffectiveAgileMembership;", cancellationToken, Params(("@effectiveAt", ReportReadScope.EffectiveAt ?? DateTimeOffset.UtcNow)));
        var structureRoleConfigurations = await AgileRawSqlStore.ScalarLongAsync(_db,
            "SELECT COUNT_BIG(1) FROM sataxis.AgileStructureRoleConfiguration WHERE ISNULL(IsDeleted,0)=0;",
            cancellationToken);
        var pending = await ActiveModelTasks().LongCountAsync(x => x.EntityType.StartsWith("Agile"), cancellationToken);
        var unexpected = await AgileRawSqlStore.ScalarLongAsync(_db,
            "SELECT ISNULL(SUM(UnexpectedTechnicalPermissionCount),0) FROM sataxis.PersonAgileRoleAssignment WHERE IsDeleted=0 AND Status NOT IN(N'Removido',N'Removed');",
            cancellationToken);
        var sod = await AgileRawSqlStore.ScalarLongAsync(_db,
            "SELECT ISNULL(SUM(SoDConflictCount),0) FROM sataxis.PersonAgileRoleAssignment WHERE IsDeleted=0 AND Status NOT IN(N'Removido',N'Removed');",
            cancellationToken);
        return new AgileTransverseOverview(
            selected.Keys.Select(key => nodes[$"{key.Kind}:{key.PublicId}"]).ToArray(),
            selected.Page,
            pageSize,
            selected.Total,
            selected.Active,
            checked((int)assignedPeople),
            checked((int)structureRoleConfigurations),
            checked((int)pending),
            checked((int)unexpected),
            checked((int)sod));
    }

    internal static IReadOnlyList<AgileTransverseNode> FilterOverviewNodesByKind(
        IReadOnlyList<AgileTransverseNode> nodes,
        string? kind)
    {
        if (string.IsNullOrWhiteSpace(kind)) return nodes;

        var matchingKeys = nodes
            .Where(node => string.Equals(node.Kind, kind, StringComparison.OrdinalIgnoreCase))
            .Select(node => node.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (matchingKeys.Count == 0) return [];

        var addedDescendant = true;
        while (addedDescendant)
        {
            addedDescendant = false;
            foreach (var node in nodes)
            {
                if (matchingKeys.Contains(node.Key) || string.IsNullOrWhiteSpace(node.ParentKey)
                    || !matchingKeys.Contains(node.ParentKey)) continue;
                matchingKeys.Add(node.Key);
                addedDescendant = true;
            }
        }

        return nodes.Where(node => matchingKeys.Contains(node.Key)).ToArray();
    }

    internal static IReadOnlyList<AgileTransverseNode> SortOverviewNodes(
        IReadOnlyList<AgileTransverseNode> nodes,
        string? sortBy,
        string? sortDir)
    {
        var descending = string.Equals(sortDir, "desc", StringComparison.OrdinalIgnoreCase);
        if (string.Equals(sortBy, "kind", StringComparison.OrdinalIgnoreCase))
        {
            return (descending
                ? nodes.OrderByDescending(node => AgileStructureKinds.HierarchyOrder(node.Kind))
                : nodes.OrderBy(node => AgileStructureKinds.HierarchyOrder(node.Kind)))
                .ThenBy(node => node.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(node => node.Key, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        Func<AgileTransverseNode, string> selector = sortBy?.Trim().ToLowerInvariant() switch
        {
            "status" => node => node.Status,
            _ => node => node.Name
        };
        return (descending
            ? nodes.OrderByDescending(selector, StringComparer.OrdinalIgnoreCase)
            : nodes.OrderBy(selector, StringComparer.OrdinalIgnoreCase))
            .ThenBy(node => node.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(node => node.Key, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    internal static (IReadOnlyList<AgileTransverseNode> Nodes, int Page, int PageSize, int Total)
        PaginateOverviewNodes(IReadOnlyList<AgileTransverseNode> nodes, int page, int pageSize)
    {
        pageSize = Math.Clamp(pageSize <= 0 ? 10 : pageSize, 1, 100);
        var nodeKeys = nodes.Select(node => node.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var roots = nodes
            .Where(node => string.IsNullOrWhiteSpace(node.ParentKey) || !nodeKeys.Contains(node.ParentKey))
            .ToArray();
        var total = roots.Length;
        var totalPages = Math.Max(1, (int)Math.Ceiling(total / (double)pageSize));
        page = Math.Clamp(page, 1, totalPages);

        var includedKeys = roots
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(node => node.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var addedDescendant = true;
        while (addedDescendant)
        {
            addedDescendant = false;
            foreach (var node in nodes)
            {
                if (includedKeys.Contains(node.Key) || string.IsNullOrWhiteSpace(node.ParentKey)
                    || !includedKeys.Contains(node.ParentKey)) continue;
                includedKeys.Add(node.Key);
                addedDescendant = true;
            }
        }

        return (
            nodes.Where(node => includedKeys.Contains(node.Key)).ToArray(),
            page,
            pageSize,
            total);
    }

    public async Task<PagedResult<AgileRoleCatalogItem>> SearchRolesAsync(
        string? search,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default,
        string? status = null,
        string? sortBy = null,
        string? sortDir = null
    )
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize <= 0 ? 30 : pageSize, 1, 100);
        var term = search?.Trim() ?? string.Empty;
        var normalizedStatus = NormalizeStatusFilter(status);
        var parameters = Params(("@search", term), ("@status", normalizedStatus), ("@offset", (page - 1) * pageSize), ("@take", pageSize));
        const string where = "r.IsDeleted=0 AND (@status=N'' OR r.Status=@status) AND (@search=N'' OR r.Code COLLATE Modern_Spanish_100_CI_AI LIKE N'%' + @search + N'%' OR r.Name COLLATE Modern_Spanish_100_CI_AI LIKE N'%' + @search + N'%' OR r.Description COLLATE Modern_Spanish_100_CI_AI LIKE N'%' + @search + N'%')";
        var direction = string.Equals(sortDir, "desc", StringComparison.OrdinalIgnoreCase) ? "DESC" : "ASC";
        var orderBy = sortBy?.Trim().ToLowerInvariant() switch
        {
            "name" => $"r.Name {direction},r.Code,r.Id",
            "code" => $"r.Code {direction},r.Name,r.Id",
            "structureconfigurationcount" => $"StructureConfigurationCount {direction},r.Name,r.Code,r.Id",
            "assignedpeople" => $"AssignedPeople {direction},r.Name,r.Code,r.Id",
            "status" => $"r.Status {direction},r.Name,r.Code,r.Id",
            _ => "r.Name,r.Code,r.Id"
        };
        var total = await AgileRawSqlStore.ScalarLongAsync(
            _db,
            $"SELECT COUNT_BIG(1) FROM sataxis.AgileRole r WHERE {where};",
            cancellationToken,
            parameters);
        parameters["@effectiveAt"] = ReportReadScope.EffectiveAt ?? DateTimeOffset.UtcNow;
        var rows = await AgileRawSqlStore.QueryAsync(_db, AgileEffectiveAssignmentQuery.WithMemberCounts("AgileRoleId") + $"""
SELECT r.Id InternalId,r.PublicId,r.Code,r.Name,r.Description,r.Status,r.ValidFrom,r.ValidTo,
       (SELECT COUNT(DISTINCT x.TechnicalRoleId) FROM sataxis.AgileStructureRoleConfiguration cr JOIN sataxis.AgileStructureRoleTechnicalRole x ON x.AgileStructureRoleConfigurationId=cr.Id WHERE cr.AgileRoleId=r.Id AND cr.IsDeleted=0) TechnicalRoleCount,
       (SELECT COUNT(DISTINCT x.TechnicalPermissionId) FROM sataxis.AgileStructureRoleConfiguration cr JOIN sataxis.AgileStructureRoleTechnicalPermission x ON x.AgileStructureRoleConfigurationId=cr.Id WHERE cr.AgileRoleId=r.Id AND cr.IsDeleted=0) TechnicalPermissionCount,
       (SELECT COUNT(1) FROM sataxis.AgileStructureRoleConfiguration x WHERE x.AgileRoleId=r.Id AND ISNULL(x.IsDeleted,0)=0) StructureConfigurationCount,
       COALESCE(memberCounts.MemberCount,0) AssignedPeople,
       CAST(0 AS int) PendingChangeCount
FROM sataxis.AgileRole r LEFT JOIN EffectiveAgileMemberCounts memberCounts ON memberCounts.EntityId=r.Id
WHERE {where}
ORDER BY {orderBy} OFFSET @offset ROWS FETCH NEXT @take ROWS ONLY;
""", cancellationToken, parameters);
        var rawItems = rows.Select(row => new AgileRoleCatalogItem(
            ReadGuid(row, "PublicId"), ReadString(row, "Code"), ReadString(row, "Name"), ReadString(row, "Description"),
            ReadString(row, "Status", "Activo"), ReadDate(row, "ValidFrom"), ReadDate(row, "ValidTo"),
            checked((int)ReadLong(row, "TechnicalRoleCount")), checked((int)ReadLong(row, "TechnicalPermissionCount")), checked((int)ReadLong(row, "StructureConfigurationCount")),
            checked((int)ReadLong(row, "AssignedPeople")), checked((int)ReadLong(row, "PendingChangeCount")), ReadLong(row, "InternalId"))).ToArray();
        var governedOperations = await GovernedOperationSummaryQuery.LatestByEntityAsync(
            _db,
            "AgileRole",
            rawItems.ToDictionary(item => item.InternalId, item => item.Id),
            cancellationToken);
        var pendingOperations = await EntityPendingOperationSummaryQuery.VisibleAsync(
            _db, nameof(AgileRole), rawItems.ToDictionary(item => item.InternalId, item => item.Id), governedOperations, cancellationToken);
        var items = rawItems.Select(item =>
        {
            var operations = governedOperations.GetValueOrDefault(item.InternalId) ?? [];
            return item with
            {
                PendingChangeCount = operations.Count(IsActiveGovernedOperation),
                PendingOperations = pendingOperations.GetValueOrDefault(item.InternalId) ?? [],
                GovernedOperations = operations
            };
        }).ToArray();
        return new PagedResult<AgileRoleCatalogItem>(items, checked((int)Math.Min(int.MaxValue, total)), page, pageSize);
    }

    public async Task<long?> ResolveAgileRoleInternalIdAsync(
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        return id == Guid.Empty
            ? null
            : await _db.AgileRoles.IgnoreQueryFilters().AsNoTracking()
                .Where(x => x.PublicId == id && !x.IsDeleted)
                .Select(x => (long?)x.Id)
                .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<GovernedEntityStateDto?> GetAgileRoleOperationStateAsync(
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        var entity = await _db.AgileRoles.IgnoreQueryFilters().AsNoTracking()
            .Where(role => role.PublicId == id && !role.IsDeleted)
            .Select(role => new { role.Id, role.PublicId })
            .SingleOrDefaultAsync(cancellationToken);
        if (entity is null)
        {
            return null;
        }

        var governedOperations = await GovernedOperationSummaryQuery.LatestByEntityAsync(
            _db,
            "AgileRole",
            new Dictionary<long, Guid> { [entity.Id] = entity.PublicId },
            cancellationToken);
        var pendingOperations = await EntityPendingOperationSummaryQuery.VisibleAsync(
            _db, nameof(AgileRole), new Dictionary<long, Guid> { [entity.Id] = entity.PublicId }, governedOperations, cancellationToken);
        return new(entity.PublicId, false, governedOperations.GetValueOrDefault(entity.Id) ?? [])
        { PendingOperations = pendingOperations.GetValueOrDefault(entity.Id) ?? [] };
    }

    public async Task<AgileRoleModelReadModel> SaveRoleModelAsync(Guid? id, SaveAgileRoleModelRequest request, CancellationToken cancellationToken = default)
    {
        var submissionKey = LocalModelChangeCatalog.SubmissionKey(_tasks);
        var model = await ExecuteModelRegistrationAsync(ct => SaveRoleModelCoreAsync(id, request, submissionKey, ct), cancellationToken);
        if (model.GovernedTask is not { ApplicationStatus: ModelChangeRequestStatuses.Accepted } receipt) return model;

        var applied = await LocalDescriptiveModelChange.CompleteAsync(_db, _tasks!, _audit!, receipt, cancellationToken);
        var entity = await _db.AgileRoles.AsNoTracking().SingleAsync(role => role.PublicId == model.Id, cancellationToken);
        var effective = await BuildRoleModelAsync(entity, cancellationToken);
        var state = await GetAgileRoleOperationStateAsync(model.Id, cancellationToken);
        return effective with { GovernedTask = applied, GovernedOperations = state?.GovernedOperations ?? [], PendingOperations = state?.PendingOperations ?? [] };
    }

    private async Task<AgileRoleModelReadModel> SaveRoleModelCoreAsync(
        Guid? id,
        SaveAgileRoleModelRequest request,
        Guid? submissionKey,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);
        AgileModelStatuses.EnsureValid(request.Status);
        var requestedCode = Clean(request.Code);
        var requestedName = Clean(request.Name);
        if (string.IsNullOrWhiteSpace(requestedCode))
        {
            throw new InvalidOperationException("Código interno es obligatorio.");
        }
        if (string.IsNullOrWhiteSpace(requestedName))
        {
            throw new InvalidOperationException("Nombre del Rol Agile es obligatorio.");
        }
        ValidateDates(request.ValidFrom, request.ValidTo);

        AgileRoleModelReadModel? proposed = null;
        await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            AgileRole? entity = null;
            AgileRoleModelReadModel? before = null;
            long? internalId = null;
            if (id.HasValue)
            {
                entity = await _db.AgileRoles.IgnoreQueryFilters()
                    .FirstOrDefaultAsync(x => x.PublicId == id.Value && !x.IsDeleted, ct)
                    ?? throw new InvalidOperationException("No se encontró el Rol Agile seleccionado.");
                internalId = entity.Id;
                var fresh = await _db.AgileRoles.AsNoTracking().SingleAsync(x => x.Id == entity.Id, ct);
                UpdateVersion.RequireMatch(request.RowVersion, fresh.RowVersion);
                UpdateVersion.RequireMatch(request.RowVersion, entity.RowVersion);
                var locked = await AgileRawSqlStore.ScalarLongAsync(_db,
                    "SELECT COUNT_BIG(1) FROM sataxis.AgileRole WITH (UPDLOCK,HOLDLOCK) WHERE Id=@id AND IsDeleted=0 AND RowVersion=@rowVersion;",
                    ct, Params(("@id", internalId.Value), ("@rowVersion", DecodeRowVersion(request.RowVersion))));
                if (locked == 0) throw new ResourceVersionConflictException("El Rol Agile cambió. Recargue la ficha antes de guardar.");
                before = await BuildRoleModelAsync(entity, ct);
                requestedCode = entity.Code;
            }

            var duplicate = await _db.AgileRoles.IgnoreQueryFilters().AsNoTracking()
                .AnyAsync(x => x.Code == requestedCode && (!internalId.HasValue || x.Id != internalId.Value), ct);
            if (duplicate)
            {
                throw new InvalidOperationException("El código del Rol Agile ya fue utilizado y no puede reutilizarse.");
            }

            if (entity is null)
            {
                entity = new AgileRole
                {
                    Code = requestedCode,
                    Name = requestedName,
                    Description = request.Description?.Trim(),
                    Status = "Pendiente",
                    ValidFrom = request.ValidFrom?.ToUniversalTime(),
                    ValidTo = request.ValidTo?.ToUniversalTime()
                };
                _db.AgileRoles.Add(entity);
                await _db.SaveChangesAsync(ct);
            }

            var people = await _db.PersonAgileRoleAssignments.IgnoreQueryFilters().AsNoTracking()
                .Where(x => x.AgileRoleId == entity.Id && !x.IsDeleted && x.PersonId > 0
                    && x.Status != "Removido" && x.Status != "Removed")
                .Select(x => x.PersonId)
                .Distinct()
                .OrderBy(x => x)
                .ToArrayAsync(ct);
            proposed = new AgileRoleModelReadModel(
                entity.PublicId,
                requestedCode,
                requestedName,
                request.Description?.Trim() ?? string.Empty,
                Clean(request.Status, "Activo"),
                request.ValidFrom,
                request.ValidTo,
                people.Length,
                Array.Empty<SATAxis.Application.LaborRoles.TechnicalAccessCatalogItem>(),
                Array.Empty<SATAxis.Application.LaborRoles.TechnicalAccessCatalogItem>(),
                entity.Id) { RowVersion = Convert.ToBase64String(entity.RowVersion) };
            UpdateIntent? intent = null;
            if (before is not null)
            {
                intent = PartialUpdateContract<PutAgileRoleRequest>.Describe(PutAgileRoleRequest.From(before),
                    PutAgileRoleRequest.From(proposed), new JsonSerializerOptions(JsonSerializerDefaults.Web), request.RequestedProperties);
                if (intent.ChangedProperties.Count == 0) { proposed = before; return; }
                await ModelChangeAdmissionGuard.RequireWriteAsync(_db, nameof(AgileRole), entity.Id, ct, intent);
                var pending = await ActiveModelTasks(nameof(AgileRole), entity.Id).AnyAsync(ct);
                if (pending) throw new InvalidOperationException("El Rol Agile ya tiene una tarea activa. Complétela o cancélela antes de registrar otro cambio.");
                if (submissionKey is Guid key && _audit is not null && LocalDescriptiveModelChange.Matches(nameof(AgileRole), intent))
                {
                    var receipt = await LocalDescriptiveModelChange.PrepareAsync(_db, _tasks!, _audit, entity,
                        proposed.Name, proposed.Description, intent, request.Reason, key, ct);
                    proposed = before with { GovernedTask = receipt };
                    return;
                }
            }
            var technicalAccess = await LoadStructureRoleConfigurationTechnicalAccessAsync(null, null, entity.Id, ct);
            var beforeRoleIds = before is not null && IsActive(before.Status) ? technicalAccess.RoleIds : Array.Empty<long>();
            var beforePermissionIds = before is not null && IsActive(before.Status) ? technicalAccess.PermissionIds : Array.Empty<long>();
            var accessDiff = await BuildTechnicalAccessDiffAsync(
                beforeRoleIds, IsActive(proposed.Status) ? technicalAccess.RoleIds : Array.Empty<long>(),
                beforePermissionIds, IsActive(proposed.Status) ? technicalAccess.PermissionIds : Array.Empty<long>(),
                ct);
            await QueueAsync(
                "AgileRole",
                entity.Id,
                ExecutionQueueTypes.AgileRoleModelApplication,
                before is null
                    ? ExecutionOperationTypes.Create
                    : ResolveUpdateOperation(before.Status, proposed.Status),
                $"Aplicar cambio de Rol Agile '{requestedName}'",
                request.Reason,
                before is null ? "{}" : JsonSerializer.Serialize(BuildAgileRoleSnapshot(before)),
                JsonSerializer.Serialize(BuildAgileRoleSnapshot(proposed)),
                people,
                ct,
                addedRoles: accessDiff.AddedRoles,
                removedRoles: accessDiff.RemovedRoles,
                addedPermissions: accessDiff.AddedPermissions,
                removedPermissions: accessDiff.RemovedPermissions,
                updateIntent: intent, baseRowVersion: before is null ? null : request.RowVersion,
                operationTypes: before is null ? null : ModelChangeOperations.ForLifecycleUpdate(intent,
                    IsActive(before.Status), IsActive(proposed.Status)));
            proposed = before ?? await BuildRoleModelAsync(entity, ct);
        }, cancellationToken, IsolationLevel.Serializable);

        var result = proposed ?? throw new InvalidOperationException("No pudo prepararse el cambio gobernado del Rol Agile.");
        var state = await GetAgileRoleOperationStateAsync(result.Id, cancellationToken);
        return result with
        {
            GovernedOperations = state?.GovernedOperations ?? [],
            PendingOperations = state?.PendingOperations ?? []
        };
    }

    public Task DeleteRoleModelAsync(Guid id, string? reason, CancellationToken cancellationToken = default)
        => ExecuteModelRegistrationAsync(ct => DeleteRoleModelCoreAsync(id, reason, ct), cancellationToken);

    private async Task DeleteRoleModelCoreAsync(
        Guid id,
        string? reason,
        CancellationToken cancellationToken = default
    )
    {
        if (id == Guid.Empty)
        {
            throw new InvalidOperationException("Seleccione el Rol Agile que desea eliminar.");
        }

        await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            var entity = await _db.AgileRoles.IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => x.PublicId == id && !x.IsDeleted, ct)
                ?? throw new InvalidOperationException("No se encontró el Rol Agile seleccionado.");
            await AgileRawSqlStore.ScalarLongAsync(_db,
                "SELECT COUNT_BIG(1) FROM sataxis.AgileRole WITH (UPDLOCK,HOLDLOCK) WHERE Id=@id AND IsDeleted=0;",
                ct, Params(("@id", entity.Id)));
            var pending = await GovernedCatalogCommand.PendingAsync(_db, nameof(AgileRole), entity.Id, ct);
            if (pending)
            {
                throw new InvalidOperationException("El Rol Agile tiene una tarea pendiente o fallida. Resuélvala antes de eliminarlo.");
            }

            var before = await BuildRoleModelAsync(entity, ct);
            var people = await _db.PersonAgileRoleAssignments.IgnoreQueryFilters().AsNoTracking()
                .Where(x => x.AgileRoleId == entity.Id && !x.IsDeleted && x.PersonId > 0
                    && x.Status != "Removido" && x.Status != "Removed")
                .Select(x => x.PersonId)
                .Distinct()
                .OrderBy(x => x)
                .ToArrayAsync(ct);
            var technicalAccess = await LoadStructureRoleConfigurationTechnicalAccessAsync(null, null, entity.Id, ct);
            var accessDiff = await BuildTechnicalAccessDiffAsync(
                IsActive(before.Status) ? technicalAccess.RoleIds : Array.Empty<long>(), Array.Empty<long>(),
                IsActive(before.Status) ? technicalAccess.PermissionIds : Array.Empty<long>(), Array.Empty<long>(),
                ct);
            await QueueAsync(
                "AgileRole",
                entity.Id,
                ExecutionQueueTypes.AgileRoleModelApplication,
                ExecutionOperationTypes.Delete,
                $"Eliminar Rol Agile '{entity.Name}' y reconciliar accesos",
                reason,
                JsonSerializer.Serialize(BuildAgileRoleSnapshot(before)),
                JsonSerializer.Serialize(BuildAgileRoleSnapshot(before, removed: true)),
                people,
                ct,
                addedRoles: accessDiff.AddedRoles,
                removedRoles: accessDiff.RemovedRoles,
                addedPermissions: accessDiff.AddedPermissions,
                removedPermissions: accessDiff.RemovedPermissions);
        }, cancellationToken);
    }

    private async Task<AgileRoleModelReadModel> BuildRoleModelAsync(
        AgileRole entity,
        CancellationToken cancellationToken
    )
    {
        var assignmentCount = await _db.PersonAgileRoleAssignments.IgnoreQueryFilters().AsNoTracking()
            .CountAsync(x => x.AgileRoleId == entity.Id && !x.IsDeleted && x.Status != "Removido" && x.Status != "Removed", cancellationToken);
        return new AgileRoleModelReadModel(
            entity.PublicId,
            entity.Code,
            entity.Name,
            entity.Description ?? string.Empty,
            entity.Status,
            entity.ValidFrom,
            entity.ValidTo,
            assignmentCount,
            Array.Empty<SATAxis.Application.LaborRoles.TechnicalAccessCatalogItem>(),
            Array.Empty<SATAxis.Application.LaborRoles.TechnicalAccessCatalogItem>(),
            entity.Id) { RowVersion = Convert.ToBase64String(entity.RowVersion) };
    }

    public async Task<PagedResult<AgileStructureRoleConfigurationItem>> SearchStructureRoleConfigurationsAsync(
        string? structureType,
        Guid? structureId,
        Guid? agileRoleId,
        string? search,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default,
        string? sortBy = null,
        string? sortDir = null,
        string? status = null,
        Guid? configurationId = null
    )
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize <= 0 ? 30 : pageSize, 1, 100);
        var type = string.IsNullOrWhiteSpace(structureType) ? string.Empty : AgileStructureKinds.Normalize(structureType);
        if (structureId.HasValue && string.IsNullOrWhiteSpace(type))
        {
            throw new InvalidOperationException("El tipo de estructura es obligatorio cuando se filtra por una estructura.");
        }
        var internalStructureId = structureId.HasValue
            ? await ResolveStructureInternalIdAsync(type, structureId.Value, cancellationToken)
            : null;
        var internalAgileRoleId = agileRoleId.HasValue
            ? await ResolveAgileRoleInternalIdAsync(agileRoleId.Value, cancellationToken)
            : null;
        if (structureId.HasValue && !internalStructureId.HasValue)
        {
            return new PagedResult<AgileStructureRoleConfigurationItem>(Array.Empty<AgileStructureRoleConfigurationItem>(), 0, Math.Max(1, page), Math.Clamp(pageSize <= 0 ? 30 : pageSize, 1, 100));
        }
        if (agileRoleId.HasValue && !internalAgileRoleId.HasValue)
        {
            return new PagedResult<AgileStructureRoleConfigurationItem>(Array.Empty<AgileStructureRoleConfigurationItem>(), 0, Math.Max(1, page), Math.Clamp(pageSize <= 0 ? 30 : pageSize, 1, 100));
        }
        var term = search?.Trim() ?? string.Empty;
        var normalizedStatus = NormalizeStatusFilter(status);
        const string structureNameSql = AgileEffectiveAssignmentQuery.ConfigurationStructureNameSql;
        // Con una estructura ya fijada, el término debe filtrar los roles de esa estructura.
        var where = $"""
            ISNULL(cr.IsDeleted,0)=0
            AND (@configurationId IS NULL OR cr.PublicId=@configurationId)
            AND (@status=N'' OR cr.Status=@status)
            AND (@type=N'' OR cr.StructureType=@type)
            AND (@structureId=0 OR cr.StructureId=@structureId)
            AND (@agileRoleId=0 OR cr.AgileRoleId=@agileRoleId)
            AND (@search=N'' OR r.Code COLLATE Modern_Spanish_100_CI_AI LIKE N'%' + @search + N'%' OR r.Name COLLATE Modern_Spanish_100_CI_AI LIKE N'%' + @search + N'%'
                OR (@structureId=0 AND ({structureNameSql}) COLLATE Modern_Spanish_100_CI_AI LIKE N'%' + @search + N'%'))
            """;
        var p = Params(("@configurationId", configurationId), ("@type", type), ("@status", normalizedStatus), ("@structureId", internalStructureId ?? 0), ("@agileRoleId", internalAgileRoleId ?? 0), ("@search", term), ("@offset", (page - 1) * pageSize), ("@take", pageSize));
        const string configuredStatusSql = AgileEffectiveAssignmentQuery.ConfigurationDisplayStatusSql;
        const string taskStatusSql = """
CASE task.Status COLLATE Latin1_General_100_BIN2
WHEN N'Queued' THEN N'En cola' WHEN N'Scheduled' THEN N'Programado' WHEN N'Running' THEN N'Ejecutando'
WHEN N'Paused' THEN N'Pausado' WHEN N'Retry' THEN N'Reintento' WHEN N'Completed' THEN N'Finalizado'
WHEN N'Failed' THEN N'Error' WHEN N'Cancelled' THEN N'Cancelado' WHEN N'Rejected' THEN N'Rechazado'
WHEN N'Created' THEN N'Solicitado' WHEN N'PendingApproval' THEN N'Pendiente de aprobación' WHEN N'Approved' THEN N'Aprobado'
WHEN N'PendingExecution' THEN N'Pendiente de ejecución' WHEN N'PendingResolution' THEN N'Pendiente de resolver identidad'
WHEN N'PendingObservation' THEN N'Pendiente de consultar el acceso externo' WHEN N'VerificationPending' THEN N'Pendiente de verificación'
WHEN N'Verified' THEN N'Verificado' WHEN N'Executed' THEN N'Ejecutado' WHEN N'Closed' THEN N'Cerrado'
WHEN N'Deleted' THEN N'Eliminado' WHEN N'Requested' THEN N'Solicitado' WHEN N'Acknowledged' THEN N'Confirmado'
WHEN N'Pending' THEN N'Pendiente' WHEN N'Online' THEN N'En línea' WHEN N'Offline' THEN N'Fuera de línea' WHEN N'Idle' THEN N'Disponible'
ELSE CASE WHEN NULLIF(task.Status,N'') IS NULL THEN N'Pendiente' ELSE CONCAT(N'Estado no reconocido (',task.Status,N')') END END
""";
        var total = await AgileRawSqlStore.ScalarLongAsync(_db, $"SELECT COUNT_BIG(1) FROM sataxis.AgileStructureRoleConfiguration cr JOIN sataxis.AgileRole r ON r.Id=cr.AgileRoleId AND r.IsDeleted=0 WHERE {where};", cancellationToken, p);
        page = Math.Min(page, Math.Max(1, (int)Math.Min(int.MaxValue, Math.Ceiling(total / (double)pageSize))));
        p["@offset"] = (page - 1) * pageSize;
        var direction = string.Equals(sortDir, "desc", StringComparison.OrdinalIgnoreCase) ? "DESC" : "ASC";
        var order = sortBy?.Trim().ToLowerInvariant() switch
        {
            "agilerole" => $"CASE WHEN NULLIF(r.Name,N'') IS NULL THEN 1 ELSE 0 END,r.Name {direction},CASE WHEN NULLIF(r.Code,N'') IS NULL THEN 1 ELSE 0 END,r.Code {direction},cr.Id",
            "structure" => $"CASE WHEN NULLIF({structureNameSql},N'') IS NULL THEN 1 ELSE 0 END,StructureName {direction},CASE WHEN NULLIF(cr.StructureType,N'') IS NULL THEN 1 ELSE 0 END,cr.StructureType {direction},cr.Id",
            "structuretype" => $"CASE WHEN NULLIF(cr.StructureType,N'') IS NULL THEN 1 ELSE 0 END,cr.StructureType {direction},cr.Id",
            "status" => $"CASE WHEN NULLIF({configuredStatusSql},N'') IS NULL THEN 1 ELSE 0 END,{configuredStatusSql} {direction},cr.Id",
            "validfrom" => $"CASE WHEN cr.ValidFrom IS NULL THEN 1 ELSE 0 END,cr.ValidFrom {direction},cr.Id",
            "validto" => $"CASE WHEN cr.ValidTo IS NULL THEN 1 ELSE 0 END,cr.ValidTo {direction},cr.Id",
            "assignedpeople" => $"AssignedPeople {direction},cr.Id",
            "technicalrolecount" => $"TechnicalRoleCount {direction},cr.Id",
            "technicalpermissioncount" => $"TechnicalPermissionCount {direction},cr.Id",
            "task" => $"CASE WHEN task.PublicId IS NULL THEN 1 ELSE 0 END,{taskStatusSql} {direction},cr.Id",
            _ => "StructureName,r.Name,r.Code,cr.Id",
        };
        p["@effectiveAt"] = ReportReadScope.EffectiveAt ?? DateTimeOffset.UtcNow;
        // La tabla sólo presenta cantidades. La composición completa corresponde a
        // la lectura puntual por ID, no a cada fila de una página.
        var roleIdsSql = configurationId.HasValue
            ? "(SELECT STRING_AGG(CONVERT(nvarchar(max),technicalRole.PublicId),N',') FROM sataxis.AgileStructureRoleTechnicalRole x JOIN sataxis.TechnicalRole technicalRole ON technicalRole.Id=x.TechnicalRoleId WHERE x.AgileStructureRoleConfigurationId=cr.Id)"
            : "CAST(NULL AS nvarchar(max))";
        var permissionIdsSql = configurationId.HasValue
            ? "(SELECT STRING_AGG(CONVERT(nvarchar(max),technicalPermission.PublicId),N',') FROM sataxis.AgileStructureRoleTechnicalPermission x JOIN sataxis.TechnicalPermission technicalPermission ON technicalPermission.Id=x.TechnicalPermissionId WHERE x.AgileStructureRoleConfigurationId=cr.Id)"
            : "CAST(NULL AS nvarchar(max))";
        var rows = await AgileRawSqlStore.QueryAsync(_db, AgileEffectiveAssignmentQuery.WithMemberCounts("ConfigurationId") + $"""
SELECT cr.Id InternalId,cr.PublicId Id,r.PublicId AgileRoleId,r.Code AgileRoleCode,r.Name AgileRoleName,cr.StructureType StructureType,
       CASE cr.StructureType WHEN N'Tribe' THEN (SELECT PublicId FROM sataxis.AgileTribe WHERE Id=cr.StructureId)
            WHEN N'Squad' THEN (SELECT PublicId FROM sataxis.AgileSquad WHERE Id=cr.StructureId)
            WHEN N'Chapter' THEN (SELECT PublicId FROM sataxis.AgileChapter WHERE Id=cr.StructureId)
            WHEN N'Guild' THEN (SELECT PublicId FROM sataxis.AgileGuild WHERE Id=cr.StructureId) END StructureId,
       {structureNameSql} StructureName,
       cr.ValidFrom,cr.ValidTo,cr.RowVersion,COALESCE({configuredStatusSql},N'Activo') Status,
       (SELECT COUNT(*) FROM sataxis.AgileStructureRoleTechnicalRole x JOIN sataxis.TechnicalRole technicalRole ON technicalRole.Id=x.TechnicalRoleId WHERE x.AgileStructureRoleConfigurationId=cr.Id) TechnicalRoleCount,
       (SELECT COUNT(*) FROM sataxis.AgileStructureRoleTechnicalPermission x JOIN sataxis.TechnicalPermission technicalPermission ON technicalPermission.Id=x.TechnicalPermissionId WHERE x.AgileStructureRoleConfigurationId=cr.Id) TechnicalPermissionCount,
       {roleIdsSql} TechnicalRoleIds,
       {permissionIdsSql} TechnicalPermissionIds,
       COALESCE(memberCounts.MemberCount,0) AssignedPeople,
       task.PublicId ExecutionQueueItemId,COALESCE(task.Status,N'') ExecutionQueueItemStatus
FROM sataxis.AgileStructureRoleConfiguration cr JOIN sataxis.AgileRole r ON r.Id=cr.AgileRoleId AND r.IsDeleted=0
LEFT JOIN EffectiveAgileMemberCounts memberCounts ON memberCounts.EntityId=cr.Id
LEFT JOIN sataxis.ExecutionQueueItem task {(ReportReadScope.IsActive ? "" : "WITH (READCOMMITTED)")} ON task.Id=cr.ExecutionQueueItemId AND task.IsDeleted=0
LEFT JOIN sataxis.AccessChangeEntitySnapshot snapshot ON snapshot.ExecutionQueueItemId=task.Id
    AND snapshot.EntityType=N'AgileStructureRoleConfiguration' AND snapshot.EntityId=cr.Id AND snapshot.IsDeleted=0
WHERE {where}
ORDER BY {order} OFFSET @offset ROWS FETCH NEXT @take ROWS ONLY;
""", cancellationToken, p);
        var rawItems = rows.Select(MapStructureRoleConfiguration).ToArray();
        var governedOperations = await GovernedOperationSummaryQuery.LatestByEntityAsync(
            _db,
            "AgileStructureRoleConfiguration",
            rawItems.ToDictionary(item => item.InternalId, item => item.Id),
            cancellationToken);
        var pendingOperations = await EntityPendingOperationSummaryQuery.VisibleAsync(
            _db, nameof(AgileStructureRoleConfiguration), rawItems.ToDictionary(item => item.InternalId, item => item.Id), governedOperations, cancellationToken);
        var items = rawItems.Select(item =>
        {
            var operations = governedOperations.GetValueOrDefault(item.InternalId) ?? [];
            var operation = operations.FirstOrDefault();
            return item with
            {
                ExecutionQueueItemId = operation?.TaskId,
                ExecutionQueueItemStatus = operation?.Status ?? string.Empty,
                PendingOperations = pendingOperations.GetValueOrDefault(item.InternalId) ?? [],
                GovernedOperations = operations
            };
        }).ToArray();
        return new PagedResult<AgileStructureRoleConfigurationItem>(items, checked((int)Math.Min(int.MaxValue, total)), page, pageSize);
    }

    public Task<AgileStructureRoleConfigurationItem> AddStructureRoleConfigurationAsync(
        SaveAgileStructureRoleConfigurationRequest request,
        CancellationToken cancellationToken = default
    ) => SaveStructureRoleConfigurationAsync(null, request, cancellationToken);

    public Task<AgileStructureRoleConfigurationItem> UpdateStructureRoleConfigurationAsync(
        Guid id,
        SaveAgileStructureRoleConfigurationRequest request,
        CancellationToken cancellationToken = default
    ) => SaveStructureRoleConfigurationAsync(id, request, cancellationToken);

    private Task<AgileStructureRoleConfigurationItem> SaveStructureRoleConfigurationAsync(Guid? expectedId,
        SaveAgileStructureRoleConfigurationRequest request, CancellationToken cancellationToken)
        => ExecuteModelRegistrationAsync(ct => SaveStructureRoleConfigurationCoreAsync(expectedId, request, ct), cancellationToken);

    private async Task<AgileStructureRoleConfigurationItem> SaveStructureRoleConfigurationCoreAsync(
        Guid? expectedId,
        SaveAgileStructureRoleConfigurationRequest request,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(request);
        var type = AgileStructureKinds.Normalize(request.StructureType);
        var desiredStatus = NormalizeStructureRoleConfigurationStatus(request.Status);
        request = request with { Status = desiredStatus };
        request = await ResolveStructureRoleConfigurationRequestAsync(type, request, cancellationToken);
        if (request.InternalStructureId <= 0 || request.InternalAgileRoleId <= 0)
        {
            throw new InvalidOperationException("La estructura y el Rol Agile son obligatorios.");
        }
        ValidateDates(request.ValidFrom, request.ValidTo);
        var technicalRoleIds = request.InternalTechnicalRoleIds;
        var technicalPermissionIds = request.InternalTechnicalPermissionIds;
        var structureIds = RoleStructureIds(type, request.InternalStructureId);
        long? expectedInternalId = expectedId.HasValue
            ? await _db.AgileStructureRoleConfigurations.IgnoreQueryFilters().AsNoTracking()
                .Where(x => x.PublicId == expectedId.Value && !x.IsDeleted)
                .Select(x => (long?)x.Id)
                .SingleOrDefaultAsync(cancellationToken)
                ?? throw new InvalidOperationException("No se encontró la configuración del Rol Agile en la estructura.")
            : null;

        long id = 0;
        await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            var desiredIsActive = IsActive(desiredStatus);
            if (desiredIsActive && !await StructureExistsAsync(type, request.InternalStructureId, ct, includeInactive: true))
                throw new InvalidOperationException("La estructura seleccionada no está disponible para configurar Roles Agile.");
            if (desiredIsActive && await AgileRawSqlStore.ScalarLongAsync(_db, "SELECT COUNT_BIG(1) FROM sataxis.AgileRole WHERE Id=@id AND IsDeleted=0 AND Status IN(N'Activo',N'Active');", ct, Params(("@id", request.InternalAgileRoleId))) == 0)
                throw new InvalidOperationException("El Rol Agile seleccionado no existe o no está activo.");
            await EnsureNoPendingStructureRoleConfigurationParentChangeAsync(type, request.InternalStructureId, request.InternalAgileRoleId, ct);
            var existing = await AgileRawSqlStore.ScalarLongAsync(_db,
                "SELECT TOP(1) Id FROM sataxis.AgileStructureRoleConfiguration WITH (UPDLOCK,HOLDLOCK) WHERE StructureType=@type AND StructureId=@structureId AND AgileRoleId=@agileRoleId AND IsDeleted=0 ORDER BY Id DESC;",
                ct, Params(("@type", type), ("@structureId", request.InternalStructureId), ("@agileRoleId", request.InternalAgileRoleId)));
            if (!expectedInternalId.HasValue && existing > 0)
                throw new ResourceVersionConflictException(
                    "La relación entre la estructura y el Rol Agile ya está configurada. Edite la configuración existente.");
            if (expectedInternalId.HasValue && existing != expectedInternalId.Value)
                throw new InvalidOperationException("La configuración indicada no corresponde con la estructura y el Rol Agile enviados.");
            var before = existing > 0 ? await LoadStructureRoleConfigurationSnapshotAsync(existing, ct) : null;
            if (before is not null)
            {
                UpdateVersion.RequireMatch(request.RowVersion, (byte[])before["RowVersion"]!);
                await EnsureNoPendingStructureRoleConfigurationChangeAsync(before, ct);
            }
            else if (!string.IsNullOrWhiteSpace(request.RowVersion))
                throw new ResourceVersionConflictException("La configuración seleccionada ya no existe. Volver a cargar sus datos.");
            var existingIsActive = before is not null && !ReadBoolean(before, "IsDeleted") && IsActive(ReadString(before, "Status"));
            var desiredTechnicalRoleIds = technicalRoleIds ?? (before is null ? Array.Empty<long>() : ReadLongList(before, "TechnicalRoleIds").ToArray());
            var desiredTechnicalPermissionIds = technicalPermissionIds ?? (before is null ? Array.Empty<long>() : ReadLongList(before, "TechnicalPermissionIds").ToArray());
            var effectiveBeforeRoleIds = existingIsActive ? ReadLongList(before!, "TechnicalRoleIds") : Array.Empty<long>();
            var effectiveBeforePermissionIds = existingIsActive ? ReadLongList(before!, "TechnicalPermissionIds") : Array.Empty<long>();
            var effectiveAfterRoleIds = desiredIsActive ? desiredTechnicalRoleIds : Array.Empty<long>();
            var effectiveAfterPermissionIds = desiredIsActive ? desiredTechnicalPermissionIds : Array.Empty<long>();
            if (desiredIsActive && (await _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters().CountAsync(x => desiredTechnicalRoleIds.Contains(x.Id) && !x.IsDeleted, ct) != desiredTechnicalRoleIds.Count
                || await _db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters().CountAsync(x => desiredTechnicalPermissionIds.Contains(x.Id) && !x.IsDeleted, ct) != desiredTechnicalPermissionIds.Count))
                throw new InvalidOperationException("Un Rol o Permiso Técnico seleccionado ya no existe.");
            if (desiredIsActive)
                await ValidateTechnicalAccessAsync(
                    existingIsActive ? desiredTechnicalRoleIds.Except(effectiveBeforeRoleIds).ToArray() : desiredTechnicalRoleIds,
                    existingIsActive ? desiredTechnicalPermissionIds.Except(effectiveBeforePermissionIds).ToArray() : desiredTechnicalPermissionIds,
                    ct);
            var hasTechnicalChange = before is not null
                && (!ReadLongList(before, "TechnicalRoleIds").ToHashSet().SetEquals(desiredTechnicalRoleIds)
                    || !ReadLongList(before, "TechnicalPermissionIds").ToHashSet().SetEquals(desiredTechnicalPermissionIds));
            var operationTypes = before is null ? null : ModelChangeOperations.ForChanges(
                ReadDate(before, "ValidFrom") != request.ValidFrom?.ToUniversalTime()
                    || ReadDate(before, "ValidTo") != request.ValidTo?.ToUniversalTime(),
                hasTechnicalChange, existingIsActive != desiredIsActive, desiredIsActive ? "Active" : "Inactive");
            var required = before is null && (desiredTechnicalRoleIds.Count > 0 || desiredTechnicalPermissionIds.Count > 0)
                ? await CatalogResourcePermissions.RequireAsync(_permissions, nameof(AgileRole),
                    ["AssignStructureRole", ExecutionOperationTypes.ChangeTechnicalComposition], ct)
                : null;
            if (before is not null && existingIsActive == desiredIsActive
                && ReadDate(before, "ValidFrom") == request.ValidFrom?.ToUniversalTime()
                && ReadDate(before!, "ValidTo") == request.ValidTo?.ToUniversalTime()
                && ReadLongList(before, "TechnicalRoleIds").Order().SequenceEqual(desiredTechnicalRoleIds.Order())
                && ReadLongList(before, "TechnicalPermissionIds").Order().SequenceEqual(desiredTechnicalPermissionIds.Order()))
            {
                id = existing;
                return;
            }
            if (existing > 0) id = existing;
            else
            {
                id = await AgileRawSqlStore.ScalarLongAsync(_db,
                    "INSERT INTO sataxis.AgileStructureRoleConfiguration(StructureType,TribeId,SquadId,ChapterId,GuildId,AgileRoleId,ValidFrom,ValidTo,Status,IsDeleted,UpdatedAt) VALUES(@type,@tribeId,@squadId,@chapterId,@guildId,@agileRoleId,@from,@to,N'Pendiente',0,SYSDATETIMEOFFSET()); SELECT CONVERT(bigint,SCOPE_IDENTITY());",
                    ct, Params(("@type", type), ("@tribeId", structureIds.TribeId), ("@squadId", structureIds.SquadId), ("@chapterId", structureIds.ChapterId), ("@guildId", structureIds.GuildId), ("@agileRoleId", request.InternalAgileRoleId), ("@from", request.ValidFrom?.ToUniversalTime()), ("@to", request.ValidTo?.ToUniversalTime())));
                await SyncTechnicalAccessAsync(id, desiredTechnicalRoleIds, desiredTechnicalPermissionIds, ct);
            }
            var after = BuildStructureRoleConfigurationSnapshot(
                id, type, request.InternalStructureId, request.InternalAgileRoleId, structureIds,
                request.ValidFrom, request.ValidTo, desiredStatus, desiredTechnicalRoleIds, desiredTechnicalPermissionIds, removed: false);
            var people = await ResolvePeopleForStructureRoleConfigurationAsync(type, request.InternalStructureId, request.InternalAgileRoleId, ct);
            var accessDiff = await BuildTechnicalAccessDiffAsync(
                effectiveBeforeRoleIds, effectiveAfterRoleIds,
                effectiveBeforePermissionIds, effectiveAfterPermissionIds,
                ct);
            var operationType = ResolveStructureRoleConfigurationOperationType(
                before is not null, before is null ? null : ReadString(before, "Status"), desiredStatus, hasTechnicalChange);
            var executionQueueItem = await QueueAsync("AgileStructureRoleConfiguration", id, ExecutionQueueTypes.AgileStructureModelApplication, operationType,
                "Aplicar configuración del Rol Agile en la estructura", request.Reason,
                before is null ? "{}" : JsonSerializer.Serialize(BuildStructureRoleConfigurationSnapshot(before)),
                JsonSerializer.Serialize(after), people, ct,
                addedRoles: accessDiff.AddedRoles,
                removedRoles: accessDiff.RemovedRoles,
                addedPermissions: accessDiff.AddedPermissions,
                removedPermissions: accessDiff.RemovedPermissions,
                baseRowVersion: request.RowVersion, operationTypes: operationTypes, requiredPermissions: required);
            await AgileRawSqlStore.ExecuteAsync(_db,
                "UPDATE sataxis.AgileStructureRoleConfiguration SET ExecutionQueueItemId=@taskId,UpdatedAt=SYSDATETIMEOFFSET() WHERE Id=@id;",
                ct, Params(("@id", id), ("@taskId", executionQueueItem.InternalId)));
            await GovernedCommandApplicationCheckpoint.CaptureAsync<AgileStructureRoleConfiguration>(_db, executionQueueItem.InternalId, id, ct);
        }, cancellationToken, IsolationLevel.Serializable);
        var publicId = await _db.AgileStructureRoleConfigurations.AsNoTracking().IgnoreQueryFilters()
            .Where(configuration => configuration.Id == id).Select(configuration => configuration.PublicId).SingleAsync(cancellationToken);
        var result = await SearchStructureRoleConfigurationsAsync(
            type,
            request.StructureId,
            request.AgileRoleId,
            null,
            1,
            1,
            cancellationToken,
            configurationId: publicId);
        return result.Items.First(x => x.InternalId == id);
    }

    private static string ResolveStructureRoleConfigurationOperationType(
        bool configurationExists,
        string? previousStatus,
        string resultingStatus,
        bool hasTechnicalChange
    )
    {
        if (configurationExists && IsActive(previousStatus) != IsActive(resultingStatus))
            return IsActive(resultingStatus) ? ExecutionOperationTypes.Activate : ExecutionOperationTypes.Deactivate;
        if (!configurationExists) return ExecutionOperationTypes.AssignRelation;
        return hasTechnicalChange
            ? ExecutionOperationTypes.ChangeTechnicalComposition
            : ExecutionOperationTypes.UpdateAttributes;
    }

    public Task RemoveStructureRoleConfigurationAsync(Guid id, string? reason, CancellationToken cancellationToken = default, string? rowVersion = null)
        => ExecuteModelRegistrationAsync(ct => RemoveStructureRoleConfigurationCoreAsync(id, reason, ct, rowVersion), cancellationToken);

    private async Task RemoveStructureRoleConfigurationCoreAsync(
        Guid id,
        string? reason,
        CancellationToken cancellationToken = default,
        string? rowVersion = null
    )
    {
        var internalId = await _db.AgileStructureRoleConfigurations.IgnoreQueryFilters().AsNoTracking()
            .Where(x => x.PublicId == id && !x.IsDeleted)
            .Select(x => (long?)x.Id)
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new InvalidOperationException("No se encontró la habilitación del Rol Agile.");
        await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await AgileRawSqlStore.ScalarLongAsync(_db,
                "SELECT COUNT_BIG(1) FROM sataxis.AgileStructureRoleConfiguration WITH (UPDLOCK,HOLDLOCK) WHERE Id=@id;",
                ct, Params(("@id", internalId)));
            var before = await LoadStructureRoleConfigurationSnapshotAsync(internalId, ct);
            if (before is null || ReadBoolean(before, "IsDeleted"))
            {
                throw new InvalidOperationException("No se encontró la habilitación del Rol Agile.");
            }
            UpdateVersion.RequireMatch(rowVersion, (byte[])before["RowVersion"]!);
            if (await GovernedCatalogCommand.PendingAsync(_db, nameof(AgileStructureRoleConfiguration), internalId, ct))
                throw new InvalidOperationException("La configuración del Rol Agile tiene una tarea pendiente o fallida. Resuélvala antes de retirarla.");
            var type = ReadString(before, "StructureType");
            var structureId = ReadLong(before, "StructureId");
            var agileRoleId = ReadLong(before, "AgileRoleId");
            var people = await ResolvePeopleForStructureRoleConfigurationAsync(type, structureId, agileRoleId, ct);
            var structureIds = RoleStructureIds(type, structureId);
            var after = BuildStructureRoleConfigurationSnapshot(
                internalId, type, structureId, agileRoleId, structureIds,
                ReadDate(before, "ValidFrom"), ReadDate(before, "ValidTo"),
                ReadString(before, "Status"),
                ReadLongList(before, "TechnicalRoleIds"), ReadLongList(before, "TechnicalPermissionIds"), removed: true);
            var accessDiff = await BuildTechnicalAccessDiffAsync(
                ReadLongList(before, "TechnicalRoleIds"), Array.Empty<long>(),
                ReadLongList(before, "TechnicalPermissionIds"), Array.Empty<long>(),
                ct);
            var executionQueueItem = await QueueAsync("AgileStructureRoleConfiguration", internalId, ExecutionQueueTypes.AgileStructureModelApplication, ExecutionOperationTypes.RemoveRelation,
                "Retirar configuración del Rol Agile en la estructura", reason,
                JsonSerializer.Serialize(BuildStructureRoleConfigurationSnapshot(before)), JsonSerializer.Serialize(after), people, ct,
                addedRoles: accessDiff.AddedRoles,
                removedRoles: accessDiff.RemovedRoles,
                addedPermissions: accessDiff.AddedPermissions,
                removedPermissions: accessDiff.RemovedPermissions,
                baseRowVersion: rowVersion);
            await AgileRawSqlStore.ExecuteAsync(_db,
                "UPDATE sataxis.AgileStructureRoleConfiguration SET ExecutionQueueItemId=@taskId,UpdatedAt=SYSDATETIMEOFFSET() WHERE Id=@id;",
                ct, Params(("@id", internalId), ("@taskId", executionQueueItem.InternalId)));
            await GovernedCommandApplicationCheckpoint.CaptureAsync<AgileStructureRoleConfiguration>(_db, executionQueueItem.InternalId, internalId, ct);
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private static object BuildStructureSnapshot(
        string kind,
        long id,
        SaveAgileStructureRequest request,
        string status,
        bool removed
    )
    {
        var normalized = AgileStructureKinds.Normalize(kind);
        return new
        {
            InternalId = id,
            Kind = normalized,
            Code = request.Code.Trim(),
            Name = request.Name.Trim(),
            Description = normalized == AgileStructureKinds.Squad ? string.Empty : Clean(request.Description),
            Objective = normalized == AgileStructureKinds.Squad ? Clean(request.Objective) : string.Empty,
            BusinessProcessIds = normalized == AgileStructureKinds.Tribe ? request.InternalBusinessProcessIds : Array.Empty<long>(),
            Status = removed ? "Eliminado" : status,
            ValidFrom = SupportsStructureValidity(normalized) ? SnapshotDate(request.ValidFrom) : null,
            ValidTo = SupportsStructureValidity(normalized) ? SnapshotDate(request.ValidTo) : null,
            TribeId = normalized == AgileStructureKinds.Squad ? request.InternalTribeId : null,
            OwnerPersonId = normalized == AgileStructureKinds.Squad ? null : request.InternalOwnerPersonId,
            ProductOwnerPersonId = normalized == AgileStructureKinds.Squad ? request.InternalProductOwnerPersonId : null,
            TechnicalLeadPersonId = normalized == AgileStructureKinds.Squad ? request.InternalTechnicalLeadPersonId : null,
            FunctionalOwnerPersonId = normalized == AgileStructureKinds.Squad ? request.InternalFunctionalOwnerPersonId : null,
            SponsorOrganizationUnitId = normalized == AgileStructureKinds.Tribe ? request.InternalSponsorOrganizationUnitId : null,
            IsDeleted = removed
        };
    }

    private static object BuildStructureSnapshot(
        AgileStructureModel model,
        bool removed
    )
    {
        var normalized = AgileStructureKinds.Normalize(model.Kind);
        return new
        {
            InternalId = model.InternalId,
            Kind = normalized,
            model.Code,
            model.Name,
            Description = normalized == AgileStructureKinds.Squad ? string.Empty : model.Description,
            Objective = normalized == AgileStructureKinds.Squad ? model.Objective : string.Empty,
            BusinessProcessIds = normalized == AgileStructureKinds.Tribe ? model.InternalBusinessProcessIds : Array.Empty<long>(),
            Status = removed ? "Eliminado" : model.Status,
            ValidFrom = SupportsStructureValidity(normalized) ? SnapshotDate(model.ValidFrom) : null,
            ValidTo = SupportsStructureValidity(normalized) ? SnapshotDate(model.ValidTo) : null,
            TribeId = normalized == AgileStructureKinds.Squad ? model.InternalTribeId : null,
            OwnerPersonId = normalized == AgileStructureKinds.Squad ? null : model.InternalOwnerPersonId,
            ProductOwnerPersonId = normalized == AgileStructureKinds.Squad ? model.InternalProductOwnerPersonId : null,
            TechnicalLeadPersonId = normalized == AgileStructureKinds.Squad ? model.InternalTechnicalLeadPersonId : null,
            FunctionalOwnerPersonId = normalized == AgileStructureKinds.Squad ? model.InternalFunctionalOwnerPersonId : null,
            SponsorOrganizationUnitId = normalized == AgileStructureKinds.Tribe ? model.InternalSponsorOrganizationUnitId : null,
            IsDeleted = removed
        };
    }

    private static object BuildAgileRoleSnapshot(
        AgileRoleModelReadModel model,
        bool removed = false
    )
    {
        return new
        {
            InternalId = model.InternalId,
            model.Code,
            model.Name,
            model.Description,
            Status = removed ? "Retirado" : model.Status,
            ValidFrom = SnapshotDate(model.ValidFrom),
            ValidTo = SnapshotDate(model.ValidTo),
            IsDeleted = removed
        };
    }

    private static object BuildStructureRoleConfigurationSnapshot(
        long id,
        string type,
        long structureId,
        long agileRoleId,
        (long? TribeId, long? SquadId, long? ChapterId, long? GuildId) structureIds,
        DateTimeOffset? validFrom,
        DateTimeOffset? validTo,
        string status,
        IReadOnlyCollection<long> technicalRoleIds,
        IReadOnlyCollection<long> technicalPermissionIds,
        bool removed
    )
    {
        return new
        {
            Id = id,
            StructureType = type,
            StructureId = structureId,
            structureIds.TribeId,
            structureIds.SquadId,
            structureIds.ChapterId,
            structureIds.GuildId,
            AgileRoleId = agileRoleId,
            ValidFrom = SnapshotDate(validFrom),
            ValidTo = SnapshotDate(validTo),
            Status = removed ? "Retirado" : NormalizeStructureRoleConfigurationStatus(status),
            IsDeleted = removed,
            TechnicalRoleIds = technicalRoleIds.Distinct().OrderBy(x => x).ToArray(),
            TechnicalPermissionIds = technicalPermissionIds.Distinct().OrderBy(x => x).ToArray()
        };
    }

    private static object BuildStructureRoleConfigurationSnapshot(
        IReadOnlyDictionary<string, object?> snapshot
    )
    {
        var type = AgileStructureKinds.Normalize(ReadString(snapshot, "StructureType"));
        var structureId = ReadLong(snapshot, "StructureId");
        var status = ReadString(snapshot, "Status");
        var removed = ReadBoolean(snapshot, "IsDeleted")
            || status.Equals("Retirado", StringComparison.OrdinalIgnoreCase);
        return BuildStructureRoleConfigurationSnapshot(
            ReadLong(snapshot, "Id"),
            type,
            structureId,
            ReadLong(snapshot, "AgileRoleId"),
            (
                ReadNullableLong(snapshot, "TribeId"),
                ReadNullableLong(snapshot, "SquadId"),
                ReadNullableLong(snapshot, "ChapterId"),
                ReadNullableLong(snapshot, "GuildId")),
            ReadDate(snapshot, "ValidFrom"),
            ReadDate(snapshot, "ValidTo"),
            ReadString(snapshot, "Status"),
            ReadLongList(snapshot, "TechnicalRoleIds"),
            ReadLongList(snapshot, "TechnicalPermissionIds"),
            removed);
    }

    private static object BuildPersonAgileRoleAssignmentSnapshot(
        long id,
        long personId,
        string structureType,
        long? tribeId,
        long? squadId,
        long? chapterId,
        long? guildId,
        long agileRoleId,
        string assignmentMode,
        DateTimeOffset? validFrom,
        DateTimeOffset? validTo,
        string status
    )
    {
        return new
        {
            Id = id,
            PersonId = personId,
            StructureType = AgileStructureKinds.Normalize(structureType),
            TribeId = tribeId,
            SquadId = squadId,
            ChapterId = chapterId,
            GuildId = guildId,
            AgileRoleId = agileRoleId,
            AssignmentMode = assignmentMode,
            ValidFrom = SnapshotDate(validFrom),
            ValidTo = SnapshotDate(validTo),
            Status = status,
            IsDeleted = status.Equals("Removido", StringComparison.OrdinalIgnoreCase)
                        || status.Equals("Removed", StringComparison.OrdinalIgnoreCase)
        };
    }

    private static object BuildPersonAgileRoleAssignmentSnapshot(
        IReadOnlyDictionary<string, object?> snapshot,
        string? status = null
    )
    {
        return BuildPersonAgileRoleAssignmentSnapshot(
            ReadLong(snapshot, "Id"),
            ReadLong(snapshot, "PersonId"),
            ReadString(snapshot, "StructureType"),
            ReadNullableLong(snapshot, "TribeId"),
            ReadNullableLong(snapshot, "SquadId"),
            ReadNullableLong(snapshot, "ChapterId"),
            ReadNullableLong(snapshot, "GuildId"),
            ReadLong(snapshot, "AgileRoleId"),
            ReadString(snapshot, "AssignmentMode", "Permanente"),
            ReadDate(snapshot, "StartDate"),
            ReadDate(snapshot, "EndDate"),
            status ?? ReadString(snapshot, "Status"));
    }

    private static string? SnapshotDate(
        DateTimeOffset? value
    )
    {
        return value?.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
    }

    private async Task<IReadOnlyDictionary<string, object?>?> LoadStructureRoleConfigurationSnapshotAsync(
        long id,
        CancellationToken cancellationToken
    )
    {
        var rows = await AgileRawSqlStore.QueryAsync(_db, """
SELECT TOP(1) cr.Id,cr.StructureType,cr.StructureId,cr.TribeId,cr.SquadId,cr.ChapterId,cr.GuildId,cr.AgileRoleId,
       cr.ValidFrom,cr.ValidTo,cr.RowVersion,cr.Status,cr.IsDeleted,cr.DeletedAt,cr.ExecutionQueueItemId,
       (SELECT STRING_AGG(CONVERT(nvarchar(max),x.TechnicalRoleId),N',') FROM sataxis.AgileStructureRoleTechnicalRole x WHERE x.AgileStructureRoleConfigurationId=cr.Id) TechnicalRoleIds,
       (SELECT STRING_AGG(CONVERT(nvarchar(max),x.TechnicalPermissionId),N',') FROM sataxis.AgileStructureRoleTechnicalPermission x WHERE x.AgileStructureRoleConfigurationId=cr.Id) TechnicalPermissionIds
FROM sataxis.AgileStructureRoleConfiguration cr WHERE cr.Id=@id;
""", cancellationToken, Params(("@id", id)));
        return rows.Count == 0 ? null : rows[0];
    }

    private async Task EnsureNoPendingStructureRoleConfigurationChangeAsync(
        IReadOnlyDictionary<string, object?> snapshot,
        CancellationToken cancellationToken
    )
    {
        var executionQueueItemId = ReadNullableLong(snapshot, "ExecutionQueueItemId");
        if (!executionQueueItemId.HasValue)
        {
            return;
        }
        var pending = await ActiveModelTasks().AnyAsync(x => x.Id == executionQueueItemId.Value, cancellationToken);
        if (pending)
        {
            throw new InvalidOperationException("La configuración del Rol Agile en la estructura ya tiene una tarea activa. Complétela o cancélela antes de registrar otro cambio.");
        }
    }

    private async Task EnsureNoPendingStructureRoleConfigurationParentChangeAsync(
        string structureType,
        long structureId,
        long agileRoleId,
        CancellationToken cancellationToken
    )
    {
        await AgileRawSqlStore.ScalarLongAsync(_db,
            $"SELECT TOP(1) Id FROM sataxis.{Table(structureType)} WITH (UPDLOCK,HOLDLOCK) WHERE Id=@id AND IsDeleted=0;",
            cancellationToken, Params(("@id", structureId)));
        await AgileRawSqlStore.ScalarLongAsync(_db,
            "SELECT TOP(1) Id FROM sataxis.AgileRole WITH (UPDLOCK,HOLDLOCK) WHERE Id=@id AND IsDeleted=0;",
            cancellationToken, Params(("@id", agileRoleId)));
        var entityType = "Agile" + structureType;
        var pending = await ActiveModelTasks(entityType, structureId).AnyAsync(cancellationToken)
            || await ActiveModelTasks(nameof(AgileRole), agileRoleId).AnyAsync(cancellationToken);
        if (pending)
        {
            throw new InvalidOperationException("La estructura o el Rol Agile tiene una tarea activa. Complétela o cancélela antes de modificar la relación.");
        }
    }

    private async Task ValidateTechnicalAccessAsync(
        IReadOnlyCollection<long>? technicalRoleIds,
        IReadOnlyCollection<long>? technicalPermissionIds,
        CancellationToken cancellationToken
    )
    {
        if (technicalRoleIds is not null && technicalRoleIds.Count > 0)
        {
            var validRoles = await _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
                .CountAsync(x => technicalRoleIds.Contains(x.Id) && !x.IsDeleted
                    && (x.Status == "Activo" || x.Status == "Active" || x.Status == "")
                    && (x.MaterializationMode == TechnicalRoleMaterializationModes.LogicalContainer
                    || (x.MaterializationMode == TechnicalRoleMaterializationModes.PlatformEntitlement
                    && _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters().Any(application =>
                        application.Id == x.BusinessApplicationId && !application.IsDeleted
                        && application.Status == "Active")
                    && _db.Connectors.AsNoTracking().IgnoreQueryFilters().Any(connector =>
                        connector.Id == x.ConnectorId && connector.TechnicalConnectionId > 0 && !connector.IsDeleted
                        && (connector.Status == "Activo" || connector.Status == "Active" || connector.Status == "")
                        && _db.TechnicalPlatforms.AsNoTracking().IgnoreQueryFilters().Any(technicalPlatform =>
                            technicalPlatform.Id == connector.TechnicalConnection.TechnicalPlatformId && !technicalPlatform.IsDeleted
                            && (technicalPlatform.Status == "Activo" || technicalPlatform.Status == "Active" || technicalPlatform.Status == "")))
                    && _db.BusinessApplicationConnectors.AsNoTracking().IgnoreQueryFilters().Any(applicationConnector =>
                        applicationConnector.BusinessApplicationId == x.BusinessApplicationId
                        && applicationConnector.ConnectorId == x.ConnectorId
                        && !applicationConnector.IsDeleted))), cancellationToken);
            if (validRoles != technicalRoleIds.Count)
            {
                throw new InvalidOperationException("Uno o más Roles Técnicos no están disponibles. Los Roles físicos requieren una Aplicación y un Conector activos y compatibles.");
            }
        }

        if (technicalPermissionIds is not null && technicalPermissionIds.Count > 0)
        {
            var validPermissions = await _db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters()
                .CountAsync(x => technicalPermissionIds.Contains(x.Id) && !x.IsDeleted
                    && (x.Status == "Activo" || x.Status == "Active" || x.Status == "")
                    && _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters().Any(application =>
                        application.Id == x.BusinessApplicationId && !application.IsDeleted
                        && application.Status == "Active")
                    && _db.TechnicalAccessResources.AsNoTracking().IgnoreQueryFilters().Any(resource =>
                        resource.Id == x.TechnicalAccessResourceId && !resource.IsDeleted
                        && _db.TechnicalConnections.AsNoTracking().IgnoreQueryFilters().Any(connection =>
                            connection.Id == resource.TechnicalConnectionId && !connection.IsDeleted
                            && _db.TechnicalPlatforms.AsNoTracking().IgnoreQueryFilters().Any(technicalPlatform =>
                                technicalPlatform.Id == connection.TechnicalPlatformId && !technicalPlatform.IsDeleted
                                && (technicalPlatform.Status == "Activo" || technicalPlatform.Status == "Active" || technicalPlatform.Status == "")))
                        && _db.Connectors.AsNoTracking().IgnoreQueryFilters().Any(connector =>
                            connector.Id == x.ConnectorId && connector.TechnicalConnectionId == resource.TechnicalConnectionId && !connector.IsDeleted
                            && (connector.Status == "Activo" || connector.Status == "Active" || connector.Status == "")))
                    && _db.BusinessApplicationConnectors.AsNoTracking().IgnoreQueryFilters().Any(applicationConnector =>
                        applicationConnector.BusinessApplicationId == x.BusinessApplicationId
                        && applicationConnector.ConnectorId == x.ConnectorId
                        && !applicationConnector.IsDeleted), cancellationToken);
            if (validPermissions != technicalPermissionIds.Count)
            {
                throw new InvalidOperationException("Uno o más Permisos Técnicos no existen, no están activos o no tienen una aplicación y un conector activos y compatibles.");
            }
        }
    }

    private async Task SyncTechnicalAccessAsync(
        long agileStructureRoleConfigurationId,
        IReadOnlyCollection<long>? technicalRoleIds,
        IReadOnlyCollection<long>? technicalPermissionIds,
        CancellationToken cancellationToken
    )
    {
        if (technicalRoleIds is not null)
        {
            await AgileRawSqlStore.ExecuteAsync(_db, """
DELETE FROM sataxis.AgileStructureRoleTechnicalRole WHERE AgileStructureRoleConfigurationId=@id;
INSERT INTO sataxis.AgileStructureRoleTechnicalRole(AgileStructureRoleConfigurationId,TechnicalRoleId)
SELECT @id,TRY_CONVERT(bigint,LTRIM(RTRIM(value)))
FROM STRING_SPLIT(@ids,N',')
WHERE TRY_CONVERT(bigint,LTRIM(RTRIM(value))) > 0;
""", cancellationToken, Params(("@id", agileStructureRoleConfigurationId), ("@ids", string.Join(',', technicalRoleIds))));
        }

        if (technicalPermissionIds is not null)
        {
            await AgileRawSqlStore.ExecuteAsync(_db, """
DELETE FROM sataxis.AgileStructureRoleTechnicalPermission WHERE AgileStructureRoleConfigurationId=@id;
INSERT INTO sataxis.AgileStructureRoleTechnicalPermission(AgileStructureRoleConfigurationId,TechnicalPermissionId)
SELECT @id,TRY_CONVERT(bigint,LTRIM(RTRIM(value)))
FROM STRING_SPLIT(@ids,N',')
WHERE TRY_CONVERT(bigint,LTRIM(RTRIM(value))) > 0;
""", cancellationToken, Params(("@id", agileStructureRoleConfigurationId), ("@ids", string.Join(',', technicalPermissionIds))));
        }
    }

    public Task<PagedResult<PersonAgileRoleAssignmentItem>> SearchPersonAgileRoleAssignmentsAsync(
        Guid? personId,
        string? structureType,
        Guid? structureId,
        string? search,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default,
        string? sortBy = null,
        string? sortDir = null,
        Guid? agileRoleId = null
    ) => SearchPersonAgileRoleAssignmentsCoreAsync(personId, structureType, structureId, search, page, pageSize, null, cancellationToken, sortBy, sortDir, agileRoleId);

    private async Task<PagedResult<PersonAgileRoleAssignmentItem>> SearchPersonAgileRoleAssignmentsCoreAsync(
        Guid? personId,
        string? structureType,
        Guid? structureId,
        string? search,
        int page,
        int pageSize,
        long? assignmentId,
        CancellationToken cancellationToken,
        string? sortBy = null,
        string? sortDir = null,
        Guid? agileRoleId = null,
        SATAxis.Application.Operations.OrganizationCatalogTableRequest? organizationScope = null,
        AssignmentTableReadContext? tableRead = null
    )
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize <= 0 ? 30 : pageSize, 1, 100);
        var type = string.IsNullOrWhiteSpace(structureType) ? string.Empty : AgileStructureKinds.Normalize(structureType);
        if (structureId.HasValue && string.IsNullOrWhiteSpace(type))
        {
            throw new InvalidOperationException("El tipo de estructura es obligatorio cuando se filtra por una estructura.");
        }
        var internalPersonId = personId.HasValue
            ? await ResolvePersonInternalIdAsync(personId.Value, cancellationToken)
            : null;
        var internalStructureId = structureId.HasValue
            ? await ResolveStructureInternalIdAsync(type, structureId.Value, cancellationToken)
            : null;
        var internalAgileRoleId = agileRoleId.HasValue
            ? await ResolveAgileRoleInternalIdAsync(agileRoleId.Value, cancellationToken)
            : null;
        if ((personId.HasValue && !internalPersonId.HasValue) || (structureId.HasValue && !internalStructureId.HasValue) || (agileRoleId.HasValue && !internalAgileRoleId.HasValue))
        {
            return new PagedResult<PersonAgileRoleAssignmentItem>(Array.Empty<PersonAgileRoleAssignmentItem>(), 0, page, pageSize);
        }
        var term = search?.Trim() ?? string.Empty;
        var where = "a.IsDeleted=0 AND a.Status NOT IN(N'Removido',N'Removed') AND (@personId=0 OR a.PersonId=@personId) AND (@agileRoleId=0 OR a.AgileRoleId=@agileRoleId) AND (@type=N'' OR a.StructureType=@type) AND (@structureId=0 OR (@type=N'Tribe' AND a.TribeId=@structureId) OR (@type=N'Squad' AND a.SquadId=@structureId) OR (@type=N'Chapter' AND a.ChapterId=@structureId) OR (@type=N'Guild' AND a.GuildId=@structureId)) AND (@search=N'' OR p.FirstName COLLATE Modern_Spanish_100_CI_AI LIKE N'%' + @search + N'%' OR p.LastName COLLATE Modern_Spanish_100_CI_AI LIKE N'%' + @search + N'%' OR CONCAT(p.FirstName,N' ',p.LastName) COLLATE Modern_Spanish_100_CI_AI LIKE N'%' + @search + N'%' OR CONCAT(p.LastName,N' ',p.FirstName) COLLATE Modern_Spanish_100_CI_AI LIKE N'%' + @search + N'%' OR p.EmployeeNumber COLLATE Modern_Spanish_100_CI_AI LIKE N'%' + @search + N'%' OR p.Email COLLATE Modern_Spanish_100_CI_AI LIKE N'%' + @search + N'%' OR ar.Name COLLATE Modern_Spanish_100_CI_AI LIKE N'%' + @search + N'%')";
        var pms = Params(("@personId", internalPersonId ?? 0), ("@agileRoleId", internalAgileRoleId ?? 0), ("@type", type), ("@structureId", internalStructureId ?? 0), ("@search", term), ("@offset", (page - 1) * pageSize), ("@take", pageSize));
        var scopeSql = string.Empty;
        if (organizationScope is not null)
        {
            var instant = DateTimeOffset.UtcNow;
            var people = await SATAxis.Infrastructure.Data.PersonOrganizationScopeQueries.ApplyAsync(
                _db.Persons.AsNoTracking(), _db,
                new Dictionary<string, string> {
                    ["organizationScopeType"] = organizationScope.ScopeType ?? string.Empty,
                    ["organizationScopeId"] = organizationScope.ScopeId.ToString(),
                    ["organizationScopeIncludeDescendants"] = organizationScope.IncludeDescendants.ToString()
                }, instant, cancellationToken);
            await using var scopeCommand = people.Select(person => person.Id).CreateDbCommand();
            where += " AND a.PersonId IN ("+scopeCommand.CommandText+")"
                + " AND EXISTS (SELECT 1 FROM EffectiveAgileMembership m WHERE m.AssignmentId=a.Id)";
            scopeSql = AgileEffectiveAssignmentQuery.MembershipCte;
            foreach (System.Data.Common.DbParameter parameter in scopeCommand.Parameters)
            {
                if (pms.ContainsKey(parameter.ParameterName))
                    throw new InvalidOperationException("El filtro organizativo generó un parámetro SQL repetido.");
                pms[parameter.ParameterName] = parameter.Value is DBNull ? null : parameter.Value;
            }
            pms["@effectiveAt"] = instant;
            if (organizationScope.EntityId.HasValue)
            {
                where += " AND a.PublicId=@scopeEntityId";
                pms["@scopeEntityId"] = organizationScope.EntityId.Value;
            }
        }
        const string personNameSql = "LTRIM(RTRIM(CONCAT(p.FirstName,N' ',p.LastName)))";
        const string structureTypeSql = "CASE WHEN a.SquadId IS NOT NULL THEN N'Squad' WHEN a.ChapterId IS NOT NULL THEN N'Chapter' WHEN a.GuildId IS NOT NULL THEN N'Guild' ELSE N'Tribe' END";
        const string structureNameSql = "CASE WHEN a.SquadId IS NOT NULL THEN COALESCE((SELECT Name FROM sataxis.AgileSquad WHERE Id=a.SquadId),a.SquadName,N'') WHEN a.ChapterId IS NOT NULL THEN COALESCE((SELECT Name FROM sataxis.AgileChapter WHERE Id=a.ChapterId),a.ChapterName,N'') WHEN a.GuildId IS NOT NULL THEN COALESCE((SELECT Name FROM sataxis.AgileGuild WHERE Id=a.GuildId),a.GuildName,N'') ELSE COALESCE((SELECT Name FROM sataxis.AgileTribe WHERE Id=a.TribeId),a.TribeName,N'') END";
        if (assignmentId.HasValue)
        {
            where += " AND a.Id=@assignmentId";
            pms["@assignmentId"] = assignmentId.Value;
        }
        var from = "sataxis.PersonAgileRoleAssignment a JOIN sataxis.Person p ON p.Id=a.PersonId AND p.IsDeleted=0 JOIN sataxis.AgileRole ar ON ar.Id=a.AgileRoleId AND ar.IsDeleted=0 OUTER APPLY (SELECT TOP(1) pos.Name PositionName,ou.Name OrganizationUnitName FROM sataxis.PersonOrganizationalAssignment poa JOIN sataxis.OrganizationUnitPosition oup ON oup.Id=poa.OrganizationUnitPositionId AND oup.IsDeleted=0 JOIN sataxis.OrganizationUnit ou ON ou.Id=oup.OrganizationUnitId AND ou.IsDeleted=0 JOIN sataxis.Position pos ON pos.Id=oup.PositionId AND pos.IsDeleted=0 WHERE poa.PersonId=p.Id AND " + PersonOrganizationalAssignmentQueries.CurrentOperationalSqlPredicate + " ORDER BY poa.IsPrimary DESC,poa.Id DESC) formal";
        from += $" LEFT JOIN sataxis.ExecutionQueueItem removalTask {(ReportReadScope.IsActive ? "" : "WITH (READCOMMITTED)")} ON removalTask.Id=a.ExecutionQueueItemId AND removalTask.IsDeleted=0 AND removalTask.EntityType=N'PersonAgileRoleAssignment' AND removalTask.EntityId=a.Id AND removalTask.JobType=N'PersonAgileRoleAssignmentRemoval'";
        await using var buckets = tableRead is null ? null
            : await PrepareAssignmentBucketsAsync(from, where, pms, tableRead, cancellationToken);
        if (buckets is not null)
        {
            pms["@assignmentBucket"] = tableRead!.Request.Bucket;
            where += $" AND EXISTS(SELECT 1 FROM {buckets.Table} bucket WHERE bucket.Id=a.Id AND (@assignmentBucket=N'all' OR bucket.Bucket=@assignmentBucket))";
        }
        var total = await AgileRawSqlStore.ScalarLongAsync(_db, scopeSql + $"SELECT COUNT_BIG(1) FROM {from} WHERE {where};", cancellationToken, pms);
        page = Math.Min(page, Math.Max(1, (int)Math.Min(int.MaxValue, Math.Ceiling(total / (double)pageSize))));
        pms["@offset"] = (page - 1) * pageSize;
        var direction = string.Equals(sortDir, "desc", StringComparison.OrdinalIgnoreCase) ? "DESC" : "ASC";
        var order = sortBy?.Trim().ToLowerInvariant() switch
        {
            "person" => $"CASE WHEN NULLIF({personNameSql},N'') IS NULL THEN 1 ELSE 0 END,PersonName {direction},CASE WHEN NULLIF(p.EmployeeNumber,N'') IS NULL THEN 1 ELSE 0 END,p.EmployeeNumber {direction},a.Id",
            "agilerole" => $"CASE WHEN NULLIF(ar.Name,N'') IS NULL THEN 1 ELSE 0 END,ar.Name {direction},CASE WHEN NULLIF(ar.Code,N'') IS NULL THEN 1 ELSE 0 END,ar.Code {direction},a.Id",
            "structure" => $"CASE WHEN NULLIF({structureNameSql},N'') IS NULL THEN 1 ELSE 0 END,StructureName {direction},{structureTypeSql} {direction},a.Id",
            "validfrom" => $"CASE WHEN a.StartDate IS NULL THEN 1 ELSE 0 END,a.StartDate {direction},a.Id",
            "validto" => $"CASE WHEN a.EndDate IS NULL THEN 1 ELSE 0 END,a.EndDate {direction},a.Id",
            "removalrequestedat" => $"CASE WHEN a.RemovalRequestedAt IS NULL THEN 1 ELSE 0 END,a.RemovalRequestedAt {direction},a.Id",
            "removalfailedat" => $"CASE WHEN a.RemovalFailedAt IS NULL THEN 1 ELSE 0 END,a.RemovalFailedAt {direction},a.Id",
            "derivedtechnicalpermissioncount" => $"a.DerivedTechnicalPermissionCount {direction},a.Id",
            "unexpectedtechnicalpermissioncount" => $"a.UnexpectedTechnicalPermissionCount {direction},a.Id",
            "sodconflictcount" => $"a.SoDConflictCount {direction},a.Id",
            "status" => $"CASE WHEN NULLIF(a.Status,N'') IS NULL THEN 1 ELSE 0 END,a.Status {direction},a.Id",
            _ => "p.LastName,p.FirstName,StructureName,ar.Name,a.Id",
        };
        var rowPrefix = scopeSql;
        var rowFrom = from;
        var rowWhere = where;
        var rowOrder = order;
        var rowPaging = "OFFSET @offset ROWS FETCH NEXT @take ROWS ONLY";
        if (tableRead is not null)
        {
            // El orden y el corte sólo necesitan claves y columnas de orden.
            // Las relaciones y columnas anchas del DTO se hidratan después.
            var keyOrder = order.Replace("PersonName", "sortKeys.PersonName", StringComparison.Ordinal)
                .Replace("StructureName", "sortKeys.StructureName", StringComparison.Ordinal);
            rowPrefix = (scopeSql.Length == 0 ? "WITH " : scopeSql.TrimEnd() + ", ") + $"""
                AssignmentPage AS (
                    SELECT a.Id,ROW_NUMBER() OVER(ORDER BY {keyOrder}) PageOrdinal
                    FROM {from}
                    CROSS APPLY(SELECT {personNameSql} PersonName,{structureNameSql} StructureName) sortKeys
                    WHERE {where}
                    ORDER BY {keyOrder} OFFSET @offset ROWS FETCH NEXT @take ROWS ONLY
                )
                """;
            rowFrom += " INNER JOIN AssignmentPage assignmentPage ON assignmentPage.Id=a.Id";
            rowWhere = "1=1";
            rowOrder = "assignmentPage.PageOrdinal";
            rowPaging = string.Empty;
        }
        var rows = await AgileRawSqlStore.QueryAsync(_db, rowPrefix + $"""
SELECT a.Id InternalId,a.PublicId Id,p.PublicId PersonId,{personNameSql} PersonName,p.EmployeeNumber,p.Email,COALESCE(formal.PositionName,N'') PositionName,COALESCE(formal.OrganizationUnitName,N'') OrganizationUnitName,
       COALESCE(NULLIF(a.AssignmentMode,N''),N'Permanente') AssignmentMode,
       {structureTypeSql} StructureType,
       CASE WHEN a.SquadId IS NOT NULL THEN (SELECT PublicId FROM sataxis.AgileSquad WHERE Id=a.SquadId)
            WHEN a.ChapterId IS NOT NULL THEN (SELECT PublicId FROM sataxis.AgileChapter WHERE Id=a.ChapterId)
            WHEN a.GuildId IS NOT NULL THEN (SELECT PublicId FROM sataxis.AgileGuild WHERE Id=a.GuildId)
            ELSE (SELECT PublicId FROM sataxis.AgileTribe WHERE Id=a.TribeId) END StructureId,
       {structureNameSql} StructureName,
       ar.PublicId AgileRoleId,ar.Code AgileRoleCode,ar.Name AgileRoleName,a.StartDate,a.EndDate,a.RemovalRequestedAt,a.RemovalCompletedAt,a.RemovalFailedAt,a.RemovalReason,a.RemovalFailure,
       {AssignmentContextColumns},
        a.Status,a.RowVersion,a.DerivedTechnicalPermissionCount,a.UnexpectedTechnicalPermissionCount,a.SoDConflictCount,removalTask.PublicId ExecutionQueueItemId,COALESCE(removalTask.Status,N'') ExecutionQueueItemStatus
FROM {rowFrom}
{AssignmentContextJoins}
WHERE {rowWhere}
ORDER BY {rowOrder} {rowPaging};
""", cancellationToken, pms);
        var rawItems = rows.Select(MapPersonAgileRoleAssignment).ToArray();
        var governedOperations = await GovernedOperationSummaryQuery.LatestByEntityAsync(
            _db,
            "PersonAgileRoleAssignment",
            rawItems.ToDictionary(item => item.InternalId, item => item.Id),
            cancellationToken);
        var items = rawItems.Select(item =>
        {
            var operations = governedOperations.GetValueOrDefault(item.InternalId) ?? [];
            var operation = operations.FirstOrDefault();
            return item with
            {
                ExecutionQueueItemId = item.RemovalRequestedAt.HasValue ? item.ExecutionQueueItemId : operation?.TaskId,
                ExecutionQueueItemStatus = item.RemovalRequestedAt.HasValue ? item.ExecutionQueueItemStatus : operation?.Status ?? string.Empty,
                RequiredApprovalCount = operation?.WorkerDispatch?.RequiredApprovalCount ?? 0,
                GovernedOperations = operations
            };
        }).ToArray();
        return new PagedResult<PersonAgileRoleAssignmentItem>(items, checked((int)Math.Min(int.MaxValue, total)), page, pageSize);
    }

    public Task<PersonAgileRoleAssignmentItem> CreatePersonAgileRoleAssignmentAsync(SavePersonAgileRoleAssignmentRequest request, CancellationToken cancellationToken = default)
        => ExecuteModelRegistrationAsync(ct => CreatePersonAgileRoleAssignmentCoreAsync(request, ct), cancellationToken);

    private async Task<PersonAgileRoleAssignmentItem> CreatePersonAgileRoleAssignmentCoreAsync(
        SavePersonAgileRoleAssignmentRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);
        var type = AgileStructureKinds.Normalize(request.StructureType);
        var required = _db.PersonDefinitionExecution is null
            ? await RequireAssignmentCreationAsync(type, request, cancellationToken) : null;
        request = await ResolvePersonAgileRoleAssignmentRequestAsync(type, request, cancellationToken);
        var requestedStart = request.ValidFrom;
        request = NormalizePersonAgileAssignmentMode(request);
        var assignmentMode = request.AssignmentMode!;
        if (request.InternalPersonId <= 0 || request.InternalStructureId <= 0 || request.InternalAgileRoleId <= 0)
        {
            throw new InvalidOperationException("Identidad, estructura y Rol Agile son obligatorios.");
        }
        var person = await (from p in _db.Persons.IgnoreQueryFilters().Where(person => !person.CreationPending)
                            where p.Id == request.InternalPersonId && !p.IsDeleted
                            select new { p.Id, p.EmployeeNumber, p.FirstName, p.LastName, p.Email })
            .AsNoTracking().FirstOrDefaultAsync(cancellationToken)
            ?? throw new InvalidOperationException("La Identidad seleccionada no existe o está inactiva.");
        var today = DateTimeOffset.UtcNow;
        var assignmentStart = request.ValidFrom ?? today;
        request = request with { ValidFrom = assignmentStart };
        var assignmentEnd = request.ValidTo?.ToUniversalTime();
        ValidateDates(assignmentStart, assignmentEnd);
        string structureName = string.Empty;
        AgileValidityPeriod? effectiveValidity = null;
        long newId = 0;
        var requiredApprovalCount = 0;
        await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            await PersonFunctionPolicyPersistence.AcquirePersonAsync(_db, request.InternalPersonId, ct);
            await PersonEmploymentTermination.RequireCanAssignAsync(_db, request.InternalPersonId, ct);
            var context = await ReadAssignmentContextAsync(_db, type, request.InternalStructureId, request.InternalAgileRoleId, ct)
                ?? throw new InvalidOperationException("Se requiere una estructura disponible y un Rol Agile con configuración activa. Si es un Squad, su Tribe debe existir y estar disponible.");
            structureName = context.Name;
            effectiveValidity = context.EffectiveValidity?.Intersect(new(assignmentStart, assignmentEnd));
            var ids = StructureIds(type, request.InternalStructureId, context.Code, context.Name);
            await EnsurePersonAgileAssignmentAvailabilityAsync(request.InternalPersonId, type,
                request.InternalStructureId, request.InternalAgileRoleId, assignmentStart, assignmentEnd, ct);

            var accountDecisions = request.LogicalAccountDecisions is { } submitted
                ? await LogicalAccountDecisionValidation.AcceptAsync(_db, _currentSysUser?.SysUserPublicId, submitted,
                    await ReadAgileAssignmentAccountRequirementsAsync(request, type, requestedStart, effectiveValidity, ct), ct)
                : null;
            var assignment = new PersonAgileRoleAssignment
            {
                PersonId = person.Id,
                EmployeeNumber = person.EmployeeNumber,
                PersonDisplayName = (person.FirstName + " " + person.LastName).Trim(),
                TribeId = ids.TribeId == 0 ? null : ids.TribeId,
                TribeCode = ids.TribeCode,
                TribeName = ids.TribeName,
                SquadId = ids.SquadId == 0 ? null : ids.SquadId,
                SquadCode = ids.SquadCode,
                SquadName = ids.SquadName,
                ChapterId = ids.ChapterId == 0 ? null : ids.ChapterId,
                ChapterCode = ids.ChapterCode,
                ChapterName = ids.ChapterName,
                GuildId = ids.GuildId == 0 ? null : ids.GuildId,
                GuildCode = ids.GuildCode,
                GuildName = ids.GuildName,
                AgileRoleId = request.InternalAgileRoleId,
                AgileRoleCode = context.RoleCode,
                AgileRoleName = context.RoleName,
                StartDate = request.ValidFrom?.ToUniversalTime(),
                EndDate = request.ValidTo?.ToUniversalTime(),
                Status = "Pendiente",
                StructureType = type,
                AssignmentMode = assignmentMode,
                UpdatedAt = DateTimeOffset.UtcNow
            };
            _db.PersonAgileRoleAssignments.Add(assignment);
            await _db.SaveChangesAsync(ct);
            newId = assignment.Id;
            if (_db.PersonDefinitionExecution is { } definition)
            {
                if (definition.PersonId != person.Id)
                    throw new InvalidOperationException("La asignación Agile no pertenece al guardado completo de Identidad.");
                assignment.Status = "Activo";
                await _db.SaveChangesAsync(ct);
                if (request.Exclusions is { } exclusions)
                    await PersonAccessExclusionService.ApplyInitialAsync(_db,
                        await ExclusionContext.AgileAsync(_db, assignment, ct), exclusions, ct, _audit);
                if (definition.Applying)
                {
                    await new AgileExpirationService(_db).RefreshSourceScheduleAsync(nameof(PersonAgileRoleAssignment), assignment.Id, ct, definition.TaskId);
                    var appliedAt = DateTimeOffset.UtcNow;
                    var start = definition.IntegralAccountGroupId.HasValue && effectiveValidity?.ValidFrom is { } boundary && boundary > appliedAt
                        ? boundary : appliedAt;
                    if (effectiveValidity?.Contains(start) == true)
                    {
                        var scope = await new PolicyAccessReconciliationScopeService(_db)
                            .ForAgileAssignmentsAsync(person.Id, [assignment.Id], ct);
                        await PersonDefinitionContinuation.EnqueueAsync(_db, nameof(PersonAgileRoleAssignment), assignment.Id,
                            person.Id, start, scope, request.Reason ?? string.Empty, definition.TaskId, ct);
                    }
                }
                return;
            }
            var executionQueueItem = await QueueAsync(
                "PersonAgileRoleAssignment",
                newId,
                ExecutionQueueTypes.PersonAgileRoleAssignmentApplication,
                ExecutionOperationTypes.AssignRelation,
                $"Asignar {context.RoleName} a {(person.FirstName + " " + person.LastName).Trim()} en {context.Name}",
                request.Reason,
                "{}",
                JsonSerializer.Serialize(BuildPersonAgileRoleAssignmentSnapshot(
                    newId,
                    request.InternalPersonId,
                    type,
                    ids.TribeId == 0 ? null : ids.TribeId,
                    ids.SquadId == 0 ? null : ids.SquadId,
                    ids.ChapterId == 0 ? null : ids.ChapterId,
                    ids.GuildId == 0 ? null : ids.GuildId,
                    request.InternalAgileRoleId,
                    assignmentMode,
                    request.ValidFrom,
                    request.ValidTo,
                    "Activo")),
                new[] { request.InternalPersonId },
                ct, modelDefinitionJson: accountDecisions is null && request.Exclusions is null ? null
                    : JsonSerializer.Serialize(new AgileAssignmentAccountChoices(effectiveValidity?.ValidFrom, accountDecisions ?? [], request.Exclusions)),
                requiredPermissions: required);
            requiredApprovalCount = executionQueueItem.RequiredApprovalCount;
            assignment.ExecutionQueueItemId = executionQueueItem.InternalId;
            assignment.Status = executionQueueItem.RequiredApprovalCount > 0
                ? "Pendiente de aprobación"
                : "Pendiente de ejecución";
            assignment.UpdatedAt = DateTimeOffset.UtcNow;
            await _db.SaveChangesAsync(ct);
            await GovernedCommandApplicationCheckpoint.CaptureAsync<PersonAgileRoleAssignment>(_db, executionQueueItem.InternalId, assignment.Id, ct);
        }, cancellationToken, System.Data.IsolationLevel.Serializable);
        if (!_db.Database.IsRelational())
        {
            var created = await _db.PersonAgileRoleAssignments.AsNoTracking().IgnoreQueryFilters()
                .SingleAsync(x => x.Id == newId, cancellationToken);
            var queue = created.ExecutionQueueItemId.HasValue
                ? await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters()
                    .Where(x => x.Id == created.ExecutionQueueItemId.Value)
                    .Select(x => new { x.PublicId, x.Status })
                    .FirstOrDefaultAsync(cancellationToken)
                : null;
            var operationsByEntity = await GovernedOperationSummaryQuery.LatestByEntityAsync(
                _db,
                "PersonAgileRoleAssignment",
                new Dictionary<long, Guid> { [created.Id] = created.PublicId },
                cancellationToken);
            var operations = operationsByEntity.GetValueOrDefault(created.Id) ?? [];
            return new PersonAgileRoleAssignmentItem(
                created.PublicId,
                request.PersonId,
                created.PersonDisplayName ?? string.Empty,
                created.EmployeeNumber ?? string.Empty,
                person.Email,
                string.Empty,
                string.Empty,
                created.AssignmentMode,
                created.StructureType,
                request.StructureId,
                structureName,
                request.AgileRoleId,
                created.AgileRoleCode ?? string.Empty,
                created.AgileRoleName ?? string.Empty,
                request.ValidFrom,
                request.ValidTo,
                created.RemovalRequestedAt,
                created.RemovalCompletedAt,
                created.RemovalFailedAt,
                created.RemovalReason ?? string.Empty,
                created.RemovalFailure ?? string.Empty,
                created.Status,
                created.DerivedTechnicalPermissionCount,
                created.UnexpectedTechnicalPermissionCount,
                created.SoDConflictCount,
                queue?.PublicId,
                queue?.Status ?? string.Empty,
                created.Id)
            {
                RequiredApprovalCount = requiredApprovalCount,
                RowVersion = Convert.ToBase64String(created.RowVersion),
                GovernedOperations = operations,
                EffectiveValidity = effectiveValidity
            };
        }
        // Conservar la proyección completa sin depender de la primera página del listado.
        var createdPage = await SearchPersonAgileRoleAssignmentsCoreAsync(request.PersonId, type, request.StructureId, null, 1, 1, newId, cancellationToken);
        return createdPage.Items.Single() with
        {
            RequiredApprovalCount = requiredApprovalCount
        };
    }

    public Task RemovePersonAgileRoleAssignmentAsync(Guid id, string? reason, CancellationToken cancellationToken = default, string? rowVersion = null)
        => ExecuteModelRegistrationAsync(ct => RemovePersonAgileRoleAssignmentCoreAsync(id, reason, ct, rowVersion), cancellationToken);

    private async Task RemovePersonAgileRoleAssignmentCoreAsync(
        Guid id,
        string? reason,
        CancellationToken cancellationToken = default,
        string? rowVersion = null
    )
    {
        var internalId = await ResolvePersonAgileRoleAssignmentInternalIdAsync(id, cancellationToken)
            ?? throw new InvalidOperationException("No se encontró la asignación Agile.");
        await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var assignment = await _db.PersonAgileRoleAssignments.IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => x.Id == internalId && !x.IsDeleted, ct)
                ?? throw new InvalidOperationException("No se encontró la asignación Agile.");
            await _db.Entry(assignment).ReloadAsync(ct);
            UpdateVersion.RequireMatch(rowVersion, assignment.RowVersion);
            if (assignment.Status.Equals("Removido", StringComparison.OrdinalIgnoreCase)
                || assignment.Status.Equals("Removed", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("La asignación Agile ya fue retirada.");
            }
            if (assignment.Status.Equals("Pendiente de baja", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("La baja de la asignación Agile ya está pendiente.");
            }
            if (await HasPendingAssignmentChangeAsync(assignment.Id, ct))
                throw new InvalidOperationException("La asignación tiene una operación pendiente. Resuélvala antes de solicitar su retiro.");

            var before = BuildPersonAgileRoleAssignmentSnapshot(
                assignment.Id,
                assignment.PersonId,
                assignment.StructureType,
                assignment.TribeId,
                assignment.SquadId,
                assignment.ChapterId,
                assignment.GuildId,
                assignment.AgileRoleId,
                assignment.AssignmentMode,
                assignment.StartDate,
                assignment.EndDate,
                assignment.Status);
            var now = DateTimeOffset.UtcNow;
            assignment.Status = "Pendiente de baja";
            assignment.RemovalRequestedAt ??= now;
            assignment.RemovalCompletedAt = null;
            assignment.RemovalFailedAt = null;
            assignment.RemovalReason = reason?.Trim() ?? string.Empty;
            assignment.RemovalFailure = null;
            assignment.UpdatedAt = now;
            await _db.SaveChangesAsync(ct);

            var executionQueueItem = await QueueAsync(
                "PersonAgileRoleAssignment",
                internalId,
                ExecutionQueueTypes.PersonAgileRoleAssignmentRemoval,
                ExecutionOperationTypes.RemoveRelation,
                "Retirar asignación Agile y revocar accesos derivados",
                reason,
                JsonSerializer.Serialize(before),
                JsonSerializer.Serialize(BuildPersonAgileRoleAssignmentSnapshot(
                    assignment.Id,
                    assignment.PersonId,
                    assignment.StructureType,
                    assignment.TribeId,
                    assignment.SquadId,
                    assignment.ChapterId,
                    assignment.GuildId,
                    assignment.AgileRoleId,
                    assignment.AssignmentMode,
                    assignment.StartDate,
                    assignment.EndDate,
                    "Removido")),
                new[] { assignment.PersonId },
                ct, baseRowVersion: rowVersion);
            assignment.ExecutionQueueItemId = executionQueueItem.InternalId;
            assignment.UpdatedAt = DateTimeOffset.UtcNow;
            await _db.SaveChangesAsync(ct);
            await GovernedCommandApplicationCheckpoint.CaptureAsync<PersonAgileRoleAssignment>(_db, executionQueueItem.InternalId, assignment.Id, ct);
        }, cancellationToken, System.Data.IsolationLevel.Serializable);
    }

    public async Task<long?> ResolvePersonAgileRoleAssignmentInternalIdAsync(
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        return id == Guid.Empty
            ? null
            : await _db.PersonAgileRoleAssignments.IgnoreQueryFilters().AsNoTracking()
                .Where(x => x.PublicId == id && !x.IsDeleted)
                .Select(x => (long?)x.Id)
                .FirstOrDefaultAsync(cancellationToken);
    }

    private async Task<long> UpsertStructureAsync(
        string kind,
        long id,
        SaveAgileStructureRequest r,
        DbTransaction transaction,
        CancellationToken cancellationToken
    )
    {
        var rowVersion = DecodeRowVersion(r.RowVersion);
        var p = Params(
            ("@id", id), ("@code", r.Code.Trim()), ("@name", r.Name.Trim()), ("@description", Clean(r.Description)), ("@objective", Clean(r.Objective)),
            ("@status", Clean(r.Status, "Activo")),
            ("@from", r.ValidFrom?.ToUniversalTime()), ("@to", r.ValidTo?.ToUniversalTime()), ("@tribeId", r.InternalTribeId), ("@ownerId", r.InternalOwnerPersonId),
            ("@productOwnerId", r.InternalProductOwnerPersonId), ("@technicalLeadId", r.InternalTechnicalLeadPersonId), ("@functionalOwnerId", r.InternalFunctionalOwnerPersonId),
            ("@sponsorOrganizationUnitId", r.InternalSponsorOrganizationUnitId), ("@rowVersion", rowVersion));
        var sql = BuildUpsertSql(kind, id > 0, rowVersion is not null);
        var result = await ScalarAsync(sql, transaction, cancellationToken, p);
        var savedId = Convert.ToInt64(result ?? 0);
        if (savedId <= 0)
        {
            throw new InvalidOperationException(id > 0 && rowVersion is not null
            ? "La estructura fue modificada por otro administrador. Recargue la ficha antes de guardar."
            : "No se pudo guardar la estructura Agile.");
        }
        return savedId;
    }

    private static string BuildUpsertSql(
        string kind,
        bool update,
        bool useConcurrencyCheck
    )
    {
        var where = useConcurrencyCheck ? "Id=@id AND IsDeleted=0 AND RowVersion=@rowVersion" : "Id=@id AND IsDeleted=0";
        if (kind == AgileStructureKinds.Tribe)
        {
            return update
                ? $"""UPDATE sataxis.AgileTribe SET Code=@code,Name=@name,Description=@description,TribeOwnerPersonId=@ownerId,TribeOwnerDisplayName=(SELECT TOP(1) FirstName+N' '+LastName FROM sataxis.Person WHERE Id=@ownerId AND IsDeleted=0),SponsorOrganizationUnitId=@sponsorOrganizationUnitId,SponsorOrganizationUnitName=(SELECT TOP(1) Name FROM sataxis.OrganizationUnit WHERE Id=@sponsorOrganizationUnitId AND IsDeleted=0),Status=@status,StartDate=@from,EndDate=@to,UpdatedAt=SYSDATETIMEOFFSET() WHERE {where}; SELECT CASE WHEN @@ROWCOUNT=1 THEN @id ELSE 0 END;"""
                : """INSERT INTO sataxis.AgileTribe(Code,Name,Description,TribeOwnerPersonId,TribeOwnerDisplayName,SponsorOrganizationUnitId,SponsorOrganizationUnitName,Status,StartDate,EndDate,IsDeleted,UpdatedAt) VALUES(@code,@name,@description,@ownerId,(SELECT TOP(1) FirstName+N' '+LastName FROM sataxis.Person WHERE Id=@ownerId AND IsDeleted=0),@sponsorOrganizationUnitId,(SELECT TOP(1) Name FROM sataxis.OrganizationUnit WHERE Id=@sponsorOrganizationUnitId AND IsDeleted=0),@status,@from,@to,0,SYSDATETIMEOFFSET()); SELECT CONVERT(bigint,SCOPE_IDENTITY());""";
        }
        if (kind == AgileStructureKinds.Squad)
        {
            return update
                ? $"""UPDATE sataxis.AgileSquad SET Code=@code,Name=@name,TribeId=@tribeId,TribeCode=(SELECT Code FROM sataxis.AgileTribe WHERE Id=@tribeId),TribeName=(SELECT Name FROM sataxis.AgileTribe WHERE Id=@tribeId),ProductOwnerPersonId=@productOwnerId,ProductOwnerDisplayName=(SELECT TOP(1) FirstName+N' '+LastName FROM sataxis.Person WHERE Id=@productOwnerId AND IsDeleted=0),TechnicalLeadPersonId=@technicalLeadId,TechnicalLeadDisplayName=(SELECT TOP(1) FirstName+N' '+LastName FROM sataxis.Person WHERE Id=@technicalLeadId AND IsDeleted=0),FunctionalOwnerPersonId=@functionalOwnerId,FunctionalOwnerDisplayName=(SELECT TOP(1) FirstName+N' '+LastName FROM sataxis.Person WHERE Id=@functionalOwnerId AND IsDeleted=0),Objective=@objective,Status=@status,StartDate=@from,EndDate=@to,UpdatedAt=SYSDATETIMEOFFSET() WHERE {where}; SELECT CASE WHEN @@ROWCOUNT=1 THEN @id ELSE 0 END;"""
                : """INSERT INTO sataxis.AgileSquad(Code,Name,TribeId,TribeCode,TribeName,ProductOwnerPersonId,ProductOwnerDisplayName,TechnicalLeadPersonId,TechnicalLeadDisplayName,FunctionalOwnerPersonId,FunctionalOwnerDisplayName,Objective,Status,StartDate,EndDate,IsDeleted,UpdatedAt) VALUES(@code,@name,@tribeId,(SELECT Code FROM sataxis.AgileTribe WHERE Id=@tribeId),(SELECT Name FROM sataxis.AgileTribe WHERE Id=@tribeId),@productOwnerId,(SELECT TOP(1) FirstName+N' '+LastName FROM sataxis.Person WHERE Id=@productOwnerId AND IsDeleted=0),@technicalLeadId,(SELECT TOP(1) FirstName+N' '+LastName FROM sataxis.Person WHERE Id=@technicalLeadId AND IsDeleted=0),@functionalOwnerId,(SELECT TOP(1) FirstName+N' '+LastName FROM sataxis.Person WHERE Id=@functionalOwnerId AND IsDeleted=0),@objective,@status,@from,@to,0,SYSDATETIMEOFFSET()); SELECT CONVERT(bigint,SCOPE_IDENTITY());""";
        }
        if (kind == AgileStructureKinds.Chapter)
        {
            return update
                ? $"""UPDATE sataxis.AgileChapter SET Code=@code,Name=@name,ChapterLeadPersonId=@ownerId,ChapterLeadDisplayName=(SELECT TOP(1) FirstName+N' '+LastName FROM sataxis.Person WHERE Id=@ownerId AND IsDeleted=0),Description=@description,Status=@status,UpdatedAt=SYSDATETIMEOFFSET() WHERE {where}; SELECT CASE WHEN @@ROWCOUNT=1 THEN @id ELSE 0 END;"""
                : """INSERT INTO sataxis.AgileChapter(Code,Name,ChapterLeadPersonId,ChapterLeadDisplayName,Description,Status,IsDeleted,UpdatedAt) VALUES(@code,@name,@ownerId,(SELECT TOP(1) FirstName+N' '+LastName FROM sataxis.Person WHERE Id=@ownerId AND IsDeleted=0),@description,@status,0,SYSDATETIMEOFFSET()); SELECT CONVERT(bigint,SCOPE_IDENTITY());""";
        }
        return update
            ? $"""UPDATE sataxis.AgileGuild SET Code=@code,Name=@name,CommunityLeadPersonId=@ownerId,CommunityLeadDisplayName=(SELECT TOP(1) FirstName+N' '+LastName FROM sataxis.Person WHERE Id=@ownerId AND IsDeleted=0),Description=@description,Status=@status,UpdatedAt=SYSDATETIMEOFFSET() WHERE {where}; SELECT CASE WHEN @@ROWCOUNT=1 THEN @id ELSE 0 END;"""
            : """INSERT INTO sataxis.AgileGuild(Code,Name,CommunityLeadPersonId,CommunityLeadDisplayName,Description,Status,IsDeleted,UpdatedAt) VALUES(@code,@name,@ownerId,(SELECT TOP(1) FirstName+N' '+LastName FROM sataxis.Person WHERE Id=@ownerId AND IsDeleted=0),@description,@status,0,SYSDATETIMEOFFSET()); SELECT CONVERT(bigint,SCOPE_IDENTITY());""";
    }

    private async Task ValidateReferencesAsync(
        string kind,
        SaveAgileStructureRequest r,
        CancellationToken cancellationToken
    )
    {
        var personIds = new[] { r.InternalOwnerPersonId, r.InternalProductOwnerPersonId, r.InternalTechnicalLeadPersonId, r.InternalFunctionalOwnerPersonId }.Where(x => x.HasValue && x.Value > 0).Select(x => x!.Value).Distinct().ToArray();
        if (personIds.Length > 0)
        {
            var count = await _db.Persons.IgnoreQueryFilters().Where(person => !person.CreationPending).CountAsync(x => personIds.Contains(x.Id) && !x.IsDeleted, cancellationToken);
            if (count != personIds.Length)
            {
                throw new InvalidOperationException("Uno o más responsables seleccionados no existen o están inactivos.");
            }
        }
        if (r.InternalSponsorOrganizationUnitId.HasValue && !await _db.OrganizationUnits.IgnoreQueryFilters().AnyAsync(x => x.Id == r.InternalSponsorOrganizationUnitId && !x.IsDeleted, cancellationToken))
        {
            throw new InvalidOperationException("La unidad organizativa patrocinadora no existe o está inactiva.");
        }
        if (kind == AgileStructureKinds.Squad)
        {
            if (!r.InternalTribeId.HasValue || !await StructureExistsAsync(AgileStructureKinds.Tribe, r.InternalTribeId.Value, cancellationToken))
            {
                throw new InvalidOperationException("La Tribe seleccionada no existe, está inactiva o fue eliminada.");
            }
        }
    }

    private static void ValidateStructureRequest(
        string kind,
        SaveAgileStructureRequest r
    )
    {
        var code = Clean(r.Code);
        var name = Clean(r.Name);
        if (string.IsNullOrWhiteSpace(code))
        {
            throw new InvalidOperationException("El código de la estructura es obligatorio.");
        }
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new InvalidOperationException("El nombre de la estructura es obligatorio.");
        }
        if (code.Length > 64)
        {
            throw new InvalidOperationException("El código no puede superar 64 caracteres.");
        }
        var nameMaxLength = kind == AgileStructureKinds.Tribe ? 160 : 180;
        if (name.Length > nameMaxLength)
        {
            throw new InvalidOperationException(kind == AgileStructureKinds.Tribe
            ? "El nombre no puede superar 160 caracteres."
            : "El nombre no puede superar 180 caracteres.");
        }
        var description = Clean(r.Description);
        var objective = Clean(r.Objective);
        var status = Clean(r.Status, "Activo");
        if (description.Length > 1000)
        {
            throw new InvalidOperationException("La descripción no puede superar 1000 caracteres.");
        }
        if (status.Length > 32)
        {
            throw new InvalidOperationException("El estado no puede superar 32 caracteres.");
        }
        if (kind == AgileStructureKinds.Squad && objective.Length > 1200)
        {
            throw new InvalidOperationException("El objetivo no puede superar 1200 caracteres.");
        }
        if (SupportsStructureValidity(kind))
        {
            ValidateDates(r.ValidFrom, r.ValidTo);
        }
        else if (r.ValidFrom.HasValue || r.ValidTo.HasValue)
        {
            throw new InvalidOperationException($"{kind} no admite vigencia. Use el estado para activarlo o desactivarlo.");
        }
        if (kind == AgileStructureKinds.Squad && (!r.TribeId.HasValue || r.TribeId.Value == Guid.Empty))
        {
            throw new InvalidOperationException("Seleccione la Tribe a la que pertenece el Squad.");
        }
        if (kind == AgileStructureKinds.Tribe && !r.OwnerPersonId.HasValue)
        {
            throw new InvalidOperationException("Seleccione la Identidad responsable de la Tribe.");
        }
        if (kind == AgileStructureKinds.Squad && (!r.ProductOwnerPersonId.HasValue || !r.TechnicalLeadPersonId.HasValue))
        {
            throw new InvalidOperationException("Seleccione Responsable de producto y Líder técnico del Squad.");
        }
        if (kind == AgileStructureKinds.Chapter && !r.OwnerPersonId.HasValue)
        {
            throw new InvalidOperationException("Seleccione la Identidad responsable del Chapter.");
        }
        if (kind == AgileStructureKinds.Guild && !r.OwnerPersonId.HasValue)
        {
            throw new InvalidOperationException("Seleccione la Identidad responsable del Guild.");
        }
    }

    private static void ValidateDates(
        DateTimeOffset? from,
        DateTimeOffset? to
    )
    {
        if (from.HasValue && to.HasValue && to.Value <= from.Value)
        {
            throw new InvalidOperationException("La fecha y hora de fin deben ser posteriores al inicio.");
        }
    }

    private async Task<bool> StructureExistsAsync(
        string kind,
        long id,
        CancellationToken cancellationToken,
        bool includeInactive = false
    )
    {
        var statuses = includeInactive ? AssignableStructureStatuses : ActiveStructureStatuses;
        return kind switch
        {
            AgileStructureKinds.Tribe => await _db.AgileTribes.IgnoreQueryFilters()
                .AnyAsync(x => x.Id == id && !x.IsDeleted && statuses.Contains(x.Status), cancellationToken),
            AgileStructureKinds.Squad => await _db.AgileSquads.IgnoreQueryFilters()
                .AnyAsync(x => x.Id == id && !x.IsDeleted && statuses.Contains(x.Status)
                    && x.Tribe != null && !x.Tribe.IsDeleted && statuses.Contains(x.Tribe.Status), cancellationToken),
            AgileStructureKinds.Chapter => await _db.AgileChapters.IgnoreQueryFilters()
                .AnyAsync(x => x.Id == id && !x.IsDeleted && statuses.Contains(x.Status), cancellationToken),
            _ => await _db.AgileGuilds.IgnoreQueryFilters()
                .AnyAsync(x => x.Id == id && !x.IsDeleted && statuses.Contains(x.Status), cancellationToken)
        };
    }

    private async Task<long?> ResolveStructureInternalIdAsync(
        string kind,
        Guid id,
        CancellationToken cancellationToken
    )
    {
        return AgileStructureKinds.Normalize(kind) switch
        {
            AgileStructureKinds.Tribe => await ResolveInternalIdAsync(_db.AgileTribes.IgnoreQueryFilters().AsNoTracking(), id, cancellationToken),
            AgileStructureKinds.Squad => await ResolveInternalIdAsync(_db.AgileSquads.IgnoreQueryFilters().AsNoTracking(), id, cancellationToken),
            AgileStructureKinds.Chapter => await ResolveInternalIdAsync(_db.AgileChapters.IgnoreQueryFilters().AsNoTracking(), id, cancellationToken),
            AgileStructureKinds.Guild => await ResolveInternalIdAsync(_db.AgileGuilds.IgnoreQueryFilters().AsNoTracking(), id, cancellationToken),
            _ => null
        };
    }

    private async Task<long?> ResolvePersonInternalIdAsync(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        return await ResolveInternalIdAsync(_db.Persons.IgnoreQueryFilters().Where(person => !person.CreationPending).AsNoTracking(), id, cancellationToken);
    }

    private async Task<SaveAgileStructureRequest> ResolveStructureRequestAsync(
        string kind,
        SaveAgileStructureRequest request,
        long? currentStructureId,
        CancellationToken cancellationToken
    )
    {
        var tribeId = request.TribeId.HasValue ? await ResolveStructureInternalIdAsync(AgileStructureKinds.Tribe, request.TribeId.Value, cancellationToken) : null;
        var ownerId = request.OwnerPersonId.HasValue ? await ResolvePersonInternalIdAsync(request.OwnerPersonId.Value, cancellationToken) : null;
        var productOwnerId = request.ProductOwnerPersonId.HasValue ? await ResolvePersonInternalIdAsync(request.ProductOwnerPersonId.Value, cancellationToken) : null;
        var technicalLeadId = request.TechnicalLeadPersonId.HasValue ? await ResolvePersonInternalIdAsync(request.TechnicalLeadPersonId.Value, cancellationToken) : null;
        var functionalOwnerId = request.FunctionalOwnerPersonId.HasValue ? await ResolvePersonInternalIdAsync(request.FunctionalOwnerPersonId.Value, cancellationToken) : null;
        var sponsorId = request.SponsorOrganizationUnitId.HasValue
            ? await ResolveInternalIdAsync(_db.OrganizationUnits.IgnoreQueryFilters().AsNoTracking(), request.SponsorOrganizationUnitId.Value, cancellationToken)
            : null;
        if (request.TribeId.HasValue && !tribeId.HasValue)
        {
            throw new InvalidOperationException("La Tribe seleccionada no existe o ya no está disponible.");
        }
        if (request.OwnerPersonId.HasValue && !ownerId.HasValue
            || request.ProductOwnerPersonId.HasValue && !productOwnerId.HasValue
            || request.TechnicalLeadPersonId.HasValue && !technicalLeadId.HasValue
            || request.FunctionalOwnerPersonId.HasValue && !functionalOwnerId.HasValue)
        {
            throw new InvalidOperationException("Uno o más responsables seleccionados no existen o están inactivos.");
        }
        if (request.SponsorOrganizationUnitId.HasValue && !sponsorId.HasValue)
        {
            throw new InvalidOperationException("La unidad organizativa patrocinadora no existe o está inactiva.");
        }
        var requestedProcessPublicIds = request.BusinessProcessIds
            .Where(x => x != Guid.Empty)
            .Distinct()
            .ToArray();
        if (kind != AgileStructureKinds.Tribe && requestedProcessPublicIds.Length > 0)
        {
            throw new InvalidOperationException("Los Procesos de Negocio sólo pueden asociarse directamente con una Tribe.");
        }
        var internalBusinessProcessIds = Array.Empty<long>();
        if (requestedProcessPublicIds.Length > 0)
        {
            var processes = await _db.BusinessProcesses.AsNoTracking().IgnoreQueryFilters()
                .Where(x => requestedProcessPublicIds.Contains(x.PublicId) && !x.IsDeleted && !x.CreationPending)
                .Select(x => new { x.Id, x.PublicId, x.Status })
                .ToArrayAsync(cancellationToken);
            if (processes.Length != requestedProcessPublicIds.Length)
            {
                throw new InvalidOperationException("Uno o más Procesos de Negocio no existen o fueron eliminados.");
            }
            var existingProcessIds = currentStructureId.HasValue
                ? await _db.AgileTribeBusinessProcesses.AsNoTracking().IgnoreQueryFilters()
                    .Where(x => x.AgileTribeId == currentStructureId.Value && !x.IsDeleted)
                    .Select(x => x.BusinessProcessId)
                    .ToArrayAsync(cancellationToken)
                : Array.Empty<long>();
            if (processes.Any(x => !IsActive(x.Status) && !existingProcessIds.Contains(x.Id)))
            {
                throw new InvalidOperationException("No se puede agregar un Proceso de Negocio inactivo a la Tribe.");
            }
            var internalByPublicId = processes.ToDictionary(x => x.PublicId, x => x.Id);
            internalBusinessProcessIds = requestedProcessPublicIds.Select(x => internalByPublicId[x]).ToArray();
        }
        return request with
        {
            InternalTribeId = tribeId,
            InternalOwnerPersonId = ownerId,
            InternalProductOwnerPersonId = productOwnerId,
            InternalTechnicalLeadPersonId = technicalLeadId,
            InternalFunctionalOwnerPersonId = functionalOwnerId,
            InternalSponsorOrganizationUnitId = sponsorId,
            BusinessProcessIds = requestedProcessPublicIds,
            InternalBusinessProcessIds = internalBusinessProcessIds
        };
    }

    private async Task<SaveAgileStructureRoleConfigurationRequest> ResolveStructureRoleConfigurationRequestAsync(
        string kind,
        SaveAgileStructureRoleConfigurationRequest request,
        CancellationToken cancellationToken
    )
    {
        if (request.StructureId == Guid.Empty || request.AgileRoleId == Guid.Empty)
        {
            throw new InvalidOperationException("La estructura y el Rol Agile son obligatorios.");
        }
        var structureId = await ResolveStructureInternalIdAsync(kind, request.StructureId, cancellationToken)
            ?? throw new InvalidOperationException("La estructura seleccionada no existe o fue eliminada.");
        var agileRoleId = await ResolveAgileRoleInternalIdAsync(request.AgileRoleId, cancellationToken)
            ?? throw new InvalidOperationException("El Rol Agile seleccionado no existe o no está activo.");
        var technicalRoleIds = request.TechnicalRoleIds is null
            ? null
            : await ResolveInternalIdsAsync(_db.TechnicalRoles.IgnoreQueryFilters().AsNoTracking(), request.TechnicalRoleIds, 500, "roles técnicos", cancellationToken);
        var technicalPermissionIds = request.TechnicalPermissionIds is null
            ? null
            : await ResolveInternalIdsAsync(_db.TechnicalPermissions.IgnoreQueryFilters().AsNoTracking(), request.TechnicalPermissionIds, 1000, "permisos técnicos", cancellationToken);
        return request with
        {
            InternalStructureId = structureId,
            InternalAgileRoleId = agileRoleId,
            InternalTechnicalRoleIds = technicalRoleIds,
            InternalTechnicalPermissionIds = technicalPermissionIds
        };
    }

    private async Task<SavePersonAgileRoleAssignmentRequest> ResolvePersonAgileRoleAssignmentRequestAsync(
        string kind,
        SavePersonAgileRoleAssignmentRequest request,
        CancellationToken cancellationToken
    )
    {
        if (request.PersonId == Guid.Empty || request.StructureId == Guid.Empty || request.AgileRoleId == Guid.Empty)
        {
            throw new InvalidOperationException("Identidad, estructura y Rol Agile son obligatorios.");
        }
        var personId = await ResolvePersonInternalIdAsync(request.PersonId, cancellationToken)
            ?? throw new InvalidOperationException("La Identidad seleccionada no existe o está inactiva.");
        var structureId = await ResolveStructureInternalIdAsync(kind, request.StructureId, cancellationToken)
            ?? throw new InvalidOperationException("La estructura seleccionada no existe o fue eliminada.");
        var agileRoleId = await ResolveAgileRoleInternalIdAsync(request.AgileRoleId, cancellationToken)
            ?? throw new InvalidOperationException("El Rol Agile seleccionado no existe o no está activo.");
        return request with
        {
            InternalPersonId = personId,
            InternalStructureId = structureId,
            InternalAgileRoleId = agileRoleId
        };
    }

    private async Task EnsureNoTribeAndSquadAssignmentConflictAsync(
        IQueryable<PersonAgileRoleAssignment> currentAssignments,
        string structureType,
        long structureId,
        CancellationToken cancellationToken
    )
    {
        bool hasConflict;
        switch (structureType)
        {
            case AgileStructureKinds.Tribe:
                hasConflict = await (
                    from assignment in currentAssignments
                    join squad in _db.AgileSquads.IgnoreQueryFilters()
                        on assignment.SquadId equals (long?)squad.Id
                    where !squad.IsDeleted && squad.TribeId == structureId
                    select assignment.Id
                ).AnyAsync(cancellationToken);
                break;
            case AgileStructureKinds.Squad:
                var tribeId = await _db.AgileSquads.IgnoreQueryFilters()
                    .Where(x => x.Id == structureId && !x.IsDeleted)
                    .Select(x => (long?)x.TribeId)
                    .SingleOrDefaultAsync(cancellationToken)
                    ?? throw new InvalidOperationException("El Squad seleccionado no existe o fue eliminado.");
                hasConflict = await currentAssignments
                    .AnyAsync(x => x.TribeId == tribeId, cancellationToken);
                break;
            default:
                return;
        }

        if (hasConflict)
        {
            throw new InvalidOperationException(
                "La Identidad no puede tener asignaciones vigentes o pendientes con Roles Agile en una Tribe y en uno de sus Squads. Retire o cancele la asignación existente antes de crear la nueva.");
        }
    }

    private static async Task<long?> ResolveInternalIdAsync<TEntity>(
        IQueryable<TEntity> query,
        Guid id,
        CancellationToken cancellationToken
    )
        where TEntity : PublicEntity

    {
        return id == Guid.Empty
            ? null
            : await query.Where(x => x.PublicId == id && !x.IsDeleted).Select(x => (long?)x.Id).FirstOrDefaultAsync(cancellationToken);
    }

    private static async Task<long[]> ResolveInternalIdsAsync<TEntity>(
        IQueryable<TEntity> query,
        IReadOnlyList<Guid> ids,
        int maximum,
        string label,
        CancellationToken cancellationToken
    )
        where TEntity : PublicEntity
    {
        if (ids.Any(id => id == Guid.Empty))
        {
            throw new InvalidOperationException($"Uno o más {label} no tienen un identificador público válido.");
        }
        var requested = ids.Distinct().ToArray();
        if (requested.Length > maximum)
        {
            throw new InvalidOperationException($"No pueden seleccionarse más de {maximum} {label}.");
        }
        var resolved = await query.Where(x => requested.Contains(x.PublicId) && !x.IsDeleted)
            .Select(x => new { x.PublicId, x.Id })
            .ToArrayAsync(cancellationToken);
        if (resolved.Length != requested.Length)
        {
            throw new InvalidOperationException($"Uno o más {label} no existen o están inactivos.");
        }
        return resolved.OrderBy(x => x.PublicId).Select(x => x.Id).ToArray();
    }

    private async Task<IReadOnlyList<long>> ResolvePeopleForStructureAsync(
        string kind,
        long structureId,
        CancellationToken cancellationToken
    )
    {
        if (kind == AgileStructureKinds.Tribe)
        {
            var tribeRows = await AgileRawSqlStore.QueryAsync(_db,
                "SELECT DISTINCT assignment.PersonId FROM sataxis.PersonAgileRoleAssignment assignment LEFT JOIN sataxis.AgileSquad squad ON squad.Id=assignment.SquadId AND squad.IsDeleted=0 WHERE (assignment.TribeId=@id OR squad.TribeId=@id) AND assignment.IsDeleted=0 AND assignment.PersonId IS NOT NULL AND assignment.Status NOT IN(N'Removido',N'Removed');",
                cancellationToken, Params(("@id", structureId)));
            return tribeRows.Select(x => ReadLong(x, "PersonId")).Where(x => x > 0).Distinct().OrderBy(x => x).ToArray();
        }
        var column = kind switch
        {
            AgileStructureKinds.Squad => "SquadId",
            AgileStructureKinds.Chapter => "ChapterId",
            _ => "GuildId"
        };
        var rows = await AgileRawSqlStore.QueryAsync(_db,
            $"SELECT DISTINCT PersonId FROM sataxis.PersonAgileRoleAssignment WHERE {column}=@id AND IsDeleted=0 AND PersonId IS NOT NULL AND Status NOT IN(N'Removido',N'Removed');",
            cancellationToken, Params(("@id", structureId)));
        return rows.Select(x => ReadLong(x, "PersonId")).Where(x => x > 0).Distinct().OrderBy(x => x).ToArray();
    }

    private async Task<IReadOnlyList<long>> ResolvePeopleForStructureRoleConfigurationAsync(
        string kind,
        long structureId,
        long agileRoleId,
        CancellationToken cancellationToken
    )
    {
        var column = kind switch
        {
            AgileStructureKinds.Tribe => "TribeId",
            AgileStructureKinds.Squad => "SquadId",
            AgileStructureKinds.Chapter => "ChapterId",
            _ => "GuildId"
        };
        var rows = await AgileRawSqlStore.QueryAsync(_db,
            $"SELECT DISTINCT PersonId FROM sataxis.PersonAgileRoleAssignment WHERE {column}=@id AND AgileRoleId=@agileRoleId AND IsDeleted=0 AND PersonId IS NOT NULL AND Status IN(N'Activo',N'Active',N'Temporal',N'Pendiente de baja',N'Baja fallida');",
            cancellationToken, Params(("@id", structureId), ("@agileRoleId", agileRoleId)));
        return rows.Select(x => ReadLong(x, "PersonId")).Where(x => x > 0).Distinct().OrderBy(x => x).ToArray();
    }

    private async Task<StructureRoleConfigurationTechnicalAccess> LoadStructureRoleConfigurationTechnicalAccessAsync(
        string? structureType,
        long? structureId,
        long? agileRoleId,
        CancellationToken cancellationToken
    )
    {
        var today = DateTimeOffset.UtcNow;
        var query = _db.AgileStructureRoleConfigurations.IgnoreQueryFilters().AsNoTracking()
            .Where(x => !x.IsDeleted && x.Status == "Activo"
                && (!x.ValidFrom.HasValue || x.ValidFrom.Value <= today)
                && (!x.ValidTo.HasValue || x.ValidTo.Value > today));
        if (!string.IsNullOrWhiteSpace(structureType) && structureId.HasValue)
        {
            query = query.Where(x => x.StructureType == structureType && x.StructureId == structureId.Value);
        }
        if (agileRoleId.HasValue)
        {
            query = query.Where(x => x.AgileRoleId == agileRoleId.Value);
        }
        var structureRoleConfigurationIds = await query.Select(x => x.Id).ToArrayAsync(cancellationToken);
        if (structureRoleConfigurationIds.Length == 0)
        {
            return new StructureRoleConfigurationTechnicalAccess(Array.Empty<long>(), Array.Empty<long>());
        }

        var roleIds = await _db.AgileStructureRoleTechnicalRoles.AsNoTracking()
            .Where(x => structureRoleConfigurationIds.Contains(x.AgileStructureRoleConfigurationId))
            .Select(x => x.TechnicalRoleId)
            .Distinct()
            .OrderBy(x => x)
            .ToArrayAsync(cancellationToken);
        var permissionIds = await _db.AgileStructureRoleTechnicalPermissions.AsNoTracking()
            .Where(x => structureRoleConfigurationIds.Contains(x.AgileStructureRoleConfigurationId))
            .Select(x => x.TechnicalPermissionId)
            .Distinct()
            .OrderBy(x => x)
            .ToArrayAsync(cancellationToken);
        return new StructureRoleConfigurationTechnicalAccess(roleIds, permissionIds);
    }

    private async Task<TechnicalAccessDiff> BuildTechnicalAccessDiffAsync(
        IEnumerable<long> beforeRoleIds,
        IEnumerable<long> afterRoleIds,
        IEnumerable<long> beforePermissionIds,
        IEnumerable<long> afterPermissionIds,
        CancellationToken cancellationToken
    )
    {
        var beforeRoles = beforeRoleIds.Where(x => x > 0).ToHashSet();
        var afterRoles = afterRoleIds.Where(x => x > 0).ToHashSet();
        var beforePermissions = beforePermissionIds.Where(x => x > 0).ToHashSet();
        var afterPermissions = afterPermissionIds.Where(x => x > 0).ToHashSet();
        var roleIds = beforeRoles.Union(afterRoles).ToArray();
        var permissionIds = beforePermissions.Union(afterPermissions).ToArray();
        var roleRows = await _db.TechnicalRoles.IgnoreQueryFilters().AsNoTracking()
            .Where(x => roleIds.Contains(x.Id))
            .Select(x => new { x.Id, x.PublicId, x.Code, x.Name })
            .ToListAsync(cancellationToken);
        var permissionRows = await (
            from permission in _db.TechnicalPermissions.IgnoreQueryFilters().AsNoTracking()
            join resource in _db.TechnicalAccessResources.IgnoreQueryFilters().AsNoTracking()
                on permission.TechnicalAccessResourceId equals resource.Id
            where permissionIds.Contains(permission.Id)
            select new { permission.Id, permission.PublicId, permission.Code, permission.Name })
            .ToListAsync(cancellationToken);
        var roleCatalog = roleRows.ToDictionary(
            x => x.Id,
            x => new AccessChangeItem(x.PublicId, x.Code, x.Name, "Plataforma técnica"));
        var permissionCatalog = permissionRows.ToDictionary(
            x => x.Id,
            x => new AccessChangeItem(x.PublicId, x.Code, x.Name, "Plataforma técnica"));

        AccessChangeItem Role(
            long id
        )
        {
            return roleCatalog.GetValueOrDefault(id)
            ?? throw new InvalidOperationException("No se encontró el Rol Técnico usado para calcular el cambio de acceso.");
        }
        AccessChangeItem TechnicalPermission(
            long id
        )
        {
            return permissionCatalog.GetValueOrDefault(id)
            ?? throw new InvalidOperationException("No se encontró el Permiso Técnico usado para calcular el cambio de acceso.");
        }

        return new TechnicalAccessDiff(
            afterRoles.Except(beforeRoles).OrderBy(x => x).Select(Role).ToArray(),
            beforeRoles.Except(afterRoles).OrderBy(x => x).Select(Role).ToArray(),
            afterPermissions.Except(beforePermissions).OrderBy(x => x).Select(TechnicalPermission).ToArray(),
            beforePermissions.Except(afterPermissions).OrderBy(x => x).Select(TechnicalPermission).ToArray());
    }

    private async Task<QueuedGovernedTask> QueueAsync(
        string entityType,
        long entityId,
        string jobType,
        string operationType,
        string summary,
        string? reason,
        string beforeJson,
        string afterJson,
        IReadOnlyCollection<long> personIds,
        CancellationToken cancellationToken,
        IReadOnlyList<AccessChangeItem>? addedRoles = null,
        IReadOnlyList<AccessChangeItem>? removedRoles = null,
        IReadOnlyList<AccessChangeItem>? addedPermissions = null,
        IReadOnlyList<AccessChangeItem>? removedPermissions = null,
        UpdateIntent? updateIntent = null,
        string? baseRowVersion = null,
        IReadOnlyList<string>? operationTypes = null,
        string? modelDefinitionJson = null,
        IReadOnlyList<string>? requiredPermissions = null
    )
    {
        var response = await _tasks.PrepareEntityAsync(new PrepareEntityAccessChangeTaskRequest(
            entityType,
            entityId,
            jobType,
            operationType,
            summary,
            reason,
            beforeJson,
            afterJson,
            personIds.Distinct().Where(x => x > 0).ToArray(),
            Execute: true,
            DryRun: false,
            AddedRoles: addedRoles,
            RemovedRoles: removedRoles,
            AddedPermissions: addedPermissions,
            RemovedPermissions: removedPermissions,
            ModelDefinitionJson: modelDefinitionJson,
            UpdateIntent: updateIntent,
            BaseRowVersion: baseRowVersion,
            OperationTypes: operationTypes,
            RequiredResourcePermissionKeys: requiredPermissions),
            cancellationToken);
        if ((int)response.Status >= 400)
        {
            var preparedError = ReadUseCaseResponseMessage(response.Value);
            var message = string.IsNullOrWhiteSpace(preparedError)
                ? "No pudo crearse la tarea gobernada; la transacción del modelo fue revertida."
                : $"No pudo crearse la tarea gobernada: {preparedError}";
            throw new InvalidOperationException(message);
        }
        if (response.Value is not AccessChangeTaskDto task)
        {
            throw new InvalidOperationException("La tarea gobernada fue creada sin devolver su identificador.");
        }
        await new AgileReconciliationCheckpointService(_db).CaptureAsync(task.InternalId, entityType,
            entityId, afterJson, cancellationToken, preparing: true);
        if (operationType is ExecutionOperationTypes.Create or ExecutionOperationTypes.Delete)
            await CaptureRootLifecycleVersionAsync(entityType, entityId, task.InternalId, cancellationToken);
        using var payload = JsonDocument.Parse(task.PayloadJson);
        if (_audit is not null)
        {
            var context = payload.RootElement.TryGetProperty("reasonContext", out var savedContext)
                && savedContext.ValueKind == JsonValueKind.Object
                    ? OperationReasonContextStorage.Read(savedContext.GetRawText())
                    : null;
            if (context is null)
                throw new InvalidOperationException("La tarea Agile no conserva la procedencia de Motivo.");
            var capturedReason = payload.RootElement.TryGetProperty("reason", out var savedReason)
                && savedReason.ValueKind == JsonValueKind.String ? savedReason.GetString() ?? string.Empty : string.Empty;
            await _audit.WriteOperationReasonAsync("RequestAgileModelChange", nameof(ExecutionQueueItem), task.Id,
                new { EntityType = entityType, EntityId = entityId, Snapshot = beforeJson },
                new { EntityType = entityType, EntityId = entityId, Snapshot = afterJson },
                capturedReason, context, cancellationToken,
                module: "IAM", category: "Organización Agile",
                message: "Se registró una operación gobernada sobre el modelo Agile.");
        }
        var requiredApprovalCount = payload.RootElement.TryGetProperty("requiredApprovalCount", out var approvalCountValue)
            && approvalCountValue.TryGetInt32(out var parsedApprovalCount)
                ? Math.Max(0, parsedApprovalCount)
                : 0;
        return new QueuedGovernedTask(task.InternalId, requiredApprovalCount);
    }

    private static string? ReadUseCaseResponseMessage(
        object? value
    )
    {
        if (value is null)
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(JsonSerializer.Serialize(value));
            var root = document.RootElement;
            var extracted = ReadUseCaseResponseMessageFromElement(root);
            if (string.IsNullOrWhiteSpace(extracted))
            {
                return null;
            }
            return extracted;
        }
        catch
        {
            return null;
        }
    }

    private static string? ReadUseCaseResponseMessageFromElement(
        JsonElement value
    )
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            if (TryGetCaseInsensitiveString(value, "message", out var message))
            {
                return message;
            }
            if (TryGetCaseInsensitiveString(value, "error", out var error))
            {
                return error;
            }
            if (TryGetCaseInsensitiveProperty(value, "value", out var nested) && nested.ValueKind == JsonValueKind.Object)
            {
                var fromNested = ReadUseCaseResponseMessageFromElement(nested);
                if (!string.IsNullOrWhiteSpace(fromNested))
                {
                    return fromNested;
                }
            }
            if (TryGetCaseInsensitiveProperty(value, "Value", out var nestedPascal) && nestedPascal.ValueKind == JsonValueKind.Object)
            {
                var fromNested = ReadUseCaseResponseMessageFromElement(nestedPascal);
                if (!string.IsNullOrWhiteSpace(fromNested))
                {
                    return fromNested;
                }
            }
        }
        return null;
    }

    private static bool TryGetCaseInsensitiveProperty(
        JsonElement value,
        string propertyName,
        out JsonElement property
    )
    {
        foreach (var candidate in value.EnumerateObject())
        {
            if (string.Equals(candidate.Name, propertyName, StringComparison.OrdinalIgnoreCase))
            {
                property = candidate.Value;
                return true;
            }
        }
        property = default;
        return false;
    }

    private static bool TryGetCaseInsensitiveString(
        JsonElement value,
        string propertyName,
        out string? text
    )
    {
        if (TryGetCaseInsensitiveProperty(value, propertyName, out var property) && property.ValueKind == JsonValueKind.String)
        {
            text = property.GetString();
            return !string.IsNullOrWhiteSpace(text);
        }
        text = null;
        return false;
    }

    private async Task<AgileStructureModel> MapStructureModelAsync(
        string kind,
        IReadOnlyDictionary<string, object?> r,
        CancellationToken cancellationToken
    )
    {
        var id = ReadLong(r, "Id");
        var counts = await AgileRawSqlStore.QueryAsync(_db, AgileEffectiveAssignmentQuery.MembershipCte + """
SELECT
 (SELECT COUNT(DISTINCT m.PersonId) FROM EffectiveAgileMembership m
    WHERE (@kind=N'Tribe' AND m.TribeId=@id) OR (@kind=N'Squad' AND m.SquadId=@id)
       OR (@kind=N'Chapter' AND m.ChapterId=@id) OR (@kind=N'Guild' AND m.GuildId=@id)) MemberCount,
 (SELECT COUNT(1) FROM sataxis.AgileStructureRoleConfiguration WHERE StructureType=@kind AND StructureId=@id AND ISNULL(IsDeleted,0)=0) StructureRoleConfigurationCount;
""", cancellationToken, Params(("@kind", kind), ("@id", id), ("@effectiveAt", ReportReadScope.EffectiveAt ?? DateTimeOffset.UtcNow)));
        var c = counts.FirstOrDefault() ?? new Dictionary<string, object?>();
        var businessProcesses = await (
                from link in _db.AgileTribeBusinessProcesses.AsNoTracking().IgnoreQueryFilters()
                join process in _db.BusinessProcesses.AsNoTracking().IgnoreQueryFilters()
                    on link.BusinessProcessId equals process.Id
                where kind == AgileStructureKinds.Tribe
                      && link.AgileTribeId == id
                      && !link.IsDeleted
                      && !process.IsDeleted
                orderby process.Name, process.Code, link.Id
                select new { process.Id, process.PublicId })
            .ToArrayAsync(cancellationToken);
        var governedOperations = await GovernedOperationSummaryQuery.LatestByEntityAsync(
            _db,
            $"Agile{kind}",
            new Dictionary<long, Guid> { [id] = ReadGuid(r, "PublicId") },
            cancellationToken);
        var pendingOperations = await EntityPendingOperationSummaryQuery.VisibleAsync(
            _db, $"Agile{kind}", new Dictionary<long, Guid> { [id] = ReadGuid(r, "PublicId") }, governedOperations, cancellationToken);
        var operations = governedOperations.GetValueOrDefault(id) ?? [];
        return new AgileStructureModel(
            ReadGuid(r, "PublicId"), kind, ReadString(r, "Code"), ReadString(r, "Name"), ReadString(r, "Description"), ReadString(r, "Objective"),
            ReadString(r, "Status", "Activo"), ReadDate(r, "StartDate"), ReadDate(r, "EndDate"), ReadNullableGuid(r, "TribePublicId"), ReadString(r, "TribeName"),
            ReadNullableGuid(r, "OwnerPersonPublicId"), ReadString(r, "OwnerPersonDisplayName"), ReadNullableGuid(r, "ProductOwnerPersonPublicId"), ReadString(r, "ProductOwnerDisplayName"),
            ReadNullableGuid(r, "TechnicalLeadPersonPublicId"), ReadString(r, "TechnicalLeadDisplayName"), ReadNullableGuid(r, "FunctionalOwnerPersonPublicId"), ReadString(r, "FunctionalOwnerDisplayName"),
            ReadNullableGuid(r, "SponsorOrganizationUnitPublicId"), ReadString(r, "SponsorOrganizationUnitName"),
            checked((int)ReadLong(c, "MemberCount")), checked((int)ReadLong(c, "StructureRoleConfigurationCount")), operations.Count(IsActiveGovernedOperation), EncodeRowVersion(r.TryGetValue("RowVersion", out var rv) ? rv : null),
            id, ReadNullableLong(r, "TribeId"), ReadNullableLong(r, "OwnerPersonId"), ReadNullableLong(r, "ProductOwnerPersonId"), ReadNullableLong(r, "TechnicalLeadPersonId"), ReadNullableLong(r, "FunctionalOwnerPersonId"), ReadNullableLong(r, "SponsorOrganizationUnitId"))
        {
            PendingOperations = pendingOperations.GetValueOrDefault(id) ?? [],
            BusinessProcessIds = businessProcesses.Select(x => x.PublicId).ToArray(),
            GovernedOperations = operations,
            InternalBusinessProcessIds = businessProcesses.Select(x => x.Id).ToArray()
        };
    }

    private static bool IsActiveGovernedOperation(GovernedOperationSummaryDto operation) =>
        operation.BlocksEntityOperations;

    private static AgileStructureListItem MapStructureList(
        IReadOnlyDictionary<string, object?> r
    )
    {
        return new(
            ReadGuid(r, "PublicId"),
            ReadString(r, "Kind"),
            ReadString(r, "Code"),
            ReadString(r, "Name"),
            ReadString(r, "ParentName"),
            ReadString(r, "OwnerName"),
            ReadString(r, "Status"),
            ReadDate(r, "ValidFrom"),
            ReadDate(r, "ValidTo"),
            checked((int)ReadLong(r, "MemberCount")),
            checked((int)ReadLong(r, "StructureRoleConfigurationCount")),
            checked((int)ReadLong(r, "PendingChangeCount")),
            ReadLong(r, "InternalId"),
            ReadNullableString(r, "ProductOwnerName"),
            ReadNullableString(r, "TechnicalLeadName"),
            ReadNullableString(r, "FunctionalOwnerName")
        );
    }

    private static AgileStructureRoleConfigurationItem MapStructureRoleConfiguration(
        IReadOnlyDictionary<string, object?> r
    )
    {
        return new(ReadGuid(r, "Id"), ReadGuid(r, "AgileRoleId"), ReadString(r, "AgileRoleCode"), ReadString(r, "AgileRoleName"), ReadString(r, "StructureType"), ReadGuid(r, "StructureId"), ReadString(r, "StructureName"), ReadDate(r, "ValidFrom"), ReadDate(r, "ValidTo"), ReadString(r, "Status"), ReadGuidList(r, "TechnicalRoleIds"), ReadGuidList(r, "TechnicalPermissionIds"), checked((int)ReadLong(r, "AssignedPeople")), ReadNullableGuid(r, "ExecutionQueueItemId"), ReadString(r, "ExecutionQueueItemStatus"), ReadLong(r, "InternalId"))
        {
            RowVersion = Convert.ToBase64String((byte[])r["RowVersion"]!),
            TechnicalRoleCount = checked((int)ReadLong(r, "TechnicalRoleCount")),
            TechnicalPermissionCount = checked((int)ReadLong(r, "TechnicalPermissionCount"))
        };
    }

    private static PersonAgileRoleAssignmentItem MapPersonAgileRoleAssignment(
        IReadOnlyDictionary<string, object?> r
    )
    {
        return new(ReadGuid(r, "Id"), ReadGuid(r, "PersonId"), ReadString(r, "PersonName"), ReadString(r, "EmployeeNumber"), ReadString(r, "Email"), ReadString(r, "PositionName"), ReadString(r, "OrganizationUnitName"), ReadString(r, "AssignmentMode"), ReadString(r, "StructureType"), ReadGuid(r, "StructureId"), ReadString(r, "StructureName"), ReadGuid(r, "AgileRoleId"), ReadString(r, "AgileRoleCode"), ReadString(r, "AgileRoleName"), ReadDate(r, "StartDate"), ReadDate(r, "EndDate"), ReadDate(r, "RemovalRequestedAt"), ReadDate(r, "RemovalCompletedAt"), ReadDate(r, "RemovalFailedAt"), ReadString(r, "RemovalReason"), ReadString(r, "RemovalFailure"), ReadString(r, "Status"), checked((int)ReadLong(r, "DerivedTechnicalPermissionCount")), checked((int)ReadLong(r, "UnexpectedTechnicalPermissionCount")), checked((int)ReadLong(r, "SoDConflictCount")), ReadNullableGuid(r, "ExecutionQueueItemId"), ReadString(r, "ExecutionQueueItemStatus"), ReadLong(r, "InternalId"))
        {
            RowVersion = Convert.ToBase64String((byte[])r["RowVersion"]!),
            EffectiveValidity = ReadAssignmentEffectiveValidity(r)
        };
    }

    private static AgileValidityPeriod? ReadAssignmentEffectiveValidity(IReadOnlyDictionary<string, object?> row)
    {
        if (row["RoleStatus"] is not string roleStatus || !EffectiveAccessCalculationService.IsActive(roleStatus)
            || row["ConfigurationStatus"] is not string configurationStatus || !EffectiveAccessCalculationService.IsActive(configurationStatus)
            || row["StructureStatus"] is not string structureStatus || !EffectiveAccessCalculationService.IsActive(structureStatus)
            || row["ParentStatus"] is not string parentStatus || !EffectiveAccessCalculationService.IsActive(parentStatus))
        {
            return null;
        }

        return new AgileValidityPeriod(ReadDate(row, "StartDate"), ReadDate(row, "EndDate"))
            .Intersect(new(ReadDate(row, "RoleValidFrom"), ReadDate(row, "RoleValidTo")))
            .Intersect(new(ReadDate(row, "ConfigurationValidFrom"), ReadDate(row, "ConfigurationValidTo")))
            .Intersect(new(ReadDate(row, "StructureStartDate"), ReadDate(row, "StructureEndDate")))
            .Intersect(new(ReadDate(row, "ParentStartDate"), ReadDate(row, "ParentEndDate")));
    }

    private static (long TribeId, string TribeCode, string TribeName, long SquadId, string SquadCode, string SquadName, long ChapterId, string ChapterCode, string ChapterName, long GuildId, string GuildCode, string GuildName) StructureIds(
        string kind,
        long id,
        string code,
        string name
    )
    {
        return kind switch
        {
            AgileStructureKinds.Tribe => (id, code, name, 0, "", "", 0, "", "", 0, "", ""),
            AgileStructureKinds.Squad => (0, "", "", id, code, name, 0, "", "", 0, "", ""),
            AgileStructureKinds.Chapter => (0, "", "", 0, "", "", id, code, name, 0, "", ""),
            _ => (0, "", "", 0, "", "", 0, "", "", id, code, name)
        };
    }

    private static (long? TribeId, long? SquadId, long? ChapterId, long? GuildId) RoleStructureIds(
        string kind,
        long id
    )
    {
        return kind switch
        {
            AgileStructureKinds.Tribe => (id, null, null, null),
            AgileStructureKinds.Squad => (null, id, null, null),
            AgileStructureKinds.Chapter => (null, null, id, null),
            AgileStructureKinds.Guild => (null, null, null, id),
            _ => throw new InvalidOperationException("Tipo de estructura Agile no soportado.")
        };
    }

    private static string ResolveParentKey(
        string parentName,
        IEnumerable<AgileTransverseNode> nodes
    )
    {
        return nodes.FirstOrDefault(x => x.Kind == AgileStructureKinds.Tribe && string.Equals(x.Name, parentName, StringComparison.OrdinalIgnoreCase))?.Key ?? string.Empty;
    }

    private static string Table(
        string kind
    )
    {
        return kind switch
    {
        AgileStructureKinds.Tribe => "AgileTribe",
        AgileStructureKinds.Squad => "AgileSquad",
        AgileStructureKinds.Chapter => "AgileChapter",
        AgileStructureKinds.Guild => "AgileGuild",
        _ => throw new InvalidOperationException("Tipo de estructura Agile no soportado.")
    };
    }

    private static string Clean(
        string? value,
        string fallback = ""
    )
    {
        return string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
    }
    private static long[] NormalizeIds(
        IReadOnlyList<long> values,
        int maximum,
        string label
    )
    {
        var result = values.Where(x => x > 0).Distinct().OrderBy(x => x).ToArray();
        if (result.Length > maximum)
        {
            throw new InvalidOperationException($"No pueden seleccionarse más de {maximum} {label}.");
        }
        return result;
    }
    private static bool IsActive(
        string? value
    )
    {
        return string.Equals(value, "Activo", StringComparison.OrdinalIgnoreCase) || string.Equals(value, "Active", StringComparison.OrdinalIgnoreCase);
    }
    private static string NormalizeStructureRoleConfigurationStatus(string? value)
    {
        var status = Clean(value, "Activo");
        AgileStructureRoleConfigurationStatuses.EnsureValid(status);
        return status;
    }
    private static string NormalizeStatusFilter(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        if (string.Equals(value, "Activo", StringComparison.OrdinalIgnoreCase)
            || string.Equals(value, "Active", StringComparison.OrdinalIgnoreCase))
        {
            return "Activo";
        }

        if (string.Equals(value, "Inactivo", StringComparison.OrdinalIgnoreCase)
            || string.Equals(value, "Inactive", StringComparison.OrdinalIgnoreCase))
        {
            return "Inactivo";
        }

        throw new ValidationException("El filtro de estado debe ser Activo o Inactivo.");
    }
    private static string ResolveUpdateOperation(
        string? previousStatus,
        string? resultingStatus
    )
    {
        var wasActive = IsActive(previousStatus);
        var willBeActive = IsActive(resultingStatus);
        if (wasActive == willBeActive)
        {
            return ExecutionOperationTypes.UpdateAttributes;
        }

        return willBeActive
            ? ExecutionOperationTypes.Activate
            : ExecutionOperationTypes.Deactivate;
    }
    private static bool SupportsStructureValidity(
        string kind
    )
    {
        return kind is AgileStructureKinds.Tribe or AgileStructureKinds.Squad;
    }
    private static string EncodeRowVersion(
        object? value
    )
    {
        return value is byte[] bytes && bytes.Length > 0 ? Convert.ToBase64String(bytes) : string.Empty;
    }
    private static byte[]? DecodeRowVersion(
        string? value
    )
    { if (string.IsNullOrWhiteSpace(value))
    {
        return null;
    } try { return Convert.FromBase64String(value); } catch { throw new InvalidOperationException("La versión de concurrencia de la ficha no es válida. Recargue el registro."); } }

    private static Dictionary<string, object?> Params(
        params (string Name, object? Value)[] values
    )
    {
        return values.ToDictionary(x => x.Name, x => x.Value, StringComparer.OrdinalIgnoreCase);
    }

    private async Task<object?> ScalarAsync(
        string sql,
        DbTransaction transaction,
        CancellationToken cancellationToken,
        Dictionary<string, object?> parameters
    )
    {
        var connection = transaction.Connection ?? throw new InvalidOperationException("La transacción SQL no tiene conexión.");
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        command.CommandType = CommandType.Text;
        AddParameters(command, parameters);
        var result = await command.ExecuteScalarAsync(cancellationToken);
        return result is DBNull ? null : result;
    }

    private async Task<long> ScalarLongAsync(
        string sql,
        DbTransaction transaction,
        CancellationToken cancellationToken,
        Dictionary<string, object?> parameters
    )
    {
        return Convert.ToInt64(await ScalarAsync(sql, transaction, cancellationToken, parameters) ?? 0L);
    }

    private async Task ExecuteAsync(
        string sql,
        DbTransaction transaction,
        CancellationToken cancellationToken,
        Dictionary<string, object?> parameters
    )
    {
        var connection = transaction.Connection ?? throw new InvalidOperationException("La transacción SQL no tiene conexión.");
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        command.CommandType = CommandType.Text;
        AddParameters(command, parameters);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static void AddParameters(
        DbCommand command,
        IReadOnlyDictionary<string, object?> values
    )
    {
        foreach (var item in values)
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = item.Key;
            parameter.Value = item.Value ?? DBNull.Value;
            command.Parameters.Add(parameter);
        }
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
        string name,
        string fallback = ""
    )
    {
        return row.TryGetValue(name, out var value) && value is not null && value is not DBNull ? Convert.ToString(value) ?? fallback : fallback;
    }
    private static string? ReadNullableString(
        IReadOnlyDictionary<string, object?> row,
        string name
    )
    {
        if (row.TryGetValue(name, out var value) && value is not null && value is not DBNull)
        {
            var str = Convert.ToString(value)?.Trim();
            return string.IsNullOrEmpty(str) ? null : str;
        }
        return null;
    }
    private static IReadOnlyList<long> ReadLongList(
        IReadOnlyDictionary<string, object?> row,
        string name
    )
    {
        return ReadString(row, name).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(value => long.TryParse(value, out var parsed) ? parsed : 0L)
            .Where(value => value > 0)
            .Distinct()
            .OrderBy(value => value)
            .ToArray();
    }
    private static Guid ReadGuid(
        IReadOnlyDictionary<string, object?> row,
        string name
    )
    {
        return row.TryGetValue(name, out var value) && value is Guid guid ? guid : Guid.TryParse(Convert.ToString(value), out var parsed) ? parsed : Guid.Empty;
    }
    private static Guid? ReadNullableGuid(
        IReadOnlyDictionary<string, object?> row,
        string name
    )
    {
        var value = ReadGuid(row, name);
        return value == Guid.Empty ? null : value;
    }
    private static IReadOnlyList<Guid> ReadGuidList(
        IReadOnlyDictionary<string, object?> row,
        string name
    )
    {
        return ReadString(row, name).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(value => Guid.TryParse(value, out var parsed) ? parsed : Guid.Empty)
            .Where(value => value != Guid.Empty)
            .Distinct()
            .OrderBy(value => value)
            .ToArray();
    }
    private static DateTimeOffset? ReadDate(
        IReadOnlyDictionary<string, object?> row,
        string name
    )
    {
        if (!row.TryGetValue(name, out var value) || value is null || value is DBNull)
        {
            return null;
        }
        if (value is DateTimeOffset offset)
        {
            return offset;
        }
        if (value is DateTime date)
        {
            return new DateTimeOffset(DateTime.SpecifyKind(date, DateTimeKind.Utc));
        }
        return DateTimeOffset.TryParse(Convert.ToString(value), out var parsed) ? parsed : null;
    }

    private static bool ReadBoolean(
        IReadOnlyDictionary<string, object?> row,
        string name,
        bool fallback = false
    )
    {
        if (!row.TryGetValue(name, out var value) || value is null || value is DBNull)
        {
            return fallback;
        }
        if (value is bool booleanValue)
        {
            return booleanValue;
        }
        if (value is int intValue)
        {
            return intValue != 0;
        }
        if (value is long longValue)
        {
            return longValue != 0;
        }
        return bool.TryParse(Convert.ToString(value), out var parsed) && parsed;
    }

    private sealed record TechnicalAccessDiff(
        IReadOnlyList<AccessChangeItem> AddedRoles,
        IReadOnlyList<AccessChangeItem> RemovedRoles,
        IReadOnlyList<AccessChangeItem> AddedPermissions,
        IReadOnlyList<AccessChangeItem> RemovedPermissions
    );

    private sealed record QueuedGovernedTask(
        long InternalId,
        int RequiredApprovalCount
    );

    private sealed record StructureRoleConfigurationTechnicalAccess(
        IReadOnlyList<long> RoleIds,
        IReadOnlyList<long> PermissionIds
    );
}
