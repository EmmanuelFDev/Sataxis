using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class BusinessProcessGovernanceSqlTests
{

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ProcessDeletionAfterAnAppliedMixedSaveUsesItsOwnApprovedSnapshot()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db);
        var model = Service(db, data);
        await model.SaveAsync(data.Type.PublicId, Request(data, "mixed"));
        var edit = await db.ExecutionQueueItems.SingleAsync();
        await ApproveAllAsync(db, data, edit); await RunningAsync(db, edit);
        await model.ApplyByInternalTaskIdAsync(edit.Id);
        edit.Status = ExecutionQueueStatuses.Completed; await db.SaveChangesAsync();
        var original = await db.BusinessProcesses.AsNoTracking().SingleAsync();
        var lifecycle = Lifecycle(db, data);
        Assert.Equal(UseCaseHttpStatus.Created, (await lifecycle.DeleteBusinessProcessAsync(original.PublicId, operationReason: "Baja solicitada")).Status);
        var deletion = await db.ExecutionQueueItems.SingleAsync(x => x.OperationType == ExecutionOperationTypes.Delete);
        await RunningAsync(db, deletion);
        await Assert.ThrowsAsync<InvalidOperationException>(() => lifecycle.ApplyDeleteBusinessProcessByInternalIdAsync(original.Id, deletion.Id));
        Assert.False((await db.BusinessProcesses.AsNoTracking().SingleAsync()).IsDeleted);
        deletion.Status = ExecutionQueueStatuses.Paused; await db.SaveChangesAsync();
        await ApproveAllAsync(db, data, deletion); await RunningAsync(db, deletion);
        Assert.Equal(UseCaseHttpStatus.Ok, (await lifecycle.ApplyDeleteBusinessProcessByInternalIdAsync(original.Id, deletion.Id)).Status);
        await using var verify = fixture.CreateContext();
        var removed = await verify.BusinessProcesses.IgnoreQueryFilters().SingleAsync();
        Assert.True(removed.IsDeleted); Assert.Equal(original.Name, removed.Name); Assert.Equal(original.Status, removed.Status);
        Assert.Equal(2, await verify.AccessChangeEntitySnapshots.CountAsync(x => x.AppliedAt != null));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ProcessDeletionRequiresItsApprovalAndPreservesTheDefinitionOnAnIdempotentRetry()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db); var lifecycle = Lifecycle(db, data);
        Assert.Equal(UseCaseHttpStatus.Created, (await lifecycle.DeleteBusinessProcessAsync(data.Type.PublicId, operationReason: "Baja solicitada")).Status);
        var task = await db.ExecutionQueueItems.SingleAsync(); await RunningAsync(db, task);
        await Assert.ThrowsAsync<InvalidOperationException>(() => lifecycle.ApplyDeleteBusinessProcessByInternalIdAsync(data.Type.Id, task.Id));
        await ApproveAllAsync(db, data, task); await RunningAsync(db, task);
        Assert.Equal(UseCaseHttpStatus.Ok, (await lifecycle.ApplyDeleteBusinessProcessByInternalIdAsync(data.Type.Id, task.Id)).Status);
        Assert.Equal(UseCaseHttpStatus.Ok, (await lifecycle.ApplyDeleteBusinessProcessByInternalIdAsync(data.Type.Id, task.Id)).Status);
        await using var verify = fixture.CreateContext(); var saved = await verify.BusinessProcesses.IgnoreQueryFilters().SingleAsync();
        Assert.True(saved.IsDeleted); Assert.Equal("Original", saved.Name); Assert.Equal("Active", saved.Status); Assert.Equal("Conservar", saved.Description);
        Assert.NotNull((await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        Assert.Equal(1, await verify.AuditLogs.CountAsync(x => x.Action == "Delete" && x.TargetEntityType == nameof(BusinessProcess)));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ProcessDeletionRevalidatesNewDependenciesBeforeRemovingAnything()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db); var lifecycle = Lifecycle(db, data);
        await lifecycle.DeleteBusinessProcessAsync(data.Type.PublicId, operationReason: "Baja solicitada");
        var task = await db.ExecutionQueueItems.SingleAsync(); await ApproveAllAsync(db, data, task); await RunningAsync(db, task);
        var application = new BusinessApplication { Code = "APP", Name = "Nueva Aplicación" }; db.Add(application); await db.SaveChangesAsync();
        db.Add(new BusinessApplicationBusinessProcess { BusinessApplicationId = application.Id, BusinessProcessId = data.Type.Id }); await db.SaveChangesAsync();
        Assert.Equal(UseCaseHttpStatus.Conflict, (await lifecycle.ApplyDeleteBusinessProcessByInternalIdAsync(data.Type.Id, task.Id)).Status);
        await using var verify = fixture.CreateContext(); Assert.False((await verify.BusinessProcesses.SingleAsync()).IsDeleted);
        Assert.Null((await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ProcessDeletionRejectsAChangedDefinitionAfterApproval()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db); var lifecycle = Lifecycle(db, data);
        await lifecycle.DeleteBusinessProcessAsync(data.Type.PublicId, operationReason: "Baja solicitada");
        var task = await db.ExecutionQueueItems.SingleAsync(); await ApproveAllAsync(db, data, task); await RunningAsync(db, task);
        await using (var concurrent = fixture.CreateContext())
        {
            (await concurrent.BusinessProcesses.SingleAsync()).Name = "Cambio concurrente"; await concurrent.SaveChangesAsync();
        }
        await Assert.ThrowsAsync<ResourceVersionConflictException>(() => lifecycle.ApplyDeleteBusinessProcessByInternalIdAsync(data.Type.Id, task.Id));
        await using var verify = fixture.CreateContext(); Assert.Equal("Cambio concurrente", (await verify.BusinessProcesses.SingleAsync()).Name);
        Assert.Null((await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
    }

    private static FormalOrganizationLifecycleService Lifecycle(SataxisDbContext db, Seeded data)
        => new(db, PartialUpdateSqlFixture.Audit(db), new RelationshipPublicBoundaryService(db), new AccessChangeTaskApplicationService(db, new Actor(data.Requester)));

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ProcessDeletionRollsBackAuditFailureBeforeItsCheckpointAndCanBeRetried()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db); var lifecycle = Lifecycle(db, data);
        await lifecycle.DeleteBusinessProcessAsync(data.Type.PublicId, operationReason: "Baja solicitada");
        var task = await db.ExecutionQueueItems.SingleAsync(); await ApproveAllAsync(db, data, task); await RunningAsync(db, task);
        var failing = new FormalOrganizationLifecycleService(db, new FailingAudit(), new RelationshipPublicBoundaryService(db),
            new AccessChangeTaskApplicationService(db, new Actor(data.Requester)));
        await Assert.ThrowsAsync<InvalidOperationException>(() => failing.ApplyDeleteBusinessProcessByInternalIdAsync(data.Type.Id, task.Id));
        await using (var verify = fixture.CreateContext())
        {
            Assert.False((await verify.BusinessProcesses.SingleAsync()).IsDeleted);
            Assert.Null((await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        }
        Assert.Equal(UseCaseHttpStatus.Ok, (await lifecycle.ApplyDeleteBusinessProcessByInternalIdAsync(data.Type.Id, task.Id)).Status);
        await using var final = fixture.CreateContext(); Assert.True((await final.BusinessProcesses.IgnoreQueryFilters().SingleAsync()).IsDeleted);
        Assert.NotNull((await final.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
    }
}
