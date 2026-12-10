using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class TechnicalPartialUpdateSqlTests
{
    [LiveSqlServerTheory, InlineData(true), InlineData(false), Trait("Category", "LiveConnector")]
    public async Task RejectingADeferredTechnicalEditDoesNotRestoreOrOverwriteTheEffectiveModel(bool role)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var (requester, approver) = await SeedGovernanceActorsAsync(db);
        db.Add(TechnicalPolicy(role ? nameof(TechnicalRole) : nameof(TechnicalPermission), "UpdateAttributes", approver));
        await db.SaveChangesAsync();
        var model = GovernanceService(db, requester);
        Guid taskId;
        if (role)
        {
            var before = (await model.GetTechnicalRoleAsync(seed.Role))!;
            taskId = (await model.SaveTechnicalRoleAsync(seed.Role, PutTechnicalRoleRequest.From(before).ToSaveRequest() with { Name = "No aplicar", Reason = "Revisar el Rol Técnico" })).ModelChangeTaskId!.Value;
        }
        else
        {
            var before = (await model.GetTechnicalPermissionAsync(seed.Permission))!;
            taskId = (await model.SaveTechnicalPermissionAsync(seed.Permission, PutTechnicalPermissionRequest.From(before).ToSaveRequest() with { Name = "No aplicar", Reason = "Revisar el Permiso Técnico" })).ModelChangeTaskId!.Value;
        }
        await using (var concurrent = fixture.CreateContext())
        {
            if (role) (await concurrent.TechnicalRoles.SingleAsync()).Description = "Conservar cambio concurrente";
            else (await concurrent.TechnicalPermissions.SingleAsync()).Description = "Conservar cambio concurrente";
            await concurrent.SaveChangesAsync();
        }
        var version = role ? (await model.GetTechnicalRoleAsync(seed.Role))!.RowVersion : (await model.GetTechnicalPermissionAsync(seed.Permission))!.RowVersion;
        Assert.Equal(UseCaseHttpStatus.Ok, (await new AccessChangeTaskApplicationService(db, new GovernanceActor(approver)).RejectAsync(taskId, new("Rechazado"))).Status);
        var description = role ? (await model.GetTechnicalRoleAsync(seed.Role))!.Description : (await model.GetTechnicalPermissionAsync(seed.Permission))!.Description;
        Assert.Equal("Conservar cambio concurrente", description);
        Assert.Equal(version, role ? (await model.GetTechnicalRoleAsync(seed.Role))!.RowVersion : (await model.GetTechnicalPermissionAsync(seed.Permission))!.RowVersion);
        Assert.Equal(role ? "Rol" : "Permiso", role ? (await model.GetTechnicalRoleAsync(seed.Role))!.Name : (await model.GetTechnicalPermissionAsync(seed.Permission))!.Name);
    }

    [LiveSqlServerTheory, InlineData(true), InlineData(false), Trait("Category", "LiveConnector")]
    public async Task AutomaticTechnicalModelDispatchQueuesWithoutApproval(bool role)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        db.Add(new SystemParameter { Key = WorkerDispatchParameterKeys.AccessModelChange, Value = WorkerDispatchModes.AutomaticAfterApproval });
        await db.SaveChangesAsync();
        var model = Service(db);
        Guid id;
        if (role)
        {
            var before = (await model.GetTechnicalRoleAsync(seed.Role))!;
            id = (await model.SaveTechnicalRoleAsync(seed.Role, PutTechnicalRoleRequest.From(before).ToSaveRequest() with { Name = "Inmediata" })).ModelChangeTaskId!.Value;
        }
        else
        {
            var before = (await model.GetTechnicalPermissionAsync(seed.Permission))!;
            id = (await model.SaveTechnicalPermissionAsync(seed.Permission, PutTechnicalPermissionRequest.From(before).ToSaveRequest() with { Name = "Inmediata" })).ModelChangeTaskId!.Value;
        }
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == id);
        Assert.Equal(ExecutionQueueStatuses.Queued, task.Status); Assert.Empty(await db.ApprovalWorkflows.ToArrayAsync());
        Assert.Equal(role ? "Rol" : "Permiso", role ? (await model.GetTechnicalRoleAsync(seed.Role))!.Name : (await model.GetTechnicalPermissionAsync(seed.Permission))!.Name);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await model.ApplyProposedModelByInternalTaskIdAsync(task.Id);
        Assert.Equal("Inmediata", role ? (await model.GetTechnicalRoleAsync(seed.Role))!.Name : (await model.GetTechnicalPermissionAsync(seed.Permission))!.Name);
    }

    [LiveSqlServerTheory, InlineData(true, false), InlineData(false, false), InlineData(true, true), InlineData(false, true), Trait("Category", "LiveConnector")]
    public async Task RejectedTechnicalCreationKeepsCreateAuthorityAndChecksTheReservedVersion(bool role, bool mutateReservedVersion)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var (requester, approver) = await SeedGovernanceActorsAsync(db);
        var entity = role ? nameof(TechnicalRole) : nameof(TechnicalPermission);
        db.Add(TechnicalPolicy(entity, "Create", approver));
        foreach (var operation in new[] { "UpdateAttributes", "Activate" })
            db.Add(new ActionGovernancePolicy { Code = entity + operation, Name = "Edición inmediata de prueba", EntityType = entity,
                OperationType = operation, ExecutionMode = ActionExecutionModes.Immediate, Status = GovernancePolicyStatuses.Active });
        await db.SaveChangesAsync();
        var model = GovernanceService(db, requester);
        Guid id;
        Guid taskId;
        if (role)
        {
            var request = PutTechnicalRoleRequest.From((await model.GetTechnicalRoleAsync(seed.Role))!).ToSaveRequest() with { Code = "ALTA_ROL", Name = "Alta", RowVersion = null, Reason = "Crear el Rol Técnico" };
            var pending = await model.SaveTechnicalRoleAsync(null, request);
            Assert.Equal("Pending", pending.Status); id = pending.Id; taskId = pending.ModelChangeTaskId!.Value;
        }
        else
        {
            var request = PutTechnicalPermissionRequest.From((await model.GetTechnicalPermissionAsync(seed.Permission))!).ToSaveRequest() with { Code = "ALTA_PERM", Name = "Alta", RowVersion = null, Reason = "Crear el Permiso Técnico" };
            var pending = await model.SaveTechnicalPermissionAsync(null, request);
            Assert.Equal("Pending", pending.Status); id = pending.Id; taskId = pending.ModelChangeTaskId!.Value;
        }
        var decisions = new AccessChangeTaskApplicationService(db, new GovernanceActor(approver));
        Assert.Equal(UseCaseHttpStatus.Ok, (await decisions.RejectAsync(taskId, new("Corregir el alta"))).Status);
        db.ChangeTracker.Clear();
        if (role)
        {
            var pending = (await model.GetTechnicalRoleAsync(id))!;
            var reproposed = await model.SaveTechnicalRoleAsync(id, PutTechnicalRoleRequest.From(pending).ToSaveRequest() with { Name = "Alta corregida", Status = "Active", Reason = "Corregir el alta del Rol Técnico" });
            taskId = reproposed.ModelChangeTaskId!.Value; Assert.Equal("Pending", reproposed.Status);
        }
        else
        {
            var pending = (await model.GetTechnicalPermissionAsync(id))!;
            var definition = PutTechnicalPermissionRequest.From((await model.GetTechnicalPermissionAsync(seed.Permission))!).ToSaveRequest();
            var reproposed = await model.SaveTechnicalPermissionAsync(id, PutTechnicalPermissionRequest.From(pending).ToSaveRequest()
                with { Name = "Alta corregida", Status = "Active", Operations = definition.Operations, Reason = "Corregir el alta del Permiso Técnico" });
            taskId = reproposed.ModelChangeTaskId!.Value; Assert.Equal("Pending", reproposed.Status);
        }
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == taskId);
        Assert.Equal("Create", task.OperationType);
        Assert.NotNull((await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == task.Id)).ApplicationCheckpointJson);
        Assert.Equal(UseCaseHttpStatus.Ok, (await decisions.ApproveAsync(taskId, new("Alta revisada"))).Status);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        if (mutateReservedVersion)
        {
            await using (var other = fixture.CreateContext())
            {
                if (role) (await other.TechnicalRoles.SingleAsync(x => x.PublicId == id)).Description = "Cambio concurrente";
                else (await other.TechnicalPermissions.SingleAsync(x => x.PublicId == id)).Description = "Cambio concurrente";
                await other.SaveChangesAsync();
            }
            await Assert.ThrowsAsync<ResourceVersionConflictException>(() => model.ApplyProposedModelByInternalTaskIdAsync(task.Id));
            Assert.Null((await db.AccessChangeEntitySnapshots.AsNoTracking().SingleAsync(x => x.ExecutionQueueItemId == task.Id)).AppliedAt);
        }
        else
        {
            await model.ApplyProposedModelByInternalTaskIdAsync(task.Id);
            var effectiveName = role ? (await model.GetTechnicalRoleAsync(id))!.Name : (await model.GetTechnicalPermissionAsync(id))!.Name;
            Assert.Equal("Alta corregida", effectiveName);
            var version = role ? (await model.GetTechnicalRoleAsync(id))!.RowVersion : (await model.GetTechnicalPermissionAsync(id))!.RowVersion;
            await model.ApplyProposedModelByInternalTaskIdAsync(task.Id);
            Assert.Equal(version, role ? (await model.GetTechnicalRoleAsync(id))!.RowVersion : (await model.GetTechnicalPermissionAsync(id))!.RowVersion);
        }
    }

    [LiveSqlServerTheory, InlineData(true), InlineData(false), Trait("Category", "LiveConnector")]
    public async Task MixedTechnicalActivationPreparesSoDPopulationAndWaitsForEveryIndependentFlow(bool role)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        if (role) (await db.TechnicalRoles.SingleAsync()).Status = "Inactive";
        else (await db.TechnicalPermissions.SingleAsync()).Status = "Inactive";
        var (requester, approver) = await SeedGovernanceActorsAsync(db);
        var entity = role ? nameof(TechnicalRole) : nameof(TechnicalPermission);
        db.AddRange(TechnicalPolicy(entity, "UpdateAttributes", approver), TechnicalPolicy(entity, "Activate", approver));
        if (role) db.Add(TechnicalPolicy(entity, ExecutionOperationTypes.ChangeTechnicalComposition, approver));
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var model = GovernanceService(db, requester);
        Guid taskId;
        if (role)
        {
            var before = (await model.GetTechnicalRoleAsync(seed.Role))!;
            taskId = (await model.SaveTechnicalRoleAsync(seed.Role, PutTechnicalRoleRequest.From(before).ToSaveRequest()
                with { Name = "Nombre y estado", Status = "Active", TechnicalPermissionIds = [seed.Permission], Reason = "Activar y actualizar el Rol Técnico" })).ModelChangeTaskId!.Value;
        }
        else
        {
            var before = (await model.GetTechnicalPermissionAsync(seed.Permission))!;
            taskId = (await model.SaveTechnicalPermissionAsync(seed.Permission, PutTechnicalPermissionRequest.From(before).ToSaveRequest() with { Name = "Nombre y estado", Status = "Active", Reason = "Activar y actualizar el Permiso Técnico" })).ModelChangeTaskId!.Value;
        }
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == taskId);
        Assert.Equal("UpdateAttributes", task.OperationType);
        var flows = await db.ApprovalWorkflows.Where(x => x.SourceId == taskId && x.IsCurrent).OrderBy(x => x.Id).ToArrayAsync();
        Assert.Equal(role ? 3 : 2, flows.Length);
        var decisions = new AccessChangeTaskApplicationService(db, new GovernanceActor(approver));
        await decisions.ApproveAsync(taskId, new("Atributos revisados", flows[0].PublicId));
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await model.PrepareActivationPopulationCheckpointByInternalTaskIdAsync(task.Id);
        await Assert.ThrowsAsync<InvalidOperationException>(() => model.ApplyProposedModelByInternalTaskIdAsync(task.Id));
        db.ChangeTracker.Clear(); task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == taskId);
        Assert.Equal("Inactive", role ? (await model.GetTechnicalRoleAsync(seed.Role))!.Status : (await model.GetTechnicalPermissionAsync(seed.Permission))!.Status);
        task.Status = ExecutionQueueStatuses.Paused; await db.SaveChangesAsync();
        foreach (var flow in flows.Skip(1))
            Assert.Equal(UseCaseHttpStatus.Ok, (await decisions.ApproveAsync(taskId, new("Operación revisada", flow.PublicId))).Status);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await model.PrepareActivationPopulationCheckpointByInternalTaskIdAsync(task.Id);
        await new SoDActivationGuard(db).ExecuteAsync(task.Id, ct => model.ApplyProposedModelByInternalTaskIdAsync(task.Id, ct));
        var effectiveName = role ? (await model.GetTechnicalRoleAsync(seed.Role))!.Name : (await model.GetTechnicalPermissionAsync(seed.Permission))!.Name;
        Assert.Equal("Nombre y estado", effectiveName);
        Assert.Equal("Active", role ? (await model.GetTechnicalRoleAsync(seed.Role))!.Status : (await model.GetTechnicalPermissionAsync(seed.Permission))!.Status);
        Assert.Equal(flows.Length, await db.ApprovalWorkflowDecisions.CountAsync());
        if (role) Assert.Single(await db.TechnicalRolePermissions.ToArrayAsync());
        var version = role ? (await model.GetTechnicalRoleAsync(seed.Role))!.RowVersion : (await model.GetTechnicalPermissionAsync(seed.Permission))!.RowVersion;
        await model.ApplyProposedModelByInternalTaskIdAsync(task.Id);
        Assert.Equal(version, role ? (await model.GetTechnicalRoleAsync(seed.Role))!.RowVersion : (await model.GetTechnicalPermissionAsync(seed.Permission))!.RowVersion);
    }

    private static TechnicalAccessModelService GovernanceService(SataxisDbContext db, SysUser user) => new(db,
        new TechnicalAccessCatalogService(db), PartialUpdateSqlFixture.Audit(db), new AccessChangeTaskApplicationService(db, new GovernanceActor(user)), new AccessImpactPopulationQuery(db));
    private static ActionGovernancePolicy TechnicalPolicy(string entity, string operation, SysUser approver) => new()
    {
        Code = entity + operation, Name = "Aprobar " + operation,
        EntityType = ModelBusinessActionScopes.Resolve(new(entity, operation)).EntityType,
        OperationType = ModelBusinessActionScopes.Resolve(new(entity, operation)).OperationType,
        ExecutionMode = ActionExecutionModes.Governed, RequiredApprovalCount = 1, Status = GovernancePolicyStatuses.Active,
        ApprovalLevels = [new() { UserId = approver.PublicId }]
    };
    private static async Task<(SysUser Requester, SysUser Approver)> SeedGovernanceActorsAsync(SataxisDbContext db)
    {
        var role = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administrador", IsActive = true };
        var requester = new SysUser { Username = "solicitante", DisplayName = "Solicitante", Email = "solicitante@example.invalid", IsActive = true };
        var approver = new SysUser { Username = "aprobador", DisplayName = "Aprobador", Email = "aprobador@example.invalid", IsActive = true };
        db.AddRange(role, requester, approver); await db.SaveChangesAsync();
        db.AddRange(new SysUserRole { SysUserId = requester.Id, SysRoleId = role.Id }, new SysUserRole { SysUserId = approver.Id, SysRoleId = role.Id });
        await db.SaveChangesAsync(); return (requester, approver);
    }
    private sealed class GovernanceActor(SysUser user) : ICurrentSysUserService
    {
        public long? SysUserId => user.Id;
        public Guid? SysUserPublicId => user.PublicId;
        public string Username => user.Username;
        public IReadOnlyList<string> Roles => [SysRoleCodes.SuperAdministrator];
        public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba SQL aislada de Rol y Permiso";
        public string CorrelationId => "gobierno-tecnico";
        public string RequestPath => "/api/technicalaccessmodels";
        public string HttpMethod => "PATCH";
    }
}
