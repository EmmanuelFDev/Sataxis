using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Certification;
using SATAxis.Application.Connectors;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class ConnectorRunPlatformSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ConsolePreviewPersistsTheRegistrationPlatformOnSuccessAndFailure()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        Guid connectorId;
        long[] platforms;
        await using (var db = fixture.CreateContext())
        {
            await ExplicitGovernanceTestPolicies.ImmediateAsync(db, nameof(TechnicalConnection));
            var first = new TechnicalPlatform { Code = "PREVIEW_A", Name = "Plataforma A" };
            var second = new TechnicalPlatform { Code = "PREVIEW_B", Name = "Plataforma B" };
            db.AddRange(first, second);
            await db.SaveChangesAsync();
            platforms = [first.Id, second.Id];
            var connection = new TechnicalConnection { Code = "PREVIEW", Name = "Conexión",
                TechnicalPlatformId = first.Id, Type = TechnicalConnectionTypes.SqlServer };
            db.Add(connection);
            await db.SaveChangesAsync();
            var connector = new Connector { Code = "PREVIEW", Name = "Conector", TechnicalConnectionId = connection.Id };
            db.Add(connector);
            await db.SaveChangesAsync();
            connectorId = connector.PublicId;
        }
        for (var index = 0; index < platforms.Length; index++)
        {
            await using (var db = fixture.CreateContext())
            {
                var reader = new PreviewReader(fail: index == 1);
                var service = new ConnectorConsoleApplicationService(db, reader, null!, PartialUpdateSqlFixture.Audit(db));
                var response = await service.PreviewAsync(connectorId, null);
                Assert.Equal(index == 0 ? UseCaseHttpStatus.Ok : UseCaseHttpStatus.BadRequest, response.Status);
                Assert.Equal(1, reader.Calls);
            }
            await using (var db = fixture.CreateContext())
            {
                var runs = await db.ConnectorRuns.OrderBy(x => x.Id).ToArrayAsync();
                Assert.Equal(index + 1, runs.Length);
                Assert.Equal(platforms[0], runs[0].TechnicalPlatformId);
                Assert.Equal(platforms[index], runs[index].TechnicalPlatformId);
                Assert.Equal(index == 0 ? ConnectorRunStatuses.Completed : ConnectorRunStatuses.Failed, runs[index].Status);
                if (index == 0)
                {
                    var connection = await db.TechnicalConnections.SingleAsync();
                    var platform = await db.TechnicalPlatforms.SingleAsync(x => x.Id == platforms[1]);
                    var changed = await new TechnicalConnectionConsoleApplicationService(db, null!, PartialUpdateSqlFixture.Audit(db))
                        .PatchAsync(connection.PublicId, JsonSerializer.SerializeToElement(new {
                            rowVersion = Convert.ToBase64String(connection.RowVersion),
                            changes = new { technicalPlatformId = platform.PublicId }
                        }));
                    Assert.Equal(UseCaseHttpStatus.Ok, changed.Status);
                }
            }
        }
    }

    private sealed class PreviewReader(bool fail) : IExternalSqlReadService
    {
        public int Calls { get; private set; }

        public Task<ExternalSqlPreviewResult> PreviewAsync(IReadOnlyDictionary<string, object?> configuration,
            CancellationToken cancellationToken = default)
        {
            Calls++;
            if (fail) throw new InvalidOperationException("Fallo controlado del lector de prueba.");
            return Task.FromResult(new ExternalSqlPreviewResult([], "Prueba", "", []));
        }

        public Task<IReadOnlyList<ExternalSqlAccessObservation>> ReadAccessesAsync(string configurationJson,
            CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Esta prueba sólo admite validar la conexión.");

        public Task<IReadOnlyList<ExternalSqlAccessObservation>> ReadAccessesForExternalAccountIdsAsync(
            string configurationJson, IReadOnlyCollection<string> externalAccountIds,
            CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Esta prueba no debe leer accesos de Cuentas.");
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task HistoricalRunRetainsItsPlatformAndRejectsPhysicalDeletionAfterReclassification()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        long historicalPlatformId;
        long runId;
        await using (var db = fixture.CreateContext())
        {
            var original = new TechnicalPlatform { Code = "ORIGINAL", Name = "Original" };
            var current = new TechnicalPlatform { Code = "ACTUAL", Name = "Actual" };
            db.AddRange(original, current);
            await db.SaveChangesAsync();
            historicalPlatformId = original.Id;
            var connection = new TechnicalConnection { Code = "CONEXION", Name = "Conexión", TechnicalPlatformId = original.Id };
            db.Add(connection);
            await db.SaveChangesAsync();
            var connector = new Connector { Code = "CONECTOR", Name = "Conector", TechnicalConnectionId = connection.Id };
            db.Add(connector);
            await db.SaveChangesAsync();
            var run = new ConnectorRun { RunNumber = "HISTORIA", ConnectorId = connector.Id,
                TechnicalConnectionId = connection.Id, TechnicalPlatformId = original.Id };
            db.Add(run);
            await db.SaveChangesAsync();
            runId = run.Id;
            connection.TechnicalPlatformId = current.Id;
            original.IsDeleted = true;
            run.IsDeleted = true;
            await db.SaveChangesAsync();
        }
        await using (var db = fixture.CreateContext())
        {
            var run = await db.ConnectorRuns.IgnoreQueryFilters().Include(x => x.TechnicalPlatform)
                .SingleAsync(x => x.Id == runId);
            Assert.Equal(historicalPlatformId, run.TechnicalPlatformId);
            Assert.Equal("Original", run.TechnicalPlatform!.Name);
            var error = await Assert.ThrowsAsync<SqlException>(() => db.TechnicalPlatforms.IgnoreQueryFilters()
                .Where(x => x.Id == historicalPlatformId).ExecuteDeleteAsync());
            Assert.Equal(547, error.Number);
            Assert.Contains("FK_ConnectorRun_TechnicalPlatform", error.Message);
        }
        await using (var db = fixture.CreateContext())
        {
            Assert.True(await db.TechnicalPlatforms.IgnoreQueryFilters().AnyAsync(x => x.Id == historicalPlatformId));
            Assert.Equal(historicalPlatformId, await db.ConnectorRuns.IgnoreQueryFilters()
                .Where(x => x.Id == runId).Select(x => x.TechnicalPlatformId).SingleAsync());
        }
    }

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public async Task HistoricalRunPlatformSurvivesConnectionReclassificationWithoutChangingObservationScope()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        Guid certificationRunId;
        long platformAId;
        await using (var db = fixture.CreateContext())
        {
            Assert.False(db.Database.HasPendingModelChanges());
            Assert.NotNull(db.Model.FindEntityType(typeof(ConnectorRun))!.FindProperty("TechnicalPlatformId"));
            Assert.Equal(1, await db.Database.SqlQueryRaw<int>("""
                SELECT COUNT(*) AS [Value] FROM sys.columns
                WHERE object_id = OBJECT_ID(N'sataxis.ConnectorRun') AND name = N'TechnicalPlatformId'
                """).SingleAsync());
            Assert.Equal(1, await db.Database.SqlQueryRaw<int>("""
                SELECT COUNT(*) AS [Value] FROM sys.indexes
                WHERE object_id = OBJECT_ID(N'sataxis.ConnectorRun') AND name = N'IX_ConnectorRun_TechnicalPlatformId'
                """).SingleAsync());
            Assert.Equal(1, await db.Database.SqlQueryRaw<int>("""
                SELECT COUNT(*) AS [Value] FROM sys.indexes
                WHERE object_id = OBJECT_ID(N'sataxis.ConnectorRun')
                  AND name = N'IX_ConnectorRun_TechnicalConnectionId' AND is_disabled = 0
                """).SingleAsync());
            Assert.Equal(1, await db.Database.SqlQueryRaw<int>("""
                SELECT COUNT(*) AS [Value] FROM sys.foreign_keys
                WHERE parent_object_id = OBJECT_ID(N'sataxis.ConnectorRun')
                  AND referenced_object_id = OBJECT_ID(N'sataxis.TechnicalConnection')
                  AND is_disabled = 0 AND is_not_trusted = 0
                """).SingleAsync());
            Assert.Equal(1, await db.Database.SqlQueryRaw<int>("""
                SELECT COUNT(*) AS [Value] FROM sys.foreign_keys
                WHERE name = N'FK_ConnectorRun_TechnicalPlatform'
                  AND is_disabled = 0 AND is_not_trusted = 0 AND delete_referential_action = 0
                """).SingleAsync());

            var platformA = new TechnicalPlatform { Code = "PLATAFORMA_A", Name = "Plataforma A" };
            var platformB = new TechnicalPlatform { Code = "PLATAFORMA_B", Name = "Plataforma B" };
            var campaign = new CertificationCampaign { Code = "CERT_EJECUCIONES", Name = "Certificación de ejecuciones" };
            db.AddRange(platformA, platformB, campaign);
            await db.SaveChangesAsync();
            platformAId = platformA.Id;
            Assert.True(platformAId > 0 && platformB.Id > 0 && campaign.Id > 0);

            var connectionA = new TechnicalConnection
                { Code = "CONEXION_A", Name = "Conexión A", TechnicalPlatformId = platformA.Id };
            var connectionB = new TechnicalConnection
                { Code = "CONEXION_B", Name = "Conexión B", TechnicalPlatformId = platformB.Id };
            var certificationRun = new CertificationCampaignRun
            {
                CertificationCampaignId = campaign.Id, RunNumber = "CERT_EJECUCIONES_1",
                Status = CertificationCampaignRunStatuses.PendingVerification, ScopeSnapshotJson = "{}"
            };
            db.AddRange(connectionA, connectionB, certificationRun);
            await db.SaveChangesAsync();
            Assert.True(connectionA.Id > 0 && connectionB.Id > 0 && certificationRun.Id > 0);
            certificationRunId = certificationRun.PublicId;

            var connector = new Connector
                { Code = "CONECTOR_B", Name = "Conector de prueba", TechnicalConnectionId = connectionB.Id };
            db.Add(connector);
            await db.SaveChangesAsync();
            Assert.True(connector.Id > 0);

            // Se simula la reclasificación en el fixture; la API conserva su bloqueo.
            // Ni la conexión actual ni la del conector deben reclasificar la evidencia anterior.
            var runA = new ConnectorRun
            {
                RunNumber = "EJECUCION_A", ConnectorId = connector.Id, TechnicalConnectionId = connectionA.Id,
                TechnicalPlatformId = connectionA.TechnicalPlatformId,
                Status = ConnectorRunStatuses.CompletedWithWarnings
            };
            db.Add(runA);
            await db.SaveChangesAsync();
            connectionA.TechnicalPlatformId = platformB.Id;
            await db.SaveChangesAsync();
            var runB = new ConnectorRun
            {
                RunNumber = "EJECUCION_B", ConnectorId = connector.Id, TechnicalConnectionId = connectionA.Id,
                TechnicalPlatformId = connectionA.TechnicalPlatformId,
                Status = ConnectorRunStatuses.CompletedWithWarnings
            };
            db.Add(runB);
            await db.SaveChangesAsync();
            Assert.True(runA.Id > 0 && runB.Id > 0);
            certificationRun.EvidenceSourcesJson = JsonSerializer.Serialize(new[] { runA, runB }.Select(run =>
                new CertificationEvidenceSourceResult(connector.PublicId, connector.Code, connector.Name,
                    "SqlServer", run.Status, run.PublicId, 0, 2, 0, 1,
                    DateTimeOffset.UtcNow, "Accesos externos sin clasificar", AbsenceEvidenceComplete: true)));
            db.AddRange(
                new DetectedTechnicalAccess
                {
                    ConnectorRunId = runA.Id, TechnicalAccessCode = "DESDE_EJECUCION_A",
                    ExternalTechnicalAccessId = "externo-a", Source = "SQLUnmapped"
                },
                new DetectedTechnicalAccess
                {
                    ConnectorRunId = runB.Id, TechnicalAccessCode = "DESDE_EJECUCION_B",
                    ExternalTechnicalAccessId = "externo-b", Source = "SQLUnmapped"
                },
                new DetectedTechnicalAccess
                {
                    ConnectorRunId = runA.Id, TechnicalPlatformId = platformB.Id, TechnicalAccessCode = "PLATAFORMA_PROPIA",
                    ExternalTechnicalAccessId = "externo-propio", Source = "SQLUnmapped"
                },
                new DetectedTechnicalAccess
                {
                    ConnectorRunId = runA.Id, TechnicalPlatformId = platformA.Id, TechnicalAccessCode = "ALCANCE_A",
                    ExternalTechnicalAccessId = "externo-alcance", Source = "SQLUnmapped"
                });
            runA.IsDeleted = true;
            connectionA.IsDeleted = true;
            platformA.IsDeleted = true;
            await db.SaveChangesAsync();
        }

        await using (var db = fixture.CreateContext())
        {
            var runs = await db.ConnectorRuns.IgnoreQueryFilters().OrderBy(x => x.RunNumber).ToArrayAsync();
            Assert.Equal(runs[0].TechnicalConnectionId, runs[1].TechnicalConnectionId);
            Assert.Equal(platformAId, runs[0].TechnicalPlatformId);
            Assert.NotEqual(runs[0].TechnicalPlatformId, runs[1].TechnicalPlatformId);
            var service = new CertificationCampaignApplicationService(db, null!, null!, null!, null!,
                PartialUpdateSqlFixture.CurrentUser());
            var first = await service.GetUnclassifiedExternalAccessesAsync(certificationRunId, 1, 2);
            var second = await service.GetUnclassifiedExternalAccessesAsync(certificationRunId, 2, 2);
            Assert.NotNull(first);
            Assert.NotNull(second);
            Assert.Equal(4, first.TotalCount);
            Assert.Equal(4, second.TotalCount);
            Assert.Equal(1, first.Page);
            Assert.Equal(2, second.Page);
            Assert.Equal(2, first.Items.Count);
            Assert.Equal(2, second.Items.Count);
            var rows = first.Items.Concat(second.Items).ToDictionary(x => x.AccessCode);
            Assert.Equal("Plataforma A", rows["DESDE_EJECUCION_A"].TechnicalPlatformName);
            Assert.Equal("Plataforma B", rows["DESDE_EJECUCION_B"].TechnicalPlatformName);
            Assert.Equal("Plataforma B", rows["PLATAFORMA_PROPIA"].TechnicalPlatformName);
            Assert.Equal("Plataforma A", rows["ALCANCE_A"].TechnicalPlatformName);
            Assert.All(rows.Values, row =>
            {
                Assert.Equal("Sin Identidad asociada", row.PersonName);
                Assert.Equal("Sin Cuenta asociada", row.AccountName);
                Assert.Equal("Conector de prueba", row.ConnectorName);
                Assert.Equal("Sin correspondencia", row.Classification);
            });

            var certificationRun = await db.CertificationCampaignRuns.SingleAsync(x => x.PublicId == certificationRunId);
            certificationRun.ScopeSnapshotJson = JsonSerializer.Serialize(new { technicalPlatformIds = new[] { platformAId } });
            await db.SaveChangesAsync();
        }

        await using (var db = fixture.CreateContext())
        {
            var service = new CertificationCampaignApplicationService(db, null!, null!, null!, null!,
                PartialUpdateSqlFixture.CurrentUser());
            var filtered = await service.GetUnclassifiedExternalAccessesAsync(certificationRunId, 1, 2);
            Assert.NotNull(filtered);
            Assert.Equal(1, filtered.TotalCount);
            Assert.Equal("ALCANCE_A", Assert.Single(filtered.Items).AccessCode);
            Assert.Empty(await db.CertificationItems.IgnoreQueryFilters().ToListAsync());
            Assert.Empty(await db.AccessDeviations.IgnoreQueryFilters().ToListAsync());
        }
    }
}
