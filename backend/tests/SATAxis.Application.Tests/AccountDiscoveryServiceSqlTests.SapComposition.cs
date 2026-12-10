using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AccountDiscoveryServiceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SapCompositionSnapshotDoesNotInventChildAccessOrLocalCatalogEntities()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedSapCaptureAsync(fixture);
        await SetSapCaptureModeAsync(fixture, "compositionvalid");
        await using (var db = fixture.CreateContext()) await SapCapture(db).CaptureAsync(seed.Connector, new(false, "Composición PFCG"));
        await using var verify = fixture.CreateContext();
        var snapshot = await new ConnectorService(verify, SapCapture(verify)).GetSnapshotAsync((await verify.ConnectorRuns.SingleAsync()).PublicId);
        using var json = JsonDocument.Parse(snapshot!.ContentJson);
        var catalog = json.RootElement.GetProperty("roleCatalog");
        Assert.True(catalog.GetProperty("compositionRead").GetBoolean()); Assert.True(catalog.GetProperty("compositionConsistent").GetBoolean());
        Assert.Equal(2, catalog.GetProperty("compositions").GetArrayLength());
        Assert.Contains("Z_COMP_VACIO", catalog.GetProperty("compositeRoleNames").EnumerateArray().Select(x => x.GetString()));
        Assert.False(await verify.DetectedTechnicalAccesses.AnyAsync(x => x.ExternalTechnicalAccessId == "Z_SIN_USUARIOS"));
        Assert.Single(await verify.TechnicalPermissions.ToArrayAsync()); Assert.Empty(await verify.TechnicalRoles.ToArrayAsync());
        Assert.Empty(await verify.AccessRemediationTasks.ToArrayAsync());
        Assert.Equal("Absent", (await verify.AccountTechnicalPermissionAssignments.SingleAsync()).DesiredState);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SapCompositionInconsistencyRemainsVisibleWithoutSuppressingDirectEvidence()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedSapCaptureAsync(fixture);
        await SetSapCaptureModeAsync(fixture, "compositionunknown");
        await using (var db = fixture.CreateContext()) await SapCapture(db).CaptureAsync(seed.Connector, new(false, "Relación huérfana"));
        await using var verify = fixture.CreateContext();
        using var json = JsonDocument.Parse((await verify.ConnectorRawSnapshots.SingleAsync()).ContentJson);
        Assert.False(json.RootElement.GetProperty("roleCatalog").GetProperty("compositionConsistent").GetBoolean());
        Assert.Contains("NO_EXISTE", json.RootElement.GetProperty("roleCatalog").GetRawText());
        Assert.True(await verify.ConnectorSyncWarnings.AnyAsync(x => x.Code == "SapRoleCompositionInconsistent"));
        Assert.Equal("Present", (await verify.AccountTechnicalPermissionAssignments.SingleAsync()).ObservedState);
        Assert.Equal(seed.AccountId, Assert.Single(json.RootElement.GetProperty("completeAccountIds").EnumerateArray()).GetInt64());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SapCompositeAssignmentRetainsOriginWithoutBecomingDirectOrRetiringPriorEvidence()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedSapCaptureAsync(fixture);
        await using (var db = fixture.CreateContext()) await SapCapture(db).CaptureAsync(seed.Connector, new(false, "Asignación directa anterior"));
        await SetSapCaptureModeAsync(fixture, "origincomposite");
        await using (var db = fixture.CreateContext()) await SapCapture(db).CaptureAsync(seed.Connector, new(false, "Asignación indirecta"));
        await using var verify = fixture.CreateContext();
        var last = await verify.ConnectorRuns.OrderByDescending(x => x.Id).FirstAsync();
        var access = await verify.DetectedTechnicalAccesses.SingleAsync(x => x.ConnectorRunId == last.Id && x.AccountId == seed.AccountId);
        Assert.Equal("SapRoleCompositeAssignment", access.Source); Assert.Null(access.TechnicalRoleId); Assert.Null(access.TechnicalPermissionId);
        Assert.Null(access.BusinessApplicationId); Assert.Contains("CompositeFlag", access.RawJson);
        using var json = JsonDocument.Parse((await verify.ConnectorRawSnapshots.SingleAsync(x => x.ConnectorRunId == last.Id)).ContentJson);
        Assert.Empty(json.RootElement.GetProperty("completeAccountIds").EnumerateArray());
        Assert.Equal("Present", (await verify.AccountTechnicalPermissionAssignments.SingleAsync()).ObservedState);
        Assert.Empty(await verify.AccessRemediationTasks.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SapExcludedOrUnknownOriginCannotPublishPresenceOrProveAbsence()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedSapCaptureAsync(fixture);
        foreach (var mode in new[] { "originexcluded", "originunknown" })
        {
            await SetSapCaptureModeAsync(fixture, mode);
            await using var db = fixture.CreateContext();
            await SapCapture(db).CaptureAsync(seed.Connector, new(false, "Origen no administrable"));
            db.ChangeTracker.Clear();
            var last = await db.ConnectorRawSnapshots.OrderByDescending(x => x.Id).FirstAsync();
            using var json = JsonDocument.Parse(last.ContentJson);
            Assert.Empty(json.RootElement.GetProperty("completeAccountIds").EnumerateArray());
            Assert.Contains("AssignmentOrigins", last.ContentJson);
            Assert.Empty(await db.DetectedTechnicalAccesses.ToArrayAsync());
            Assert.Empty(await db.AccountTechnicalPermissionAssignments.ToArrayAsync());
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SapOriginMismatchPublishesNothingAndPreservesEarlierEvidence()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedSapCaptureAsync(fixture);
        await using (var db = fixture.CreateContext()) await SapCapture(db).CaptureAsync(seed.Connector, new(false, "Lectura inicial"));
        await SetSapCaptureModeAsync(fixture, "originchangedperiod");
        await using (var db = fixture.CreateContext())
            await Assert.ThrowsAsync<InvalidOperationException>(() => SapCapture(db).CaptureAsync(seed.Connector, new(false, "Lecturas discrepantes")));
        await using var verify = fixture.CreateContext();
        var failed = await verify.ConnectorRuns.SingleAsync(x => x.Status == "Failed");
        Assert.False(await verify.DetectedAccounts.AnyAsync(x => x.ConnectorRunId == failed.Id));
        Assert.False(await verify.DetectedTechnicalAccesses.AnyAsync(x => x.ConnectorRunId == failed.Id));
        Assert.False(await verify.ConnectorRawSnapshots.AnyAsync(x => x.ConnectorRunId == failed.Id));
        Assert.Equal("Present", (await verify.AccountTechnicalPermissionAssignments.SingleAsync()).ObservedState);
    }
}
