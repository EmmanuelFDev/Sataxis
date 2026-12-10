using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AgilePartialUpdateSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveSqlServer")]
    [InlineData(ExecutionQueueStatuses.Cancelled)]
    [InlineData(ExecutionQueueStatuses.Completed)]
    [InlineData(ExecutionQueueStatuses.Failed)]
    [InlineData(ExecutionQueueStatuses.Rejected)]
    [InlineData(ExecutionQueueStatuses.Running)]
    public async Task LatestTemporalTaskPreservesTerminalDecisionAndEarlierHistory(string status)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await SeedAsync(fixture);
        var end = DateTimeOffset.UtcNow.AddMinutes(-1);
        long assignmentId; long oldId; long latestId; byte[] oldVersion; byte[] latestVersion;
        await using (var setup = fixture.CreateContext())
        {
            var person = await setup.Persons.FirstAsync();
            var chapter = await setup.AgileChapters.SingleAsync();
            var role = await setup.AgileRoles.SingleAsync();
            var assignment = new PersonAgileRoleAssignment
            {
                PersonId = person.Id, StructureType = "Chapter", ChapterId = chapter.Id, AgileRoleId = role.Id,
                Status = "Activo", AssignmentMode = "Temporal", StartDate = end.AddDays(-1), EndDate = end
            };
            setup.Add(assignment); await setup.SaveChangesAsync(); assignmentId = assignment.Id;
            var entityType = $"AgileExpiration:PersonAgileRoleAssignment:{end.UtcTicks}";
            var old = new ExecutionQueueItem
            {
                EntityType = entityType, EntityId = assignmentId, RequestSource = "SATAxis.AgileExpiration",
                JobType = ExecutionQueueTypes.AccessModelReconciliation, Status = ExecutionQueueStatuses.Queued,
                PayloadJson = "{}", ResultJson = "{}"
            };
            setup.Add(old); await setup.SaveChangesAsync(); oldId = old.Id; oldVersion = old.RowVersion.ToArray();
            var latest = new ExecutionQueueItem
            {
                EntityType = entityType, EntityId = assignmentId, RequestSource = "SATAxis.AgileExpiration",
                JobType = ExecutionQueueTypes.AccessModelReconciliation, Status = status, PayloadJson = "{}", ResultJson = "{}"
            };
            setup.Add(latest); await setup.SaveChangesAsync(); latestId = latest.Id; latestVersion = latest.RowVersion.ToArray();
        }
        await using (var discovery = fixture.CreateContext())
        {
            await new AgileExpirationService(discovery).DiscoverDueAsync(DateTimeOffset.UtcNow);
            Assert.DoesNotContain(discovery.ChangeTracker.Entries<ExecutionQueueItem>(), entry => entry.Entity.Id == latestId);
        }
        await using var verify = fixture.CreateContext();
        var history = await verify.ExecutionQueueItems.AsNoTracking().Where(item => item.EntityId == assignmentId
            && item.RequestSource == "SATAxis.AgileExpiration").OrderBy(item => item.Id).ToArrayAsync();
        Assert.Equal(2, history.Length);
        Assert.Equal(oldId, history[0].Id); Assert.Equal(ExecutionQueueStatuses.Queued, history[0].Status);
        Assert.Equal(oldVersion, history[0].RowVersion);
        Assert.Equal(latestId, history[1].Id); Assert.Equal(status, history[1].Status);
        Assert.Equal(latestVersion, history[1].RowVersion);
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task RepeatedExpiryDiscoveryReadsInBatchesAndKeepsEachPersonsExactScope()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await SeedAsync(fixture);
        const int count = 257; // Más de dos ventanas: no se puede truncar la población.
        var end = DateTimeOffset.UtcNow.AddMinutes(-1); var start = end.AddDays(-1);
        long[] assignmentIds; Dictionary<long, long> owners; long permissionId; long unrelatedId;
        await using (var setup = fixture.CreateContext())
        {
            var existingPeople = await setup.Persons.OrderBy(person => person.Id).Take(2).ToArrayAsync();
            var graph = await AssignedCatalogEvent194Sql.SeedAccessAsync(setup, existingPeople[0], existingPeople[1]);
            permissionId = graph.Shared.Id; unrelatedId = graph.Unrelated.Id;
            await setup.AgileTribes.ExecuteUpdateAsync(update => update.SetProperty(row => row.StartDate, (DateTimeOffset?)null).SetProperty(row => row.EndDate, (DateTimeOffset?)null));
            await setup.AgileSquads.ExecuteUpdateAsync(update => update.SetProperty(row => row.StartDate, (DateTimeOffset?)null).SetProperty(row => row.EndDate, (DateTimeOffset?)null));
            await setup.AgileRoles.ExecuteUpdateAsync(update => update.SetProperty(row => row.ValidFrom, (DateTimeOffset?)null).SetProperty(row => row.ValidTo, (DateTimeOffset?)null));
            await setup.AgileStructureRoleConfigurations.ExecuteUpdateAsync(update => update.SetProperty(row => row.ValidFrom, (DateTimeOffset?)null).SetProperty(row => row.ValidTo, (DateTimeOffset?)null));
            var chapter = await setup.AgileChapters.SingleAsync(); var role = await setup.AgileRoles.SingleAsync();
            var configuration = new AgileStructureRoleConfiguration
            { StructureType = "Chapter", ChapterId = chapter.Id, AgileRoleId = role.Id, Status = "Activo" };
            var people = Enumerable.Range(0, count).Select(index => new Person
            { FirstName = "Persona de vencimiento", LastName = index.ToString(), EmployeeNumber = "EV-" + index }).ToArray();
            setup.AddRange(people); setup.Add(configuration); await setup.SaveChangesAsync();
            setup.Add(new AgileStructureRoleTechnicalPermission
            { AgileStructureRoleConfigurationId = configuration.Id, TechnicalPermissionId = permissionId });
            var assignments = people.Select(person => new PersonAgileRoleAssignment
            { PersonId = person.Id, StructureType = "Chapter", ChapterId = chapter.Id, AgileRoleId = role.Id,
                Status = "Activo", AssignmentMode = "Temporal", StartDate = start, EndDate = end }).ToArray();
            setup.AddRange(assignments); await setup.SaveChangesAsync();
            assignmentIds = assignments.Select(row => row.Id).ToArray();
            owners = assignments.ToDictionary(row => row.Id, row => row.PersonId);
            // La asignación ya existía al vencer, pero su alta reconcilió el inicio.
            // El caso mide vencimientos, no crea 257 activaciones independientes.
            await setup.PersonAgileRoleAssignments.Where(row => assignmentIds.Contains(row.Id)).ExecuteUpdateAsync(update => update
                .SetProperty(row => row.CreatedAt, start.AddTicks(1)).SetProperty(row => row.UpdatedAt, (DateTimeOffset?)null));
            await setup.AgileStructureRoleConfigurations.Where(row => row.Id == configuration.Id).ExecuteUpdateAsync(update => update
                .SetProperty(row => row.CreatedAt, start.AddMinutes(-1)).SetProperty(row => row.UpdatedAt, (DateTimeOffset?)null));
        }
        await using (var first = fixture.CreateContext())
            await new AgileExpirationService(first).DiscoverDueAsync(DateTimeOffset.UtcNow);
        var counter = new DiscoveryReaderBudget();
        var options = new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options).AddInterceptors(counter).Options;
        await using var measured = new SataxisDbContext(options);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        await new AgileExpirationService(measured).DiscoverDueAsync(DateTimeOffset.UtcNow);
        watch.Stop(); var reads = counter.Readers;
        // Presupuesto de viajes SQL del recorrido completo. El camino anterior
        // repetía varias lecturas de alcance por cada una de las 257 asignaciones.
        Assert.InRange(reads, 1, 250);
        var tasks = await measured.ExecutionQueueItems.AsNoTracking().Where(item => item.EntityId.HasValue
            && assignmentIds.Contains(item.EntityId.Value) && item.RequestSource == "SATAxis.AgileExpiration"
            && item.EntityType.StartsWith("AgileExpiration:PersonAgileRoleAssignment:")).ToArrayAsync();
        Assert.Equal(count, tasks.Length);
        foreach (var task in tasks)
        {
            var checkpoint = PolicyAccessReconciliationCheckpoint.Read(task.ResultJson)!;
            var scope = Assert.Single(checkpoint.PersonScopes);
            Assert.Equal(owners[task.EntityId!.Value], scope.Key);
            Assert.Contains(permissionId, scope.Value.TechnicalPermissionIds);
            Assert.DoesNotContain(unrelatedId, scope.Value.TechnicalPermissionIds);
            Assert.Empty(scope.Value.GrantTechnicalPermissionIds!);
            Assert.Equal(ExecutionQueueStatuses.Queued, task.Status);
            Assert.Equal(0, task.Attempts);
        }
        _registrationOutput.WriteLine($"Redescubrimiento de {count} vencimientos: {reads} lecturas SQL; {watch.Elapsed.TotalMilliseconds:F0} ms.");
    }

    private sealed class DiscoveryReaderBudget : DbCommandInterceptor
    {
        public int Readers;
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        { Interlocked.Increment(ref Readers); return ValueTask.FromResult(result); }
    }
}
