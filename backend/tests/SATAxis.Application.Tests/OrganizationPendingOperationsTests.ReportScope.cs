using System.Data;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Application.Tests;

public sealed partial class OrganizationPendingOperationsTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ReportSnapshotRetainsAProposalDeletedAfterItsCutAndNormalReadsExcludeIt()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext();
        var data = await Seed(setup);
        var application = new BusinessApplication { Code = "APP-CORTE", Name = "Aplicación del corte" };
        setup.Add(application);
        await setup.SaveChangesAsync();
        var proposal = await Proposal(setup, nameof(BusinessApplication), application.Id, new { },
            ApplicationProcessesProposal(application, data.Process.PublicId, data.OtherProcess.PublicId),
            "BusinessApplicationModel");
        var own = Pending(nameof(BusinessProcess), data.Process.Id);
        setup.Add(own);
        await setup.SaveChangesAsync();

        await using var reader = fixture.CreateContext();
        await SataxisEfTransaction.ExecuteAsync(reader, async ct =>
        {
            using (var reportScope = new ReportReadScope())
            {
                Assert.True(await reader.ExecutionQueueItems.AsNoTracking().AnyAsync(ct));
                Assert.Equal(new[] { own.Id }, await ExecutionQueueDependencyQuery.ReadCommittedForEntities(
                    reader, nameof(BusinessProcess), new[] { data.Process.Id, data.Process.Id, -1L })
                    .AsNoTracking().IgnoreQueryFilters().Select(task => task.Id).ToArrayAsync(ct));
                Assert.False(await ExecutionQueueDependencyQuery.ReadCommittedForEntities(
                    reader, nameof(BusinessProcess), Array.Empty<long>()).IgnoreQueryFilters().AnyAsync(ct));
                Assert.Contains((await States(reader, data.Process)).SelectMany(state => state.PendingOperations),
                    operation => operation.TaskId == proposal.PublicId);
                Assert.Contains((await States(reader, data.Process)).SelectMany(state => state.PendingOperations),
                    operation => operation.TaskId == own.PublicId);

                await using var writer = fixture.CreateContext();
                var changed = await writer.ExecutionQueueItems.SingleAsync(task => task.Id == proposal.Id, ct);
                changed.IsDeleted = true;
                (await writer.ExecutionQueueItems.SingleAsync(task => task.Id == own.Id, ct)).IsDeleted = true;
                await writer.SaveChangesAsync(ct);

                Assert.Contains((await States(reader, data.Process)).SelectMany(state => state.PendingOperations),
                    operation => operation.TaskId == proposal.PublicId);
                Assert.Contains((await States(reader, data.Process)).SelectMany(state => state.PendingOperations),
                    operation => operation.TaskId == own.PublicId);
            }

            // Fuera del reporte, el lector operativo conserva READCOMMITTED:
            // ve el retiro confirmado aunque esta conexión siga dentro del Snapshot.
            Assert.DoesNotContain((await States(reader, data.Process)).SelectMany(state => state.PendingOperations),
                operation => operation.TaskId == proposal.PublicId);
            Assert.DoesNotContain((await States(reader, data.Process)).SelectMany(state => state.PendingOperations),
                operation => operation.TaskId == own.PublicId);
            return true;
        }, CancellationToken.None, IsolationLevel.Snapshot);
    }
}
