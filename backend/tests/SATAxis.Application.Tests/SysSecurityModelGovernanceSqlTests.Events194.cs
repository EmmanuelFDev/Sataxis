using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class SysSecurityModelGovernanceSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false), InlineData(true)]
    public async Task GroupCatalogFactsCoverTheWholeCommandAndItsRoleAliasWithoutNotifyingMembers(bool queued)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var seed = fixture.CreateContext(); var data = await SeedAsync(seed);
        await using var db = new SataxisDbContext(fixture.Options, new Actor(data.Requester));
        await SecurityNoticeMode194Async(db, data.Approver, queued);
        var service = Service(db, data.Requester);
        SysSecurityCatalogService Mutation() => queued ? service : Service(db, data.Requester, local: true);
        var created = await Mutation().CreateGroupAsync(new("GRUPO194", "Grupo privado 194", "Descripción privada 194", SysGroupSources.Internal, "", true)
            { SysRoleIds = [data.First.PublicId], SysUserIds = [data.Approver.PublicId], OperationReason = TestOperationReason });
        Assert.Equal(OperationStatus.Success, created.Status);
        await FinishSecurityNotice194Async(db, service, data.Approver, created.Value!.GovernedTask?.Id, queued);
        var id = created.Value.Id;
        var current = (await service.GetGroupAsync(id))!;
        var noOp = await Mutation().UpdateGroupAsync(id, GroupRequest(current, current.Name, true,
            current.SysRoleIds.ToArray(), current.SysRoleCollectionVersion));
        Assert.Null(noOp.Value!.GovernedTask);
        Assert.Single(await CatalogFacts194Async(db, id));

        var mixed = await Mutation().UpdateGroupAsync(id, GroupRequest(current, "Grupo actualizado 194", false,
            [data.Second.PublicId], current.SysRoleCollectionVersion));
        Assert.Equal(OperationStatus.Success, mixed.Status);
        await FinishSecurityNotice194Async(db, service, data.Approver, mixed.Value!.GovernedTask?.Id, queued);
        Assert.Equal(2, (await CatalogFacts194Async(db, id)).Length);

        var roleState = (await service.GetGroupRolesAsync(id)).Value!;
        var alias = await Mutation().SyncGroupRolesAsync(id, [data.First.PublicId], roleState.CollectionVersion,
            operationReason: TestOperationReason);
        Assert.Equal(OperationStatus.Success, alias.Status);
        await FinishSecurityNotice194Async(db, service, data.Approver, alias.Value!.GovernedTask?.Id, queued);
        current = (await service.GetGroupAsync(id))!;
        var active = await Mutation().UpdateGroupAsync(id, GroupRequest(current, current.Name, true,
            current.SysRoleIds.ToArray(), current.SysRoleCollectionVersion));
        Assert.Equal(OperationStatus.Success, active.Status);
        await FinishSecurityNotice194Async(db, service, data.Approver, active.Value!.GovernedTask?.Id, queued);
        Assert.True((int)(await Mutation().DeleteGroupAsync(id, operationReason: TestOperationReason)).Status < 400);
        await FinishSecurityDeletion194Async(db, service, data.Approver, nameof(SysGroup), id, queued);
        await AssertSecurityCatalog194Async(db, fixture, data.Requester, data.Approver, id, 5, queued);
        Assert.True((await db.SysGroups.IgnoreQueryFilters().SingleAsync(x => x.PublicId == id)).IsDeleted);
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false), InlineData(true)]
    public async Task RoleCatalogFactsKeepPermissionsAndAssignmentsPrivateAndPreserveTheFirstPersonalCopy(bool queued)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var seed = fixture.CreateContext(); var data = await SeedAsync(seed);
        await using var db = new SataxisDbContext(fixture.Options, new Actor(data.Requester));
        await SecurityNoticeMode194Async(db, data.Approver, queued);
        var service = Service(db, data.Requester);
        SysSecurityCatalogService Mutation() => queued ? service : Service(db, data.Requester, local: true);
        var created = await Mutation().CreateRoleAsync(new("ROL194", "Rol privado 194", "Descripción privada 194", "{}", true)
            { SysUserIds = [data.Approver.PublicId], SysGroupIds = [data.Group.PublicId], OperationReason = TestOperationReason });
        Assert.Equal(OperationStatus.Success, created.Status);
        await FinishSecurityNotice194Async(db, service, data.Approver, created.Value!.GovernedTask?.Id, queued);
        var id = created.Value.Id;
        var firstFact = Assert.Single(await CatalogFacts194Async(db, id));
        var firstCopy = await db.UserNotifications.SingleAsync(x => x.NotificationOccurrenceId == firstFact.Id);
        firstCopy.IsRead = true; firstCopy.ReadAt = DateTimeOffset.UtcNow; firstCopy.IsArchived = true;
        await db.SaveChangesAsync();

        var current = (await service.GetRoleAsync(id))!;
        var noOp = await Mutation().UpdateRoleAsync(id, RoleNoticeRequest194(current, current.Name, true,
            current.SysMenuPermissionsJson, current.SysUserIds.ToArray(), current.SysGroupIds.ToArray()));
        Assert.Null(noOp.Value!.GovernedTask);
        var mixed = await Mutation().UpdateRoleAsync(id, RoleNoticeRequest194(current, "Rol actualizado 194", false,
            "{\"version\":1,\"permissions\":[]}", [], []));
        Assert.Equal(OperationStatus.Success, mixed.Status);
        await FinishSecurityNotice194Async(db, service, data.Approver, mixed.Value!.GovernedTask?.Id, queued);
        Assert.Equal(2, (await CatalogFacts194Async(db, id)).Length);
        current = (await service.GetRoleAsync(id))!;
        var active = await Mutation().UpdateRoleAsync(id, RoleNoticeRequest194(current, current.Name, true,
            current.SysMenuPermissionsJson, [], []));
        Assert.Equal(OperationStatus.Success, active.Status);
        await FinishSecurityNotice194Async(db, service, data.Approver, active.Value!.GovernedTask?.Id, queued);
        Assert.True((int)(await Mutation().DeleteRoleAsync(id, operationReason: TestOperationReason)).Status < 400);
        await FinishSecurityDeletion194Async(db, service, data.Approver, nameof(SysRole), id, queued);
        await AssertSecurityCatalog194Async(db, fixture, data.Requester, data.Approver, id, 4, queued);
        var preserved = await db.UserNotifications.AsNoTracking().SingleAsync(x => x.Id == firstCopy.Id);
        Assert.True(preserved.IsRead); Assert.True(preserved.IsArchived); Assert.Equal(firstCopy.ReadAt, preserved.ReadAt);
    }

    private static PutSysRoleRequest RoleNoticeRequest194(SysRoleResponse role, string name, bool active, string permissions,
        Guid[] users, Guid[] groups) => new()
    {
        Code = role.Code, Name = name, Description = role.Description, IsActive = active,
        SysMenuPermissionsJson = permissions, SysUserIds = users, SysGroupIds = groups,
        SysUserCollectionVersion = role.SysUserCollectionVersion, SysGroupCollectionVersion = role.SysGroupCollectionVersion,
        RowVersion = role.RowVersion, OperationReason = TestOperationReason
    };

    private static async Task SecurityNoticeMode194Async(SataxisDbContext db, SysUser approver, bool queued)
    {
        if (!await db.ActionGovernancePolicies.AnyAsync(x => x.EntityType == nameof(SysUser)
            && x.OperationType == ExecutionOperationTypes.UpdateSystemAssignments))
            db.ActionGovernancePolicies.Add(new ActionGovernancePolicy { Code = "MEMBRESIAS194", Name = "Membresías 194",
                EntityType = nameof(SysUser), OperationType = ExecutionOperationTypes.UpdateSystemAssignments, Status = GovernancePolicyStatuses.Active });
        await db.SaveChangesAsync();
        foreach (var policy in await db.ActionGovernancePolicies.ToArrayAsync())
        {
            policy.ExecutionMode = queued ? ActionExecutionModes.Governed : ActionExecutionModes.Immediate;
            policy.RequiredApprovalCount = queued ? 1 : 0;
            policy.ApprovalLevels = queued ? [new() { UserId = approver.PublicId }] : [];
        }
        await db.SaveChangesAsync();
    }

    private static Task<NotificationOccurrence[]> CatalogFacts194Async(SataxisDbContext db, Guid resource)
        => db.NotificationOccurrences.Where(x => x.ResourceId == resource && x.SourceType == CatalogModelNotice.SourceType)
            .OrderBy(x => x.Id).ToArrayAsync();

    private static async Task FinishSecurityNotice194Async(SataxisDbContext db, SysSecurityCatalogService service,
        SysUser approver, Guid? taskId, bool queued)
    {
        if (!queued)
        {
            Assert.NotNull(taskId);
            Assert.Equal("Applied", (await db.ModelChangeRequests.SingleAsync(x => x.PublicId == taskId)).Status);
            Assert.Single(await db.NotificationOccurrences.Where(x => x.EventKey == CatalogModelNotice.Key(taskId.Value)).ToArrayAsync());
            return;
        }
        Assert.NotNull(taskId);
        Assert.False(await db.NotificationOccurrences.AnyAsync(x => x.SourceType == CatalogModelNotice.SourceType && x.SourceId == taskId));
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == taskId);
        await ApproveAllAsync(db, approver, task);
        await ApplyAsync(db, service, task);
        await service.ApplyModelByInternalTaskIdAsync(task.Id);
        task.Status = ExecutionQueueStatuses.Completed; task.FinishedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        var result = Assert.Single(await db.NotificationOccurrences.Where(x => x.Kind == "ProcessResult" && x.SourceId == taskId).ToArrayAsync());
        Assert.Equal(CatalogModelNotice.SourceType, result.SourceType);
    }

    private static async Task FinishSecurityDeletion194Async(SataxisDbContext db, SysSecurityCatalogService service,
        SysUser approver, string entityType, Guid resource, bool queued)
    {
        if (!queued) return;
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == entityType && x.OperationType == ExecutionOperationTypes.Delete
            && !x.FinishedAt.HasValue);
        await ApproveAllAsync(db, approver, task);
        await ApplyAsync(db, service, task);
        var replay = entityType == nameof(SysGroup)
            ? await service.ApplyDeleteGroupByInternalIdAsync(task.EntityId!.Value, task.Id)
            : await service.ApplyDeleteRoleByInternalIdAsync(task.EntityId!.Value, task.Id);
        Assert.Equal(UseCaseHttpStatus.Ok, replay.Status);
        task.Status = ExecutionQueueStatuses.Completed; task.FinishedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
        var result = Assert.Single(await db.NotificationOccurrences.Where(x => x.Kind == "ProcessResult" && x.SourceId == task.PublicId).ToArrayAsync());
        Assert.Equal(resource, result.ResourceId); Assert.Equal(CatalogModelNotice.SourceType, result.SourceType);
    }

    private static async Task AssertSecurityCatalog194Async(SataxisDbContext db, PartialUpdateSqlFixture fixture,
        SysUser requester, SysUser member, Guid resource, int expected, bool queued)
    {
        var facts = (await CatalogFacts194Async(db, resource)).OrderBy(fact => fact.Id).ToArray();
        Assert.Equal(expected, facts.Length);
        Assert.All(facts, fact =>
        {
            Assert.Equal("ProcessResult", fact.Kind);
            Assert.DoesNotContain(TestOperationReason, fact.Summary);
            Assert.DoesNotContain("Descripción privada", fact.Summary);
            Assert.DoesNotContain("permissions", fact.Summary);
            Assert.DoesNotContain(member.Username, fact.Summary);
        });
        var ids = facts.Select(x => x.Id).ToArray();
        var copies = await db.UserNotifications.Where(x => ids.Contains(x.NotificationOccurrenceId)).OrderBy(copy => copy.Id).ToArrayAsync();
        Assert.Equal(expected, copies.Length); Assert.All(copies, copy => Assert.Equal(requester.Id, copy.RecipientSysUserId));
        await using var verify = fixture.CreateContext();
        if (!queued)
        {
            var authorized = await new UserNotificationCenterService(verify, new Actor(requester)).DetailAsync(copies[0].PublicId, default);
            Assert.NotNull(authorized);
            Assert.True(authorized.CanOpenOrigin);
            Assert.NotNull(authorized.Context);
            Assert.Contains(member.Username, System.Text.Json.JsonSerializer.Serialize(authorized.Context.Changes));
        }
        verify.SysUserRoles.RemoveRange(await verify.SysUserRoles.Where(x => x.SysUserId == requester.Id).ToArrayAsync());
        await verify.SaveChangesAsync(); verify.ChangeTracker.Clear();
        var detail = await new UserNotificationCenterService(verify, new Actor(requester)).DetailAsync(copies[0].PublicId, default);
        Assert.NotNull(detail); Assert.Empty(detail.Resources!); Assert.False(detail.CanOpenOrigin);
        if (queued) Assert.Null(detail.Context);
        else
        {
            var context = Assert.IsType<SATAxis.Application.Notifications.NotificationContextDto>(detail.Context);
            Assert.True(context.IsPublicEventSnapshot); Assert.Empty(context.ResourceType);
            Assert.Equal(requester.Username, context.TaskActors!.Requester!.Username);
            Assert.Equal("Crear", context.Operation);
            Assert.Equal(facts[0].Title, context.Event!.Operation);
            Assert.Equal(facts[0].Reference, context.Resource);
            Assert.Empty(context.RequestReason); Assert.Empty(context.Observations); Assert.Null(context.PrimaryResource);
            Assert.Single(context.Changes, change => change.Field == "Nombre" && change.After == facts[0].Reference);
            var publicJson = System.Text.Json.JsonSerializer.Serialize(context);
            Assert.DoesNotContain(TestOperationReason, publicJson);
            Assert.DoesNotContain("permissions", publicJson, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(member.Username, publicJson);
            Assert.DoesNotContain("Descripción privada", publicJson);
            Assert.All(context.Changes, change => Assert.True(change.Field is "Nombre" or "Estado"));
            foreach (var copy in copies.Skip(1))
            {
                var other = await new UserNotificationCenterService(verify, new Actor(requester)).DetailAsync(copy.PublicId, default);
                Assert.NotNull(other);
                Assert.False(other.CanOpenOrigin);
                Assert.DoesNotContain(member.Username, System.Text.Json.JsonSerializer.Serialize(other.Context));
            }
            Assert.DoesNotContain(nameof(SysRole.SysMenuPermissionsJson), publicJson);
            Assert.DoesNotContain("SysUserIds", publicJson); Assert.DoesNotContain("SysRoleIds", publicJson);
        }
        Assert.Contains("Solicitante del cambio", detail.Notification.ReceiptReason);
        Assert.Null(await new UserNotificationCenterService(verify, new Actor(member)).DetailAsync(copies[0].PublicId, default));
    }
}
