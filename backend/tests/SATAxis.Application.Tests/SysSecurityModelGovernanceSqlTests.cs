using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

public sealed partial class SysSecurityModelGovernanceSqlTests
{
    private const string TestOperationReason = "Revisión humana de la definición de seguridad.";
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task GroupAttributesStateAndRoleReplacementWaitForThreeIndependentFlowsAndApplyTogether()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver, group, first, second) = await SeedAsync(db);
        var service = Service(db, requester);
        var roles = (await service.GetGroupRolesAsync(group.PublicId)).Value!;
        var request = GroupRequest((await service.GetGroupAsync(group.PublicId))!, "Definición nueva", false, [second.PublicId], roles.CollectionVersion);
        var result = await service.UpdateGroupAsync(group.PublicId, request);
        Assert.Equal(OperationStatus.Success, result.Status);
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == result.Value!.GovernedTask!.Id);
        var flows = await db.ApprovalWorkflows.Where(x => x.SourceId == task.PublicId).OrderBy(x => x.Id).ToArrayAsync();
        Assert.Equal(3, flows.Length);
        using (var payload = JsonDocument.Parse(task.PayloadJson))
        {
            Assert.Equal(new[] { "Deactivate", "UpdateSystemRoles", "UpdateAttributes" }.Order(),
                payload.RootElement.GetProperty("operationTypes").Deserialize<string[]>()!.Order());
            Assert.Equal(TestOperationReason, payload.RootElement.GetProperty("reason").GetString());
        }
        Assert.Equal(OperationStatus.Conflict, (await service.UpdateGroupAsync(group.PublicId, request)).Status);
        for (var index = 0; index < flows.Length; index++)
        {
            Assert.Equal(UseCaseHttpStatus.Ok, (await new AccessChangeTaskApplicationService(db, new Actor(approver))
                .ApproveAsync(task.PublicId, new("Cambio revisado", flows[index].PublicId))).Status);
            await using var verify = fixture.CreateContext();
            var unchanged = await verify.SysGroups.SingleAsync(x => x.Id == group.Id);
            Assert.Equal("Grupo original", unchanged.Name);
            Assert.True(unchanged.IsActive);
            Assert.Equal(first.Id, (await verify.SysGroupRoles.SingleAsync(x => x.SysGroupId == group.Id)).SysRoleId);
        }
        await ApplyAsync(db, service, task);
        await using (var verify = fixture.CreateContext())
        {
            var saved = await verify.SysGroups.SingleAsync(x => x.Id == group.Id);
            Assert.Equal(request.Name, saved.Name);
            Assert.False(saved.IsActive);
            Assert.Equal(second.Id, (await verify.SysGroupRoles.SingleAsync(x => x.SysGroupId == group.Id)).SysRoleId);
            Assert.Equal(3, await verify.ApprovalWorkflowDecisions.CountAsync());
            var appliedAudits = await verify.AuditLogs.Where(x =>
                (x.TargetEntityType == nameof(SysGroup) && x.Action == "Update")
                || (x.TargetEntityType == nameof(SysGroupRole) && (x.Action == "Create" || x.Action == "Delete"))).ToArrayAsync();
            Assert.Equal(3, appliedAudits.Length);
            Assert.All(appliedAudits, audit =>
            {
                Assert.Equal(TestOperationReason, audit.Justification);
                using var context = JsonDocument.Parse(audit.OperationReasonContextJson);
                Assert.Equal("HumanReused", context.RootElement.GetProperty("origin").GetString());
                Assert.Equal(task.PublicId.ToString(), context.RootElement.GetProperty("originTaskId").GetString());
            });
        }
        var version = (await db.SysGroups.AsNoTracking().SingleAsync(x => x.Id == group.Id)).RowVersion;
        await service.ApplyModelByInternalTaskIdAsync(task.Id);
        Assert.Equal(version, (await db.SysGroups.AsNoTracking().SingleAsync(x => x.Id == group.Id)).RowVersion);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SecurityCreationsRemainUnusableUntilApprovedAndRejectedDefinitionsCanBeSubmittedAgain()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver, _, _, selectedRole) = await SeedAsync(db);
        var service = Service(db, requester);
        var createdGroup = await service.CreateGroupAsync(new("RESERVADO", "Grupo reservado", "Descripción", SysGroupSources.Internal, "", true)
            { SysRoleIds = [selectedRole.PublicId], OperationReason = TestOperationReason });
        var createdRole = await service.CreateRoleAsync(new("ROL_RESERVADO", "Rol reservado", "Descripción", "{\"version\":1,\"permissions\":[]}", true)
            { OperationReason = TestOperationReason });
        Assert.True(createdGroup.Value!.CreationPending);
        Assert.True(createdRole.Value!.CreationPending);
        Assert.False(createdGroup.Value.IsActive);
        Assert.Equal("{}", createdRole.Value.SysMenuPermissionsJson);
        Assert.False(await db.SysGroups.AnyAsync(x => x.PublicId == createdGroup.Value.Id));
        Assert.False(await db.SysRoles.AnyAsync(x => x.PublicId == createdRole.Value.Id));
        Assert.DoesNotContain((await service.GetGroupRolesAsync(createdGroup.Value.Id)).Value!.Items, x => x.Id == createdRole.Value.Id);
        Assert.NotNull(await service.GetGroupAsync(createdGroup.Value.Id));
        Assert.NotNull(await service.GetRoleAsync(createdRole.Value.Id));
        var groupTask = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == createdGroup.Value.GovernedTask!.Id);
        await ApproveAllAsync(db, approver, groupTask);
        await ApplyAsync(db, service, groupTask);
        groupTask.Status = ExecutionQueueStatuses.Completed;
        await db.SaveChangesAsync();
        var roleTask = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == createdRole.Value.GovernedTask!.Id);
        var flow = await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == roleTask.PublicId);
        Assert.Equal(UseCaseHttpStatus.Ok, (await new AccessChangeTaskApplicationService(db, new Actor(approver))
            .RejectAsync(roleTask.PublicId, new("Corregir el nombre", flow.PublicId))).Status);
        var draft = (await service.GetRoleAsync(createdRole.Value.Id))!;
        var corrected = await service.UpdateRoleAsync(draft.Id, new() { Code = draft.Code, Name = "Rol corregido", Description = draft.Description,
            SysMenuPermissionsJson = "{\"version\":1,\"permissions\":[]}", IsActive = true, OperationReason = TestOperationReason, RowVersion = draft.RowVersion, SysUserIds = draft.SysUserIds, SysGroupIds = draft.SysGroupIds,
            SysUserCollectionVersion = draft.SysUserCollectionVersion, SysGroupCollectionVersion = draft.SysGroupCollectionVersion });
        Assert.True(corrected.Status == OperationStatus.Success, corrected.Error);
        var retry = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == corrected.Value!.GovernedTask!.Id);
        Assert.Equal(ExecutionOperationTypes.Create, retry.OperationType);
        await ApproveAllAsync(db, approver, retry);
        await ApplyAsync(db, service, retry);
        await using var verify = fixture.CreateContext();
        var group = await verify.SysGroups.SingleAsync(x => x.PublicId == createdGroup.Value.Id);
        Assert.True(group.IsActive);
        Assert.False(group.CreationPending);
        Assert.Equal(selectedRole.Id, (await verify.SysGroupRoles.SingleAsync(x => x.SysGroupId == group.Id)).SysRoleId);
        var role = await verify.SysRoles.SingleAsync(x => x.PublicId == createdRole.Value.Id);
        Assert.True(role.IsActive);
        Assert.False(role.IsSystemRole);
        Assert.False(role.CreationPending);
        Assert.Equal("Rol corregido", role.Name);
        foreach (var (entityType, action, taskId) in new[]
        {
            (nameof(SysGroup), "Create", groupTask.PublicId),
            (nameof(SysGroupRole), "Create", groupTask.PublicId),
            (nameof(SysRole), "Create", retry.PublicId)
        })
        {
            var audit = await verify.AuditLogs.SingleAsync(x => x.TargetEntityType == entityType && x.Action == action);
            Assert.Equal(TestOperationReason, audit.Justification);
            using var context = JsonDocument.Parse(audit.OperationReasonContextJson);
            Assert.Equal(taskId.ToString(), context.RootElement.GetProperty("originTaskId").GetString());
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task EveryGroupAndRoleAttributeIsGovernedAndNoOpCreatesNoTask()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver, group, _, role) = await SeedAsync(db);
        var service = Service(db, requester);
        Assert.Null((await service.UpdateRoleAsync(role.PublicId, PutSysRoleRequest.From((await service.GetRoleAsync(role.PublicId))!))).Value!.GovernedTask);
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
        for (var field = 0; field < 4; field++)
        {
            var current = (await service.GetRoleAsync(role.PublicId))!;
            var request = new PutSysRoleRequest { Code = field == 0 ? "CODIGO_NUEVO" : current.Code,
                Name = field == 1 ? "Nombre nuevo" : current.Name, Description = field == 2 ? "Descripción nueva" : current.Description,
                SysMenuPermissionsJson = field == 3 ? "{\"version\":2,\"permissions\":[]}" : current.SysMenuPermissionsJson, IsActive = current.IsActive, OperationReason = TestOperationReason, RowVersion = current.RowVersion, SysUserIds = current.SysUserIds, SysGroupIds = current.SysGroupIds,
            SysUserCollectionVersion = current.SysUserCollectionVersion, SysGroupCollectionVersion = current.SysGroupCollectionVersion };
            var response = await service.UpdateRoleAsync(role.PublicId, request);
            Assert.True(response.Status == OperationStatus.Success, response.Error);
            var task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == response.Value!.GovernedTask!.Id);
            Assert.Equal(field == 3 ? ExecutionOperationTypes.UpdateSystemPermissions : ExecutionOperationTypes.UpdateAttributes, task.OperationType);
            await ApproveAllAsync(db, approver, task);
            await ApplyAsync(db, service, task);
            task.Status = ExecutionQueueStatuses.Completed;
            await db.SaveChangesAsync();
            await using var verify = fixture.CreateContext();
            var saved = await verify.SysRoles.SingleAsync(x => x.Id == role.Id);
            Assert.Equal(request.Code, saved.Code); Assert.Equal(request.Name, saved.Name);
            Assert.Equal(request.Description, saved.Description); Assert.Equal(request.SysMenuPermissionsJson, saved.SysMenuPermissionsJson);
        }
        for (var field = 0; field < 5; field++)
        {
            var current = (await service.GetGroupAsync(group.PublicId))!;
            var request = new PutSysGroupRequest { Code = field == 0 ? "GRUPO_NUEVO" : current.Code,
                Name = field == 1 ? "Nombre nuevo" : current.Name, Description = field == 2 ? "Descripción nueva" : current.Description,
                GroupSource = field == 3 ? SysGroupSources.ActiveDirectory : current.GroupSource,
                ExternalAccountName = field == 3 ? "GRUPO_AD" : field == 4 ? "GRUPO_AD_CORREGIDO" : current.ExternalAccountName,
                IsActive = current.IsActive, OperationReason = TestOperationReason, RowVersion = current.RowVersion, SysRoleIds = current.SysRoleIds, SysRoleCollectionVersion = current.SysRoleCollectionVersion,
                SysUserIds = current.SysUserIds, SysUserCollectionVersion = current.SysUserCollectionVersion };
            var response = await service.UpdateGroupAsync(group.PublicId, request);
            Assert.True(response.Status == OperationStatus.Success, response.Error);
            var task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == response.Value!.GovernedTask!.Id);
            Assert.Equal(ExecutionOperationTypes.UpdateAttributes, task.OperationType);
            if (field == 0)
            {
                // Un Rol ajeno al Grupo cambia las opciones del selector, no la intención ya registrada.
                db.SysRoles.Add(new SysRole { Code = "ROL_AJENO", Name = "Rol no seleccionado", IsActive = true });
                await db.SaveChangesAsync();
            }
            await ApproveAllAsync(db, approver, task);
            await ApplyAsync(db, service, task);
            task.Status = ExecutionQueueStatuses.Completed;
            await db.SaveChangesAsync();
            await using var verify = fixture.CreateContext();
            var saved = await verify.SysGroups.SingleAsync(x => x.Id == group.Id);
            Assert.Equal(request.Code, saved.Code); Assert.Equal(request.Name, saved.Name); Assert.Equal(request.Description, saved.Description);
            Assert.Equal(request.GroupSource, saved.GroupSource); Assert.Equal(request.ExternalAccountName, saved.ExternalAccountName);
        }
        Assert.Equal(9, await db.ExecutionQueueItems.CountAsync());
    }

    private static SysSecurityCatalogService Service(SataxisDbContext db, SysUser actor, IAuditWriter? audit = null, bool local = false)
        => new(new EfApplicationDataSession(db), audit ?? PartialUpdateSqlFixture.Audit(db),
            new AccessChangeTaskApplicationService(db, new Actor(actor) { ModelSubmissionKey = local ? Guid.NewGuid() : null },
                audit: audit ?? PartialUpdateSqlFixture.Audit(db)));

    private static PutSysGroupRequest GroupRequest(SysGroupResponse group, string name, bool active, Guid[] roles, byte[] version)
        => new() { Code = group.Code, Name = name, Description = group.Description, GroupSource = group.GroupSource,
            ExternalAccountName = group.ExternalAccountName, IsActive = active, OperationReason = TestOperationReason, RowVersion = group.RowVersion, SysRoleIds = roles, SysRoleCollectionVersion = version,
            SysUserIds = group.SysUserIds, SysUserCollectionVersion = group.SysUserCollectionVersion };

    private static async Task ApproveAllAsync(SataxisDbContext db, SysUser approver, ExecutionQueueItem task)
    {
        var flows = await db.ApprovalWorkflows.Where(x => x.SourceId == task.PublicId && x.IsCurrent).OrderBy(x => x.Id).ToArrayAsync();
        Assert.NotEmpty(flows);
        foreach (var flow in flows)
        {
            var response = await new AccessChangeTaskApplicationService(db, new Actor(approver))
                .ApproveAsync(task.PublicId, new("Definición revisada", flow.PublicId));
            Assert.True(response.Status == UseCaseHttpStatus.Ok, JsonSerializer.Serialize(response.Value));
        }
    }

    private static async Task ApplyAsync(SataxisDbContext db, SysSecurityCatalogService service, ExecutionQueueItem task)
    {
        task.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        var item = (await new ExecutionQueueService(db).GetByInternalIdAsync(task.Id))!;
        var handler = new AccessImpactQueueJobHandler(null!, null!, null!, null!, null!, null!, null!, sysSecurityCatalog: service);
        await handler.HandleAsync(new ExecutionQueueJobContext(item, QueuePayload.Parse(item.PayloadJson), new Runtime()), CancellationToken.None);
    }

    private static async Task<(SysUser Requester, SysUser Approver, SysGroup Group, SysRole First, SysRole Second)> SeedAsync(SataxisDbContext db)
    {
        var admin = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administrador", IsActive = true, IsSystemRole = true };
        var requester = new SysUser { Username = "solicitante", Email = "solicitante@example.invalid", DisplayName = "Solicitante", IsActive = true };
        var approver = new SysUser { Username = "aprobador", Email = "aprobador@example.invalid", DisplayName = "Aprobador", IsActive = true };
        var group = new SysGroup { Code = "GRUPO", Name = "Grupo original", IsActive = true };
        var first = new SysRole { Code = "PRIMERO", Name = "Primer Rol", IsActive = true };
        var second = new SysRole { Code = "SEGUNDO", Name = "Segundo Rol", IsActive = true };
        db.AddRange(admin, requester, approver, group, first, second, new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" });
        await db.SaveChangesAsync();
        db.AddRange(new SysUserRole { SysUserId = requester.Id, SysRoleId = admin.Id }, new SysUserRole { SysUserId = approver.Id, SysRoleId = admin.Id },
            new SysGroupRole { SysGroupId = group.Id, SysRoleId = first.Id });
        foreach (var definition in ModelActionExecutionPolicies.Defaults.Where(x => x.EntityType is nameof(SysGroup) or nameof(SysRole)))
            db.Add(new ActionGovernancePolicy { Code = definition.EntityType + definition.OperationType, Name = "Política de seguridad " + definition.OperationType,
                EntityType = definition.EntityType, OperationType = definition.OperationType, ExecutionMode = ActionExecutionModes.Governed,
                Status = GovernancePolicyStatuses.Active, RequiredApprovalCount = 1, ApprovalLevels = [new() { UserId = approver.PublicId }] });
        await db.SaveChangesAsync();
        return (requester, approver, group, first, second);
    }

    private sealed class Runtime : IExecutionQueueJobRuntime
    {
        public CancellationToken Token => CancellationToken.None;
        public Task EnsureCanContinueAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task UpdateProgressAsync(int? percent, long? current, long? total, string message, CancellationToken cancellationToken, string? checkpointToken = null) => Task.CompletedTask;
    }

    private sealed class Actor(SysUser user) : ICurrentSysUserService
    {
        public Guid? ModelSubmissionKey { get; init; }
        public long? SysUserId => user.Id;
        public Guid? SysUserPublicId => user.PublicId;
        public string Username => user.Username;
        public IReadOnlyList<string> Roles => [SysRoleCodes.SuperAdministrator];
        public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba SQL de gobierno de seguridad";
        public string CorrelationId => "gobierno-seguridad";
        public string RequestPath => "/api/sysgroups";
        public string HttpMethod => "PUT";
    }
}
