using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AccessRemediationCompletionSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task NativePermissionTimeoutPreservesRollbackAndCanRecover()
        => await NativeTimeoutPreservesRollbackAndCanRecoverAsync(false);

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task NativeRoleTimeoutPreservesRollbackAndCanRecover()
        => await NativeTimeoutPreservesRollbackAndCanRecoverAsync(true);

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ConfirmedRollbackCanCancelTheQueueAndTaskDespiteTheExecutionTimestamp()
        => await NativeTimeoutPreservesRollbackAndCanRecoverAsync(false, cancelAfterRollback: true);

    private static async Task NativeTimeoutPreservesRollbackAndCanRecoverAsync(bool role, bool cancelAfterRollback = false)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, role);
        await ConfigureExecutableSqlTaskAsync(fixture, seed);
        await using (var setup = fixture.CreateContext())
        {
            await setup.Database.ExecuteSqlRawAsync("CREATE TABLE dbo.PruebaAccesoConPlazo (Id bigint IDENTITY PRIMARY KEY, UserID nvarchar(256), RolID nvarchar(512)); INSERT dbo.PruebaAccesoConPlazo(UserID,RolID) VALUES(N'cuenta_retorno',N'rol_retorno');");
            await setup.Database.ExecuteSqlRawAsync("CREATE TRIGGER dbo.PruebaAccesoConPlazo_Demora ON dbo.PruebaAccesoConPlazo AFTER DELETE AS BEGIN WAITFOR DELAY '00:00:07'; END;");
            var connector = await setup.Connectors.SingleAsync(x => x.Id == (setup.AccessRemediationTasks.Where(t => t.Id == seed.TaskId).Select(t => t.ConnectorId).Single()));
            var mechanism = new ConnectorAccessMechanismConfiguration
            {
                Id = Guid.NewGuid(), Name = "Tabla de prueba", Kind = "SqlEntitlementTable", Schema = "dbo",
                Table = "PruebaAccesoConPlazo", AccountColumn = "UserID", AccessColumn = "RolID"
            };
            connector.OperationalConfigurationJson = JsonSerializer.Serialize(new { mechanisms = new[] { mechanism }, accountSource = "Native" }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            if (role)
            {
                var technicalRole = await setup.TechnicalRoles.SingleAsync(x => x.Id == seed.AccessId);
                technicalRole.Action = mechanism.Kind;
                technicalRole.AccessMechanismId = mechanism.Id;
            }
            else
            {
                var permission = await setup.TechnicalPermissions.SingleAsync(x => x.Id == seed.AccessId);
                permission.Action = mechanism.Kind;
                permission.AccessMechanismId = mechanism.Id;
            }
            foreach (var operation in await setup.TechnicalPermissionOperations.ToArrayAsync())
            { operation.TimeoutSeconds = 5; operation.MaxRetries = 0; }
            foreach (var operation in await setup.TechnicalRoleOperations.ToArrayAsync())
            { operation.TimeoutSeconds = 5; operation.MaxRetries = 0; }
            var resource = await setup.TechnicalAccessResources.SingleAsync();
            resource.ExternalReferenceType = mechanism.Kind;
            await setup.SaveChangesAsync();
        }

        await using (var db = fixture.CreateContext())
        {
            // Sin servicio de diagnóstico opcional: la corrección no puede depender del logger.
            var service = new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), new EffectiveAccessCalculationService(db), null!);
            var failed = await service.ExecuteAccessRemediationTaskByInternalIdAsync(seed.TaskId, Request(seed));
            Assert.NotNull(failed);
            Assert.Equal(AccessRemediationStatuses.Failed, failed.Status);
            using var result = JsonDocument.Parse(failed.ResultJson);
            var retry = result.RootElement.GetProperty("retryEvidence");
            Assert.True(retry.GetProperty("TransactionRolledBack").ValueKind == JsonValueKind.True, failed.ResultJson + " | " + failed.ErrorMessage);
            Assert.True(result.RootElement.GetProperty("externalMutationStarted").GetBoolean());
            Assert.True(AccessRemediationExecutionPolicy.CanRetryAutomatically(failed.Status, failed.ResultJson));
            Assert.Null(AccessRemediationExecutionPolicy.GetTaskRetryBlockReason(failed.Status, failed.ResultJson, false));
            var queued = await new ExecutionQueueService(db).CompleteOwnedByInternalIdAsync(seed.QueueId, "worker-prueba",
                new CompleteExecutionQueueItemRequest(false, failed.ResultJson, failed.ErrorMessage,
                    Retryable: AccessRemediationExecutionPolicy.CanRetryAutomatically(failed.Status, failed.ResultJson)) { ExpectedAttempt = 1 });
            Assert.NotNull(queued);
            Assert.Equal(ExecutionQueueStatuses.Retry, queued.Status);
        }
        await using (var check = fixture.CreateContext())
        {
            Assert.Equal(1, await check.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS [Value] FROM dbo.PruebaAccesoConPlazo").SingleAsync());
            Assert.Equal(TechnicalAccessAssignmentStates.Present, await ObservedAsync(check, seed));
            var task = await check.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId);
            Assert.True(AccessRemediationExecutionPolicy.CanRetryAutomatically(task.Status, task.ResultSummary));
            await check.Database.ExecuteSqlRawAsync("DROP TRIGGER dbo.PruebaAccesoConPlazo_Demora;");
            if (cancelAfterRollback)
            {
                var cancelled = await new ExecutionQueueService(check).CancelByInternalIdAsync(seed.QueueId, "C");
                Assert.NotNull(cancelled);
                Assert.Equal(ExecutionQueueStatuses.Cancelled, cancelled.Status);
                await using var afterCancel = fixture.CreateContext();
                var saved = await afterCancel.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId);
                Assert.Equal(AccessRemediationStatuses.Cancelled, saved.Status);
                Assert.True(AccessRemediationExecutionPolicy.HasConfirmedNoExternalEffects(saved.ResultSummary));
                return;
            }
            // La espera ya tiene pruebas propias. Adelantar sólo el reloj del fixture
            // evita hacer dormir este escenario por el backoff normal del Worker.
            (await check.ExecutionQueueItems.SingleAsync(x => x.Id == seed.QueueId)).AvailableAt = DateTimeOffset.UtcNow;
            await check.SaveChangesAsync();
        }
        await using (var db = fixture.CreateContext())
        {
            var queue = new ExecutionQueueService(db);
            var claim = await queue.ClaimNextAsync("worker-prueba", TimeSpan.FromMinutes(10));
            Assert.NotNull(claim);
            Assert.Equal(seed.QueueId, claim.Id);
            Assert.Equal(2, claim.Attempts);
            var service = new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), new EffectiveAccessCalculationService(db), null!);
            var recovered = await service.ExecuteAccessRemediationTaskByInternalIdAsync(seed.TaskId, Request(seed));
            Assert.NotNull(recovered);
            Assert.True(recovered.Status == AccessRemediationStatuses.Verified, recovered.ResultJson + " | " + recovered.ErrorMessage);
            var completed = await queue.CompleteOwnedByInternalIdAsync(seed.QueueId, "worker-prueba",
                new CompleteExecutionQueueItemRequest(true, recovered.ResultJson) { ExpectedAttempt = 2 });
            Assert.Equal(ExecutionQueueStatuses.Completed, completed!.Status);
        }
        await using (var check = fixture.CreateContext())
        {
            Assert.Equal(0, await check.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS [Value] FROM dbo.PruebaAccesoConPlazo").SingleAsync());
            Assert.Equal(TechnicalAccessAssignmentStates.Absent, await ObservedAsync(check, seed));
            Assert.True(await check.Set<PlatformAccessChangeEvidence>().AnyAsync(x => x.AccessRemediationTaskId == seed.TaskId && x.Operation == "Revoke" && x.ResultJson.Contains("TransactionRolledBack")));
        }
    }
}
