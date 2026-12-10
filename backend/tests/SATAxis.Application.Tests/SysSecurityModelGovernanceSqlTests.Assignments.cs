using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Application.Tests;

public sealed partial class SysSecurityModelGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task LoginDuringRoleApprovalDoesNotInvalidateTheApprovedMembership()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver, group, _, role) = await SeedAsync(db);
        await AssignmentPoliciesAsync(db, approver, immediate: false);
        var service = Service(db, requester);
        var current = (await service.GetRoleAsync(role.PublicId))!;
        var response = await service.UpdateRoleAsync(role.PublicId,
            RoleAssignments(current, [requester.PublicId], [group.PublicId], "Rol con sesión concurrente"));
        Assert.True(response.Status == OperationStatus.Success, response.Error);
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == response.Value!.GovernedTask!.Id);
        await using (var login = fixture.CreateContext())
        {
            var user = await login.SysUsers.SingleAsync(x => x.Id == requester.Id);
            user.LastLoginAt = DateTimeOffset.UtcNow;
            await login.SaveChangesAsync();
            Assert.NotEqual(requester.RowVersion, user.RowVersion);
        }
        await ApproveAllAsync(db, approver, task);
        await ApplyAsync(db, service, task);
        await using var verify = fixture.CreateContext();
        var saved = (await Service(verify, requester).GetRoleAsync(role.PublicId))!;
        Assert.Equal([requester.PublicId], saved.SysUserIds);
        Assert.Equal([group.PublicId], saved.SysGroupIds);
        Assert.NotNull((await verify.SysUsers.SingleAsync(x => x.Id == requester.Id)).LastLoginAt);
    }

    [Theory]
    [InlineData("SysGroup", "UpdateSystemAssignments", "SysUser", "UpdateSystemAssignments")]
    [InlineData("SysRole", "UpdateSystemAssignments", "SysUser", "UpdateSystemAssignments")]
    [InlineData("SysRole", "UpdateSystemGroups", "SysGroup", "UpdateSystemRoles")]
    public void ReverseAssignmentsUseTheOriginalBusinessPolicy(string entity, string operation, string policyEntity, string policyOperation)
    {
        var scope = ModelBusinessActionScopes.Resolve(new(entity, operation));
        Assert.Equal(policyEntity, scope.EntityType);
        Assert.Equal(policyOperation, scope.OperationType);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task RemovingAUserFromARoleFreezesTheUsersPrimaryUnitApprover()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver, _, _, role) = await SeedAsync(db);
        var person = new Person { EmployeeNumber = "188-ASIGNADO", FirstName = "Usuario", LastName = "Asignado" };
        var owner = new Person { EmployeeNumber = "188-RESPONSABLE", FirstName = "Ana", LastName = "Responsable" };
        var unitType = new OrganizationUnitType { Code = "GERENCIA", Name = "Gerencia" };
        var position = new Position { Code = "OPERADOR", Name = "Operador" };
        db.AddRange(person, owner, unitType, position);
        await db.SaveChangesAsync();
        var unit = new OrganizationUnit { Code = "PAGOS", Name = "Pagos", OrganizationUnitTypeId = unitType.Id, ResponsiblePersonId = owner.Id };
        var affectedUser = new SysUser { PersonId = person.Id, Username = "operador-pagos", Email = "operador@example.invalid", IsActive = true };
        approver.PersonId = owner.Id;
        db.AddRange(unit, affectedUser);
        await db.SaveChangesAsync();
        var pair = new OrganizationUnitPosition { OrganizationUnitId = unit.Id, PositionId = position.Id };
        db.AddRange(pair, new SysUserRole { SysUserId = affectedUser.Id, SysRoleId = role.Id });
        await db.SaveChangesAsync();
        db.Add(new PersonOrganizationalAssignment { PersonId = person.Id, OrganizationUnitPositionId = pair.Id,
            IsPrimary = true, ValidFrom = DateTimeOffset.UtcNow.AddDays(-1) });
        const string operation = ExecutionOperationTypes.UpdateSystemAssignments;
        db.Add(new ActionGovernancePolicy { Code = "UNIDAD_ASIGNACIONES", Name = "Responsable de la Unidad",
            EntityType = nameof(SysUser), OperationType = operation,
            ExecutionMode = ActionExecutionModes.Governed, Status = GovernancePolicyStatuses.Active, RequiredApprovalCount = 1,
            Flows = [new(Guid.NewGuid(), "Asignaciones del Sistema", [operation], [new() { SourceId = "Unit.Primary" }])] });
        await db.SaveChangesAsync();
        var service = Service(db, requester);
        var current = (await service.GetRoleAsync(role.PublicId))!;
        Assert.Equal(affectedUser.PublicId, Assert.Single(current.SysUserIds));
        var response = await service.UpdateRoleAsync(role.PublicId, RoleAssignments(current, [], current.SysGroupIds));
        Assert.True(response.Status == OperationStatus.Success, response.Error);
        var workflow = await db.ApprovalWorkflows.AsNoTracking().SingleAsync(x => x.SourceId == response.Value!.GovernedTask!.Id);
        Assert.Equal("SysUser/UpdateSystemAssignments", workflow.OperationType);
        Assert.Null(workflow.Resolution!.BlockReason);
        Assert.Equal(approver.PublicId, Assert.Single(workflow.Resolution.Obligations).UserId);
        Assert.True(await db.SysUserRoles.AnyAsync(x => x.SysRoleId == role.Id && x.SysUserId == affectedUser.Id));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task DirectModelChangeCreationsSaveUsersRolesAndGroupsAsOneDefinition()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver, group, first, _) = await SeedAsync(db);
        await AssignmentPoliciesAsync(db, approver, immediate: true);
        var service = Service(db, requester);
        var created = await Service(db, requester, local: true).CreateGroupAsync(new("NUEVO_GRUPO", "Grupo nuevo", "", SysGroupSources.Internal, "", true)
            { SysUserIds = [requester.PublicId], SysRoleIds = [first.PublicId], OperationReason = TestOperationReason });
        Assert.True(created.Status == OperationStatus.Success, created.Error);
        Assert.Equal("Applied", created.Value!.GovernedTask!.ApplicationStatus);
        Assert.Equal([requester.PublicId], created.Value.SysUserIds);
        Assert.Equal([first.PublicId], created.Value.SysRoleIds);
        Assert.Equal(requester.Username, Assert.Single(created.Value.AssignedUsers).Username);
        var role = await Service(db, requester, local: true).CreateRoleAsync(new("NUEVO_ROL", "Rol nuevo", "", "{}", true)
            { SysUserIds = [approver.PublicId], SysGroupIds = [group.PublicId, created.Value.Id], OperationReason = TestOperationReason });
        Assert.True(role.Status == OperationStatus.Success, role.Error);
        Assert.Equal("Applied", role.Value!.GovernedTask!.ApplicationStatus);
        Assert.Equal([approver.PublicId], role.Value.SysUserIds);
        Assert.Equal(2, role.Value.SysGroupIds.Count);
        Assert.Single(role.Value.AssignedUsers); Assert.Equal(2, role.Value.AssignedGroups.Count);
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
        Assert.Contains((await service.GetGroupAsync(group.PublicId))!.SysRoleIds, x => x == role.Value.Id);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task RoleUsersGroupsAndAttributesWaitForAllPoliciesAndApplyTogether()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver, group, _, role) = await SeedAsync(db);
        await AssignmentPoliciesAsync(db, approver, immediate: false);
        var service = Service(db, requester);
        var current = (await service.GetRoleAsync(role.PublicId))!;
        var response = await service.UpdateRoleAsync(role.PublicId, RoleAssignments(current, [requester.PublicId], [group.PublicId], "Rol con asignaciones"));
        Assert.True(response.Status == OperationStatus.Success, response.Error);
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == response.Value!.GovernedTask!.Id);
        Assert.Equal(3, await db.ApprovalWorkflows.CountAsync(x => x.SourceId == task.PublicId));
        Assert.Empty(response.Value!.SysUserIds); Assert.Empty(response.Value.SysGroupIds);
        Assert.Equal(current.Name, response.Value.Name);
        await ApproveAllAsync(db, approver, task);
        await ApplyAsync(db, service, task);
        var saved = (await service.GetRoleAsync(role.PublicId))!;
        Assert.Equal("Rol con asignaciones", saved.Name);
        Assert.Equal([requester.PublicId], saved.SysUserIds); Assert.Equal([group.PublicId], saved.SysGroupIds);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task GovernedCreationKeepsAllReverseAssignmentsInertUntilApplication()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver, group, first, _) = await SeedAsync(db);
        var service = Service(db, requester);
        var created = await service.CreateGroupAsync(new("GRUPO_RESERVADO", "Grupo reservado", "", SysGroupSources.Internal, "", true)
            { SysUserIds = [requester.PublicId], SysRoleIds = [first.PublicId], OperationReason = TestOperationReason });
        Assert.True(created.Status == OperationStatus.Success, created.Error);
        Assert.True(created.Value!.CreationPending); Assert.Empty(created.Value.SysUserIds); Assert.Empty(created.Value.SysRoleIds);
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == created.Value.GovernedTask!.Id);
        await ApproveAllAsync(db, approver, task); await ApplyAsync(db, service, task);
        task.Status = ExecutionQueueStatuses.Completed; await db.SaveChangesAsync();
        Assert.Equal([requester.PublicId], (await service.GetGroupAsync(created.Value.Id))!.SysUserIds);
        var role = await service.CreateRoleAsync(new("ROL_RESERVADO", "Rol reservado", "", "{}", true)
            { SysUserIds = [requester.PublicId], SysGroupIds = [group.PublicId], OperationReason = TestOperationReason });
        Assert.True(role.Status == OperationStatus.Success, role.Error);
        Assert.True(role.Value!.CreationPending); Assert.Empty(role.Value.SysUserIds); Assert.Empty(role.Value.SysGroupIds);
        task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == role.Value.GovernedTask!.Id);
        await ApproveAllAsync(db, approver, task); await ApplyAsync(db, service, task);
        var saved = (await service.GetRoleAsync(role.Value.Id))!;
        Assert.Equal([requester.PublicId], saved.SysUserIds); Assert.Equal([group.PublicId], saved.SysGroupIds);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ReverseAssignmentVersionsRejectChangesFromAnotherEditorWithoutPartialWrites()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver, group, _, role) = await SeedAsync(db);
        await AssignmentPoliciesAsync(db, approver, immediate: true);
        var service = Service(db, requester);
        var groupSnapshot = (await service.GetGroupAsync(group.PublicId))!;
        var roleSnapshot = (await service.GetRoleAsync(role.PublicId))!;
        db.AddRange(new SysUserGroup { SysGroupId = group.Id, SysUserId = requester.Id },
            new SysUserRole { SysRoleId = role.Id, SysUserId = requester.Id });
        await db.SaveChangesAsync();
        var groupRequest = GroupAssignments(groupSnapshot, [], "Nombre no aplicado");
        Assert.Equal(OperationStatus.Conflict, (await service.UpdateGroupAsync(group.PublicId, groupRequest)).Status);
        Assert.Equal(OperationStatus.Conflict, (await service.UpdateRoleAsync(role.PublicId, RoleAssignments(roleSnapshot, [], [], "Nombre no aplicado"))).Status);
        Assert.Equal(groupSnapshot.Name, (await service.GetGroupAsync(group.PublicId))!.Name);
        Assert.Equal(roleSnapshot.Name, (await service.GetRoleAsync(role.PublicId))!.Name);
        Assert.True(await db.SysUserGroups.AnyAsync(x => x.SysGroupId == group.Id && x.SysUserId == requester.Id));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ReverseAssignmentsProtectTheLastAdministratorMandatoryLinksAndAdMemberships()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver, group, _, _) = await SeedAsync(db);
        await AssignmentPoliciesAsync(db, approver, immediate: true);
        var service = Service(db, requester);
        var admin = await db.SysRoles.SingleAsync(x => x.Code == SysRoleCodes.SuperAdministrator);
        var approverRole = await db.SysUserRoles.SingleAsync(x => x.SysUserId == approver.Id);
        db.SysUserRoles.Remove(approverRole);
        db.SysUserGroups.Add(new SysUserGroup { SysUserId = requester.Id, SysGroupId = group.Id });
        await db.SaveChangesAsync();
        // La misma definición puede trasladar el único administrador de directo a Grupo.
        var current = (await service.GetRoleAsync(admin.PublicId))!;
        var transfer = await Service(db, requester, local: true).UpdateRoleAsync(admin.PublicId, RoleAssignments(current, [], [group.PublicId]));
        Assert.True(transfer.Status == OperationStatus.Success, transfer.Error);
        Assert.Equal("Applied", transfer.Value!.GovernedTask!.ApplicationStatus);
        current = (await service.GetRoleAsync(admin.PublicId))!;
        Assert.Equal(OperationStatus.ValidationError, (await service.UpdateRoleAsync(admin.PublicId, RoleAssignments(current, [], []))).Status);
        var mandatory = await db.SysGroupRoles.SingleAsync(x => x.SysGroupId == group.Id && x.SysRoleId == admin.Id);
        mandatory.IsSystemAssignment = true; await db.SaveChangesAsync();
        current = (await service.GetRoleAsync(admin.PublicId))!;
        Assert.Equal(OperationStatus.ValidationError, (await service.UpdateRoleAsync(admin.PublicId, RoleAssignments(current, [approver.PublicId], []))).Status);
        group.GroupSource = SysGroupSources.ActiveDirectory; group.ExternalAccountName = "GRUPO_AD";
        var membership = await db.SysUserGroups.SingleAsync(x => x.SysGroupId == group.Id);
        membership.Source = SysGroupSources.ActiveDirectory; await db.SaveChangesAsync();
        var snapshot = (await service.GetGroupAsync(group.PublicId))!;
        Assert.False(Assert.Single(snapshot.AssignedUsers).CanManage);
        Assert.Equal(OperationStatus.ValidationError, (await service.UpdateGroupAsync(group.PublicId, GroupAssignments(snapshot, []))).Status);
        var unchanged = await service.UpdateGroupAsync(group.PublicId, GroupAssignments(snapshot, snapshot.SysUserIds));
        Assert.True(unchanged.Status == OperationStatus.Success, unchanged.Error);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task GroupUsersAndRolesRequireBothAssignmentPoliciesAndPreserveHistory()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver, group, first, second) = await SeedAsync(db);
        await AssignmentPoliciesAsync(db, approver, immediate: false);
        var holder = new Person { FirstName = "Juan", LastName = "Vera", EmployeeNumber = "USUARIO" };
        var responsible = new Person { FirstName = "Ana", LastName = "Paz", EmployeeNumber = "UNIDAD" };
        var position = new Position { Code = "POS", Name = "Posición" };
        var unitType = new OrganizationUnitType { Code = "UNI", Name = "Tipo de Unidad" };
        db.AddRange(holder, responsible, position, unitType);
        await db.SaveChangesAsync();
        requester.PersonId = holder.Id;
        approver.PersonId = responsible.Id;
        var unit = new OrganizationUnit { Code = "UNI", Name = "Unidad", OrganizationUnitTypeId = unitType.Id,
            ResponsiblePersonId = responsible.Id };
        db.Add(unit);
        await db.SaveChangesAsync();
        var pair = new OrganizationUnitPosition { OrganizationUnitId = unit.Id, PositionId = position.Id };
        db.Add(pair);
        await db.SaveChangesAsync();
        db.Add(new PersonOrganizationalAssignment { PersonId = holder.Id, OrganizationUnitPositionId = pair.Id,
            IsPrimary = true, ValidFrom = DateTimeOffset.UtcNow.AddDays(-1) });
        var policy = await db.ActionGovernancePolicies.SingleAsync(x => x.EntityType == nameof(SysUser));
        policy.Flows = [new(Guid.NewGuid(), "Unidad de las membresías", [ExecutionOperationTypes.UpdateSystemAssignments],
            [new() { SourceId = "Unit.Primary" }])];
        await db.SaveChangesAsync();
        var service = Service(db, requester);
        var current = (await service.GetGroupAsync(group.PublicId))!;
        var result = await service.UpdateGroupAsync(group.PublicId, new() { Code = current.Code, Name = current.Name,
            Description = current.Description, GroupSource = current.GroupSource, ExternalAccountName = current.ExternalAccountName,
            IsActive = current.IsActive, OperationReason = TestOperationReason, RowVersion = current.RowVersion, SysRoleIds = [second.PublicId], SysUserIds = [requester.PublicId],
            SysRoleCollectionVersion = current.SysRoleCollectionVersion, SysUserCollectionVersion = current.SysUserCollectionVersion });
        Assert.True(result.Status == OperationStatus.Success, result.Error);
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == result.Value!.GovernedTask!.Id);
        Assert.Equal(2, await db.ApprovalWorkflows.CountAsync(x => x.SourceId == task.PublicId));
        var contextual = await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == task.PublicId
            && x.OperationType == "SysUser/UpdateSystemAssignments");
        var obligation = Assert.Single(contextual.Resolution!.Obligations);
        Assert.Equal(approver.PublicId, obligation.UserId);
        Assert.Equal($"Unit.Responsible:{unit.Id}", Assert.Single(obligation.Responsibilities));
        Assert.Empty(result.Value!.SysUserIds); Assert.Equal([first.PublicId], result.Value.SysRoleIds);
        var decisions = new SATAxis.Infrastructure.Operations.AccessChangeTaskApplicationService(db, new Actor(approver));
        Assert.Equal(UseCaseHttpStatus.Ok, (await decisions.ApproveAsync(task.PublicId, new("Aprobar membresía", contextual.PublicId,
            obligation.Level, obligation.Id, contextual.ReportCycleId, Convert.ToBase64String(contextual.RowVersion)))).Status);
        var fixedFlow = await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == task.PublicId && x.Id != contextual.Id);
        Assert.Equal(UseCaseHttpStatus.Ok, (await decisions.ApproveAsync(task.PublicId, new("Aprobar Roles", fixedFlow.PublicId))).Status);
        await ApplyAsync(db, service, task);
        task.Status = ExecutionQueueStatuses.Completed; await db.SaveChangesAsync();
        Assert.Equal([requester.PublicId], (await service.GetGroupAsync(group.PublicId))!.SysUserIds);

        await AssignmentPoliciesImmediateAsync(db);
        var deletedUser = new SysUser { Username = "retirado", DisplayName = "Usuario retirado", Email = "retirado@example.invalid", IsActive = true };
        var deletedGroup = new SysGroup { Code = "RETIRADO", Name = "Grupo retirado", IsActive = true };
        db.AddRange(deletedUser, deletedGroup); await db.SaveChangesAsync();
        db.AddRange(new SysUserGroup { SysUserId = deletedUser.Id, SysGroupId = group.Id },
            new SysUserRole { SysUserId = deletedUser.Id, SysRoleId = second.Id },
            new SysGroupRole { SysGroupId = deletedGroup.Id, SysRoleId = second.Id });
        await db.SaveChangesAsync();
        deletedUser.IsDeleted = true; deletedGroup.IsDeleted = true; await db.SaveChangesAsync();
        current = (await service.GetGroupAsync(group.PublicId))!;
        Assert.True((await Service(db, requester, local: true).UpdateGroupAsync(group.PublicId, GroupAssignments(current, current.SysUserIds, "Grupo revisado"))).Status == OperationStatus.Success);
        var role = (await service.GetRoleAsync(second.PublicId))!;
        var roleResult = await Service(db, requester, local: true).UpdateRoleAsync(second.PublicId, RoleAssignments(role, role.SysUserIds, role.SysGroupIds, "Rol revisado"));
        Assert.True(roleResult.Status == OperationStatus.Success, roleResult.Error);
        Assert.True(await db.SysUserGroups.IgnoreQueryFilters().AnyAsync(x => x.SysUserId == deletedUser.Id && x.SysGroupId == group.Id));
        Assert.True(await db.SysUserRoles.IgnoreQueryFilters().AnyAsync(x => x.SysUserId == deletedUser.Id && x.SysRoleId == second.Id));
        Assert.True(await db.SysGroupRoles.IgnoreQueryFilters().AnyAsync(x => x.SysGroupId == deletedGroup.Id && x.SysRoleId == second.Id));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task InvalidReverseSelectionsAreRejectedBeforeWritingAttributesOrRelations()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver, group, _, selectedRole) = await SeedAsync(db);
        await AssignmentPoliciesAsync(db, approver, immediate: true);
        var service = Service(db, requester);
        var current = (await service.GetGroupAsync(group.PublicId))!;
        foreach (var users in new Guid[][] { [requester.PublicId, requester.PublicId], [Guid.Empty], [Guid.NewGuid()] })
            Assert.Equal(OperationStatus.ValidationError, (await service.UpdateGroupAsync(group.PublicId, GroupAssignments(current, users, "Nombre inválido"))).Status);
        var role = (await service.GetRoleAsync(selectedRole.PublicId))!;
        Assert.Equal(OperationStatus.ValidationError, (await service.UpdateRoleAsync(role.Id, RoleAssignments(role, [Guid.NewGuid()], [], "Nombre inválido"))).Status);
        Assert.Equal(OperationStatus.ValidationError, (await service.UpdateRoleAsync(role.Id, RoleAssignments(role, [], [group.PublicId, group.PublicId], "Nombre inválido"))).Status);
        Assert.Equal(OperationStatus.ValidationError, (await service.UpdateRoleAsync(role.Id, RoleAssignments(role, [], [Guid.NewGuid()], "Nombre inválido"))).Status);
        Assert.Equal(current.Name, (await service.GetGroupAsync(group.PublicId))!.Name);
        Assert.Equal(role.Name, (await service.GetRoleAsync(role.Id))!.Name);
        Assert.Empty(await db.SysUserGroups.ToArrayAsync());
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
        var mandatory = new SysUserRole { SysUserId = requester.Id, SysRoleId = selectedRole.Id, IsSystemAssignment = true };
        db.Add(mandatory); await db.SaveChangesAsync();
        role = (await service.GetRoleAsync(selectedRole.PublicId))!;
        Assert.Equal(OperationStatus.ValidationError, (await service.UpdateRoleAsync(role.Id, RoleAssignments(role, [], []))).Status);
        Assert.True(await db.SysUserRoles.AnyAsync(x => x.Id == mandatory.Id));
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(true), InlineData(false)]
    public async Task ChangedSelectedUserRejectsAnApprovedReverseDefinitionWithoutPartialWrites(bool groupEditor)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver, group, _, selectedRole) = await SeedAsync(db);
        await AssignmentPoliciesAsync(db, approver, immediate: false);
        var service = Service(db, requester);
        var groupSnapshot = (await service.GetGroupAsync(group.PublicId))!;
        var roleSnapshot = (await service.GetRoleAsync(selectedRole.PublicId))!;
        Guid taskId;
        if (groupEditor)
        {
            var result = await service.UpdateGroupAsync(group.PublicId, GroupAssignments(groupSnapshot, [requester.PublicId], "Grupo propuesto"));
            Assert.True(result.Status == OperationStatus.Success, result.Error); taskId = result.Value!.GovernedTask!.Id;
        }
        else
        {
            var result = await service.UpdateRoleAsync(selectedRole.PublicId, RoleAssignments(roleSnapshot, [requester.PublicId], [], "Rol propuesto"));
            Assert.True(result.Status == OperationStatus.Success, result.Error); taskId = result.Value!.GovernedTask!.Id;
        }
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == taskId);
        await ApproveAllAsync(db, approver, task);
        requester.DisplayName = "Usuario modificado después de aprobar"; await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => ApplyAsync(db, service, task));
        await using var verify = fixture.CreateContext();
        Assert.Equal(groupSnapshot.Name, (await verify.SysGroups.SingleAsync(x => x.Id == group.Id)).Name);
        Assert.Equal(roleSnapshot.Name, (await verify.SysRoles.SingleAsync(x => x.Id == selectedRole.Id)).Name);
        Assert.Empty(await verify.SysUserGroups.ToArrayAsync());
        Assert.False(await verify.SysUserRoles.AnyAsync(x => x.SysRoleId == selectedRole.Id));
    }

    private static PutSysRoleRequest RoleAssignments(SysRoleResponse current, IReadOnlyCollection<Guid> users,
        IReadOnlyCollection<Guid> groups, string? name = null) => new()
    {
        Code = current.Code, Name = name ?? current.Name, Description = current.Description, IsActive = current.IsActive,
        SysMenuPermissionsJson = current.SysMenuPermissionsJson, OperationReason = TestOperationReason, RowVersion = current.RowVersion,
        SysUserIds = users, SysGroupIds = groups, SysUserCollectionVersion = current.SysUserCollectionVersion,
        SysGroupCollectionVersion = current.SysGroupCollectionVersion
    };

    private static PutSysGroupRequest GroupAssignments(SysGroupResponse current, IReadOnlyCollection<Guid> users, string? name = null) => new()
    {
        Code = current.Code, Name = name ?? current.Name, Description = current.Description, IsActive = current.IsActive,
        GroupSource = current.GroupSource, ExternalAccountName = current.ExternalAccountName, OperationReason = TestOperationReason, RowVersion = current.RowVersion,
        SysUserIds = users, SysRoleIds = current.SysRoleIds, SysUserCollectionVersion = current.SysUserCollectionVersion,
        SysRoleCollectionVersion = current.SysRoleCollectionVersion
    };

    private static async Task AssignmentPoliciesAsync(SataxisDbContext db, SysUser approver, bool immediate)
    {
        if (immediate)
            await AssignmentPoliciesImmediateAsync(db);
        db.ActionGovernancePolicies.Add(new ActionGovernancePolicy { Code = "USUARIOS_ASIGNACIONES", Name = "Asignaciones de Usuarios",
            EntityType = nameof(SysUser), OperationType = ExecutionOperationTypes.UpdateSystemAssignments,
            ExecutionMode = immediate ? ActionExecutionModes.Immediate : ActionExecutionModes.Governed,
            Status = GovernancePolicyStatuses.Active, RequiredApprovalCount = immediate ? 0 : 1,
            ApprovalLevels = immediate ? [] : [new() { UserId = approver.PublicId }] });
        await db.SaveChangesAsync();
    }

    private static async Task AssignmentPoliciesImmediateAsync(SataxisDbContext db)
    {
        foreach (var policy in await db.ActionGovernancePolicies.ToArrayAsync())
        { policy.ExecutionMode = ActionExecutionModes.Immediate; policy.RequiredApprovalCount = 0; policy.ApprovalLevels = []; }
        await db.SaveChangesAsync();
    }
}
