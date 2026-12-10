using System.Data;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.Json;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Application.Persistence;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Querying;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class SysSecurityCatalogService : ISysSecurityCatalogService
{
    private readonly IApplicationDataSession _data;
    private readonly SATAxis.Application.Abstractions.IAuditWriter _audit;
    private readonly IAccessChangeTaskApplicationService? _tasks;
    private readonly SATAxis.Application.Abstractions.IResourcePermissionEvaluator? _permissions;

    public SysSecurityCatalogService(
        IApplicationDataSession data,
        SATAxis.Application.Abstractions.IAuditWriter audit,
        IAccessChangeTaskApplicationService? tasks = null,
        SATAxis.Application.Abstractions.IResourcePermissionEvaluator? permissions = null
    )
    {
        _data = data;
        _audit = audit;
        _tasks = tasks;
        _permissions = permissions;
    }

    public async Task<PagedResult<SysGroupResponse>> SearchGroupsAsync(
        SecurityCatalogSearchRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var page = request.Page <= 0 ? 1 : request.Page;
        var size = request.PageSize is <= 0 or > 1000 ? 50 : request.PageSize;
        var query = _data.QueryAll<SysGroup>().Where(x => !x.IsDeleted);
        if (!string.IsNullOrWhiteSpace(request.GroupSource))
            query = query.Where(x => x.GroupSource == request.GroupSource);
        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            query = SqlServerTextSearch.WhereContains(query, request.Search, SqlServerTextSearch.UsesSqlServer(_data),
                x => x.Code,
                x => x.Name,
                x => x.Description,
                x => x.ExternalAccountName);
        }
        if (request.IsActive.HasValue)
        {
            query = query.Where(x => x.IsActive == request.IsActive.Value);
        }
        var desc = string.Equals(request.SortDir, "desc", StringComparison.OrdinalIgnoreCase);
        query = ((request.SortBy ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "code" => desc ? query.OrderByDescending(x => x.Code) : query.OrderBy(x => x.Code),
            "name" => desc ? query.OrderByDescending(x => x.Name).ThenByDescending(x => x.Code) : query.OrderBy(x => x.Name).ThenBy(x => x.Code),
            "groupsource" => desc ? query.OrderByDescending(x => x.GroupSource) : query.OrderBy(x => x.GroupSource),
            "status" => desc ? query.OrderBy(x => x.IsActive) : query.OrderByDescending(x => x.IsActive),
            "isactive" => desc ? query.OrderByDescending(x => x.IsActive) : query.OrderBy(x => x.IsActive),
            "createdat" => desc ? query.OrderByDescending(x => x.CreatedAt) : query.OrderBy(x => x.CreatedAt),
            "updatedat" => desc ? query.OrderByDescending(x => x.UpdatedAt) : query.OrderBy(x => x.UpdatedAt),
            _ => desc ? query.OrderByDescending(x => x.Name).ThenByDescending(x => x.Code) : query.OrderBy(x => x.Name).ThenBy(x => x.Code)
        }).ThenBy(x => x.Id);
        var total = await query.CountAsync(cancellationToken);
        var items = await query.Skip((page - 1) * size).Take(size)
            .Select(group => new SysGroupResponse(
                group.PublicId,
                group.Code,
                group.Name,
                group.Description,
                group.GroupSource,
                group.ExternalAccountName,
                group.IsActive,
                _data.Query<SysGroupRole>().Any(relation => relation.SysGroupId == group.Id && relation.IsSystemAssignment),
                false,
                null) { CreatedAt = group.CreatedAt, UpdatedAt = group.UpdatedAt, RowVersion = group.RowVersion, CreationPending = group.CreationPending })
            .ToListAsync(cancellationToken);
        items = (await DecorateGroupDeletionStateAsync(items, cancellationToken)).ToList();
        return new PagedResult<SysGroupResponse>(items, total, page, size);
    }

    public async Task<SysGroupResponse?> GetGroupAsync(
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        var item = await _data.QueryAll<SysGroup>()
            .Where(x => x.PublicId == id && !x.IsDeleted)
            .Select(group => new SysGroupResponse(
                group.PublicId,
                group.Code,
                group.Name,
                group.Description,
                group.GroupSource,
                group.ExternalAccountName,
                group.IsActive,
                _data.Query<SysGroupRole>().Any(relation => relation.SysGroupId == group.Id && relation.IsSystemAssignment),
                false,
                null) { CreatedAt = group.CreatedAt, UpdatedAt = group.UpdatedAt, RowVersion = group.RowVersion, CreationPending = group.CreationPending })
            .FirstOrDefaultAsync(cancellationToken);
        if (item is null)
        {
            return null;
        }
        var groupId = await _data.QueryAll<SysGroup>().Where(x => x.PublicId == id).Select(x => x.Id).FirstOrDefaultAsync(cancellationToken);
        var roles = (await GetGroupRolesByInternalIdAsync(groupId, cancellationToken)).Value!;
        var users = await ReadGroupUsersAsync(groupId, item.GroupSource, cancellationToken);
        item = item with { SysRoleIds = roles.Items.Where(x => x.Assigned).Select(x => x.Id).Order().ToArray(),
            SysRoleCollectionVersion = roles.CollectionVersion, AssignedRoles = roles.Items.Where(x => x.Assigned).ToArray(),
            SysUserIds = users.Items.Select(x => x.Id).Order().ToArray(), SysUserCollectionVersion = users.Version, AssignedUsers = users.Items };
        return (await DecorateGroupDeletionStateAsync(new[] { item }, cancellationToken))[0];
    }

    public Task<OperationResult<SysGroupResponse>> CreateGroupAsync(SaveSysGroupRequest input, CancellationToken cancellationToken = default)
        => LocalModelChangeCatalog.SubmissionKey(_tasks) is Guid key
            ? SaveLocalGroupAsync(null, input, null, key, cancellationToken)
            : SaveGroupModelAsync(null, input, null, cancellationToken);

    public Task<OperationResult<SysGroupResponse>> UpdateGroupAsync(Guid id, PutSysGroupRequest request, CancellationToken cancellationToken = default)
        => LocalModelChangeCatalog.SubmissionKey(_tasks) is Guid key
            ? SaveLocalGroupAsync(id, request.ToSaveRequest(), request, key, cancellationToken)
            : SaveGroupModelAsync(id, request.ToSaveRequest(), request, cancellationToken);

    public async Task<UseCaseResponse> DeleteGroupAsync(Guid id, CancellationToken cancellationToken = default,
        string? operationReason = null)
    {
        if (LocalModelChangeCatalog.SubmissionKey(_tasks) is Guid key)
            return await DeleteLocalSysGroupAsync(id, operationReason, key, cancellationToken);
        var policy = await ActionGovernancePolicyResolver.ResolveAsync(SecurityDb, nameof(SysGroup), ExecutionOperationTypes.Delete, cancellationToken);
        var requirements = await OperationReasonPolicyResolver.ResolveAsync(SecurityDb,
            [new(nameof(SysGroup), ExecutionOperationTypes.Delete)], false, cancellationToken);
        return policy.ExecutionMode == ActionExecutionModes.Immediate
            ? await ApplyDeleteGroupAsync(id, null, null, cancellationToken, operationReason, requirements)
            : await PrepareGovernedDeleteGroupAsync(id, cancellationToken, operationReason, requirements);
    }

    public Task<UseCaseResponse> ApplyDeleteGroupByInternalIdAsync(
        long internalId,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    )
    {
        return ApplyDeleteGroupAsync(null, internalId, executionQueueItemId, cancellationToken);
    }

    internal async Task<UseCaseResponse> DeleteLocalSysGroupAsync(Guid id, string? operationReason, Guid submissionKey, CancellationToken ct)
    {
        var requirements = await OperationReasonPolicyResolver.ResolveAsync(SecurityDb,
            [new(nameof(SysGroup), ExecutionOperationTypes.Delete)], false, ct);
        var reason = OperationReasonRules.NormalizeAndValidate(operationReason, requirements.EffectiveMode);
        var result = await PrepareGovernedDeleteGroupAsync(id, ct, reason, requirements, submissionKey);
        return await ((AccessChangeTaskApplicationService)_tasks!).FinishLocalDeletionAsync(result, ct);
    }

    internal Task<string> ApplyLocalSysGroupDeletionAsync(ModelChangeRequest request, CancellationToken ct)
        => LocalCatalogDeletion.ConfirmAsync<SysGroup>(SecurityDb, request,
            () => ApplyDeleteGroupAsync(null, request.EntityId, null, ct, local: request), ct);

    private Task<UseCaseResponse> PrepareGovernedDeleteGroupAsync(
        Guid id,
        CancellationToken cancellationToken,
        string? operationReason,
        OperationReasonRequirements requirements,
        Guid? submissionKey = null
    )
    {
        return _data.ExecuteTransactionAsync(async transactionCancellationToken =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(SecurityDb, transactionCancellationToken);
            var group = await _data.QueryAll<SysGroup>().FirstOrDefaultAsync(x => x.PublicId == id, transactionCancellationToken);
            if (group is null)
            {
                return UseCaseResponse.NotFound("No se encontró el Grupo de acceso del Sistema.");
            }
            if (group.IsDeleted)
            {
                return UseCaseResponse.Ok(new { deleted = false, id = group.PublicId, reason = "already-deleted" });
            }

            var pendingTaskId = await PendingDeletionTaskIdAsync(ModelActionExecutionPolicies.SysGroupEntityType, group.Id, transactionCancellationToken);
            if (pendingTaskId.HasValue)
            {
                return PendingDelete(ModelActionExecutionPolicies.SysGroupEntityType, group.PublicId, pendingTaskId.Value, "El Grupo de acceso del Sistema ya tiene una eliminación pendiente.");
            }

            if (await ValidateGroupDeleteAsync(group, transactionCancellationToken) is { } blocked)
            {
                return blocked;
            }

            if (await HasSecurityChangeAsync(nameof(SysGroup), group.Id, transactionCancellationToken))
                return UseCaseResponse.Conflict("La entidad de seguridad tiene un cambio pendiente; espere su resolución.");

            var before = await SysGroupSnapshotAsync(group, transactionCancellationToken);
            var after = before with { IsDeleted = true };
            var reason = OperationReasonRules.NormalizeAndValidate(operationReason, requirements.EffectiveMode);
            var prepared = await LocalCatalogDeletion.PrepareAsync(_tasks!, group, submissionKey,
                new PrepareEntityAccessChangeTaskRequest(
                    ModelActionExecutionPolicies.SysGroupEntityType,
                    group.Id,
                    ExecutionQueueTypes.OperationalCatalogLifecycle,
                    ExecutionOperationTypes.Delete,
                    "Eliminar Grupo de acceso del Sistema",
                    reason,
                    JsonSerializer.Serialize(before),
                    JsonSerializer.Serialize(after),
                    Array.Empty<long>(),
                    Execute: true,
                    DryRun: false),
                transactionCancellationToken);
            if (submissionKey is null) await CaptureSecurityDeleteAsync(group, prepared, transactionCancellationToken);
            if ((int)prepared.Status < 400)
                await _audit.WriteCapturedOperationReasonAsync("RequestSysGroupDeletion", nameof(SysGroup), group.PublicId,
                    before, after, reason ?? string.Empty, requirements.EffectiveMode == OperationReasonMode.Required,
                    transactionCancellationToken, module: "Seguridad interna", category: "Autorización");
            return prepared;
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private Task<UseCaseResponse> ApplyDeleteGroupAsync(
        Guid? publicId,
        long? internalId,
        long? executionQueueItemId,
        CancellationToken cancellationToken,
        string? operationReason = null,
        OperationReasonRequirements? requirements = null,
        ModelChangeRequest? local = null
    )
    {
        return _data.ExecuteTransactionAsync(async transactionCancellationToken =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(SecurityDb, transactionCancellationToken);
            var group = publicId.HasValue
                ? await _data.QueryAll<SysGroup>().FirstOrDefaultAsync(x => x.PublicId == publicId.Value, transactionCancellationToken)
                : await _data.QueryAll<SysGroup>().FirstOrDefaultAsync(x => x.Id == internalId!.Value, transactionCancellationToken);
            if (group is null)
            {
                return UseCaseResponse.NotFound("No se encontró el Grupo de acceso del Sistema.");
            }
            await SecurityDb.Entry(group).ReloadAsync(transactionCancellationToken);
            var checkpoint = await ReadSecurityDeleteAsync(group, executionQueueItemId, transactionCancellationToken);
            if (checkpoint?.Applied == true) return UseCaseResponse.Ok(new { deleted = true, id = group.PublicId });
            if (local is null && checkpoint is null && !group.IsDeleted)
                await ModelChangeAdmissionGuard.RequireWriteAsync(SecurityDb, nameof(SysGroup), group.Id, transactionCancellationToken);
            if (checkpoint is null && await HasSecurityChangeAsync(nameof(SysGroup), group.Id, transactionCancellationToken))
                return UseCaseResponse.Conflict("La entidad de seguridad tiene un cambio pendiente; espere su resolución.");

            if (group.IsDeleted)
            {
                return UseCaseResponse.Ok(new { deleted = false, id = group.PublicId, executionQueueItemId, reason = "already-deleted" });
            }

            if (await ValidateGroupDeleteAsync(group, transactionCancellationToken) is { } blocked)
            {
                return blocked;
            }

            var before = await SysGroupSnapshotAsync(group, transactionCancellationToken);
            LocalCatalogDeletion.Require(local, group, before, before with { IsDeleted = true });
            if (requirements is not null)
                operationReason = OperationReasonRules.NormalizeAndValidate(operationReason, requirements.EffectiveMode);
            checkpoint?.RequireVersion(group.RowVersion);
            group.IsDeleted = true;
            group.DeletedAt = DateTimeOffset.UtcNow;
            await _data.SaveChangesAsync(transactionCancellationToken);
            await WriteSecurityDeletionAuditAsync(nameof(SysGroup), group.PublicId, before,
                before with { IsDeleted = true }, new { group.DeletedAt, executionQueueItemId },
                executionQueueItemId, operationReason, requirements, transactionCancellationToken, local);
            if (checkpoint is not null) await checkpoint.CompleteAsync(SecurityDb, [], transactionCancellationToken);
            await CatalogModelNotice.PublishAppliedAsync(SecurityDb, group, [ExecutionOperationTypes.Delete], transactionCancellationToken, executionQueueItemId, request: local);
            return UseCaseResponse.Ok(new { deleted = true, id = group.PublicId, executionQueueItemId });
        }, cancellationToken, IsolationLevel.Serializable);
    }

    public async Task<OperationResult<SysGroupRolesResponse>> GetGroupRolesAsync(
        Guid sysGroupId,
        CancellationToken cancellationToken = default
    )
    {
        return await _data.ExecuteTransactionAsync(async token =>
        {
            var internalId = await _data.QueryAll<SysGroup>().Where(x => x.PublicId == sysGroupId && !x.IsDeleted).Select(x => (long?)x.Id).FirstOrDefaultAsync(token);
            return internalId.HasValue
                ? await GetGroupRolesByInternalIdAsync(internalId.Value, token)
                : OperationResult<SysGroupRolesResponse>.NotFound();
        }, cancellationToken, System.Data.IsolationLevel.Serializable);
    }

    private async Task<OperationResult<SysGroupRolesResponse>> SyncGroupRolesImmediateAsync(
        Guid sysGroupId,
        IReadOnlyCollection<Guid> sysRoleIds,
        byte[] collectionVersion,
        OperationAuditReason auditReason,
        CancellationToken cancellationToken = default,
        bool validateAdministrator = true
    )
    {
        return await _data.ExecuteTransactionAsync(async transactionCancellationToken =>
        {
            var internalGroupId = await _data.QueryAll<SysGroup>().Where(x => x.PublicId == sysGroupId && !x.IsDeleted).Select(x => (long?)x.Id).FirstOrDefaultAsync(transactionCancellationToken);
            if (!internalGroupId.HasValue)
            {
                return OperationResult<SysGroupRolesResponse>.NotFound();
            }
            if (collectionVersion is not { Length: 32 })
                return OperationResult<SysGroupRolesResponse>.Validation("Debe indicar la versión de la colección leída antes de guardar.");
            var snapshot = await GetGroupRolesByInternalIdAsync(internalGroupId.Value, transactionCancellationToken);
            if (!snapshot.Value!.CollectionVersion.SequenceEqual(collectionVersion))
                return OperationResult<SysGroupRolesResponse>.Conflict("Las asignaciones o sus opciones cambiaron. Recargue los datos antes de guardar.");

            if (await PendingDeletionTaskIdAsync(ModelActionExecutionPolicies.SysGroupEntityType, internalGroupId.Value, transactionCancellationToken) is not null)
            {
                return OperationResult<SysGroupRolesResponse>.Validation("El Grupo de acceso del Sistema tiene una eliminación pendiente y sus Roles de acceso no pueden modificarse.");
            }

            var (selectedRoleIds, validationError) = await SysRoleAssignmentSynchronizer.ResolveSelectedRoleIdsAsync(
                _data,
                sysRoleIds,
                transactionCancellationToken
            );
            if (validationError is not null)
            {
                return OperationResult<SysGroupRolesResponse>.Validation(validationError);
            }

            var existingAssignments = await _data.Query<SysGroupRole>().AsNoTracking()
                .Where(assignment => assignment.SysGroupId == internalGroupId.Value
                    && _data.Query<SysRole>().Any(role => role.Id == assignment.SysRoleId))
                .ToListAsync(transactionCancellationToken);
            var (
                assignmentsToRemove,
                assignmentsToAdd,
                changedRoleIds,
                removesSystemAssignment
            ) = SysRoleAssignmentSynchronizer.CreatePlan(
                existingAssignments,
                selectedRoleIds,
                assignment => assignment.SysRoleId,
                assignment => assignment.IsSystemAssignment,
                roleId => new SysGroupRole
                {
                    SysGroupId = internalGroupId.Value,
                    SysRoleId = roleId
                }
            );
            if (removesSystemAssignment)
            {
                return OperationResult<SysGroupRolesResponse>.Validation(
                    "Los vínculos obligatorios creados por el sistema no se pueden quitar."
                );
            }

            if (await HasPendingDeletionAsync(
                    ModelActionExecutionPolicies.SysRoleEntityType,
                    changedRoleIds,
                    transactionCancellationToken
                ))
            {
                return OperationResult<SysGroupRolesResponse>.Validation(
                    "No se pueden modificar asignaciones de un Rol de acceso del Sistema con eliminación pendiente."
                );
            }

            if (validateAdministrator && assignmentsToRemove.Count > 0 &&
                !await SysSecurityLifecycleRules.HasEffectiveAdministratorAfterAsync(
                    _data,
                    removedGroupRoleIds: assignmentsToRemove.Select(assignment => assignment.Id).ToArray(),
                    addedGroupRoles: assignmentsToAdd.Select(assignment => (assignment.SysGroupId, assignment.SysRoleId)).ToArray(),
                    cancellationToken: transactionCancellationToken
                ))
            {
                return OperationResult<SysGroupRolesResponse>.Validation(
                    "No se pueden quitar los Roles seleccionados porque el sistema quedaría sin un administrador efectivo."
                );
            }

            await SysRoleAssignmentSynchronizer.ApplyAsync(
                _data,
                assignmentsToRemove,
                assignmentsToAdd,
                transactionCancellationToken
            );

            var rolePublicIds = await SysRoleAssignmentSynchronizer.GetRolePublicIdsAsync(
                _data,
                changedRoleIds,
                transactionCancellationToken
            );
            foreach (var assignment in assignmentsToRemove)
            {
                await WriteSecurityAuditAsync(
                    "Delete",
                    nameof(SysGroupRole),
                    sysGroupId,
                    new
                    {
                        SysGroupPublicId = sysGroupId,
                        SysRolePublicId = rolePublicIds.GetValueOrDefault(assignment.SysRoleId),
                        assignment.IsSystemAssignment
                    },
                    null, auditReason, transactionCancellationToken
                );
            }

            foreach (var assignment in assignmentsToAdd)
            {
                await WriteSecurityAuditAsync(
                    "Create",
                    nameof(SysGroupRole),
                    sysGroupId,
                    null,
                    new
                    {
                        SysGroupPublicId = sysGroupId,
                        SysRolePublicId = rolePublicIds.GetValueOrDefault(assignment.SysRoleId),
                        assignment.IsSystemAssignment
                    },
                    auditReason, transactionCancellationToken
                );
            }

            return await GetGroupRolesByInternalIdAsync(
                internalGroupId.Value,
                transactionCancellationToken
            );
        }, cancellationToken, System.Data.IsolationLevel.Serializable);
    }

    private async Task<OperationResult<SysGroupRolesResponse>> GetGroupRolesByInternalIdAsync(
        long sysGroupId,
        CancellationToken cancellationToken
    )
    {
        var assigned = await _data.Query<SysGroupRole>().AsNoTracking().Where(x => x.SysGroupId == sysGroupId).ToDictionaryAsync(x => x.SysRoleId, cancellationToken);
        var roles = await _data.Query<SysRole>().AsNoTracking().OrderBy(x => x.Name).ThenBy(x => x.Code).ToListAsync(cancellationToken);
        var rows = roles.Select(role =>
        {
            assigned.TryGetValue(role.Id, out var relation);
            return new SysGroupRoleState(role.PublicId, role.Code, role.Name, role.Description, role.IsSystemRole, role.IsActive, relation is not null, relation?.IsSystemAssignment ?? false);
        }).ToList();
        return OperationResult<SysGroupRolesResponse>.Success(new SysGroupRolesResponse(
            CollectionSnapshotVersion.Create(nameof(SysGroupRolesResponse), sysGroupId, roles, assigned.Values), rows));
    }

    public async Task<OperationResult<PagedResult<SysRoleResponse>>> SearchRolesAsync(
        SecurityCatalogSearchRequest request,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            var page = request.Page <= 0 ? 1 : request.Page;
            var size = request.PageSize is <= 0 or > 1000 ? 50 : request.PageSize;
            var query = _data.QueryAll<SysRole>().Where(x => !x.IsDeleted);
            if (!string.IsNullOrWhiteSpace(request.Search))
            {
                query = SqlServerTextSearch.WhereContains(query, request.Search, SqlServerTextSearch.UsesSqlServer(_data),
                    x => x.Code,
                    x => x.Name,
                    x => x.Description);
            }
            if (request.IsActive.HasValue)
            {
                query = query.Where(x => x.IsActive == request.IsActive.Value);
            }
            var desc = string.Equals(request.SortDir, "desc", StringComparison.OrdinalIgnoreCase);
            var ordered = (request.SortBy ?? string.Empty).Trim().ToLowerInvariant() switch
            {
                "code" => desc ? query.OrderByDescending(x => x.Code) : query.OrderBy(x => x.Code),
                "name" => desc ? query.OrderBy(x => x.Name == null || x.Name == "").ThenByDescending(x => x.Name)
                    : query.OrderBy(x => x.Name == null || x.Name == "").ThenBy(x => x.Name),
                "createdat" => desc ? query.OrderByDescending(x => x.CreatedAt) : query.OrderBy(x => x.CreatedAt),
                "isactive" => desc ? query.OrderByDescending(x => x.IsActive) : query.OrderBy(x => x.IsActive),
                _ => desc ? query.OrderByDescending(x => x.Name).ThenByDescending(x => x.Code) : query.OrderBy(x => x.Name).ThenBy(x => x.Code)
            };
            var total = await query.CountAsync(cancellationToken);
            page = Math.Clamp(page, 1, Math.Max(1, (int)Math.Ceiling((double)total / size)));
            var items = await ordered.ThenBy(x => x.Id).Skip((page - 1) * size).Take(size)
                .Select(role => new SysRoleResponse(
                    role.PublicId,
                    role.Code,
                    role.Name,
                    role.Description,
                    role.SysMenuPermissionsJson,
                    role.IsSystemRole,
                    role.IsActive,
                    false,
                    null,
                    _data.Query<SysUserRole>().Count(link => link.SysRoleId == role.Id),
                    _data.Query<SysGroupRole>().Count(link => link.SysRoleId == role.Id)) { RowVersion = role.RowVersion, CreationPending = role.CreationPending })
                .ToListAsync(cancellationToken);
            items = (await DecorateRoleDeletionStateAsync(items, cancellationToken)).ToList();
            return OperationResult<PagedResult<SysRoleResponse>>.Success(new PagedResult<SysRoleResponse>(items, total, page, size));
        }
        catch
        {
            return OperationResult<PagedResult<SysRoleResponse>>.Validation("No se pudieron leer los roles de acceso del Sistema. Verifique la integridad del catálogo de seguridad.");
        }
    }

    public async Task<SysRoleResponse?> GetRoleAsync(
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        var item = await _data.QueryAll<SysRole>()
            .Where(x => x.PublicId == id)
            .Select(role => new SysRoleResponse(
                role.PublicId,
                role.Code,
                role.Name,
                role.Description,
                role.SysMenuPermissionsJson,
                role.IsSystemRole,
                role.IsActive,
                false,
                null,
                _data.Query<SysUserRole>().Count(link => link.SysRoleId == role.Id),
                _data.Query<SysGroupRole>().Count(link => link.SysRoleId == role.Id)) { RowVersion = role.RowVersion, CreationPending = role.CreationPending })
            .FirstOrDefaultAsync(cancellationToken);
        if (item is null)
        {
            return null;
        }
        var roleId = await _data.QueryAll<SysRole>().Where(x => x.PublicId == id).Select(x => x.Id).FirstOrDefaultAsync(cancellationToken);
        var users = await ReadRoleUsersAsync(roleId, cancellationToken);
        var groups = await ReadRoleGroupsAsync(roleId, cancellationToken);
        item = item with { SysUserIds = users.Items.Select(x => x.Id).Order().ToArray(), SysUserCollectionVersion = users.Version,
            SysGroupIds = groups.Items.Select(x => x.Id).Order().ToArray(), SysGroupCollectionVersion = groups.Version,
            AssignedUsers = users.Items, AssignedGroups = groups.Items,
            ResourcePermissionKeys = await ReadRoleResourcePermissionsAsync(roleId, cancellationToken) };
        return (await DecorateRoleDeletionStateAsync(new[] { item }, cancellationToken))[0];
    }

    public Task<OperationResult<SysRoleResponse>> CreateRoleAsync(SaveSysRoleRequest input, CancellationToken cancellationToken = default)
        => LocalModelChangeCatalog.SubmissionKey(_tasks) is Guid key
            ? SaveLocalRoleAsync(null, input, null, key, cancellationToken)
            : SaveRoleModelAsync(null, input, null, cancellationToken);

    public Task<OperationResult<SysRoleResponse>> UpdateRoleAsync(Guid id, PutSysRoleRequest request, CancellationToken cancellationToken = default)
        => LocalModelChangeCatalog.SubmissionKey(_tasks) is Guid key
            ? SaveLocalRoleAsync(id, request.ToSaveRequest(), request, key, cancellationToken)
            : SaveRoleModelAsync(id, request.ToSaveRequest(), request, cancellationToken);

    public async Task<UseCaseResponse> DeleteRoleAsync(Guid id, CancellationToken cancellationToken = default,
        string? operationReason = null)
    {
        if (LocalModelChangeCatalog.SubmissionKey(_tasks) is Guid key)
            return await DeleteLocalSysRoleAsync(id, operationReason, key, cancellationToken);
        var policy = await ActionGovernancePolicyResolver.ResolveAsync(SecurityDb, nameof(SysRole), ExecutionOperationTypes.Delete, cancellationToken);
        var requirements = await OperationReasonPolicyResolver.ResolveAsync(SecurityDb,
            [new(nameof(SysRole), ExecutionOperationTypes.Delete)], false, cancellationToken);
        return policy.ExecutionMode == ActionExecutionModes.Immediate
            ? await ApplyDeleteRoleAsync(id, null, null, cancellationToken, operationReason, requirements)
            : await PrepareGovernedDeleteRoleAsync(id, cancellationToken, operationReason, requirements);
    }

    public Task<UseCaseResponse> ApplyDeleteRoleByInternalIdAsync(
        long internalId,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    )
    {
        return ApplyDeleteRoleAsync(null, internalId, executionQueueItemId, cancellationToken);
    }

    internal async Task<UseCaseResponse> DeleteLocalSysRoleAsync(Guid id, string? operationReason, Guid submissionKey, CancellationToken ct)
    {
        var requirements = await OperationReasonPolicyResolver.ResolveAsync(SecurityDb,
            [new(nameof(SysRole), ExecutionOperationTypes.Delete)], false, ct);
        var reason = OperationReasonRules.NormalizeAndValidate(operationReason, requirements.EffectiveMode);
        var result = await PrepareGovernedDeleteRoleAsync(id, ct, reason, requirements, submissionKey);
        return await ((AccessChangeTaskApplicationService)_tasks!).FinishLocalDeletionAsync(result, ct);
    }

    internal Task<string> ApplyLocalSysRoleDeletionAsync(ModelChangeRequest request, CancellationToken ct)
        => LocalCatalogDeletion.ConfirmAsync<SysRole>(SecurityDb, request,
            () => ApplyDeleteRoleAsync(null, request.EntityId, null, ct, local: request), ct);

    private Task<UseCaseResponse> PrepareGovernedDeleteRoleAsync(
        Guid id,
        CancellationToken cancellationToken,
        string? operationReason,
        OperationReasonRequirements requirements,
        Guid? submissionKey = null
    )
    {
        return _data.ExecuteTransactionAsync(async transactionCancellationToken =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(SecurityDb, transactionCancellationToken);
            var role = await _data.QueryAll<SysRole>().FirstOrDefaultAsync(x => x.PublicId == id, transactionCancellationToken);
            if (role is null)
            {
                return UseCaseResponse.NotFound("No se encontró el Rol de acceso del Sistema.");
            }
            if (role.IsDeleted)
            {
                return UseCaseResponse.Ok(new { deleted = false, id = role.PublicId, reason = "already-deleted" });
            }

            var pendingTaskId = await PendingDeletionTaskIdAsync(ModelActionExecutionPolicies.SysRoleEntityType, role.Id, transactionCancellationToken);
            if (pendingTaskId.HasValue)
            {
                return PendingDelete(ModelActionExecutionPolicies.SysRoleEntityType, role.PublicId, pendingTaskId.Value, "El Rol de acceso del Sistema ya tiene una eliminación pendiente.");
            }

            if (await ValidateRoleDeleteAsync(role, transactionCancellationToken) is { } blocked)
            {
                return blocked;
            }

            if (await HasSecurityChangeAsync(nameof(SysRole), role.Id, transactionCancellationToken))
                return UseCaseResponse.Conflict("La entidad de seguridad tiene un cambio pendiente; espere su resolución.");

            var before = await SysRoleSnapshotAsync(role, transactionCancellationToken);
            var after = before with { IsDeleted = true };
            var reason = OperationReasonRules.NormalizeAndValidate(operationReason, requirements.EffectiveMode);
            var prepared = await LocalCatalogDeletion.PrepareAsync(_tasks!, role, submissionKey,
                new PrepareEntityAccessChangeTaskRequest(
                    ModelActionExecutionPolicies.SysRoleEntityType,
                    role.Id,
                    ExecutionQueueTypes.OperationalCatalogLifecycle,
                    ExecutionOperationTypes.Delete,
                    "Eliminar Rol de acceso del Sistema",
                    reason,
                    JsonSerializer.Serialize(before),
                    JsonSerializer.Serialize(after),
                    Array.Empty<long>(),
                    Execute: true,
                    DryRun: false),
                transactionCancellationToken);
            if (submissionKey is null) await CaptureSecurityDeleteAsync(role, prepared, transactionCancellationToken);
            if ((int)prepared.Status < 400)
                await _audit.WriteCapturedOperationReasonAsync("RequestSysRoleDeletion", nameof(SysRole), role.PublicId,
                    before, after, reason ?? string.Empty, requirements.EffectiveMode == OperationReasonMode.Required,
                    transactionCancellationToken, module: "Seguridad interna", category: "Autorización");
            return prepared;
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private Task<UseCaseResponse> ApplyDeleteRoleAsync(
        Guid? publicId,
        long? internalId,
        long? executionQueueItemId,
        CancellationToken cancellationToken,
        string? operationReason = null,
        OperationReasonRequirements? requirements = null,
        ModelChangeRequest? local = null
    )
    {
        return _data.ExecuteTransactionAsync(async transactionCancellationToken =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(SecurityDb, transactionCancellationToken);
            var role = publicId.HasValue
                ? await _data.QueryAll<SysRole>().FirstOrDefaultAsync(x => x.PublicId == publicId.Value, transactionCancellationToken)
                : await _data.QueryAll<SysRole>().FirstOrDefaultAsync(x => x.Id == internalId!.Value, transactionCancellationToken);
            if (role is null)
            {
                return UseCaseResponse.NotFound("No se encontró el Rol de acceso del Sistema.");
            }
            await SecurityDb.Entry(role).ReloadAsync(transactionCancellationToken);
            var checkpoint = await ReadSecurityDeleteAsync(role, executionQueueItemId, transactionCancellationToken);
            if (checkpoint?.Applied == true) return UseCaseResponse.Ok(new { deleted = true, id = role.PublicId });
            if (local is null && checkpoint is null && !role.IsDeleted)
                await ModelChangeAdmissionGuard.RequireWriteAsync(SecurityDb, nameof(SysRole), role.Id, transactionCancellationToken);
            if (checkpoint is null && await HasSecurityChangeAsync(nameof(SysRole), role.Id, transactionCancellationToken))
                return UseCaseResponse.Conflict("La entidad de seguridad tiene un cambio pendiente; espere su resolución.");

            if (role.IsDeleted)
            {
                return UseCaseResponse.Ok(new { deleted = false, id = role.PublicId, executionQueueItemId, reason = "already-deleted" });
            }

            if (await ValidateRoleDeleteAsync(role, transactionCancellationToken) is { } blocked)
            {
                return blocked;
            }

            var before = await SysRoleSnapshotAsync(role, transactionCancellationToken);
            LocalCatalogDeletion.Require(local, role, before, before with { IsDeleted = true });
            if (requirements is not null)
                operationReason = OperationReasonRules.NormalizeAndValidate(operationReason, requirements.EffectiveMode);
            checkpoint?.RequireVersion(role.RowVersion);
            role.IsDeleted = true;
            role.DeletedAt = DateTimeOffset.UtcNow;
            await _data.SaveChangesAsync(transactionCancellationToken);
            await WriteSecurityDeletionAuditAsync(nameof(SysRole), role.PublicId, before,
                before with { IsDeleted = true }, new { role.DeletedAt, executionQueueItemId },
                executionQueueItemId, operationReason, requirements, transactionCancellationToken, local);
            if (checkpoint is not null) await checkpoint.CompleteAsync(SecurityDb, [], transactionCancellationToken);
            await CatalogModelNotice.PublishAppliedAsync(SecurityDb, role, [ExecutionOperationTypes.Delete], transactionCancellationToken, executionQueueItemId, request: local);
            return UseCaseResponse.Ok(new { deleted = true, id = role.PublicId, executionQueueItemId });
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private async Task<UseCaseResponse?> ValidateGroupDeleteAsync(
        SysGroup group,
        CancellationToken cancellationToken
    )
    {
        var isSystemGroup = await _data.Query<SysGroupRole>()
            .AnyAsync(x => x.SysGroupId == group.Id && x.IsSystemAssignment, cancellationToken);
        if (isSystemGroup)
        {
            return DeleteBlocked(ModelActionExecutionPolicies.SysGroupEntityType, group.PublicId, "system-group-protected", "El Grupo de acceso del Sistema protegido no se puede eliminar.");
        }

        if (!await SysSecurityLifecycleRules.HasEffectiveAdministratorAfterAsync(
                _data,
                excludedSysGroupIds: new[] { group.Id },
                cancellationToken: cancellationToken))
        {
            return DeleteBlocked(ModelActionExecutionPolicies.SysGroupEntityType, group.PublicId, "last-effective-administrator", "El Grupo de acceso del Sistema no se puede eliminar porque el sistema quedaría sin un administrador efectivo.");
        }

        return null;
    }

    private async Task<UseCaseResponse?> ValidateRoleDeleteAsync(SysRole role, CancellationToken ct)
    {
        if (role.IsSystemRole)
            return DeleteBlocked(ModelActionExecutionPolicies.SysRoleEntityType, role.PublicId, "system-role-protected",
                "El rol protegido del sistema no se puede borrar. Desactívelo si necesita retirarlo del uso operativo.");
        if (role.IsActive && await SysSecurityLifecycleRules.HasEffectiveAdministratorAfterAsync(_data, cancellationToken: ct)
            && !await SysSecurityLifecycleRules.HasEffectiveAdministratorAfterAsync(_data, cancellationToken: ct,
                changedRole: (role.Id, false, [])))
            return DeleteBlocked(ModelActionExecutionPolicies.SysRoleEntityType, role.PublicId, "last-effective-administrator",
                "El Rol de acceso del Sistema no se puede eliminar porque el sistema quedaría sin un administrador efectivo.");
        return null;
    }

    private async Task<SysGroupLifecycleSnapshot> SysGroupSnapshotAsync(
        SysGroup group,
        CancellationToken cancellationToken
    )
    {
        var isSystemGroup = await _data.Query<SysGroupRole>()
            .AnyAsync(x => x.SysGroupId == group.Id && x.IsSystemAssignment, cancellationToken);
        var userCount = await _data.Query<SysUserGroup>().CountAsync(x => x.SysGroupId == group.Id, cancellationToken);
        var roleCount = await _data.Query<SysGroupRole>().CountAsync(x => x.SysGroupId == group.Id, cancellationToken);
        return new SysGroupLifecycleSnapshot(
            group.PublicId,
            group.Code,
            group.Name,
            group.Description,
            group.GroupSource,
            group.ExternalAccountName,
            group.IsActive,
            isSystemGroup,
            userCount,
            roleCount,
            group.IsDeleted);
    }

    private async Task<SysRoleLifecycleSnapshot> SysRoleSnapshotAsync(
        SysRole role,
        CancellationToken cancellationToken
    )
    {
        var directUserCount = await _data.Query<SysUserRole>().CountAsync(x => x.SysRoleId == role.Id, cancellationToken);
        var groupCount = await _data.Query<SysGroupRole>().CountAsync(x => x.SysRoleId == role.Id, cancellationToken);
        return new SysRoleLifecycleSnapshot(
            role.PublicId,
            role.Code,
            role.Name,
            role.Description,
            role.SysMenuPermissionsJson,
            role.IsSystemRole,
            role.IsActive,
            directUserCount,
            groupCount,
            role.IsDeleted);
    }

    private async Task<IReadOnlyList<SysGroupResponse>> DecorateGroupDeletionStateAsync(
        IReadOnlyCollection<SysGroupResponse> items,
        CancellationToken cancellationToken
    )
    {
        if (items.Count == 0)
        {
            return Array.Empty<SysGroupResponse>();
        }
        var publicIds = items.Select(x => x.Id).Distinct().ToArray();
        var entities = await _data.QueryAll<SysGroup>()
            .Where(x => publicIds.Contains(x.PublicId))
            .Select(x => new EntityPublicId(x.Id, x.PublicId))
            .ToListAsync(cancellationToken);
        var own = await GovernedOperationSummaryQuery.LatestByEntityAsync(_data,
            ModelActionExecutionPolicies.SysGroupEntityType, entities.ToDictionary(entity => entity.Id, entity => entity.PublicId), cancellationToken);
        var pending = await EntityPendingOperationSummaryQuery.VisibleAsync(_data,
            ModelActionExecutionPolicies.SysGroupEntityType, entities.ToDictionary(entity => entity.Id, entity => entity.PublicId), own, cancellationToken);
        return DecorateGovernedOperations(
            items,
            entities,
            own, pending);
    }

    private async Task<IReadOnlyList<SysRoleResponse>> DecorateRoleDeletionStateAsync(
        IReadOnlyCollection<SysRoleResponse> items,
        CancellationToken cancellationToken
    )
    {
        if (items.Count == 0)
        {
            return Array.Empty<SysRoleResponse>();
        }
        var publicIds = items.Select(x => x.Id).Distinct().ToArray();
        var entities = await _data.QueryAll<SysRole>()
            .Where(x => publicIds.Contains(x.PublicId))
            .Select(x => new EntityPublicId(x.Id, x.PublicId))
            .ToListAsync(cancellationToken);
        var own = await GovernedOperationSummaryQuery.LatestByEntityAsync(_data,
            ModelActionExecutionPolicies.SysRoleEntityType, entities.ToDictionary(entity => entity.Id, entity => entity.PublicId), cancellationToken);
        var pending = await EntityPendingOperationSummaryQuery.VisibleAsync(_data,
            ModelActionExecutionPolicies.SysRoleEntityType, entities.ToDictionary(entity => entity.Id, entity => entity.PublicId), own, cancellationToken);
        return DecorateGovernedOperations(
            items,
            entities,
            own, pending);
    }

    private static IReadOnlyList<SysGroupResponse> DecorateGovernedOperations(
        IReadOnlyCollection<SysGroupResponse> items,
        IReadOnlyCollection<EntityPublicId> entities,
        IReadOnlyDictionary<long, IReadOnlyList<GovernedOperationSummaryDto>> operationsByEntity,
        IReadOnlyDictionary<long, IReadOnlyList<GovernedOperationSummaryDto>> pendingByEntity)
    {
        var entityByPublicId = entities.ToDictionary(entity => entity.PublicId, entity => entity.Id);
        return items.Select(item =>
        {
            var operations = operationsByEntity.GetValueOrDefault(entityByPublicId[item.Id]) ?? [];
            var deletion = operations.FirstOrDefault(operation =>
                operation.OperationType == ExecutionOperationTypes.Delete
                && (operation.BlocksEntityOperations));
            return item with
            {
                DeletionPending = deletion is not null,
                DeletionTaskId = deletion?.TaskId,
                GovernedOperations = operations,
                PendingOperations = pendingByEntity.GetValueOrDefault(entityByPublicId[item.Id]) ?? []
            };
        }).ToList();
    }

    private static IReadOnlyList<SysRoleResponse> DecorateGovernedOperations(
        IReadOnlyCollection<SysRoleResponse> items,
        IReadOnlyCollection<EntityPublicId> entities,
        IReadOnlyDictionary<long, IReadOnlyList<GovernedOperationSummaryDto>> operationsByEntity,
        IReadOnlyDictionary<long, IReadOnlyList<GovernedOperationSummaryDto>> pendingByEntity)
    {
        var entityByPublicId = entities.ToDictionary(entity => entity.PublicId, entity => entity.Id);
        return items.Select(item =>
        {
            var operations = operationsByEntity.GetValueOrDefault(entityByPublicId[item.Id]) ?? [];
            var deletion = operations.FirstOrDefault(operation =>
                operation.OperationType == ExecutionOperationTypes.Delete
                && (operation.BlocksEntityOperations));
            return item with
            {
                DeletionPending = deletion is not null,
                DeletionTaskId = deletion?.TaskId,
                GovernedOperations = operations,
                PendingOperations = pendingByEntity.GetValueOrDefault(entityByPublicId[item.Id]) ?? []
            };
        }).ToList();
    }

    private sealed record EntityPublicId(long Id, Guid PublicId);

    private async Task<Guid?> PendingDeletionTaskIdAsync(
        string entityType,
        long entityId,
        CancellationToken cancellationToken
    )
    {
        return await ExecutionQueueDependencyQuery.ReadCommitted(SecurityDb).AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && x.EntityType == entityType
                        && x.OperationType == ExecutionOperationTypes.Delete
                        && x.EntityId == entityId
                        && (x.Status == ExecutionQueueStatuses.Paused
                            || x.Status == ExecutionQueueStatuses.Scheduled
                            || x.Status == ExecutionQueueStatuses.Queued
                            || x.Status == ExecutionQueueStatuses.Retry
                            || x.Status == ExecutionQueueStatuses.Running))
            .OrderByDescending(x => x.Id)
            .Select(x => (Guid?)x.PublicId)
            .FirstOrDefaultAsync(cancellationToken);
    }

    private async Task<bool> HasPendingDeletionAsync(
        string entityType,
        IReadOnlyCollection<long> entityIds,
        CancellationToken cancellationToken
    )
    {
        if (entityIds.Count == 0)
        {
            return false;
        }
        return await ExecutionQueueDependencyQuery.ReadCommitted(SecurityDb).AsNoTracking().IgnoreQueryFilters()
            .AnyAsync(x => !x.IsDeleted
                           && x.EntityType == entityType
                           && x.OperationType == ExecutionOperationTypes.Delete
                           && x.EntityId.HasValue
                           && entityIds.Contains(x.EntityId.Value)
                           && (x.Status == ExecutionQueueStatuses.Paused
                               || x.Status == ExecutionQueueStatuses.Scheduled
                               || x.Status == ExecutionQueueStatuses.Queued
                               || x.Status == ExecutionQueueStatuses.Retry
                               || x.Status == ExecutionQueueStatuses.Running), cancellationToken);
    }

    private static UseCaseResponse PendingDelete(
        string entityType,
        Guid id,
        Guid taskId,
        string message
    )
    {
        return new(UseCaseHttpStatus.Conflict, new { code = "entity-delete-pending", entity = entityType, id, deletionTaskId = taskId, message });
    }

    private static UseCaseResponse DeleteBlocked(
        string entityType,
        Guid id,
        string code,
        string message
    )
    {
        return new(UseCaseHttpStatus.Conflict, new { code, entity = entityType, id, message });
    }

    private async Task<string?> ValidateGroupAsync(
        SaveSysGroupRequest input,
        long? currentId,
        CancellationToken cancellationToken
    )
    {
        var code = NormalizeCode(input.Code);
        var name = NormalizeText(input.Name, 256);
        if (input.GroupSource is not (SysGroupSources.Internal or SysGroupSources.ActiveDirectory))
            return "Indique un origen de Grupo válido.";
        var externalAccountName = (input.ExternalAccountName ?? "").Trim();
        if (input.GroupSource == SysGroupSources.ActiveDirectory)
        {
            if (externalAccountName.Length is 0 or > 256 || externalAccountName.IndexOfAny(['\\', '/', ',', '=', '@']) >= 0)
                return "Indique sólo el nombre de cuenta del grupo AD (sAMAccountName), sin dominio ni Distinguished name.";
            var normalizedExternal = externalAccountName.ToUpperInvariant();
            if (await _data.QueryAll<SysGroup>().AnyAsync(x => !x.IsDeleted && x.ExternalAccountName.ToUpper() == normalizedExternal
                && (!currentId.HasValue || x.Id != currentId.Value), cancellationToken))
                return "Ese grupo AD ya está vinculado a otro Grupo de SATAxis.";
        }
        else if (externalAccountName.Length > 0) return "Un Grupo interno no debe tener un nombre de cuenta AD.";
        if (currentId.HasValue)
        {
            var currentSource = await _data.Query<SysGroup>().Where(x => x.Id == currentId.Value).Select(x => x.GroupSource).FirstOrDefaultAsync(cancellationToken);
            if (currentSource != input.GroupSource && await _data.Query<SysUserGroup>().AnyAsync(x => x.SysGroupId == currentId.Value, cancellationToken))
                return "Quite las asignaciones locales antes de cambiar el origen del Grupo.";
        }
        if (code.Length == 0)
        {
            return "El código interno del grupo de seguridad es obligatorio.";
        }
        if (name.Length == 0)
        {
            return "El nombre del grupo de seguridad es obligatorio.";
        }
        if (await _data.QueryAll<SysGroup>().AnyAsync(x => !x.IsDeleted && x.Code == code && (!currentId.HasValue || x.Id != currentId.Value), cancellationToken))
        {
            return $"Ya existe un grupo de seguridad SATAxis con el código {code}.";
        }
        return null;
    }

    private async Task<string?> ValidateRoleAsync(
        SaveSysRoleRequest input,
        long? currentId,
        CancellationToken cancellationToken
    )
    {
        var code = NormalizeCode(input.Code);
        var name = NormalizeText(input.Name, 256);
        if (code.Length == 0)
        {
            return "El código interno del rol es obligatorio.";
        }
        if (name.Length == 0)
        {
            return "El nombre del rol es obligatorio.";
        }
        if (!SysMenuPermissionsDocument.IsValid(NormalizeMenuJson(input.SysMenuPermissionsJson)))
        {
            return "La matriz de permisos del menú no tiene un formato válido.";
        }
        if (await _data.QueryAll<SysRole>().AnyAsync(x => x.Code == code && (!currentId.HasValue || x.Id != currentId.Value) && !x.IsDeleted, cancellationToken))
        {
            return $"Ya existe un Rol de acceso del Sistema activo con el código {code}.";
        }
        return null;
    }

    private static void ApplyGroup(
        SysGroup target,
        SaveSysGroupRequest input
    )
    {
        target.Code = NormalizeCode(input.Code);
        target.Name = NormalizeText(input.Name, 256);
        target.Description = (input.Description ?? string.Empty).Trim();
        target.GroupSource = NormalizeText(input.GroupSource, 64, SysGroupSources.Internal);
        target.ExternalAccountName = input.GroupSource == SysGroupSources.ActiveDirectory
            ? NormalizeText(input.ExternalAccountName, 256).ToUpperInvariant() : string.Empty;
        target.IsActive = input.IsActive;
    }

    private static string NormalizeCode(
        string? value
    )
    {
        var raw = (value ?? string.Empty).Trim().ToUpperInvariant();
        var normalized = string.Join('_', raw.Split(new[] { ' ', '-', '/', '\\', '.', ':' }, StringSplitOptions.RemoveEmptyEntries));
        return normalized[..Math.Min(normalized.Length, 128)];
    }

    private static string NormalizeText(
        string? value,
        int maxLength,
        string fallback = ""
    )
    {
        var normalized = string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
        return normalized[..Math.Min(normalized.Length, maxLength)];
    }

    private static string NormalizeMenuJson(
        string? value
    )
    {
        return string.IsNullOrWhiteSpace(value) ? "{}" : value.Trim();
    }
    private static SysGroupResponse ToResponse(
        SysGroup group,
        bool isSystemGroup
    )
    {
        return new(group.PublicId, group.Code, group.Name, group.Description, group.GroupSource, group.ExternalAccountName, group.IsActive, isSystemGroup)
        { CreatedAt = group.CreatedAt, UpdatedAt = group.UpdatedAt, RowVersion = group.RowVersion.ToArray(), CreationPending = group.CreationPending };
    }
    private static SysRoleResponse ToResponse(
        SysRole role
    )
    {
        return new(role.PublicId, role.Code, role.Name, role.Description, role.SysMenuPermissionsJson, role.IsSystemRole, role.IsActive)
        { RowVersion = role.RowVersion.ToArray(), CreationPending = role.CreationPending };
    }

    private static object SysGroupAuditPayload(
        SysGroup group,
        bool isSystemGroup
    )
    {
        return new
    {
        group.Code,
        group.Name,
        group.Description,
        group.GroupSource,
        group.ExternalAccountName,
        group.IsActive,
        IsSystemGroup = isSystemGroup
    };
    }

    private static object SysRoleAuditPayload(
        SysRole role
    )
    {
        return new
    {
        role.Code,
        role.Name,
        role.Description,
        role.SysMenuPermissionsJson,
        role.IsSystemRole,
        role.IsActive
    };
    }

    private sealed record SysGroupLifecycleSnapshot(
        Guid Id,
        string Code,
        string Name,
        string Description,
        string GroupSource,
        string ExternalAccountName,
        bool IsActive,
        bool IsSystemGroup,
        int UserCount,
        int RoleCount,
        bool IsDeleted
    );

    private sealed record SysRoleLifecycleSnapshot(
        Guid Id,
        string Code,
        string Name,
        string Description,
        string SysMenuPermissionsJson,
        bool IsSystemRole,
        bool IsActive,
        int DirectUserCount,
        int GroupCount,
        bool IsDeleted
    );
}
