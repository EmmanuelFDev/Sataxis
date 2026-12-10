using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

public sealed partial class TestDataScenarioIntegrationTests
{
    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public async Task EmptyAgileConfigurationCheckpointUsesCurrentQueueVersionAfterWorkerProgressSql()
    {
        const string prefix = "SATAxisDemoOriginTest_";
        var databaseName = prefix + Guid.NewGuid().ToString("N");
        var connection = new SqlConnectionStringBuilder
        {
            DataSource = "localhost", InitialCatalog = databaseName, IntegratedSecurity = true,
            Encrypt = false, ConnectTimeout = 10
        }.ConnectionString;
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer(connection, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", SataxisDbContext.DefaultSchema))
            .Options;
        try
        {
            await using var fixture = await TestFixture.CreateAsync(databaseOptions: options);
            var db = fixture.Db;
            var chapter = new AgileChapter { Code = "CONCURRENCY-CHAPTER", Name = "Chapter temporal", Status = "Activo" };
            var role = new AgileRole { Code = "CONCURRENCY-ROLE", Name = "Rol temporal", Status = "Activo" };
            db.AddRange(chapter, role);
            await db.SaveChangesAsync();
            var configuration = new AgileStructureRoleConfiguration
            {
                StructureType = "Chapter", ChapterId = chapter.Id, AgileRoleId = role.Id, Status = "Pendiente"
            };
            db.Add(configuration);
            await db.SaveChangesAsync();
            var afterJson = JsonSerializer.Serialize(new
            {
                configuration.Id, configuration.StructureType, configuration.ChapterId, configuration.AgileRoleId,
                Status = "Activo", TechnicalRoleIds = Array.Empty<long>(), TechnicalPermissionIds = Array.Empty<long>()
            });
            var payload = JsonSerializer.Serialize(new
            {
                entityType = nameof(AgileStructureRoleConfiguration), entityId = configuration.Id,
                beforeJson = "{}", afterJson, personIds = Array.Empty<long>(), execute = true, dryRun = false,
                reason = "Verificar el checkpoint vacío después del progreso concurrente",
                reasonContext = new OperationReasonContext("SystemGenerated", "System", null, "System", null, null, false)
            });
            var queue = new ExecutionQueueItem
            {
                QueueName = "iam-access", JobType = ExecutionQueueTypes.AgileStructureModelApplication,
                OperationType = ExecutionOperationTypes.AssignRelation,
                EntityType = nameof(AgileStructureRoleConfiguration), EntityId = configuration.Id,
                PayloadJson = payload, Status = ExecutionQueueStatuses.Queued
            };
            db.Add(queue);
            await db.SaveChangesAsync();
            db.AccessChangeEntitySnapshots.Add(new AccessChangeEntitySnapshot
            {
                ExecutionQueueItemId = queue.Id,
                EntityType = nameof(AgileStructureRoleConfiguration),
                EntityId = configuration.Id,
                BeforeJson = "{}",
                AfterJson = afterJson,
                ReversalJson = "{}",
                BaseSnapshotHash = ExecutionQueueModelRegistration.ComputeCanonicalJsonHash("{}"),
                EffectiveSnapshotHash = ExecutionQueueModelRegistration.ComputeCanonicalJsonHash(afterJson),
                Status = AccessChangeSnapshotStatuses.PendingExecution
            });
            await db.SaveChangesAsync();
            await GovernedCommandApplicationCheckpoint.CaptureAsync<AgileStructureRoleConfiguration>(
                db, queue.Id, configuration.Id, default);
            await new AgileReconciliationCheckpointService(db).CaptureAsync(queue.Id,
                nameof(AgileStructureRoleConfiguration), configuration.Id, afterJson, default, preparing: true);
            await db.Entry(queue).ReloadAsync();
            Assert.Empty(PolicyAccessReconciliationCheckpoint.Read(queue.ResultJson)!.PersonScopes);
            queue.Status = ExecutionQueueStatuses.Running;
            queue.Attempts = 1;
            queue.LockedByWorkerName = "PruebaConcurrencia";
            queue.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10);
            await db.SaveChangesAsync();
            var originalVersion = queue.RowVersion.ToArray();
            await using var services = CreateReconciliationRuntimeServices(options);
            await using var runtime = CreateReconciliationRuntime(services, queue.Id, queue.LockedByWorkerName);
            // El runtime real guarda progreso en otro scope y deja obsoleta la fila seguida por el handler.
            await runtime.UpdateProgressAsync(10, 0, 0, "Inicializando prueba de concurrencia", default, "prueba-progreso-v1");
            await using (var concurrent = new SataxisDbContext(options))
            {
                var currentQueue = await concurrent.ExecutionQueueItems.SingleAsync(x => x.Id == queue.Id);
                var currentResult = JsonNode.Parse(currentQueue.ResultJson)!.AsObject();
                currentResult["concurrencyTestMarker"] = "progreso-externo-confirmado";
                currentQueue.ResultJson = currentResult.ToJsonString();
                await concurrent.SaveChangesAsync();
            }
            var recipients = new ApplicationConnectorAccountRecipientAccessService(db, new EffectiveAccessCalculationService(db),
                new AccessGovernancePolicyService(db), new NullAuditWriter(), new ExecutionQueueService(db));
            var impact = new AccessImpactService(db, new NullAuditWriter(), new EffectiveAccessCalculationService(db),
                new PassThroughSecretProtector(), recipients);
            var handler = new AccessImpactQueueJobHandler(impact, new AccessImpactPopulationQuery(db), null!, null!, null!, null!, null!);
            var context = new ExecutionQueueJobContext((await new ExecutionQueueService(db).GetByInternalIdAsync(queue.Id))!,
                QueuePayload.Parse(payload), runtime);
            await handler.HandleAsync(context, default);
            await using var verification = new SataxisDbContext(options);
            var storedQueue = await verification.ExecutionQueueItems.SingleAsync(x => x.Id == queue.Id);
            Assert.False(originalVersion.SequenceEqual(storedQueue.RowVersion));
            Assert.Equal(payload, storedQueue.PayloadJson);
            using var storedResult = JsonDocument.Parse(storedQueue.ResultJson);
            Assert.Equal("progreso-externo-confirmado", storedResult.RootElement.GetProperty("concurrencyTestMarker").GetString());
            var checkpoint = PolicyAccessReconciliationCheckpoint.Read(storedQueue.ResultJson)!;
            Assert.Equal(configuration.Id, checkpoint.EntityId);
            Assert.Empty(checkpoint.PersonScopes);
            Assert.Equal("Activo", (await verification.AgileStructureRoleConfigurations.SingleAsync(x => x.Id == configuration.Id)).Status);
            Assert.False(await verification.AccessRemediationTasks.AnyAsync());
            Assert.False(await verification.ExecutionQueueItems.AnyAsync(x => x.ParentExecutionQueueItemId == queue.Id));
        }
        finally
        {
            if (!databaseName.StartsWith(prefix, StringComparison.Ordinal)
                || !Guid.TryParseExact(databaseName[prefix.Length..], "N", out _))
                throw new InvalidOperationException("El nombre de la base temporal de prueba no es seguro.");
            await using var cleanup = new SataxisDbContext(options);
            await cleanup.Database.EnsureDeletedAsync();
        }
    }

    private static ServiceProvider CreateReconciliationRuntimeServices(DbContextOptions<SataxisDbContext> options)
        => new ServiceCollection()
            .AddScoped(_ => new SataxisDbContext(options))
            .AddScoped<IExecutionQueueService>(sp => new ExecutionQueueService(sp.GetRequiredService<SataxisDbContext>()))
            .BuildServiceProvider();

    private static ExecutionQueueJobRuntime CreateReconciliationRuntime(ServiceProvider services, long queueId, string workerName)
        => new(services.GetRequiredService<IServiceScopeFactory>(), NullLogger<ExecutionQueueJobRuntime>.Instance,
            queueId, workerName, TimeSpan.FromMinutes(10), 1, 1, default);
}
