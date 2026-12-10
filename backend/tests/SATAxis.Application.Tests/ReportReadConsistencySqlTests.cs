using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class ReportReadConsistencySqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task AgileMetadataAndNestedReadersKeepTheSameSnapshotAndValidityInstant()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var tribe = new AgileTribe { Code = "SNAPSHOT-TRIBE", Name = "Tribe de lectura" };
        var role = new AgileRole { Code = "SNAPSHOT-ROLE", Name = "Rol de lectura" };
        var task = new ExecutionQueueItem { JobType = ExecutionQueueTypes.ReportGeneration, QueueName = ExecutionQueueNames.Reports, Status = "Queued" };
        db.AddRange(tribe, role, task); await db.SaveChangesAsync();
        var configuration = new AgileStructureRoleConfiguration { StructureType = "Tribe", TribeId = tribe.Id, AgileRoleId = role.Id,
            ExecutionQueueItemId = task.Id };
        db.Add(configuration); await db.SaveChangesAsync();
        task.JobType = ExecutionQueueTypes.FormalOrganizationLifecycle;
        task.EntityType = nameof(AgileStructureRoleConfiguration); task.EntityId = configuration.Id;
        task.OperationType = ExecutionOperationTypes.UpdateAttributes;
        db.Add(new AccessChangeEntitySnapshot { ExecutionQueueItemId = task.Id, EntityType = task.EntityType, EntityId = configuration.Id });
        await db.SaveChangesAsync();
        var agile = new AgileEnterpriseService(db, null!);
        Assert.Null(ReportReadScope.EffectiveAt);
        var page = await SataxisEfTransaction.ExecuteReadOnlyAsync(db, async ct =>
        {
            var instant = Assert.IsType<DateTimeOffset>(ReportReadScope.EffectiveAt);
            // Primera lectura: fija el Snapshot antes de un cambio concurrente.
            Assert.Equal("Queued", await db.ExecutionQueueItems.AsNoTracking().Where(row => row.Id == task.Id).Select(row => row.Status).SingleAsync(ct));
            await using (var writer = fixture.CreateContext())
                await writer.ExecutionQueueItems.Where(row => row.Id == task.Id).ExecuteUpdateAsync(set => set.SetProperty(row => row.Status, "Completed"), ct);
            var result = await agile.SearchStructureRoleConfigurationsAsync("Tribe", null, null, null, 1, 10, ct);
            Assert.Equal(instant, ReportReadScope.EffectiveAt);
            await SataxisEfTransaction.ExecuteReadOnlyAsync(db, nested =>
            {
                Assert.Equal(instant, ReportReadScope.EffectiveAt); return Task.FromResult(true);
            }, ct);
            return result;
        });
        Assert.Equal("Queued", Assert.Single(page.Items).ExecutionQueueItemStatus);
        Assert.Null(ReportReadScope.EffectiveAt);
        var current = await agile.SearchStructureRoleConfigurationsAsync("Tribe", null, null, null, 1, 10);
        // La proyección canónica sólo conserva la operación pendiente: al terminar,
        // el vínculo visible se retira. Fuera del corte no debe seguir en Queued.
        Assert.Empty(Assert.Single(current.Items).ExecutionQueueItemStatus);
        Assert.Equal("Completed", await db.ExecutionQueueItems.AsNoTracking().Where(row => row.Id == task.Id).Select(row => row.Status).SingleAsync());
    }
}
