using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class ConnectorPartialUpdateSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task FailedConnectorReadAllowsConfigurationCorrectionButActiveReadsAndModelChangesRemainProtected()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedSqlMaintenanceAsync(fixture);
        await ConfigureTechnicalGovernanceAsync(fixture, nameof(Connector), 0);
        long readId;
        await using (var setup = fixture.CreateContext())
        {
            var connector = await setup.Connectors.SingleAsync(x => x.PublicId == seed.Connector);
            var read = new ExecutionQueueItem { JobType = ExecutionQueueTypes.ConnectorRead,
                EntityType = nameof(Connector), EntityId = connector.Id, Status = ExecutionQueueStatuses.Running };
            setup.Add(read);
            await setup.SaveChangesAsync();
            readId = read.Id;
        }
        var before = await ConnectorPutAsync(fixture, seed.Connector);
        var configuration = before["configuration"]!.DeepClone();
        configuration["accountEnumerationQuery"] = "SELECT UserName AS AccountName FROM dbo.Cuentas";
        var patch = JsonDocument.Parse(Patch(before["rowVersion"]!.GetValue<string>(),
            new JsonObject { ["configuration"] = configuration })).RootElement;
        foreach (var status in new[] { ExecutionQueueStatuses.Running, ExecutionQueueStatuses.Queued })
        {
            await using var db = fixture.CreateContext();
            await db.ExecutionQueueItems.Where(x => x.Id == readId)
                .ExecuteUpdateAsync(x => x.SetProperty(p => p.Status, status));
            Assert.Equal(UseCaseHttpStatus.Conflict, (await GovernedConnectors(db).PatchAsync(seed.Connector, patch)).Status);
        }
        await using (var edit = fixture.CreateContext())
        {
            await edit.ExecutionQueueItems.Where(x => x.Id == readId)
                .ExecuteUpdateAsync(x => x.SetProperty(p => p.Status, ExecutionQueueStatuses.Failed));
            Assert.Equal(UseCaseHttpStatus.Ok, (await GovernedConnectors(edit).PatchAsync(seed.Connector, patch)).Status);
        }
        // El permiso para corregir la lectura no omite ni aplica anticipadamente el cambio gobernado.
        Assert.Equal(before.ToJsonString(), (await ConnectorPutAsync(fixture, seed.Connector)).ToJsonString());
        foreach (var status in new[] { ExecutionQueueStatuses.Queued, ExecutionQueueStatuses.Failed })
        {
            await using var db = fixture.CreateContext();
            await db.ExecutionQueueItems.Where(x => x.JobType == ExecutionQueueTypes.TechnicalCatalogLifecycle)
                .ExecuteUpdateAsync(x => x.SetProperty(p => p.Status, status));
            var connector = await db.Connectors.SingleAsync(x => x.PublicId == seed.Connector);
            Assert.True(await TechnicalConfigurationModelCommand.HasPendingAsync(db, nameof(Connector), connector.Id, null, default));
            Assert.Equal(UseCaseHttpStatus.Conflict, (await GovernedConnectors(db).PatchAsync(seed.Connector, patch)).Status);
        }
        await using var verify = fixture.CreateContext();
        Assert.Equal(ExecutionQueueStatuses.Failed, (await verify.ExecutionQueueItems.SingleAsync(x => x.Id == readId)).Status);
        Assert.Single(await verify.ExecutionQueueItems.Where(x => x.JobType == ExecutionQueueTypes.TechnicalCatalogLifecycle).ToArrayAsync());
    }
}
