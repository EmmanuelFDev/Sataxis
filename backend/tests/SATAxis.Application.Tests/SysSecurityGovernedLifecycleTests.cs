using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Auth;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Application.Tests;

public sealed class SysSecurityGovernedLifecycleTests
{
    [Fact]
    public void PrincipalSecurityEntitiesHaveConfigurableGovernedDeletionAndRelationsDoNot()
    {
        foreach (var entityType in new[]
                 {
                     ModelActionExecutionPolicies.SysUserEntityType,
                     ModelActionExecutionPolicies.SysGroupEntityType,
                     ModelActionExecutionPolicies.SysRoleEntityType
                 })
        {
            var policy = ModelActionExecutionPolicies.Find(entityType, ExecutionOperationTypes.Delete);
            Assert.NotNull(policy);
            Assert.Equal(ActionExecutionModes.Governed, policy!.Mode);
            Assert.Equal(0, policy.RequiredApprovalCount);
            Assert.Equal(ActionExecutionModes.All, policy.AllowedModes);
        }

        Assert.Null(ModelActionExecutionPolicies.Find(nameof(SysUserRole), ExecutionOperationTypes.Delete));
        Assert.Null(ModelActionExecutionPolicies.Find(nameof(SysUserGroup), ExecutionOperationTypes.Delete));
        Assert.Null(ModelActionExecutionPolicies.Find(nameof(SysGroupRole), ExecutionOperationTypes.Delete));
    }

