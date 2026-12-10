using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Certification;

namespace SATAxis.Application.Tests;

public sealed partial class AccountDiscoveryServiceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SapInheritanceMissingAllChildrenCannotRetirePreviouslyObservedAccess()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedSapCaptureAsync(fixture);
        await using (var db = fixture.CreateContext()) await SapCapture(db).CaptureAsync(seed.Connector, new(false, "Observación previa"));
        await SetSapCaptureModeAsync(fixture, "inheritancemissingchildren");
        await using (var db = fixture.CreateContext()) await SapCapture(db).CaptureAsync(seed.Connector, new(false, "Compuesto sin hijos esperados por SAP"));
        await using var verify = fixture.CreateContext();
        var run = await verify.ConnectorRuns.OrderByDescending(x => x.Id).FirstAsync();
        using var snapshot = JsonDocument.Parse((await verify.ConnectorRawSnapshots.SingleAsync(x => x.ConnectorRunId == run.Id)).ContentJson);
        Assert.Empty(snapshot.RootElement.GetProperty("completeAccountIds").EnumerateArray());
        var account = await verify.DetectedAccounts.SingleAsync(x => x.ConnectorRunId == run.Id && x.AccountId == seed.AccountId);
        using var accountJson = JsonDocument.Parse(account.RawJson);
        Assert.Equal("UnresolvedCompositeState", accountJson.RootElement.GetProperty("CompositionResolution").GetString());
        Assert.Empty(accountJson.RootElement.GetProperty("Inheritance").EnumerateArray());
        Assert.False(await verify.DetectedTechnicalAccesses.AnyAsync(x => x.ConnectorRunId == run.Id && x.ExternalTechnicalAccessId == "Z_ROL"));
        Assert.Equal("Present", (await verify.AccountTechnicalPermissionAssignments.SingleAsync()).ObservedState);
    }

    [Theory, Trait("Category", "LiveConnector")]
    [InlineData("inheritance", "SapRoleCompositeAssignment", "Resolved", 2)]
    [InlineData("inheritancemixed", "SapRoleMixedAssignment", "Resolved", 2)]
    [InlineData("inheritancecoincident", "SapRoleMixedAssignment", "Resolved", 2)]
    [InlineData("inheritancemixedexpired", "SapRoleCompositeAssignment", "Resolved", 2)]
    [InlineData("inheritancemixedfuture", "SapRoleCompositeAssignment", "Resolved", 2)]
    [InlineData("inheritanceorphan", "SapRoleCompositeAssignment", "UnresolvedCompositeState", 0)]
    [InlineData("inheritanceperiod", "SapRoleCompositeAssignment", "UnresolvedCompositeState", 0)]
    public async Task SapInheritanceCaptureKeepsParentEvidenceWithoutDirectProjectionOrFalseAbsence(
        string mode, string source, string resolution, int parentCount)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedSapCaptureAsync(fixture);
        await using (var db = fixture.CreateContext()) await SapCapture(db).CaptureAsync(seed.Connector, new(false, "Observación directa previa"));
        await SetSapCaptureModeAsync(fixture, mode);
        await using (var db = fixture.CreateContext()) await SapCapture(db).CaptureAsync(seed.Connector, new(false, "Procedencia compuesta"));
        await using var verify = fixture.CreateContext();
        var run = await verify.ConnectorRuns.OrderByDescending(x => x.Id).FirstAsync();
        var child = await verify.DetectedTechnicalAccesses.SingleAsync(x => x.ConnectorRunId == run.Id && x.AccountId == seed.AccountId && x.ExternalTechnicalAccessId == "Z_ROL");
        Assert.Equal(source, child.Source); Assert.Null(child.TechnicalRoleId);
        Assert.Equal(parentCount > 0 ? seed.PermissionId : (long?)null, child.TechnicalPermissionId);
        Assert.Equal(parentCount > 0, child.BusinessApplicationId.HasValue);
        using var raw = JsonDocument.Parse(child.RawJson);
        using var evidence = JsonDocument.Parse(parentCount > 0 ? raw.RootElement.GetProperty("evidence").GetString()! : child.RawJson);
        Assert.Equal(resolution, evidence.RootElement.GetProperty("compositionResolution").GetString());
        Assert.Equal(parentCount, evidence.RootElement.GetProperty("inheritedFrom").GetArrayLength());
        Assert.False(evidence.RootElement.GetProperty("directAssignmentOnly").GetBoolean());
        if (parentCount > 0)
        {
            Assert.Equal(new[] { "Z_P1", "Z_P2" }, evidence.RootElement.GetProperty("inheritedFrom").EnumerateArray().Select(x => x.GetProperty("CompositeRoleName").GetString()));
            Assert.Equal(64, evidence.RootElement.GetProperty("compositionFingerprint").GetString()!.Length);
        }
        using var snapshot = JsonDocument.Parse((await verify.ConnectorRawSnapshots.SingleAsync(x => x.ConnectorRunId == run.Id)).ContentJson);
        Assert.Equal(parentCount > 0, snapshot.RootElement.GetProperty("completeAccountIds").EnumerateArray().Any());
        var account = await verify.DetectedAccounts.SingleAsync(x => x.ConnectorRunId == run.Id && x.AccountId == seed.AccountId);
        using var accountJson = JsonDocument.Parse(account.RawJson);
        Assert.Equal(parentCount, accountJson.RootElement.GetProperty("Inheritance").GetArrayLength());
        Assert.Equal(parentCount > 0 && source == "SapRoleCompositeAssignment" ? "Absent" : "Present",
            (await verify.AccountTechnicalPermissionAssignments.SingleAsync()).ObservedState);
        Assert.Equal("Absent", (await verify.AccountTechnicalPermissionAssignments.SingleAsync()).DesiredState);
        Assert.Empty(await verify.AccessRemediationTasks.ToArrayAsync());
        Assert.False(await verify.DetectedTechnicalAccesses.AnyAsync(x => x.ConnectorRunId == run.Id && x.AccountId == null && x.TechnicalPermissionId != null));
    }

    [Theory, Trait("Category", "LiveConnector")]
    [InlineData("inheritancescoped", true)]
    [InlineData("inheritancecoincidentscoped", true)]
    [InlineData("inheritancecatalogfailure", false)]
    public async Task SapInheritanceScopedCaptureReadsCatalogOnlyForSelectedAccountsAndFailsClosed(string mode, bool succeeds)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedSapCaptureAsync(fixture); await SetSapCaptureModeAsync(fixture, mode);
        await using var db = fixture.CreateContext();
        var scope = new CertificationScope(new HashSet<long>(), new HashSet<long> { seed.AccountId },
            new HashSet<long>(), new HashSet<long>(), new HashSet<long>(), new HashSet<long> { await db.TechnicalPlatforms.Select(x => x.Id).SingleAsync() },
            new HashSet<long> { await db.BusinessApplications.Select(x => x.Id).SingleAsync() }, new HashSet<long>(), new HashSet<long>(), new HashSet<string>(), true, true, true, true, true);
        var result = await SapCapture(db).PrepareCertificationEvidenceAsync(scope);
        db.ChangeTracker.Clear();
        var source = Assert.Single(result.Sources); Assert.Equal(succeeds, CertificationEvidenceSourceEvaluator.ProvesAbsence(source));
        if (!succeeds)
        {
            Assert.False(CertificationEvidenceSourceEvaluator.IsAvailable(source));
            Assert.Empty(await db.DetectedAccounts.ToArrayAsync()); Assert.Empty(await db.DetectedTechnicalAccesses.ToArrayAsync());
            Assert.Empty(await db.ConnectorRawSnapshots.ToArrayAsync()); return;
        }
        Assert.Contains(seed.AccountId, source.AbsenceAccountIds!);
        Assert.Equal("JPEREZ", (await db.DetectedAccounts.SingleAsync()).Username);
        using var snapshot = JsonDocument.Parse((await db.ConnectorRawSnapshots.SingleAsync()).ContentJson);
        Assert.False(snapshot.RootElement.GetProperty("accountInventoryComplete").GetBoolean());
        Assert.True(snapshot.RootElement.GetProperty("roleCatalogComplete").GetBoolean());
        Assert.Equal(2, snapshot.RootElement.GetProperty("accounts")[0].GetProperty("Inheritance").GetArrayLength());
        if (mode == "inheritancecoincidentscoped")
        {
            var child = await db.DetectedTechnicalAccesses.SingleAsync(x => x.ExternalTechnicalAccessId == "Z_ROL");
            Assert.Equal("SapRoleMixedAssignment", child.Source);
            using var raw = JsonDocument.Parse(child.RawJson);
            using var evidence = JsonDocument.Parse(raw.RootElement.GetProperty("evidence").GetString()!);
            Assert.True(evidence.RootElement.GetProperty("directAssignmentPresent").GetBoolean());
            Assert.False(evidence.RootElement.GetProperty("directAssignmentOnly").GetBoolean());
            Assert.Equal(2, evidence.RootElement.GetProperty("inheritedFrom").GetArrayLength());
            var assignment = await db.AccountTechnicalPermissionAssignments.SingleAsync();
            Assert.Equal(seed.AccountId, assignment.AccountId);
            Assert.Equal(seed.PermissionId, assignment.TechnicalPermissionId);
            Assert.Equal("Present", assignment.ObservedState);
            Assert.Equal("Absent", assignment.DesiredState);
        }
        else Assert.Empty(await db.AccountTechnicalPermissionAssignments.ToArrayAsync());
        Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
    }
}
