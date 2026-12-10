using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Application.Positions;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed partial class TestDataScenarioIntegrationTests
{
    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public Task PositionModelRegistersOnlyEffectiveChangesAtomicallyWithHistoricalPopulationSql()
    {
        return WithAccessImpactSqlFixtureAsync(async fixture =>
        {
            await fixture.TestData.LoadAsync("Validar la causa de cambio de Posición y su población histórica");
            var db = fixture.Db;
            var admin = await db.SysUsers.SingleAsync(x => x.Username == "admin");
            var actor = new TestCurrentSysUserService { SysUserPublicId = admin.PublicId };
            var population = new AccessImpactPopulationQuery(db);
            var service = new PositionLaborRoleModelService(db, new NullAuditWriter(),
                new AccessChangeTaskApplicationService(db, actor), population, null!);
            async Task ExecutePositionTaskAsync(Guid taskPublicId)
            {
                db.ChangeTracker.Clear();
                var taskToRun = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == taskPublicId);
                taskToRun.Status = ExecutionQueueStatuses.Running;
                taskToRun.LockedByWorkerName = "position-model-sql-worker";
                taskToRun.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10);
                await db.SaveChangesAsync();
                db.ChangeTracker.Clear();
                var queue = new ExecutionQueueService(db);
                var options = new DbContextOptionsBuilder<SataxisDbContext>()
                    .UseSqlServer(db.Database.GetConnectionString(), sql => sql.CommandTimeout(120)
                        .MigrationsHistoryTable("__EFMigrationsHistory", SataxisDbContext.DefaultSchema)).Options;
                await using var services = CreateReconciliationRuntimeServices(options);
                await using var runtime = CreateReconciliationRuntime(services, taskToRun.Id, taskToRun.LockedByWorkerName);
                var handler = new AccessImpactQueueJobHandler(
                    null!, population, null!, null!, null!, null!, null!,
                    executionQueue: queue,
                    positionModels: service);
                var context = new ExecutionQueueJobContext(
                    (await queue.GetByInternalIdAsync(taskToRun.Id))!,
                    QueuePayload.Parse(taskToRun.PayloadJson),
                    runtime);
                await handler.HandleAsync(context, default);
                db.ChangeTracker.Clear();
                taskToRun = await db.ExecutionQueueItems.SingleAsync(x => x.Id == taskToRun.Id);
                taskToRun.Status = ExecutionQueueStatuses.Completed;
                taskToRun.FinishedAt = DateTimeOffset.UtcNow;
                await db.SaveChangesAsync();
                db.ChangeTracker.Clear();
            }
            var position = await db.Positions.FirstAsync(x => db.OrganizationUnitPositions.Any(pair =>
                pair.PositionId == x.Id && db.PersonOrganizationalAssignments.Any(a => a.OrganizationUnitPositionId == pair.Id)));
            var model = (await service.GetAsync(position.PublicId))!;
            var addition = await db.LaborRoles.FirstAsync(x => x.Status == "Active"
                && !db.PositionLaborRoles.Any(link => !link.IsDeleted && link.PositionId == position.Id && link.LaborRoleId == x.Id));
            var request = new SavePositionLaborRoleModelRequest(model.Code, model.Name, model.Description,
                model.Criticality, model.Status, model.LaborRoles.Select(x => x.Id).Append(addition.PublicId).ToArray(),
                model.RowVersion, "Agregar una fuente formal y registrar su impacto");
            var historical = await db.PersonOrganizationalAssignments.FirstAsync(a =>
                db.OrganizationUnitPositions.Any(pair => pair.Id == a.OrganizationUnitPositionId && pair.PositionId == position.Id));
            historical.ValidTo = DateTimeOffset.UtcNow.AddHours(-1);
            await db.SaveChangesAsync();
            var expectedPeople = (await population.GetForPositionChangeByInternalIdAsync(position.Id))!.PersonIds;
            Assert.Contains(historical.PersonId, expectedPeople);

            await using (var failingDb = CreateTriggerFailureDatabase(db))
            {
                var failing = new PositionLaborRoleModelService(failingDb, new NullAuditWriter(),
                    new AccessChangeTaskApplicationService(failingDb, actor), new AccessImpactPopulationQuery(failingDb), null!);
                await Assert.ThrowsAsync<InvalidOperationException>(() => failing.SaveAsync(position.PublicId, request));
            }
            db.ChangeTracker.Clear();
            Assert.False(await db.PositionLaborRoles.AnyAsync(x => x.PositionId == position.Id && x.LaborRoleId == addition.Id));
            Assert.False(await db.ExecutionQueueItems.AnyAsync(x => x.EntityType == nameof(Position) && x.EntityId == position.Id));

            var changed = await service.SaveAsync(position.PublicId, request);
            Assert.DoesNotContain(changed.LaborRoles, x => x.Id == addition.PublicId);
            Assert.NotNull(changed.ReconciliationTaskId);
            db.ChangeTracker.Clear();
            var task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == changed.ReconciliationTaskId);
            Assert.Equal(ExecutionQueueTypes.PositionModelApplication, task.JobType);
            using var payload = JsonDocument.Parse(task.PayloadJson);
            Assert.Equal(expectedPeople, payload.RootElement.GetProperty("personIds").EnumerateArray().Select(x => x.GetInt64()));
            Assert.False(payload.RootElement.TryGetProperty("requiresApproval", out _));
            Assert.Equal(changed.ReconciliationTaskId, (await service.GetAsync(position.PublicId))!.ReconciliationTaskId);

            await ExecutePositionTaskAsync(changed.ReconciliationTaskId!.Value);
            var applied = (await service.GetAsync(position.PublicId))!;
            Assert.Contains(applied.LaborRoles, x => x.Id == addition.PublicId);

            var same = await service.SaveAsync(position.PublicId, request with { RowVersion = applied.RowVersion });
            var metadata = await service.SaveAsync(position.PublicId,
                request with { RowVersion = same.RowVersion, Description = "Metadato sin impacto de acceso" });
            Assert.NotEqual("Metadato sin impacto de acceso", metadata.Description);
            Assert.NotNull(metadata.ReconciliationTaskId);
            db.ChangeTracker.Clear();
            Assert.Equal(2, await db.ExecutionQueueItems.CountAsync(x => x.EntityType == nameof(Position) && x.EntityId == position.Id));
            var metadataTask = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == metadata.ReconciliationTaskId);
            Assert.Equal(ExecutionOperationTypes.UpdateAttributes, metadataTask.OperationType);
            using var metadataPayload = JsonDocument.Parse(metadataTask.PayloadJson);
            Assert.Empty(metadataPayload.RootElement.GetProperty("personIds").EnumerateArray());
            await ExecutePositionTaskAsync(metadata.ReconciliationTaskId.Value);
            metadata = (await service.GetAsync(position.PublicId))!;
            Assert.Equal("Metadato sin impacto de acceso", metadata.Description);
            var inactive = await service.SaveAsync(position.PublicId,
                request with { RowVersion = metadata.RowVersion, Description = metadata.Description, Status = "Inactive" });
            Assert.Equal("Active", inactive.Status);
            Assert.NotEqual(changed.ReconciliationTaskId, inactive.ReconciliationTaskId);
            db.ChangeTracker.Clear();
            Assert.Equal(ExecutionOperationTypes.Deactivate,
                await db.ExecutionQueueItems.Where(x => x.PublicId == inactive.ReconciliationTaskId)
                    .Select(x => x.OperationType).SingleAsync());
            await ExecutePositionTaskAsync(inactive.ReconciliationTaskId!.Value);
            Assert.Equal("Inactive", (await service.GetAsync(position.PublicId))!.Status);

            var empty = await service.SaveAsync(null, new SavePositionLaborRoleModelRequest(
                "TRIGGER-EMPTY-POSITION", "Posición sin población", null, "Medium", "Active", [], null, null));
            Assert.Equal("Pending", empty.Status);
            Assert.NotNull(empty.ReconciliationTaskId);
            await ExecutePositionTaskAsync(empty.ReconciliationTaskId!.Value);
            var emptyApplied = (await service.GetAsync(empty.Id))!;
            Assert.Equal("Active", emptyApplied.Status);
            var emptyChanged = await service.SaveAsync(empty.Id, new SavePositionLaborRoleModelRequest(
                emptyApplied.Code, emptyApplied.Name, emptyApplied.Description, emptyApplied.Criticality,
                "Inactive", [], emptyApplied.RowVersion, "Cambio sin población"));
            Assert.NotNull(emptyChanged.ReconciliationTaskId);
            db.ChangeTracker.Clear();
            var emptyTask = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == emptyChanged.ReconciliationTaskId);
            using var emptyPayload = JsonDocument.Parse(emptyTask.PayloadJson);
            Assert.Empty(emptyPayload.RootElement.GetProperty("personIds").EnumerateArray());
        });
    }
}
