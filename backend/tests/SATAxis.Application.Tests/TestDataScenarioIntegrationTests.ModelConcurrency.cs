using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed partial class TestDataScenarioIntegrationTests
{
    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public Task ConcurrentModelCausesDeduplicateSequenceOppositesAndKeepIndependentWorkRunningSql()
        => WithAccessImpactSqlFixtureAsync(async fixture =>
        {
            var db = fixture.Db;
            var unitType = new OrganizationUnitType { Code = "CONCURRENT", Name = "Tipo de unidad para concurrencia" };
            db.OrganizationUnitTypes.Add(unitType);
            await db.SaveChangesAsync();
            db.SystemParameters.AddRange(
                Parameter("ExecutionQueueEnabledQueues", "certification,iam-access,imports,platform-remediation,reports,notifications,scheduled,default"),
                Parameter("ExecutionQueuePaused", "false"), Parameter("ExecutionQueueWorkerThreads", "4"),
                Parameter("ExecutionQueuePollingSeconds", "1"), Parameter("ExecutionQueueLockMinutes", "10"));
            var entities = Enumerable.Range(1, 3).Select(index => new OrganizationUnit
            {
                Code = "CONCURRENT-" + index, Name = "Unidad concurrente " + index, OrganizationUnitTypeId = unitType.Id
            }).ToArray();
            db.OrganizationUnits.AddRange(entities);
            await db.SaveChangesAsync();
            // Inicializar la configuración antes de abrir los productores concurrentes.
            await new ExecutionQueueService(db).GetSettingsAsync();
            var options = new DbContextOptionsBuilder<SataxisDbContext>().UseSqlServer(db.Database.GetConnectionString(),
                sql => sql.CommandTimeout(120).MigrationsHistoryTable("__EFMigrationsHistory", SataxisDbContext.DefaultSchema)).Options;
            EnqueueExecutionRequest Request(long entityId, string operation, string resourceKey) => new(
                ExecutionQueueTypes.AccessModelReconciliation, ExecutionQueueNames.IamAccess,
                JsonSerializer.Serialize(new { operationType = operation, beforeJson = new { revision = 1 }, afterJson = new { revision = 2 }, execute = true, dryRun = false }),
                EntityType: nameof(OrganizationUnit), InternalEntityId: entityId, OperationType: operation,
                Resources: [new EnqueueExecutionResourceRequest(resourceKey, "Recurso compartido de la prueba SQL")]);
            async Task<ExecutionQueueItemDto> EnqueueAsync(EnqueueExecutionRequest request)
            {
                await using var writer = new SataxisDbContext(options);
                return await new ExecutionQueueService(writer).EnqueueAsync(request);
            }
            var repeated = Request(entities[0].Id, ExecutionOperationTypes.UpdateAttributes, "fixture:shared");
            var same = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => EnqueueAsync(repeated)));
            Assert.Single(same.Select(x => x.Id).Distinct());
            Assert.All(same, x => Assert.Equal(1, x.EntitySequence));
            var opposites = await Task.WhenAll(
                EnqueueAsync(Request(entities[1].Id, ExecutionOperationTypes.Grant, "fixture:shared")),
                EnqueueAsync(Request(entities[1].Id, ExecutionOperationTypes.Revoke, "fixture:shared")));
            Assert.Equal(2, opposites.Select(x => x.Id).Distinct().Count());
            db.ChangeTracker.Clear();
            var ordered = await db.ExecutionQueueItems.AsNoTracking().Where(x => x.EntityId == entities[1].Id)
                .OrderBy(x => x.EntitySequence).ToArrayAsync();
            Assert.Equal(new long?[] { 1, 2 }, ordered.Select(x => x.EntitySequence));
            Assert.Equal(ordered[0].Id, ordered[1].PredecessorExecutionQueueItemId);
            Assert.Equal(2, ordered.Select(x => x.OperationType).Distinct().Count());
            var independent = await EnqueueAsync(Request(entities[2].Id, ExecutionOperationTypes.UpdateAttributes, "fixture:independent"));
            async Task<ExecutionQueueItemDto?> ClaimAsync(int index)
            {
                await using var worker = new SataxisDbContext(options);
                return await new ExecutionQueueService(worker).ClaimNextAsync("sql-worker-" + index, TimeSpan.FromMinutes(10));
            }
            var claims = await Task.WhenAll(Enumerable.Range(1, 4).Select(ClaimAsync));
            Assert.Equal(new[] { same[0].Id, independent.Id }.OrderBy(x => x), claims.Where(x => x is not null).Select(x => x!.Id).OrderBy(x => x));
            db.ChangeTracker.Clear();
            var waiting = await db.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.Id == ordered[0].Id);
            Assert.Equal(ExecutionQueueWaitingReasonCodes.ResourceBusy, waiting.WaitingReasonCode);
            Assert.Equal(same[0].Id, waiting.WaitingForExecutionQueueItemId);
            Assert.Equal(0, waiting.Attempts);
            Assert.All(await db.ExecutionQueueItems.AsNoTracking().Where(x => x.EntityId == entities[1].Id).ToArrayAsync(), x =>
            {
                Assert.NotEqual(ExecutionQueueStatuses.Running, x.Status);
                Assert.Equal(0, x.Attempts);
            });
            Assert.Equal(4, await db.ExecutionQueueItems.CountAsync());
        });
}
