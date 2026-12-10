using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Api.Controllers;
using SATAxis.Application.Connectors;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class ConnectorPartialUpdateSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SqlConnectionMaintenancePreservesHistoryAndInvalidatesIdentityAndApprovalSnapshots()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedSqlMaintenanceAsync(fixture);
        string oldScope;
        string oldOperationHash;
        byte[] historyVersion;
        await using (var setup = fixture.CreateContext())
        {
            var connector = await setup.Connectors.SingleAsync(x => x.PublicId == seed.Connector);
            oldScope = ConnectorAccountIdentification.From(connector, 0).ExternalAccountScope;
            oldOperationHash = AccessImpactService.AccessDefinitionFingerprint(connector, null, null);
            var account = new Account { Username = "cuenta-prueba", TechnicalPlatformId = connector.TechnicalConnection.TechnicalPlatformId };
            setup.Add(account);
            await setup.SaveChangesAsync();
            setup.Add(new AccountTechnicalConnection { AccountId = account.Id, ConnectorId = connector.Id,
                TechnicalConnectionId = connector.TechnicalConnectionId, ExternalAccountId = "identidad-ficticia",
                ExternalAccountIdType = "SqlDatabasePrincipal", ExternalScope = oldScope,
                ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified,
                ResolutionEvidenceJson = "{\"evidencia\":\"anterior\"}" });
            setup.Add(new TechnicalAccessResource { Code = "RECURSO-MANTENIMIENTO",
                TechnicalConnectionId = connector.TechnicalConnectionId });
            var history = new ConnectorRun { ConnectorId = connector.Id, TechnicalConnectionId = connector.TechnicalConnectionId,
                TechnicalPlatformId = connector.TechnicalConnection.TechnicalPlatformId, TechnicalConnectionType = "SqlServer",
                RunNumber = "HISTORIA-MANTENIMIENTO", Status = ConnectorRunStatuses.Failed, Summary = "Servidor incorrecto",
                ConnectionConfigurationFingerprint = "huella-anterior", OperationalConfigurationFingerprint = "operacion-anterior" };
            setup.Add(history);
            await setup.SaveChangesAsync();
            historyVersion = history.RowVersion.ToArray();
        }
        await fixture.StartAsync(provider => {
            var db = provider.GetRequiredService<SataxisDbContext>();
            return new TechnicalConnectionsController(new CrudService<TechnicalConnection>(db, PartialUpdateSqlFixture.Audit(db)),
                null!, Connections(db), Lifecycle(db));
        });
        fixture.SetRole(SysRoleCodes.ConnectorOperator);
        var route = $"/api/technicalconnections/{seed.Connection}";
        var put = await ConnectionPutAsync(fixture, seed.Connection);
        var staleVersion = put["rowVersion"]!.GetValue<string>();
        put["configuration"]!["sqlServer"] = "servidor-corregido.invalid";
        Assert.Equal(HttpStatusCode.OK, await SendAndApplyTechnicalConfigurationAsync(fixture, HttpMethod.Put, route, put.ToJsonString()));
        Assert.Equal(HttpStatusCode.Conflict, await SendAndApplyTechnicalConfigurationAsync(fixture, HttpMethod.Put, route, put.ToJsonString()));
        put = await ConnectionPutAsync(fixture, seed.Connection);
        put["configuration"]!["sqlServer"] = "servidor-final.invalid";
        Assert.Equal(HttpStatusCode.OK, await SendAndApplyTechnicalConfigurationAsync(fixture, HttpMethod.Patch, route,
            Patch(put["rowVersion"]!.GetValue<string>(), new() { ["configuration"] = put["configuration"]!.DeepClone() })));
        Assert.Equal(HttpStatusCode.Conflict, await SendAndApplyTechnicalConfigurationAsync(fixture, HttpMethod.Patch, route,
            Patch(staleVersion, new() { ["name"] = "Edición obsoleta" })));
        put = await ConnectionPutAsync(fixture, seed.Connection);
        const string protectedString = "Server=servidor-final.invalid;Database=Laboratorio;User ID=prueba;Password=secreto-ficticio;";
        Assert.Equal(HttpStatusCode.OK, await SendAndApplyTechnicalConfigurationAsync(fixture, HttpMethod.Post, route + "/credentials",
            JsonSerializer.Serialize(new { rowVersion = put["rowVersion"]!.GetValue<string>(),
                values = new { sqlConnectionString = protectedString } }, Json)));
        Assert.DoesNotContain(protectedString, fixture.LastResponseBody);
        await using var verify = fixture.CreateContext();
        var current = await verify.Connectors.SingleAsync(x => x.PublicId == seed.Connector);
        Assert.NotEqual(oldScope, ConnectorAccountIdentification.From(current, 0).ExternalAccountScope);
        Assert.NotEqual(oldOperationHash, AccessImpactService.AccessDefinitionFingerprint(current, null, null));
        var identity = await verify.AccountTechnicalConnections.SingleAsync();
        Assert.Equal(oldScope, identity.ExternalScope);
        Assert.Equal("identidad-ficticia", identity.ExternalAccountId);
        Assert.Equal("{\"evidencia\":\"anterior\"}", identity.ResolutionEvidenceJson);
        var historyAfter = await verify.ConnectorRuns.SingleAsync();
        Assert.Equal(historyVersion, historyAfter.RowVersion);
        Assert.Equal(ConnectorRunStatuses.Failed, historyAfter.Status);
        Assert.Equal("huella-anterior", historyAfter.ConnectionConfigurationFingerprint);
        Assert.Equal(current.TechnicalConnectionId, (await verify.TechnicalAccessResources.SingleAsync()).TechnicalConnectionId);
        var secret = await verify.TechnicalConnectionParameters.SingleAsync();
        Assert.True(secret.IsSensitive);
        Assert.NotEqual(protectedString, secret.Value);
        Assert.Equal(protectedString, new SecretProtector().Unprotect(secret.Value));
        Assert.DoesNotContain("secreto-ficticio", JsonSerializer.Serialize(await verify.AuditLogs.ToArrayAsync()));
        await AssertCompletedConfigurationJobsAsync(verify, 3);
        Assert.Empty(await verify.AccessRemediationTasks.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ConnectorAccountSourceMaintenanceKeepsVerifiedIdentityAsHistoricalEvidence()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedSqlMaintenanceAsync(fixture);
        var mechanism = new ConnectorAccessMechanismConfiguration { Id = Guid.NewGuid(), Kind = "SqlEntitlementTable",
            Name = "Tabla de accesos", Table = "Accesos", AccountColumn = "Usuario", AccessColumn = "Permiso" };
        var before = new PutConnectorConfigurationRequest { AccountSource = "SqlTable", AccountTable = "UsuariosIncorrectos", Mechanisms = [mechanism] };
        string scope;
        await using (var setup = fixture.CreateContext())
        {
            var connector = await setup.Connectors.SingleAsync(x => x.PublicId == seed.Connector);
            connector.OperationalConfigurationJson = JsonSerializer.Serialize(before, Json);
            var account = new Account { Username = "usuario-prueba", TechnicalPlatformId = connector.TechnicalConnection.TechnicalPlatformId };
            setup.Add(account);
            await setup.SaveChangesAsync();
            scope = ConnectorAccountIdentification.From(connector, 0).ExternalAccountScope;
            setup.Add(new AccountTechnicalConnection { AccountId = account.Id, ConnectorId = connector.Id,
                TechnicalConnectionId = connector.TechnicalConnectionId, ExternalAccountId = "17",
                ExternalAccountIdType = "SqlTableKey", ExternalScope = scope,
                ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified });
            await setup.SaveChangesAsync();
        }
        await using (var edit = fixture.CreateContext())
        {
            var connector = await edit.Connectors.SingleAsync(x => x.PublicId == seed.Connector);
            var patch = JsonSerializer.SerializeToElement(new { rowVersion = connector.RowVersion, changes = new {
                configuration = new PutConnectorConfigurationRequest { AccountSource = "SqlTable", AccountTable = "Usuarios", Mechanisms = [mechanism] } } }, Json);
            Assert.Equal(UseCaseHttpStatus.Ok, (await Connectors(edit).PatchAsync(seed.Connector, patch)).Status);
            await FinishTechnicalConfigurationAsync(edit);
        }
        await using var verify = fixture.CreateContext();
        var current = await verify.Connectors.SingleAsync(x => x.PublicId == seed.Connector);
        Assert.Equal("Usuarios", JsonNode.Parse(current.OperationalConfigurationJson)!["accountTable"]!.GetValue<string>());
        Assert.NotEqual(scope, ConnectorAccountIdentification.From(current, 0).ExternalAccountScope);
        Assert.Equal(scope, (await verify.AccountTechnicalConnections.SingleAsync()).ExternalScope);
        Assert.Single(await verify.Accounts.ToArrayAsync());
        await AssertCompletedConfigurationJobsAsync(verify, 1);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task RunningCaptureBlocksConfigurationEditsAndUsesFreshConfigurationAfterEarlierEdit()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedSqlMaintenanceAsync(fixture);
        await using var captureDb = fixture.CreateContext();
        // Simula un contexto de Worker que había cargado la definición anterior.
        await captureDb.Connectors.SingleAsync(x => x.PublicId == seed.Connector);
        await using (var edit = fixture.CreateContext())
            Assert.Equal(UseCaseHttpStatus.Ok, (await ChangeSqlServerAsync(edit, seed.Connection, "antes-captura.invalid")).Status);
        var external = new MaintenanceSqlReader();
        var capture = new ConnectorCaptureService(captureDb, external, new SecretProtector(), PartialUpdateSqlFixture.Audit(captureDb),
            NullLogger<ConnectorCaptureService>.Instance, failureContextOptions: fixture.Options);
        var running = capture.CaptureAsync(seed.Connector, new RunConnectorRequest(true, "Prueba de concurrencia"));
        try
        {
            var observedConfiguration = await external.Started.Task.WaitAsync(TimeSpan.FromSeconds(30));
            Assert.Equal("antes-captura.invalid", JsonNode.Parse(observedConfiguration)!["sqlServer"]!.GetValue<string>());
            await using (var edit = fixture.CreateContext())
                Assert.Equal(UseCaseHttpStatus.Conflict, (await ChangeSqlServerAsync(edit, seed.Connection, "durante-captura.invalid")).Status);
            await using (var edit = fixture.CreateContext())
            {
                var connection = await edit.TechnicalConnections.SingleAsync(x => x.PublicId == seed.Connection);
                Assert.Equal(UseCaseHttpStatus.Conflict, (await Connections(edit).ReplaceCredentialsAsync(seed.Connection,
                    new() { RowVersion = connection.RowVersion, Values = new() { ["password"] = "ficticia" } })).Status);
            }
            await using (var edit = fixture.CreateContext())
            {
                var connector = await edit.Connectors.SingleAsync(x => x.PublicId == seed.Connector);
                Assert.Equal(UseCaseHttpStatus.Conflict, (await Connectors(edit).PatchAsync(seed.Connector,
                    JsonSerializer.SerializeToElement(new { rowVersion = connector.RowVersion, changes = new {
                        configuration = new PutConnectorConfigurationRequest { ApplicationCode = "CAMBIO" } } }, Json))).Status);
            }
        }
        finally
        {
            external.Release.TrySetResult();
            await running.WaitAsync(TimeSpan.FromSeconds(30));
        }
        await using (var edit = fixture.CreateContext())
            Assert.Equal(UseCaseHttpStatus.Ok, (await ChangeSqlServerAsync(edit, seed.Connection, "despues-captura.invalid")).Status);
        await using var verify = fixture.CreateContext();
        Assert.Equal("despues-captura.invalid", JsonNode.Parse((await verify.TechnicalConnections.SingleAsync()).ConfigurationJson)!["sqlServer"]!.GetValue<string>());
        Assert.NotEqual(ConnectorRunStatuses.Running, (await verify.ConnectorRuns.SingleAsync()).Status);
        Assert.Empty(await verify.TechnicalConnectionParameters.ToArrayAsync());
        Assert.Equal(1, external.ReadCount);
    }

    private static async Task<(Guid Connection, Guid Connector)> SeedSqlMaintenanceAsync(PartialUpdateSqlFixture fixture)
    {
        var seed = await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var connection = await db.TechnicalConnections.SingleAsync(x => x.PublicId == seed.Connection);
        connection.Type = TechnicalConnectionTypes.SqlServer;
        connection.ConfigurationJson = "{\"sqlServer\":\"mal-cargado.invalid\",\"sqlDatabase\":\"Laboratorio\"}";
        await db.SaveChangesAsync();
        return seed;
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task MaintenanceBlocksOnlyRunningObservationAndAllowsCorrectionAfterItFinishes()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedSqlMaintenanceAsync(fixture);
        long queueId;
        await using (var setup = fixture.CreateContext())
        {
            var task = new AccessRemediationTask { TaskNumber = "CONSULTA-MANTENIMIENTO", Status = "Failed",
                ConnectorId = (await setup.Connectors.SingleAsync(x => x.PublicId == seed.Connector)).Id };
            setup.Add(task); await setup.SaveChangesAsync();
            var item = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessRemediationObservation,
                EntityType = nameof(AccessRemediationTask), EntityId = task.Id, Status = "Queued" };
            setup.Add(item); await setup.SaveChangesAsync(); queueId = item.Id;
        }
        await using (var edit = fixture.CreateContext())
            Assert.Equal(UseCaseHttpStatus.Ok, (await ChangeSqlServerAsync(edit, seed.Connection, "corregido-antes.invalid")).Status);
        await using (var setup = fixture.CreateContext())
            await setup.ExecutionQueueItems.Where(x => x.Id == queueId).ExecuteUpdateAsync(x => x
                .SetProperty(p => p.Status, "Running").SetProperty(p => p.LockedByWorkerName, "worker-mantenimiento")
                .SetProperty(p => p.LockedUntil, DateTimeOffset.UtcNow.AddMinutes(10)));
        await using (var edit = fixture.CreateContext())
            Assert.Equal(UseCaseHttpStatus.Conflict, (await ChangeSqlServerAsync(edit, seed.Connection, "durante-consulta.invalid")).Status);
        await using (var edit = fixture.CreateContext())
            Assert.Equal(UseCaseHttpStatus.Conflict, (await ChangeMaintenanceOperationsAsync(edit, seed.Connector)).Status);
        await using (var reading = fixture.CreateContext())
        {
            await SATAxis.Infrastructure.Persistence.SataxisEfTransaction.ExecuteAsync(reading, async ct =>
            {
                var connection = await reading.TechnicalConnections.SingleAsync(x => x.PublicId == seed.Connection, ct);
                Assert.True(await SATAxis.Infrastructure.Operations.ConnectorConfigurationMaintenance.HasRunningWorkAsync(reading, connection.Id, null, ct));
                await using var heartbeat = fixture.CreateContext();
                using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(4));
                Assert.Equal(1, await heartbeat.Database.ExecuteSqlInterpolatedAsync($"UPDATE sataxis.ExecutionQueueItem SET LockedUntil = {DateTimeOffset.UtcNow.AddMinutes(20)}, ProgressPercent = {25} WHERE Id = {queueId} AND Status = N'Running' AND LockedByWorkerName = N'worker-mantenimiento'", deadline.Token));
                return true;
            }, default, System.Data.IsolationLevel.Serializable);
        }
        await using (var setup = fixture.CreateContext())
            await setup.ExecutionQueueItems.Where(x => x.Id == queueId).ExecuteUpdateAsync(x => x.SetProperty(p => p.Status, "Failed"));
        await using (var edit = fixture.CreateContext())
            Assert.Equal(UseCaseHttpStatus.Ok, (await ChangeSqlServerAsync(edit, seed.Connection, "corregido-después.invalid")).Status);
        await using (var edit = fixture.CreateContext())
            Assert.Equal(UseCaseHttpStatus.Ok, (await ChangeMaintenanceOperationsAsync(edit, seed.Connector)).Status);
    }

    private static async Task<UseCaseResponse> ChangeMaintenanceOperationsAsync(SataxisDbContext db, Guid connectorId)
    {
        var connector = await db.Connectors.SingleAsync(x => x.PublicId == connectorId);
        var service = ContractOperations(db);
        return await service.ReplaceAsync(connectorId, new PutConnectorOperationsRequest
        {
            RowVersion = connector.RowVersion, Reason = "Se corrigió el tiempo de espera.",
            Operations = (await service.GetAsync(connectorId)).Select(x => new PutConnectorOperationRequest
            {
                OperationType = x.OperationType, ExecutionMode = x.ExecutionMode, CommandTemplate = x.CommandTemplate,
                TimeoutSeconds = 90, MaxRetries = x.MaxRetries, IdempotencyMode = x.IdempotencyMode, Status = x.Status
            }).ToArray()
        });
    }

    private static async Task<UseCaseResponse> ChangeSqlServerAsync(SataxisDbContext db, Guid id, string server)
    {
        var connection = await db.TechnicalConnections.SingleAsync(x => x.PublicId == id);
        var result = await Connections(db).PatchAsync(id, JsonSerializer.SerializeToElement(new { rowVersion = connection.RowVersion,
            changes = new { configuration = new { sqlServer = server, sqlDatabase = "Laboratorio" } } }, Json));
        if (result.Status == UseCaseHttpStatus.Ok) await FinishTechnicalConfigurationAsync(db);
        return result;
    }

    private sealed class MaintenanceSqlReader : IExternalSqlReadService
    {
        internal TaskCompletionSource<string> Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int ReadCount { get; private set; }
        public Task<ExternalSqlPreviewResult> PreviewAsync(IReadOnlyDictionary<string, object?> configuration, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("La prueba sólo permite captura de inventario.");
        public async Task<IReadOnlyList<ExternalSqlAccessObservation>> ReadAccessesAsync(string configurationJson, CancellationToken cancellationToken = default)
        {
            ReadCount++;
            Started.TrySetResult(configurationJson);
            await Release.Task.WaitAsync(cancellationToken);
            return [];
        }
        public Task<IReadOnlyList<ExternalSqlAccessObservation>> ReadAccessesForExternalAccountIdsAsync(string configurationJson,
            IReadOnlyCollection<string> externalAccountIds, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("La prueba sólo permite captura general.");
    }
}
