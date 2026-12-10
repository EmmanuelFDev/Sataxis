using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class PositionModelApplicationSqlTests
{
    public static IEnumerable<object[]> FormalCatalogAuthorities() =>
        from kind in new[] { nameof(OrganizationUnitType), nameof(BusinessProcess), nameof(CostCenter) }
        from change in new[] { "Version", "Job", "Before", "After", "Evidence" } select new object[] { kind, change };

    [LiveSqlServerTheory, MemberData(nameof(FormalCatalogAuthorities)), Trait("Category", "LiveConnector")]
    public async Task FormalCatalogDeletionRejectsChangedAuthorityWithoutDeletingAnything(string kind, string change)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await using var db = fixture.CreateContext();
        var entity = await NewFormalCatalogAsync(db, kind); await CatalogDeleteAsync(Deletions(db), entity);
        var task = await db.ExecutionQueueItems.SingleAsync(); await RunAsync(db, task);
        var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync();
        switch (change)
        {
            case "Version": db.Entry(entity).Property(nameof(PublicEntity.UpdatedAt)).CurrentValue = DateTimeOffset.UtcNow; break;
            case "Job": task.JobType = ExecutionQueueTypes.AccessModelReconciliation; break;
            case "Before": snapshot.BeforeJson = "{}"; break;
            case "After": snapshot.AfterJson = "{}"; break;
            case "Evidence": snapshot.ApplicationCheckpointJson = null; break;
        }
        await db.SaveChangesAsync();
        await Assert.ThrowsAnyAsync<InvalidOperationException>(() => CatalogApplyDeleteAsync(Deletions(db), entity, task.Id));
        db.ChangeTracker.Clear(); Assert.False(await CatalogDeletedAsync(db, entity));
        Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
    }

    [LiveSqlServerTheory, InlineData(nameof(OrganizationUnitType)), InlineData(nameof(BusinessProcess)), InlineData(nameof(CostCenter)), Trait("Category", "LiveConnector")]
    public async Task FormalCatalogDeletionWaitsForApprovalRollsBackAndAllowsProgress(string kind)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await using var db = fixture.CreateContext();
        var entity = await NewFormalCatalogAsync(db, kind); var (requester, approver) = await ActorsAsync(db);
        db.Add(Policy(kind, ExecutionOperationTypes.Delete, approver)); await db.SaveChangesAsync();
        await CatalogDeleteAsync(Deletions(db, actor: new Actor(requester)), entity);
        var task = await db.ExecutionQueueItems.SingleAsync(); await RunAsync(db, task);
        await Assert.ThrowsAsync<InvalidOperationException>(() => CatalogApplyDeleteAsync(Deletions(db), entity, task.Id));
        db.ChangeTracker.Clear(); task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Paused; await db.SaveChangesAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await new AccessChangeTaskApplicationService(db, new Actor(approver)).ApproveAsync(task.PublicId, new("Baja aprobada"))).Status);
        task = await db.ExecutionQueueItems.SingleAsync(); await RunAsync(db, task);
        await Assert.ThrowsAsync<InvalidOperationException>(() => CatalogApplyDeleteAsync(Deletions(db, audit: new FailingAudit()), entity, task.Id));
        db.ChangeTracker.Clear(); Assert.False(await CatalogDeletedAsync(db, entity)); Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        var duration = System.Diagnostics.Stopwatch.StartNew();
        await SataxisEfTransaction.ExecuteAsync(db, async ct =>
        {
            Assert.Equal(UseCaseHttpStatus.Ok, (await CatalogApplyDeleteAsync(Deletions(db), entity, task.Id)).Status);
            await AssertProgressAsync(fixture, task.Id); return true;
        }, isolationLevel: IsolationLevel.Serializable);
        output.WriteLine($"Baja de catálogo {kind} con heartbeat/progreso antes del commit: {duration.Elapsed.TotalMilliseconds:F0} ms.");
        db.ChangeTracker.Clear(); Assert.True(await CatalogDeletedAsync(db, entity));
        var applied = (await db.AccessChangeEntitySnapshots.SingleAsync()).ApplicationCheckpointJson;
        Assert.Equal(UseCaseHttpStatus.Ok, (await CatalogApplyDeleteAsync(Deletions(db), entity, task.Id)).Status);
        Assert.Equal(applied, (await db.AccessChangeEntitySnapshots.SingleAsync()).ApplicationCheckpointJson);
        Assert.Single(await db.ApprovalWorkflows.Where(x => x.Status == "Approved").ToArrayAsync());
    }

    [LiveSqlServerTheory, InlineData(nameof(OrganizationUnitType)), InlineData(nameof(BusinessProcess)), InlineData(nameof(CostCenter)), Trait("Category", "LiveConnector")]
    public async Task ImmediateCatalogDeletionCannotSkipAnEarlierPendingCommand(string kind)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await using var db = fixture.CreateContext();
        var entity = await NewFormalCatalogAsync(db, kind); await CatalogDeleteAsync(Deletions(db), entity);
        db.Add(new ActionGovernancePolicy { Code = "INMEDIATA", Name = "Baja inmediata", EntityType = kind, OperationType = ExecutionOperationTypes.Delete,
            ExecutionMode = ActionExecutionModes.Immediate, Status = GovernancePolicyStatuses.Active }); await db.SaveChangesAsync();
        Assert.Equal(UseCaseHttpStatus.Conflict, (await CatalogDeleteAsync(Deletions(db), entity)).Status);
        Assert.False(await CatalogDeletedAsync(db, entity)); Assert.Single(await db.ExecutionQueueItems.ToArrayAsync());
    }

    private static async Task<PublicEntity> NewFormalCatalogAsync(SataxisDbContext db, string kind)
    {
        PublicEntity entity = kind switch { nameof(OrganizationUnitType) => new OrganizationUnitType { Code = "CAT", Name = "Tipo" },
            nameof(BusinessProcess) => new BusinessProcess { Code = "CAT", Name = "Proceso" }, nameof(CostCenter) => new CostCenter { Code = "CAT", Name = "Centro" },
            _ => throw new InvalidOperationException("Catálogo de prueba inválido.") };
        db.Add(entity); await db.SaveChangesAsync(); return entity;
    }
    private static Task<UseCaseResponse> CatalogDeleteAsync(FormalOrganizationLifecycleService service, PublicEntity entity) => entity switch
    {
        OrganizationUnitType => service.DeleteOrganizationUnitTypeAsync(entity.PublicId, operationReason: "Baja solicitada"), BusinessProcess => service.DeleteBusinessProcessAsync(entity.PublicId, operationReason: "Baja solicitada"),
        CostCenter => service.DeleteCostCenterAsync(entity.PublicId, operationReason: "Baja solicitada"), _ => throw new InvalidOperationException("Catálogo de prueba inválido.")
    };
    private static Task<UseCaseResponse> CatalogApplyDeleteAsync(FormalOrganizationLifecycleService service, PublicEntity entity, long taskId) => entity switch
    {
        OrganizationUnitType => service.ApplyDeleteOrganizationUnitTypeByInternalIdAsync(entity.Id, taskId), BusinessProcess => service.ApplyDeleteBusinessProcessByInternalIdAsync(entity.Id, taskId),
        CostCenter => service.ApplyDeleteCostCenterByInternalIdAsync(entity.Id, taskId), _ => throw new InvalidOperationException("Catálogo de prueba inválido.")
    };
    private static Task<bool> CatalogDeletedAsync(SataxisDbContext db, PublicEntity entity) => entity switch
    {
        OrganizationUnitType => db.OrganizationUnitTypes.IgnoreQueryFilters().Where(x => x.Id == entity.Id).Select(x => x.IsDeleted).SingleAsync(),
        BusinessProcess => db.BusinessProcesses.IgnoreQueryFilters().Where(x => x.Id == entity.Id).Select(x => x.IsDeleted).SingleAsync(),
        _ => db.CostCenters.IgnoreQueryFilters().Where(x => x.Id == entity.Id).Select(x => x.IsDeleted).SingleAsync()
    };
}
