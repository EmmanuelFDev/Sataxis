using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class BusinessApplicationConnectorRegressionTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task RemediationPreflightEvent194ReturnsItsApprovalPreviewWithoutStartingOrNotifyingAnything()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var (db, definition) = await CreateExternalResolutionTestContextAsync("CommandLine", "CommandLine", "consulta",
            fixture.CreateContext().Database.GetConnectionString());
        await using (db)
        {
            var seed = await ManualSeedAsync(db, definition); var service = ManualService(db, seed.Requester);
            var deviation = await db.AccessDeviations.SingleAsync();
            var request = new CreateAccessRemediationRequest(deviation.PublicId, null, null, "RevokeTechnicalPermission", "Acceso directo", IsAutomatic: false);
            for (var i = 0; i < 2; i++)
            {
                var preview = await service.PreviewRemediationReasonAsync(request, requester: seed.Requester.PublicId);
                Assert.True(preview.RequiredByApproval); Assert.NotNull(preview.ApprovalPreview);
                Assert.Empty(await db.NotificationOccurrences.ToArrayAsync()); Assert.Empty(await db.UserNotifications.ToArrayAsync());
                Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync()); Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
                Assert.Empty(await db.ApprovalWorkflows.ToArrayAsync());
            }
        }
    }
}
