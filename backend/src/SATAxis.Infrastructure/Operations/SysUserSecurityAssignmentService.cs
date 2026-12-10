using System.Data;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Linq.Expressions;
using System.Text.Json;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Auth;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Application.Persistence;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class SysUserSecurityAssignmentService : ISysUserSecurityAssignmentService
{
    public async Task<UseCaseResponse> ReadApprovalImpactAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var user = await ModelDb.SysUsers.AsNoTracking().SingleOrDefaultAsync(x => x.PublicId == id, cancellationToken);
        if (user is null) return UseCaseResponse.NotFound("No se encontró el Usuario del Sistema.");
        var modelPolicies = await ModelDb.ActionGovernancePolicies.AsNoTracking().Select(x => new { x.Code, x.Flows }).ToListAsync(cancellationToken);
        var accessPolicies = await ModelDb.AccessGovernancePolicies.AsNoTracking().Select(x => new { x.Code, x.Flows }).ToListAsync(cancellationToken);
        var policies = modelPolicies.Concat(accessPolicies).Where(policy => policy.Flows.SelectMany(flow => flow.Levels)
            .SelectMany(level => level.ReadApprovers()).Any(designation => designation.UserId == id)).Select(x => x.Code).ToArray();
        var blocked = user.IsActive ? await ApprovalContinuityPersistence.ReadUnavailableImpactAsync(ModelDb, user.Id, cancellationToken) : [];
        return UseCaseResponse.Ok(new { policies, blocked });
    }

    private readonly IApplicationDataSession _data;
    private readonly SATAxis.Application.Abstractions.IAuditWriter _audit;
    private readonly SATAxis.Application.Abstractions.ICurrentSysUserService? _currentSysUser;
    private readonly IAccessChangeTaskApplicationService? _tasks;
    private readonly IPasswordHasher _passwordHasher;
    private readonly IResourcePermissionEvaluator? _permissions;

    public SysUserSecurityAssignmentService(
        IApplicationDataSession data,
        SATAxis.Application.Abstractions.IAuditWriter audit,
        IPasswordHasher passwordHasher,
        SATAxis.Application.Abstractions.ICurrentSysUserService? currentSysUser = null,
        IAccessChangeTaskApplicationService? tasks = null,
        IResourcePermissionEvaluator? permissions = null
    )
    {
        _data = data;
        _audit = audit;
        _passwordHasher = passwordHasher;
        _currentSysUser = currentSysUser;
        _tasks = tasks;
        _permissions = permissions;
    }

    public async Task<PagedResult<SysUserResponse>> SearchSysUsersAsync(
        SecurityCatalogSearchRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var page = request.Page <= 0 ? 1 : request.Page;
        var size = request.PageSize is <= 0 or > 1000 ? 50 : request.PageSize;
        var query = _data.QueryAll<SysUser>().Where(x => !x.IsDeleted);
        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            query = SqlServerTextSearch.WhereContains(query, request.Search, SqlServerTextSearch.UsesSqlServer(_data),
                x => x.Username,
                x => x.Email,
                x => x.DisplayName);
        }
        if (request.IsActive.HasValue)
        {
            query = query.Where(x => x.IsActive == request.IsActive.Value);
        }
        if (request.SysRoleIds is { Count: > 0 })
        {
            var publicRoleIds = request.SysRoleIds.Distinct().ToArray();
            var matchingUserIds =
                from assignment in _data.Query<SysUserRole>()
                join role in _data.Query<SysRole>() on assignment.SysRoleId equals role.Id
                where publicRoleIds.Contains(role.PublicId)
                select assignment.SysUserId;
            query = query.Where(user => matchingUserIds.Contains(user.Id));
        }
        var desc = string.Equals(request.SortDir, "desc", StringComparison.OrdinalIgnoreCase);
        Expression<Func<SysUser, string>> title = x => x.DisplayName != null && x.DisplayName != "" ? x.DisplayName
            : x.Email != null && x.Email != "" ? x.Email : x.Username;
        Expression<Func<SysUser, bool>> titleMissing = x => (x.DisplayName == null || x.DisplayName == "")
            && (x.Email == null || x.Email == "") && (x.Username == null || x.Username == "");
        Expression<Func<SysUser, string>> visibleStatus = x => x.IsActive ? "Activo" : "Inactivo";
        var ordered = (request.SortBy ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "title" => desc
                ? query.OrderBy(titleMissing).ThenByDescending(title).ThenBy(x => x.Username == null || x.Username == "").ThenByDescending(x => x.Username)
                : query.OrderBy(titleMissing).ThenBy(title).ThenBy(x => x.Username == null || x.Username == "").ThenBy(x => x.Username),
            "status" => desc ? query.OrderByDescending(visibleStatus) : query.OrderBy(visibleStatus),
            "username" => desc ? query.OrderBy(x => x.Username == "").ThenByDescending(x => x.Username) : query.OrderBy(x => x.Username == "").ThenBy(x => x.Username),
            "email" => desc ? query.OrderBy(x => x.Email == "").ThenByDescending(x => x.Email) : query.OrderBy(x => x.Email == "").ThenBy(x => x.Email),
            "usertype" => desc ? query.OrderByDescending(x => x.UserType == "ExternalAd" ? "Active Directory" : "Interno") : query.OrderBy(x => x.UserType == "ExternalAd" ? "Active Directory" : "Interno"),
            "isactive" => desc ? query.OrderByDescending(x => x.IsActive) : query.OrderBy(x => x.IsActive),
            _ => desc ? query.OrderByDescending(x => x.DisplayName).ThenByDescending(x => x.Username) : query.OrderBy(x => x.DisplayName).ThenBy(x => x.Username)
        };
        var total = await query.CountAsync(cancellationToken);
        page = Math.Clamp(page, 1, Math.Max(1, (int)Math.Ceiling((double)total / size)));
        var users = ordered.ThenBy(x => x.Id).Skip((page - 1) * size).Take(size);
        var pageItems = await (
            from user in users
            join person in _data.QueryAll<Person>() on user.PersonId equals (long?)person.Id into people
            from person in people.DefaultIfEmpty()
            let isBootstrapUser = _data.Query<SysUserRole>().Any(relation => relation.SysUserId == user.Id && relation.IsSystemAssignment)
            select new
            {
                InternalId = user.Id,
                Response = new SysUserResponse(user.PublicId, user.Username, user.Email, user.DisplayName, user.UserType, user.AuthenticationSource, user.IsActive, person == null ? null : person.PublicId, isBootstrapUser, false, null) { RowVersion = user.RowVersion, CreationPending = user.CreationPending }
            })
            .ToListAsync(cancellationToken);
        var rolesByUser = await LoadAssignedRoleSummariesAsync(pageItems.Select(item => item.InternalId).ToArray(), cancellationToken);
        var items = pageItems.Select(item => item.Response with
        {
            AssignedRoles = rolesByUser.GetValueOrDefault(item.InternalId) ?? []
        }).ToList();
        items = (await DecorateDeletionStateAsync(items, cancellationToken)).ToList();
        return new PagedResult<SysUserResponse>(items, total, page, size);
    }

    public async Task<SysUserResponse?> GetSysUserAsync(
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        var result = await (
            from user in _data.QueryAll<SysUser>()
            join person in _data.QueryAll<Person>() on user.PersonId equals (long?)person.Id into people
            from person in people.DefaultIfEmpty()
            where user.PublicId == id && !user.IsDeleted
            let isBootstrapUser = _data.Query<SysUserRole>().Any(relation => relation.SysUserId == user.Id && relation.IsSystemAssignment)
            select new
            {
                InternalId = user.Id,
                Response = new SysUserResponse(user.PublicId, user.Username, user.Email, user.DisplayName, user.UserType, user.AuthenticationSource, user.IsActive, person == null ? null : person.PublicId, isBootstrapUser, false, null) { RowVersion = user.RowVersion, CreationPending = user.CreationPending }
            })
            .FirstOrDefaultAsync(cancellationToken);
        if (result is null)
        {
            return null;
        }
        var rolesByUser = await LoadAssignedRoleSummariesAsync([result.InternalId], cancellationToken);
        var groups = (await GetSysGroupsByInternalIdAsync(result.InternalId, cancellationToken)).Value!;
        var roles = (await GetSysRolesByInternalIdAsync(result.InternalId, cancellationToken)).Value!;
        var item = result.Response with
        {
            AssignedRoles = rolesByUser.GetValueOrDefault(result.InternalId) ?? [],
            AssignedGroups = groups.Items.Where(x => x.Assigned).ToArray(),
            SysGroupIds = groups.Items.Where(x => x.Assigned && x.CanManage).Select(x => x.Id).Order().ToArray(),
            SysRoleIds = roles.Items.Where(x => x.Assigned).Select(x => x.Id).Order().ToArray(),
            SysGroupCollectionVersion = groups.CollectionVersion, SysRoleCollectionVersion = roles.CollectionVersion
        };
        return (await DecorateDeletionStateAsync(new[] { item }, cancellationToken))[0];
    }

    private async Task<Dictionary<long, List<SysUserAssignedRoleSummary>>> LoadAssignedRoleSummariesAsync(
        IReadOnlyCollection<long> sysUserIds,
        CancellationToken cancellationToken
    )
    {
        if (sysUserIds.Count == 0)
        {
            return [];
        }

        var ids = sysUserIds.ToArray();
        var assignments = await (
            from assignment in _data.Query<SysUserRole>()
            join role in _data.Query<SysRole>() on assignment.SysRoleId equals role.Id
            where ids.Contains(assignment.SysUserId)
            orderby assignment.SysUserId, role.Name, role.Code, role.Id
            select new
            {
                assignment.SysUserId,
                Role = new SysUserAssignedRoleSummary(
                    role.PublicId,
                    role.Code,
                    role.Name,
                    role.IsSystemRole,
                    role.IsActive,
                    assignment.IsSystemAssignment)
            })
            .ToListAsync(cancellationToken);

        return assignments
            .GroupBy(assignment => assignment.SysUserId)
            .ToDictionary(
                group => group.Key,
                group => group.Select(assignment => assignment.Role).ToList());
    }

    public Task<OperationResult<SysUserResponse>> CreateSysUserAsync(SaveSysUserRequest input, CancellationToken cancellationToken = default)
        => SubmitUserModelAsync(null, input, null, true, cancellationToken);

    public async Task<OperationResult<SysUserResponse>> UpdateSysUserAsync(Guid id, PutSysUserRequest input, CancellationToken cancellationToken = default)
    {
        var current = await GetSysUserAsync(id, cancellationToken);
        return current is null ? OperationResult<SysUserResponse>.NotFound()
            : await SubmitUserModelAsync(id, input.ToSaveRequest(current.UserType), input, false, cancellationToken);
    }

    public Task<OperationResult<SysUserResponse>> UpdateSysUserAuthenticationAsync(Guid id, PutSysUserAuthenticationRequest input, CancellationToken cancellationToken = default)
        => SubmitUserModelAsync(id, input.ToSaveRequest(), input.ToProfileRequest(), true, cancellationToken);

    public async Task<UseCaseResponse> DeleteSysUserAsync(
        Guid id,
        CancellationToken cancellationToken = default,
        string? operationReason = null
    )
    {
        if (LocalModelChangeCatalog.SubmissionKey(_tasks) is Guid key)
            return await DeleteLocalSysUserAsync(id, operationReason, key, cancellationToken);
        var mode = (await ActionGovernancePolicyResolver.ResolveAsync(ModelDb, nameof(SysUser), ExecutionOperationTypes.Delete, cancellationToken)).ExecutionMode;
        var requirements = await OperationReasonPolicyResolver.ResolveAsync(ModelDb,
            [new(nameof(SysUser), ExecutionOperationTypes.Delete)], false, cancellationToken);
        if (mode != ActionExecutionModes.Immediate && _tasks is null) throw new InvalidOperationException("No está disponible el gobierno de Usuarios.");
        return string.Equals(mode, ActionExecutionModes.Immediate, StringComparison.OrdinalIgnoreCase)
            ? await ApplyDeleteSysUserAsync(id, null, null, shouldEnforceRequestActor: true, cancellationToken,
                operationReason, requirements)
            : await PrepareGovernedDeleteSysUserAsync(id, cancellationToken, operationReason, requirements);
    }

    public Task<UseCaseResponse> ApplyDeleteSysUserByInternalIdAsync(
        long internalId,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    )
    {
        return ApplyDeleteSysUserAsync(null, internalId, executionQueueItemId, shouldEnforceRequestActor: false, cancellationToken);
    }

    internal async Task<UseCaseResponse> DeleteLocalSysUserAsync(Guid id, string? operationReason, Guid submissionKey, CancellationToken ct)
    {
        var requirements = await OperationReasonPolicyResolver.ResolveAsync(ModelDb,
            [new(nameof(SysUser), ExecutionOperationTypes.Delete)], false, ct);
        var reason = OperationReasonRules.NormalizeAndValidate(operationReason, requirements.EffectiveMode);
        var result = await PrepareGovernedDeleteSysUserAsync(id, ct, reason, requirements, submissionKey);
        return await ((AccessChangeTaskApplicationService)_tasks!).FinishLocalDeletionAsync(result, ct);
    }

    internal Task<string> ApplyLocalSysUserDeletionAsync(ModelChangeRequest request, CancellationToken ct)
        => LocalCatalogDeletion.ConfirmAsync<SysUser>(ModelDb, request,
            () => ApplyDeleteSysUserAsync(null, request.EntityId, null, false, ct, local: request), ct);

    private Task<UseCaseResponse> PrepareGovernedDeleteSysUserAsync(
        Guid id,
        CancellationToken cancellationToken,
        string? operationReason,
        OperationReasonRequirements requirements,
        Guid? submissionKey = null
    )
    {
        return _data.ExecuteTransactionAsync(async transactionCancellationToken =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(ModelDb, transactionCancellationToken);
            var user = await _data.QueryAll<SysUser>().FirstOrDefaultAsync(x => x.PublicId == id, transactionCancellationToken);
            if (user is null)
            {
                return UseCaseResponse.NotFound("No se encontró el Usuario del Sistema.");
            }
            if (user.IsDeleted)
            {
                return UseCaseResponse.Ok(new { deleted = false, id = user.PublicId, reason = "already-deleted" });
            }

            var pendingTaskId = await PendingDeletionTaskIdAsync(user.Id, transactionCancellationToken);
            if (pendingTaskId.HasValue)
            {
                return PendingDelete(ModelActionExecutionPolicies.SysUserEntityType, user.PublicId, pendingTaskId.Value, "El Usuario del Sistema ya tiene una eliminación pendiente.");
            }

            if (await ValidateSysUserDeleteAsync(user, shouldEnforceRequestActor: true, transactionCancellationToken) is { } blocked)
            {
                return blocked;
            }

            if (await GovernedCatalogCommand.PendingAsync(ModelDb, nameof(SysUser), user.Id, transactionCancellationToken)) return UseCaseResponse.Conflict("El Usuario tiene otro cambio pendiente.");
            var before = await SysUserSnapshotAsync(user, transactionCancellationToken);
            var after = before with { IsDeleted = true };
            var reason = OperationReasonRules.NormalizeAndValidate(operationReason, requirements.EffectiveMode);
            var prepared = await LocalCatalogDeletion.PrepareAsync(_tasks!, user, submissionKey,
                new PrepareEntityAccessChangeTaskRequest(
                    ModelActionExecutionPolicies.SysUserEntityType,
                    user.Id,
                    ExecutionQueueTypes.OperationalCatalogLifecycle,
                    ExecutionOperationTypes.Delete,
                    "Eliminar Usuario del Sistema",
                    reason,
                    JsonSerializer.Serialize(before),
                    JsonSerializer.Serialize(after),
                    Array.Empty<long>(),
                    Execute: true,
                    DryRun: false, OperationVariant: "CatalogDeletion"),
                transactionCancellationToken);
            if (submissionKey is null) await GovernedCatalogCommand.CaptureAsync(ModelDb, user, prepared, transactionCancellationToken);
            if ((int)prepared.Status < 400)
                await _audit.WriteCapturedOperationReasonAsync("RequestSysUserDeletion", nameof(SysUser), user.PublicId,
                    before, after, reason ?? string.Empty, requirements.EffectiveMode == OperationReasonMode.Required,
                    transactionCancellationToken, module: "Seguridad interna", category: "Autorización");
            return prepared;
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private Task<UseCaseResponse> ApplyDeleteSysUserAsync(
        Guid? publicId,
        long? internalId,
        long? executionQueueItemId,
        bool shouldEnforceRequestActor,
        CancellationToken cancellationToken,
        string? operationReason = null,
        OperationReasonRequirements? requirements = null,
        ModelChangeRequest? local = null
    )
    {
        return _data.ExecuteTransactionAsync(async transactionCancellationToken =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(ModelDb, transactionCancellationToken);
            var user = publicId.HasValue
                ? await _data.QueryAll<SysUser>().FirstOrDefaultAsync(x => x.PublicId == publicId.Value, transactionCancellationToken)
                : await _data.QueryAll<SysUser>().FirstOrDefaultAsync(x => x.Id == internalId!.Value, transactionCancellationToken);
            if (user is null)
            {
                return UseCaseResponse.NotFound("No se encontró el Usuario del Sistema.");
            }
            await ModelDb.Entry(user).ReloadAsync(transactionCancellationToken);
            var checkpoint = await GovernedCatalogCommand.ValidateDeletionAsync(ModelDb, user, executionQueueItemId,
                JsonSerializer.Serialize(await SysUserSnapshotAsync(user, transactionCancellationToken)), transactionCancellationToken);
            if (checkpoint?.Applied == true) return UseCaseResponse.Ok(new { deleted = true, id = user.PublicId, executionQueueItemId });
            if (local is null && checkpoint is null && !user.IsDeleted)
                await ModelChangeAdmissionGuard.RequireWriteAsync(ModelDb, nameof(SysUser), user.Id, transactionCancellationToken);
            if (!executionQueueItemId.HasValue && await GovernedCatalogCommand.PendingAsync(ModelDb, nameof(SysUser), user.Id, transactionCancellationToken))
                return UseCaseResponse.Conflict("El Usuario tiene otro cambio pendiente.");
            if (user.IsDeleted)
            {
                return UseCaseResponse.Ok(new { deleted = false, id = user.PublicId, executionQueueItemId, reason = "already-deleted" });
            }

            if (await ValidateSysUserDeleteAsync(user, shouldEnforceRequestActor, transactionCancellationToken) is { } blocked)
            {
                return blocked;
            }

            var before = await SysUserSnapshotAsync(user, transactionCancellationToken);
            LocalCatalogDeletion.Require(local, user, before, before with { IsDeleted = true });
            if (requirements is not null)
                operationReason = OperationReasonRules.NormalizeAndValidate(operationReason, requirements.EffectiveMode);
            user.IsDeleted = true;
            user.DeletedAt = DateTimeOffset.UtcNow;
            await _data.SaveChangesAsync(transactionCancellationToken);
            var after = before with { IsDeleted = true };
            var auditContext = new { user.DeletedAt, executionQueueItemId };
            if (requirements is not null)
                await _audit.WriteCapturedChangeAsync("Delete", nameof(SysUser), user.PublicId, before, after, auditContext,
                    operationReason ?? string.Empty, requirements.EffectiveMode == OperationReasonMode.Required,
                    transactionCancellationToken, module: "Seguridad interna", category: "Autorización");
            else if (local is not null)
            {
                var inherited = ModelDefinitionApplication.FromRequest(local).OperationReason;
                await _audit.WriteOperationChangeAsync("Delete", nameof(SysUser), user.PublicId, before, after, auditContext,
                    inherited.Reason, inherited.Context, transactionCancellationToken, module: "Seguridad interna", category: "Autorización");
            }
            else if (executionQueueItemId.HasValue)
            {
                var task = await ExecutionQueueDependencyQuery.ReadCommitted(ModelDb).AsNoTracking().IgnoreQueryFilters()
                    .Where(item => item.Id == executionQueueItemId.Value)
                    .Select(item => new { item.PublicId, item.PayloadJson }).SingleAsync(transactionCancellationToken);
                var context = OperationReasonContextStorage.ReadReused(task.PayloadJson, task.PublicId);
                if (context is not null)
                {
                    using var payload = JsonDocument.Parse(task.PayloadJson);
                    var captured = payload.RootElement.TryGetProperty("reason", out var saved) && saved.ValueKind == JsonValueKind.String
                        ? saved.GetString() ?? string.Empty : string.Empty;
                    await _audit.WriteOperationChangeAsync("Delete", nameof(SysUser), user.PublicId, before, after, auditContext,
                        captured, context, transactionCancellationToken, module: "Seguridad interna", category: "Autorización");
                }
                else throw new InvalidOperationException("La tarea no conserva la procedencia del Motivo de la baja del Usuario.");
            }
            else await _audit.WriteChangeAsync("Delete", nameof(SysUser), user.PublicId, before, after, auditContext,
                cancellationToken: transactionCancellationToken, module: "Seguridad interna", category: "Autorización");
            if (checkpoint is not null) await checkpoint.CompleteAsync(ModelDb, [], transactionCancellationToken);
            await CatalogModelNotice.PublishAppliedAsync(ModelDb, user, [ExecutionOperationTypes.Delete], transactionCancellationToken, executionQueueItemId, request: local);
            return UseCaseResponse.Ok(new { deleted = true, id = user.PublicId, executionQueueItemId });
        }, cancellationToken, IsolationLevel.Serializable);
    }

    public async Task<OperationResult<SysUserGroupsResponse>> GetSysGroupsAsync(
        Guid sysUserId,
        CancellationToken cancellationToken = default
    )
    {
        return await _data.ExecuteTransactionAsync(async token =>
        {
            var internalId = await _data.QueryAll<SysUser>().Where(x => x.PublicId == sysUserId && !x.IsDeleted).Select(x => (long?)x.Id).FirstOrDefaultAsync(token);
            return internalId.HasValue
                ? await GetSysGroupsByInternalIdAsync(internalId.Value, token)
                : OperationResult<SysUserGroupsResponse>.NotFound();
        }, cancellationToken, System.Data.IsolationLevel.Serializable);
    }

    private async Task<OperationResult<SysUserGroupsResponse>> SyncSysGroupsImmediateAsync(
        Guid sysUserId,
        IReadOnlyCollection<Guid> sysGroupIds,
        byte[] collectionVersion,
        OperationAuditReason auditReason,
        CancellationToken cancellationToken = default,
        bool validateAdministrator = true
    )
    {
        return await _data.ExecuteTransactionAsync(async transactionCancellationToken =>
        {
            var internalUserId = await _data.Query<SysUser>().Where(x => x.PublicId == sysUserId).Select(x => (long?)x.Id).FirstOrDefaultAsync(transactionCancellationToken);
            if (!internalUserId.HasValue)
            {
                return OperationResult<SysUserGroupsResponse>.NotFound();
            }
            if (collectionVersion is not { Length: 32 })
                return OperationResult<SysUserGroupsResponse>.Validation("Debe indicar la versión de la colección leída antes de guardar.");
            var snapshot = await GetSysGroupsByInternalIdAsync(internalUserId.Value, transactionCancellationToken);
            if (!snapshot.Value!.CollectionVersion.SequenceEqual(collectionVersion))
                return OperationResult<SysUserGroupsResponse>.Conflict("Las asignaciones o sus opciones cambiaron. Recargue los datos antes de guardar.");

            if (await PendingDeletionTaskIdAsync(internalUserId.Value, transactionCancellationToken) is not null)
            {
                return OperationResult<SysUserGroupsResponse>.Validation("El Usuario del Sistema tiene una eliminación pendiente y sus Grupos de acceso no pueden modificarse.");
            }
            var requested = sysGroupIds.Distinct().ToHashSet();
            if (requested.Contains(Guid.Empty))
            {
                return OperationResult<SysUserGroupsResponse>.Validation("Los Grupos de acceso del Sistema deben identificarse mediante PublicId válido.");
            }
            var valid = await _data.Query<SysGroup>().Where(x => requested.Contains(x.PublicId) && x.GroupSource == SysGroupSources.Internal).Select(x => new { x.Id, x.PublicId }).ToListAsync(transactionCancellationToken);
            if (valid.Count != requested.Count)
            {
                return OperationResult<SysUserGroupsResponse>.Validation("Sólo se pueden asignar manualmente Grupos internos existentes; los Grupos AD se obtienen del directorio.");
            }

            var selected = valid.Select(x => x.Id).ToHashSet();
            var existing = await _data.Query<SysUserGroup>().AsNoTracking().Where(x => x.SysUserId == internalUserId.Value).ToListAsync(transactionCancellationToken);
            var currentGroupIds = await _data.Query<SysGroup>().Select(x => x.Id).ToArrayAsync(transactionCancellationToken);
            var internalRelations = existing.Where(x => currentGroupIds.Contains(x.SysGroupId) && string.Equals(x.Source, SysGroupSources.Internal, StringComparison.OrdinalIgnoreCase)).ToList();
            var toRemove = internalRelations.Where(x => !selected.Contains(x.SysGroupId)).ToList();
            var existingGroupIds = existing.Select(x => x.SysGroupId).ToHashSet();
            var toAdd = selected.Where(groupId => !existingGroupIds.Contains(groupId))
                .Select(groupId => new SysUserGroup { SysUserId = internalUserId.Value, SysGroupId = groupId, Source = SysGroupSources.Internal })
                .ToList();
            var changedGroupIds = toRemove.Select(x => x.SysGroupId).Concat(toAdd.Select(x => x.SysGroupId)).Distinct().ToArray();
            if (await HasPendingDeletionAsync(ModelActionExecutionPolicies.SysGroupEntityType, changedGroupIds, transactionCancellationToken))
            {
                return OperationResult<SysUserGroupsResponse>.Validation("No se pueden modificar membresías de un Grupo de acceso del Sistema con eliminación pendiente.");
            }

            if (validateAdministrator && toRemove.Count > 0 && !await SysSecurityLifecycleRules.HasEffectiveAdministratorAfterAsync(
                    _data,
                    removedUserGroupIds: toRemove.Select(x => x.Id).ToArray(),
                    addedUserGroups: toAdd.Select(x => (x.SysUserId, x.SysGroupId)).ToArray(),
                    cancellationToken: transactionCancellationToken))
            {
                return OperationResult<SysUserGroupsResponse>.Validation("No se pueden quitar las membresías seleccionadas porque el sistema quedaría sin un administrador efectivo.");
            }

            await _data.HardDeleteAsync<SysUserGroup>(toRemove.Select(x => x.Id).ToArray(), transactionCancellationToken);
            _data.AddRange(toAdd);
            await _data.SaveChangesAsync(transactionCancellationToken);

            var groupPublicIds = await _data.Query<SysGroup>()
                .Where(x => changedGroupIds.Contains(x.Id))
                .ToDictionaryAsync(x => x.Id, x => x.PublicId, transactionCancellationToken);
            foreach (var relation in toRemove)
            {
                await SecurityOperationAudit.WriteAsync(_audit, "Delete", nameof(SysUserGroup), sysUserId,
                    new { SysUserPublicId = sysUserId, SysGroupPublicId = groupPublicIds.GetValueOrDefault(relation.SysGroupId), relation.Source },
                    null, auditReason, transactionCancellationToken);
            }
            foreach (var relation in toAdd)
            {
                await SecurityOperationAudit.WriteAsync(_audit, "Create", nameof(SysUserGroup), sysUserId,
                    null, new { SysUserPublicId = sysUserId, SysGroupPublicId = groupPublicIds.GetValueOrDefault(relation.SysGroupId), relation.Source },
                    auditReason, transactionCancellationToken);
            }

            return await GetSysGroupsByInternalIdAsync(internalUserId.Value, transactionCancellationToken);
        }, cancellationToken, System.Data.IsolationLevel.Serializable);
    }

    private async Task<OperationResult<SysUserGroupsResponse>> GetSysGroupsByInternalIdAsync(
        long sysUserId,
        CancellationToken cancellationToken
    )
    {
        var assigned = await _data.Query<SysUserGroup>().AsNoTracking().Where(x => x.SysUserId == sysUserId).ToListAsync(cancellationToken);
        var assignedByGroup = assigned.ToDictionary(x => x.SysGroupId);
        var groups = await _data.Query<SysGroup>().AsNoTracking().Where(x => x.GroupSource == SysGroupSources.Internal).OrderBy(x => x.Name).ThenBy(x => x.Code).ToListAsync(cancellationToken);
        var rows = groups.Select(group =>
        {
            assignedByGroup.TryGetValue(group.Id, out var relation);
            var source = relation?.Source ?? SysGroupSources.Internal;
            return new SysUserGroupState(group.PublicId, group.Code, group.Name, group.Description, group.GroupSource, group.ExternalAccountName, group.IsActive, relation is not null, source, relation is null || string.Equals(source, SysGroupSources.Internal, StringComparison.OrdinalIgnoreCase));
        }).ToList();
        return OperationResult<SysUserGroupsResponse>.Success(new SysUserGroupsResponse(
            CollectionSnapshotVersion.Create(nameof(SysUserGroupsResponse), sysUserId, groups, assigned.Where(x => x.Source == SysGroupSources.Internal && groups.Any(g => g.Id == x.SysGroupId))), rows));
    }

    public async Task<OperationResult<SysUserRolesResponse>> GetSysRolesAsync(
        Guid sysUserId,
        CancellationToken cancellationToken = default
    )
    {
        return await _data.ExecuteTransactionAsync(async token =>
        {
            var internalId = await _data.QueryAll<SysUser>().Where(x => x.PublicId == sysUserId && !x.IsDeleted).Select(x => (long?)x.Id).FirstOrDefaultAsync(token);
            return internalId.HasValue
                ? await GetSysRolesByInternalIdAsync(internalId.Value, token)
                : OperationResult<SysUserRolesResponse>.NotFound();
        }, cancellationToken, System.Data.IsolationLevel.Serializable);
    }

    private async Task<OperationResult<SysUserRolesResponse>> SyncSysRolesImmediateAsync(
        Guid sysUserId,
        IReadOnlyCollection<Guid> sysRoleIds,
        byte[] collectionVersion,
        OperationAuditReason auditReason,
        CancellationToken cancellationToken = default,
        bool validateAdministrator = true
    )
    {
        return await _data.ExecuteTransactionAsync(async transactionCancellationToken =>
        {
            var internalUserId = await _data.Query<SysUser>().Where(x => x.PublicId == sysUserId).Select(x => (long?)x.Id).FirstOrDefaultAsync(transactionCancellationToken);
            if (!internalUserId.HasValue)
            {
                return OperationResult<SysUserRolesResponse>.NotFound();
            }
            if (collectionVersion is not { Length: 32 })
                return OperationResult<SysUserRolesResponse>.Validation("Debe indicar la versión de la colección leída antes de guardar.");
            var snapshot = await GetSysRolesByInternalIdAsync(internalUserId.Value, transactionCancellationToken);
            if (!snapshot.Value!.CollectionVersion.SequenceEqual(collectionVersion))
                return OperationResult<SysUserRolesResponse>.Conflict("Las asignaciones o sus opciones cambiaron. Recargue los datos antes de guardar.");

            if (await PendingDeletionTaskIdAsync(internalUserId.Value, transactionCancellationToken) is not null)
            {
                return OperationResult<SysUserRolesResponse>.Validation("El Usuario del Sistema tiene una eliminación pendiente y sus Roles de acceso no pueden modificarse.");
            }

            var (selectedRoleIds, validationError) = await SysRoleAssignmentSynchronizer.ResolveSelectedRoleIdsAsync(
                _data,
                sysRoleIds,
                transactionCancellationToken
            );
            if (validationError is not null)
            {
                return OperationResult<SysUserRolesResponse>.Validation(validationError);
            }

            var existingAssignments = await _data.Query<SysUserRole>().AsNoTracking()
                .Where(assignment => assignment.SysUserId == internalUserId.Value && _data.Query<SysRole>().Any(role => role.Id == assignment.SysRoleId))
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
                roleId => new SysUserRole
                {
                    SysUserId = internalUserId.Value,
                    SysRoleId = roleId
                }
            );
            if (removesSystemAssignment)
            {
                return OperationResult<SysUserRolesResponse>.Validation(
                    "La asignación obligatoria del administrador bootstrap no se puede quitar."
                );
            }

            if (await HasPendingDeletionAsync(
                    ModelActionExecutionPolicies.SysRoleEntityType,
                    changedRoleIds,
                    transactionCancellationToken
                ))
            {
                return OperationResult<SysUserRolesResponse>.Validation(
                    "No se pueden modificar asignaciones de un Rol de acceso del Sistema con eliminación pendiente."
                );
            }

            if (validateAdministrator && assignmentsToRemove.Count > 0 &&
                !await SysSecurityLifecycleRules.HasEffectiveAdministratorAfterAsync(
                    _data,
                    removedUserRoleIds: assignmentsToRemove.Select(assignment => assignment.Id).ToArray(),
                    addedUserRoles: assignmentsToAdd.Select(assignment => (assignment.SysUserId, assignment.SysRoleId)).ToArray(),
                    cancellationToken: transactionCancellationToken
                ))
            {
                return OperationResult<SysUserRolesResponse>.Validation(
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
                await SecurityOperationAudit.WriteAsync(_audit,
                    "Delete",
                    nameof(SysUserRole),
                    sysUserId,
                    new
                    {
                        SysUserPublicId = sysUserId,
                        SysRolePublicId = rolePublicIds.GetValueOrDefault(assignment.SysRoleId),
                        assignment.IsSystemAssignment
                    },
                    null, auditReason, transactionCancellationToken
                );
            }

            foreach (var assignment in assignmentsToAdd)
            {
                await SecurityOperationAudit.WriteAsync(_audit,
                    "Create",
                    nameof(SysUserRole),
                    sysUserId,
                    null,
                    new
                    {
                        SysUserPublicId = sysUserId,
                        SysRolePublicId = rolePublicIds.GetValueOrDefault(assignment.SysRoleId),
                        assignment.IsSystemAssignment
                    },
                    auditReason, transactionCancellationToken
                );
            }

            return await GetSysRolesByInternalIdAsync(
                internalUserId.Value,
                transactionCancellationToken
            );
        }, cancellationToken, System.Data.IsolationLevel.Serializable);
    }

    private async Task<OperationResult<SysUserRolesResponse>> GetSysRolesByInternalIdAsync(
        long sysUserId,
        CancellationToken cancellationToken
    )
    {
        var assigned = await _data.Query<SysUserRole>().AsNoTracking().Where(x => x.SysUserId == sysUserId).ToDictionaryAsync(x => x.SysRoleId, cancellationToken);
        var roles = await _data.Query<SysRole>().AsNoTracking().OrderBy(x => x.Name).ThenBy(x => x.Code).ToListAsync(cancellationToken);
        var rows = roles.Select(role =>
        {
            assigned.TryGetValue(role.Id, out var relation);
            return new SysUserRoleState(role.PublicId, role.Code, role.Name, role.Description, role.IsSystemRole, role.IsActive, relation is not null, relation?.IsSystemAssignment ?? false);
        }).ToList();
        return OperationResult<SysUserRolesResponse>.Success(new SysUserRolesResponse(
            CollectionSnapshotVersion.Create(nameof(SysUserRolesResponse), sysUserId, roles, assigned.Values), rows));
    }

    private async Task<UseCaseResponse?> ValidateSysUserDeleteAsync(
        SysUser user,
        bool shouldEnforceRequestActor,
        CancellationToken cancellationToken
    )
    {
        if (shouldEnforceRequestActor && _currentSysUser?.SysUserPublicId == user.PublicId)
        {
            return DeleteBlocked(ModelActionExecutionPolicies.SysUserEntityType, user.PublicId, "self-delete-blocked", "El Usuario del Sistema autenticado no se puede eliminar a sí mismo.");
        }

        var isBootstrapUser = await _data.Query<SysUserRole>()
            .AnyAsync(x => x.SysUserId == user.Id && x.IsSystemAssignment, cancellationToken);
        if (isBootstrapUser)
        {
            return DeleteBlocked(ModelActionExecutionPolicies.SysUserEntityType, user.PublicId, "bootstrap-user-protected", "El Usuario del Sistema bootstrap no se puede eliminar.");
        }

        if (!await SysSecurityLifecycleRules.HasEffectiveAdministratorAfterAsync(
                _data,
                excludedSysUserIds: new[] { user.Id },
                cancellationToken: cancellationToken))
        {
            return DeleteBlocked(ModelActionExecutionPolicies.SysUserEntityType, user.PublicId, "last-effective-administrator", "El Usuario del Sistema no se puede eliminar porque el sistema quedaría sin un administrador efectivo.");
        }

        return null;
    }

    private async Task<SysUserLifecycleSnapshot> SysUserSnapshotAsync(
        SysUser user,
        CancellationToken cancellationToken
    )
    {
        var personPublicId = user.PersonId.HasValue
            ? await _data.QueryAll<Person>().Where(x => x.Id == user.PersonId.Value).Select(x => (Guid?)x.PublicId).FirstOrDefaultAsync(cancellationToken)
            : null;
        var groupCount = await _data.Query<SysUserGroup>().CountAsync(x => x.SysUserId == user.Id, cancellationToken);
        var roleCount = await _data.Query<SysUserRole>().CountAsync(x => x.SysUserId == user.Id, cancellationToken);
        return new SysUserLifecycleSnapshot(
            user.PublicId,
            user.Username,
            user.Email,
            user.DisplayName,
            user.UserType,
            user.AuthenticationSource,
            user.IsActive,
            personPublicId,
            groupCount,
            roleCount,
            user.IsDeleted);
    }

    private Task<Guid?> PendingDeletionTaskIdAsync(
        long userId,
        CancellationToken cancellationToken
    )
    {
        return PendingDeletionTaskIdAsync(ModelActionExecutionPolicies.SysUserEntityType, userId, cancellationToken);
    }

    private async Task<IReadOnlyList<SysUserResponse>> DecorateDeletionStateAsync(
        IReadOnlyCollection<SysUserResponse> items,
        CancellationToken cancellationToken
    )
    {
        if (items.Count == 0)
        {
            return Array.Empty<SysUserResponse>();
        }
        var publicIds = items.Select(x => x.Id).Distinct().ToArray();
        var entities = await _data.QueryAll<SysUser>()
            .Where(x => publicIds.Contains(x.PublicId))
            .Select(x => new { x.Id, x.PublicId })
            .ToListAsync(cancellationToken);
        var operationsByEntity = await GovernedOperationSummaryQuery.LatestByEntityAsync(
            _data,
            ModelActionExecutionPolicies.SysUserEntityType,
            entities.ToDictionary(entity => entity.Id, entity => entity.PublicId),
            cancellationToken);
        var entityByPublicId = entities.ToDictionary(entity => entity.PublicId, entity => entity.Id);
        var pendingByEntity = await EntityPendingOperationSummaryQuery.VisibleAsync(_data,
            ModelActionExecutionPolicies.SysUserEntityType, entities.ToDictionary(entity => entity.Id, entity => entity.PublicId),
            operationsByEntity, cancellationToken);
        return items.Select(item =>
        {
            var operations = entityByPublicId.TryGetValue(item.Id, out var entityId)
                ? operationsByEntity.GetValueOrDefault(entityId) ?? []
                : [];
            var deletion = operations.FirstOrDefault(operation =>
                operation.OperationType == ExecutionOperationTypes.Delete
                && (operation.BlocksEntityOperations));
            return item with
            {
                DeletionPending = deletion is not null,
                DeletionTaskId = deletion?.TaskId,
                GovernedOperations = operations,
                PendingOperations = pendingByEntity.GetValueOrDefault(entityId) ?? []
            };
        }).ToList();
    }

    private async Task<Guid?> PendingDeletionTaskIdAsync(
        string entityType,
        long entityId,
        CancellationToken cancellationToken
    )
    {
        return await ExecutionQueueDependencyQuery.ReadCommitted(ModelDb)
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
        return await ExecutionQueueDependencyQuery.ReadCommitted(ModelDb)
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

    private async Task<string?> ValidateSysUserAsync(
        SaveSysUserRequest input,
        long? currentId,
        CancellationToken cancellationToken
    )
    {
        var username = (input.Username ?? string.Empty).Trim();
        var email = (input.Email ?? string.Empty).Trim();
        if (email.Length == 0) return "El correo electrónico es obligatorio. Si hay una Identidad relacionada, completá su correo.";
        var displayName = (input.DisplayName ?? string.Empty).Trim();
        if (displayName.Length == 0) return "El nombre visible es obligatorio. Si hay una Identidad relacionada, completá su nombre.";
        if (string.Equals(input.UserType, SysUserTypes.ExternalAd, StringComparison.OrdinalIgnoreCase)
            && (username.Length == 0 || username.IndexOfAny(['\\', '/', '@', ',', '=']) >= 0))
            return "Para Active Directory, ingresá el nombre de cuenta (sAMAccountName), sin dominio ni correo electrónico.";
        // El usuario interno puede ingresar por correo; el nombre visible tiene su propia autoridad.
        if (username.Length == 0) username = email;
        if (username.Length > 256 || displayName.Length > 256 || email.Length > 320)
            return "El usuario o nombre visible no puede superar 256 caracteres; el correo no puede superar 320.";
        if (email.Length > 0 && !new EmailAddressAttribute().IsValid(email))
            return "Ingrese un correo electrónico válido.";
        if (username.Length > 0 && await _data.QueryAll<SysUser>().AnyAsync(x => x.Username == username && (!currentId.HasValue || x.Id != currentId.Value), cancellationToken))
        {
            return $"Ya existe o existió un Usuario del Sistema con el usuario {username}.";
        }
        if (email.Length > 0 && await _data.QueryAll<SysUser>().AnyAsync(x => x.Email == email && (!currentId.HasValue || x.Id != currentId.Value), cancellationToken))
        {
            return $"Ya existe o existió un Usuario del Sistema con el correo {email}.";
        }
        return null;
    }

    private async Task<(bool Found, long? Id, string Email, string DisplayName)> ResolvePersonIdAsync(
        Guid? publicId,
        CancellationToken cancellationToken
    )
    {
        if (!publicId.HasValue)
        {
            return (true, null, string.Empty, string.Empty);
        }
        if (publicId.Value == Guid.Empty)
        {
            return (false, null, string.Empty, string.Empty);
        }
        var person = await _data.Query<Person>().FirstOrDefaultAsync(x => x.PublicId == publicId.Value, cancellationToken);
        return person is null ? (false, null, string.Empty, string.Empty)
            : (true, person.Id, person.Email.Trim(), person.FullName.Trim());
    }

    private static string? ValidatePassword(SaveSysUserRequest input, SysUser? currentUser)
    {
        var userType = string.IsNullOrWhiteSpace(input.UserType) ? SysUserTypes.Internal : input.UserType.Trim();
        if (!userType.Equals(SysUserTypes.Internal, StringComparison.OrdinalIgnoreCase)
            && !userType.Equals(SysUserTypes.ExternalAd, StringComparison.OrdinalIgnoreCase))
        {
            return "El tipo de Usuario del Sistema debe ser interno o externo Active Directory.";
        }
        if (userType.Equals(SysUserTypes.ExternalAd, StringComparison.OrdinalIgnoreCase))
        {
            return input.Password is null && input.PasswordConfirmation is null
                ? null : "Los usuarios externos no admiten una contraseña local. La contraseña se administra en Active Directory.";
        }
        var requiresPassword = currentUser is null
            || !currentUser.UserType.Equals(SysUserTypes.Internal, StringComparison.OrdinalIgnoreCase)
            || !currentUser.AuthenticationSource.Equals(SysAuthenticationSources.Internal, StringComparison.OrdinalIgnoreCase);
        if (input.Password is null && input.PasswordConfirmation is null && !requiresPassword) return null;
        if (SystemPasswordPolicy.Validate(input.Password) is { } passwordError) return passwordError;
        if (!string.Equals(input.Password, input.PasswordConfirmation, StringComparison.Ordinal)) return "La contraseña y su verificación deben coincidir.";
        return null;
    }

    private void ApplyPassword(SysUser user, SaveSysUserRequest input)
    {
        if (user.UserType == SysUserTypes.ExternalAd)
        {
            user.PasswordHash = string.Empty;
            user.PasswordMetadata = "AD";
            user.AllowLocalPasswordFallback = false;
        }
        else if (input.Password is not null)
        {
            user.PasswordHash = _passwordHasher.HashPassword(input.Password);
            user.PasswordMetadata = "PBKDF2-SHA256";
            user.FailedLoginAttempts = 0;
            user.LockedUntil = null;
        }
    }

    private static void ApplySysUser(
        SysUser user,
        SaveSysUserRequest input,
        long? personId,
        bool updateAuthentication = true
    )
    {
        user.Username = (input.Username ?? string.Empty).Trim();
        user.Email = (input.Email ?? string.Empty).Trim();
        if (user.Username.Length == 0 && user.Email.Length > 0)
        {
            user.Username = user.Email;
        }
        user.DisplayName = (input.DisplayName ?? string.Empty).Trim();
        if (updateAuthentication)
        {
            user.UserType = string.Equals(input.UserType?.Trim(), SysUserTypes.ExternalAd, StringComparison.OrdinalIgnoreCase)
                ? SysUserTypes.ExternalAd : SysUserTypes.Internal;
            user.AuthenticationSource = user.UserType.Equals(SysUserTypes.ExternalAd, StringComparison.OrdinalIgnoreCase) ? SysAuthenticationSources.ActiveDirectory : SysAuthenticationSources.Internal;
            user.PasswordHash ??= string.Empty;
            user.PasswordMetadata ??= string.Empty;
        }
        user.IsActive = input.IsActive;
        user.PersonId = personId;
    }

    private static SysUserResponse ToResponse(
        SysUser user,
        Guid? personId,
        bool isBootstrapUser = false
    )
    {
        return new(user.PublicId, user.Username, user.Email, user.DisplayName, user.UserType, user.AuthenticationSource, user.IsActive, personId, isBootstrapUser) { RowVersion = user.RowVersion.ToArray() };
    }

    private static object SysUserAuditPayload(
        SysUser user,
        Guid? personId,
        bool isBootstrapUser
    )
    {
        return new
    {
        user.Username,
        user.Email,
        user.DisplayName,
        user.UserType,
        user.AuthenticationSource,
        user.IsActive,
        PersonPublicId = personId,
        IsBootstrapUser = isBootstrapUser
    };
    }

    private sealed record SysUserLifecycleSnapshot(
        Guid Id,
        string Username,
        string Email,
        string DisplayName,
        string UserType,
        string AuthenticationSource,
        bool IsActive,
        Guid? PersonId,
        int GroupCount,
        int DirectRoleCount,
        bool IsDeleted
    );
}
