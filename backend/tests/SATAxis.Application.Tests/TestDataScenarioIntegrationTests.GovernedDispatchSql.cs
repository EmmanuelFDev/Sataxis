using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed partial class TestDataScenarioIntegrationTests
{
    private static readonly (string JobType, string EntityType)[] PreviouslyOmittedGovernedSqlCases =
    [
        (ExecutionQueueTypes.AgilePersonLifecycle, nameof(Person)),
        (ExecutionQueueTypes.OrganizationUnitPositionLifecycle, "OrganizationUnitPosition"),
        (ExecutionQueueTypes.FormalOrganizationLifecycle, "OrganizationUnitType"),
        (ExecutionQueueTypes.OperationalCatalogLifecycle, "BusinessProcess")
    ];

    [LiveSqlServerFact]
    [Trait("Category", "LiveSqlServer")]
    public Task AutomaticDispatchPersistsThePreviouslyOmittedGovernedFamiliesIdempotentlySql()
        => WithAccessImpactSqlFixtureAsync(async fixture =>
        {
            fixture.Db.SystemParameters.Add(Parameter(
                WorkerDispatchParameterKeys.AccessModelChange,
                WorkerDispatchModes.AutomaticAfterApproval));
            await fixture.Db.SaveChangesAsync();
            var service = new AccessChangeTaskApplicationService(
                fixture.Db,
                new TestCurrentSysUserService(),
                executionQueue: new ExecutionQueueService(fixture.Db));

            for (var index = 0; index < PreviouslyOmittedGovernedSqlCases.Length; index++)
            {
                var (jobType, entityType) = PreviouslyOmittedGovernedSqlCases[index];
                var request = GovernedSqlRequest(jobType, entityType, 8100 + index);

                Assert.Equal(UseCaseHttpStatus.Created, (await service.PrepareEntityAsync(request)).Status);
                Assert.Equal(UseCaseHttpStatus.Created, (await service.PrepareEntityAsync(request)).Status);
            }

            fixture.Db.ChangeTracker.Clear();
            var connectionString = fixture.Db.Database.GetConnectionString()
                ?? throw new InvalidOperationException("La prueba SQL no obtuvo su conexión temporal.");
            var verificationOptions = GovernedSqlOptions(connectionString);
            await using var verification = new SataxisDbContext(verificationOptions);
            var tasks = await verification.ExecutionQueueItems
                .Where(x => x.EntityId >= 8100 && x.EntityId < 8200)
                .OrderBy(x => x.EntityId)
                .ToListAsync();

            Assert.Equal(PreviouslyOmittedGovernedSqlCases.Length, tasks.Count);
            Assert.Equal(tasks.Count, await verification.AccessChangeEntitySnapshots
                .CountAsync(x => tasks.Select(task => task.Id).Contains(x.ExecutionQueueItemId)));
            foreach (var task in tasks)
            {
                Assert.Equal(ExecutionQueueStatuses.Queued, task.Status);
                using var result = JsonDocument.Parse(task.ResultJson);
                Assert.Equal(
                    WorkerDispatchModes.AutomaticAfterApproval,
                    result.RootElement.GetProperty("workerDispatch").GetProperty("mode").GetString());
                Assert.Equal(
                    WorkerDispatchStatuses.Queued,
                    result.RootElement.GetProperty("workerDispatch").GetProperty("status").GetString());
            }
        });

    [LiveSqlServerFact]
    [Trait("Category", "LiveSqlServer")]
    public Task ConcurrentAutomaticDispatchReusesOneGovernedTaskAndSnapshotSql()
        => WithAccessImpactSqlFixtureAsync(async fixture =>
        {
            fixture.Db.SystemParameters.Add(Parameter(
                WorkerDispatchParameterKeys.AccessModelChange,
                WorkerDispatchModes.AutomaticAfterApproval));
            await fixture.Db.SaveChangesAsync();
            var connectionString = fixture.Db.Database.GetConnectionString()
                ?? throw new InvalidOperationException("La prueba SQL no obtuvo su conexión temporal.");
            var options = GovernedSqlOptions(connectionString);
            await using var firstDb = new SataxisDbContext(options);
            await using var secondDb = new SataxisDbContext(options);
            var firstService = new AccessChangeTaskApplicationService(
                firstDb,
                new TestCurrentSysUserService(),
                executionQueue: new ExecutionQueueService(firstDb));
            var secondService = new AccessChangeTaskApplicationService(
                secondDb,
                new TestCurrentSysUserService(),
                executionQueue: new ExecutionQueueService(secondDb));
            var request = GovernedSqlRequest(
                ExecutionQueueTypes.FormalOrganizationLifecycle,
                "OrganizationUnitType",
                8200);

            var responses = await Task.WhenAll(
                firstService.PrepareEntityAsync(request),
                secondService.PrepareEntityAsync(request));

            Assert.All(responses, response => Assert.Equal(UseCaseHttpStatus.Created, response.Status));
            await using var verification = new SataxisDbContext(options);
            var task = Assert.Single(await verification.ExecutionQueueItems
                .Where(x => x.EntityType == "OrganizationUnitType" && x.EntityId == 8200)
                .ToListAsync());
            Assert.Equal(ExecutionQueueStatuses.Queued, task.Status);
            Assert.Single(await verification.AccessChangeEntitySnapshots
                .Where(x => x.ExecutionQueueItemId == task.Id)
                .ToListAsync());
        });

    private static PrepareEntityAccessChangeTaskRequest GovernedSqlRequest(
        string jobType,
        string entityType,
        long entityId)
        => new(
            entityType,
            entityId,
            jobType,
            ExecutionOperationTypes.Delete,
            "Aplicar cambio gobernado con despacho automático",
            "Prueba SQL interna de despacho gobernado",
            "{\"isDeleted\":false}",
            "{\"isDeleted\":true}",
            Array.Empty<long>());

    private static DbContextOptions<SataxisDbContext> GovernedSqlOptions(string connectionString)
        => new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer(connectionString, sql => sql.CommandTimeout(120)
                .MigrationsHistoryTable("__EFMigrationsHistory", SataxisDbContext.DefaultSchema))
            .Options;
}
