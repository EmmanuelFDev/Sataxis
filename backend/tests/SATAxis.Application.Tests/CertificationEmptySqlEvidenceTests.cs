using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Application.Certification;
using SATAxis.Application.Configuration;
using SATAxis.Application.Connectors;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class CertificationEmptySqlEvidenceTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task GeneralEmptyInventoryStillRequiresExplicitPermission()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var platform = new TechnicalPlatform { Code = "GENERAL", Name = "Plataforma vacía de prueba" };
        db.Add(platform);
        await db.SaveChangesAsync();
        var connection = new TechnicalConnection
        {
            Code = "GENERAL-CONNECTION", Name = "Conexión de prueba", TechnicalPlatformId = platform.Id,
            Type = TechnicalConnectionTypes.SqlServer
        };
        db.Add(connection);
        await db.SaveChangesAsync();
        var connector = new Connector
        {
            Code = "GENERAL-CONNECTOR", Name = "Conector de prueba", TechnicalConnectionId = connection.Id,
            OperationalConfigurationJson = "{\"mode\":\"TestData\"}"
        };
        db.Add(connector);
        await db.SaveChangesAsync();
        var capture = new ConnectorCaptureService(db, new ScopedSqlReader(false), new PlainSecretProtector(),
            PartialUpdateSqlFixture.Audit(db), NullLogger<ConnectorCaptureService>.Instance);
        var scope = CertificationScope.All with { TechnicalPlatformIds = new HashSet<long> { platform.Id } };
        var denied = await capture.PrepareCertificationEvidenceAsync(scope);
        Assert.False(denied.Succeeded);
        Assert.Single(denied.Errors);
        Assert.Contains("lectura general", Assert.Single(denied.Sources).Message);
        Assert.False(CertificationEvidenceSourceEvaluator.IsAvailable(denied.Sources[0]));

        connector.OperationalConfigurationJson = "{\"mode\":\"TestData\",\"allowEmpty\":true}";
        await db.SaveChangesAsync();
        var allowed = await capture.PrepareCertificationEvidenceAsync(scope);
        Assert.True(allowed.Succeeded);
        var source = Assert.Single(allowed.Sources);
        Assert.Equal(0, source.RecordsRead);
        Assert.True(source.AbsenceEvidenceComplete);
        Assert.True(CertificationEvidenceSourceEvaluator.IsAvailable(source));
        await using var verify = fixture.CreateContext();
        Assert.Equal(2, await verify.ConnectorRawSnapshots.CountAsync());
        Assert.All(await verify.ConnectorRuns.ToListAsync(), run => Assert.Equal(0, run.ErrorCount));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task UnresolvedTargetsPreserveWarningsAndCannotBecomeEmptyPlatformEvidence()
    {
        await VerifyCaptureAsync(accountExists: false, hasInventory: false, readFails: false, allowEmpty: false);
        await VerifyCaptureAsync(accountExists: false, hasInventory: false, readFails: false, allowEmpty: true);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ResolvedIdentityWithoutAccessObservationIsIncompleteRatherThanConnectionFailure()
        => await VerifyCaptureAsync(accountExists: true, hasInventory: false, readFails: false, allowEmpty: false);

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CompleteAccountInventoryWithoutPermissionsProvesAbsence()
        => await VerifyCaptureAsync(accountExists: true, hasInventory: true, readFails: false, allowEmpty: false);

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task TechnicalReadFailurePreservesItsCauseAndSingleError()
        => await VerifyCaptureAsync(accountExists: true, hasInventory: false, readFails: true, allowEmpty: false);

    private static async Task VerifyCaptureAsync(bool accountExists, bool hasInventory, bool readFails, bool allowEmpty)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        CertificationEvidencePreparationResult evidence;
        long accountId;
        var reader = new ScopedSqlReader(readFails);
        await using (var db = fixture.CreateContext())
        {
            var platform = new TechnicalPlatform { Code = "EMPTY-SQL", Name = "Plataforma de prueba" };
            var application = new BusinessApplication { Code = "EMPTY-APP", Name = "Aplicación de prueba" };
            db.AddRange(platform, application);
            await db.SaveChangesAsync();
            var connection = new TechnicalConnection
            {
                Code = "EMPTY-CONNECTION", Name = "Conexión de prueba", TechnicalPlatformId = platform.Id,
                Type = TechnicalConnectionTypes.SqlServer,
                ConfigurationJson = JsonSerializer.Serialize(new { connectionString = db.Database.GetConnectionString() })
            };
            db.Add(connection);
            await db.SaveChangesAsync();
            await db.Database.ExecuteSqlRawAsync("CREATE TABLE dbo.EmptyEvidenceAccounts (Id int NOT NULL PRIMARY KEY, UserName nvarchar(128) NOT NULL UNIQUE);");
            if (accountExists)
                await db.Database.ExecuteSqlRawAsync("INSERT dbo.EmptyEvidenceAccounts VALUES (1,N'jacosta');");
            var connector = new Connector
            {
                Code = "EMPTY-CONNECTOR", Name = "Conector de prueba", TechnicalConnectionId = connection.Id,
                OperationalConfigurationJson = JsonSerializer.Serialize(new
                {
                    accountSource = "SqlTable", accountTable = "EmptyEvidenceAccounts",
                    accountIdColumn = "Id", accountNameColumn = "UserName", allowEmpty,
                    mechanisms = hasInventory ? new[] { new ConnectorAccessMechanismConfiguration { Id = Guid.NewGuid(),
                        Name = "Accesos", Kind = "SqlEntitlementTable", Table = "EmptyEvidenceAccess",
                        AccountColumn = "UserName", AccessColumn = "PermissionCode" } } : []
                })
            };
            var account = new Account { TechnicalPlatformId = platform.Id, Username = "jacosta" };
            db.AddRange(connector, account);
            await db.SaveChangesAsync();
            db.Add(new BusinessApplicationConnector { BusinessApplicationId = application.Id, ConnectorId = connector.Id });
            await db.SaveChangesAsync();
            accountId = account.Id;
            var secrets = new PlainSecretProtector();
            var audit = PartialUpdateSqlFixture.Audit(db);
            var capture = new ConnectorCaptureService(db, reader, secrets, audit,
                NullLogger<ConnectorCaptureService>.Instance,
                accessImpact: new AccessImpactService(db, audit, null!, secrets));
            evidence = await capture.PrepareCertificationEvidenceAsync(CertificationScope.All with
            {
                AccountIds = new HashSet<long> { account.Id },
                TechnicalPlatformIds = new HashSet<long> { platform.Id },
                BusinessApplicationIds = new HashSet<long> { application.Id }
            }, populationResolved: true);
        }

        var source = Assert.Single(evidence.Sources);
        await using var verify = fixture.CreateContext();
        var run = await verify.ConnectorRuns.SingleAsync(x => x.PublicId == source.RunId);
        Assert.Equal(run.Status, source.Status);
        Assert.Equal(run.ErrorCount, source.ErrorCount);
        Assert.Equal(run.WarningCount, source.WarningCount);
        Assert.Equal(1, source.TargetAccountCount);
        Assert.Equal(accountExists ? 1 : 0, reader.ScopedReads);
        Assert.DoesNotContain("plataforma vacía", source.Message);

        if (readFails)
        {
            Assert.False(evidence.Succeeded);
            Assert.Single(evidence.Errors);
            Assert.Equal(ConnectorRunStatuses.Failed, source.Status);
            Assert.Equal(1, source.ErrorCount);
            Assert.Contains(ScopedSqlReader.FailureMessage, source.Message);
            Assert.Single(await verify.ConnectorSyncErrors.Where(x => x.ConnectorRunId == run.Id).ToListAsync());
            Assert.False(CertificationEvidenceSourceEvaluator.IsAvailable(source));
            return;
        }

        Assert.True(evidence.Succeeded, string.Join("; ", evidence.Errors));
        Assert.Empty(evidence.Errors);
        Assert.Equal(0, source.ErrorCount);
        // La ausencia de la Cuenta aporta evidencia propia, sin probar ausencia de sus accesos.
        Assert.True((hasInventory || !accountExists) == CertificationEvidenceSourceEvaluator.IsAvailable(source), JsonSerializer.Serialize(source));
        Assert.Equal(hasInventory, CertificationEvidenceSourceEvaluator.ProvesAbsence(source, accountId));
        Assert.Equal(!hasInventory && accountExists, CertificationEvidenceSourceEvaluator.RequiresRetry(source));
        Assert.Equal(accountExists ? 0 : 1, source.ConfirmedAbsentAccounts!.Count);
        Assert.Equal(0, source.AssignmentCount);
        var snapshot = await verify.ConnectorRawSnapshots.SingleAsync(x => x.ConnectorRunId == run.Id && x.SourceType == "SqlAccessInventory");
        using var content = JsonDocument.Parse(snapshot.ContentJson);
        Assert.Equal(hasInventory ? "Complete" : "Bounded", content.RootElement.GetProperty("coverage").GetString());
        if (hasInventory)
        {
            Assert.Equal(ConnectorRunStatuses.Completed, source.Status);
            Assert.Equal(1, source.AccountCount);
            Assert.Equal(new[] { accountId }, source.AbsenceAccountIds);
            Assert.Empty(await verify.ConnectorSyncWarnings.Where(x => x.ConnectorRunId == run.Id).ToListAsync());
        }
        else
        {
            Assert.Equal(ConnectorRunStatuses.CompletedWithWarnings, source.Status);
            Assert.Equal(0, source.RecordsRead);
            Assert.Equal(0, source.AccountCount);
            Assert.Empty(source.AbsenceAccountIds!);
            Assert.Contains("Evidencia SQL capturada", source.Message);
            var warnings = await verify.ConnectorSyncWarnings.Where(x => x.ConnectorRunId == run.Id).ToListAsync();
            Assert.NotEmpty(warnings);
            Assert.Contains(warnings, warning => warning.Message.Contains("cobertura completa", StringComparison.OrdinalIgnoreCase));
            Assert.Empty(await verify.ConnectorSyncErrors.Where(x => x.ConnectorRunId == run.Id).ToListAsync());
        }
    }

    private sealed class ScopedSqlReader(bool readFails) : IExternalSqlReadService
    {
        public const string FailureMessage = "No se pudo leer SQL por un fallo de conexión de prueba.";
        public int ScopedReads { get; private set; }
        public Task<ExternalSqlPreviewResult> PreviewAsync(IReadOnlyDictionary<string, object?> configuration,
            CancellationToken cancellationToken = default) => throw new InvalidOperationException("No se debe ejecutar una previsualización.");
        public Task<IReadOnlyList<ExternalSqlAccessObservation>> ReadAccessesAsync(string configurationJson,
            CancellationToken cancellationToken = default) => throw new InvalidOperationException("No se debe ampliar la captura a toda la plataforma.");
        public Task<IReadOnlyList<ExternalSqlAccessObservation>> ReadAccessesForExternalAccountIdsAsync(
            string configurationJson, IReadOnlyCollection<string> externalAccountIds, CancellationToken cancellationToken = default)
        {
            ScopedReads++;
            Assert.Equal(new[] { "1" }, externalAccountIds);
            if (readFails) throw new InvalidOperationException(FailureMessage);
            return Task.FromResult<IReadOnlyList<ExternalSqlAccessObservation>>([]);
        }
    }

    private sealed class PlainSecretProtector : IConfigurationSecretProtector
    {
        public bool IsProtected(string? value) => false;
        public string Protect(string? plainText) => plainText ?? string.Empty;
        public string Unprotect(string? protectedOrPlainText) => protectedOrPlainText ?? string.Empty;
    }
}
