using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class RecipientNeedClosureSqlTests
{
    public static IEnumerable<object[]> ClosureParentStates194()
    {
        foreach (var role in new[] { false, true })
            foreach (var state in new[] { "Failed", "Cancelled", "Rejected", "Paused", "Queued", "Scheduled", "Retry", "Running", "RunningFailed", "Completed", "Missing" })
                yield return [role, state];
    }

    [LiveSqlServerTheory, MemberData(nameof(ClosureParentStates194)), Trait("Category", "LiveConnector")]
    public async Task RecipientClosureEvent194DoesNotQueueBehindAnUnusableParentAndKeepsTheVerifiedEvidence(bool role, string parentStatus)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        await db.Database.ExecuteSqlRawAsync("CREATE USER [cuenta_cierre] WITHOUT LOGIN; CREATE ROLE [rol_cierre];");
        var seed = await SeedAsync(db, role, nativeSql: true);
        var original = await db.AccessRemediationTasks.AsNoTracking().SingleAsync(x => x.Id == seed.TaskId);
        var mechanism = role ? (await db.TechnicalRoles.SingleAsync()).AccessMechanismId
            : (await db.TechnicalPermissions.SingleAsync()).AccessMechanismId;
        await AddUnobservedSqlTargetAsync(db, seed, role, mechanism);
        ExecutionQueueItem? parent = null;
        if (parentStatus != "Missing")
        {
            var storedStatus = parentStatus == "RunningFailed" ? ExecutionQueueStatuses.Running : parentStatus;
            // Una ejecución anterior correcta no permite saltar el último
            // intento fallido o todavía no ejecutable de la misma causa.
            db.Add(new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessRemediationExecution,
                EntityType = nameof(AccessRemediationTask), EntityId = seed.TaskId, Status = ExecutionQueueStatuses.Completed,
                FinishedAt = DateTimeOffset.UtcNow.AddMinutes(-1) });
            await db.SaveChangesAsync();
            parent = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessRemediationExecution,
                EntityType = nameof(AccessRemediationTask), EntityId = seed.TaskId, Status = storedStatus,
                AvailableAt = DateTimeOffset.UtcNow.AddHours(1), Attempts = parentStatus is "Queued" or "Scheduled" ? 0 : 1,
                LockedByWorkerName = storedStatus == "Running" ? "padre-cierre194" : string.Empty,
                LockedUntil = storedStatus == "Running" ? DateTimeOffset.UtcNow.AddMinutes(5) : null,
                FinishedAt = parentStatus is "Failed" or "Cancelled" or "Rejected" or "Completed" ? DateTimeOffset.UtcNow : null };
            db.Add(parent); await db.SaveChangesAsync();
        }
        var causeVersion = original.RowVersion.ToArray();
        var parentBefore = parent is null ? null : JsonSerializer.Serialize(await db.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.Id == parent.Id));
        var evidenceBefore = JsonSerializer.Serialize(await db.PlatformAccessChangeEvidence.AsNoTracking().OrderBy(x => x.Id).ToArrayAsync());
        var expected = parentStatus is "Completed" or "Missing";
        await Service(db).CompleteRetirementByInternalIdAsync(seed.TaskId);
        Assert.False(await Service(db).TryCloseUnusedRecipientAsync(seed.RecipientId));
        var queries = await db.AccessRemediationTasks.Where(x => x.RemediationType == AccessRemediationTypes.RecipientClosureVerification).ToArrayAsync();
        Assert.Equal(expected ? 1 : 0, queries.Length);
        Assert.Equal(causeVersion, (await db.AccessRemediationTasks.AsNoTracking().SingleAsync(x => x.Id == seed.TaskId)).RowVersion);
        Assert.Equal(evidenceBefore, JsonSerializer.Serialize(await db.PlatformAccessChangeEvidence.AsNoTracking().OrderBy(x => x.Id).ToArrayAsync()));
        Assert.False((await db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters().SingleAsync(x => x.Id == seed.RecipientId)).IsDeleted);
        if (parent is not null)
            Assert.Equal(parentBefore, JsonSerializer.Serialize(await db.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.Id == parent.Id)));
        var queue = new ExecutionQueueService(db);
        if (parentStatus is "Running" or "RunningFailed")
        {
            Assert.Null(await queue.ClaimNextAsync("consulta-cierre194", TimeSpan.FromMinutes(5)));
            Assert.NotNull(await queue.CompleteOwnedByInternalIdAsync(parent!.Id, "padre-cierre194",
                new(parentStatus == "Running", "{}", Retryable: false)));
            Assert.False(await Service(db).TryCloseUnusedRecipientAsync(seed.RecipientId));
            queries = await db.AccessRemediationTasks.Where(x => x.RemediationType == AccessRemediationTypes.RecipientClosureVerification).ToArrayAsync();
            Assert.Equal(parentStatus == "Running" ? 1 : 0, queries.Length);
            Assert.Equal(causeVersion, (await db.AccessRemediationTasks.AsNoTracking().SingleAsync(x => x.Id == seed.TaskId)).RowVersion);
            if (parentStatus == "RunningFailed") return;
            expected = true;
        }
        if (!expected)
        {
            // Ni un sondeo posterior ni editar un dato descriptivo del Conector
            // deben fabricar otra tarea a partir de esa ejecución inutilizable.
            (await db.Connectors.SingleAsync()).Description = "Cambio descriptivo de prueba"; await db.SaveChangesAsync();
            Assert.False(await Service(db).TryCloseUnusedRecipientAsync(seed.RecipientId));
            Assert.Empty(await db.AccessRemediationTasks.Where(x => x.RemediationType == AccessRemediationTypes.RecipientClosureVerification).ToArrayAsync());
            // Control positivo con una ejecución nueva completada, sin modificar
            // la ejecución descartada: demuestra que el fixture sí puede consultar.
            var subsequent = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessRemediationExecution,
                EntityType = nameof(AccessRemediationTask), EntityId = seed.TaskId, Status = ExecutionQueueStatuses.Completed,
                FinishedAt = DateTimeOffset.UtcNow };
            db.Add(subsequent); await db.SaveChangesAsync();
            Assert.False(await Service(db).TryCloseUnusedRecipientAsync(seed.RecipientId));
            var later = Assert.Single(await db.AccessRemediationTasks.Where(x => x.RemediationType == AccessRemediationTypes.RecipientClosureVerification).ToArrayAsync());
            Assert.Equal(subsequent.Id, (await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == nameof(AccessRemediationTask) && x.EntityId == later.Id)).ParentExecutionQueueItemId);
            Assert.Equal(causeVersion, (await db.AccessRemediationTasks.AsNoTracking().SingleAsync(x => x.Id == seed.TaskId)).RowVersion);
            Assert.Equal(parentBefore, JsonSerializer.Serialize(await db.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.Id == parent!.Id)));
            return;
        }
        var query = Assert.Single(queries);
        var job = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == nameof(AccessRemediationTask) && x.EntityId == query.Id);
        Assert.Equal(parent?.Id, job.ParentExecutionQueueItemId); Assert.Equal(ExecutionOperationTypes.Query, job.OperationType);
        Assert.Equal(1, job.MaxAttempts); Assert.Equal(0, job.Attempts);
        var claimed = Assert.IsType<ExecutionQueueItemDto>(await queue.ClaimNextAsync("consulta-cierre194", TimeSpan.FromMinutes(5)));
        Assert.Equal(job.Id, claimed.Id); Assert.Equal(1, claimed.Attempts);
        // Se prueba elegibilidad real de la cola. La consulta física se cubre en
        // la suite nativa SQL existente; aquí no se contacta ninguna plataforma.
    }
}
