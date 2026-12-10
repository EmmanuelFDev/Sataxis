using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class EntityOperationRetrySqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task EntityRetriesExhaustedRolledBackAndIdempotentWorkWithoutReplayingUnknownOrCompletedWork()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (actor, root) = await SeedAsync(db);
        var rolledBack = await FailedAsync(db, root.Id, "ROLLBACK", true);
        var idempotent = await FailedAsync(db, root.Id, "IDEMPOTENTE", true);
        var unknown = await FailedAsync(db, root.Id, "INCIERTO", true);
        var frozen = await FailedAsync(db, root.Id, "DECLARACION-CONGELADA", true);
        await ConfigureFrozenDeclarationAsync(frozen);
        var completed = await FailedAsync(db, root.Id, "COMPLETADO");
        completed.Status = ExecutionQueueStatuses.Completed;
        await SetEvidenceAsync(rolledBack, new(1, true, true, false, true));
        await SetEvidenceAsync(idempotent, new(1, true, true, true, null) { IdempotentReplaySafe = true });
        await db.SaveChangesAsync();
        var audit = new AuditWriter(db, actor, NullLogger<AuditWriter>.Instance);
        var service = new ExecutionQueueService(db, actor, audit);
        var plan = await service.GetDescendantRetryPlanAsync(root.PublicId);
        Assert.NotNull(plan);
        Assert.Equal(4, plan.FailedCount);
        Assert.Equal(new[] { rolledBack.PublicId, idempotent.PublicId, frozen.PublicId }.Order(), plan.Targets.Select(x => x.Id).Order());
        Assert.Single(plan.BlockReasons);
        await using (var before = fixture.CreateContext())
            Assert.DoesNotContain("retryEvidence", (await before.ExecutionQueueItems.SingleAsync(x => x.Id == frozen.Id)).ResultJson);
        var result = await service.RetryDescendantsAsync(root.PublicId, new(plan.RootRowVersion, plan.Targets, "R"));
        Assert.NotNull(result);
        Assert.Equal(3, result.Accepted);
        await using var check = fixture.CreateContext();
        foreach (var source in new[] { rolledBack, idempotent, frozen })
        {
            var saved = await check.ExecutionQueueItems.SingleAsync(x => x.Id == source.Id);
            Assert.Equal(ExecutionQueueStatuses.Retry, saved.Status);
            Assert.Equal(3, saved.Attempts); // El reencolado no inventa ni borra intentos.
            Assert.Equal(4, saved.MaxAttempts); // La acción manual autoriza sólo una oportunidad adicional.
            Assert.True(AccessRemediationExecutionPolicy.HasPossibleExternalMutation(saved.Attempts, saved.ResultJson));
            Assert.Equal(AccessRemediationStatuses.PendingExecution,
                (await check.AccessRemediationTasks.SingleAsync(x => x.Id == source.EntityId)).Status);
        }
        Assert.Equal(ExecutionQueueStatuses.Failed, (await check.ExecutionQueueItems.SingleAsync(x => x.Id == unknown.Id)).Status);
        Assert.Equal(ExecutionQueueStatuses.Completed, (await check.ExecutionQueueItems.SingleAsync(x => x.Id == completed.Id)).Status);
        Assert.Equal(3, await check.Set<AuditLog>().CountAsync(x => x.Action == "EntityOperationDescendantRetried"));
        Assert.Equal(1, await check.Set<AuditLog>().CountAsync(x => x.Action == "FrozenIdempotentRetryAuthorized"));

        async Task ConfigureFrozenDeclarationAsync(ExecutionQueueItem item)
        {
            var platform = new TechnicalPlatform { Code = "PL-FROZEN", Name = "Plataforma de prueba" };
            var application = new BusinessApplication { Code = "APP-FROZEN", Name = "Aplicación de prueba" };
            db.AddRange(platform, application); await db.SaveChangesAsync();
            var connection = new TechnicalConnection { Code = "TC-FROZEN", Name = "Conexión de prueba",
                TechnicalPlatformId = platform.Id, Type = TechnicalConnectionTypes.SqlServer };
            db.Add(connection); await db.SaveChangesAsync();
            var connector = new Connector { Code = "C-FROZEN", Name = "Conector de prueba", TechnicalConnectionId = connection.Id };
            var resource = new TechnicalAccessResource { Code = "RES-FROZEN", BusinessApplicationId = application.Id, TechnicalConnectionId = connection.Id };
            db.AddRange(connector, resource); await db.SaveChangesAsync();
            var permission = new TechnicalPermission { Code = "P-FROZEN", Name = "Permiso de prueba", ConnectorId = connector.Id,
                BusinessApplicationId = application.Id, TechnicalAccessResourceId = resource.Id };
            db.Add(permission); await db.SaveChangesAsync();
            var task = await db.AccessRemediationTasks.SingleAsync(x => x.Id == item.EntityId);
            task.ConnectorId = connector.Id; task.TechnicalPermissionId = permission.Id;
            task.RemediationType = "GovernedPermissionGrant";
            task.RecommendedAction = "Asignar el Permiso Técnico a la Cuenta"; task.IsDryRunOnly = false;
            var command = AccessImpactService.BuildRuntimeCommand(permission,
                [new TechnicalPermissionOperation { OperationType = "Grant", ExecutionMode = "Automatic", IdempotencyMode = "Executor" }], "Grant");
            var snapshot = AccessImpactService.BuildEffectiveOperationSnapshot(command, "Grant");
            task.EffectiveOperationSnapshotJson = snapshot.Json; task.EffectiveOperationHash = snapshot.Hash;
            item.Attempts = item.MaxAttempts = 3;
        }

        async Task SetEvidenceAsync(ExecutionQueueItem item, AccessRetryEvidence evidence)
        {
            item.Attempts = item.MaxAttempts = 3;
            item.ResultJson = JsonSerializer.Serialize(new { externalMutationStarted = true, retryEvidence = evidence });
            (await db.AccessRemediationTasks.SingleAsync(x => x.Id == item.EntityId)).ResultSummary = item.ResultJson;
        }
    }
}
