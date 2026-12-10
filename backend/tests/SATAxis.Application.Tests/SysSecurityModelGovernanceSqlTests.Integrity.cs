using System.Text.Json;
using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class SysSecurityModelGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task RoleAttributesAndStateWaitTogetherAndActivationUsesItsOwnPolicy()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver, _, _, role) = await SeedAsync(db);
        var service = Service(db, requester);
        var current = (await service.GetRoleAsync(role.PublicId))!;
        var response = await service.UpdateRoleAsync(role.PublicId, new() { Code = current.Code, Name = "Rol revisado", Description = current.Description,
            SysMenuPermissionsJson = "{\"version\":1,\"permissions\":[]}", IsActive = false, OperationReason = TestOperationReason, RowVersion = current.RowVersion, SysUserIds = current.SysUserIds, SysGroupIds = current.SysGroupIds,
            SysUserCollectionVersion = current.SysUserCollectionVersion, SysGroupCollectionVersion = current.SysGroupCollectionVersion });
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == response.Value!.GovernedTask!.Id);
        var flows = await db.ApprovalWorkflows.Where(x => x.SourceId == task.PublicId).OrderBy(x => x.Id).ToArrayAsync();
        Assert.Equal(3, flows.Length);
        var decisions = new AccessChangeTaskApplicationService(db, new Actor(approver));
        Assert.Equal(UseCaseHttpStatus.Ok, (await decisions.ApproveAsync(task.PublicId, new("Atributos revisados", flows[0].PublicId))).Status);
        await using (var verify = fixture.CreateContext())
        {
            var unchanged = await verify.SysRoles.SingleAsync(x => x.Id == role.Id);
            Assert.Equal(current.Name, unchanged.Name); Assert.True(unchanged.IsActive); Assert.Equal("{}", unchanged.SysMenuPermissionsJson);
        }
        Assert.Equal(UseCaseHttpStatus.Ok, (await decisions.ApproveAsync(task.PublicId, new("Estado revisado", flows[1].PublicId))).Status);
        Assert.Equal(UseCaseHttpStatus.Ok, (await decisions.ApproveAsync(task.PublicId, new("Permisos revisados", flows[2].PublicId))).Status);
        await ApplyAsync(db, service, task);
        task.Status = ExecutionQueueStatuses.Completed; await db.SaveChangesAsync();
        var inactive = (await service.GetRoleAsync(role.PublicId))!;
        Assert.False(inactive.IsActive); Assert.Equal("Rol revisado", inactive.Name);
        var activation = await service.UpdateRoleAsync(role.PublicId, new() { Code = inactive.Code, Name = inactive.Name, Description = inactive.Description,
            SysMenuPermissionsJson = inactive.SysMenuPermissionsJson, IsActive = true, OperationReason = TestOperationReason, RowVersion = inactive.RowVersion, SysUserIds = inactive.SysUserIds, SysGroupIds = inactive.SysGroupIds,
            SysUserCollectionVersion = inactive.SysUserCollectionVersion, SysGroupCollectionVersion = inactive.SysGroupCollectionVersion });
        var activateTask = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == activation.Value!.GovernedTask!.Id);
        Assert.Equal(ExecutionOperationTypes.Activate, activateTask.OperationType);
        Assert.Single(await db.ApprovalWorkflows.Where(x => x.SourceId == activateTask.PublicId).ToArrayAsync());
        await ApproveAllAsync(db, approver, activateTask); await ApplyAsync(db, service, activateTask);
        await using var final = fixture.CreateContext();
        Assert.True((await final.SysRoles.SingleAsync(x => x.Id == role.Id)).IsActive);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task EditingAGroupPreservesAssignmentsOfDeletedRolesAsHistory()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver, group, first, _) = await SeedAsync(db);
        first.IsDeleted = true; await db.SaveChangesAsync();
        var service = Service(db, requester);
        var current = (await service.GetGroupAsync(group.PublicId))!;
        var proposal = await service.UpdateGroupAsync(group.PublicId, new() { Code = current.Code, Name = "Cambio descriptivo", Description = current.Description,
            GroupSource = current.GroupSource, ExternalAccountName = current.ExternalAccountName, IsActive = current.IsActive, OperationReason = TestOperationReason, RowVersion = current.RowVersion,
            SysRoleIds = current.SysRoleIds, SysRoleCollectionVersion = current.SysRoleCollectionVersion,
            SysUserIds = current.SysUserIds, SysUserCollectionVersion = current.SysUserCollectionVersion });
        Assert.True(proposal.Status == OperationStatus.Success, proposal.Error);
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == proposal.Value!.GovernedTask!.Id);
        await ApproveAllAsync(db, approver, task); await ApplyAsync(db, service, task);
        await using var verify = fixture.CreateContext();
        Assert.Equal("Cambio descriptivo", (await verify.SysGroups.SingleAsync(x => x.Id == group.Id)).Name);
        Assert.Single(await verify.SysGroupRoles.IgnoreQueryFilters().Where(x => x.SysGroupId == group.Id && x.SysRoleId == first.Id).ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task RejectingOneSecurityFlowRejectsTheWholeChangeAndPreservesEarlierVotes()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver, group, first, second) = await SeedAsync(db);
        var service = Service(db, requester);
        var version = (await service.GetGroupRolesAsync(group.PublicId)).Value!.CollectionVersion;
        var result = await service.UpdateGroupAsync(group.PublicId, GroupRequest((await service.GetGroupAsync(group.PublicId))!, "Cambio completo", false, [second.PublicId], version));
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == result.Value!.GovernedTask!.Id);
        var flows = await db.ApprovalWorkflows.Where(x => x.SourceId == task.PublicId).OrderBy(x => x.Id).ToArrayAsync();
        var decisions = new AccessChangeTaskApplicationService(db, new Actor(approver));
        Assert.Equal(UseCaseHttpStatus.Ok, (await decisions.ApproveAsync(task.PublicId, new("Revisado", flows[0].PublicId))).Status);
        Assert.Equal(UseCaseHttpStatus.Ok, (await decisions.RejectAsync(task.PublicId, new("No corresponde el cambio", flows[1].PublicId))).Status);
        Assert.Equal(ExecutionQueueStatuses.Rejected, task.Status);
        Assert.Equal(2, await db.ApprovalWorkflowDecisions.CountAsync());
        Assert.Equal(1, await db.ApprovalWorkflows.CountAsync(x => x.SourceId == task.PublicId && x.Status == "Cancelled"));
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ApplyModelByInternalTaskIdAsync(task.Id));
        await using var verify = fixture.CreateContext();
        var unchanged = await verify.SysGroups.SingleAsync(x => x.Id == group.Id);
        Assert.Equal("Grupo original", unchanged.Name); Assert.True(unchanged.IsActive);
        Assert.Equal(first.Id, (await verify.SysGroupRoles.SingleAsync(x => x.SysGroupId == group.Id)).SysRoleId);
        Assert.Null((await verify.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == task.Id)).AppliedAt);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SecurityApplicationRollsBackAllChangesAndDoesNotBlockHeartbeatOrProgress()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver, group, first, second) = await SeedAsync(db);
        var service = Service(db, requester);
        var version = (await service.GetGroupRolesAsync(group.PublicId)).Value!.CollectionVersion;
        var result = await service.UpdateGroupAsync(group.PublicId, GroupRequest((await service.GetGroupAsync(group.PublicId))!, "Cambio completo", false, [second.PublicId], version));
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == result.Value!.GovernedTask!.Id);
        await ApproveAllAsync(db, approver, task);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        var heartbeatWritten = false;
        var audit = new FailureAudit(PartialUpdateSqlFixture.Audit(db), async () =>
        {
            Assert.NotNull(db.Database.CurrentTransaction);
            await using var heartbeat = fixture.CreateContext();
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            Assert.Equal(1, await heartbeat.ExecutionQueueItems.Where(x => x.Id == task.Id)
                .ExecuteUpdateAsync(update => update.SetProperty(x => x.LastHeartbeatAt, DateTimeOffset.UtcNow)
                    .SetProperty(x => x.ProgressPercent, 37), deadline.Token));
            heartbeatWritten = true;
        });
        await Assert.ThrowsAsync<InvalidOperationException>(() => Service(db, requester, audit).ApplyModelByInternalTaskIdAsync(task.Id));
        Assert.True(heartbeatWritten);
        db.ChangeTracker.Clear();
        await using (var verify = fixture.CreateContext())
        {
            var unchanged = await verify.SysGroups.SingleAsync(x => x.Id == group.Id);
            Assert.Equal("Grupo original", unchanged.Name); Assert.True(unchanged.IsActive);
            Assert.Equal(first.Id, (await verify.SysGroupRoles.SingleAsync(x => x.SysGroupId == group.Id)).SysRoleId);
            Assert.Null((await verify.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == task.Id)).AppliedAt);
            Assert.Equal(37, (await verify.ExecutionQueueItems.SingleAsync(x => x.Id == task.Id)).ProgressPercent);
            Assert.False(await verify.AuditLogs.AnyAsync(x => x.Action == "Update" && x.TargetEntityType == nameof(SysGroup)));
        }
        await service.ApplyModelByInternalTaskIdAsync(task.Id);
        await using var final = fixture.CreateContext();
        Assert.Equal("Cambio completo", (await final.SysGroups.SingleAsync(x => x.Id == group.Id)).Name);
        Assert.Equal(second.Id, (await final.SysGroupRoles.SingleAsync(x => x.SysGroupId == group.Id)).SysRoleId);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SecurityApplicationRejectsAChangedBaseOrRoleDefinitionWithoutApplyingPartialChanges()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver, group, _, second) = await SeedAsync(db);
        var service = Service(db, requester);
        var roles = (await service.GetGroupRolesAsync(group.PublicId)).Value!;
        var result = await service.UpdateGroupAsync(group.PublicId, GroupRequest((await service.GetGroupAsync(group.PublicId))!, "Cambio nuevo", true, [second.PublicId], roles.CollectionVersion));
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == result.Value!.GovernedTask!.Id);
        await ApproveAllAsync(db, approver, task);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await using (var other = fixture.CreateContext())
        {
            (await other.SysRoles.SingleAsync(x => x.Id == second.Id)).SysMenuPermissionsJson = "{\"version\":1,\"permissions\":[]}";
            await other.SaveChangesAsync();
        }
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ApplyModelByInternalTaskIdAsync(task.Id));
        await using var verify = fixture.CreateContext();
        Assert.Equal("Grupo original", (await verify.SysGroups.SingleAsync(x => x.Id == group.Id)).Name);
        Assert.DoesNotContain(await verify.SysGroupRoles.Where(x => x.SysGroupId == group.Id).ToArrayAsync(), x => x.SysRoleId == second.Id);
        task = await db.ExecutionQueueItems.SingleAsync(x => x.Id == task.Id);
        task.Status = ExecutionQueueStatuses.Cancelled; await db.SaveChangesAsync();
        var role = (await service.GetRoleAsync(second.PublicId))!;
        var proposal = await service.UpdateRoleAsync(role.Id, new() { Code = role.Code, Name = "Nombre propuesto", Description = role.Description,
            SysMenuPermissionsJson = role.SysMenuPermissionsJson, IsActive = role.IsActive, OperationReason = TestOperationReason, RowVersion = role.RowVersion, SysUserIds = role.SysUserIds, SysGroupIds = role.SysGroupIds,
            SysUserCollectionVersion = role.SysUserCollectionVersion, SysGroupCollectionVersion = role.SysGroupCollectionVersion });
        var roleTask = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == proposal.Value!.GovernedTask!.Id);
        await ApproveAllAsync(db, approver, roleTask);
        roleTask.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await using (var other = fixture.CreateContext())
        {
            (await other.SysRoles.SingleAsync(x => x.Id == second.Id)).Description = "Cambio concurrente";
            await other.SaveChangesAsync();
        }
        await Assert.ThrowsAsync<ResourceVersionConflictException>(() => service.ApplyModelByInternalTaskIdAsync(roleTask.Id));
        await using var final = fixture.CreateContext();
        var unchangedRole = await final.SysRoles.SingleAsync(x => x.Id == second.Id);
        Assert.Equal(role.Name, unchangedRole.Name);
        Assert.Equal("Cambio concurrente", unchangedRole.Description);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task GroupAndRoleDeletionRequireApprovalAndCheckpointAndPreserveRelationshipHistory()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver, group, first, _) = await SeedAsync(db);
        var service = Service(db, requester);
        foreach (var entity in new[] { nameof(SysGroup), nameof(SysRole) })
        {
            await Assert.ThrowsAsync<ValidationException>(() => entity == nameof(SysGroup)
                ? service.DeleteGroupAsync(group.PublicId) : service.DeleteRoleAsync(first.PublicId));
            var reason = "Retirar " + entity + " de prueba conservando la historia de sus relaciones.";
            var response = entity == nameof(SysGroup) ? await service.DeleteGroupAsync(group.PublicId, operationReason: reason)
                : await service.DeleteRoleAsync(first.PublicId, operationReason: reason);
            var taskId = Assert.IsType<AccessChangeTaskDto>(response.Value).Id;
            var task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == taskId);
            using (var payload = JsonDocument.Parse(task.PayloadJson))
                Assert.Equal(reason, payload.RootElement.GetProperty("reason").GetString());
            task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
            await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            {
                if (entity == nameof(SysGroup)) await service.ApplyDeleteGroupByInternalIdAsync(group.Id, task.Id);
                else await service.ApplyDeleteRoleByInternalIdAsync(first.Id, task.Id);
            });
            task = await db.ExecutionQueueItems.SingleAsync(x => x.Id == task.Id);
            task.Status = ExecutionQueueStatuses.Paused; await db.SaveChangesAsync();
            await ApproveAllAsync(db, approver, task);
            await ApplyAsync(db, service, task);
            task.Status = ExecutionQueueStatuses.Completed; await db.SaveChangesAsync();
        }
        await using var verify = fixture.CreateContext();
        Assert.True((await verify.SysGroups.IgnoreQueryFilters().SingleAsync(x => x.Id == group.Id)).IsDeleted);
        Assert.True((await verify.SysRoles.IgnoreQueryFilters().SingleAsync(x => x.Id == first.Id)).IsDeleted);
        Assert.Single(await verify.SysGroupRoles.IgnoreQueryFilters().Where(x => x.SysGroupId == group.Id && x.SysRoleId == first.Id).ToArrayAsync());
        Assert.Equal(2, await verify.AccessChangeEntitySnapshots.CountAsync(x => x.AppliedAt != null));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task DirectModelChangeAppliesTheCompleteGroupAndRequiresGovernance()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, _, group, _, second) = await SeedAsync(db);
        var missingService = new SysSecurityCatalogService(new SATAxis.Infrastructure.Persistence.EfApplicationDataSession(db), PartialUpdateSqlFixture.Audit(db));
        await Assert.ThrowsAsync<InvalidOperationException>(() => missingService.CreateRoleAsync(new("SIN_SERVICIO", "No debe crearse", "", "{}", true)));
        await using (var verify = fixture.CreateContext()) Assert.False(await verify.SysRoles.IgnoreQueryFilters().AnyAsync(x => x.Code == "SIN_SERVICIO"));
        db.ChangeTracker.Clear();
        foreach (var policy in await db.ActionGovernancePolicies.Where(x => x.EntityType == nameof(SysGroup)).ToArrayAsync())
        { policy.ExecutionMode = ActionExecutionModes.Immediate; policy.RequiredApprovalCount = 0; policy.ApprovalLevels = []; }
        await db.SaveChangesAsync();
        var service = Service(db, requester, local: true);
        group = await db.SysGroups.SingleAsync(x => x.Id == group.Id);
        var version = (await service.GetGroupRolesAsync(group.PublicId)).Value!.CollectionVersion;
        var result = await service.UpdateGroupAsync(group.PublicId, GroupRequest((await service.GetGroupAsync(group.PublicId))!, "Inmediato completo", false, [second.PublicId], version));
        Assert.True(result.Status == OperationStatus.Success, result.Error);
        Assert.Equal("Applied", result.Value!.GovernedTask!.ApplicationStatus);
        await using var final = fixture.CreateContext();
        Assert.False((await final.SysGroups.SingleAsync(x => x.Id == group.Id)).IsActive);
        Assert.Equal(second.Id, (await final.SysGroupRoles.SingleAsync(x => x.SysGroupId == group.Id)).SysRoleId);
        Assert.Empty(await final.ExecutionQueueItems.ToArrayAsync());
    }

    private sealed class FailureAudit(IAuditWriter inner, Func<Task> whileTransactionOpen) : IAuditWriter
    {
        public async Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId, object? oldValues = null,
            object? newValues = null, string result = "Success", string justification = "", CancellationToken cancellationToken = default,
            string? module = null, string? category = null, string? severity = null, string? eventType = null, string? message = null,
            string? errorCode = null, string? source = null, Guid? sysUserPublicIdOverride = null, string? usernameOverride = null)
        {
            await inner.WriteAsync(action, targetEntityType, targetEntityPublicId, oldValues, newValues, result, justification,
                cancellationToken, module, category, severity, eventType, message, errorCode, source, sysUserPublicIdOverride, usernameOverride);
            if (action == "Update" && targetEntityType == nameof(SysGroup))
            {
                await whileTransactionOpen();
                throw new InvalidOperationException("Fallo de auditoría controlado después de persistir el cambio completo.");
            }
        }
    }
}
