using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Application.Certification;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Diagnostics;
using SATAxis.Infrastructure.Services;
using Xunit.Abstractions;

namespace SATAxis.Application.Tests;

public sealed partial class AccountDiscoveryServiceSqlTests
{
    private readonly ITestOutputHelper _performanceOutput;
    public AccountDiscoveryServiceSqlTests(ITestOutputHelper performanceOutput) => _performanceOutput = performanceOutput;

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CertificationMeasuresRealSqlDiscoveryCaptureAndProjectionWithoutExpandingScope()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        var campaignId = await ConfigureCertificationAsync(fixture, seed);
        Guid connectorId;
        long accountId;
        await using (var db = fixture.CreateContext())
        {
            var connector = await db.Connectors.SingleAsync();
            connectorId = connector.PublicId;
            var known = new Account
            {
                PersonId = seed.Person, Username = "nova\\jperez",
                TechnicalPlatformId = connector.TechnicalConnection.TechnicalPlatformId
            };
            db.Add(known);
            await db.SaveChangesAsync();
            accountId = known.Id;
            db.Add(new AccountTechnicalConnection
            {
                AccountId = known.Id, ConnectorId = connector.Id, TechnicalConnectionId = connector.TechnicalConnectionId
            });
            await db.SaveChangesAsync();
            var audit = PartialUpdateSqlFixture.Audit(db);
            var secrets = new TestProtector();
            var capture = new ConnectorCaptureService(db, new ExternalSqlReadService(), secrets, audit,
                NullLogger<ConnectorCaptureService>.Instance, accessImpact: new AccessImpactService(db, audit, null!, secrets));
            await new CertificationCampaignApplicationService(db, new(), audit, capture, null!,
                PartialUpdateSqlFixture.CurrentUser(), accountDiscovery: Service(db)).ExecuteAsync(campaignId, "Prueba SQL");
            Assert.Empty(db.ChangeTracker.Entries<DetectedTechnicalAccess>());
            Assert.Empty(db.ChangeTracker.Entries<DetectedAccount>());
            Assert.Empty(db.ChangeTracker.Entries<DetectedIdentity>());
        }
        await using var verify = fixture.CreateContext();
        var entry = await verify.CertificationCampaignEvents.SingleAsync(x => x.Stage == CertificationPerformanceWriter.EventStage);
        var report = JsonSerializer.Deserialize<CertificationPerformanceReport>(entry.DetailsJson)!;
        _performanceOutput.WriteLine("Medición con Conector SQL real aislado: " + JsonSerializer.Serialize(report));
        Assert.Equal("Completada", report.Outcome);
        Assert.NotEmpty(report.IdentityGraphSamples);
        Assert.Equal(0, report.DroppedIdentityGraphSamples);
        Assert.Contains(report.IdentityGraphSamples, x => x.ConnectorId == connectorId && x.TrackedEntities > 0);
        Assert.Contains(report.Measurements, x => x.Phase == "identidad.persistencia.deteccion.ef");
        foreach (var phase in new[]
        {
            "descubrimiento.fuente", "descubrimiento.lecturaycomparacion", "descubrimiento.verificacionexterna",
            "descubrimiento.aplicacionlocal", "descubrimiento.esperabloqueomodelo",
            "captura.fuente", "captura.esperabloqueoconector", "captura.registro",
            "captura.sql.identificacioninicial", "captura.sql.verificacionruta",
            "captura.sql.lecturaexterna", "captura.sql.normalizacion", "captura.sql.guardarobservaciones",
            "captura.sql.proyeccion", "captura.cierre",
            "identidad.parametros", "identidad.enlace", "identidad.relacion", "identidad.consultaexterna",
            "identidad.persistencia", "identidad.sql.apertura", "identidad.sql.continuidad", "identidad.sql.busqueda"
        })
        {
            var measurement = Assert.Single(report.Measurements.Where(x => x.Phase == phase));
            Assert.Equal(connectorId, measurement.ConnectorId);
            Assert.Equal(0, measurement.InterruptedInvocations);
            Assert.True(measurement.ElapsedMilliseconds >= 0);
        }
        Assert.Equal(1, report.Measurements.Single(x => x.Phase == "captura.sql.identificacioninicial").Invocations);
        Assert.Equal(1, report.Measurements.Single(x => x.Phase == "captura.sql.verificacionruta").Invocations);
        var released = Assert.Single(report.Measurements.Where(x => x.Phase == "captura.observaciones.liberarseguimiento"));
        Assert.Equal(connectorId, released.ConnectorId);
        Assert.Equal(0, released.InterruptedInvocations);
        Assert.Equal(await verify.DetectedAccounts.CountAsync() + await verify.DetectedTechnicalAccesses.CountAsync()
            + await verify.DetectedIdentities.CountAsync(), released.Items);
        Assert.True(released.Items > 0);
        var captureRun = await verify.ConnectorRuns.SingleAsync();
        Assert.Equal(captureRun.RecordsRead, report.Measurements.Single(x => x.Phase == "captura.sql.lecturaexterna").Items);
        Assert.Equal(accountId, (await verify.Accounts.SingleAsync()).Id);
        Assert.Equal(seed.Person, (await verify.Accounts.SingleAsync()).PersonId);
        Assert.Equal("1", (await verify.AccountTechnicalConnections.SingleAsync()).ExternalAccountId);
        Assert.Empty(await verify.ApplicationConnectorAccountRecipients.ToArrayAsync());
        Assert.Equal("Applied", (await verify.AccountDiscoveryObservations.SingleAsync()).Status);
        var run = await verify.CertificationCampaignRuns.SingleAsync(x => x.PublicId == report.RunId);
        Assert.Equal(CertificationCampaignRunStatuses.PendingVerification, run.Status);
        Assert.Equal("Sealed", (await verify.CertificationEvidencePackages.SingleAsync(x => x.CertificationCampaignRunId == run.Id)).Status);
    }
}
