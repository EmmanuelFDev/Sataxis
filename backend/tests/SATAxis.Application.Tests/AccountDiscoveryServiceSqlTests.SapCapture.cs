using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Application.Connectors;
using SATAxis.Application.Certification;
using SATAxis.Application.Access;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;
using SATAxis.Infrastructure.Services.Sap;

namespace SATAxis.Application.Tests;

public sealed partial class AccountDiscoveryServiceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SapCaptureEmptyReadPreservesAnotherObservationSource()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedSapCaptureAsync(fixture);
        await using (var db = fixture.CreateContext())
        {
            (await db.TechnicalAccessResources.SingleAsync(x => x.ExternalReference == "Z_ROL")).BusinessApplicationId = null;
            await db.SaveChangesAsync();
            await SapCapture(db).CaptureAsync(seed.Connector, new(false, "Primera lectura"));
            await new TechnicalAccessAssignmentStateService(db).RecordObservedPermissionAsync(seed.AccountId, seed.PermissionId,
                TechnicalAccessAssignmentSourceContext.Observation(TechnicalAccessAssignmentSourceTypes.Connector,
                    "Connector:OTRO", "Connector:OTRO", "Observación independiente"));
            await db.SaveChangesAsync();
        }
        await SetSapCaptureModeAsync(fixture, "captureempty");
        await using (var db = fixture.CreateContext()) await SapCapture(db).CaptureAsync(seed.Connector, new(false, "Lectura sin roles"));
        await using var verify = fixture.CreateContext();
        Assert.Equal("Present", (await verify.AccountTechnicalPermissionAssignments.SingleAsync()).ObservedState);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SapCaptureRollsBackAllNormalizedEvidenceIfPersistenceFails()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedSapCaptureAsync(fixture);
        await using (var db = fixture.CreateContext())
        {
            await db.Database.ExecuteSqlRawAsync("CREATE TRIGGER sataxis.SapCaptureTestFailure ON sataxis.ConnectorRawSnapshot AFTER INSERT AS BEGIN THROW 51000, N'Fallo controlado de captura SAP', 1; END");
            await Assert.ThrowsAsync<InvalidOperationException>(() => SapCapture(db).CaptureAsync(seed.Connector, new(false, "Fallo SQL controlado")));
        }
        await using var verify = fixture.CreateContext();
        Assert.Empty(await verify.DetectedAccounts.ToArrayAsync());
        Assert.Empty(await verify.DetectedTechnicalAccesses.ToArrayAsync());
        Assert.Empty(await verify.ConnectorRawSnapshots.ToArrayAsync());
        Assert.Empty(await verify.AccountTechnicalPermissionAssignments.ToArrayAsync());
        Assert.Equal("Failed", (await verify.ConnectorRuns.SingleAsync()).Status);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SapCaptureAmbiguousCatalogPreservesObservationWithoutCreditingAbsence()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedSapCaptureAsync(fixture);
        await using (var db = fixture.CreateContext())
        {
            await SapCapture(db).CaptureAsync(seed.Connector, new(false, "Primera lectura"));
            var original = await db.TechnicalPermissions.SingleAsync();
            db.Add(new TechnicalPermission { Code = "ALIAS", Name = "Destino ambiguo", ConnectorId = original.ConnectorId,
                BusinessApplicationId = original.BusinessApplicationId, TechnicalAccessResourceId = original.TechnicalAccessResourceId,
                Action = original.Action, AccessMechanismId = original.AccessMechanismId });
            await db.SaveChangesAsync();
            await SapCapture(db).CaptureAsync(seed.Connector, new(false, "Catálogo ambiguo"));
        }
        await using var verify = fixture.CreateContext();
        Assert.Equal("Present", (await verify.AccountTechnicalPermissionAssignments.SingleAsync()).ObservedState);
        var snapshot = await verify.ConnectorRawSnapshots.Where(x => x.SourceType == "SapRoleInventory").OrderByDescending(x => x.Id).FirstAsync();
        using var content = JsonDocument.Parse(snapshot.ContentJson);
        Assert.Empty(content.RootElement.GetProperty("completeAccountIds").EnumerateArray());
        Assert.Equal("Bounded", content.RootElement.GetProperty("coverage").GetString());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SapCaptureCertificationCreditsOnlyCompleteAccountsInItsSelectedScope()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedSapCaptureAsync(fixture);
        // Una Cuenta sin roles no requiere catálogo ni lectura de Cuentas ajenas para acreditar su ausencia.
        await SetSapCaptureModeAsync(fixture, "captureemptycataloglimit");
        await using var db = fixture.CreateContext();
        var platformId = await db.TechnicalPlatforms.Select(x => x.Id).SingleAsync();
        var applicationId = await db.BusinessApplications.Select(x => x.Id).SingleAsync();
        var unresolved = new Account { Username = "NO_RESUELTA", TechnicalPlatformId = platformId };
        db.Add(unresolved); await db.SaveChangesAsync();
        var scope = new CertificationScope(new HashSet<long>(), new HashSet<long> { seed.AccountId, unresolved.Id },
            new HashSet<long>(), new HashSet<long>(), new HashSet<long>(), new HashSet<long> { platformId },
            new HashSet<long> { applicationId }, new HashSet<long>(), new HashSet<long>(), new HashSet<string>(), true, true, true, true, true);
        var result = await SapCapture(db).PrepareCertificationEvidenceAsync(scope);
        var source = Assert.Single(result.Sources);
        Assert.False(source.AbsenceEvidenceComplete);
        Assert.Equal(seed.AccountId, Assert.Single(source.AbsenceAccountIds!));
        db.ChangeTracker.Clear();
        Assert.Equal("JPEREZ", (await db.DetectedAccounts.SingleAsync()).Username);
        Assert.Empty(source.ConfirmedAbsentAccounts!);
        using var scopeEvidence = JsonDocument.Parse((await db.ConnectorRawSnapshots.SingleAsync()).ContentJson);
        Assert.Equal(JsonValueKind.Null, scopeEvidence.RootElement.GetProperty("roleCatalog").ValueKind);
        Assert.False(scopeEvidence.RootElement.GetProperty("roleCatalogComplete").GetBoolean());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SapCaptureRejectsIdentityChangesDuringRfcWithoutHoldingBusinessLocks()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedSapCaptureAsync(fixture);
        var id = Guid.NewGuid().ToString("N");
        var marker = Path.Combine(Path.GetTempPath(), "SATAxisSapCaptureTest_" + id);
        await SetSapCaptureModeAsync(fixture, "capturehold", id);
        try
        {
            await using var db = fixture.CreateContext();
            var capture = SapCapture(db).CaptureAsync(seed.Connector, new(false, "Cambio concurrente"));
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(6));
                while (!File.Exists(marker + ".entered")) await Task.Delay(20, timeout.Token);
                await using var concurrent = fixture.CreateContext();
                var account = await concurrent.Accounts.SingleAsync(x => x.Id == seed.AccountId, timeout.Token);
                account.Username = "RENOMBRADA";
                await concurrent.SaveChangesAsync(timeout.Token);
            }
            finally { await File.WriteAllTextAsync(marker + ".release", "Continuar"); }
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => capture);
            Assert.Contains("identidad", error.Message);
            await using var verify = fixture.CreateContext();
            Assert.Empty(await verify.DetectedAccounts.ToArrayAsync());
            Assert.Empty(await verify.AccountTechnicalPermissionAssignments.ToArrayAsync());
            Assert.Equal("Failed", (await verify.ConnectorRuns.SingleAsync()).Status);
        }
        finally { File.Delete(marker + ".entered"); File.Delete(marker + ".release"); }
    }
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SapCapturePersistsOnlyObservedRolesAndKeepsUnlinkedNamesWithoutCreatingAccounts()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedSapCaptureAsync(fixture);
        await using (var db = fixture.CreateContext())
        {
            var result = await SapCapture(db).CaptureAsync(seed.Connector, new(false, "Prueba SAP"));
            Assert.NotNull(result); Assert.Equal(2, result.TechnicalAccessCount); Assert.Equal(3, result.AccountCount);
            Assert.Equal(11, result.RecordsRead); // Cuatro roles del adaptador, tres Cuentas, dos asignaciones BAPI y dos orígenes AGR_USERS.
        }
        await using var verify = fixture.CreateContext();
        Assert.Single(await verify.Accounts.ToArrayAsync());
        Assert.Equal(3, await verify.DetectedAccounts.CountAsync());
        Assert.Equal(2, await verify.DetectedAccounts.CountAsync(x => x.AccountId == null && x.PersonId == null));
        var access = await verify.DetectedTechnicalAccesses.SingleAsync(x => x.AccountId == seed.AccountId);
        Assert.Equal(seed.PermissionId, access.TechnicalPermissionId); Assert.Equal("Z_ROL", access.ExternalTechnicalAccessId);
        Assert.Contains("20260101", access.RawJson);
        var unlinked = await verify.DetectedTechnicalAccesses.SingleAsync(x => x.AccountId == null);
        Assert.Null(unlinked.PersonId); Assert.Null(unlinked.TechnicalPermissionId); Assert.Null(unlinked.BusinessApplicationId);
        Assert.Equal("SapRoleUnlinkedAccount", unlinked.Source); Assert.Contains("001:SERVICIO", unlinked.RawJson);
        using var catalog = JsonDocument.Parse((await verify.ConnectorRawSnapshots.SingleAsync()).ContentJson);
        Assert.True(catalog.RootElement.GetProperty("roleCatalog").GetProperty("catalogComplete").GetBoolean());
        Assert.Contains("Z_SIN_USUARIOS", catalog.RootElement.GetProperty("roleCatalog").GetProperty("roleNames").EnumerateArray().Select(x => x.GetString()));
        Assert.Single(await verify.TechnicalPermissions.ToArrayAsync()); Assert.Empty(await verify.TechnicalRoles.ToArrayAsync());
        var assignment = await verify.AccountTechnicalPermissionAssignments.SingleAsync();
        Assert.Equal("Present", assignment.ObservedState); Assert.NotEqual("Present", assignment.DesiredState);
        Assert.Empty(await verify.ApplicationConnectorAccountRecipients.ToArrayAsync());
        Assert.Empty(await verify.AccessRemediationTasks.ToArrayAsync());
        var snapshot = await verify.ConnectorRawSnapshots.SingleAsync(x => x.SourceType == "SapRoleInventory");
        var publicSnapshot = await new ConnectorService(verify, SapCapture(verify)).GetSnapshotAsync(
            (await verify.ConnectorRuns.SingleAsync()).PublicId);
        Assert.NotNull(publicSnapshot); Assert.Equal(snapshot.ContentJson, publicSnapshot.ContentJson);
        using var content = JsonDocument.Parse(snapshot.ContentJson);
        Assert.Equal("Bounded", content.RootElement.GetProperty("coverage").GetString());
        Assert.Equal(seed.AccountId, Assert.Single(content.RootElement.GetProperty("completeAccountIds").EnumerateArray()).GetInt64());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SapCaptureEmptyCompleteAccountRetiresOnlyItsOwnConnectorObservation()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedSapCaptureAsync(fixture);
        await using (var db = fixture.CreateContext()) await SapCapture(db).CaptureAsync(seed.Connector, new(false, "Primera lectura"));
        await SetSapCaptureModeAsync(fixture, "captureempty");
        await using (var db = fixture.CreateContext()) await SapCapture(db).CaptureAsync(seed.Connector, new(false, "Lectura sin roles"));
        await using var verify = fixture.CreateContext();
        Assert.Equal("Absent", (await verify.AccountTechnicalPermissionAssignments.SingleAsync()).ObservedState);
        Assert.Empty(await verify.AccessRemediationTasks.ToArrayAsync());
        Assert.Equal(2, await verify.ConnectorRuns.CountAsync(x => x.Status != "Failed"));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SapCaptureIndirectOrUnknownValidityDoesNotRetirePreviousObservation()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedSapCaptureAsync(fixture);
        await using (var db = fixture.CreateContext()) await SapCapture(db).CaptureAsync(seed.Connector, new(false, "Primera lectura"));
        foreach (var mode in new[] { "indirect", "capturezerodate" })
        {
            await SetSapCaptureModeAsync(fixture, mode);
            await using var db = fixture.CreateContext();
            await SapCapture(db).CaptureAsync(seed.Connector, new(false, "Lectura con límite semántico"));
            db.ChangeTracker.Clear();
            Assert.Equal("Present", (await db.AccountTechnicalPermissionAssignments.SingleAsync()).ObservedState);
            var last = await db.ConnectorRawSnapshots.OrderByDescending(x => x.Id).FirstAsync();
            using var content = JsonDocument.Parse(last.ContentJson);
            Assert.Empty(content.RootElement.GetProperty("completeAccountIds").EnumerateArray());
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SapCaptureReadFailureKeepsPriorEvidenceAndDoesNotPublishPartialRows()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedSapCaptureAsync(fixture);
        await using (var db = fixture.CreateContext()) await SapCapture(db).CaptureAsync(seed.Connector, new(false, "Primera lectura"));
        await SetSapCaptureModeAsync(fixture, "inventoryverifyfailure");
        await using (var db = fixture.CreateContext())
            await Assert.ThrowsAsync<InvalidOperationException>(() => SapCapture(db).CaptureAsync(seed.Connector, new(false, "Lectura fallida")));
        await using var verify = fixture.CreateContext();
        var failed = await verify.ConnectorRuns.SingleAsync(x => x.Status == "Failed");
        Assert.False(await verify.DetectedAccounts.AnyAsync(x => x.ConnectorRunId == failed.Id));
        Assert.False(await verify.ConnectorRawSnapshots.AnyAsync(x => x.ConnectorRunId == failed.Id));
        Assert.Equal("Present", (await verify.AccountTechnicalPermissionAssignments.SingleAsync()).ObservedState);
    }

    private static ConnectorCaptureService SapCapture(SataxisDbContext db) => new(db, new ExternalSqlReadService(),
        new TestProtector(), PartialUpdateSqlFixture.Audit(db), NullLogger<ConnectorCaptureService>.Instance,
        sapRoles: new SapRoleClient(SapRoleClientTests.AdapterPath, Path.GetTempPath()));

    private static async Task<(Guid Connector, long AccountId, long PermissionId)> SeedSapCaptureAsync(PartialUpdateSqlFixture fixture)
    {
        var seed = await SeedAsync(fixture);
        await ConfigureSapDiscoveryAsync(fixture, seed.Connector, seed.Person);
        await using var db = fixture.CreateContext();
        var connector = await db.Connectors.Include(x => x.TechnicalConnection).SingleAsync();
        var mechanism = new ConnectorAccessMechanismConfiguration { Id = Guid.NewGuid(), Kind = "SapRoleProfile", Name = "Roles SAP" };
        var configuration = JsonNode.Parse(connector.OperationalConfigurationJson)!.AsObject();
        configuration["mechanisms"] = JsonSerializer.SerializeToNode(new[] { mechanism }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        connector.OperationalConfigurationJson = configuration.ToJsonString();
        await db.SaveChangesAsync();
        var account = await db.Accounts.SingleAsync();
        var link = await db.AccountTechnicalConnections.SingleAsync();
        link.ExternalAccountId = "001:JPEREZ"; link.ExternalAccountIdType = "SapClientUserName";
        link.ObservedAccountName = "JPEREZ"; link.ResolutionStatus = "NaturalKeyVerified";
        link.ExternalScope = ConnectorAccountIdentification.From(connector, 0).ExternalAccountScope;
        var resource = new TechnicalAccessResource { Code = "SAP-ROLE",
            BusinessApplicationId = seed.Application, TechnicalConnectionId = connector.TechnicalConnectionId,
            ResourceType = TechnicalAccessResourceTypes.PlatformRole, ExternalReferenceType = "SapRole", ExternalReference = "Z_ROL" };
        db.Add(resource); await db.SaveChangesAsync();
        var permission = new TechnicalPermission { Code = "SAP-ROLE", Name = "Rol SAP", ConnectorId = connector.Id,
            BusinessApplicationId = seed.Application, TechnicalAccessResourceId = resource.Id, Action = "SapRoleProfile", AccessMechanismId = mechanism.Id };
        db.Add(permission); await db.SaveChangesAsync();
        return (connector.PublicId, account.Id, permission.Id);
    }

    private static async Task SetSapCaptureModeAsync(PartialUpdateSqlFixture fixture, string mode, string? username = null)
    {
        await using var db = fixture.CreateContext();
        var connector = await db.Connectors.Include(x => x.TechnicalConnection).SingleAsync();
        var configuration = SapRoleClientTests.Configuration(mode);
        if (username is not null) configuration["username"] = username;
        connector.TechnicalConnection.ConfigurationJson = JsonSerializer.Serialize(configuration);
        await db.SaveChangesAsync();
        var link = await db.AccountTechnicalConnections.SingleAsync();
        link.ExternalScope = ConnectorAccountIdentification.From(connector, 0).ExternalAccountScope;
        await db.SaveChangesAsync();
    }
}
