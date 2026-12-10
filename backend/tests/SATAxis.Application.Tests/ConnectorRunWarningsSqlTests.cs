using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class ConnectorRunWarningsSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task RunWarningsReturnOnlyTheRequestedExecutionWithTheirPublicContract()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();

        Guid requestedRunId;
        Guid connectorId;
        await using (var db = fixture.CreateContext())
        {
            var platform = new TechnicalPlatform { Code = "WARNINGS", Name = "Plataforma de advertencias" };
            db.Add(platform);
            await db.SaveChangesAsync();

            var connection = new TechnicalConnection
            {
                Code = "WARNINGS",
                Name = "Conexión de advertencias",
                TechnicalPlatformId = platform.Id,
                Type = TechnicalConnectionTypes.GenericFile
            };
            db.Add(connection);
            await db.SaveChangesAsync();

            var connector = new Connector
            {
                Code = "WARNINGS",
                Name = "Conector de advertencias",
                TechnicalConnectionId = connection.Id
            };
            db.Add(connector);
            await db.SaveChangesAsync();
            connectorId = connector.PublicId;

            var requestedRun = new ConnectorRun
            {
                RunNumber = "RUN-WARNINGS-1",
                ConnectorId = connector.Id,
                TechnicalConnectionId = connection.Id,
                TechnicalPlatformId = platform.Id,
                Status = ConnectorRunStatuses.CompletedWithWarnings,
                WarningCount = 2
            };
            var otherRun = new ConnectorRun
            {
                RunNumber = "RUN-WARNINGS-2",
                ConnectorId = connector.Id,
                TechnicalConnectionId = connection.Id,
                TechnicalPlatformId = platform.Id,
                Status = ConnectorRunStatuses.CompletedWithWarnings,
                WarningCount = 1
            };
            db.AddRange(requestedRun, otherRun);
            await db.SaveChangesAsync();
            requestedRunId = requestedRun.PublicId;

            db.AddRange(
                new ConnectorSyncWarning
                {
                    ConnectorRunId = requestedRun.Id,
                    Code = "UNMAPPED_ACCESS",
                    Message = "Se encontraron accesos sin correspondencia."
                },
                new ConnectorSyncWarning
                {
                    ConnectorRunId = requestedRun.Id,
                    Code = "INCOMPLETE_COVERAGE",
                    Message = "La cobertura de la captura quedó incompleta."
                },
                new ConnectorSyncWarning
                {
                    ConnectorRunId = otherRun.Id,
                    Code = "OtherRun",
                    Message = "Esta advertencia pertenece a otra ejecución."
                });
            await db.SaveChangesAsync();
        }

        await using (var db = fixture.CreateContext())
        {
            var service = new ConnectorService(db, null!);
            var warnings = await service.GetPublicWarningsAsync(requestedRunId);

            Assert.Collection(warnings,
                first =>
                {
                    Assert.Equal(requestedRunId, first.ConnectorRunId);
                    Assert.Equal("UNMAPPED_ACCESS", first.Code);
                    Assert.Equal("Accesos sin correspondencia", first.Title);
                    Assert.Equal("Se encontraron accesos sin correspondencia.", first.Message);
                },
                second =>
                {
                    Assert.Equal(requestedRunId, second.ConnectorRunId);
                    Assert.Equal("INCOMPLETE_COVERAGE", second.Code);
                    Assert.Equal("Cobertura incompleta", second.Title);
                    Assert.Equal("La cobertura de la captura quedó incompleta.", second.Message);
                });

            Assert.Empty(await service.GetPublicWarningsAsync(Guid.NewGuid()));

            var console = new ConnectorConsoleApplicationService(db, null!, null!, PartialUpdateSqlFixture.Audit(db));
            var history = await console.GetRunsAsync(connectorId, new(1, 10));
            var historyRun = Assert.Single(history.Items, run => run.Id == requestedRunId);
            Assert.Collection(historyRun.Warnings!,
                first => Assert.Equal("Accesos sin correspondencia", first.Title),
                second => Assert.Equal("Cobertura incompleta", second.Title));
        }
    }
}
