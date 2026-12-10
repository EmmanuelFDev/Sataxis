using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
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
    [LiveSqlServerTheory, InlineData(nameof(Position)), InlineData(nameof(LaborRole)), InlineData(nameof(OrganizationUnit)), Trait("Category", "LiveConnector")]
    public async Task FormalDeletionRequiresApprovalAndRollsBackWithItsEvidenceWhileProgressContinues(string entityType)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await using var db = fixture.CreateContext();
        var seed = await SeedAsync(db); await RemovePairsAsync(db); var (requester, approver) = await ActorsAsync(db);
        db.Add(Policy(entityType, ExecutionOperationTypes.Delete, approver)); await db.SaveChangesAsync();
        var entity = await DeletionEntityAsync(db, seed, entityType);
        var service = Deletions(db, new Actor(requester)); Assert.Equal(UseCaseHttpStatus.Created, (await RequestDeletionAsync(service, entity)).Status);
        var task = await db.ExecutionQueueItems.SingleAsync(); await RunAsync(db, task);
        await Assert.ThrowsAsync<InvalidOperationException>(() => ApplyDeletionAsync(service, entity, task.Id));
        db.ChangeTracker.Clear(); task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Paused; await db.SaveChangesAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await new AccessChangeTaskApplicationService(db, new Actor(approver)).ApproveAsync(task.PublicId, new("Baja aprobada"))).Status);
        task = await db.ExecutionQueueItems.SingleAsync(); await RunAsync(db, task);
        var flows = JsonSerializer.Serialize(await db.ApprovalWorkflows.AsNoTracking().ToArrayAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(() => ApplyDeletionAsync(Deletions(db, audit: new FailingAudit()), entity, task.Id));
        db.ChangeTracker.Clear(); Assert.False((await DeletionEntityAsync(db, seed, entityType)).IsDeleted);
        Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        Assert.False(await db.NotificationOccurrences.AnyAsync(notice => notice.SourceType == "Catalog"));
        var duration = System.Diagnostics.Stopwatch.StartNew();
        await SataxisEfTransaction.ExecuteAsync(db, async ct =>
        {
            var result = await ApplyDeletionAsync(Deletions(db), entity, task.Id, ct); Assert.Equal(UseCaseHttpStatus.Ok, result.Status);
            await AssertProgressAsync(fixture, task.Id);
        }, isolationLevel: IsolationLevel.Serializable);
        output.WriteLine($"Baja de {entityType} con heartbeat y progreso antes del commit: {duration.Elapsed.TotalMilliseconds:F0} ms.");
        db.ChangeTracker.Clear(); Assert.True((await DeletionEntityAsync(db, seed, entityType)).IsDeleted);
        var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync(); Assert.NotNull(snapshot.AppliedAt);
        var auditCount = await db.AuditLogs.CountAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await ApplyDeletionAsync(Deletions(db), entity, task.Id)).Status);
        Assert.Equal(auditCount, await db.AuditLogs.CountAsync());
        Assert.False(await db.NotificationOccurrences.AnyAsync(notice => notice.SourceType == "Catalog"));
        await new ExecutionQueueService(db).CompleteOwnedByInternalIdAsync(task.Id, "worker-posicion", new(true));
        var fact = Assert.Single(await db.NotificationOccurrences.Where(notice => notice.SourceType == "Catalog").ToArrayAsync());
        Assert.Equal("ProcessResult", fact.Kind); Assert.Equal(entity.PublicId, fact.ResourceId); Assert.Equal(task.PublicId, fact.SourceId);
        Assert.Equal(flows, JsonSerializer.Serialize(await db.ApprovalWorkflows.AsNoTracking().ToArrayAsync()));
        if (entityType == nameof(Position))
        {
            var link = await db.PositionLaborRoles.IgnoreQueryFilters().SingleAsync(); Assert.True(link.IsDeleted);
            Assert.Equal(seed.Roles[0].Id, link.LaborRoleId);
        }
        if (entityType == nameof(LaborRole))
            Assert.True(await db.LaborRoleTechnicalPermissionRequirements.IgnoreQueryFilters().AnyAsync(x => x.LaborRoleId == entity.Id && !x.IsDeleted));
    }

    [LiveSqlServerTheory, InlineData(nameof(Position), false), InlineData(nameof(Position), true),
        InlineData(nameof(LaborRole), false), InlineData(nameof(LaborRole), true), InlineData(nameof(OrganizationUnit), false), InlineData(nameof(OrganizationUnit), true), Trait("Category", "LiveConnector")]
    public async Task FormalDeletionRejectsChangedVersionOrUnrelatedWorkerCommand(string entityType, bool changedCommand)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await using var db = fixture.CreateContext();
        var seed = await SeedAsync(db); await RemovePairsAsync(db); var entity = await DeletionEntityAsync(db, seed, entityType);
        Assert.Equal(UseCaseHttpStatus.Created, (await RequestDeletionAsync(Deletions(db), entity)).Status);
        var task = await db.ExecutionQueueItems.SingleAsync(); await RunAsync(db, task);
        if (changedCommand) task.JobType = ExecutionQueueTypes.AccessModelReconciliation;
        else
        {
            await using var other = fixture.CreateContext();
            if (entityType == nameof(Position)) (await other.Positions.SingleAsync()).Description = "Edición concurrente";
            else if (entityType == nameof(LaborRole)) (await other.LaborRoles.SingleAsync(x => x.Id == entity.Id)).Description = "Edición concurrente";
            else (await other.OrganizationUnits.SingleAsync(x => x.Id == entity.Id)).Description = "Edición concurrente";
            await other.SaveChangesAsync();
        }
        await db.SaveChangesAsync();
        if (entityType == nameof(OrganizationUnit) && changedCommand)
            Assert.Equal(UseCaseHttpStatus.Conflict, (await ApplyDeletionAsync(Deletions(db), entity, task.Id)).Status);
        else await Assert.ThrowsAnyAsync<InvalidOperationException>(() => ApplyDeletionAsync(Deletions(db), entity, task.Id));
        db.ChangeTracker.Clear(); Assert.False((await DeletionEntityAsync(db, seed, entityType)).IsDeleted);
        Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
    }

    public static IEnumerable<object[]> FormalDeletionPendingCases() =>
        from entity in new[] { nameof(Position), nameof(LaborRole), nameof(OrganizationUnit), nameof(OrganizationUnitType), nameof(BusinessProcess), nameof(CostCenter) }
        from mode in ActionExecutionModes.All
        from status in new[] { ExecutionQueueStatuses.Paused, ExecutionQueueStatuses.Failed }
        select new object[] { entity, mode, status };

    [LiveSqlServerTheory, MemberData(nameof(FormalDeletionPendingCases)), Trait("Category", "LiveConnector")]
    public async Task FormalDeletionDoesNotBypassAPreviousPendingCommand(string entityType, string mode, string status)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await using var db = fixture.CreateContext();
        var seed = await SeedAsync(db); await RemovePairsAsync(db);
        PublicEntity? independent = entityType switch
        {
            nameof(OrganizationUnitType) => new OrganizationUnitType { Code = "LIBRE", Name = "Tipo sin dependencias", Status = "Active" },
            nameof(BusinessProcess) => new BusinessProcess { Code = "LIBRE", Name = "Proceso sin dependencias", Status = "Active" },
            nameof(CostCenter) => new CostCenter { Code = "LIBRE", Name = "Centro sin dependencias", Status = "Active" },
            _ => null
        };
        if (independent is not null) { db.Add(independent); await db.SaveChangesAsync(); }
        var entity = independent ?? await DeletionEntityAsync(db, seed, entityType);
        Assert.Equal(UseCaseHttpStatus.Created, (await RequestDeletionAsync(Deletions(db), entity)).Status);
        var originalTask = await db.ExecutionQueueItems.SingleAsync(); originalTask.Status = status;
        db.Add(new ActionGovernancePolicy { Code = "BAJA", Name = "Modo de baja bajo prueba", EntityType = entityType,
            OperationType = ExecutionOperationTypes.Delete, ExecutionMode = mode, Status = GovernancePolicyStatuses.Active });
        await db.SaveChangesAsync();
        Assert.Equal(UseCaseHttpStatus.Conflict, (await RequestDeletionAsync(Deletions(db), entity)).Status);
        await db.Entry(entity).ReloadAsync(); Assert.False(entity.IsDeleted);
        Assert.Single(await db.ExecutionQueueItems.ToArrayAsync());
        Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
    }

    private static FormalOrganizationLifecycleService Deletions(SataxisDbContext db, ICurrentSysUserService? actor = null, SATAxis.Application.Abstractions.IAuditWriter? audit = null)
        => new(db, audit ?? PartialUpdateSqlFixture.Audit(db), new RelationshipPublicBoundaryService(db),
            new AccessChangeTaskApplicationService(db, actor ?? PartialUpdateSqlFixture.CurrentUser()));
    private static Task<UseCaseResponse> RequestDeletionAsync(FormalOrganizationLifecycleService service, PublicEntity entity)
        => entity switch { Position => service.DeletePositionAsync(entity.PublicId, operationReason: "Baja solicitada"), LaborRole => service.DeleteLaborRoleAsync(entity.PublicId, operationReason: "Baja solicitada"),
            OrganizationUnit => service.DeleteOrganizationUnitAsync(entity.PublicId, operationReason: "Baja solicitada"),
            OrganizationUnitType => service.DeleteOrganizationUnitTypeAsync(entity.PublicId, operationReason: "Baja solicitada"),
            BusinessProcess => service.DeleteBusinessProcessAsync(entity.PublicId, operationReason: "Baja solicitada"),
            CostCenter => service.DeleteCostCenterAsync(entity.PublicId, operationReason: "Baja solicitada"),
            _ => throw new InvalidOperationException("Entidad de prueba no admitida.") };
    private static Task<UseCaseResponse> ApplyDeletionAsync(FormalOrganizationLifecycleService service, PublicEntity entity, long taskId, CancellationToken ct = default)
        => entity switch { Position => service.ApplyDeletePositionByInternalIdAsync(entity.Id, taskId, ct), LaborRole => service.ApplyDeleteLaborRoleByInternalIdAsync(entity.Id, taskId, ct),
            OrganizationUnit => service.ApplyDeleteOrganizationUnitByInternalIdAsync(entity.Id, taskId, ct), _ => throw new InvalidOperationException("Entidad de prueba no admitida.") };
    private static async Task<PublicEntity> DeletionEntityAsync(SataxisDbContext db, Seed seed, string entityType)
        => entityType switch { nameof(Position) => await db.Positions.IgnoreQueryFilters().SingleAsync(x => x.Id == seed.Position.Id),
            nameof(LaborRole) => await db.LaborRoles.IgnoreQueryFilters().SingleAsync(x => x.Id == seed.Roles[1].Id),
            nameof(OrganizationUnit) => await db.OrganizationUnits.IgnoreQueryFilters().SingleAsync(x => x.Id == seed.Pairs[0].OrganizationUnitId),
            _ => throw new InvalidOperationException("Entidad de prueba no admitida.") };
    private static async Task RemovePairsAsync(SataxisDbContext db)
    {
        db.OrganizationUnitPositionLaborRoles.RemoveRange(await db.OrganizationUnitPositionLaborRoles.ToArrayAsync());
        db.OrganizationUnitPositions.RemoveRange(await db.OrganizationUnitPositions.ToArrayAsync());
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
    }
}
