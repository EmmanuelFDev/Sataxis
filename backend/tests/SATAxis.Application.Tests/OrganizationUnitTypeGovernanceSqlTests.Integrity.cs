using System.Data;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class OrganizationUnitTypeGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task TypeApplicationAllowsItsHeartbeatAndProgressBeforeTheBusinessCommit()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        Seeded data; long taskId; const string worker = "Worker de Tipos de Unidad";
        await using (var setup = fixture.CreateContext())
        {
            data = await SeedAsync(setup, false); await Service(setup, data).SaveAsync(data.Type.PublicId, Request(data, "name"));
            var task = await setup.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Running;
            task.LockedByWorkerName = worker; task.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10); await setup.SaveChangesAsync(); taskId = task.Id;
        }
        await using var business = fixture.CreateContext();
        await SataxisEfTransaction.ExecuteAsync(business, async ct =>
        {
            await Service(business, data).ApplyByInternalTaskIdAsync(taskId, ct);
            await using var runtime = fixture.CreateContext(); var queue = new ExecutionQueueService(runtime);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await queue.HeartbeatByInternalIdAsync(taskId, worker, TimeSpan.FromMinutes(10), deadline.Token);
            Assert.Equal(80, (await queue.UpdateOwnedProgressByInternalIdAsync(taskId, worker, TimeSpan.FromMinutes(10),
                new(80, 1, 1, "Tipo aplicado"), deadline.Token))!.ProgressPercent);
        }, isolationLevel: IsolationLevel.Serializable);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task TypeRegistrationAllowsTheParentHeartbeatBeforeTheBusinessCommit()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        Seeded data; long parentId; const string worker = "Worker de registro";
        await using (var setup = fixture.CreateContext())
        {
            data = await SeedAsync(setup, false);
            var parent = new ExecutionQueueItem { JobType = ExecutionQueueTypes.CertificationCampaign, EntityType = nameof(CertificationCampaignRun),
                EntityId = 1, Status = ExecutionQueueStatuses.Running, LockedByWorkerName = worker, LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10) };
            setup.Add(parent); await setup.SaveChangesAsync(); parentId = parent.Id;
        }
        await using var business = fixture.CreateContext();
        await SataxisEfTransaction.ExecuteAsync(business, async ct =>
        {
            await Service(business, data).SaveAsync(data.Type.PublicId, Request(data, "description"), ct);
            await using var runtime = fixture.CreateContext(); var queue = new ExecutionQueueService(runtime);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await queue.HeartbeatByInternalIdAsync(parentId, worker, TimeSpan.FromMinutes(10), deadline.Token);
            Assert.Equal(40, (await queue.UpdateOwnedProgressByInternalIdAsync(parentId, worker, TimeSpan.FromMinutes(10),
                new(40, 1, 1, "Propuesta registrada"), deadline.Token))!.ProgressPercent);
        }, isolationLevel: IsolationLevel.Serializable);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task TypeAndCompanyVersionsCannotChangeAfterApproval()
    {
        foreach (var changeCompany in new[] { false, true })
        {
            await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
            await using var db = fixture.CreateContext(); var data = await SeedAsync(db);
            var model = Service(db, data); await model.SaveAsync(data.Type.PublicId, Request(data, "companyId"));
            var task = await db.ExecutionQueueItems.SingleAsync(); await ApproveAllAsync(db, data, task); await RunningAsync(db, task);
            await using (var concurrent = fixture.CreateContext())
            {
                if (changeCompany) (await concurrent.Companies.SingleAsync(x => x.Id == data.Company.Id)).Name = "Empresa modificada";
                else (await concurrent.OrganizationUnitTypes.SingleAsync()).Description = "Cambio concurrente";
                await concurrent.SaveChangesAsync();
            }
            await Assert.ThrowsAsync<ResourceVersionConflictException>(() => model.ApplyByInternalTaskIdAsync(task.Id));
            await using var verify = fixture.CreateContext(); Assert.Null((await verify.OrganizationUnitTypes.SingleAsync()).CompanyId);
            Assert.Null((await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task MovingTypeCompanyRevalidatesTheUnitsWithoutMovingThem()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db);
        var unit = new OrganizationUnit { Code = "UNI", Name = "Unidad", OrganizationUnitTypeId = data.Type.Id, CompanyId = null };
        db.Add(unit); await db.SaveChangesAsync(); var model = Service(db, data);
        await Assert.ThrowsAsync<InvalidOperationException>(() => model.SaveAsync(data.Type.PublicId, Request(data, "companyId")));
        unit = await db.OrganizationUnits.SingleAsync(); unit.CompanyId = data.Company.Id; await db.SaveChangesAsync();
        await model.SaveAsync(data.Type.PublicId, Request(data, "companyId"));
        var task = await db.ExecutionQueueItems.SingleAsync(); await ApproveAllAsync(db, data, task); await RunningAsync(db, task);
        await using (var concurrent = fixture.CreateContext())
        {
            (await concurrent.OrganizationUnits.SingleAsync()).CompanyId = null; await concurrent.SaveChangesAsync();
        }
        await Assert.ThrowsAsync<InvalidOperationException>(() => model.ApplyByInternalTaskIdAsync(task.Id));
        await using var verify = fixture.CreateContext(); Assert.Null((await verify.OrganizationUnits.SingleAsync()).CompanyId);
        Assert.Null((await verify.OrganizationUnitTypes.SingleAsync()).CompanyId); Assert.Null((await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task TypeNoOpCreatesNoTaskAndPendingSaveBlocksOtherSavesAndDeletion()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db); var model = Service(db, data);
        var noOp = Assert.IsType<OrganizationUnitTypeResponse>((await model.SaveAsync(data.Type.PublicId, Request(data, "unchanged"))).Value);
        Assert.Null(noOp.GovernedTask); Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
        await model.SaveAsync(data.Type.PublicId, Request(data, "name"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => model.SaveAsync(data.Type.PublicId, Request(data, "description")));
        var lifecycle = new FormalOrganizationLifecycleService(db, PartialUpdateSqlFixture.Audit(db), new RelationshipPublicBoundaryService(db),
            new AccessChangeTaskApplicationService(db, new Actor(data.Requester)));
        Assert.Equal(UseCaseHttpStatus.Conflict, (await lifecycle.DeleteOrganizationUnitTypeAsync(data.Type.PublicId, operationReason: "Baja solicitada")).Status);
        Assert.Single(await db.ExecutionQueueItems.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task TypeAuditFailureRollsBackItsModelAndCheckpointAndAllowsRetry()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db); var model = Service(db, data);
        await model.SaveAsync(data.Type.PublicId, Request(data, "name")); var task = await db.ExecutionQueueItems.SingleAsync();
        await ApproveAllAsync(db, data, task); await RunningAsync(db, task);
        var auditCount = await db.AuditLogs.CountAsync(); var version = data.Type.RowVersion.ToArray();
        await Assert.ThrowsAsync<InvalidOperationException>(() => Service(db, data, new FailingAudit()).ApplyByInternalTaskIdAsync(task.Id));
        await using (var verify = fixture.CreateContext())
        {
            var unchanged = await verify.OrganizationUnitTypes.SingleAsync(); Assert.Equal("Original", unchanged.Name); Assert.Equal(version, unchanged.RowVersion);
            Assert.Null((await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt); Assert.Equal(auditCount, await verify.AuditLogs.CountAsync());
        }
        await model.ApplyByInternalTaskIdAsync(task.Id);
        await using var final = fixture.CreateContext(); Assert.Equal("Nuevo", (await final.OrganizationUnitTypes.SingleAsync()).Name);
        Assert.NotNull((await final.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
    }

    private sealed class FailingAudit : IAuditWriter
    {
        public Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId, object? oldValues = null, object? newValues = null,
            string result = "Success", string justification = "", CancellationToken cancellationToken = default, string? module = null, string? category = null,
            string? severity = null, string? eventType = null, string? message = null, string? errorCode = null, string? source = null,
            Guid? sysUserPublicIdOverride = null, string? usernameOverride = null) => throw new InvalidOperationException("Fallo de auditoría de prueba.");
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task TypeCreationAuditFailureDoesNotLeaveADraftOrTask()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Service(db, data, new FailingAudit())
            .CreateAsync(new(null, "ALTA", "Alta", "", "Active", "Alta solicitada")));
        await using var verify = fixture.CreateContext(); Assert.Single(await verify.OrganizationUnitTypes.ToArrayAsync());
        Assert.Empty(await verify.ExecutionQueueItems.ToArrayAsync()); Assert.Empty(await verify.AccessChangeEntitySnapshots.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task DirectModelChangeTypeMixedPoliciesNeverPersistOnePartOfTheSave()
    {
        foreach (var governedState in new[] { false, true })
        {
            await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
            await using var db = fixture.CreateContext(); var data = await SeedAsync(db);
            var attributes = await db.ActionGovernancePolicies.SingleAsync(x => x.OperationType == ExecutionOperationTypes.UpdateAttributes);
            attributes.ExecutionMode = ActionExecutionModes.Immediate; attributes.RequiredApprovalCount = 0; attributes.ApprovalLevels = [];
            if (!governedState)
            {
                var status = await db.ActionGovernancePolicies.SingleAsync(x => x.OperationType == ExecutionOperationTypes.Deactivate);
                status.ExecutionMode = ActionExecutionModes.Immediate; status.RequiredApprovalCount = 0; status.ApprovalLevels = [];
            }
            await db.SaveChangesAsync(); var model = Service(db, data);
            var response = Assert.IsType<OrganizationUnitTypeResponse>((await model.SaveLocalAsync(data.Type.PublicId, Request(data, "mixed"), Guid.NewGuid(), default)).Value);
            if (governedState)
            {
                Assert.NotNull(response.GovernedTask); Assert.Equal("Original", response.Name); Assert.Equal("Active", response.Status);
                Assert.Equal("PendingApproval", response.GovernedTask.ApplicationStatus);
                var flow = Assert.Single(await db.ApprovalWorkflows.ToArrayAsync());
                var decision = await new AccessChangeTaskApplicationService(db, new Actor(data.Approver), audit: PartialUpdateSqlFixture.Audit(db))
                    .ApproveAsync(response.GovernedTask.Id, new("Revisado", flow.PublicId));
                Assert.Equal("Applied", Assert.IsType<AccessChangeTaskDto>(decision.Value).ApplicationStatus);
            }
            else Assert.Equal("Applied", response.GovernedTask!.ApplicationStatus);
            Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
            await using var verify = fixture.CreateContext(); var saved = await verify.OrganizationUnitTypes.SingleAsync();
            Assert.Equal("Nuevo", saved.Name); Assert.Equal("Inactive", saved.Status);
        }
    }
}
