using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace SATAxis.Application.Tests;

public sealed partial class AccountDiscoveryServiceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SapCatalogAndUnlinkedRolesRemainEvidenceWithoutAttributingMatchingLocalNames()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedSapCaptureAsync(fixture);
        await using (var db = fixture.CreateContext())
        {
            var link = await db.AccountTechnicalConnections.SingleAsync();
            link.ResolutionStatus = "Pending"; await db.SaveChangesAsync();
            await SapCapture(db).CaptureAsync(seed.Connector, new(false, "Inventario sin identidades confirmadas"));
        }
        await using var verify = fixture.CreateContext();
        Assert.Single(await verify.Accounts.ToArrayAsync());
        Assert.All(await verify.DetectedAccounts.ToArrayAsync(), x => { Assert.Null(x.AccountId); Assert.Null(x.PersonId); });
        var accesses = await verify.DetectedTechnicalAccesses.ToArrayAsync();
        Assert.Equal(2, accesses.Length); // El mismo rol de dos usuarios no se fusiona por AccountId nulo.
        Assert.All(accesses, x => { Assert.Null(x.AccountId); Assert.Null(x.PersonId); Assert.Null(x.TechnicalPermissionId); });
        Assert.Contains(accesses, x => x.RawJson.Contains("001:JPEREZ", StringComparison.Ordinal));
        Assert.Contains(accesses, x => x.RawJson.Contains("001:SERVICIO", StringComparison.Ordinal));
        Assert.Empty(await verify.AccountTechnicalPermissionAssignments.ToArrayAsync());
        Assert.Empty(await verify.ApplicationConnectorAccountRecipients.ToArrayAsync());
        Assert.Empty(await verify.AccessRemediationTasks.ToArrayAsync());
        using var inventory = JsonDocument.Parse((await verify.ConnectorRawSnapshots.SingleAsync(x => x.SourceType == "SapRoleInventory")).ContentJson);
        Assert.True(inventory.RootElement.GetProperty("rolesReadForAllEnumeratedAccounts").GetBoolean());
        Assert.Empty(inventory.RootElement.GetProperty("completeAccountIds").EnumerateArray());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SapFailureReadingAnUnlinkedAccountDoesNotPublishCatalogOrRetirePriorEvidence()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedSapCaptureAsync(fixture);
        await using (var db = fixture.CreateContext()) await SapCapture(db).CaptureAsync(seed.Connector, new(false, "Captura inicial"));
        await SetSapCaptureModeAsync(fixture, "unlinkedfailure");
        await using (var db = fixture.CreateContext())
            await Assert.ThrowsAsync<InvalidOperationException>(() => SapCapture(db).CaptureAsync(seed.Connector, new(false, "Fallo de Cuenta no vinculada")));
        await using var verify = fixture.CreateContext();
        var failed = await verify.ConnectorRuns.SingleAsync(x => x.Status == "Failed");
        Assert.False(await verify.ConnectorRawSnapshots.AnyAsync(x => x.ConnectorRunId == failed.Id));
        Assert.False(await verify.DetectedAccounts.AnyAsync(x => x.ConnectorRunId == failed.Id));
        Assert.False(await verify.DetectedTechnicalAccesses.AnyAsync(x => x.ConnectorRunId == failed.Id));
        Assert.Equal("Present", (await verify.AccountTechnicalPermissionAssignments.SingleAsync()).ObservedState);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SapIncompleteOrChangedCatalogCannotPublishNormalizedEvidence()
    {
        foreach (var mode in new[] { "cataloglimit", "catalogchanged", "catalogpartial", "capturecombinedlimit" })
        {
            await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
            var seed = await SeedSapCaptureAsync(fixture);
            await SetSapCaptureModeAsync(fixture, mode);
            await using (var db = fixture.CreateContext())
                await Assert.ThrowsAsync<InvalidOperationException>(() => SapCapture(db).CaptureAsync(seed.Connector, new(false, "Catálogo no utilizable")));
            await using var verify = fixture.CreateContext();
            Assert.Empty(await verify.ConnectorRawSnapshots.ToArrayAsync()); Assert.Empty(await verify.DetectedAccounts.ToArrayAsync());
            Assert.Empty(await verify.DetectedTechnicalAccesses.ToArrayAsync()); Assert.Empty(await verify.AccountTechnicalPermissionAssignments.ToArrayAsync());
            Assert.Equal("Failed", (await verify.ConnectorRuns.SingleAsync()).Status);
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SapInventoryKeepsAddressWarningsAsEvidenceWithoutLosingRoleCoverage()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedSapCaptureAsync(fixture);
        await SetSapCaptureModeAsync(fixture, "inventoryaddresswarning");
        await using (var db = fixture.CreateContext()) await SapCapture(db).CaptureAsync(seed.Connector, new(false, "Advertencia ajena a roles"));
        await using var verify = fixture.CreateContext();
        var inventory = await verify.ConnectorRawSnapshots.SingleAsync(x => x.SourceType == "SapRoleInventory");
        using var evidence = JsonDocument.Parse(inventory.ContentJson);
        Assert.Equal(seed.AccountId, Assert.Single(evidence.RootElement.GetProperty("completeAccountIds").EnumerateArray()).GetInt64());
        Assert.Contains("069", inventory.ContentJson);
        Assert.True(await verify.ConnectorSyncWarnings.AnyAsync(x => x.Code == "SapUnrelatedMasterDataWarning"));
        Assert.Equal("Present", (await verify.AccountTechnicalPermissionAssignments.SingleAsync()).ObservedState);
        Assert.Empty(await verify.AccessRemediationTasks.ToArrayAsync());
    }
}
