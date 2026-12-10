using SATAxis.Infrastructure.Operations.ModelDefinitions;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class SysSecurityCatalogService
{
    internal Task<OperationResult<SysGroupResponse>> SaveGroupModelAsync(Guid? id, SaveSysGroupRequest input,
        PutSysGroupRequest? request, CancellationToken ct, bool validatePut = true, Guid? localSubmissionKey = null)
        => SecurityTransactionAsync(async token =>
        {
            var group = id.HasValue ? await SecurityDb.SysGroups.IgnoreQueryFilters().SingleOrDefaultAsync(x => x.PublicId == id && !x.IsDeleted, token) : null;
            if (id.HasValue && group is null) return OperationResult<SysGroupResponse>.NotFound();
            if (group is not null)
            {
                await SecurityDb.Entry(group).ReloadAsync(token);
                if (validatePut) ConsoleUpdateExecution.Validate(request!, group.RowVersion);
                else if (!request!.RowVersion.AsSpan().SequenceEqual(group.RowVersion))
                    return OperationResult<SysGroupResponse>.Conflict("El registro cambió. Recargue los datos antes de guardar.");
                if (await HasSecurityChangeAsync(nameof(SysGroup), group.Id, token))
                    return OperationResult<SysGroupResponse>.Conflict("El Grupo tiene un cambio pendiente; espere su resolución.");
            }
            var before = group is null ? null : await ReadGroupModelAsync(group, token);
            var temporary = new SysGroup();
            ApplyGroup(temporary, input);
            var selected = input.SysRoleIds?.Order().ToArray() ?? before?.SysRoleIds?.ToArray() ?? [];
            var selectedUsers = AssignmentIds(input.SysUserIds ?? before?.SysUserIds ?? [], "Usuarios");
            if (selected.Any(x => x == Guid.Empty) || selected.Distinct().Count() != selected.Length)
                throw new ValidationException("La selección de Roles contiene identificadores vacíos o duplicados.");
            if (group is not null && input.SysRoleIds is not null)
            {
                var roleState = await GetGroupRolesByInternalIdAsync(group.Id, token);
                if (request!.SysRoleCollectionVersion is not { Length: 32 }
                    || !request.SysRoleCollectionVersion.SequenceEqual(roleState.Value!.CollectionVersion))
                    return OperationResult<SysGroupResponse>.Conflict("Las asignaciones o sus opciones cambiaron. Recargue los datos antes de guardar.");
            }
            if (group is not null && input.SysUserIds is not null
                && (request!.SysUserCollectionVersion is not { Length: 32 }
                    || !request.SysUserCollectionVersion.SequenceEqual(before!.SysUserCollectionVersion)))
                return OperationResult<SysGroupResponse>.Conflict("Las membresías o sus opciones cambiaron. Recargue los datos antes de guardar.");
            var after = CopyGroupModel(PutSysGroupRequest.From(ToResponse(temporary, false)), group?.RowVersion ?? [],
                selected, before?.SysRoleCollectionVersion ?? [], selectedUsers, before?.SysUserCollectionVersion ?? []);
            await ValidateGroupModelAsync(group, after, token);
            var creation = group is null || group.CreationPending;
            var intent = creation ? null : PartialUpdateContract<PutSysGroupRequest>.Describe(before!, after, SecurityJson, request!.RequestedProperties);
            IReadOnlyList<string> operations = creation ? [ExecutionOperationTypes.Create] : GroupOperations(before!, after, intent!);
            if (operations.Count == 0) return OperationResult<SysGroupResponse>.Success((await GetGroupAsync(group!.PublicId, token))!);
            var permissionOperations = operations.ToList();
            if (creation)
            {
                if (after.IsActive) permissionOperations.Add(ExecutionOperationTypes.Activate);
                if (after.SysRoleIds!.Count > 0) permissionOperations.Add(ExecutionOperationTypes.UpdateSystemRoles);
                if (after.SysUserIds.Count > 0) permissionOperations.Add(ExecutionOperationTypes.UpdateSystemAssignments);
            }
            var requiredPermissions = await SecurityDefinitionPermissions.RequireAsync(_permissions, nameof(SysGroup), permissionOperations, token);
            await ModelChangeAdmissionGuard.RequireDefinitionAsync(SecurityDb, nameof(SysGroup), group?.Id ?? 0, before, after, token, intent);
            var governed = localSubmissionKey.HasValue || await RequiresSecurityGovernanceAsync(nameof(SysGroup), operations, token);
            if (governed && _tasks is null) throw new InvalidOperationException("No está disponible el servicio de gobierno de seguridad.");
            if (group is null)
            {
                group = new SysGroup();
                ApplyGroup(group, after.ToSaveRequest());
                group.IsActive = false;
                group.CreationPending = true;
                _data.Add(group);
                await _data.SaveChangesAsync(token);
                after = CopyGroupModel(after, group.RowVersion, selected, (await GetGroupRolesByInternalIdAsync(group.Id, token)).Value!.CollectionVersion,
                    selectedUsers, (await ReadGroupUsersAsync(group.Id, after.GroupSource, token)).Version);
            }
            if (governed)
            {
                var task = await PrepareSecurityAsync(group, creation ? null : SysGroupDefinition.From(before!), SysGroupDefinition.From(after), intent, operations,
                    await GroupDependenciesAsync(group.Id, selected, selectedUsers, token), input.OperationReason, token, localSubmissionKey, requiredPermissions);
                return OperationResult<SysGroupResponse>.Success((await GetGroupAsync(group.PublicId, token))! with { GovernedTask = task });
            }
            var auditReason = await CaptureSecurityReasonAsync(nameof(SysGroup), operations, input.OperationReason, token);
            await PersistGroupModelAsync(group, after, auditReason, token);
            await CatalogModelNotice.PublishAppliedAsync(SecurityDb, group, operations, token, beforeValues: before, afterValues: after);
            return OperationResult<SysGroupResponse>.Success((await GetGroupAsync(group.PublicId, token))!);
        }, ct);

    public async Task<OperationResult<SysGroupRolesResponse>> SyncGroupRolesAsync(Guid sysGroupId,
        IReadOnlyCollection<Guid> sysRoleIds, byte[] collectionVersion, CancellationToken cancellationToken = default,
        string? operationReason = null)
    {
        if (collectionVersion is not { Length: 32 })
            return OperationResult<SysGroupRolesResponse>.Validation("Debe indicar la versión de la colección leída antes de guardar.");
        var group = await GetGroupAsync(sysGroupId, cancellationToken);
        if (group is null) return OperationResult<SysGroupRolesResponse>.NotFound();
        var request = CopyGroupModel(PutSysGroupRequest.From(group), group.RowVersion, sysRoleIds, collectionVersion,
            operationReason: operationReason);
        var result = LocalModelChangeCatalog.SubmissionKey(_tasks) is Guid key
            ? await SaveLocalGroupAsync(sysGroupId, request.ToSaveRequest(), request, key, cancellationToken, validatePut: false)
            : await SaveGroupModelAsync(sysGroupId, request.ToSaveRequest(), request, cancellationToken, validatePut: false);
        if (result.Status == OperationStatus.Conflict) return OperationResult<SysGroupRolesResponse>.Conflict(result.Error!);
        if (result.Status != OperationStatus.Success) return OperationResult<SysGroupRolesResponse>.Validation(result.Error!);
        var roles = await GetGroupRolesAsync(sysGroupId, cancellationToken);
        return OperationResult<SysGroupRolesResponse>.Success(roles.Value! with { GovernedTask = result.Value!.GovernedTask });
    }

    private Task ApplyGroupModelAsync(ExecutionQueueItem task, AccessChangeEntitySnapshot snapshot,
        GovernedCommandApplicationCheckpoint checkpoint, JsonElement payload, CancellationToken ct)
        => ApplyGroupDefinitionAsync(ModelDefinitionApplication.FromJob(task, snapshot, checkpoint), payload, ct);

    private async Task<string> ApplyGroupDefinitionAsync(ModelDefinitionApplication definition, JsonElement payload, CancellationToken ct)
    {
        var group = await SecurityDb.SysGroups.IgnoreQueryFilters().SingleAsync(x => x.Id == definition.EntityId && !x.IsDeleted, ct);
        await SecurityDb.Entry(group).ReloadAsync(ct);
        definition.RequireVersion(group.RowVersion);
        var after = GovernedModelDefinitionJson.Read<SysGroupDefinition>(definition.AfterJson, "La tarea no conserva la definición aprobada del Grupo.", SecurityJson).ToRequest(Convert.FromBase64String(definition.Version));
        var before = await ReadGroupModelAsync(group, ct, after.SysRoleCollectionVersion, after.SysUserCollectionVersion);
        var (version, intent) = GovernedModelUpdateIntent.Require<PutSysGroupRequest>(definition.OperationType, definition.BeforeJson, definition.AfterJson, payload,
            "sysRoleCollectionVersion", "sysUserCollectionVersion");
        if (definition.OperationType == ExecutionOperationTypes.Create)
        {
            if (!group.CreationPending || group.IsActive || before.SysRoleIds!.Count != 0 || before.SysUserIds.Count != 0)
                throw new InvalidOperationException("El alta del Grupo ya no conserva su reserva inerte.");
            definition.RequireOperations(payload, [ExecutionOperationTypes.Create]);
        }
        else
        {
            definition.RequireBaseVersion(version);
            GovernedModelUpdateIntent.RequireSameJson(JsonSerializer.Serialize(SysGroupDefinition.From(before), SecurityJson), definition.BeforeJson);
            definition.RequireOperations(payload, GroupOperations(before, after, intent!));
        }
        var frozenDependencies = payload.GetProperty("modelDefinitionJson").GetString()!;
        GovernedModelUpdateIntent.RequireSameJson(await GroupDependenciesAsync(group.Id, after.SysRoleIds!, after.SysUserIds, ct, UserReferenceVersion.IsProjected(frozenDependencies)), frozenDependencies);
        await ValidateGroupModelAsync(group, after, ct);
        await PersistGroupModelAsync(group, after, OperationAuditReason.Reused(definition.OperationReason), ct);
        await CatalogModelNotice.PublishAppliedAsync(SecurityDb, group,
            definition.OperationType == ExecutionOperationTypes.Create ? [ExecutionOperationTypes.Create] : GroupOperations(before, after, intent!), ct, definition.JobId, beforeValues: before, request: definition.Request);
        return definition.Request is null ? definition.AfterJson
            : JsonSerializer.Serialize(SysGroupDefinition.From(await ReadGroupModelAsync(group, ct)), SecurityJson);
    }

    private async Task ValidateGroupModelAsync(SysGroup? group, PutSysGroupRequest after, CancellationToken ct)
    {
        if (await ValidateGroupAsync(after.ToSaveRequest(), group?.Id, ct) is { } error) throw new ValidationException(error);
        List<SysGroupRole> existing = group is null ? [] : await _data.Query<SysGroupRole>().AsNoTracking()
            .Where(x => x.SysGroupId == group.Id && _data.Query<SysRole>().Any(role => role.Id == x.SysRoleId)).ToListAsync(ct);
        if (group is not null && group.Code != after.Code
            && await _data.Query<SysGroupRole>().AnyAsync(x => x.SysGroupId == group.Id && x.IsSystemAssignment, ct))
            throw new ValidationException("El código de un Grupo de acceso del Sistema protegido no se puede modificar.");
        var (selected, validation) = await SysRoleAssignmentSynchronizer.ResolveSelectedRoleIdsAsync(_data, after.SysRoleIds!, ct);
        if (validation is not null) throw new ValidationException(validation);
        var (remove, add, changed, protectedRemoval) = SysRoleAssignmentSynchronizer.CreatePlan(existing, selected,
            x => x.SysRoleId, x => x.IsSystemAssignment, role => new SysGroupRole { SysGroupId = group?.Id ?? 0, SysRoleId = role });
        if (protectedRemoval) throw new ValidationException("Los vínculos obligatorios creados por el sistema no se pueden quitar.");
        foreach (var roleId in changed)
            if (await HasSecurityChangeAsync(nameof(SysRole), roleId, ct))
                throw new ValidationException("Un Rol seleccionado tiene un cambio pendiente; espere su resolución.");
        await ValidateGroupAdministratorAsync(group, after, remove, add, ct);
    }

    private async Task PersistGroupModelAsync(SysGroup group, PutSysGroupRequest after, OperationAuditReason auditReason, CancellationToken ct)
    {
        var before = await ReadGroupModelAsync(group, ct, after.SysRoleCollectionVersion, after.SysUserCollectionVersion);
        var creation = group.CreationPending;
        ApplyGroup(group, after.ToSaveRequest());
        group.CreationPending = false;
        await _data.SaveChangesAsync(ct);
        var version = (await GetGroupRolesByInternalIdAsync(group.Id, ct)).Value!.CollectionVersion;
        var result = await SyncGroupRolesImmediateAsync(group.PublicId, after.SysRoleIds!, version, auditReason, ct,
            validateAdministrator: false);
        if (result.Status != OperationStatus.Success) throw new ValidationException(result.Error!);
        await PersistGroupUsersAsync(group, after, auditReason, ct);
        var intent = PartialUpdateContract<PutSysGroupRequest>.Describe(before, after, SecurityJson);
        if (creation || intent.ChangedProperties.Any(x => x is not ("sysRoleIds" or "sysRoleCollectionVersion" or "sysUserIds" or "sysUserCollectionVersion")))
            await WriteSecurityAuditAsync(creation ? "Create" : "Update", nameof(SysGroup), group.PublicId,
                creation ? null : before, after, auditReason, ct);
    }

    private async Task<PutSysGroupRequest> ReadGroupModelAsync(SysGroup group, CancellationToken ct,
        byte[]? capturedCollectionVersion = null, byte[]? capturedUserVersion = null)
    {
        var roles = (await GetGroupRolesByInternalIdAsync(group.Id, ct)).Value!;
        var users = await ReadGroupUsersAsync(group.Id, group.GroupSource, ct);
        return CopyGroupModel(PutSysGroupRequest.From(ToResponse(group, false)), group.RowVersion,
            roles.Items.Where(x => x.Assigned).Select(x => x.Id).ToArray(), capturedCollectionVersion ?? roles.CollectionVersion,
            users.Items.Select(x => x.Id).ToArray(), capturedUserVersion ?? users.Version);
    }

    private async Task<string> GroupDependenciesAsync(long groupId, IReadOnlyCollection<Guid> selected,
        IReadOnlyCollection<Guid> selectedUsers, CancellationToken ct, bool projected = true)
    {
        var assignments = await _data.Query<SysGroupRole>().AsNoTracking().Where(x => x.SysGroupId == groupId).OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.SysRoleId, x.IsSystemAssignment, Version = Convert.ToBase64String(x.RowVersion) }).ToArrayAsync(ct);
        var assignedIds = assignments.Select(x => x.SysRoleId).ToArray();
        var roles = await _data.QueryAll<SysRole>().AsNoTracking().Where(x => assignedIds.Contains(x.Id) || selected.Contains(x.PublicId)).OrderBy(x => x.Id)
            .Select(x => new { x.PublicId, Version = Convert.ToBase64String(x.RowVersion), x.IsDeleted, x.CreationPending }).ToArrayAsync(ct);
        var memberships = await _data.Query<SysUserGroup>().AsNoTracking().Where(x => x.SysGroupId == groupId).OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.SysUserId, x.Source, Version = Convert.ToBase64String(x.RowVersion) }).ToArrayAsync(ct);
        var memberIds = memberships.Select(x => x.SysUserId).ToArray();
        var users = await _data.QueryAll<SysUser>().AsNoTracking().Where(x => memberIds.Contains(x.Id) || selectedUsers.Contains(x.PublicId)).OrderBy(x => x.Id)
            .ToArrayAsync(ct);
        var projectedUsers = users.Select(x => new { x.PublicId,
            Version = projected ? UserReferenceVersion.Capture(x) : Convert.ToBase64String(x.RowVersion), x.IsDeleted, x.CreationPending }).ToArray();
        return JsonSerializer.Serialize(new { Assignments = assignments, Roles = roles, Memberships = memberships, Users = projectedUsers }, SecurityJson);
    }

    private static IReadOnlyList<string> GroupOperations(PutSysGroupRequest before, PutSysGroupRequest after, UpdateIntent intent)
    {
        var operations = ModelChangeOperations.ForChanges(intent.ChangedProperties.Any(x => x is not ("isActive" or "sysRoleIds" or "sysRoleCollectionVersion" or "sysUserIds" or "sysUserCollectionVersion")),
            false, intent.ChangedProperties.Contains("isActive"), after.IsActive ? "Active" : "Inactive").ToList();
        if (!after.SysRoleIds!.ToHashSet().SetEquals(before.SysRoleIds!))
            operations.Add(ExecutionOperationTypes.UpdateSystemRoles);
        if (!after.SysUserIds.ToHashSet().SetEquals(before.SysUserIds))
            operations.Add(ExecutionOperationTypes.UpdateSystemAssignments);
        return operations;
    }

    private static PutSysGroupRequest CopyGroupModel(PutSysGroupRequest value, byte[] version, IReadOnlyCollection<Guid> roles,
        byte[] collectionVersion, IReadOnlyCollection<Guid>? users = null, byte[]? userVersion = null, string? operationReason = null)
        => new() { Code = value.Code, Name = value.Name, Description = value.Description, GroupSource = value.GroupSource,
            ExternalAccountName = value.ExternalAccountName, IsActive = value.IsActive, RowVersion = version.ToArray(),
            SysRoleIds = roles.Order().ToArray(), SysRoleCollectionVersion = collectionVersion.ToArray(),
            SysUserIds = (users ?? value.SysUserIds).Order().ToArray(), SysUserCollectionVersion = (userVersion ?? value.SysUserCollectionVersion).ToArray(),
            OperationReason = operationReason ?? value.OperationReason };
}