    [Fact]
    public async Task GovernedDeletesKeepSecurityEffectiveAndLockedUntilWorkerApplicationAndPreserveRelations()
    {
        var administratorPublicId = Guid.NewGuid();
        var currentUser = new TestCurrentSysUserService(administratorPublicId);
        await using var db = CreateDatabase(currentUser);

        var administrator = new SysUser { RowVersion = new byte[8], PublicId = administratorPublicId, Username = "admin", DisplayName = "Administrador", IsActive = true };
        var target = new SysUser { Username = "target", Email = "target@example.invalid", DisplayName = "Usuario a eliminar", IsActive = true, RowVersion = new byte[8] };
        var other = new SysUser { RowVersion = new byte[8], Username = "other", Email = "other@example.invalid", DisplayName = "Otro usuario", IsActive = true };
        var group = new SysGroup { Code = "CUSTOM_GROUP", Name = "Grupo personalizado", IsActive = true, RowVersion = new byte[8] };
        var superAdministrator = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Superadministrador", IsActive = true, IsSystemRole = true };
        var customRole = new SysRole { Code = "CUSTOM_ROLE", Name = "Rol personalizado", IsActive = true, SysMenuPermissionsJson = "{}", RowVersion = new byte[8] };
        db.AddRange(administrator, target, other, group, superAdministrator, customRole);
        db.AddInitialRoleGrants(superAdministrator);
        await db.SaveChangesAsync();
        db.AddRange(
            new SysUserRole { SysUserId = administrator.Id, SysRoleId = superAdministrator.Id, IsSystemAssignment = true },
            new SysUserRole { SysUserId = target.Id, SysRoleId = customRole.Id },
            new SysUserRole { SysUserId = other.Id, SysRoleId = customRole.Id },
            new SysUserGroup { SysUserId = target.Id, SysGroupId = group.Id, Source = SysGroupSources.Internal },
            new SysUserGroup { SysUserId = other.Id, SysGroupId = group.Id, Source = SysGroupSources.Internal },
            new SysGroupRole { SysGroupId = group.Id, SysRoleId = customRole.Id });
        await db.SaveChangesAsync();

        var tasks = new AccessChangeTaskApplicationService(db, currentUser);
        var audit = new NoOpAuditWriter();
        var userService = new SysUserSecurityAssignmentService(new EfApplicationDataSession(db), audit, new Pbkdf2PasswordHasher(), currentUser, tasks);
        var catalogService = new SysSecurityCatalogService(new EfApplicationDataSession(db), audit, tasks);

        Assert.Equal(UseCaseHttpStatus.Created, (await userService.DeleteSysUserAsync(target.PublicId, operationReason: "Baja de usuario de prueba")).Status);
        Assert.Equal(UseCaseHttpStatus.Created, (await catalogService.DeleteGroupAsync(group.PublicId, operationReason: "Baja de grupo de prueba")).Status);
        Assert.Equal(UseCaseHttpStatus.Created, (await catalogService.DeleteRoleAsync(customRole.PublicId, operationReason: "Baja de rol de prueba")).Status);
        Assert.Equal(UseCaseHttpStatus.Conflict, (await catalogService.DeleteRoleAsync(customRole.PublicId)).Status);

        var pendingUser = await userService.GetSysUserAsync(target.PublicId);
        var pendingGroup = await catalogService.GetGroupAsync(group.PublicId);
        var pendingRoles = await catalogService.SearchRolesAsync(new SecurityCatalogSearchRequest(1, 20, null, null, null, null));
        var pendingRole = Assert.Single(pendingRoles.Value!.Items, x => x.Id == customRole.PublicId);
        Assert.True(pendingUser!.DeletionPending);
        Assert.NotNull(pendingUser.DeletionTaskId);
        var pendingUserOperation = Assert.Single(pendingUser.GovernedOperations);
        Assert.Equal(pendingUser.DeletionTaskId, pendingUserOperation.TaskId);
        Assert.Equal(ExecutionOperationTypes.Delete, pendingUserOperation.OperationType);
        Assert.True(pendingUserOperation.IsPending);
        Assert.True(pendingGroup!.DeletionPending);
        Assert.NotNull(pendingGroup.DeletionTaskId);
        var pendingGroupOperation = Assert.Single(pendingGroup.GovernedOperations);
        Assert.Equal(pendingGroup.DeletionTaskId, pendingGroupOperation.TaskId);
        Assert.Equal(ExecutionOperationTypes.Delete, pendingGroupOperation.OperationType);
        Assert.True(pendingGroupOperation.IsPending);
        Assert.True(pendingRole.DeletionPending);
        Assert.NotNull(pendingRole.DeletionTaskId);
        var pendingRoleOperation = Assert.Single(pendingRole.GovernedOperations);
        Assert.Equal(pendingRole.DeletionTaskId, pendingRoleOperation.TaskId);
        Assert.Equal(ExecutionOperationTypes.Delete, pendingRoleOperation.OperationType);
        Assert.True(pendingRoleOperation.IsPending);
        Assert.Equal(2, pendingRole.DirectUserCount);
        Assert.Equal(1, pendingRole.GroupCount);

        Assert.Equal(OperationStatus.Conflict, (await userService.UpdateSysUserAsync(
            target.PublicId,
            new PutSysUserRequest { RowVersion = target.RowVersion, Username = target.Username, Email = target.Email,
                DisplayName = "Cambio rechazado", IsActive = target.IsActive, PersonId = null, SysGroupIds = pendingUser.SysGroupIds, SysRoleIds = pendingUser.SysRoleIds, SysGroupCollectionVersion = pendingUser.SysGroupCollectionVersion, SysRoleCollectionVersion = pendingUser.SysRoleCollectionVersion })).Status);
        Assert.Equal(OperationStatus.Conflict, (await catalogService.UpdateGroupAsync(
            group.PublicId,
            PutSysGroupRequest.From(pendingGroup))).Status);
        Assert.Equal(OperationStatus.Conflict, (await catalogService.UpdateRoleAsync(
            customRole.PublicId,
            PutSysRoleRequest.From((await catalogService.GetRoleAsync(customRole.PublicId))!))).Status);
        Assert.Equal(OperationStatus.ValidationError, (await userService.SyncSysGroupsAsync(other.PublicId, Array.Empty<Guid>(), (await userService.GetSysGroupsAsync(other.PublicId)).Value!.CollectionVersion)).Status);
        Assert.Equal(OperationStatus.ValidationError, (await userService.SyncSysRolesAsync(other.PublicId, Array.Empty<Guid>(), (await userService.GetSysRolesAsync(other.PublicId)).Value!.CollectionVersion)).Status);
        Assert.Equal(OperationStatus.Conflict, (await catalogService.SyncGroupRolesAsync(group.PublicId, Array.Empty<Guid>(), (await catalogService.GetGroupRolesAsync(group.PublicId)).Value!.CollectionVersion)).Status);

        var userTask = await db.ExecutionQueueItems.IgnoreQueryFilters().SingleAsync(x => x.EntityType == ModelActionExecutionPolicies.SysUserEntityType);
        var groupTask = await db.ExecutionQueueItems.IgnoreQueryFilters().SingleAsync(x => x.EntityType == ModelActionExecutionPolicies.SysGroupEntityType);
        var roleTask = await db.ExecutionQueueItems.IgnoreQueryFilters().SingleAsync(x => x.EntityType == ModelActionExecutionPolicies.SysRoleEntityType);
        Assert.Contains("Baja de usuario de prueba", userTask.PayloadJson);
        Assert.Contains("Baja de grupo de prueba", groupTask.PayloadJson);
        Assert.Contains("Baja de rol de prueba", roleTask.PayloadJson);
        userTask.Status = ExecutionQueueStatuses.Running;
        groupTask.Status = ExecutionQueueStatuses.Running;
        roleTask.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await userService.ApplyDeleteSysUserByInternalIdAsync(target.Id, userTask.Id)).Status);
        Assert.Equal(UseCaseHttpStatus.Ok, (await catalogService.ApplyDeleteGroupByInternalIdAsync(group.Id, groupTask.Id)).Status);
        Assert.Equal(UseCaseHttpStatus.Ok, (await catalogService.ApplyDeleteRoleByInternalIdAsync(customRole.Id, roleTask.Id)).Status);
        Assert.Contains(audit.Reused, entry => entry.EntityType == nameof(SysUser) && entry.Reason == "Baja de usuario de prueba"
            && entry.Context.OriginTaskId == userTask.PublicId);
        Assert.Contains(audit.Reused, entry => entry.EntityType == nameof(SysGroup) && entry.Reason == "Baja de grupo de prueba"
            && entry.Context.OriginTaskId == groupTask.PublicId);
        Assert.Contains(audit.Reused, entry => entry.EntityType == nameof(SysRole) && entry.Reason == "Baja de rol de prueba"
            && entry.Context.OriginTaskId == roleTask.PublicId);
        db.ChangeTracker.Clear();

        var deletedUser = await db.SysUsers.IgnoreQueryFilters().SingleAsync(x => x.Id == target.Id);
        var deletedGroup = await db.SysGroups.IgnoreQueryFilters().SingleAsync(x => x.Id == group.Id);
        var deletedRole = await db.SysRoles.IgnoreQueryFilters().SingleAsync(x => x.Id == customRole.Id);
        Assert.True(deletedUser.IsDeleted);
        Assert.True(deletedUser.IsActive);
        Assert.True(deletedGroup.IsDeleted);
        Assert.True(deletedGroup.IsActive);
        Assert.True(deletedRole.IsDeleted);
        Assert.True(deletedRole.IsActive);
        Assert.Equal(2, await db.SysUserGroups.CountAsync(x => x.SysGroupId == group.Id));
        Assert.Equal(2, await db.SysUserRoles.CountAsync(x => x.SysRoleId == customRole.Id));
        Assert.Single(await db.SysGroupRoles.Where(x => x.SysGroupId == group.Id && x.SysRoleId == customRole.Id).ToListAsync());
    }

    private static SataxisDbContext CreateDatabase(ICurrentSysUserService currentUser)
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase($"sys-security-lifecycle-{Guid.NewGuid():N}")
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new SataxisDbContext(options, currentUser);
    }

    private sealed class TestCurrentSysUserService(Guid sysUserPublicId) : ICurrentSysUserService
    {
        public Guid? SysUserPublicId => sysUserPublicId;
        public string Username => "prueba-ciclo-vida-seguridad";
        public IReadOnlyList<string> Roles => new[] { SysRoleCodes.SuperAdministrator };
        public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba automatizada";
        public string CorrelationId => "sys-security-lifecycle-test";
        public string RequestPath => "/tests/sys-security-lifecycle";
        public string HttpMethod => "DELETE";
    }

    private sealed class NoOpAuditWriter : IAuditWriter
    {
        public List<(string EntityType, string Reason, OperationReasonContext Context)> Reused { get; } = [];

        public Task WriteOperationReasonAsync(string action, string targetEntityType, Guid? targetEntityPublicId,
            object? oldValues, object? newValues, string justification, OperationReasonContext context,
            CancellationToken cancellationToken = default, string? module = null, string? category = null,
            string? severity = null, string? eventType = null, string? message = null,
            string result = "Success", string? source = null)
        {
            Reused.Add((targetEntityType, justification, context));
            return Task.CompletedTask;
        }

        public Task WriteAsync(
            string action,
            string targetEntityType,
            Guid? targetEntityPublicId,
            object? oldValues = null,
            object? newValues = null,
            string result = "Success",
            string justification = "",
            CancellationToken cancellationToken = default,
            string? module = null,
            string? category = null,
            string? severity = null,
            string? eventType = null,
            string? message = null,
            string? errorCode = null,
            string? source = null,
            Guid? sysUserPublicIdOverride = null,
            string? usernameOverride = null
        )
        {
            return Task.CompletedTask;
        }
    }
}
