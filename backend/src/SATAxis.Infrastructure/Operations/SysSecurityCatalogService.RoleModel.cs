using SATAxis.Infrastructure.Operations.ModelDefinitions;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Auth;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class SysSecurityCatalogService
{
    internal Task<OperationResult<SysRoleResponse>> SaveRoleModelAsync(Guid? id, SaveSysRoleRequest input,
        PutSysRoleRequest? request, CancellationToken ct, Guid? localSubmissionKey = null)
        => SecurityTransactionAsync(async token =>
        {
            var role = id.HasValue ? await SecurityDb.SysRoles.IgnoreQueryFilters().SingleOrDefaultAsync(x => x.PublicId == id && !x.IsDeleted, token) : null;
            if (id.HasValue && role is null) return OperationResult<SysRoleResponse>.NotFound();
            if (role is not null)
            {
                await SecurityDb.Entry(role).ReloadAsync(token);
                ConsoleUpdateExecution.Validate(request!, role.RowVersion);
                if (await HasSecurityChangeAsync(nameof(SysRole), role.Id, token))
                    return OperationResult<SysRoleResponse>.Conflict("El Rol tiene un cambio pendiente; espere su resolución.");
            }
            var before = role is null ? null : await ReadRoleModelAsync(role, token);
            if (role is not null && ((input.SysUserIds is not null
                    && !request!.SysUserCollectionVersion.SequenceEqual(before!.SysUserCollectionVersion))
                || (input.SysGroupIds is not null && !request!.SysGroupCollectionVersion.SequenceEqual(before!.SysGroupCollectionVersion))))
                return OperationResult<SysRoleResponse>.Conflict("Las asignaciones o sus opciones cambiaron. Recargue los datos antes de guardar.");
            var menu = NormalizeMenuJson(input.SysMenuPermissionsJson);
            if (before is not null && SysMenuPermissionsDocument.Equivalent(before.SysMenuPermissionsJson, menu))
                menu = before.SysMenuPermissionsJson;
            var after = new PutSysRoleRequest { Code = NormalizeCode(input.Code), Name = NormalizeText(input.Name, 256),
                Description = (input.Description ?? "").Trim(), SysMenuPermissionsJson = menu,
                ResourcePermissionKeys = input.ResourcePermissionKeys?.Order(StringComparer.Ordinal).ToArray()
                    ?? before?.ResourcePermissionKeys ?? [],
                IsActive = input.IsActive, RowVersion = role?.RowVersion.ToArray() ?? [],
                SysUserIds = AssignmentIds(input.SysUserIds ?? before?.SysUserIds ?? [], "Usuarios"),
                SysGroupIds = AssignmentIds(input.SysGroupIds ?? before?.SysGroupIds ?? [], "Grupos"),
                SysUserCollectionVersion = before?.SysUserCollectionVersion ?? [], SysGroupCollectionVersion = before?.SysGroupCollectionVersion ?? [] };
            await ValidateRoleModelAsync(role, after, token);
            var creation = role is null || role.CreationPending;
            var intent = creation ? null : PartialUpdateContract<PutSysRoleRequest>.Describe(before!, after, SecurityJson, request!.RequestedProperties);
            IReadOnlyList<string> operations = creation ? [ExecutionOperationTypes.Create] : RoleModelOperations(intent!, after.IsActive);
            if (operations.Count == 0) return OperationResult<SysRoleResponse>.Success((await GetRoleAsync(role!.PublicId, token))!);
            var permissionOperations = operations.ToList();
            if (creation)
            {
                if (after.IsActive) permissionOperations.Add(ExecutionOperationTypes.Activate);
                if (after.ResourcePermissionKeys.Count > 0 || after.SysMenuPermissionsJson != "{}")
                    permissionOperations.Add(ExecutionOperationTypes.UpdateSystemPermissions);
                if (after.SysUserIds.Count > 0) permissionOperations.Add(ExecutionOperationTypes.UpdateSystemAssignments);
                if (after.SysGroupIds.Count > 0) permissionOperations.Add(ExecutionOperationTypes.UpdateSystemGroups);
            }
            var requiredPermissions = await SecurityDefinitionPermissions.RequireAsync(_permissions, nameof(SysRole), permissionOperations, token);
            await ModelChangeAdmissionGuard.RequireDefinitionAsync(SecurityDb, nameof(SysRole), role?.Id ?? 0, before, after, token, intent);
            var governed = localSubmissionKey.HasValue || await RequiresSecurityGovernanceAsync(nameof(SysRole), operations, token);
            if (governed && _tasks is null) throw new InvalidOperationException("No está disponible el servicio de gobierno de seguridad.");
            if (role is null)
            {
                role = new SysRole { Code = after.Code, Name = after.Name, Description = after.Description,
                    SysMenuPermissionsJson = "{}", IsActive = false, IsSystemRole = false, CreationPending = true };
                _data.Add(role);
                await _data.SaveChangesAsync(token);
                after = CopyRoleModel(after, role.RowVersion, (await ReadRoleUsersAsync(role.Id, token)).Version,
                    (await ReadRoleGroupsAsync(role.Id, token)).Version);
            }
            if (governed)
            {
                var task = await PrepareSecurityAsync(role, creation ? null : SysRoleDefinition.From(before!), SysRoleDefinition.From(after), intent, operations,
                    await RoleDependenciesAsync(role.Id, after, token), input.OperationReason, token, localSubmissionKey, requiredPermissions);
                return OperationResult<SysRoleResponse>.Success((await GetRoleAsync(role.PublicId, token))! with { GovernedTask = task });
            }
            var auditReason = await CaptureSecurityReasonAsync(nameof(SysRole), operations, input.OperationReason, token);
            await PersistRoleModelAsync(role, after, auditReason, token);
            await CatalogModelNotice.PublishAppliedAsync(SecurityDb, role, operations, token, beforeValues: before, afterValues: after);
            return OperationResult<SysRoleResponse>.Success((await GetRoleAsync(role.PublicId, token))!);
        }, ct);

    private Task ApplyRoleModelAsync(ExecutionQueueItem task, AccessChangeEntitySnapshot snapshot,
        GovernedCommandApplicationCheckpoint checkpoint, JsonElement payload, CancellationToken ct)
        => ApplyRoleDefinitionAsync(ModelDefinitionApplication.FromJob(task, snapshot, checkpoint), payload, ct);

    private async Task<string> ApplyRoleDefinitionAsync(ModelDefinitionApplication definition, JsonElement payload, CancellationToken ct)
    {
        var role = await SecurityDb.SysRoles.IgnoreQueryFilters().SingleAsync(x => x.Id == definition.EntityId && !x.IsDeleted, ct);
        await SecurityDb.Entry(role).ReloadAsync(ct);
        definition.RequireVersion(role.RowVersion);
        var approved = GovernedModelDefinitionJson.Read<SysRoleDefinition>(definition.AfterJson,
            "La tarea no conserva la definición aprobada del Rol.", SecurityJson);
        var creation = definition.OperationType == ExecutionOperationTypes.Create;
        var frozenBefore = creation ? null : GovernedModelDefinitionJson.Read<SysRoleDefinition>(definition.BeforeJson,
            "La tarea no conserva la definición anterior del Rol.", SecurityJson);
        var legacy = payload.TryGetProperty(ResourcePermissionApprovalGuard.PayloadProperty, out var required)
                && required.ValueKind == JsonValueKind.Array
                && required.EnumerateArray().Any(key => key.ValueKind == JsonValueKind.String
                    && key.GetString() == LegacySecurityPermissions.RetiredKey)
            || approved.ResourcePermissionKeys?.Contains(LegacySecurityPermissions.RetiredKey, StringComparer.Ordinal) == true
            || frozenBefore?.ResourcePermissionKeys?.Contains(LegacySecurityPermissions.RetiredKey, StringComparer.Ordinal) == true;
        var after = VisibleRoleDefinition(approved, legacy).ToRequest(Convert.FromBase64String(definition.Version));
        var before = await ReadRoleModelAsync(role, ct, after.SysUserCollectionVersion, after.SysGroupCollectionVersion);
        var (version, intent) = GovernedModelUpdateIntent.Require<PutSysRoleRequest>(definition.OperationType, definition.BeforeJson, definition.AfterJson, payload,
            "sysUserCollectionVersion", "sysGroupCollectionVersion");
        if (creation)
        {
            if (!role.CreationPending || role.IsActive || role.IsSystemRole || role.SysMenuPermissionsJson != "{}"
                || await _data.Query<SysUserRole>().AnyAsync(x => x.SysRoleId == role.Id, ct)
                || await _data.Query<SysGroupRole>().AnyAsync(x => x.SysRoleId == role.Id, ct))
                throw new InvalidOperationException("El alta del Rol ya no conserva su reserva inerte.");
            definition.RequireOperations(payload, [ExecutionOperationTypes.Create]);
        }
        else
        {
            definition.RequireBaseVersion(version);
            var currentDefinition = SysRoleDefinition.From(before);
            if (after.ResourcePermissionKeys is null)
                currentDefinition = currentDefinition with { ResourcePermissionKeys = null };
            var previous = VisibleRoleDefinition(frozenBefore!, legacy);
            if (legacy && previous.ResourcePermissionKeys is { } previousKeys && currentDefinition.ResourcePermissionKeys is { } currentKeys)
            {
                var added = currentKeys.Except(previousKeys, StringComparer.Ordinal)
                    .Where(LegacySecurityPermissions.WasAddedByAuthorizationMigration).ToArray();
                previous = previous with { ResourcePermissionKeys = [.. previousKeys.Concat(added).Order(StringComparer.Ordinal)] };
                if (after.ResourcePermissionKeys is { } afterKeys && added.Length > 0)
                {
                    after = (VisibleRoleDefinition(approved, legacy) with
                    {
                        ResourcePermissionKeys = [.. afterKeys.Union(added, StringComparer.Ordinal).Order(StringComparer.Ordinal)]
                    }).ToRequest(Convert.FromBase64String(definition.Version));
                }
            }
            GovernedModelUpdateIntent.RequireSameJson(JsonSerializer.Serialize(currentDefinition, SecurityJson),
                JsonSerializer.Serialize(previous, SecurityJson));
            definition.RequireOperations(payload, RoleModelOperations(intent!, after.IsActive));
        }
        var frozenDependencies = payload.GetProperty("modelDefinitionJson").GetString()!;
        GovernedModelUpdateIntent.RequireSameJson(await RoleDependenciesAsync(role.Id, after, ct, UserReferenceVersion.IsProjected(frozenDependencies)), frozenDependencies);
        await ValidateRoleModelAsync(role, after, ct);
        await PersistRoleModelAsync(role, after, OperationAuditReason.Reused(definition.OperationReason), ct);
        await CatalogModelNotice.PublishAppliedAsync(SecurityDb, role,
            definition.OperationType == ExecutionOperationTypes.Create ? [ExecutionOperationTypes.Create] : RoleModelOperations(intent!, after.IsActive), ct, definition.JobId, beforeValues: before, request: definition.Request);
        return definition.Request is null ? definition.AfterJson
            : JsonSerializer.Serialize(SysRoleDefinition.From(await ReadRoleModelAsync(role, ct)), SecurityJson);
    }

    private static IReadOnlyList<string> RoleModelOperations(UpdateIntent intent, bool isActive)
    {
        var operations = ModelChangeOperations.ForChanges(
            intent.ChangedProperties.Any(x => x is not ("isActive" or "sysMenuPermissionsJson" or "resourcePermissionKeys" or "sysUserIds" or "sysGroupIds" or "sysUserCollectionVersion" or "sysGroupCollectionVersion")), false,
            intent.ChangedProperties.Contains("isActive"), isActive ? "Active" : "Inactive").ToList();
        if (intent.ChangedProperties.Contains("sysMenuPermissionsJson") || intent.ChangedProperties.Contains("resourcePermissionKeys"))
            operations.Add(ExecutionOperationTypes.UpdateSystemPermissions);
        if (intent.ChangedProperties.Contains("sysUserIds")) operations.Add(ExecutionOperationTypes.UpdateSystemAssignments);
        if (intent.ChangedProperties.Contains("sysGroupIds")) operations.Add(ExecutionOperationTypes.UpdateSystemGroups);
        return operations;
    }

    private async Task ValidateRoleModelAsync(SysRole? role, PutSysRoleRequest after, CancellationToken ct)
    {
        if (await ValidateRoleAsync(after.ToSaveRequest(), role?.Id, ct) is { } error) throw new ValidationException(error);
        if (after.ResourcePermissionKeys is { } keys && !ResourcePermissionCatalog.IsValidSelection(keys))
            throw new ValidationException("La selección contiene permisos desconocidos, duplicados o todavía no asignables.");
        if (role?.IsSystemRole == true && role.Code != after.Code)
            throw new ValidationException("El código de un Rol de acceso del Sistema protegido no se puede modificar.");
        if (role?.Code == SysRoleCodes.SuperAdministrator && !after.IsActive)
            throw new ValidationException("El Rol Super Administrador debe permanecer activo.");
        if (role?.Code == SysRoleCodes.SuperAdministrator
            && after.ResourcePermissionKeys is { } retained
            && SecurityAdministrationPermissions.RecoveryGrants.Any(key => !retained.Contains(key, StringComparer.Ordinal)))
            throw new ValidationException("El Rol Super Administrador debe conservar los permisos mínimos de recuperación.");
        await ValidateRoleAssignmentsAsync(role, after, ct);
    }

    private async Task PersistRoleModelAsync(SysRole role, PutSysRoleRequest after, OperationAuditReason auditReason, CancellationToken ct)
    {
        var before = await ReadRoleModelAsync(role, ct, after.SysUserCollectionVersion, after.SysGroupCollectionVersion);
        var creation = role.CreationPending;
        role.Code = after.Code; role.Name = after.Name; role.Description = after.Description;
        role.SysMenuPermissionsJson = after.SysMenuPermissionsJson; role.IsActive = after.IsActive; role.CreationPending = false;
        if (after.ResourcePermissionKeys is { } permissions && !permissions.SequenceEqual(before.ResourcePermissionKeys!, StringComparer.Ordinal))
        {
            var grants = await SecurityDb.SysRoleResourcePermissions.Where(grant => grant.SysRoleId == role.Id).ToListAsync(ct);
            SecurityDb.SysRoleResourcePermissions.RemoveRange(grants.Where(grant => !ResourcePermissionCatalog.IsUnavailablePermission(grant.PermissionKey)
                && !permissions.Contains(grant.PermissionKey, StringComparer.Ordinal)));
            foreach (var key in permissions.Except(grants.Select(grant => grant.PermissionKey), StringComparer.Ordinal))
                SecurityDb.SysRoleResourcePermissions.Add(new SysRoleResourcePermission
                {
                    SysRoleId = role.Id, PermissionKey = key, GrantedBySysUserId = SecurityDb.CurrentActorId
                });
            role.UpdatedAt = DateTimeOffset.UtcNow;
            SecurityDb.Entry(role).Property(x => x.UpdatedAt).IsModified = true;
        }
        await _data.SaveChangesAsync(ct);
        await PersistRoleAssignmentsAsync(role, after, auditReason, ct);
        await WriteSecurityAuditAsync(creation ? "Create" : "Update", nameof(SysRole), role.PublicId,
            before, after, auditReason, ct);
    }

    private async Task<PutSysRoleRequest> ReadRoleModelAsync(SysRole role, CancellationToken ct,
        byte[]? capturedUserVersion = null, byte[]? capturedGroupVersion = null)
    {
        var users = await ReadRoleUsersAsync(role.Id, ct);
        var groups = await ReadRoleGroupsAsync(role.Id, ct);
        var value = PutSysRoleRequest.From(ToResponse(role));
        return new() { Code = value.Code, Name = value.Name, Description = value.Description,
            SysMenuPermissionsJson = value.SysMenuPermissionsJson, IsActive = value.IsActive, RowVersion = value.RowVersion,
            ResourcePermissionKeys = await ReadRoleResourcePermissionsAsync(role.Id, ct),
            SysUserIds = users.Items.Select(x => x.Id).Order().ToArray(), SysGroupIds = groups.Items.Select(x => x.Id).Order().ToArray(),
            SysUserCollectionVersion = capturedUserVersion ?? users.Version, SysGroupCollectionVersion = capturedGroupVersion ?? groups.Version };
    }

    private static SysRoleDefinition VisibleRoleDefinition(SysRoleDefinition role, bool legacy)
    {
        var keys = legacy && role.ResourcePermissionKeys is { } legacyKeys
            ? LegacySecurityPermissions.ProjectRoleGrants(legacyKeys) : role.ResourcePermissionKeys;
        return role with { ResourcePermissionKeys = keys?.Where(key => !ResourcePermissionCatalog.IsUnavailablePermission(key)).ToArray() };
    }

    private async Task<string[]> ReadRoleResourcePermissionsAsync(long roleId, CancellationToken ct)
    {
        var keys = await SecurityDb.SysRoleResourcePermissions.AsNoTracking().IgnoreQueryFilters().Where(grant => grant.SysRoleId == roleId)
            .Select(grant => grant.PermissionKey).ToArrayAsync(ct);
        return keys.Where(key => !ResourcePermissionCatalog.IsUnavailablePermission(key)).Order(StringComparer.Ordinal).ToArray();
    }

    private async Task<string> RoleDependenciesAsync(long roleId, PutSysRoleRequest after, CancellationToken ct, bool projected = true)
    {
        var userLinks = await _data.Query<SysUserRole>().AsNoTracking().Where(x => x.SysRoleId == roleId).OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.SysUserId, x.IsSystemAssignment, Version = Convert.ToBase64String(x.RowVersion) }).ToArrayAsync(ct);
        var groupLinks = await _data.Query<SysGroupRole>().AsNoTracking().Where(x => x.SysRoleId == roleId).OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.SysGroupId, x.IsSystemAssignment, Version = Convert.ToBase64String(x.RowVersion) }).ToArrayAsync(ct);
        var userIds = userLinks.Select(x => x.SysUserId).ToArray();
        var groupIds = groupLinks.Select(x => x.SysGroupId).ToArray();
        var users = await _data.QueryAll<SysUser>().AsNoTracking().Where(x => userIds.Contains(x.Id) || after.SysUserIds.Contains(x.PublicId)).OrderBy(x => x.Id)
            .ToArrayAsync(ct);
        var projectedUsers = users.Select(x => new { x.PublicId,
            Version = projected ? UserReferenceVersion.Capture(x) : Convert.ToBase64String(x.RowVersion), x.IsDeleted, x.CreationPending }).ToArray();
        var groups = await _data.QueryAll<SysGroup>().AsNoTracking().Where(x => groupIds.Contains(x.Id) || after.SysGroupIds.Contains(x.PublicId)).OrderBy(x => x.Id)
            .Select(x => new { x.PublicId, Version = Convert.ToBase64String(x.RowVersion), x.IsDeleted, x.CreationPending }).ToArrayAsync(ct);
        return JsonSerializer.Serialize(new { UserAssignments = userLinks, GroupAssignments = groupLinks, Users = projectedUsers, Groups = groups }, SecurityJson);
    }

    private static PutSysRoleRequest CopyRoleModel(PutSysRoleRequest value, byte[] version,
        byte[]? userVersion = null, byte[]? groupVersion = null)
        => new() { Code = value.Code, Name = value.Name, Description = value.Description,
            SysMenuPermissionsJson = value.SysMenuPermissionsJson, IsActive = value.IsActive, RowVersion = version.ToArray(),
            ResourcePermissionKeys = value.ResourcePermissionKeys,
            SysUserIds = value.SysUserIds.ToArray(), SysGroupIds = value.SysGroupIds.ToArray(),
            SysUserCollectionVersion = (userVersion ?? value.SysUserCollectionVersion).ToArray(),
            SysGroupCollectionVersion = (groupVersion ?? value.SysGroupCollectionVersion).ToArray() };
}
