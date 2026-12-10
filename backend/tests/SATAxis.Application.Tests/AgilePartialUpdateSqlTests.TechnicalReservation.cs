using System.Data;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Application.Tests;

public sealed partial class AgilePartialUpdateSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AgileRoleProposalCanBeSavedWhileAnUnrelatedTechnicalTransactionRemainsOpen()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await RegistrationSeedAsync(fixture, await SeedAsync(fixture), "Role", false);
        var operation = await RegistrationOperationAsync(fixture, seed, false);
        await using var technical = fixture.CreateContext();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var probe = new RegistrationReservationSqlTests.CommandProbe();
        await using var editor = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options).AddInterceptors(probe).Options);
        Task<bool>? request = null;
        var holder = SataxisEfTransaction.ExecuteAsync(technical, async ct =>
        {
            await ExecutionQueueModelRegistration.RegisterResourceConstrainedAsync(technical,
                new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessRemediationExecution },
                [new("accounttechnicalconnection:prueba-aislada", "Identidad técnica independiente")], ct);
            entered.SetResult(); await release.Task;
        }, isolationLevel: IsolationLevel.Serializable);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            request = operation(Service(editor), CancellationToken.None);
            try { Assert.True(await request.WaitAsync(TimeSpan.FromSeconds(8))); }
            catch (TimeoutException) { throw new TimeoutException("La propuesta Agile quedó esperando en: " + probe.LastCommand + "\nOrigen: " + probe.LastOrigin); }
            Assert.False(holder.IsCompleted);
        }
        finally { release.TrySetResult(); await holder; if (request is not null) await request; }
        await using var verify = fixture.CreateContext();
        Assert.Single(await verify.ExecutionQueueItems.Where(x => x.EntityType == nameof(AgileRole) && x.EntityId == seed.Id).ToArrayAsync());
        Assert.Single(await verify.AccessChangeEntitySnapshots.ToArrayAsync());
        Assert.Equal("Activo", (await verify.AgileRoles.SingleAsync()).Status);
    }
}
