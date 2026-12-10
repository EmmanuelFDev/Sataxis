using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Infrastructure.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Infrastructure.Data;
using SATAxis.Api.Controllers;
using SATAxis.Application.Certification;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using Microsoft.AspNetCore.Mvc;

namespace SATAxis.Application.Tests;

public sealed partial class AccountDiscoveryServiceSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("SqlTable")]
    [InlineData("Custom")]
    public async Task SqlDiscoveryKeepsTheNativeErrorAndConnectorInFrozenCoverage(string source)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        var services = new ServiceCollection(); services.AddScoped(_ => fixture.CreateContext());
        using var provider = services.BuildServiceProvider();
        var directory = Path.Combine(Path.GetTempPath(), "SATAxisSqlDiscoveryDiagnostic_" + Guid.NewGuid().ToString("N"));
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            { ["SATAxis:Logging:ExternalErrorsDirectory"] = directory }).Build();
        var errors = new ExternalOperationErrorDiagnostics(provider.GetRequiredService<IServiceScopeFactory>(),
            PartialUpdateSqlFixture.CurrentUser(), configuration, NullLogger<ExternalOperationErrorDiagnostics>.Instance);
        Guid runId;
        try
        {
            await using (var db = fixture.CreateContext())
            {
                var connector = await db.Connectors.SingleAsync();
                var config = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(connector.OperationalConfigurationJson)!;
                config["accountSource"] = JsonSerializer.SerializeToElement(source);
                config["accountTable"] = JsonSerializer.SerializeToElement("TablaInexistenteDePrueba");
                config["accountEnumerationQuery"] = JsonSerializer.SerializeToElement("SELECT Id AS ExternalAccountId, Username AS AccountName FROM dbo.TablaInexistenteDePrueba");
                connector.OperationalConfigurationJson = JsonSerializer.Serialize(config);
                await db.SaveChangesAsync();
                var result = await Service(db, errors: errors).PrepareAsync(seed.Run, [seed.Person],
                    new Dictionary<long, IReadOnlyList<long>> { [seed.Connector] = [seed.Application] });
                var diagnostic = Assert.Single(result.Coverage).Diagnostic;
                Assert.NotNull(diagnostic);
                Assert.Equal(connector.PublicId, diagnostic.Context.ConnectorId);
                Assert.Contains(diagnostic.Causes, cause => cause.NativeCode == "208");
                runId = (await db.CertificationCampaignRuns.SingleAsync()).PublicId;
            }
            await using var verify = fixture.CreateContext();
            var restored = Assert.Single(await Service(verify).ReadRunAsync(runId));
            Assert.False(restored.EnumerationComplete);
            Assert.Equal(0, restored.EnumeratedCount);
            Assert.Equal("SQL Server", restored.Diagnostic!.Context.Provider);
            Assert.Contains(restored.Diagnostic.Causes, cause => cause.NativeCode == "208");
            Assert.Contains("TablaInexistenteDePrueba", restored.Error);
            var log = await verify.AuditLogs.SingleAsync(row => row.Action == "ExternalOperationFailed");
            Assert.Contains(restored.Diagnostic.Id.ToString(), log.NewValuesJson);
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task DiscoveryOnlyFailureCanBeRetriedWithoutRewritingHistoryOrInventingCaptureFailures()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        var campaignId = await ConfigureCertificationAsync(fixture, seed);
        Guid failedRunId;
        Guid retryJobId;
        string originalItems;
        await using (var db = fixture.CreateContext())
        {
            await db.Database.ExecuteSqlRawAsync("DROP TABLE dbo.DiscoveryUsers;");
            var audit = PartialUpdateSqlFixture.Audit(db); var secrets = new TestProtector();
            var capture = new ConnectorCaptureService(db, new ExternalSqlReadService(), secrets, audit,
                NullLogger<ConnectorCaptureService>.Instance);
            var service = new CertificationCampaignApplicationService(db, new(), audit, capture, null!,
                PartialUpdateSqlFixture.CurrentUser(), accountDiscovery: Service(db));
            var result = await service.ExecuteAsync(campaignId, "Prueba de descubrimiento fallido");
            failedRunId = result.Run.Id;
            Assert.Equal(0, result.Run.UnavailableEvidenceSourceCount);
            Assert.Equal(1, result.Run.RetryableDiscoverySourceCount);
            Assert.Equal("Aplicación de prueba", Assert.Single(Assert.Single(result.Incidents!).Incident.Applications));
            var plan = await service.GetRetryFailedSourcesQueuePlanAsync(failedRunId);
            Assert.Equal((await db.Connectors.SingleAsync()).PublicId, Assert.Single(plan.Connectors).ConnectorPublicId);
            db.Add(new SystemParameter { Key = GovernanceParameterKeys.OperationReasonMode, Value = "Required" });
            await db.SaveChangesAsync();
            var controller = new CertificationCampaignOperationsController(service, new ExecutionQueueService(db));
            Assert.Equal(400, Assert.IsType<ObjectResult>((await controller.RetryFailedSources(
                failedRunId, new CertificationRunActionRequest(null), default)).Result).StatusCode);
            Assert.Equal(202, Assert.IsType<ObjectResult>((await controller.RetryFailedSources(
                failedRunId, new CertificationRunActionRequest("Reintentar las fuentes tras reparar el descubrimiento"), default)).Result).StatusCode);
            retryJobId = (await db.ExecutionQueueItems.SingleAsync(x => x.JobType == CertificationCampaignQueueJobTypes.RetryFailedSources)).PublicId;
            var retryJob = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == retryJobId);
            Assert.Contains("Reintentar las fuentes tras reparar el descubrimiento", retryJob.PayloadJson);
            Assert.Equal("Reintentar las fuentes tras reparar el descubrimiento",
                (await db.AuditLogs.SingleAsync(x => x.Action == "RequestCertificationFailedSourcesRetry")).Justification);
            Assert.Equal(202, Assert.IsType<ObjectResult>((await controller.Remediate(
                failedRunId, new CertificationRemediationBatchRequest("Reprocesar las tareas de la ejecución"), default)).Result).StatusCode);
            Assert.Equal("Reprocesar las tareas de la ejecución",
                (await db.AuditLogs.SingleAsync(x => x.Action == "RequestCertificationRunRemediation")).Justification);
            originalItems = JsonSerializer.Serialize(await db.CertificationItems.AsNoTracking().OrderBy(x => x.Id).ToArrayAsync());
        }
        await using (var db = fixture.CreateContext())
        {
            await db.Database.ExecuteSqlRawAsync("CREATE TABLE dbo.DiscoveryUsers (Id int PRIMARY KEY, Username nvarchar(256)); INSERT dbo.DiscoveryUsers VALUES (1,N'nova\\jperez'),(2,N'otra'),(3,N'servicio');");
            var audit = PartialUpdateSqlFixture.Audit(db); var secrets = new TestProtector();
            var capture = new ConnectorCaptureService(db, new ExternalSqlReadService(), secrets, audit,
                NullLogger<ConnectorCaptureService>.Instance);
            var service = new CertificationCampaignApplicationService(db, new(), audit, capture, null!,
                PartialUpdateSqlFixture.CurrentUser(), accountDiscovery: Service(db));
            var retried = await service.RetryFailedSourcesAsync(failedRunId, "Reintento de descubrimiento", executionQueueItemPublicId: retryJobId);
            Assert.Equal(failedRunId, retried.Run.RetryOfRunId);
            Assert.Equal(0, retried.Run.RetryableDiscoverySourceCount);
            Assert.DoesNotContain(retried.Incidents!, row => row.Incident.ReasonCode == "AccountDiscoveryIncomplete");
        }
        await using var verify = fixture.CreateContext();
        var original = await verify.CertificationCampaignRuns.SingleAsync(x => x.PublicId == failedRunId);
        Assert.Equal(originalItems, JsonSerializer.Serialize(await verify.CertificationItems.AsNoTracking()
            .Where(x => x.CertificationCampaignRunId == original.Id).OrderBy(x => x.Id).ToArrayAsync()));
        var discoveries = await verify.AccountDiscoveryExecutions.OrderBy(x => x.Id).ToArrayAsync();
        Assert.False(discoveries[0].EnumerationComplete);
        Assert.True(discoveries[1].EnumerationComplete);
        Assert.Null(discoveries[1].InheritedExecutionId);
        var application = await verify.BusinessApplications.SingleAsync();
        application.Name = "Nombre posterior que no debe reemplazar la historia";
        await verify.SaveChangesAsync();
        var historical = await new CertificationCampaignApplicationService(verify, new(), PartialUpdateSqlFixture.Audit(verify),
            null!, null!, PartialUpdateSqlFixture.CurrentUser()).GetRunAsync(failedRunId);
        Assert.Equal("Aplicación de prueba", Assert.Single(Assert.Single(historical!.Incidents!).Incident.Applications));
        Assert.Equal(1, historical.Run.RetryableDiscoverySourceCount);
        Assert.Equal(0, historical.Run.UnavailableEvidenceSourceCount);
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("SapRoles")]
    [InlineData("SapHana")]
    public async Task FailedSapDiscoveryPersistsItsDiagnosticInFrozenCoverage(string type)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await ConfigureSapDiscoveryAsync(fixture, seed.Connector, seed.Person, "diagnosticfailure");
        Guid runId;
        await using (var db = fixture.CreateContext())
        {
            (await db.TechnicalConnections.SingleAsync()).Type = type;
            await db.SaveChangesAsync();
            var result = await SapDiscoveryService(db).PrepareAsync(seed.Run, [seed.Person],
                new Dictionary<long, IReadOnlyList<long>> { [seed.Connector] = [seed.Application] });
            Assert.Equal("NOT_AUTHORIZED", Assert.Single(Assert.Single(result.Coverage).Diagnostic!.Causes).NativeCode);
            runId = (await db.CertificationCampaignRuns.SingleAsync()).PublicId;
        }
        await using var verify = fixture.CreateContext();
        var discovery = Assert.Single(await SapDiscoveryService(verify).ReadRunAsync(runId));
        Assert.False(discovery.EnumerationComplete);
        Assert.Equal("RFC_READ_TABLE", discovery.Diagnostic!.Context.RfcName);
        Assert.Equal("USR02", discovery.Diagnostic.Context.TableName);
        Assert.Equal(type, discovery.Diagnostic.Context.Provider);
        Assert.Equal("NOT_AUTHORIZED", Assert.Single(discovery.Diagnostic.Causes).NativeCode);
        var json = (await verify.AccountDiscoveryExecutions.SingleAsync()).PersonCoverageJson;
        Assert.DoesNotContain("Clave ficticia", json);
        Assert.DoesNotContain("TECNICO", json);
    }
}
