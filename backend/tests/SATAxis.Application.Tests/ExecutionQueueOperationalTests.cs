using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Certification;
using SATAxis.Application.Configuration;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed partial class ExecutionQueueOperationalTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task PersonWritersRequireDisjointVerifiedTargets(bool shared, bool uncertain)
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        var service = new ExecutionQueueService(db);
        foreach (var id in new long[] { 4101, 4102 })
        {
            db.Add(new Account { Id = id, PersonId = id, Username = $"usuario-{id}" });
            db.Add(new AccountTechnicalConnection { Id = id, AccountId = id, TechnicalConnectionId = 221,
                ExternalAccountId = shared ? "common" : $"ext-{id}", ExternalAccountIdType = "ObjectGuid",
                ExternalScope = "scope", ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified });
        }
        await db.SaveChangesAsync();
        foreach (var id in new long[] { 4101, 4102 })
        {
            var scope = new PolicyAccessReconciliationScope([], [], [5], ReconcileAccountSelection: uncertain && id == 4102);
            var request = new AccessModelPersonReconciliationRequest(id, "Reconcile", null, true, false, "", $"key-{id}",
                ReconciliationScope: scope);
            await service.EnqueueAsync(new EnqueueExecutionRequest(JobType: ExecutionQueueTypes.AccessModelPersonReconciliation,
                QueueName: ExecutionQueueNames.IamAccess, PayloadJson: JsonSerializer.Serialize(request),
                EntityType: nameof(Person), InternalEntityId: id, Resources: [new($"person-access:{id:D20}", "Persona")]));
        }
        var first = await service.ClaimNextAsync("worker-A", TimeSpan.FromMinutes(5));
        var second = await service.ClaimNextAsync("worker-B", TimeSpan.FromMinutes(5));
        Assert.NotNull(first);
        Assert.Equal(!shared && !uncertain, second is not null);
        Assert.Equal(second is null ? 1 : 2, await db.ExecutionQueueItems.CountAsync(x => x.Status == ExecutionQueueStatuses.Running));
    }

    [Fact]
    public async Task LogListingFiltersByInclusiveTimestampRange()
    {
        await using var db = CreateDatabase();
        var item = new ExecutionQueueItem
        {
            JobType = ExecutionQueueTypes.LaborRoleModelApplication,
            OperationType = ExecutionOperationTypes.UpdateAttributes,
            EntityType = ModelActionExecutionPolicies.LaborRoleEntityType,
            EntitySequence = 1,
            Status = ExecutionQueueStatuses.Completed
        };
        db.ExecutionQueueItems.Add(item);
        await db.SaveChangesAsync();

        var includedAt = new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
        db.ExecutionQueueItemLogs.AddRange(
            new ExecutionQueueItemLog { ExecutionQueueItemId = item.Id, Timestamp = includedAt.AddDays(-1), Level = "Information", Message = "Anterior" },
            new ExecutionQueueItemLog { ExecutionQueueItemId = item.Id, Timestamp = includedAt, Level = "Information", Message = "Incluido" },
            new ExecutionQueueItemLog { ExecutionQueueItemId = item.Id, Timestamp = includedAt.AddDays(1), Level = "Information", Message = "Posterior" });
        await db.SaveChangesAsync();

        var service = new ExecutionQueueService(db);
        var result = await service.LogsByInternalIdAsync(
            new SATAxis.Application.Common.PagedRequest(),
            from: includedAt,
            to: includedAt);

        Assert.Equal("Incluido", Assert.Single(result.Items).Message);
    }

    [Fact]
    public async Task RealtimeCursorPublishesProgressAndFunctionalChangesWithoutExposingDebugLogs()
    {
        // Contrato de cursor y proyección; InMemory no acredita locks ni transacciones SQL.
        await using var db = CreateDatabase();
        var item = new ExecutionQueueItem
        {
            JobType = ExecutionQueueTypes.LaborRoleModelApplication,
            OperationType = ExecutionOperationTypes.UpdateAttributes,
            EntityType = ModelActionExecutionPolicies.LaborRoleEntityType,
            EntitySequence = 4,
            Status = ExecutionQueueStatuses.Queued
        };
        db.ExecutionQueueItems.Add(item);
        await db.SaveChangesAsync();
        db.ExecutionQueueItemLogs.Add(new ExecutionQueueItemLog
        {
            ExecutionQueueItemId = item.Id,
            Level = "Information",
            Message = "Solicitud registrada."
        });
        await db.SaveChangesAsync();

        var service = new ExecutionQueueService(db);
        var initial = await service.RealtimeChangesAsync(null);
        Assert.Empty(initial.Items);
        Assert.Empty(initial.Logs);
        Assert.Empty(initial.ProgressUpdates);

        item.Status = ExecutionQueueStatuses.Running;
        item.ProgressPercent = 42;
        item.ProgressMessage = "Evaluando accesos";
        db.ExecutionQueueItemLogs.Add(new ExecutionQueueItemLog
        {
            ExecutionQueueItemId = item.Id,
            Level = "Debug",
            Message = "Progreso técnico que despierta el canal de items.",
            DetailsJson = JsonSerializer.Serialize(new
            {
                status = ExecutionQueueStatuses.Running,
                progressPercent = 42,
                progressCurrent = 4,
                progressTotal = 10,
                progressMessage = "Evaluando accesos"
            })
        });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var progress = await service.RealtimeChangesAsync(initial.Cursor, batchSize: 1);
        Assert.False(progress.HasMore);
        Assert.Empty(progress.Logs);
        var progressing = Assert.Single(progress.Items);
        Assert.Equal(ExecutionQueueStatuses.Running, progressing.Status);
        Assert.Equal(42, progressing.ProgressPercent);
        var checkpoint = Assert.Single(progress.ProgressUpdates);
        Assert.Equal(item.PublicId, checkpoint.QueueItemId);
        Assert.Equal(42, checkpoint.ProgressPercent);
        Assert.Equal(4, checkpoint.ProgressCurrent);
        Assert.Equal(10, checkpoint.ProgressTotal);
        Assert.Equal("Evaluando accesos", checkpoint.ProgressMessage);

        item = await db.ExecutionQueueItems.SingleAsync(existing => existing.Id == item.Id);
        item.Status = ExecutionQueueStatuses.Completed;
        item.FinishedAt = DateTimeOffset.UtcNow;
        db.ExecutionQueueItemLogs.AddRange(
            new ExecutionQueueItemLog
            {
                ExecutionQueueItemId = item.Id,
                Level = "Information",
                Message = "Cambio de modelo aplicado."
            },
            new ExecutionQueueItemLog
            {
                ExecutionQueueItemId = item.Id,
                Level = "Information",
                Message = "Cierre funcional confirmado."
            });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var first = await service.RealtimeChangesAsync(progress.Cursor, batchSize: 1);
        Assert.True(first.HasMore);
        Assert.Equal("Cambio de modelo aplicado.", Assert.Single(first.Logs).Message);
        var changed = Assert.Single(first.Items);
        Assert.Equal(item.PublicId, changed.PublicId);
        Assert.Equal(ExecutionQueueStatuses.Completed, changed.Status);
        Assert.Equal(4, changed.EntitySequence);

        var second = await service.RealtimeChangesAsync(first.Cursor, batchSize: 1);
        Assert.False(second.HasMore);
        Assert.Equal("Cierre funcional confirmado.", Assert.Single(second.Logs).Message);
        Assert.True(second.Cursor > first.Cursor);
    }

    [Fact]
    public async Task RealtimeCursorPublishesEveryAncestorWhenADescendantChanges()
    {
        // El resumen agregado de toda la cadena cambia por el estado de los descendientes,
        // aunque los ancestros no generen otro log.
        await using var db = CreateDatabase();
        var root = new ExecutionQueueItem
        {
            QueueName = ExecutionQueueNames.IamAccess,
            JobType = ExecutionQueueTypes.AccessModelReconciliation,
            OperationType = ExecutionOperationTypes.Reconcile,
            Status = ExecutionQueueStatuses.Completed,
            ProgressPercent = 100,
            ProgressMessage = "Trabajo gobernado exterior finalizado"
        };
        db.ExecutionQueueItems.Add(root);
        await db.SaveChangesAsync();
        var parent = new ExecutionQueueItem
        {
            QueueName = ExecutionQueueNames.IamAccess,
            JobType = ExecutionQueueTypes.AccessModelReconciliation,
            OperationType = ExecutionOperationTypes.Reconcile,
            Status = ExecutionQueueStatuses.Completed,
            ProgressPercent = 100,
            ProgressMessage = "Despacho de reconciliación finalizado",
            ParentExecutionQueueItemId = root.Id
        };
        db.ExecutionQueueItems.Add(parent);
        await db.SaveChangesAsync();

        var firstChild = new ExecutionQueueItem
        {
            QueueName = ExecutionQueueNames.IamAccess,
            JobType = ExecutionQueueTypes.AccessModelPersonReconciliation,
            OperationType = ExecutionOperationTypes.Reconcile,
            Status = ExecutionQueueStatuses.Queued,
            ParentExecutionQueueItemId = parent.Id
        };
        var secondChild = new ExecutionQueueItem
        {
            QueueName = ExecutionQueueNames.IamAccess,
            JobType = ExecutionQueueTypes.AccessModelPersonReconciliation,
            OperationType = ExecutionOperationTypes.Reconcile,
            Status = ExecutionQueueStatuses.Queued,
            ParentExecutionQueueItemId = parent.Id
        };
        db.ExecutionQueueItems.AddRange(firstChild, secondChild);
        await db.SaveChangesAsync();

        var service = new ExecutionQueueService(db);
        var initial = await service.RealtimeChangesAsync(null);

        firstChild.Status = ExecutionQueueStatuses.Completed;
        db.ExecutionQueueItemLogs.Add(new ExecutionQueueItemLog
        {
            ExecutionQueueItemId = firstChild.Id,
            Level = "Debug",
            Message = "Primer hijo finalizado."
        });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var firstProgress = await service.RealtimeChangesAsync(initial.Cursor);
        Assert.Empty(firstProgress.Logs);
        Assert.Equal(3, firstProgress.Items.Count);
        var firstParentSnapshot = Assert.Single(
            firstProgress.Items,
            item => item.PublicId == parent.PublicId);
        Assert.Equal(ExecutionQueueStatuses.Running, firstParentSnapshot.OverallSummary.Status);
        Assert.Equal(50, firstParentSnapshot.OverallSummary.ProgressPercent);
        Assert.Contains(firstProgress.Items, item => item.PublicId == root.PublicId);
        Assert.Contains(firstChild.PublicId, firstProgress.DirectlyChangedOperationIds);
        Assert.DoesNotContain(root.PublicId, firstProgress.DirectlyChangedOperationIds);

        secondChild = await db.ExecutionQueueItems.SingleAsync(item => item.PublicId == secondChild.PublicId);
        secondChild.Status = ExecutionQueueStatuses.Completed;
        db.ExecutionQueueItemLogs.Add(new ExecutionQueueItemLog
        {
            ExecutionQueueItemId = secondChild.Id,
            Level = "Debug",
            Message = "Segundo hijo finalizado."
        });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var completed = await service.RealtimeChangesAsync(firstProgress.Cursor);
        Assert.Empty(completed.Logs);
        Assert.Equal(3, completed.Items.Count);
        var completedParentSnapshot = Assert.Single(
            completed.Items,
            item => item.PublicId == parent.PublicId);
        Assert.Equal(ExecutionQueueStatuses.Completed, completedParentSnapshot.OverallSummary.Status);
        Assert.True(completedParentSnapshot.OverallSummary.IsTerminal);
        Assert.Equal(100, completedParentSnapshot.OverallSummary.ProgressPercent);
        Assert.Contains(completed.Items, item => item.PublicId == root.PublicId);
        Assert.Contains(secondChild.PublicId, completed.DirectlyChangedOperationIds);
        Assert.DoesNotContain(root.PublicId, completed.DirectlyChangedOperationIds);
    }

    [Theory]
    [InlineData("workerCheckpointToken")]
    [InlineData("PolicyAccessReconciliationCheckpoint")]
    [InlineData("POLICYACTIVATIONPOPULATIONCHECKPOINT")]
    [InlineData("FORMALRELATIONSHIPPOPULATIONCHECKPOINT")]
    [InlineData("APPLICATIONCONNECTORDELETIONCHECKPOINT")]
    public async Task PublicQueueSerializationHidesPrivateStateAndPreservesTheWorkerCheckpoint(string privateProperty)
    {
        // Contrato de serialización; InMemory no acredita locks ni transacciones.
        await using var db = CreateDatabase();
        var personPublicId = Guid.NewGuid();
        var privateState = new Dictionary<string, object?> { [privateProperty] = new { personIds = new[] { 9, 12 }, token = "checkpoint-privado" } };
        var resultJson = JsonSerializer.Serialize(new
        {
            success = true, affectedPersons = 1, reconciledPersons = 2, queued = 2, failed = 0,
            approved = true, approvalCount = 1, requiredApprovalCount = 1,
            personId = personPublicId, personName = "Lucía Suárez", physicalCoverage = "NotChecked",
            nested = privateState, encoded = JsonSerializer.Serialize(privateState), rows = new[] { privateState }
        });
        var item = new ExecutionQueueItem { JobType = ExecutionQueueTypes.LaborRoleModelApplication,
            Status = ExecutionQueueStatuses.Completed, ProgressCurrent = 2, ProgressTotal = 2,
            PayloadJson = JsonSerializer.Serialize(privateState), ResultJson = resultJson };
        db.Add(item);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var queue = new ExecutionQueueService(db);
        var detail = (await queue.GetByInternalIdAsync(item.Id))!;
        var publicJson = JsonSerializer.Serialize(detail, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.DoesNotContain(privateProperty, publicJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("checkpoint-privado", publicJson);
        using var result = JsonDocument.Parse(detail.PublicResultJson);
        Assert.Equal(1, result.RootElement.GetProperty("affectedPersons").GetInt32());
        Assert.Equal(2, result.RootElement.GetProperty("reconciledPersons").GetInt32());
        Assert.Equal(1, result.RootElement.GetProperty("approvalCount").GetInt32());
        Assert.Equal(personPublicId, result.RootElement.GetProperty("personId").GetGuid());
        Assert.Equal("Lucía Suárez", result.RootElement.GetProperty("personName").GetString());
        Assert.Equal("NotChecked", result.RootElement.GetProperty("physicalCoverage").GetString());
        Assert.Equal(2, detail.ProgressCurrent);
        Assert.Equal(2, detail.ProgressTotal);
        var listed = Assert.Single((await queue.ListAsync(new SATAxis.Application.Common.PagedRequest(1, 20))).Items);
        Assert.DoesNotContain(privateProperty, JsonSerializer.Serialize(listed), StringComparison.OrdinalIgnoreCase);
        Assert.Equal("{}", listed.PublicPayloadJson);
        Assert.Equal("{}", listed.PublicResultJson);
        db.ChangeTracker.Clear();
        Assert.Equal(resultJson, (await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == item.PublicId)).ResultJson);
    }

    [Fact]
    public async Task QueueListKeepsOperationStatusButLeavesTechnicalJsonForDetail()
    {
        await using var db = CreateDatabase(); // Contrato público, no semántica transaccional.
        var item = new ExecutionQueueItem
        {
            JobType = ExecutionQueueTypes.GrantPermission,
            Status = ExecutionQueueStatuses.Completed,
            PayloadJson = "{\"action\":\"grant\",\"largeData\":\"detalle de solicitud\"}",
            ResultJson = "{\"status\":\"Completed\",\"errorMessage\":\"\",\"largeData\":\"detalle de resultado\"}"
        };
        db.ExecutionQueueItems.Add(item);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var queue = new ExecutionQueueService(db);
        var listed = Assert.Single((await queue.ListAsync(new SATAxis.Application.Common.PagedRequest(1, 20))).Items);
        var detail = (await queue.GetByInternalIdAsync(item.Id))!;
        Assert.Equal("{}", listed.PublicPayloadJson);
        using var summary = JsonDocument.Parse(listed.PublicResultJson);
        Assert.Equal("Completed", summary.RootElement.GetProperty("status").GetString());
        Assert.False(summary.RootElement.TryGetProperty("largeData", out _));
        Assert.DoesNotContain("detalle de solicitud", JsonSerializer.Serialize(listed));
        Assert.Contains("detalle de solicitud", detail.PublicPayloadJson);
        Assert.Contains("detalle de resultado", detail.PublicResultJson);
        Assert.Equal(detail.CancelBlockReason, listed.CancelBlockReason);
        Assert.Equal(detail.RetryBlockReason, listed.RetryBlockReason);
    }

    [Theory]
    [InlineData("Position", "Posición")]
    [InlineData("LaborRole", "Rol laboral")]
    [InlineData("SysUser", "Usuario del sistema")]
    public async Task OrderedWaitingUsesTheCanonicalEntityResourceEvenWhenItsDescriptionDiffers(string entityType, string label)
    {
        await using var db = CreateDatabase(); // Presentación y resolución; no acredita locks SQL.
        var publicId = Guid.NewGuid();
        if (entityType == nameof(Position)) db.Positions.Add(new Position { Id = 11, PublicId = publicId, Name = "Nombre funcional", Code = "TEST" });
        else if (entityType == nameof(LaborRole)) db.LaborRoles.Add(new LaborRole { Id = 11, PublicId = publicId, Name = "Nombre funcional", Code = "TEST" });
        else db.SysUsers.Add(new SysUser { Id = 11, PublicId = publicId, Username = "Nombre funcional" });
        await db.SaveChangesAsync();
        var item = new ExecutionQueueItem { EntityType = entityType, EntityId = 11, JobType = ExecutionQueueTypes.AccessModelReconciliation,
            Status = ExecutionQueueStatuses.Queued, WaitingReasonCode = ExecutionQueueWaitingReasonCodes.PredecessorPending,
            WaitingForResource = $"la secuencia de {entityType} #11", ProgressMessage = $"En espera del cambio anterior sobre {entityType} #11.",
            PayloadJson = $"{{\"message\":\"{entityType} #11\"}}" };
        db.ExecutionQueueItems.Add(item);
        await db.SaveChangesAsync();
        db.ExecutionQueueItemResources.Add(new ExecutionQueueItemResource { ExecutionQueueItemId = item.Id,
            ResourceKey = $"model-entity:{entityType.ToLowerInvariant()}:00000000000000000011", SafeDescription = $"la entidad {entityType} #11", IsPrimary = true });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var service = new ExecutionQueueService(db);
        var detail = (await service.GetByInternalIdAsync(item.Id))!;
        Assert.Equal(publicId, detail.WaitingResourceReference!.EntityId);
        Assert.Contains($"{label}: Nombre funcional", detail.WaitingForResource);
        Assert.Contains("Nombre funcional", detail.ProgressMessage);
        Assert.DoesNotContain("#11", JsonSerializer.Serialize(detail));
        var metricsItem = Assert.Single((await service.MetricsAsync()).PendingItems, x => x.PublicId == item.PublicId);
        Assert.Equal(publicId, metricsItem.WaitingResourceReference!.EntityId);
    }

    [Fact]
    public async Task FailedModelCanBeCancelledWithoutLosingFailureEvidence()
    {
        await using var db = CreateDatabase(); // Lógica de estado; no acredita locks ni transacciones SQL.
        var queue = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelReconciliation,
            Status = ExecutionQueueStatuses.Failed, ErrorMessage = "Falta el alcance declarado.", ResultJson = "{\"failedPhase\":\"AntesDePlataforma\"}",
            FinishedAt = DateTimeOffset.UtcNow };
        db.ExecutionQueueItems.Add(queue);
        await db.SaveChangesAsync();
        var result = await new ExecutionQueueService(db).CancelByInternalIdAsync(queue.Id, "Cancelar fallo corregible");
        Assert.Equal(ExecutionQueueStatuses.Cancelled, result!.Status);
        db.ChangeTracker.Clear();
        var persisted = await db.ExecutionQueueItems.SingleAsync(x => x.Id == queue.Id);
        Assert.Equal("Falta el alcance declarado.", persisted.ErrorMessage);
        Assert.Contains("AntesDePlataforma", persisted.ResultJson);
        Assert.True(persisted.CancelRequested);
    }

    [Fact]
    public async Task FailedModelWithUnresolvedPhysicalChildCannotBeCancelled()
    {
        await using var db = CreateDatabase();
        var parent = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelReconciliation, Status = ExecutionQueueStatuses.Failed };
        db.Add(parent);
        await db.SaveChangesAsync();
        db.Add(new ExecutionQueueItem { ParentExecutionQueueItemId = parent.Id, JobType = ExecutionQueueTypes.AccessRemediationExecution,
            Status = ExecutionQueueStatuses.Failed, Attempts = 1, ResultJson = "{}" });
        await db.SaveChangesAsync();
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new ExecutionQueueService(db).CancelByInternalIdAsync(parent.Id, "No liberar una causa incierta"));
        Assert.Contains("hijos", error.Message);
        db.ChangeTracker.Clear();
        Assert.Equal(ExecutionQueueStatuses.Failed, (await db.ExecutionQueueItems.SingleAsync(x => x.Id == parent.Id)).Status);
    }

    [Fact]
    public async Task FailedPhysicalOperationBeforePlatformCanBeCancelled()
    {
        await using var db = CreateDatabase();
        var task = new AccessRemediationTask { Status = AccessRemediationStatuses.Failed, ResultSummary = "{\"externalMutationStarted\":false}" };
        db.Add(task);
        await db.SaveChangesAsync();
        var item = new ExecutionQueueItem { EntityType = nameof(AccessRemediationTask), EntityId = task.Id,
            JobType = ExecutionQueueTypes.AccessRemediationExecution, Status = ExecutionQueueStatuses.Failed,
            Attempts = 1, ResultJson = "{\"externalMutationStarted\":false}" };
        db.Add(item);
        await db.SaveChangesAsync();
        var service = new ExecutionQueueService(db);
        Assert.Null((await service.GetByInternalIdAsync(item.Id))!.CancelBlockReason);
        Assert.Equal(ExecutionQueueStatuses.Cancelled, (await service.CancelByInternalIdAsync(item.Id, "Fallo anterior a plataforma"))!.Status);
        db.ChangeTracker.Clear();
        Assert.Equal(AccessRemediationStatuses.Cancelled, (await db.AccessRemediationTasks.SingleAsync(x => x.Id == task.Id)).Status);
        Assert.Equal("{\"externalMutationStarted\":false}", (await db.AccessRemediationTasks.SingleAsync(x => x.Id == task.Id)).ResultSummary);
    }

    [Theory]
    [InlineData("{\"externalMutationStarted\":true}")]
    [InlineData("{}")]
    public async Task FailedPhysicalOperationWithUnknownOrStartedEffectCannotBeCancelled(string resultJson)
    {
        await using var db = CreateDatabase();
        var item = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessRemediationExecution,
            Status = ExecutionQueueStatuses.Failed, Attempts = 1, ResultJson = resultJson };
        db.ExecutionQueueItems.Add(item);
        await db.SaveChangesAsync();
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new ExecutionQueueService(db).CancelByInternalIdAsync(item.Id, "No ocultar efecto externo"));
        Assert.Contains("efecto externo", error.Message);
        db.ChangeTracker.Clear();
        Assert.Equal(ExecutionQueueStatuses.Failed, (await db.ExecutionQueueItems.SingleAsync(x => x.Id == item.Id)).Status);
    }

    [Fact]
    public async Task AccessRemediationEnqueueUsesSpanishSummaryWithoutInternalEntityIdentifier()
    {
        // Esta prueba acredita el mensaje público; no prueba transacciones ni restricciones relacionales.
        await using var db = CreateDatabase();
        var item = await new ExecutionQueueService(db).EnqueueAsync(new EnqueueExecutionRequest(
            JobType: ExecutionQueueTypes.AccessRemediationExecution,
            QueueName: ExecutionQueueNames.PlatformRemediation,
            PayloadJson: "{\"accessRemediationTaskId\":342}",
            Priority: "Normal",
            PriorityWeight: 50,
            AvailableAt: DateTimeOffset.UtcNow,
            RequestSource: "Prueba de mensaje inicial",
            EntityType: nameof(AccessRemediationTask),
            InternalEntityId: 342));

        Assert.Equal("Ejecutar cambio de acceso", item.ProgressMessage);
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(item, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        Assert.Equal(item.PublicId, json.RootElement.GetProperty("id").GetGuid());
        Assert.Equal("Ejecutar cambio de acceso", json.RootElement.GetProperty("progressMessage").GetString());
        db.ChangeTracker.Clear();
        var persisted = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == item.PublicId);
        Assert.Equal("Ejecutar cambio de acceso", persisted.ProgressMessage);
    }

    [Theory]
    [InlineData("{}", false)]
    [InlineData("{\"externalMutationStarted\":true}", false)]
    [InlineData("{\"phase\":\"AntesDePlataforma\"}", true)]
    public async Task ManualRetryEnforcesTheSameSafetyPolicyPublishedToTheMonitor(string resultJson, bool allowed)
    {
        await using var db = CreateDatabase();
        var task = new AccessRemediationTask { TaskNumber = "REINTENTO-SEGURO", Status = AccessRemediationStatuses.Failed,
            ResultSummary = resultJson, IsAutomatic = true, IsDryRunOnly = false };
        db.AccessRemediationTasks.Add(task);
        await db.SaveChangesAsync();
        var item = new ExecutionQueueItem
        {
            JobType = ExecutionQueueTypes.AccessRemediationExecution, QueueName = ExecutionQueueNames.PlatformRemediation,
            Status = ExecutionQueueStatuses.Failed, Attempts = 1, MaxAttempts = 3,
            EntityType = nameof(AccessRemediationTask), EntityId = task.Id,
            ResultJson = resultJson, ErrorMessage = "Error previo conservado"
        };
        db.ExecutionQueueItems.Add(item);
        await db.SaveChangesAsync();
        var service = new ExecutionQueueService(db);
        if (allowed)
        {
            var retried = await service.RetryByInternalIdAsync(item.Id);
            Assert.Equal(ExecutionQueueStatuses.Retry, retried!.Status);
            Assert.Null(retried.RetryBlockReason);
            Assert.Equal(1, retried.Attempts);
        }
        else
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.RetryByInternalIdAsync(item.Id));
            Assert.Equal(ExecutionQueueStatuses.Failed, item.Status);
            Assert.Equal("Error previo conservado", item.ErrorMessage);
            Assert.Equal(resultJson, item.ResultJson);
            Assert.Empty(await db.ExecutionQueueItemLogs.ToListAsync());
        }
    }

    [Fact]
    public async Task ManualRetryPreservesPopulationProgressWhenAWorkerCheckpointExists()
    {
        await using var db = CreateDatabase();
        var item = new ExecutionQueueItem
        {
            QueueName = "AccessImpact",
            JobType = ExecutionQueueTypes.LaborRoleModelApplication,
            Status = ExecutionQueueStatuses.Failed,
            Attempts = 1,
            ProgressPercent = 72,
            ProgressCurrent = 39,
            ProgressTotal = 53,
            ResultJson = "{\"success\":false,\"workerCheckpointToken\":\"population-v1:token\"}",
            ErrorMessage = "Error previo"
        };
        db.ExecutionQueueItems.Add(item);
        await db.SaveChangesAsync();

        var retried = await new ExecutionQueueService(db).RetryByInternalIdAsync(item.Id);

        Assert.Equal(ExecutionQueueStatuses.Retry, retried!.Status);
        Assert.Equal(72, retried.ProgressPercent);
        Assert.Equal(39, retried.ProgressCurrent);
        Assert.Equal(53, retried.ProgressTotal);
        Assert.Contains("checkpoint 39/53", retried.ProgressMessage, StringComparison.Ordinal);
        Assert.Contains("workerCheckpointToken", retried.ResultJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UpgradeSelfHealsImportsAndClaimsAnExistingTestDataJob()
    {
        await using var db = CreateDatabase();
        db.SystemParameters.AddRange(
            Parameter("ExecutionQueueSettingsSchemaVersion", "267"),
            Parameter("ExecutionQueueEnabledQueues", "certification,iam-access,platform-remediation,reports,notifications,scheduled,default"),
            Parameter("ExecutionQueuePaused", "false"),
            Parameter("ExecutionQueueWorkerThreads", "4"),
            Parameter("ExecutionQueuePollingSeconds", "1"),
            Parameter("ExecutionQueueLockMinutes", "10"));
        db.ExecutionQueueItems.Add(new ExecutionQueueItem
        {
            QueueName = ExecutionQueueNames.Imports,
            JobType = TestDataQueueJobTypes.Load,
            Status = ExecutionQueueStatuses.Queued,
            AvailableAt = DateTimeOffset.UtcNow.AddMinutes(-1),
            CorrelationId = Guid.NewGuid().ToString("N"),
            MaxAttempts = 2
        });
        await db.SaveChangesAsync();

        var service = new ExecutionQueueService(db);
        var settings = await service.GetSettingsAsync();

        Assert.Contains(settings.Queues, queue =>
            queue.QueueName == ExecutionQueueNames.Imports && queue.Enabled);
        Assert.Equal("1", await db.SystemParameters
            .Where(x => x.Key == "ExecutionQueueSettingsSchemaVersion")
            .Select(x => x.Value)
            .SingleAsync());

        var claimed = await service.ClaimNextAsync("TEST-SATAxisWorker-1", TimeSpan.FromMinutes(10));
        Assert.NotNull(claimed);
        Assert.Equal(TestDataQueueJobTypes.Load, claimed!.JobType);
        Assert.Equal(ExecutionQueueNames.Imports, claimed.QueueName);
        Assert.Equal(ExecutionQueueStatuses.Running, claimed.Status);
        Assert.Equal("TEST-SATAxisWorker-1", claimed.LockedByWorkerName);
    }

    [Fact]
    public async Task TestDataScenarioOperationOwnsAnExclusiveWorkerWindow()
    {
        await using var db = CreateDatabase();
        db.SystemParameters.AddRange(
            Parameter("ExecutionQueueSettingsSchemaVersion", "1"),
            Parameter("ExecutionQueue.InitialConfigurationCompleted", "true"),
            Parameter("ExecutionQueueEnabledQueues", "imports,iam-access"),
            Parameter("ExecutionQueuePaused", "false"),
            Parameter("ExecutionQueueWorkerThreads", "4"),
            Parameter("ExecutionQueuePollingSeconds", "1"),
            Parameter("ExecutionQueueLockMinutes", "10"),
            Parameter("ExecutionQueue.Queue.imports.MaxConcurrency", "1"),
            Parameter("ExecutionQueue.Queue.iam-access.MaxConcurrency", "4"));
        var backgroundWork = new ExecutionQueueItem
        {
            QueueName = ExecutionQueueNames.IamAccess,
            JobType = "test-background-work",
            Status = ExecutionQueueStatuses.Queued,
            PriorityWeight = 1,
            AvailableAt = DateTimeOffset.UtcNow.AddMinutes(-1),
            CorrelationId = Guid.NewGuid().ToString("N"),
            MaxAttempts = 1
        };
        var testDataLoad = new ExecutionQueueItem
        {
            QueueName = ExecutionQueueNames.Imports,
            JobType = TestDataQueueJobTypes.Load,
            Status = ExecutionQueueStatuses.Queued,
            PriorityWeight = 25,
            AvailableAt = DateTimeOffset.UtcNow.AddMinutes(-1),
            CorrelationId = Guid.NewGuid().ToString("N"),
            MaxAttempts = 2
        };
        db.ExecutionQueueItems.AddRange(backgroundWork, testDataLoad);
        await db.SaveChangesAsync();

        var service = new ExecutionQueueService(db);
        var loadClaim = await service.ClaimNextAsync("TEST-SATAxisWorker-1", TimeSpan.FromMinutes(10));

        Assert.NotNull(loadClaim);
        Assert.Equal(testDataLoad.PublicId, loadClaim!.PublicId);
        Assert.Equal(TestDataQueueJobTypes.Load, loadClaim.JobType);
        Assert.Null(await service.ClaimNextAsync("TEST-SATAxisWorker-2", TimeSpan.FromMinutes(10)));
        Assert.Equal(0, backgroundWork.Attempts);
        Assert.Equal(ExecutionQueueStatuses.Queued, backgroundWork.Status);

        var trackedLoad = await db.ExecutionQueueItems.SingleAsync(x => x.Id == testDataLoad.Id);
        trackedLoad.Status = ExecutionQueueStatuses.Completed;
        trackedLoad.FinishedAt = DateTimeOffset.UtcNow;
        trackedLoad.LockedUntil = null;
        trackedLoad.LockedByWorkerName = string.Empty;
        await db.SaveChangesAsync();

        var backgroundClaim = await service.ClaimNextAsync("TEST-SATAxisWorker-2", TimeSpan.FromMinutes(10));
        Assert.NotNull(backgroundClaim);
        Assert.Equal(backgroundWork.PublicId, backgroundClaim!.PublicId);
        Assert.Equal("test-background-work", backgroundClaim.JobType);
    }

    [Fact]
    public async Task PersonReconciliationsUseOneEffectiveAccessWriterAtATime()
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        await db.SaveChangesAsync();
        var service = new ExecutionQueueService(db);
        var first = await service.EnqueueAsync(new EnqueueExecutionRequest(
            JobType: ExecutionQueueTypes.AccessModelPersonReconciliation,
            QueueName: ExecutionQueueNames.IamAccess,
            PayloadJson: JsonSerializer.Serialize(new { personId = 4101 }),
            Priority: "Normal",
            PriorityWeight: 50,
            RequestSource: "Prueba de serialización de escritura",
            EntityType: nameof(Person),
            InternalEntityId: 4101,
            Resources:
            [
                new EnqueueExecutionResourceRequest(
                    "person-access:00000000000000004101",
                    "el acceso efectivo de la Persona")
            ]));
        var second = await service.EnqueueAsync(new EnqueueExecutionRequest(
            JobType: ExecutionQueueTypes.AccessModelPersonReconciliation,
            QueueName: ExecutionQueueNames.IamAccess,
            PayloadJson: JsonSerializer.Serialize(new { personId = 4102 }),
            Priority: "Normal",
            PriorityWeight: 50,
            RequestSource: "Prueba de serialización de escritura",
            EntityType: nameof(Person),
            InternalEntityId: 4102,
            Resources:
            [
                new EnqueueExecutionResourceRequest(
                    "person-access:00000000000000004102",
                    "el acceso efectivo de la Persona")
            ]));

        var firstClaim = await service.ClaimNextAsync("TEST-SATAxisWorker-1", TimeSpan.FromMinutes(10));
        var blockedClaim = await service.ClaimNextAsync("TEST-SATAxisWorker-2", TimeSpan.FromMinutes(10));

        Assert.NotNull(firstClaim);
        Assert.Equal(first.PublicId, firstClaim!.PublicId);
        Assert.Null(blockedClaim);
        var waiting = await db.ExecutionQueueItems.SingleAsync(x => x.Id == second.Id);
        Assert.Equal(0, waiting.Attempts);
        Assert.Equal(first.Id, waiting.WaitingForExecutionQueueItemId);
        Assert.Contains("escritura del acceso técnico efectivo", waiting.WaitingForResource, StringComparison.Ordinal);
        Assert.Contains("access-model-person-reconciliation:writer", waiting.ResourceKeysJson, StringComparison.Ordinal);

        await service.CompleteOwnedByInternalIdAsync(
            first.Id,
            "TEST-SATAxisWorker-1",
            new CompleteExecutionQueueItemRequest(true));
        var secondClaim = await service.ClaimNextAsync("TEST-SATAxisWorker-2", TimeSpan.FromMinutes(10));

        Assert.NotNull(secondClaim);
        Assert.Equal(second.PublicId, secondClaim!.PublicId);
    }

    [Fact]
    public async Task SchedulerDoesNotPublishWorkWhileATestDataScenarioOperationIsActive()
    {
        await using var db = CreateDatabase();
        var now = DateTimeOffset.UtcNow;
        db.ExecutionQueueItems.Add(new ExecutionQueueItem
        {
            QueueName = ExecutionQueueNames.Imports,
            JobType = TestDataQueueJobTypes.Load,
            Status = ExecutionQueueStatuses.Running,
            AvailableAt = now.AddMinutes(-1),
            CorrelationId = Guid.NewGuid().ToString("N"),
            MaxAttempts = 2
        });
        db.ScheduledJobs.Add(new ScheduledJob
        {
            Code = "TEST-DUE-DURING-DEMO-LOAD",
            Name = "No ejecutar durante la carga de datos de prueba",
            IsEnabled = true,
            Status = "Ready",
            NextRunAt = now.AddMinutes(-1)
        });
        await db.SaveChangesAsync();
        var coordinator = new ScheduledExecutionCoordinator(
            new EfApplicationDataSession(db),
            new ExecutionQueueService(db),
            null!,
            null!,
            null!,
            null!);

        var enqueued = await coordinator.EnqueueDueAsync(now);

        Assert.Equal(0, enqueued);
        Assert.Single(await db.ExecutionQueueItems.ToListAsync());
        Assert.Equal("Ready", await db.ScheduledJobs.Select(x => x.Status).SingleAsync());
    }

    [Fact]
    public async Task ExplicitlyDisabledQueueRejectsNewWorkInsteadOfLeavingItOrphaned()
    {
        await using var db = CreateDatabase();
        db.SystemParameters.AddRange(
            Parameter("ExecutionQueueSettingsSchemaVersion", "1"),
            Parameter("ExecutionQueue.InitialConfigurationCompleted", "true"),
            Parameter("ExecutionQueueEnabledQueues", "certification,iam-access,platform-remediation,reports,notifications,scheduled,default"),
            Parameter("ExecutionQueuePaused", "false"));
        await db.SaveChangesAsync();

        var service = new ExecutionQueueService(db);
        var exception = await Assert.ThrowsAsync<ExecutionQueueDisabledException>(() =>
            service.EnqueueAsync(new EnqueueExecutionRequest(
                TestDataQueueJobTypes.Load,
                ExecutionQueueNames.Imports,
                "{}")));

        Assert.Equal(ExecutionQueueNames.Imports, exception.QueueName);
        Assert.Empty(await db.ExecutionQueueItems.ToListAsync());
    }

    [Fact]
    public async Task LegacyRemediationQueueIsMigratedToTheCanonicalQueue()
    {
        await using var db = CreateDatabase();
        db.SystemParameters.AddRange(
            Parameter("ExecutionQueueSettingsSchemaVersion", "267"),
            Parameter("ExecutionQueueEnabledQueues", "certification,iam-access,imports,remediation,reports,notifications,scheduled,default"),
            Parameter("ExecutionQueuePaused", "false"));
        db.ExecutionQueueItems.Add(new ExecutionQueueItem
        {
            QueueName = ExecutionQueueNames.LegacyRemediation,
            JobType = CertificationCampaignQueueJobTypes.RemediateRun,
            Status = ExecutionQueueStatuses.Queued,
            AvailableAt = DateTimeOffset.UtcNow.AddMinutes(-1),
            CorrelationId = Guid.NewGuid().ToString("N")
        });
        await db.SaveChangesAsync();

        var service = new ExecutionQueueService(db);
        var settings = await service.GetSettingsAsync();

        Assert.Contains(settings.Queues, queue =>
            queue.QueueName == ExecutionQueueNames.PlatformRemediation && queue.Enabled);
        var row = await db.ExecutionQueueItems.SingleAsync();
        Assert.Equal(ExecutionQueueNames.PlatformRemediation, row.QueueName);
    }


    [Fact]
    public async Task ConnectorJobsUseTheImportsQueueAndCannotCreateAnOrphanQueue()
    {
        await using var db = CreateDatabase();
        db.SystemParameters.AddRange(
            Parameter("ExecutionQueueSettingsSchemaVersion", "1"),
            Parameter("ExecutionQueue.InitialConfigurationCompleted", "true"),
            Parameter("ExecutionQueueEnabledQueues", string.Join(',', ExecutionQueueNames.All)),
            Parameter("ExecutionQueuePaused", "false"));
        await db.SaveChangesAsync();

        var service = new ExecutionQueueService(db);
        var item = await service.EnqueueAsync(new EnqueueExecutionRequest(
            JobType: ExecutionQueueTypes.ConnectorRead,
            QueueName: ExecutionQueueNames.Default,
            PayloadJson: "{}"));

        Assert.Equal(ExecutionQueueNames.Imports, item.QueueName);
        Assert.DoesNotContain(item.QueueName, new[]
        {
            ExecutionQueueNames.LegacyConnectors,
            ExecutionQueueNames.LegacyRemediation
        });
    }

    [Fact]
    public async Task MetricsCountEveryUnfinishedQueueItemAsPending()
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        var statuses = new[]
        {
            ExecutionQueueStatuses.Queued,
            ExecutionQueueStatuses.Scheduled,
            ExecutionQueueStatuses.Running,
            ExecutionQueueStatuses.Retry,
            ExecutionQueueStatuses.Paused,
            ExecutionQueueStatuses.Completed,
            ExecutionQueueStatuses.Failed,
            ExecutionQueueStatuses.Cancelled,
            ExecutionQueueStatuses.Rejected
        };
        db.ExecutionQueueItems.AddRange(statuses.Select((status, index) => new ExecutionQueueItem
        {
            QueueName = ExecutionQueueNames.Default,
            JobType = $"MetricsPending-{index}",
            Status = status,
            AvailableAt = DateTimeOffset.UtcNow,
            CorrelationId = Guid.NewGuid().ToString("N"),
            MaxAttempts = 3
        }));
        await db.SaveChangesAsync();

        var metrics = await new ExecutionQueueService(db).MetricsAsync();

        Assert.Equal(9, metrics.Total);
        Assert.Equal(5, metrics.Pending);
        Assert.Equal(1, metrics.Running);
        Assert.Equal(1, metrics.Retry);
        Assert.Equal(1, metrics.Paused);
    }

    [Fact]
    public void WorkerRegistersHandlersForTestDataAndQueueSmokeTests()
    {
        var services = new ServiceCollection();
        services.AddSataxisWorkerQueueProcessing();

        var handlerTypes = services
            .Where(x => x.ServiceType == typeof(IExecutionQueueJobHandler))
            .Select(x => x.ImplementationType)
            .Where(x => x is not null)
            .Select(x => x!)
            .ToHashSet();

        Assert.Contains(typeof(TestDataQueueJobHandler), handlerTypes);
        Assert.Contains(typeof(QueueSmokeTestJobHandler), handlerTypes);
        Assert.Contains(typeof(UnsupportedQueueJobHandler), handlerTypes);
        Assert.Contains(services, descriptor =>
            descriptor.ServiceType == typeof(PopulationPersonOperationExecutor)
            && descriptor.Lifetime == ServiceLifetime.Singleton);
        Assert.True(new QueueSmokeTestJobHandler().CanHandle(ExecutionQueueSystemJobTypes.QueueSmokeTest));
        var accessHandler = new AccessImpactQueueJobHandler(null!, null!, null!, null!, null!, null!, null!);
        Assert.True(accessHandler.CanHandle(ExecutionQueueTypes.GrantPermission));
        Assert.True(accessHandler.CanHandle(ExecutionQueueTypes.RevokePermission));
        Assert.True(accessHandler.CanHandle(ExecutionQueueTypes.AccessModelPersonReconciliation));
        Assert.True(accessHandler.CanHandle(ExecutionQueueTypes.OrganizationUnitPositionLifecycle));
        Assert.True(accessHandler.CanHandle(ExecutionQueueTypes.FormalOrganizationLifecycle));
        Assert.True(accessHandler.CanHandle(ExecutionQueueTypes.TechnicalCatalogLifecycle));
        Assert.True(accessHandler.CanHandle(ExecutionQueueTypes.OperationalCatalogLifecycle));
        Assert.True(accessHandler.CanHandle(ExecutionQueueTypes.AccessRemediationExecution));
    }

    [Fact]
    [Trait("Category", "LegacyFrontendSourceInspection")]
    public void DirectPermissionQueueJobsUseTheGovernedRemediationTaskContract()
    {
        var root = FindRepositoryRoot();
        var handler = File.ReadAllText(Path.Combine(
            root,
            "backend",
            "src",
            "SATAxis.Worker",
            "QueueProcessing",
            "AccessImpactQueueJobHandler.cs"));
        var executionPolicy = File.ReadAllText(Path.Combine(
            root,
            "backend",
            "src",
            "SATAxis.Application",
            "Operations",
            "AccessRemediationExecutionPolicy.cs"));
        var personRepository = File.ReadAllText(Path.Combine(
            root,
            "frontend",
            "src",
            "features",
            "persons",
            "api",
            "personAbmRepository.ts"));

        Assert.Contains("ExecuteAccessRemediationTaskAsync", handler, StringComparison.Ordinal);
        Assert.Contains("PERMISSION_TASK_EXECUTION_INCOMPLETE", handler, StringComparison.Ordinal);
        Assert.Contains("InternalExecutionQueueItemId: context.Item.Id", handler, StringComparison.Ordinal);
        Assert.Contains("ExecutionQueueWorkerName: context.Item.LockedByWorkerName", handler, StringComparison.Ordinal);
        Assert.Contains("AccessRemediationExecutionPolicy.IsCompleted", handler, StringComparison.Ordinal);
        Assert.Contains("AccessRemediationStatuses.Verified", executionPolicy, StringComparison.Ordinal);
        Assert.DoesNotContain("api.create(\"accounttechnicalpermissionassignments\"", personRepository, StringComparison.Ordinal);
        Assert.DoesNotContain("api.create(\"accounttechnicalroleassignments\"", personRepository, StringComparison.Ordinal);
    }

    [Fact]
    public void AccessRemediationExecutionRecoversConcurrentIdentityResolutionAndPersistsFailure()
    {
        var root = FindRepositoryRoot();
        var service = File.ReadAllText(Path.Combine(
            root,
            "backend",
            "src",
            "SATAxis.Infrastructure",
            "Services",
            "AccessImpactService.cs"));

        Assert.Contains("PersistAccessRemediationFailureAsync", service, StringComparison.Ordinal);
        Assert.Contains("_db.ChangeTracker.Clear()", service, StringComparison.Ordinal);
        Assert.Contains("entry.ReloadAsync(cancellationToken)", service, StringComparison.Ordinal);
        Assert.Contains("La identidad externa fue verificada por otra operación concurrente.", service, StringComparison.Ordinal);
        Assert.Contains("La identidad externa ya estaba verificada para este Conector.", service, StringComparison.Ordinal);
        Assert.Contains("GovernedApplicationConnectorAccountRecipientSynchronization", service, StringComparison.Ordinal);
        Assert.Contains("TryReadObservedPermissionState", service, StringComparison.Ordinal);
        Assert.Contains("CompletePlatformSynchronizationByInternalIdsAsync", service, StringComparison.Ordinal);
        Assert.Contains("SupersedeOppositePermissionTasksAsync", service, StringComparison.Ordinal);
        Assert.Contains("IsPermissionExpectedForAccountAsync", service, StringComparison.Ordinal);
        Assert.Contains("La revocación fue cancelada porque el Permiso Técnico todavía tiene una fuente vigente", service, StringComparison.Ordinal);
        Assert.Contains("El otorgamiento fue cancelado porque el Permiso Técnico ya no forma parte del acceso esperado", service, StringComparison.Ordinal);
        Assert.Contains("TransitionAccessRemediationTaskToRunningAsync", service, StringComparison.Ordinal);
        Assert.Contains("PersistAccessRemediationPrePlatformOutcomeAsync", service, StringComparison.Ordinal);
        Assert.Contains("ACCESS_REMEDIATION_CONCURRENCY_BEFORE_PLATFORM", service, StringComparison.Ordinal);
        Assert.Contains("ACCESS_REMEDIATION_CONCURRENCY_AFTER_PLATFORM", service, StringComparison.Ordinal);
        Assert.Contains("ACCESS_REMEDIATION_ALREADY_RUNNING", service, StringComparison.Ordinal);
        Assert.Contains("InternalExecutionQueueItemId", service, StringComparison.Ordinal);
        Assert.Contains("No reintentar automáticamente; verificar primero el estado externo", service, StringComparison.Ordinal);
        Assert.DoesNotContain("La operación encontró un cambio concurrente sobre la identidad externa.", service, StringComparison.Ordinal);
    }

    [Fact]
    public void AccessRemediationQueueRequiresVerifiedTerminalStateAndReusesVerifiedExecution()
    {
        var root = FindRepositoryRoot();
        var service = File.ReadAllText(Path.Combine(
            root,
            "backend",
            "src",
            "SATAxis.Infrastructure",
            "Services",
            "AccessImpactService.cs"));
        var handler = File.ReadAllText(Path.Combine(
            root,
            "backend",
            "src",
            "SATAxis.Worker",
            "QueueProcessing",
            "AccessImpactQueueJobHandler.cs"));
        var executionPolicy = File.ReadAllText(Path.Combine(
            root,
            "backend",
            "src",
            "SATAxis.Application",
            "Operations",
            "AccessRemediationExecutionPolicy.cs"));
        var governedStart = handler.IndexOf("private async Task<object> ExecuteAccessRemediationTaskAsync", StringComparison.Ordinal);
        var permissionStart = handler.IndexOf("private async Task<object> ExecutePermissionTaskAsync", governedStart, StringComparison.Ordinal);
        var governedHandler = handler[governedStart..permissionStart];

        Assert.Contains("ACCESS_REMEDIATION_EXECUTION_INCOMPLETE", governedHandler, StringComparison.Ordinal);
        Assert.Contains("AccessRemediationExecutionPolicy.IsCompleted", governedHandler, StringComparison.Ordinal);
        Assert.Contains("AccessRemediationExecutionPolicy.CanRetryAutomatically", governedHandler, StringComparison.Ordinal);
        Assert.Contains("AccessRemediationStatuses.Verified", executionPolicy, StringComparison.Ordinal);
        Assert.Contains("AccessRemediationStatuses.Cancelled", executionPolicy, StringComparison.Ordinal);
        Assert.DoesNotContain("if (result.Status == AccessRemediationStatuses.Failed)", governedHandler, StringComparison.Ordinal);
        Assert.Contains("if (task.Status == AccessRemediationStatuses.Verified)", service, StringComparison.Ordinal);
        Assert.Contains("_db.AutomatedRemediationRuns.AsNoTracking()", service, StringComparison.Ordinal);
        Assert.Contains("La tarea verificada no tiene una ejecución automatizada persistida", service, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExhaustedTransientFailureRetriesReconcileTheRemediationTaskAsFailed()
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        var item = await AddRemediationJobAsync(db, "TASK-PENDING-RESOLUTION", 2101, 2201, 2301);
        var service = new ExecutionQueueService(db);
        var request = new CompleteExecutionQueueItemRequest(
            Success: false,
            ResultJson: "{\"status\":\"Failed\",\"errorCode\":\"SQL_TRANSIENT_1205\",\"retryable\":true,\"userAction\":\"Indicación previa\",\"workerCheckpointToken\":\"paso-1\"}",
            ErrorMessage: "No pudo consultarse el conector por una falla técnica transitoria.",
            Retryable: true, ErrorCode: "SQL_TRANSIENT_1205", UserAction: "Indicación previa");

        for (var attempt = 1; attempt <= item.MaxAttempts; attempt++)
        {
            var claimed = await service.ClaimNextAsync("worker-pending-resolution", TimeSpan.FromMinutes(10));
            Assert.Equal(item.Id, claimed!.Id);

            var completed = await service.CompleteOwnedByInternalIdAsync(
                item.Id,
                "worker-pending-resolution",
                request);
            var task = await db.AccessRemediationTasks.SingleAsync(x => x.Id == item.EntityId);

            using var detail = JsonDocument.Parse(completed!.ResultJson);
            Assert.True(detail.RootElement.GetProperty("retryable").GetBoolean());
            Assert.Equal("paso-1", detail.RootElement.GetProperty("workerCheckpointToken").GetString());
            Assert.StartsWith(attempt < item.MaxAttempts ? "Se programó otro intento" : "Se agotaron los intentos automáticos",
                detail.RootElement.GetProperty("userAction").GetString());
            if (attempt < item.MaxAttempts)
            {
                Assert.Equal(ExecutionQueueStatuses.Retry, completed.Status);
                Assert.Equal(AccessRemediationStatuses.PendingExecution, task.Status);
                item.AvailableAt = DateTimeOffset.UtcNow.AddSeconds(-1);
                await db.SaveChangesAsync();
            }
        }

        var terminalItem = await db.ExecutionQueueItems.SingleAsync(x => x.Id == item.Id);
        var terminalTask = await db.AccessRemediationTasks.SingleAsync(x => x.Id == item.EntityId);
        Assert.Equal(ExecutionQueueStatuses.Failed, terminalItem.Status);
        Assert.Equal(AccessRemediationStatuses.Failed, terminalTask.Status);
        Assert.Equal(request.ErrorMessage, terminalTask.ErrorMessage);
    }

    [Fact]
    public async Task FailureBeforeFunctionalExecutionReconcilesThePendingTask()
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        var item = await AddRemediationJobAsync(db, "TASK-PRE-EXECUTION-FAILURE", 2102, 2202, 2302);
        item.Status = ExecutionQueueStatuses.Running;
        item.Attempts = item.MaxAttempts;
        item.LockedByWorkerName = "worker-pre-execution";
        await db.SaveChangesAsync();
        var service = new ExecutionQueueService(db);

        await service.CompleteOwnedByInternalIdAsync(
            item.Id,
            "worker-pre-execution",
            new CompleteExecutionQueueItemRequest(
                Success: false,
                ErrorMessage: "El trabajo falló antes de iniciar la ejecución funcional.",
                Retryable: false));

        var task = await db.AccessRemediationTasks.SingleAsync(x => x.Id == item.EntityId);
        Assert.Equal(AccessRemediationStatuses.Failed, task.Status);
        Assert.Equal("El trabajo falló antes de iniciar la ejecución funcional.", task.ErrorMessage);
    }

    [Theory]
    [InlineData(AccessRemediationStatuses.Verified)]
    [InlineData(AccessRemediationStatuses.Cancelled)]
    [InlineData(AccessRemediationStatuses.Closed)]
    [InlineData(AccessRemediationStatuses.Rejected)]
    public async Task TerminalRemediationStatesArePreservedWhenWorkerCompletionArrivesLate(string terminalStatus)
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        var item = await AddRemediationJobAsync(db, $"TASK-{terminalStatus}", 2103, 2203, 2303);
        var task = await db.AccessRemediationTasks.SingleAsync(x => x.Id == item.EntityId);
        task.Status = terminalStatus;
        task.ErrorMessage = "Resultado funcional posterior";
        item.Status = ExecutionQueueStatuses.Running;
        item.Attempts = item.MaxAttempts;
        item.LockedByWorkerName = "worker-late-completion";
        await db.SaveChangesAsync();
        var service = new ExecutionQueueService(db);

        await service.CompleteOwnedByInternalIdAsync(
            item.Id,
            "worker-late-completion",
            new CompleteExecutionQueueItemRequest(
                Success: false,
                ErrorMessage: "Error viejo del Worker",
                Retryable: false));

        Assert.Equal(terminalStatus, task.Status);
        Assert.Equal("Resultado funcional posterior", task.ErrorMessage);
    }

    [Fact]
    public async Task NewerAccessRemediationExecutionPreventsLateFailureFromOverwritingTheTask()
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        var oldItem = await AddRemediationJobAsync(db, "TASK-NEWER-EXECUTION", 2104, 2204, 2304);
        oldItem.Status = ExecutionQueueStatuses.Running;
        oldItem.Attempts = oldItem.MaxAttempts;
        oldItem.LockedByWorkerName = "worker-old-execution";
        var newerItem = new ExecutionQueueItem
        {
            QueueName = ExecutionQueueNames.PlatformRemediation,
            JobType = ExecutionQueueTypes.AccessRemediationExecution,
            Status = ExecutionQueueStatuses.Queued,
            AvailableAt = DateTimeOffset.UtcNow.AddMinutes(1),
            CorrelationId = Guid.NewGuid().ToString("N"),
            EntityType = nameof(AccessRemediationTask),
            EntityId = oldItem.EntityId,
            PayloadJson = $"{{\"accessRemediationTaskId\":{oldItem.EntityId}}}",
            MaxAttempts = 3
        };
        db.ExecutionQueueItems.Add(newerItem);
        await db.SaveChangesAsync();
        var service = new ExecutionQueueService(db);

        await service.CompleteOwnedByInternalIdAsync(
            oldItem.Id,
            "worker-old-execution",
            new CompleteExecutionQueueItemRequest(
                Success: false,
                ErrorMessage: "Error de la ejecución anterior",
                Retryable: false));

        var task = await db.AccessRemediationTasks.SingleAsync(x => x.Id == oldItem.EntityId);
        Assert.True(newerItem.Id > oldItem.Id);
        Assert.Equal(ExecutionQueueStatuses.Failed, oldItem.Status);
        Assert.Equal(AccessRemediationStatuses.PendingExecution, task.Status);
        Assert.True(string.IsNullOrEmpty(task.ErrorMessage));
    }

    [Fact]
    public async Task TerminalAccessRemediationFailureReconciliationIsIdempotent()
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        var item = await AddRemediationJobAsync(db, "TASK-IDEMPOTENT-FAILURE", 2105, 2205, 2305);
        item.Status = ExecutionQueueStatuses.Running;
        item.Attempts = item.MaxAttempts;
        item.LockedByWorkerName = "worker-idempotent-failure";
        await db.SaveChangesAsync();
        var service = new ExecutionQueueService(db);
        var request = new CompleteExecutionQueueItemRequest(
            Success: false,
            ErrorMessage: "Error terminal estable",
            Retryable: false);

        await service.CompleteOwnedByInternalIdAsync(item.Id, "worker-idempotent-failure", request);
        var logCount = await db.ExecutionQueueItemLogs.CountAsync(x => x.ExecutionQueueItemId == item.Id);
        await service.CompleteByInternalIdAsync(item.Id, request);

        var task = await db.AccessRemediationTasks.SingleAsync(x => x.Id == item.EntityId);
        Assert.Equal(AccessRemediationStatuses.Failed, task.Status);
        Assert.Equal("Error terminal estable", task.ErrorMessage);
        Assert.Equal(logCount, await db.ExecutionQueueItemLogs.CountAsync(x => x.ExecutionQueueItemId == item.Id));
    }

    [Fact]
    public async Task OptimisticConcurrencyReloadsAndRetriesTheAtomicReconciliationOnce()
    {
        var interceptor = new OneShotConcurrencyFailureInterceptor();
        await using var db = CreateDatabase(interceptor);
        AddQueueSettings(db);
        var item = await AddRemediationJobAsync(db, "TASK-CONCURRENT-FAILURE", 2106, 2206, 2306);
        item.Status = ExecutionQueueStatuses.Running;
        item.Attempts = item.MaxAttempts;
        item.LockedByWorkerName = "worker-concurrent-failure";
        await db.SaveChangesAsync();
        var service = new ExecutionQueueService(db);
        await service.GetSettingsAsync();
        interceptor.Arm();

        await service.CompleteOwnedByInternalIdAsync(
            item.Id,
            "worker-concurrent-failure",
            new CompleteExecutionQueueItemRequest(
                Success: false,
                ErrorMessage: "Error terminal después de concurrencia",
                Retryable: false));

        var terminalItem = await db.ExecutionQueueItems.SingleAsync(x => x.Id == item.Id);
        var terminalTask = await db.AccessRemediationTasks.SingleAsync(x => x.Id == item.EntityId);
        Assert.Equal(1, interceptor.FailuresInjected);
        Assert.True(interceptor.ObservedAtomicReconciliation);
        Assert.Equal(ExecutionQueueStatuses.Failed, terminalItem.Status);
        Assert.Equal(AccessRemediationStatuses.Failed, terminalTask.Status);
        Assert.Equal("Error terminal después de concurrencia", terminalTask.ErrorMessage);
    }

    [Fact]
    public async Task TerminalModelChangeFailureDoesNotModifyAccessRemediationTasks()
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        var accessTask = new AccessRemediationTask
        {
            TaskNumber = "TASK-UNRELATED-MODEL-CHANGE",
            RemediationType = "AutomaticPermissionGrant",
            Status = AccessRemediationStatuses.PendingExecution,
            ErrorMessage = "Estado funcional sin cambios"
        };
        db.AccessRemediationTasks.Add(accessTask);
        await db.SaveChangesAsync();
        var service = new ExecutionQueueService(db);
        var modelItem = await AddModelJobAsync(
            service,
            "OrganizationUnit",
            2107,
            ExecutionOperationTypes.UpdateAttributes,
            Array.Empty<long>());
        var claimed = await service.ClaimNextAsync("worker-model-failure", TimeSpan.FromMinutes(10));

        await service.CompleteOwnedByInternalIdAsync(
            claimed!.Id,
            "worker-model-failure",
            new CompleteExecutionQueueItemRequest(
                Success: false,
                ErrorMessage: "Error terminal del cambio de modelo",
                Retryable: false));

        Assert.Equal(modelItem.Id, claimed.Id);
        Assert.Equal(ExecutionQueueStatuses.Failed, (await db.ExecutionQueueItems.SingleAsync(x => x.Id == claimed.Id)).Status);
        Assert.Equal(AccessRemediationStatuses.PendingExecution, accessTask.Status);
        Assert.Equal("Estado funcional sin cambios", accessTask.ErrorMessage);
    }

    [Fact]
    public async Task ClaimWaitsForSameAccountTechnicalConnectionWithoutIncreasingAttempts()
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        db.AccountTechnicalConnections.Add(new AccountTechnicalConnection { Id = 1001, AccountId = 101, TechnicalConnectionId = 201, ExternalAccountId = "external-101", ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified });
        await db.SaveChangesAsync();
        var first = await AddRemediationJobAsync(db, "TASK-1", 101, 201, 1001);
        var second = await AddRemediationJobAsync(db, "TASK-2", 101, 201, 1001);
        var service = new ExecutionQueueService(db);

        var firstClaim = await service.ClaimNextAsync("worker-1", TimeSpan.FromMinutes(10));
        var secondClaim = await service.ClaimNextAsync("worker-2", TimeSpan.FromMinutes(10));

        Assert.Equal(first.Id, firstClaim!.Id);
        Assert.Null(secondClaim);
        var waiting = await db.ExecutionQueueItems.SingleAsync(x => x.Id == second.Id);
        Assert.Equal(ExecutionQueueStatuses.Queued, waiting.Status);
        Assert.Equal(0, waiting.Attempts);
        Assert.Equal(first.Id, waiting.WaitingForExecutionQueueItemId);
        Assert.Contains("Cuenta-Conexión Técnica", waiting.WaitingForResource, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AccessRemediationChildWaitsUntilItsParentFinishesWithoutIncreasingAttempts()
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        db.AccountTechnicalConnections.Add(new AccountTechnicalConnection
        {
            Id = 1041,
            AccountId = 104,
            TechnicalConnectionId = 204,
            ExternalAccountId = "external-104",
            ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified
        });
        var parent = new ExecutionQueueItem
        {
            QueueName = "AccessImpact",
            JobType = ExecutionQueueTypes.LaborRoleModelApplication,
            Status = ExecutionQueueStatuses.Running,
            AvailableAt = DateTimeOffset.UtcNow.AddMinutes(-1),
            StartedAt = DateTimeOffset.UtcNow,
            LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10),
            LockedByWorkerName = "parent-worker"
        };
        db.ExecutionQueueItems.Add(parent);
        await db.SaveChangesAsync();
        var child = await AddRemediationJobAsync(db, "TASK-PARENT-1", 104, 204, 1041);
        child.ParentExecutionQueueItemId = parent.Id;
        await db.SaveChangesAsync();
        var service = new ExecutionQueueService(db);

        Assert.Null(await service.ClaimNextAsync("child-worker", TimeSpan.FromMinutes(10)));
        var waiting = await db.ExecutionQueueItems.SingleAsync(x => x.Id == child.Id);
        Assert.Equal(ExecutionQueueStatuses.Queued, waiting.Status);
        Assert.Equal(0, waiting.Attempts);
        Assert.Equal(parent.Id, waiting.WaitingForExecutionQueueItemId);
        Assert.Equal(ExecutionQueueWaitingReasonCodes.ParentExecutionPending, waiting.WaitingReasonCode);
        Assert.Contains("trabajo padre", waiting.ProgressMessage, StringComparison.OrdinalIgnoreCase);

        parent.Status = ExecutionQueueStatuses.Failed;
        parent.FinishedAt = DateTimeOffset.UtcNow;
        parent.LockedUntil = null;
        parent.LockedByWorkerName = string.Empty;
        await db.SaveChangesAsync();

        Assert.Null(await service.ClaimNextAsync("child-worker", TimeSpan.FromMinutes(10)));
        waiting = await db.ExecutionQueueItems.SingleAsync(x => x.Id == child.Id);
        Assert.Equal(0, waiting.Attempts);
        Assert.Contains("Reintente o resuelva el trabajo padre", waiting.ProgressMessage, StringComparison.Ordinal);

        parent.Status = ExecutionQueueStatuses.Completed;
        await db.SaveChangesAsync();

        var claimed = await service.ClaimNextAsync("child-worker", TimeSpan.FromMinutes(10));
        Assert.Equal(child.Id, claimed!.Id);
        Assert.Equal(1, claimed.Attempts);
        Assert.Null(claimed.WaitingForExecutionQueueItemId);
        Assert.Empty(claimed.WaitingReasonCode);
    }

    [Fact]
    public async Task AccessModelPersonReconciliationWaitsUntilItsParentCompletesWithoutIncreasingAttempts()
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        var parent = new ExecutionQueueItem
        {
            QueueName = ExecutionQueueNames.IamAccess,
            JobType = ExecutionQueueTypes.LaborRoleModelApplication,
            Status = ExecutionQueueStatuses.Running,
            AvailableAt = DateTimeOffset.UtcNow.AddMinutes(-1),
            StartedAt = DateTimeOffset.UtcNow,
            LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10),
            LockedByWorkerName = "parent-worker"
        };
        db.ExecutionQueueItems.Add(parent);
        await db.SaveChangesAsync();
        var child = new ExecutionQueueItem
        {
            QueueName = ExecutionQueueNames.IamAccess,
            JobType = ExecutionQueueTypes.AccessModelPersonReconciliation,
            OperationType = ExecutionOperationTypes.Reconcile,
            Status = ExecutionQueueStatuses.Queued,
            EntityType = nameof(Person),
            EntityId = 107,
            ParentExecutionQueueItemId = parent.Id,
            AvailableAt = DateTimeOffset.UtcNow.AddMinutes(-1),
            PayloadJson = JsonSerializer.Serialize(new { personId = 107 })
        };
        db.ExecutionQueueItems.Add(child);
        await db.SaveChangesAsync();
        var service = new ExecutionQueueService(db);

        Assert.Null(await service.ClaimNextAsync("child-worker", TimeSpan.FromMinutes(10)));
        var waiting = await db.ExecutionQueueItems.SingleAsync(x => x.Id == child.Id);
        Assert.Equal(ExecutionQueueStatuses.Queued, waiting.Status);
        Assert.Equal(0, waiting.Attempts);
        Assert.Equal(parent.Id, waiting.WaitingForExecutionQueueItemId);
        Assert.Equal("trabajo padre", waiting.WaitingForResource);
        Assert.Equal(ExecutionQueueWaitingReasonCodes.ParentExecutionPending, waiting.WaitingReasonCode);
        Assert.DoesNotContain($"#{parent.Id}", waiting.ProgressMessage, StringComparison.Ordinal);

        parent.Status = ExecutionQueueStatuses.Completed;
        parent.FinishedAt = DateTimeOffset.UtcNow;
        parent.LockedUntil = null;
        parent.LockedByWorkerName = string.Empty;
        await db.SaveChangesAsync();

        var claimed = await service.ClaimNextAsync("child-worker", TimeSpan.FromMinutes(10));
        Assert.Equal(child.Id, claimed!.Id);
        Assert.Equal(1, claimed.Attempts);
        Assert.Null(claimed.WaitingForExecutionQueueItemId);
        Assert.Empty(claimed.WaitingReasonCode);
    }

    [Fact]
    public async Task OppositeGrantAndRevokeForSamePermissionDoNotRunTogether()
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        db.AccountTechnicalConnections.Add(new AccountTechnicalConnection { Id = 1051, AccountId = 106, TechnicalConnectionId = 206, ExternalAccountId = "external-106", ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified });
        await db.SaveChangesAsync();
        var grant = await AddRemediationJobAsync(
            db, "TASK-GRANT", 106, 206, 1051, 9001, "AutomaticPermissionGrant");
        var revoke = await AddRemediationJobAsync(
            db, "TASK-REVOKE", 106, 206, 1051, 9001, "AutomaticPermissionRevoke");
        var service = new ExecutionQueueService(db);

        var firstClaim = await service.ClaimNextAsync("worker-grant", TimeSpan.FromMinutes(10));
        var secondClaim = await service.ClaimNextAsync("worker-revoke", TimeSpan.FromMinutes(10));

        Assert.Equal(grant.Id, firstClaim!.Id);
        Assert.Null(secondClaim);
        var waiting = await db.ExecutionQueueItems.SingleAsync(x => x.Id == revoke.Id);
        Assert.Equal(0, waiting.Attempts);
        Assert.Equal(grant.Id, waiting.WaitingForExecutionQueueItemId);
    }

    [Fact]
    public async Task ApplicationConnectorAccountRecipientSynchronizationWaitsForIndividualPermission()
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        db.TechnicalPlatforms.Add(new TechnicalPlatform { Id = 507, Code = "PLATFORM-507", Name = "Plataforma 507" });
        db.TechnicalConnections.Add(new TechnicalConnection { Id = 207, Code = "CONNECTION-207", Name = "Conexión 207", TechnicalPlatformId = 507 });
        db.Connectors.Add(new Connector { Id = 207, Code = "CONNECTOR-207", Name = "Conector 207", TechnicalConnectionId = 207 });
        db.AccountTechnicalConnections.Add(new AccountTechnicalConnection { Id = 1061, AccountId = 107, ConnectorId = 207, TechnicalConnectionId = 207, ExternalAccountId = "external-107", ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified });
        db.BusinessApplicationConnectors.Add(new BusinessApplicationConnector
        {
            BusinessApplicationId = 307,
            ConnectorId = 207,
        });
        await db.SaveChangesAsync();
        var permission = await AddRemediationJobAsync(db, "TASK-PERMISSION", 107, 207, 1061, 9002);
        var synchronization = await AddRemediationJobAsync(
            db,
            "TASK-SYNC",
            107,
            207,
            1061,
            businessApplicationId: 307,
            includeConnectorScope: false,
            queueName: ExecutionQueueNames.IamAccess);
        var service = new ExecutionQueueService(db);

        var firstClaim = await service.ClaimNextAsync("worker-permission", TimeSpan.FromMinutes(10));
        var secondClaim = await service.ClaimNextAsync("worker-sync", TimeSpan.FromMinutes(10));

        Assert.Equal(permission.Id, firstClaim!.Id);
        Assert.Null(secondClaim);
        var waiting = await db.ExecutionQueueItems.SingleAsync(x => x.Id == synchronization.Id);
        Assert.Equal(0, waiting.Attempts);
        Assert.Equal(permission.Id, waiting.WaitingForExecutionQueueItemId);
    }

    [Fact]
    public async Task ApplicationConnectorAccountRecipientSynchronizationWaitsForRunningRoleFromAnotherQueue()
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        db.TechnicalPlatforms.Add(new TechnicalPlatform { Id = 508, Code = "PLATFORM-508", Name = "Plataforma 508" });
        db.TechnicalConnections.Add(new TechnicalConnection { Id = 208, Code = "CONNECTION-208", Name = "Conexión 208", TechnicalPlatformId = 508 });
        db.Connectors.Add(new Connector { Id = 208, Code = "CONNECTOR-208", Name = "Conector 208", TechnicalConnectionId = 208 });
        db.AccountTechnicalConnections.Add(new AccountTechnicalConnection { Id = 1062, AccountId = 108, ConnectorId = 208, TechnicalConnectionId = 208, ExternalAccountId = "external-108", ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified });
        db.BusinessApplicationConnectors.Add(new BusinessApplicationConnector
        {
            BusinessApplicationId = 308,
            ConnectorId = 208,
        });
        db.TechnicalRoles.Add(new TechnicalRole
        {
            Id = 9003,
            Code = "ROLE-9003",
            Name = "Rol 9003",
            ConnectorId = 208,
            BusinessApplicationId = 308,
            TechnicalAccessResourceId = 9103,
            MaterializationMode = "PlatformEntitlement"
        });
        await db.SaveChangesAsync();
        var revoke = await AddRemediationJobAsync(
            db,
            "TASK-ROLE-REVOKE",
            108,
            208,
            1062,
            remediationType: "GovernedRoleRevoke",
            technicalRoleId: 9003);
        var synchronization = await AddRemediationJobAsync(
            db,
            "TASK-ROLE-SYNC",
            108,
            208,
            1062,
            businessApplicationId: 308,
            includeConnectorScope: false,
            queueName: ExecutionQueueNames.IamAccess);
        var service = new ExecutionQueueService(db);

        var firstClaim = await service.ClaimNextAsync("worker-role-revoke", TimeSpan.FromMinutes(10));
        var secondClaim = await service.ClaimNextAsync("worker-role-sync", TimeSpan.FromMinutes(10));

        Assert.Equal(revoke.Id, firstClaim!.Id);
        Assert.Null(secondClaim);
        var waiting = await db.ExecutionQueueItems.SingleAsync(x => x.Id == synchronization.Id);
        Assert.Equal(ExecutionQueueStatuses.Queued, waiting.Status);
        Assert.Equal(0, waiting.Attempts);
        Assert.Equal(revoke.Id, waiting.WaitingForExecutionQueueItemId);
        Assert.Contains("Cuenta-Conexión Técnica #1062", waiting.WaitingForResource, StringComparison.Ordinal);

        await service.CompleteOwnedByInternalIdAsync(
            revoke.Id,
            "worker-role-revoke",
            new CompleteExecutionQueueItemRequest(true));
        var synchronizationClaim = await service.ClaimNextAsync("worker-role-sync", TimeSpan.FromMinutes(10));

        Assert.Equal(synchronization.Id, synchronizationClaim!.Id);
        Assert.Equal(1, synchronizationClaim.Attempts);
        Assert.Null(synchronizationClaim.WaitingForExecutionQueueItemId);
        Assert.True(string.IsNullOrEmpty(synchronizationClaim.WaitingForResource));
    }

    [Fact]
    public async Task ClaimAllowsIndependentResolvedAccountsInParallel()
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        db.AccountTechnicalConnections.AddRange(
            new AccountTechnicalConnection { Id = 1101, AccountId = 111, TechnicalConnectionId = 211, ExternalAccountId = "external-111", ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified },
            new AccountTechnicalConnection { Id = 1102, AccountId = 112, TechnicalConnectionId = 211, ExternalAccountId = "external-112", ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified });
        await db.SaveChangesAsync();
        var first = await AddRemediationJobAsync(db, "TASK-11", 111, 211, 1101);
        var second = await AddRemediationJobAsync(db, "TASK-12", 112, 211, 1102);
        var service = new ExecutionQueueService(db);

        var firstClaim = await service.ClaimNextAsync("worker-1", TimeSpan.FromMinutes(10));
        var secondClaim = await service.ClaimNextAsync("worker-2", TimeSpan.FromMinutes(10));

        Assert.Equal(first.Id, firstClaim!.Id);
        Assert.Equal(second.Id, secondClaim!.Id);
        Assert.Equal(1, firstClaim.Attempts);
        Assert.Equal(1, secondClaim.Attempts);
    }

    [Fact]
    public async Task CertificationCampaignsSharingConnectorWaitWithoutConsumingAttempts()
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        await db.SaveChangesAsync();
        var service = new ExecutionQueueService(db);
        var first = await AddCertificationJobAsync(service, 501, 701);
        var second = await AddCertificationJobAsync(service, 502, 701);

        var firstClaim = await service.ClaimNextAsync("worker-certification-1", TimeSpan.FromMinutes(10));
        var secondClaim = await service.ClaimNextAsync("worker-certification-2", TimeSpan.FromMinutes(10));

        Assert.Equal(first.Id, firstClaim!.Id);
        Assert.Null(secondClaim);
        var waiting = await db.ExecutionQueueItems.SingleAsync(x => x.Id == second.Id);
        Assert.Equal(ExecutionQueueStatuses.Queued, waiting.Status);
        Assert.Equal(0, waiting.Attempts);
        Assert.Equal(first.Id, waiting.WaitingForExecutionQueueItemId);
        Assert.Contains("Conector 701", waiting.WaitingForResource, StringComparison.Ordinal);
        Assert.Equal(2, await db.ExecutionQueueItemResources.CountAsync(x => x.ExecutionQueueItemId == first.Id));

        await service.CompleteOwnedByInternalIdAsync(first.Id, "worker-certification-1", new CompleteExecutionQueueItemRequest(true));
        var releasedClaim = await service.ClaimNextAsync("worker-certification-2", TimeSpan.FromMinutes(10));
        Assert.Equal(second.Id, releasedClaim!.Id);
    }

    [Fact]
    public async Task CertificationCampaignsUsingDifferentConnectorsRunInParallel()
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        await db.SaveChangesAsync();
        var service = new ExecutionQueueService(db);
        var first = await AddCertificationJobAsync(service, 511, 711);
        var second = await AddCertificationJobAsync(service, 512, 712);

        var firstClaim = await service.ClaimNextAsync("worker-certification-a", TimeSpan.FromMinutes(10));
        var secondClaim = await service.ClaimNextAsync("worker-certification-b", TimeSpan.FromMinutes(10));

        Assert.Equal(first.Id, firstClaim!.Id);
        Assert.Equal(second.Id, secondClaim!.Id);
        Assert.Equal(1, firstClaim.Attempts);
        Assert.Equal(1, secondClaim.Attempts);
    }

    [Fact]
    public async Task RepeatedExecutionOfSameCertificationCampaignWaitsEvenWithDifferentConnectors()
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        await db.SaveChangesAsync();
        var service = new ExecutionQueueService(db);
        var first = await AddCertificationJobAsync(service, 521, 721);
        var second = await AddCertificationJobAsync(service, 521, 722);

        var firstClaim = await service.ClaimNextAsync("worker-certification-first", TimeSpan.FromMinutes(10));
        var secondClaim = await service.ClaimNextAsync("worker-certification-repeat", TimeSpan.FromMinutes(10));

        Assert.Equal(first.Id, firstClaim!.Id);
        Assert.Null(secondClaim);
        var waiting = await db.ExecutionQueueItems.SingleAsync(x => x.Id == second.Id);
        Assert.Equal(0, waiting.Attempts);
        Assert.Equal(first.Id, waiting.WaitingForExecutionQueueItemId);
        Assert.Contains("Campaña de Certificación #521", waiting.WaitingForResource, StringComparison.Ordinal);
    }

    [Fact]
    public void LegacyAccountLinkKeysIntersectWithoutConfusingTheAccountConnectorPair()
    {
        Assert.Equal("account-technical-connection:00000000000000000017", ExecutionQueueService.NormalizeLinkKey("AccountTechnicalConnection:17"));
        Assert.Equal("account:17", ExecutionQueueService.NormalizeLinkKey("Account:00017"));
        Assert.Equal("account-technical-connection:12:17", ExecutionQueueService.NormalizeLinkKey("account-technical-connection:12:17"));
    }

    [Fact]
    public async Task ClaimSerializesDifferentAccountsResolvedToSameExternalIdentity()
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        db.AccountTechnicalConnections.AddRange(
            new AccountTechnicalConnection { Id = 1201, AccountId = 121, TechnicalConnectionId = 221, ExternalAccountId = "shared-external-id", ExternalAccountIdType = "ObjectGuid", ExternalScope = "scope-a", ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified },
            new AccountTechnicalConnection { Id = 1202, AccountId = 122, TechnicalConnectionId = 221, ExternalAccountId = "shared-external-id", ExternalAccountIdType = "ObjectGuid", ExternalScope = "scope-a", ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified });
        await db.SaveChangesAsync();
        var first = await AddRemediationJobAsync(db, "TASK-21", 121, 221, 1201);
        var second = await AddRemediationJobAsync(db, "TASK-22", 122, 221, 1202);
        var service = new ExecutionQueueService(db);

        var firstClaim = await service.ClaimNextAsync("worker-1", TimeSpan.FromMinutes(10));
        var secondClaim = await service.ClaimNextAsync("worker-2", TimeSpan.FromMinutes(10));

        Assert.Equal(first.Id, firstClaim!.Id);
        Assert.Null(secondClaim);
        var waiting = await db.ExecutionQueueItems.SingleAsync(x => x.Id == second.Id);
        Assert.Equal(first.Id, waiting.WaitingForExecutionQueueItemId);
        Assert.Contains("identidad externa resuelta", waiting.WaitingForResource, StringComparison.Ordinal);
        Assert.DoesNotContain("shared-external-id", waiting.ResourceKeysJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExpiredLeaseReleasesResourcesForAnotherWorker()
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        db.AccountTechnicalConnections.Add(new AccountTechnicalConnection { Id = 1301, AccountId = 131, TechnicalConnectionId = 231, ExternalAccountId = "external-131", ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified });
        await db.SaveChangesAsync();
        var first = await AddRemediationJobAsync(db, "TASK-31", 131, 231, 1301);
        var second = await AddRemediationJobAsync(db, "TASK-32", 131, 231, 1301);
        var service = new ExecutionQueueService(db);

        await service.ClaimNextAsync("worker-crashed", TimeSpan.FromMinutes(10));
        var running = await db.ExecutionQueueItems.SingleAsync(x => x.Id == first.Id);
        running.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(-10);
        running.LastHeartbeatAt = DateTimeOffset.UtcNow.AddMinutes(-10);
        running.ResultJson = "{\"externalMutationStarted\":false}";
        await db.SaveChangesAsync();

        var recoveredClaim = await service.ClaimNextAsync("worker-recovery", TimeSpan.FromMinutes(10));

        Assert.Equal(second.Id, recoveredClaim!.Id);
        var recovered = await db.ExecutionQueueItems.SingleAsync(x => x.Id == first.Id);
        Assert.Equal(ExecutionQueueStatuses.Retry, recovered.Status);
        Assert.Null(recovered.LockedUntil);
    }

    [Fact]
    public async Task RecoveryConcurrencyAbortsClaimAndRetriesFromAuthoritativeState()
    {
        var interceptor = new OneShotConcurrencyFailureInterceptor();
        await using var db = CreateDatabase(interceptor);
        AddQueueSettings(db);
        db.SystemParameters.Add(Parameter("ExecutionQueue.InitialConfigurationCompleted", "true"));
        var expired = new ExecutionQueueItem
        {
            QueueName = ExecutionQueueNames.IamAccess,
            JobType = "recovery-concurrency-test",
            Status = ExecutionQueueStatuses.Running,
            Attempts = 1,
            MaxAttempts = 3,
            AvailableAt = DateTimeOffset.UtcNow.AddMinutes(-20),
            LockedUntil = DateTimeOffset.UtcNow.AddMinutes(-10),
            LastHeartbeatAt = DateTimeOffset.UtcNow.AddMinutes(-10),
            LastProgressAt = DateTimeOffset.UtcNow.AddMinutes(-10),
            LockedByWorkerName = "worker-expired",
            CorrelationId = Guid.NewGuid().ToString("N")
        };
        db.ExecutionQueueItems.Add(expired);
        await db.SaveChangesAsync();
        interceptor.Arm();
        var service = new ExecutionQueueService(db);

        var conflictedClaim = await service.ClaimNextAsync("worker-recovery", TimeSpan.FromMinutes(10));

        Assert.Null(conflictedClaim);
        Assert.Equal(1, interceptor.FailuresInjected);
        Assert.Empty(db.ChangeTracker.Entries());
        Assert.Equal(
            ExecutionQueueStatuses.Running,
            (await db.ExecutionQueueItems.IgnoreQueryFilters().SingleAsync(x => x.Id == expired.Id)).Status);

        var retriedClaim = await service.ClaimNextAsync("worker-recovery", TimeSpan.FromMinutes(10));

        Assert.Null(retriedClaim);
        var recovered = await db.ExecutionQueueItems.IgnoreQueryFilters().SingleAsync(x => x.Id == expired.Id);
        Assert.Equal(ExecutionQueueStatuses.Retry, recovered.Status);
        Assert.Null(recovered.LockedUntil);
        Assert.Equal(string.Empty, recovered.LockedByWorkerName);
    }

    [Fact]
    public async Task ExpiredLeaseWithRecentHeartbeatKeepsResourcesReservedUntilRecoveryConfirmsLoss()
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        db.AccountTechnicalConnections.Add(new AccountTechnicalConnection { Id = 1401, AccountId = 141, TechnicalConnectionId = 241, ExternalAccountId = "external-141", ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified });
        await db.SaveChangesAsync();
        var first = await AddRemediationJobAsync(db, "TASK-41", 141, 241, 1401);
        var second = await AddRemediationJobAsync(db, "TASK-42", 141, 241, 1401);
        var service = new ExecutionQueueService(db);

        await service.ClaimNextAsync("worker-slow-heartbeat", TimeSpan.FromMinutes(10));
        var running = await db.ExecutionQueueItems.SingleAsync(x => x.Id == first.Id);
        running.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(-1);
        running.LastHeartbeatAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();

        var blockedClaim = await service.ClaimNextAsync("worker-second", TimeSpan.FromMinutes(10));

        Assert.Null(blockedClaim);
        Assert.Equal(ExecutionQueueStatuses.Running, running.Status);
        var waiting = await db.ExecutionQueueItems.SingleAsync(x => x.Id == second.Id);
        Assert.Equal(0, waiting.Attempts);
        Assert.Equal(first.Id, waiting.WaitingForExecutionQueueItemId);
    }

    [Fact]
    public async Task ClaimStoresMultipleResourceKeysInCanonicalOrder()
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        db.AccountTechnicalConnections.Add(new AccountTechnicalConnection { Id = 1401, AccountId = 141, TechnicalConnectionId = 241, ExternalAccountId = "external-141", ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified });
        db.TechnicalPermissions.Add(new TechnicalPermission
        {
            Id = 341,
            Code = "PERM-341",
            Name = "Permiso 341",
            ConnectorId = 241,
            TechnicalAccessResourceId = 441
        });
        await db.SaveChangesAsync();
        var item = await AddRemediationJobAsync(db, "TASK-41", 141, 241, 1401, 341);
        var service = new ExecutionQueueService(db);

        await service.ClaimNextAsync("worker-keys", TimeSpan.FromMinutes(10));

        var claimed = await db.ExecutionQueueItems.SingleAsync(x => x.Id == item.Id);
        var accountIndex = claimed.ResourceKeysJson.IndexOf("account-technical-connection", StringComparison.Ordinal);
        var identityIndex = claimed.ResourceKeysJson.IndexOf("external-identity", StringComparison.Ordinal);
        var resourceIndex = claimed.ResourceKeysJson.IndexOf("technical-resource", StringComparison.Ordinal);
        Assert.True(accountIndex >= 0);
        Assert.True(identityIndex > accountIndex);
        Assert.True(resourceIndex > identityIndex);
    }

    [Fact]
    public async Task RoleRemediationUsesItsTechnicalResourceAsConcurrencyBarrier()
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        db.AccountTechnicalConnections.Add(new AccountTechnicalConnection { Id = 1402, AccountId = 142, TechnicalConnectionId = 242, ExternalAccountId = "external-142", ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified });
        db.TechnicalRoles.Add(new TechnicalRole
        {
            Id = 342,
            Code = "ROLE-342",
            Name = "Rol 342",
            ConnectorId = 242,
            BusinessApplicationId = 20,
            TechnicalAccessResourceId = 442,
            MaterializationMode = "PlatformEntitlement"
        });
        await db.SaveChangesAsync();
        var item = await AddRemediationJobAsync(
            db,
            "TASK-42",
            142,
            242,
            1402,
            technicalRoleId: 342);
        var service = new ExecutionQueueService(db);

        await service.ClaimNextAsync("worker-role-keys", TimeSpan.FromMinutes(10));

        var claimed = await db.ExecutionQueueItems.SingleAsync(x => x.Id == item.Id);
        var accountIndex = claimed.ResourceKeysJson.IndexOf("account-technical-connection", StringComparison.Ordinal);
        var identityIndex = claimed.ResourceKeysJson.IndexOf("external-identity", StringComparison.Ordinal);
        var resourceIndex = claimed.ResourceKeysJson.IndexOf("technical-resource", StringComparison.Ordinal);
        Assert.True(accountIndex >= 0);
        Assert.True(identityIndex > accountIndex);
        Assert.True(resourceIndex > identityIndex);
        Assert.Contains("technical-resource:00000000000000000242:00000000000000000442", claimed.ResourceKeysJson);
    }

    [Fact]
    public async Task DifferentAccountsUsingSameRoleResourceDoNotRunTogether()
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        db.AccountTechnicalConnections.AddRange(
            new AccountTechnicalConnection { Id = 1403, AccountId = 143, TechnicalConnectionId = 243, ExternalAccountId = "external-143", ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified },
            new AccountTechnicalConnection { Id = 1404, AccountId = 144, TechnicalConnectionId = 243, ExternalAccountId = "external-144", ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified });
        db.TechnicalRoles.Add(new TechnicalRole
        {
            Id = 343,
            Code = "ROLE-343",
            Name = "Rol 343",
            ConnectorId = 243,
            BusinessApplicationId = 20,
            TechnicalAccessResourceId = 443,
            MaterializationMode = "PlatformEntitlement"
        });
        await db.SaveChangesAsync();
        var first = await AddRemediationJobAsync(
            db,
            "TASK-43",
            143,
            243,
            1403,
            technicalRoleId: 343);
        var second = await AddRemediationJobAsync(
            db,
            "TASK-44",
            144,
            243,
            1404,
            technicalRoleId: 343);
        var service = new ExecutionQueueService(db);

        var firstClaim = await service.ClaimNextAsync("worker-role-first", TimeSpan.FromMinutes(10));
        var secondClaim = await service.ClaimNextAsync("worker-role-second", TimeSpan.FromMinutes(10));

        Assert.Equal(first.Id, firstClaim!.Id);
        Assert.Null(secondClaim);
        var waiting = await db.ExecutionQueueItems.SingleAsync(x => x.Id == second.Id);
        Assert.Equal(0, waiting.Attempts);
        Assert.Equal(first.Id, waiting.WaitingForExecutionQueueItemId);
        Assert.Contains("Recurso Técnico #443", waiting.WaitingForResource, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UnresolvedAccountsShareOnlyTheirConnectorResolutionBarrier()
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        db.AccountTechnicalConnections.AddRange(
            new AccountTechnicalConnection { Id = 1501, AccountId = 151, TechnicalConnectionId = 251, ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.PendingResolution },
            new AccountTechnicalConnection { Id = 1502, AccountId = 152, TechnicalConnectionId = 251, ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.PendingResolution },
            new AccountTechnicalConnection { Id = 1503, AccountId = 153, TechnicalConnectionId = 252, ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.PendingResolution });
        await db.SaveChangesAsync();
        var first = await AddRemediationJobAsync(db, "TASK-51", 151, 251, 1501);
        var blocked = await AddRemediationJobAsync(db, "TASK-52", 152, 251, 1502);
        var independent = await AddRemediationJobAsync(db, "TASK-53", 153, 252, 1503);
        var service = new ExecutionQueueService(db);

        var firstClaim = await service.ClaimNextAsync("worker-1", TimeSpan.FromMinutes(10));
        var independentClaim = await service.ClaimNextAsync("worker-2", TimeSpan.FromMinutes(10));

        Assert.Equal(first.Id, firstClaim!.Id);
        Assert.Equal(independent.Id, independentClaim!.Id);
        var waiting = await db.ExecutionQueueItems.SingleAsync(x => x.Id == blocked.Id);
        Assert.Equal(0, waiting.Attempts);
        Assert.Equal(first.Id, waiting.WaitingForExecutionQueueItemId);
        Assert.Contains("resolución de identidad", waiting.WaitingForResource, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CancellationReleasesResourcesForTheNextWork()
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        db.AccountTechnicalConnections.Add(new AccountTechnicalConnection { Id = 1601, AccountId = 161, TechnicalConnectionId = 261, ExternalAccountId = "external-161", ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified });
        await db.SaveChangesAsync();
        var first = await AddRemediationJobAsync(db, "TASK-61", 161, 261, 1601);
        var second = await AddRemediationJobAsync(db, "TASK-62", 161, 261, 1601);
        var service = new ExecutionQueueService(db);

        await service.ClaimNextAsync("worker-1", TimeSpan.FromMinutes(10));
        var running = await db.ExecutionQueueItems.SingleAsync(x => x.Id == first.Id);
        running.CancelRequested = true;
        running.CancelReason = "Cancelación de prueba";
        await db.SaveChangesAsync();
        await service.CompleteOwnedByInternalIdAsync(
            first.Id,
            "worker-1",
            new CompleteExecutionQueueItemRequest(true, "{\"externalMutationStarted\":false}"));
        var nextClaim = await service.ClaimNextAsync("worker-2", TimeSpan.FromMinutes(10));

        Assert.Equal(second.Id, nextClaim!.Id);
        Assert.Equal(ExecutionQueueStatuses.Cancelled, running.Status);
        Assert.Null(running.LockedUntil);
    }

    [Fact]
    public async Task RetryTransitionReleasesResourcesWithoutConsumingTheWaitingAttempt()
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        db.AccountTechnicalConnections.Add(new AccountTechnicalConnection { Id = 1701, AccountId = 171, TechnicalConnectionId = 271, ExternalAccountId = "external-171", ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified });
        await db.SaveChangesAsync();
        var first = await AddRemediationJobAsync(db, "TASK-71", 171, 271, 1701);
        var second = await AddRemediationJobAsync(db, "TASK-72", 171, 271, 1701);
        var service = new ExecutionQueueService(db);

        await service.ClaimNextAsync("worker-1", TimeSpan.FromMinutes(10));
        await service.CompleteOwnedByInternalIdAsync(
            first.Id,
            "worker-1",
            new CompleteExecutionQueueItemRequest(
                Success: false,
                ErrorMessage: "Falla transitoria de prueba",
                Retryable: true));
        var nextClaim = await service.ClaimNextAsync("worker-2", TimeSpan.FromMinutes(10));

        Assert.Equal(second.Id, nextClaim!.Id);
        var retry = await db.ExecutionQueueItems.SingleAsync(x => x.Id == first.Id);
        Assert.Equal(ExecutionQueueStatuses.Retry, retry.Status);
        Assert.Equal(1, retry.Attempts);
        Assert.Equal(1, nextClaim.Attempts);
    }

    [Fact]
    public async Task AutomaticRetryPreservesTheLastConfirmedCheckpoint()
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        await db.SaveChangesAsync();
        var service = new ExecutionQueueService(db);
        var queued = await AddModelJobAsync(
            service,
            "LaborRole",
            901,
            ExecutionOperationTypes.ChangeTechnicalComposition,
            new long[] { 11, 12, 13 });

        var firstAttempt = await service.ClaimNextAsync("worker-checkpoint-1", TimeSpan.FromMinutes(10));
        Assert.Equal(queued.Id, firstAttempt!.Id);
        var persistedAttempt = await db.ExecutionQueueItems.SingleAsync(x => x.Id == firstAttempt.Id);
        persistedAttempt.ResultJson = JsonSerializer.Serialize(new
        {
            formalRelationshipPopulationCheckpoint = new
            {
                version = 1,
                entityType = "PositionLaborRole",
                entityId = 901,
                personIds = new long[] { 11, 12, 13 }
            },
            policyAccessReconciliationCheckpoint = new PolicyAccessReconciliationCheckpoint("AgileRole", 901,
                new Dictionary<long, PolicyAccessReconciliationScope>
                {
                    [11] = new([], [21], [31], ReconcileRemovedTargets: true)
                })
        });
        await db.SaveChangesAsync();
        await service.UpdateOwnedProgressByInternalIdAsync(
            firstAttempt.Id,
            "worker-checkpoint-1",
            TimeSpan.FromMinutes(10),
            new UpdateExecutionQueueProgressRequest(60, 2, 3, "Checkpoint confirmado 2/3", "person-prefix-v1:3:test"));
        await service.CompleteOwnedByInternalIdAsync(
            firstAttempt.Id,
            "worker-checkpoint-1",
            new CompleteExecutionQueueItemRequest(
                Success: false,
                ErrorMessage: "Falla transitoria de prueba",
                Retryable: true));
        var retry = await db.ExecutionQueueItems.SingleAsync(x => x.Id == firstAttempt.Id);
        retry.AvailableAt = DateTimeOffset.UtcNow.AddSeconds(-1);
        await db.SaveChangesAsync();

        var resumed = await service.ClaimNextAsync("worker-checkpoint-2", TimeSpan.FromMinutes(10));

        Assert.Equal(firstAttempt.Id, resumed!.Id);
        Assert.Equal(2, resumed.Attempts);
        Assert.Equal(2, resumed.ProgressCurrent);
        Assert.Equal(3, resumed.ProgressTotal);
        Assert.True(resumed.ProgressPercent >= 60);
        Assert.Contains("checkpoint 2/3", resumed.ProgressMessage, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("person-prefix-v1:3:test", resumed.ResultJson, StringComparison.Ordinal);
        var accessCheckpoint = PolicyAccessReconciliationCheckpoint.Read(resumed.ResultJson);
        Assert.NotNull(accessCheckpoint);
        Assert.Equal(new long[] { 21 }, accessCheckpoint.PersonScopes[11].TechnicalRoleIds);
        Assert.Equal(new long[] { 31 }, accessCheckpoint.PersonScopes[11].TechnicalPermissionIds);
        using var resumedResult = JsonDocument.Parse(resumed.ResultJson);
        Assert.Equal(
            3,
            resumedResult.RootElement
                .GetProperty("formalRelationshipPopulationCheckpoint")
                .GetProperty("personIds")
                .GetArrayLength());
    }

    [Fact]
    public async Task HealthyHeartbeatAllowsAJobToRunLongerThanTheConfiguredInactivityWindow()
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        await db.SaveChangesAsync();
        var service = new ExecutionQueueService(db);
        var queued = await AddModelJobAsync(
            service,
            "LaborRole",
            902,
            ExecutionOperationTypes.ChangeTechnicalComposition,
            new long[] { 21, 22 });

        var claimed = await service.ClaimNextAsync("worker-long-running", TimeSpan.FromMinutes(10));
        Assert.Equal(queued.Id, claimed!.Id);
        await service.RegisterWorkerHeartbeatAsync("worker-long-running", 4, 1, "Running", 1);
        var running = await db.ExecutionQueueItems.SingleAsync(x => x.Id == claimed.Id);
        running.StartedAt = DateTimeOffset.UtcNow.AddDays(-2);
        running.LastHeartbeatAt = DateTimeOffset.UtcNow;
        running.LastProgressAt = DateTimeOffset.UtcNow;
        running.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10);
        await db.SaveChangesAsync();

        var unrelatedClaim = await service.ClaimNextAsync("worker-other", TimeSpan.FromMinutes(10));

        Assert.Null(unrelatedClaim);
        Assert.Equal(ExecutionQueueStatuses.Running, running.Status);
        Assert.Equal("worker-long-running", running.LockedByWorkerName);
    }

    [Fact]
    public async Task ModelChangesForSameEntityRunInRegistrationOrder()
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        await db.SaveChangesAsync();
        var service = new ExecutionQueueService(db);
        var first = await AddModelJobAsync(service, "OrganizationUnit", 101, ExecutionOperationTypes.UpdateAttributes, new[] { 1001L });
        var second = await AddModelJobAsync(service, "OrganizationUnit", 101, ExecutionOperationTypes.UpdateAttributes, new[] { 1001L });

        var firstClaim = await service.ClaimNextAsync("model-worker-1", TimeSpan.FromMinutes(10));
        var blockedClaim = await service.ClaimNextAsync("model-worker-2", TimeSpan.FromMinutes(10));

        Assert.Equal(1, first.EntitySequence);
        Assert.Equal(2, second.EntitySequence);
        Assert.Equal(first.Id, second.PredecessorExecutionQueueItemId);
        Assert.Equal(first.Id, firstClaim!.Id);
        Assert.Null(blockedClaim);
        var waiting = await db.ExecutionQueueItems.SingleAsync(x => x.Id == second.Id);
        Assert.Equal(0, waiting.Attempts);
        Assert.Equal(ExecutionQueueWaitingReasonCodes.PredecessorPending, waiting.WaitingReasonCode);

        await service.CompleteOwnedByInternalIdAsync(first.Id, "model-worker-1", new CompleteExecutionQueueItemRequest(true));
        var secondClaim = await service.ClaimNextAsync("model-worker-2", TimeSpan.FromMinutes(10));
        Assert.Equal(second.Id, secondClaim!.Id);
    }

    [Fact]
    public async Task ModelChangesForIndependentEntitiesKeepParallelThroughput()
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        await db.SaveChangesAsync();
        var service = new ExecutionQueueService(db);
        var first = await AddModelJobAsync(service, "OrganizationUnit", 201, ExecutionOperationTypes.UpdateAttributes, new[] { 2001L });
        var second = await AddModelJobAsync(service, "OrganizationUnit", 202, ExecutionOperationTypes.UpdateAttributes, new[] { 2002L });

        var firstClaim = await service.ClaimNextAsync("parallel-worker-1", TimeSpan.FromMinutes(10));
        var secondClaim = await service.ClaimNextAsync("parallel-worker-2", TimeSpan.FromMinutes(10));

        Assert.Equal(first.Id, firstClaim!.Id);
        Assert.Equal(second.Id, secondClaim!.Id);
    }

    [Fact]
    public async Task PopulationModelParentsDoNotReserveEveryAffectedPerson()
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        await db.SaveChangesAsync();
        var service = new ExecutionQueueService(db);
        var first = await AddModelJobAsync(service, "Position", 301, ExecutionOperationTypes.UpdateAttributes, new[] { 3001L });
        var second = await AddModelJobAsync(service, "LaborRole", 302, ExecutionOperationTypes.UpdateAttributes, new[] { 3001L });

        Assert.Equal(first.Id, (await service.ClaimNextAsync("population-worker-1", TimeSpan.FromMinutes(10)))!.Id);
        Assert.Equal(second.Id, (await service.ClaimNextAsync("population-worker-2", TimeSpan.FromMinutes(10)))!.Id);
        var resources = await db.ExecutionQueueItemResources
            .Where(x => x.ExecutionQueueItemId == first.Id || x.ExecutionQueueItemId == second.Id)
            .ToArrayAsync();
        Assert.DoesNotContain(resources, x => x.ResourceKey.StartsWith("person-access:", StringComparison.Ordinal));
        Assert.Equal(2, resources.Count(x => x.ResourceKey.StartsWith("model-entity:", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task FormalRelationshipPopulationParentsDoNotReserveEveryAffectedPerson()
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        await db.SaveChangesAsync();
        // Sólo se prueba la reserva operativa; no se solicita aplicar una baja del modelo.
        var service = new ExecutionQueueService(db, PartialUpdateSqlFixture.CurrentUser(), PartialUpdateSqlFixture.Audit(db));
        var first = await AddPopulationJobAsync(
            service,
            ExecutionQueueTypes.FormalOrganizationLifecycle,
            nameof(PositionLaborRole),
            311,
            ExecutionOperationTypes.Delete,
            [3001], dryRun: true);
        var second = await AddPopulationJobAsync(
            service,
            ExecutionQueueTypes.FormalOrganizationLifecycle,
            nameof(OrganizationUnitPositionLaborRole),
            312,
            ExecutionOperationTypes.Delete,
            [3001], dryRun: true);

        Assert.Equal(first.Id, (await service.ClaimNextAsync("formal-population-worker-1", TimeSpan.FromMinutes(10)))!.Id);
        Assert.Equal(second.Id, (await service.ClaimNextAsync("formal-population-worker-2", TimeSpan.FromMinutes(10)))!.Id);
        var resources = await db.ExecutionQueueItemResources
            .Where(x => x.ExecutionQueueItemId == first.Id || x.ExecutionQueueItemId == second.Id)
            .ToArrayAsync();
        Assert.DoesNotContain(resources, x => x.ResourceKey.StartsWith("person-access:", StringComparison.Ordinal));
        Assert.Equal(2, resources.Count(x => x.ResourceKey.StartsWith("model-entity:", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task LegacyFormalPopulationParentIgnoresPersistedPersonResources()
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        await db.SaveChangesAsync();
        var service = new ExecutionQueueService(db, PartialUpdateSqlFixture.CurrentUser(), PartialUpdateSqlFixture.Audit(db));
        var personResource = "person-access:00000000000000003001";
        var blocker = await service.EnqueueAsync(new EnqueueExecutionRequest(
            JobType: ExecutionQueueTypes.AccessModelPersonReconciliation,
            QueueName: ExecutionQueueNames.IamAccess,
            PayloadJson: JsonSerializer.Serialize(new { personId = 3001 }),
            Priority: "Normal",
            PriorityWeight: 100,
            AvailableAt: DateTimeOffset.UtcNow.AddSeconds(-2),
            RequestSource: "Prueba de compatibilidad",
            EntityType: nameof(Person),
            InternalEntityId: 3001,
            Resources: [new EnqueueExecutionResourceRequest(personResource, "el acceso efectivo de Persona 3001")]));
        Assert.Equal(blocker.Id, (await service.ClaimNextAsync("legacy-blocker-worker", TimeSpan.FromMinutes(10)))!.Id);

        var parent = await AddPopulationJobAsync(
            service,
            ExecutionQueueTypes.FormalOrganizationLifecycle,
            nameof(PositionLaborRole),
            313,
            ExecutionOperationTypes.Delete,
            [3001], dryRun: true);
        db.ExecutionQueueItemResources.Add(new ExecutionQueueItemResource
        {
            ExecutionQueueItemId = parent.Id,
            ResourceKey = personResource,
            ResourceSequence = 2,
            AccessMode = ExecutionResourceAccessModes.Exclusive,
            IsPrimary = false,
            SafeDescription = "el acceso efectivo de Persona 3001"
        });
        await db.SaveChangesAsync();

        Assert.Equal(parent.Id, (await service.ClaimNextAsync("legacy-formal-worker", TimeSpan.FromMinutes(10)))!.Id);
    }

    [Fact]
    public async Task EmptyResolvedPopulationClearsInitialProgressWithoutQueueingChildren()
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        await db.SaveChangesAsync();
        var service = new ExecutionQueueService(db);
        var parent = await AddModelJobAsync(service, "PopulationProbe", 303,
            ExecutionOperationTypes.Reconcile, [3001, 3002]);
        var stored = await db.ExecutionQueueItems.SingleAsync(x => x.Id == parent.Id);
        stored.ResultJson = new PolicyAccessReconciliationCheckpoint("PopulationProbe", 303,
            new Dictionary<long, PolicyAccessReconciliationScope>()).Write("{}");
        await db.SaveChangesAsync();
        var claimed = await service.ClaimNextAsync("population-worker", TimeSpan.FromMinutes(10));
        Assert.NotNull(claimed);
        var runtime = new PassiveQueueRuntime();
        var handler = new AccessImpactQueueJobHandler(null!, null!, null!, null!, null!, null!, null!,
            executionQueue: service);
        var context = new ExecutionQueueJobContext(claimed,
            QueuePayload.Parse(claimed.PayloadJson), runtime);

        var result = JsonSerializer.SerializeToElement(await handler.HandleAsync(context, default));

        Assert.Equal(2, result.GetProperty("affectedPersons").GetInt32());
        Assert.Equal(0, result.GetProperty("reconciledPersons").GetInt32());
        Assert.Equal((0L, 0L), runtime.LastProgressCount);
        Assert.False(await db.ExecutionQueueItems.AnyAsync(x => x.ParentExecutionQueueItemId == parent.Id));
        await service.UpdateOwnedProgressByInternalIdAsync(parent.Id, "population-worker", TimeSpan.FromMinutes(10),
            new UpdateExecutionQueueProgressRequest(90, 0, 0));
        var completed = await service.CompleteOwnedByInternalIdAsync(parent.Id, "population-worker",
            new CompleteExecutionQueueItemRequest(true, result.GetRawText()));
        Assert.NotNull(completed);
        Assert.Equal(ExecutionQueueStatuses.Completed, completed.Status);
        Assert.Equal(100, completed.ProgressPercent);
        Assert.Equal(0, completed.ProgressCurrent);
        Assert.Equal(0, completed.ProgressTotal);
    }

    [Fact]
    public async Task PopulationParentQueuesOneChildPerPersonAndBlockedPersonDoesNotStopOthers()
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        db.Persons.AddRange(
            new Person
            {
                Id = 3001,
                PublicId = Guid.NewGuid(),
                EmployeeNumber = "SATAXIS-TEST-3001",
                FirstName = "Julieta",
                LastName = "Martínez"
            },
            new Person
            {
                Id = 3002,
                PublicId = Guid.NewGuid(),
                EmployeeNumber = "SATAXIS-TEST-3002",
                FirstName = "Laura",
                LastName = "Álvarez"
            });
        await db.SaveChangesAsync();
        var service = new ExecutionQueueService(db);
        var blocker = await service.EnqueueAsync(new EnqueueExecutionRequest(
            JobType: "PersonAccessProbe",
            QueueName: ExecutionQueueNames.IamAccess,
            PayloadJson: "{}",
            Resources:
            [
                new EnqueueExecutionResourceRequest(
                    "person-access:00000000000000003001",
                    "el acceso efectivo de la Persona")
            ]));
        Assert.Equal(blocker.Id, (await service.ClaimNextAsync("blocking-worker", TimeSpan.FromMinutes(10)))!.Id);

        var parent = await AddModelJobAsync(
            service,
            "PopulationProbe",
            303,
            ExecutionOperationTypes.Reconcile,
            new[] { 3001L, 3002L });
        var claimedParent = await service.ClaimNextAsync("population-worker", TimeSpan.FromMinutes(10));
        Assert.Equal(parent.Id, claimedParent!.Id);
        var handler = new AccessImpactQueueJobHandler(
            null!,
            null!,
            null!,
            null!,
            null!,
            null!,
            null!,
            executionQueue: service);
        var context = new ExecutionQueueJobContext(
            claimedParent,
            QueuePayload.Parse(claimedParent.PayloadJson),
            new PassiveQueueRuntime());

        var result = JsonSerializer.SerializeToElement(await handler.HandleAsync(context, default));
        Assert.Equal(0, result.GetProperty("applied").GetInt32());
        Assert.Equal(2, result.GetProperty("queued").GetInt32());
        Assert.Equal(2, result.GetProperty("affectedPersons").GetInt32());
        Assert.Equal(2, result.GetProperty("reconciledPersons").GetInt32());
        Assert.False(result.TryGetProperty("personResults", out _));
        await handler.HandleAsync(context, default);

        var children = await db.ExecutionQueueItems
            .Where(x => x.ParentExecutionQueueItemId == parent.Id)
            .OrderBy(x => x.EntityId)
            .ToArrayAsync();
        Assert.Equal(2, children.Length);
        Assert.All(children, child =>
        {
            Assert.Equal(ExecutionQueueTypes.AccessModelPersonReconciliation, child.JobType);
            Assert.Equal(nameof(Person), child.EntityType);
            Assert.Equal(parent.CorrelationId, child.CorrelationId);
        });
        var childIds = children.Select(x => x.Id).ToArray();
        var childResources = await db.ExecutionQueueItemResources
            .Where(x => childIds.Contains(x.ExecutionQueueItemId))
            .OrderBy(x => x.ExecutionQueueItemId)
            .ToArrayAsync();
        Assert.Equal(2, childResources.Length);
        Assert.All(childResources, resource => Assert.StartsWith("person-access:", resource.ResourceKey, StringComparison.Ordinal));

        Assert.Null(await service.ClaimNextAsync("person-worker", TimeSpan.FromMinutes(10)));
        var childrenWaitingForParent = await db.ExecutionQueueItems
            .Where(x => childIds.Contains(x.Id))
            .ToArrayAsync();
        Assert.All(childrenWaitingForParent, child =>
        {
            Assert.Equal(0, child.Attempts);
            Assert.Equal(parent.Id, child.WaitingForExecutionQueueItemId);
            Assert.Equal(ExecutionQueueWaitingReasonCodes.ParentExecutionPending, child.WaitingReasonCode);
        });
        await service.CompleteOwnedByInternalIdAsync(
            parent.Id,
            "population-worker",
            new CompleteExecutionQueueItemRequest(true, result.GetRawText()));

        var independent = await service.ClaimNextAsync("person-worker", TimeSpan.FromMinutes(10));
        Assert.NotNull(independent);
        Assert.Equal(3002, independent.EntityId);
        var waiting = await db.ExecutionQueueItems.SingleAsync(x => x.Id == children[0].Id);
        Assert.Equal(blocker.Id, waiting.WaitingForExecutionQueueItemId);
        Assert.Equal(ExecutionQueueWaitingReasonCodes.ResourceBusy, waiting.WaitingReasonCode);
        Assert.Equal(0, waiting.Attempts);
    }

    [Fact]
    public async Task MultipleModelResourcesUseCanonicalOrderWithoutPartialAcquisition()
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        await db.SaveChangesAsync();
        var service = new ExecutionQueueService(db);
        var first = await AddModelJobAsync(
            service,
            "TechnicalRole",
            401,
            ExecutionOperationTypes.UpdateAttributes,
            Array.Empty<long>(),
            new EnqueueExecutionResourceRequest("technical-resource:b", "el recurso técnico B"),
            new EnqueueExecutionResourceRequest("technical-resource:a", "el recurso técnico A"));
        var second = await AddModelJobAsync(
            service,
            "TechnicalPermission",
            402,
            ExecutionOperationTypes.UpdateAttributes,
            Array.Empty<long>(),
            new EnqueueExecutionResourceRequest("technical-resource:a", "el recurso técnico A"),
            new EnqueueExecutionResourceRequest("technical-resource:b", "el recurso técnico B"));

        var firstKeys = await db.ExecutionQueueItemResources.AsNoTracking()
            .Where(x => x.ExecutionQueueItemId == first.Id)
            .OrderBy(x => x.ResourceKey)
            .Select(x => x.ResourceKey)
            .ToArrayAsync();
        Assert.Equal(firstKeys.OrderBy(x => x, StringComparer.Ordinal), firstKeys);
        Assert.Equal(first.Id, (await service.ClaimNextAsync("multi-worker-1", TimeSpan.FromMinutes(10)))!.Id);
        Assert.Null(await service.ClaimNextAsync("multi-worker-2", TimeSpan.FromMinutes(10)));
        var waiting = await db.ExecutionQueueItems.SingleAsync(x => x.Id == second.Id);
        Assert.Equal(first.Id, waiting.WaitingForExecutionQueueItemId);
        Assert.Equal(0, waiting.Attempts);
    }

    [Fact]
    public async Task FailedModelPredecessorBlocksSuccessorUntilItsRetryCompletes()
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        await db.SaveChangesAsync();
        var service = new ExecutionQueueService(db);
        var first = await AddModelJobAsync(service, "OrganizationUnit", 501, ExecutionOperationTypes.UpdateAttributes, new[] { 5001L });
        var second = await AddModelJobAsync(service, "OrganizationUnit", 501, ExecutionOperationTypes.UpdateAttributes, new[] { 5001L });

        await service.ClaimNextAsync("retry-model-worker", TimeSpan.FromMinutes(10));
        await service.CompleteOwnedByInternalIdAsync(first.Id, "retry-model-worker", new CompleteExecutionQueueItemRequest(false, ErrorMessage: "Falla definitiva de prueba"));
        Assert.Null(await service.ClaimNextAsync("successor-worker", TimeSpan.FromMinutes(10)));
        var waiting = await db.ExecutionQueueItems.SingleAsync(x => x.Id == second.Id);
        Assert.Equal(ExecutionQueueWaitingReasonCodes.PredecessorPending, waiting.WaitingReasonCode);
        Assert.Equal(0, waiting.Attempts);

        var predecessor = await db.ExecutionQueueItems.SingleAsync(x => x.Id == first.Id);
        predecessor.Status = ExecutionQueueStatuses.Retry;
        predecessor.AvailableAt = DateTimeOffset.UtcNow.AddSeconds(-1);
        predecessor.FinishedAt = null;
        await db.SaveChangesAsync();
        Assert.Equal(first.Id, (await service.ClaimNextAsync("retry-model-worker", TimeSpan.FromMinutes(10)))!.Id);
        await service.CompleteOwnedByInternalIdAsync(first.Id, "retry-model-worker", new CompleteExecutionQueueItemRequest(true));
        Assert.Equal(second.Id, (await service.ClaimNextAsync("successor-worker", TimeSpan.FromMinutes(10)))!.Id);
    }

    [Fact]
    public async Task OppositePendingModelOperationsKeepTheirRegistrationOrder()
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        await db.SaveChangesAsync();
        var service = new ExecutionQueueService(db);
        var assignment = await AddModelJobAsync(service, "OrganizationUnitRole", 601, ExecutionOperationTypes.AssignRelation, new[] { 6001L });
        var removal = await AddModelJobAsync(service, "OrganizationUnitRole", 601, ExecutionOperationTypes.RemoveRelation, new[] { 6001L });

        var first = await db.ExecutionQueueItems.SingleAsync(x => x.Id == assignment.Id);
        Assert.Equal(ExecutionQueueStatuses.Queued, first.Status);
        Assert.Equal(assignment.Id, removal.PredecessorExecutionQueueItemId);
        Assert.Equal(assignment.Id, (await service.ClaimNextAsync("ordered-state-worker", TimeSpan.FromMinutes(10)))!.Id);
        Assert.Null(await service.ClaimNextAsync("ordered-state-worker-2", TimeSpan.FromMinutes(10)));
        var waiting = await db.ExecutionQueueItems.SingleAsync(x => x.Id == removal.Id);
        Assert.Equal(ExecutionQueueWaitingReasonCodes.PredecessorPending, waiting.WaitingReasonCode);
        Assert.Equal(0, waiting.Attempts);
    }

    [Fact]
    public async Task IdenticalActiveModelOperationReusesExistingWorkWithoutNewSequence()
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        await db.SaveChangesAsync();
        var service = new ExecutionQueueService(db);
        var payload = JsonSerializer.Serialize(new
        {
            operationType = ExecutionOperationTypes.UpdateAttributes,
            beforeJson = new { revision = 1 },
            afterJson = new { revision = 2 },
            execute = true,
            dryRun = false
        });
        var request = new EnqueueExecutionRequest(
            ExecutionQueueTypes.AccessModelReconciliation,
            ExecutionQueueNames.IamAccess,
            payload,
            EntityType: "OrganizationUnit",
            InternalEntityId: 701,
            OperationType: ExecutionOperationTypes.UpdateAttributes);

        var first = await service.EnqueueAsync(request);
        var duplicate = await service.EnqueueAsync(request);

        Assert.Equal(first.Id, duplicate.Id);
        Assert.Equal(1, duplicate.EntitySequence);
        Assert.Equal(1, await db.ExecutionQueueItems.CountAsync());
        Assert.Equal(1, await db.ExecutionQueueItemResources.CountAsync(x => x.ExecutionQueueItemId == first.Id));
    }

    [Fact]
    public async Task ResourceOrderDoesNotAffectDeduplicationButResourceSetDoes()
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        await db.SaveChangesAsync();
        var service = new ExecutionQueueService(db);
        var request = new EnqueueExecutionRequest(
            ExecutionQueueTypes.AccessModelReconciliation,
            ExecutionQueueNames.IamAccess,
            "{\"beforeJson\":{},\"afterJson\":{\"revision\":2}}",
            EntityType: "OrganizationUnit",
            InternalEntityId: 711,
            OperationType: ExecutionOperationTypes.UpdateAttributes,
            Resources: new[]
            {
                new EnqueueExecutionResourceRequest("organization-tree:company:1", "el árbol organizativo de la Empresa #1"),
                new EnqueueExecutionResourceRequest("model-entity:organizationunit:2", "la Unidad Organizacional #2")
            });

        var first = await service.EnqueueAsync(request);
        var reordered = await service.EnqueueAsync(request with
        {
            Resources = request.Resources!.Reverse().ToArray()
        });
        var differentSet = await service.EnqueueAsync(request with
        {
            Resources = new[]
            {
                new EnqueueExecutionResourceRequest("organization-tree:company:1", "el árbol organizativo de la Empresa #1"),
                new EnqueueExecutionResourceRequest("model-entity:organizationunit:3", "la Unidad Organizacional #3")
            }
        });

        Assert.Equal(first.Id, reordered.Id);
        Assert.NotEqual(first.Id, differentSet.Id);
        Assert.Equal(2, differentSet.EntitySequence);
        Assert.Equal(first.Id, differentSet.PredecessorExecutionQueueItemId);
    }

    [Fact]
    public void ApprovalHashChangesWithOrderOperationBaseOrResources()
    {
        var method = typeof(SATAxis.Infrastructure.Operations.AccessChangeTaskApplicationService).GetMethod(
            "ComputeApprovalHash",
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("No se encontró el cálculo del contrato de aprobación.");
        var task = new ExecutionQueueItem
        {
            EntityType = "OrganizationUnit",
            EntityId = 704,
            EntitySequence = 1,
            OperationType = ExecutionOperationTypes.UpdateAttributes,
            OperationVersion = 1,
            BaseSnapshotHash = "state-a",
            PayloadJson = "{\"after\":1}",
            ResourceKeysJson = "[{\"key\":\"model-entity:organizationunit:704\"}]"
        };
        string Hash()
        {
            return Assert.IsType<string>(method.Invoke(null, new object[] { task }));
        }

        var original = Hash();
        task.EntitySequence = 2;
        var differentOrder = Hash();
        task.EntitySequence = 1;
        task.OperationType = ExecutionOperationTypes.Move;
        var differentOperation = Hash();
        task.OperationType = ExecutionOperationTypes.UpdateAttributes;
        task.BaseSnapshotHash = "state-b";
        var differentBase = Hash();
        task.BaseSnapshotHash = "state-a";
        task.ResourceKeysJson = "[{\"key\":\"organization-tree:company:1\"}]";
        var differentResources = Hash();

        Assert.NotEqual(original, differentOrder);
        Assert.NotEqual(original, differentOperation);
        Assert.NotEqual(original, differentBase);
        Assert.NotEqual(original, differentResources);
    }

    [Fact]
    public async Task NewGovernedEntityWithTypedOperationAutomaticallyGetsSequenceAndResource()
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        await db.SaveChangesAsync();
        var service = new ExecutionQueueService(db);
        var created = await service.EnqueueAsync(new EnqueueExecutionRequest(
            JobType: "FutureModelApplication",
            QueueName: ExecutionQueueNames.IamAccess,
            PayloadJson: "{\"beforeJson\":{},\"afterJson\":{\"name\":\"Nueva\"}}",
            EntityType: "FutureGovernedEntity",
            InternalEntityId: 705,
            OperationType: ExecutionOperationTypes.Create));

        Assert.Equal(1, created.EntitySequence);
        Assert.Equal(ExecutionOperationTypes.Create, created.OperationType);
        var resource = await db.ExecutionQueueItemResources.SingleAsync(x => x.ExecutionQueueItemId == created.Id);
        Assert.True(resource.IsPrimary);
        Assert.Equal("model-entity:futuregovernedentity:00000000000000000705", resource.ResourceKey);
        Assert.Equal(ExecutionResourceAccessModes.Exclusive, resource.AccessMode);
    }

    [Fact]
    public async Task ManualRequestForLaterChangeCannotAdvancePastScheduledPredecessor()
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        await db.SaveChangesAsync();
        var service = new ExecutionQueueService(db);
        var first = await service.EnqueueAsync(new EnqueueExecutionRequest(
            ExecutionQueueTypes.AccessModelReconciliation,
            ExecutionQueueNames.IamAccess,
            "{\"beforeJson\":{\"revision\":1},\"afterJson\":{\"revision\":2}}",
            AvailableAt: DateTimeOffset.UtcNow.AddHours(1),
            EntityType: "OrganizationUnit",
            InternalEntityId: 706,
            OperationType: ExecutionOperationTypes.UpdateAttributes));
        var laterRequestedNow = await service.EnqueueAsync(new EnqueueExecutionRequest(
            ExecutionQueueTypes.AccessModelReconciliation,
            ExecutionQueueNames.IamAccess,
            "{\"beforeJson\":{\"revision\":2},\"afterJson\":{\"revision\":3}}",
            AvailableAt: DateTimeOffset.UtcNow.AddSeconds(-1),
            EntityType: "OrganizationUnit",
            InternalEntityId: 706,
            OperationType: ExecutionOperationTypes.UpdateAttributes));

        Assert.Null(await service.ClaimNextAsync("manual-order-worker", TimeSpan.FromMinutes(10)));
        var waiting = await db.ExecutionQueueItems.SingleAsync(x => x.Id == laterRequestedNow.Id);
        Assert.Equal(first.Id, waiting.WaitingForExecutionQueueItemId);
        Assert.Equal(0, waiting.Attempts);

        var predecessor = await db.ExecutionQueueItems.SingleAsync(x => x.Id == first.Id);
        predecessor.AvailableAt = DateTimeOffset.UtcNow.AddSeconds(-1);
        await db.SaveChangesAsync();
        Assert.Equal(first.Id, (await service.ClaimNextAsync("manual-order-worker", TimeSpan.FromMinutes(10)))!.Id);
    }

    [Fact]
    public async Task MoreThanOneCandidateBatchCannotStarveIndependentWork()
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        var now = DateTimeOffset.UtcNow;
        for (var sequence = 1; sequence <= 201; sequence++)
        {
            db.ExecutionQueueItems.Add(new ExecutionQueueItem
            {
                Id = sequence,
                QueueName = ExecutionQueueNames.IamAccess,
                JobType = ExecutionQueueTypes.AccessModelReconciliation,
                OperationType = ExecutionOperationTypes.UpdateAttributes,
                Status = sequence == 1 ? ExecutionQueueStatuses.Scheduled : ExecutionQueueStatuses.Queued,
                Priority = "Normal",
                PriorityWeight = 50,
                PayloadJson = "{}",
                ResourceKeysJson = "[]",
                RequestSource = "Prueba de throughput",
                EntityType = "OrganizationUnit",
                EntityId = 707,
                EntitySequence = sequence,
                PredecessorExecutionQueueItemId = sequence > 1 ? sequence - 1 : null,
                CorrelationId = Guid.NewGuid().ToString("N"),
                AvailableAt = sequence == 1 ? now.AddHours(1) : now.AddMinutes(-1),
                MaxAttempts = 3
            });
            db.ExecutionQueueItemResources.Add(new ExecutionQueueItemResource
            {
                Id = sequence,
                ExecutionQueueItemId = sequence,
                ResourceKey = "model-entity:organizationunit:00000000000000000707",
                ResourceSequence = sequence,
                AccessMode = ExecutionResourceAccessModes.Exclusive,
                IsPrimary = true,
                SafeDescription = "la Unidad Organizacional #707"
            });
        }
        db.ExecutionQueueItems.Add(new ExecutionQueueItem
        {
            Id = 1000,
            QueueName = ExecutionQueueNames.IamAccess,
            JobType = ExecutionQueueTypes.PositionModelApplication,
            OperationType = ExecutionOperationTypes.UpdateAttributes,
            Status = ExecutionQueueStatuses.Queued,
            Priority = "Normal",
            PriorityWeight = 50,
            PayloadJson = "{}",
            ResourceKeysJson = "[]",
            RequestSource = "Prueba de throughput",
            EntityType = "Position",
            EntityId = 708,
            EntitySequence = 1,
            CorrelationId = Guid.NewGuid().ToString("N"),
            AvailableAt = now.AddMinutes(-1),
            MaxAttempts = 3
        });
        db.ExecutionQueueItemResources.Add(new ExecutionQueueItemResource
        {
            Id = 1000,
            ExecutionQueueItemId = 1000,
            ResourceKey = "model-entity:position:00000000000000000708",
            ResourceSequence = 1,
            AccessMode = ExecutionResourceAccessModes.Exclusive,
            IsPrimary = true,
            SafeDescription = "la Posición Laboral #708"
        });
        await db.SaveChangesAsync();
        var service = new ExecutionQueueService(db);

        var claimed = await service.ClaimNextAsync("throughput-worker", TimeSpan.FromMinutes(10));

        Assert.Equal(1000, claimed!.Id);
        Assert.Equal(1, claimed.Attempts);
        Assert.All(
            await db.ExecutionQueueItems.Where(x => x.Id >= 2 && x.Id <= 201).ToListAsync(),
            blocked => Assert.Equal(0, blocked.Attempts));
    }

    [Fact]
    public async Task ClaimAndCompletionPreserveTheAlreadyAppliedModelCheckpoint()
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        await db.SaveChangesAsync();
        var service = new ExecutionQueueService(db);
        var job = await AddModelJobAsync(service, "Position", 713, ExecutionOperationTypes.UpdateAttributes, Array.Empty<long>());
        AddModelSnapshot(db, job.Id, 713, "state-a", "state-b");
        await db.SaveChangesAsync();
        var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == job.Id);
        var appliedAt = DateTimeOffset.UtcNow.AddMinutes(-1);
        snapshot.AppliedAt = appliedAt;
        await db.SaveChangesAsync();
        Assert.Equal(job.Id, (await service.ClaimNextAsync("checkpoint-worker", TimeSpan.FromMinutes(10)))!.Id);
        db.ChangeTracker.Clear();
        Assert.Equal(appliedAt, (await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == job.Id)).AppliedAt);
        await service.CompleteOwnedByInternalIdAsync(job.Id, "checkpoint-worker", new CompleteExecutionQueueItemRequest(true));
        db.ChangeTracker.Clear();
        Assert.Equal(appliedAt, (await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == job.Id)).AppliedAt);
    }

    [Fact]
    public async Task CompletedPredecessorRebasesCompatibleApprovedSnapshotBeforeClaim()
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        await db.SaveChangesAsync();
        var service = new ExecutionQueueService(db);
        var first = await AddModelJobAsync(service, "OrganizationUnit", 702, ExecutionOperationTypes.UpdateAttributes, Array.Empty<long>());
        var second = await AddModelJobAsync(service, "OrganizationUnit", 702, ExecutionOperationTypes.UpdateAttributes, Array.Empty<long>());
        AddModelSnapshot(db, first.Id, 702, "state-a", "state-b");
        AddModelSnapshot(db, second.Id, 702, "state-b", "state-c");
        await db.SaveChangesAsync();

        Assert.Equal(first.Id, (await service.ClaimNextAsync("snapshot-worker-1", TimeSpan.FromMinutes(10)))!.Id);
        await service.CompleteOwnedByInternalIdAsync(first.Id, "snapshot-worker-1", new CompleteExecutionQueueItemRequest(true));
        var claimed = await service.ClaimNextAsync("snapshot-worker-2", TimeSpan.FromMinutes(10));

        Assert.Equal(second.Id, claimed!.Id);
        var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == second.Id);
        Assert.Equal(first.Id, snapshot.RebasedFromExecutionQueueItemId);
        Assert.Equal(2, snapshot.Revision);
        Assert.Equal(AccessChangeSnapshotStatuses.Running, snapshot.Status);
    }

    [Fact]
    public async Task CompletedPredecessorResolvedBeforeSuccessorRegistrationAcceptsCurrentApprovedBase()
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        await db.SaveChangesAsync();
        var service = new ExecutionQueueService(db);
        var first = await AddModelJobAsync(service, "OrganizationUnit", 711, ExecutionOperationTypes.UpdateAttributes, Array.Empty<long>());
        AddModelSnapshot(db, first.Id, 711, "state-a", "state-b");
        await db.SaveChangesAsync();

        Assert.Equal(first.Id, (await service.ClaimNextAsync("completed-predecessor-worker-1", TimeSpan.FromMinutes(10)))!.Id);
        await service.CompleteOwnedByInternalIdAsync(
            first.Id,
            "completed-predecessor-worker-1",
            new CompleteExecutionQueueItemRequest(true));

        var predecessor = await db.ExecutionQueueItems.SingleAsync(x => x.Id == first.Id);
        Assert.NotNull(predecessor.FinishedAt);
        var second = await AddModelJobAsync(service, "OrganizationUnit", 711, ExecutionOperationTypes.UpdateAttributes, Array.Empty<long>());
        AddModelSnapshot(
            db,
            second.Id,
            711,
            "state-b-with-immediate-metadata",
            "state-c",
            predecessor.FinishedAt!.Value.AddTicks(1));
        await db.SaveChangesAsync();

        var claimed = await service.ClaimNextAsync("completed-predecessor-worker-2", TimeSpan.FromMinutes(10));

        Assert.Equal(second.Id, claimed!.Id);
        var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == second.Id);
        Assert.Null(snapshot.RebasedFromExecutionQueueItemId);
        Assert.Equal(1, snapshot.Revision);
        Assert.Equal(AccessChangeSnapshotStatuses.Running, snapshot.Status);
        Assert.True(string.IsNullOrEmpty(claimed.WaitingReasonCode));
    }

    [Fact]
    public async Task IncompatibleApprovedSnapshotWaitsForGovernedResolutionWithoutAttempt()
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        await db.SaveChangesAsync();
        var service = new ExecutionQueueService(db);
        var first = await AddModelJobAsync(service, "OrganizationUnit", 703, ExecutionOperationTypes.UpdateAttributes, Array.Empty<long>());
        var second = await AddModelJobAsync(service, "OrganizationUnit", 703, ExecutionOperationTypes.UpdateAttributes, Array.Empty<long>());
        AddModelSnapshot(db, first.Id, 703, "state-a", "state-b");
        AddModelSnapshot(db, second.Id, 703, "different-base", "state-c");
        await db.SaveChangesAsync();

        Assert.Equal(first.Id, (await service.ClaimNextAsync("conflict-worker-1", TimeSpan.FromMinutes(10)))!.Id);
        await service.CompleteOwnedByInternalIdAsync(first.Id, "conflict-worker-1", new CompleteExecutionQueueItemRequest(true));
        Assert.Null(await service.ClaimNextAsync("conflict-worker-2", TimeSpan.FromMinutes(10)));

        var waiting = await db.ExecutionQueueItems.SingleAsync(x => x.Id == second.Id);
        var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == second.Id);
        Assert.Equal(0, waiting.Attempts);
        Assert.Equal(ExecutionQueueWaitingReasonCodes.StateConflict, waiting.WaitingReasonCode);
        Assert.Equal(first.Id, waiting.WaitingForExecutionQueueItemId);
        Assert.Equal(AccessChangeSnapshotStatuses.BlockedByStateConflict, snapshot.Status);
    }

    [Fact]
    public async Task CompletedPredecessorWithDifferentJobTypeKeepsOrderWithoutComparingDifferentSnapshotContracts()
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        await db.SaveChangesAsync();
        var service = new ExecutionQueueService(db);
        var first = await AddModelJobAsync(service, "LaborRole", 704, ExecutionOperationTypes.Create, Array.Empty<long>());
        var second = await AddTypedModelJobAsync(
            service,
            ExecutionQueueTypes.FormalOrganizationLifecycle,
            "LaborRole",
            704,
            ExecutionOperationTypes.Delete,
            Array.Empty<long>());
        AddModelSnapshot(db, first.Id, 704, "empty-model-contract", "effective-model-contract");
        AddModelSnapshot(db, second.Id, 704, "lifecycle-contract", "deleted-lifecycle-contract");
        await db.SaveChangesAsync();

        Assert.Equal(first.Id, (await service.ClaimNextAsync("heterogeneous-worker-1", TimeSpan.FromMinutes(10)))!.Id);
        await service.CompleteOwnedByInternalIdAsync(first.Id, "heterogeneous-worker-1", new CompleteExecutionQueueItemRequest(true));
        var claimed = await service.ClaimNextAsync("heterogeneous-worker-2", TimeSpan.FromMinutes(10));

        Assert.Equal(second.Id, claimed!.Id);
        var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == second.Id);
        Assert.Null(snapshot.RebasedFromExecutionQueueItemId);
        Assert.Equal(1, snapshot.Revision);
        Assert.Equal(AccessChangeSnapshotStatuses.Running, snapshot.Status);
    }

    [Fact]
    public async Task CancelledPredecessorRevalidatesSuccessorAgainstOriginalBase()
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        await db.SaveChangesAsync();
        var service = new ExecutionQueueService(db);
        var first = await AddModelJobAsync(service, "OrganizationUnit", 709, ExecutionOperationTypes.UpdateAttributes, Array.Empty<long>());
        var second = await AddModelJobAsync(service, "OrganizationUnit", 709, ExecutionOperationTypes.UpdateAttributes, Array.Empty<long>());
        AddModelSnapshot(db, first.Id, 709, "state-a", "state-b");
        AddModelSnapshot(db, second.Id, 709, "state-a", "state-c");
        var predecessor = await db.ExecutionQueueItems.SingleAsync(x => x.Id == first.Id);
        predecessor.Status = ExecutionQueueStatuses.Cancelled;
        predecessor.FinishedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();

        var claimed = await service.ClaimNextAsync("cancelled-predecessor-worker", TimeSpan.FromMinutes(10));

        Assert.Equal(second.Id, claimed!.Id);
        var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == second.Id);
        Assert.Equal(first.Id, snapshot.RebasedFromExecutionQueueItemId);
        Assert.Equal(2, snapshot.Revision);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DesiredStateMatchStillExecutesSuccessorScope(bool cancelledPredecessor)
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        await db.SaveChangesAsync();
        var service = new ExecutionQueueService(db);
        var first = await AddModelJobAsync(service, "OrganizationUnit", 710, ExecutionOperationTypes.UpdateAttributes, Array.Empty<long>());
        var second = await AddModelJobAsync(service, "OrganizationUnit", 710, ExecutionOperationTypes.UpdateAttributes, Array.Empty<long>());
        AddModelSnapshot(db, first.Id, 710, "state-a", "state-b");
        AddModelSnapshot(db, second.Id, 710, "different-base", cancelledPredecessor ? "state-a" : "state-b");
        await db.SaveChangesAsync();

        if (cancelledPredecessor)
            await service.CancelByInternalIdAsync(first.Id, "Cancelar propuesta anterior");
        else
        {
            Assert.Equal(first.Id, (await service.ClaimNextAsync("idempotent-worker-1", TimeSpan.FromMinutes(10)))!.Id);
            await service.CompleteOwnedByInternalIdAsync(first.Id, "idempotent-worker-1", new CompleteExecutionQueueItemRequest(true));
        }
        Assert.Equal(second.Id, (await service.ClaimNextAsync("idempotent-worker-2", TimeSpan.FromMinutes(10)))!.Id);

        var completed = await db.ExecutionQueueItems.SingleAsync(x => x.Id == second.Id);
        var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == second.Id);
        Assert.Equal(ExecutionQueueStatuses.Running, completed.Status);
        Assert.Equal(1, completed.Attempts);
        Assert.NotEqual(AccessChangeSnapshotStatuses.Applied, snapshot.Status);
        Assert.DoesNotContain("idempotent", completed.ResultJson, StringComparison.Ordinal);
    }

    [Fact]
    public void ResourceWaitingContractIsPresentInBackendFrontendAndInitialSchema()
    {
        var root = FindRepositoryRoot();
        var queueItemContract = File.ReadAllText(Path.Combine(
            root, "backend", "src", "SATAxis.Application", "Abstractions", "ExecutionQueueItemDto.cs"));
        var frontendTypes = File.ReadAllText(Path.Combine(
            root, "frontend", "src", "features", "worker-operations", "domain", "workerOperation.types.ts"));
        var frontendMonitor = File.ReadAllText(Path.Combine(
            root, "frontend", "src", "features", "worker-operations", "components", "queue", "workerQueueColumns.tsx"));
        var migration = File.ReadAllText(Path.Combine(
            root, "backend", "src", "SATAxis.Infrastructure", "Migrations", "20260731003703_SchemaChange001.cs"));
        var designer = File.ReadAllText(Path.Combine(
            root, "backend", "src", "SATAxis.Infrastructure", "Migrations", "20260731003703_SchemaChange001.Designer.cs"));
        var snapshot = File.ReadAllText(Path.Combine(
            root, "backend", "src", "SATAxis.Infrastructure", "Migrations", "SataxisDbContextModelSnapshot.cs"));

        Assert.Contains("[property: JsonIgnore] long? WaitingForExecutionQueueItemId", queueItemContract, StringComparison.Ordinal);
        Assert.Contains("OperationType", queueItemContract, StringComparison.Ordinal);
        Assert.Contains("EntitySequence", queueItemContract, StringComparison.Ordinal);
        Assert.DoesNotContain("waitingForExecutionQueueItemId", frontendTypes, StringComparison.Ordinal);
        Assert.Contains("WaitingForExecutionQueueItemPublicId", queueItemContract, StringComparison.Ordinal);
        Assert.Contains("waitingForExecutionQueueItemPublicId", frontendTypes, StringComparison.Ordinal);
        Assert.Contains("waitingForResource", frontendTypes, StringComparison.Ordinal);
        Assert.Contains("operationType", frontendTypes, StringComparison.Ordinal);
        Assert.Contains("entitySequence", frontendTypes, StringComparison.Ordinal);
        Assert.Contains("En espera de", frontendMonitor, StringComparison.Ordinal);
        Assert.Contains("translateWaitingReason(row.waitingReasonCode)", frontendMonitor, StringComparison.Ordinal);
        Assert.Contains("ResourceKeysJson", migration, StringComparison.Ordinal);
        Assert.Contains("ExecutionQueueItemResource", migration, StringComparison.Ordinal);
        Assert.Contains("BaseSnapshotHash", migration, StringComparison.Ordinal);
        Assert.Contains("IX_ExecutionQueueItem_EntityType_EntityId_EntitySequence", migration, StringComparison.Ordinal);
        Assert.Contains("ActivePermissionOperationKey", migration, StringComparison.Ordinal);
        Assert.Contains("ActiveRoleOperationKey", migration, StringComparison.Ordinal);
        Assert.Contains("ExecutionQueueItemResource", designer, StringComparison.Ordinal);
        Assert.Contains("BaseSnapshotHash", designer, StringComparison.Ordinal);
        Assert.Contains("ActivePermissionOperationKey", designer, StringComparison.Ordinal);
        Assert.Contains("ActiveRoleOperationKey", designer, StringComparison.Ordinal);
        Assert.Contains("ExecutionQueueItemResource", snapshot, StringComparison.Ordinal);
        Assert.Contains("BaseSnapshotHash", snapshot, StringComparison.Ordinal);
        Assert.Contains("ActivePermissionOperationKey", snapshot, StringComparison.Ordinal);
        Assert.Contains("ActiveRoleOperationKey", snapshot, StringComparison.Ordinal);
        Assert.DoesNotContain("SchemaChange002", migration, StringComparison.Ordinal);
    }

    [Fact]
    public void ActivePermissionOperationModelEnforcesOneIdenticalActiveTask()
    {
        using var db = CreateDatabase();
        var entityType = db.Model.FindEntityType(typeof(AccessRemediationTask));
        Assert.NotNull(entityType);

        var activeOperationProperty = entityType.FindProperty("ActivePermissionOperationKey");
        Assert.NotNull(activeOperationProperty);
        Assert.Contains("CASE WHEN", activeOperationProperty.GetComputedColumnSql(), StringComparison.OrdinalIgnoreCase);

        var uniqueIndex = entityType.GetIndexes()
            .Single(index => index.Properties.Any(property => property.Name == activeOperationProperty.Name));
        Assert.True(uniqueIndex.IsUnique);
        Assert.Equal("UX_AccessRemediationTask_ActivePermissionOperation", uniqueIndex.GetDatabaseName());
        var activeOperationFilter = uniqueIndex.GetFilter();
        Assert.NotNull(activeOperationFilter);
        Assert.DoesNotContain("[ActivePermissionOperationKey]", activeOperationFilter, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(activeOperationFilter, activeOperationProperty.GetComputedColumnSql(), StringComparison.OrdinalIgnoreCase);

        var repositoryRoot = FindRepositoryRoot();
        var initialSchema = File.ReadAllText(Path.Combine(
            repositoryRoot,
            "backend",
            "src",
            "SATAxis.Infrastructure",
            "Migrations",
            "20260731003703_SchemaChange001.cs"));
        Assert.Contains($"filter: \"{activeOperationFilter}\"", initialSchema, StringComparison.Ordinal);
        Assert.DoesNotContain("filter: \"[ActivePermissionOperationKey] IS NOT NULL\"", initialSchema, StringComparison.Ordinal);
    }

    [Fact]
    public void ActiveRoleOperationModelEnforcesOneIdenticalActiveTask()
    {
        using var db = CreateDatabase();
        var entityType = db.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(AccessRemediationTask));
        Assert.NotNull(entityType);

        var activeOperationProperty = entityType.FindProperty("ActiveRoleOperationKey");
        Assert.NotNull(activeOperationProperty);
        Assert.Contains("CASE WHEN", activeOperationProperty.GetComputedColumnSql(), StringComparison.OrdinalIgnoreCase);
        var singleTargetConstraint = entityType.GetCheckConstraints()
            .Single(constraint => constraint.Name == "CK_AccessRemediationTask_SingleTechnicalTarget");
        Assert.Equal("[TechnicalRoleId] IS NULL OR [TechnicalPermissionId] IS NULL", singleTargetConstraint.Sql);

        var uniqueIndex = entityType.GetIndexes()
            .Single(index => index.Properties.Any(property => property.Name == activeOperationProperty.Name));
        Assert.True(uniqueIndex.IsUnique);
        Assert.Equal("UX_AccessRemediationTask_ActiveRoleOperation", uniqueIndex.GetDatabaseName());
        var activeOperationFilter = uniqueIndex.GetFilter();
        Assert.NotNull(activeOperationFilter);
        Assert.DoesNotContain("[ActiveRoleOperationKey]", activeOperationFilter, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(activeOperationFilter, activeOperationProperty.GetComputedColumnSql(), StringComparison.OrdinalIgnoreCase);

        var repositoryRoot = FindRepositoryRoot();
        var initialSchema = File.ReadAllText(Path.Combine(
            repositoryRoot,
            "backend",
            "src",
            "SATAxis.Infrastructure",
            "Migrations",
            "20260731003703_SchemaChange001.cs"));
        Assert.Contains($"filter: \"{activeOperationFilter}\"", initialSchema, StringComparison.Ordinal);
        Assert.DoesNotContain("filter: \"[ActiveRoleOperationKey] IS NOT NULL\"", initialSchema, StringComparison.Ordinal);
    }

    [Fact]
    public void EnqueueCallSitesDoNotUseUncataloguedQueueNameLiterals()
    {
        var root = FindRepositoryRoot();
        var backend = Path.Combine(root, "backend", "src");
        var pattern = new System.Text.RegularExpressions.Regex(
            "QueueName\\s*:\\s*\"(?<queue>[^\"]+)\"",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        var violations = new List<string>();

        foreach (var path in Directory.EnumerateFiles(backend, "*.cs", SearchOption.AllDirectories))
        {
            var source = File.ReadAllText(path);
            foreach (System.Text.RegularExpressions.Match match in pattern.Matches(source))
            {
                violations.Add($"{Path.GetRelativePath(root, path)}: {match.Groups["queue"].Value}");
            }
        }

        Assert.True(violations.Count == 0,
            "Los nombres de cola deben usar ExecutionQueueNames. Literales encontrados: " + string.Join("; ", violations));
    }


    [Fact]
    public async Task LegacyIdentityCompletionFailsWithoutInventingMutationEvidence()
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        var item = await AddRemediationJobAsync(db, "WAIT-IDENTITY", 7101, 7201, 7301,
            remediationType: "GovernedAccountResolveOrLink");
        var service = new ExecutionQueueService(db);
        await service.ClaimNextAsync("worker-identity", TimeSpan.FromMinutes(10));
        var result = await service.CompleteOwnedByInternalIdAsync(item.Id, "worker-identity",
            new CompleteExecutionQueueItemRequest(false,
                ResultJson: "{\"operations\":[{\"Status\":\"PendingResolution\"}]}",
                WaitingReasonCode: ExecutionQueueWaitingReasonCodes.ExternalIdentityPending,
                WaitingMessage: "En espera: cuenta no encontrada."));
        Assert.Equal(ExecutionQueueStatuses.Failed, result!.Status);
        Assert.NotNull(result.FinishedAt);
        Assert.Null(result.LockedUntil);
        Assert.Contains("cuenta no encontrada", result.ErrorMessage);
        Assert.Equal(1, result.Attempts);
        Assert.Empty(result.WaitingReasonCode);
        Assert.Equal(AccessRemediationStatuses.Failed,
            (await db.AccessRemediationTasks.SingleAsync()).Status);
        Assert.Null(await service.ClaimNextAsync("worker-identity", TimeSpan.FromMinutes(10)));
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ResumeByInternalIdAsync(item.Id, "Continuar"));
        Assert.Equal(ExecutionQueueStatuses.Failed, item.Status);
        var historicalResult = item.ResultJson;
        Assert.False(AccessRemediationExecutionPolicy.IsKnownBeforeExternalMutation(historicalResult));
        await service.RetryByInternalIdAsync(item.Id);
        Assert.Equal(ExecutionQueueStatuses.Retry, item.Status);
        Assert.Equal(1, item.Attempts);
        Assert.Equal(historicalResult, item.ResultJson);
        Assert.False(AccessRemediationExecutionPolicy.IsKnownBeforeExternalMutation(item.ResultJson));
    }

    [Fact]
    public async Task MissingObservationFailsAndAllowsExplicitSafeRetryWithoutAutomaticPolling()
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        var item = await AddRemediationJobAsync(db, "WAIT-OBSERVATION", 7111, 7211, 7311);
        var service = new ExecutionQueueService(db);
        await service.ClaimNextAsync("worker-observation", TimeSpan.FromMinutes(10));
        var result = await service.CompleteOwnedByInternalIdAsync(item.Id, "worker-observation",
            new CompleteExecutionQueueItemRequest(false,
                ResultJson: "{\"externalMutationStarted\":false,\"operations\":[{\"Status\":\"PendingObservation\"}]}",
                WaitingReasonCode: ExecutionQueueWaitingReasonCodes.ExternalObservationPending,
                WaitingMessage: "No se pudo consultar; no se envió la revocación."));
        Assert.Equal(ExecutionQueueStatuses.Failed, result!.Status);
        Assert.NotNull(result.FinishedAt);
        Assert.Null(result.LockedUntil);
        Assert.Contains("No se pudo consultar", result.ErrorMessage);
        Assert.Equal(1, result.Attempts);
        Assert.Null(await service.ClaimNextAsync("worker-observation", TimeSpan.FromMinutes(10)));
        var task = await db.AccessRemediationTasks.SingleAsync();
        task.ResultSummary = "{\"externalMutationStarted\":false}";
        await db.SaveChangesAsync();
        await service.RetryByInternalIdAsync(item.Id);
        Assert.Equal(ExecutionQueueStatuses.Retry, item.Status);
        Assert.Null(item.FinishedAt);
        Assert.Empty(item.WaitingReasonCode);
        Assert.Equal(AccessRemediationStatuses.PendingExecution, (await db.AccessRemediationTasks.SingleAsync()).Status);
    }

    [Fact]
    public async Task VerifiedIdentityDoesNotRewriteFailedResolutionOrInventAnotherAttempt()
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        var item = await AddRemediationJobAsync(db, "RESOLVED-ELSEWHERE", 7121, 7221, 7321,
            remediationType: "GovernedAccountResolveOrLink");
        var relation = new AccountTechnicalConnection
        {
            Id = 7321, AccountId = 7121, TechnicalConnectionId = 7322,
            ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.NotFound
        };
        db.AccountTechnicalConnections.Add(relation);
        await db.SaveChangesAsync();
        var service = new ExecutionQueueService(db);
        await service.ClaimNextAsync("worker-resolution", TimeSpan.FromMinutes(10));
        await service.CompleteOwnedByInternalIdAsync(item.Id, "worker-resolution",
            new CompleteExecutionQueueItemRequest(false, WaitingReasonCode: ExecutionQueueWaitingReasonCodes.ExternalIdentityPending));
        relation.ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified;
        relation.LastReconciledAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        Assert.Null(await service.ClaimNextAsync("worker-resolution", TimeSpan.FromMinutes(10)));
        Assert.Equal(ExecutionQueueStatuses.Failed, item.Status);
        Assert.Equal(1, item.Attempts);
        Assert.Equal(AccessRemediationStatuses.Failed, (await db.AccessRemediationTasks.SingleAsync()).Status);
        Assert.Empty(await db.AutomatedRemediationRuns.ToListAsync());
    }

    [Theory]
    [InlineData("AutomaticAfterApproval", false)]
    [InlineData("Manual", false)]
    [InlineData("AutomaticAfterApproval", true)]
    [InlineData("", false)]
    public async Task KnownIdentityFailureDoesNotReactivateAfterVerificationRegardlessOfDispatchMode(string mode, bool missingApproval)
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        var item = await AddRemediationJobAsync(db, "WAIT-SAME-ACCOUNT", 7401, 7501, 7601, technicalPermissionId: 7701);
        var task = await db.AccessRemediationTasks.SingleAsync();
        task.WorkerDispatchMetadataJson = JsonSerializer.Serialize(new
        {
            group = WorkerDispatchGroups.TechnicalAccessChange, mode, status = WorkerDispatchStatuses.Queued,
            blockReason = "", policy = "", approvalCount = 0, requiredApprovalCount = missingApproval ? 1 : 0,
            canRetry = false
        });
        task.RequiredApprovalCount = missingApproval ? 1 : 0;
        var relation = new AccountTechnicalConnection
        {
            Id = 7601, AccountId = 7401, TechnicalConnectionId = 7801,
            ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.NotFound,
            LastOperationStatus = "IdentityResolutionBlocked"
        };
        db.AccountTechnicalConnections.Add(relation);
        await db.SaveChangesAsync();
        var service = new ExecutionQueueService(db);
        Assert.Null(await service.ClaimNextAsync("worker-known-identity", TimeSpan.FromMinutes(10)));
        Assert.Equal(ExecutionQueueStatuses.Failed, item.Status);
        Assert.Equal(0, item.Attempts);
        Assert.Equal(AccessRemediationStatuses.Failed, task.Status);
        Assert.Contains("No se realizó una nueva consulta", item.ErrorMessage);
        Assert.True(AccessRemediationExecutionPolicy.IsKnownBeforeExternalMutation(item.ResultJson));
        var failureEvidence = task.ResultSummary;
        relation.ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified;
        relation.LastReconciledAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        var claimed = await service.ClaimNextAsync("worker-known-identity", TimeSpan.FromMinutes(10));
        Assert.Null(claimed);
        Assert.Equal(ExecutionQueueStatuses.Failed, item.Status);
        Assert.Equal(0, item.Attempts);
        Assert.Equal(failureEvidence, task.ResultSummary);
        if (mode == WorkerDispatchModes.Manual)
        {
            await service.RetryByInternalIdAsync(item.Id);
            Assert.Equal(ExecutionQueueStatuses.Retry, item.Status);
            Assert.NotNull(await service.ClaimNextAsync("worker-manual", TimeSpan.FromMinutes(10)));
            Assert.Equal(1, item.Attempts);
        }
    }

    [Fact]
    public async Task FailedResolutionCanBeExplicitlyRetriedButClaimDoesNotInventVerification()
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        var item = await AddRemediationJobAsync(db, "RESOLVE-IDENTITY", 7901, 7902, 7903,
            remediationType: "GovernedAccountResolveOrLink");
        db.AccountTechnicalConnections.Add(new AccountTechnicalConnection
        {
            Id = 7903, AccountId = 7901, TechnicalConnectionId = 7904,
            ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.NotFound,
            LastOperationStatus = "IdentityResolutionBlocked"
        });
        await db.SaveChangesAsync();
        var service = new ExecutionQueueService(db);
        Assert.NotNull(await service.ClaimNextAsync("worker-resolution", TimeSpan.FromMinutes(10)));
        var task = await db.AccessRemediationTasks.SingleAsync();
        task.ResultSummary = "{\"externalMutationStarted\":false}";
        await db.SaveChangesAsync();
        await service.CompleteOwnedByInternalIdAsync(item.Id, "worker-resolution",
            new CompleteExecutionQueueItemRequest(false, ResultJson: task.ResultSummary,
                WaitingReasonCode: ExecutionQueueWaitingReasonCodes.ExternalIdentityPending));
        await service.RetryByInternalIdAsync(item.Id);
        Assert.Equal(ExecutionQueueStatuses.Retry, item.Status);
        var relation = await db.AccountTechnicalConnections.SingleAsync();
        relation.ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified;
        relation.LastReconciledAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        Assert.NotNull(await service.ClaimNextAsync("worker-resolution", TimeSpan.FromMinutes(10)));
        Assert.Equal(AccessRemediationStatuses.PendingExecution, task.Status);
        Assert.Null(task.VerifiedAt);
        Assert.Empty(task.EvidenceReference);
    }

    [Theory]
    [InlineData("NotFound", "EXTERNAL_IDENTITY_NOT_FOUND")]
    [InlineData("TechnicalError", "EXTERNAL_IDENTITY_QUERY_FAILED")]
    [InlineData("NameMatched", "EXTERNAL_IDENTITY_UNVERIFIED")]
    [InlineData("Conflict", "EXTERNAL_IDENTITY_CONFLICT")]
    [InlineData("Recreated", "EXTERNAL_IDENTITY_RECREATED")]
    [InlineData("PendingResolution", "EXTERNAL_IDENTITY_CONFIGURATION_MISSING")]
    public async Task CachedIdentityFailureIsTerminalButManualRetryCanConsultAgain(string status, string code)
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        var item = await AddRemediationJobAsync(db, "FALLO-IDENTIDAD", 7951, 7952, 7953);
        db.AccountTechnicalConnections.Add(new AccountTechnicalConnection
        {
            Id = 7953, AccountId = 7951, TechnicalConnectionId = 7954,
            ResolutionStatus = status, LastOperationStatus = "IdentityResolutionBlocked"
        });
        await db.SaveChangesAsync();
        var queue = new ExecutionQueueService(db);
        Assert.Null(await queue.ClaimNextAsync("worker-identidad", TimeSpan.FromMinutes(10)));
        Assert.Equal(ExecutionQueueStatuses.Failed, item.Status);
        Assert.Equal(0, item.Attempts);
        Assert.Equal(code, AccessRemediationFailureCodes.GetManualRetryFailureCode(item.ResultJson));
        var originalEvidence = item.ResultJson;
        Assert.Null(await queue.ClaimNextAsync("worker-identidad", TimeSpan.FromMinutes(10)));
        await queue.RetryByInternalIdAsync(item.Id);
        Assert.NotNull(await queue.ClaimNextAsync("worker-identidad", TimeSpan.FromMinutes(10)));
        Assert.Equal(1, item.Attempts);
        Assert.Equal(ExecutionQueueStatuses.Running, item.Status);
        Assert.Contains(await db.Set<ExecutionQueueItemLog>().ToListAsync(), x => x.DetailsJson == originalEvidence);
        var task = await db.AccessRemediationTasks.SingleAsync();
        task.ResultSummary = originalEvidence;
        task.Status = AccessRemediationStatuses.Failed;
        await db.SaveChangesAsync();
        await queue.CompleteOwnedByInternalIdAsync(item.Id, "worker-identidad", new CompleteExecutionQueueItemRequest(
            false, ResultJson: originalEvidence, ErrorMessage: "La causa continúa sin resolver.", Retryable: false));
        Assert.Equal(ExecutionQueueStatuses.Failed, item.Status);
        Assert.Null(await queue.ClaimNextAsync("worker-identidad", TimeSpan.FromMinutes(10)));
    }

    [Theory]
    [InlineData("ExternalIdentityPending", 0, "{}", true)]
    [InlineData("ExternalObservationPending", 1, "{\"externalMutationStarted\":false}", true)]
    [InlineData("ExternalIdentityPending", 1, "{}", false)]
    [InlineData("ExternalObservationPending", 1, "{\"externalMutationStarted\":true}", false)]
    [InlineData("", 0, "{}", false)]
    public async Task LegacyExternalPauseCanOnlyBeManuallyRetriedWithSafeEvidence(string reason, int attempts, string result, bool allowed)
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        var item = await AddRemediationJobAsync(db, "PAUSA-HISTORICA", 7961, 7962, 7963, technicalPermissionId: 7964);
        item.Status = ExecutionQueueStatuses.Paused;
        item.WaitingReasonCode = reason;
        item.WaitingForResource = "Requisito externo";
        item.Attempts = attempts;
        item.ResultJson = result;
        await db.SaveChangesAsync();
        var queue = new ExecutionQueueService(db);
        Assert.Null(await queue.ClaimNextAsync("worker-historico", TimeSpan.FromMinutes(10)));
        if (!allowed)
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => queue.RetryByInternalIdAsync(item.Id));
            Assert.Equal(ExecutionQueueStatuses.Paused, item.Status);
            return;
        }
        await queue.RetryByInternalIdAsync(item.Id);
        Assert.Equal(ExecutionQueueStatuses.Retry, item.Status);
        Assert.Empty(item.WaitingReasonCode);
        Assert.Empty(item.WaitingForResource);
        Assert.NotNull(await queue.ClaimNextAsync("worker-historico", TimeSpan.FromMinutes(10)));
    }

    [Theory]
    [InlineData("Running")]
    [InlineData("Failed")]
    [InlineData("Completed")]
    public async Task ManualRetryCannotReplaceANewerExecution(string newerStatus)
    {
        await using var db = CreateDatabase();
        var item = await AddRemediationJobAsync(db, "HISTORIAL", 7971, 7972, 7973);
        item.Status = ExecutionQueueStatuses.Failed;
        item.ResultJson = "{\"externalMutationStarted\":false}";
        var task = await db.AccessRemediationTasks.SingleAsync();
        task.Status = AccessRemediationStatuses.Failed;
        task.ResultSummary = item.ResultJson;
        db.ExecutionQueueItems.Add(new ExecutionQueueItem
        {
            EntityId = task.Id, EntityType = nameof(AccessRemediationTask),
            JobType = ExecutionQueueTypes.AccessRemediationExecution, Status = newerStatus
        });
        await db.SaveChangesAsync();
        var queue = new ExecutionQueueService(db);
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => queue.RetryByInternalIdAsync(item.Id));
        Assert.Contains("más reciente", failure.Message);
        Assert.Equal(failure.Message, (await queue.GetByInternalIdAsync(item.Id))!.RetryBlockReason);
        var page = await queue.ListAsync(new SATAxis.Application.Common.PagedRequest(1, 50));
        Assert.Equal(failure.Message, page.Items.Single(x => x.Id == item.Id).RetryBlockReason);
        Assert.Equal(ExecutionQueueStatuses.Failed, item.Status);
        Assert.Equal(AccessRemediationStatuses.Failed, task.Status);
    }

    [Fact]
    public async Task OperationalPaginationCountsAllFilteredTasksAndKeepsStableOrder()
    {
        await using var db = CreateDatabase();
        var timestamp = DateTimeOffset.UtcNow;
        db.Persons.AddRange(
            new Person { Id = 8101, EmployeeNumber = "PAGING-1", FirstName = "Persona", LastName = "Uno" },
            new Person { Id = 8102, EmployeeNumber = "PAGING-2", FirstName = "Persona", LastName = "Dos" });
        db.AccessRemediationTasks.AddRange(Enumerable.Range(1, 303).Select(index => new AccessRemediationTask
        {
            Id = 8200 + index, TaskNumber = $"PAGING-{index}", PersonId = index % 2 == 0 ? 8101 : 8102,
            CreatedAt = timestamp, Status = index > 301 ? AccessRemediationStatuses.Failed : AccessRemediationStatuses.PendingExecution
        }));
        await db.SaveChangesAsync();
        var service = new AccessRemediationTaskService(db, null!, null!, null!);
        var filter = new AccessRemediationOperationalFilter(Status: AccessRemediationStatuses.PendingExecution);
        var sixth = await service.ListOperationalPageAsync(filter, 6, 50);
        var last = await service.ListOperationalPageAsync(filter, 7, 50);
        Assert.Equal(301, sixth.Total);
        Assert.Equal(2, sixth.Totals.Persons);
        Assert.Equal(301, sixth.Totals.Scheduled);
        Assert.Equal(0, sixth.Totals.Failed);
        Assert.Equal(50, sixth.Items.Count);
        Assert.Single(last.Items);
        Assert.Equal("PAGING-1", last.Items[0].TaskNumber);
        Assert.Empty(sixth.Items.Select(x => x.Id).Intersect(last.Items.Select(x => x.Id)));
        var failed = await service.ListOperationalPageAsync(new AccessRemediationOperationalFilter(Status: "Failed"), 1, 50);
        Assert.Equal(2, failed.Total);
        Assert.Equal(2, failed.Totals.Failed);
        Assert.Equal(0, failed.Totals.Scheduled);
        var task = await db.AccessRemediationTasks.SingleAsync(x => x.Id == 8201);
        task.Status = AccessRemediationStatuses.Verified;
        await db.SaveChangesAsync();
        Assert.Equal(AccessRemediationStatuses.Verified, (await service.GetOperationalAsync(task.PublicId))!.Status);
    }

    [Fact]
    public async Task OperationalDetailResolvesThePublicBlockerChainAndItsActionableRoot()
    {
        await using var db = CreateDatabase();
        var root = new ExecutionQueueItem
        {
            PublicId = Guid.NewGuid(),
            QueueName = ExecutionQueueNames.IamAccess,
            JobType = ExecutionQueueTypes.PositionModelApplication,
            OperationType = ExecutionOperationTypes.UpdateAttributes,
            Status = ExecutionQueueStatuses.Paused,
            RequestSource = "SATAxis.AccessChange",
            EntitySequence = 1,
            PayloadJson = "{}",
            ResultJson = "{}"
        };
        db.ExecutionQueueItems.Add(root);
        await db.SaveChangesAsync();
        var middle = new ExecutionQueueItem
        {
            PublicId = Guid.NewGuid(),
            QueueName = ExecutionQueueNames.IamAccess,
            JobType = ExecutionQueueTypes.AccessModelReconciliation,
            OperationType = ExecutionOperationTypes.Reconcile,
            Status = ExecutionQueueStatuses.Queued,
            RequestSource = "SATAxis.TestData",
            WaitingForExecutionQueueItemId = root.Id,
            PredecessorExecutionQueueItemId = root.Id,
            PayloadJson = "{}",
            ResultJson = "{}"
        };
        db.ExecutionQueueItems.Add(middle);
        await db.SaveChangesAsync();
        var leaf = new ExecutionQueueItem
        {
            PublicId = Guid.NewGuid(),
            QueueName = ExecutionQueueNames.IamAccess,
            JobType = ExecutionQueueTypes.AccessModelReconciliation,
            OperationType = ExecutionOperationTypes.Reconcile,
            Status = ExecutionQueueStatuses.Queued,
            RequestSource = "SATAxis.TestData",
            WaitingForExecutionQueueItemId = middle.Id,
            PredecessorExecutionQueueItemId = middle.Id,
            PayloadJson = "{}",
            ResultJson = "{}"
        };
        db.ExecutionQueueItems.Add(leaf);
        await db.SaveChangesAsync();

        var service = new ExecutionQueueService(db);
        var rootDetail = Assert.IsType<ExecutionQueueItemDto>(await service.GetByInternalIdAsync(root.Id));
        Assert.Equal(1, rootDetail.DirectDependentCount);
        var rootSearch = await service.ListAsync(new SATAxis.Application.Common.PagedRequest(
            Page: 1,
            PageSize: 50,
            Search: root.PublicId.ToString()));
        Assert.Equal(2, rootSearch.Total);
        Assert.Contains(rootSearch.Items, x => x.Id == root.Id);
        Assert.Contains(rootSearch.Items, x => x.Id == middle.Id);
        Assert.DoesNotContain(rootSearch.Items, x => x.Id == leaf.Id);
        var leafSearch = await service.ListAsync(new SATAxis.Application.Common.PagedRequest(
            Page: 1,
            PageSize: 50,
            Search: leaf.PublicId.ToString()));
        Assert.Single(leafSearch.Items);
        Assert.Equal(leaf.Id, leafSearch.Items[0].Id);
        var detail = Assert.IsType<ExecutionQueueItemDto>(await service.GetByInternalIdAsync(leaf.Id));
        Assert.Equal(middle.PublicId, detail.PredecessorExecutionQueueItemPublicId);
        Assert.Collection(detail.BlockingChain,
            first =>
            {
                Assert.Equal(middle.PublicId, first.Id);
                Assert.Equal(1, first.Depth);
                Assert.False(first.IsRootCause);
                Assert.False(first.IsActionableAccessChangeTask);
                Assert.Equal(1, first.DirectDependentCount);
                Assert.Contains("estado base", first.CancellationImpact, StringComparison.OrdinalIgnoreCase);
            },
            second =>
            {
                Assert.Equal(root.PublicId, second.Id);
                Assert.Equal(2, second.Depth);
                Assert.True(second.IsRootCause);
                Assert.True(second.IsActionableAccessChangeTask);
                Assert.Equal(1, second.DirectDependentCount);
                Assert.Contains("tarea gobernada", second.CancellationImpact, StringComparison.OrdinalIgnoreCase);
            });
        Assert.Empty(detail.BlockingChainWarning);

        root.WaitingForExecutionQueueItemId = leaf.Id;
        await db.SaveChangesAsync();
        var cyclic = Assert.IsType<ExecutionQueueItemDto>(await service.GetByInternalIdAsync(leaf.Id));
        Assert.Contains("ciclo", cyclic.BlockingChainWarning, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(cyclic.BlockingChain, x => x.IsRootCause);
    }

    [Fact]
    public async Task ResumingAWaitingItemClearsTheCompleteWaitReferenceBeforeRevalidation()
    {
        await using var db = CreateDatabase();
        var blocker = new ExecutionQueueItem
        {
            PublicId = Guid.NewGuid(),
            QueueName = ExecutionQueueNames.IamAccess,
            JobType = ExecutionQueueTypes.PositionModelApplication,
            OperationType = ExecutionOperationTypes.UpdateAttributes,
            Status = ExecutionQueueStatuses.Failed,
            PayloadJson = "{}",
            ResultJson = "{}"
        };
        db.ExecutionQueueItems.Add(blocker);
        await db.SaveChangesAsync();
        var paused = new ExecutionQueueItem
        {
            PublicId = Guid.NewGuid(),
            QueueName = ExecutionQueueNames.IamAccess,
            JobType = ExecutionQueueTypes.AccessModelReconciliation,
            OperationType = ExecutionOperationTypes.Reconcile,
            Status = ExecutionQueueStatuses.Paused,
            WaitingForExecutionQueueItemId = blocker.Id,
            WaitingForResource = "el acceso efectivo de la Persona #5",
            WaitingReasonCode = ExecutionQueueWaitingReasonCodes.ResourceBusy,
            PausedAt = DateTimeOffset.UtcNow,
            PauseRequested = true,
            PauseReason = "Pausa de prueba",
            PayloadJson = "{}",
            ResultJson = "{}"
        };
        db.ExecutionQueueItems.Add(paused);
        await db.SaveChangesAsync();

        var service = new ExecutionQueueService(db);
        var resumed = Assert.IsType<ExecutionQueueItemDto>(
            await service.ResumeByInternalIdAsync(paused.Id, "Continuar prueba"));

        Assert.Equal(ExecutionQueueStatuses.Queued, resumed.Status);
        Assert.Null(paused.WaitingForExecutionQueueItemId);
        Assert.Empty(paused.WaitingForResource);
        Assert.Empty(paused.WaitingReasonCode);
        Assert.Null(resumed.WaitingForExecutionQueueItemPublicId);
        Assert.Empty(resumed.PublicWaitingForResource);
        Assert.Empty(resumed.WaitingReasonCode);
    }

    [Fact]
    public async Task OperationalDetailSummarizesChildrenAndPublishesNavigableReferences()
    {
        await using var db = CreateDatabase();
        var parent = new ExecutionQueueItem
        {
            PublicId = Guid.NewGuid(),
            QueueName = ExecutionQueueNames.IamAccess,
            JobType = ExecutionQueueTypes.AccessModelReconciliation,
            OperationType = ExecutionOperationTypes.Reconcile,
            Status = ExecutionQueueStatuses.Completed,
            PayloadJson = "{}",
            ResultJson = "{}"
        };
        db.ExecutionQueueItems.Add(parent);
        await db.SaveChangesAsync();
        var children = new[]
        {
            (ExecutionQueueStatuses.Queued, Guid.NewGuid()),
            (ExecutionQueueStatuses.Running, Guid.NewGuid()),
            (ExecutionQueueStatuses.Paused, Guid.NewGuid()),
            (ExecutionQueueStatuses.Completed, Guid.NewGuid()),
            (ExecutionQueueStatuses.Failed, Guid.NewGuid()),
            (ExecutionQueueStatuses.Rejected, Guid.NewGuid()),
            (ExecutionQueueStatuses.Cancelled, Guid.NewGuid())
        };
        foreach (var (status, publicId) in children)
        {
            db.ExecutionQueueItems.Add(new ExecutionQueueItem
            {
                PublicId = publicId,
                QueueName = ExecutionQueueNames.IamAccess,
                JobType = ExecutionQueueTypes.AccessModelPersonReconciliation,
                OperationType = ExecutionOperationTypes.Reconcile,
                Status = status,
                EntityType = nameof(Person),
                EntityId = 100 + Array.IndexOf(children, (status, publicId)),
                ParentExecutionQueueItemId = parent.Id,
                PayloadJson = "{}",
                ResultJson = "{}"
            });
        }
        await db.SaveChangesAsync();

        var service = new ExecutionQueueService(db);
        var detail = Assert.IsType<ExecutionQueueItemDto>(await service.GetByInternalIdAsync(parent.Id));
        var summary = Assert.IsType<ExecutionQueueChildSummaryDto>(detail.ChildSummary);
        Assert.Equal(7, summary.Total);
        Assert.Equal(1, summary.Pending);
        Assert.Equal(1, summary.Running);
        Assert.Equal(1, summary.Paused);
        Assert.Equal(1, summary.Completed);
        Assert.Equal(1, summary.Failed);
        Assert.Equal(1, summary.Rejected);
        Assert.Equal(1, summary.Cancelled);
        Assert.Equal(children[0].Item2, summary.FirstUnfinishedChildPublicId);
        Assert.Equal(children[4].Item2, summary.FirstFailedChildPublicId);
        Assert.Equal(ExecutionQueueStatuses.Running, detail.OverallSummary.Status);
        Assert.False(detail.OverallSummary.IsTerminal);
        Assert.Equal(4, detail.OverallSummary.ProgressCurrent);
        Assert.Equal(7, detail.OverallSummary.ProgressTotal);
        Assert.Contains("Reconciliación en curso", detail.OverallSummary.ProgressMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OperationalWaitingResourcesPublishNamesAndPublicIdentifiersForEveryKnownResourceKind()
    {
        await using var db = CreateDatabase();
        var personPublicId = Guid.NewGuid();
        var accountPublicId = Guid.NewGuid();
        var connectionPublicId = Guid.NewGuid();
        var connectorPublicId = Guid.NewGuid();
        var technicalResourcePublicId = Guid.NewGuid();
        var campaignPublicId = Guid.NewGuid();
        var organizationUnitPublicId = Guid.NewGuid();
        db.Persons.Add(new Person
        {
            Id = 79,
            PublicId = personPublicId,
            FirstName = "Julieta",
            LastName = "Martínez",
            EmployeeNumber = "SATAXIS-TEST-0079"
        });
        db.Accounts.Add(new Account
        {
            Id = 101,
            PublicId = accountPublicId,
            TechnicalPlatformId = 1,
            Username = "jmartinez",
            NormalizedUsername = "JMARTINEZ",
            Domain = "NOVA"
        });
        db.TechnicalConnections.Add(new TechnicalConnection
        {
            Id = 201,
            PublicId = connectionPublicId,
            TechnicalPlatformId = 1,
            Code = "AD-NOVA",
            Name = "Directorio NOVA"
        });
        db.Connectors.Add(new Connector
        {
            Id = 301,
            PublicId = connectorPublicId,
            TechnicalConnectionId = 201,
            Code = "AD-NOVA-LECTURA",
            Name = "Lectura de Active Directory"
        });
        db.TechnicalAccessResources.Add(new TechnicalAccessResource
        {
            Id = 401,
            PublicId = technicalResourcePublicId,
            TechnicalConnectionId = 201,
            Code = "GRP-OPERADORES",
        });
        db.CertificationCampaigns.Add(new CertificationCampaign
        {
            Id = 501,
            PublicId = campaignPublicId,
            Code = "CERT-TEST",
            Name = "Certificación de prueba"
        });
        db.OrganizationUnits.Add(new OrganizationUnit
        {
            Id = 601,
            PublicId = organizationUnitPublicId,
            OrganizationUnitTypeId = 1,
            Code = "VENTAS",
            Name = "Ventas"
        });
        db.AccountTechnicalConnections.Add(new AccountTechnicalConnection
        {
            Id = 701,
            AccountId = 101,
            ConnectorId = 301,
            TechnicalConnectionId = 201,
            ExternalAccountId = "NOVA\\jmartinez"
        });
        await db.SaveChangesAsync();

        static ExecutionQueueItem Waiting(string description) => new()
        {
            PublicId = Guid.NewGuid(),
            QueueName = ExecutionQueueNames.IamAccess,
            JobType = ExecutionQueueTypes.AccessModelReconciliation,
            OperationType = ExecutionOperationTypes.Reconcile,
            Status = ExecutionQueueStatuses.Queued,
            WaitingForResource = description,
            ProgressMessage = $"En espera de otro trabajo que utiliza {description}.",
            PayloadJson = "{}",
            ResultJson = "{}"
        };

        var person = Waiting("el acceso efectivo de la Persona #79");
        var directAccount = Waiting("la Cuenta #101");
        var accountConnection = Waiting("la Cuenta-Conexión Técnica #701");
        var legacyAccountConnection = Waiting("la Cuenta-Conexión Técnica #701");
        var accountConnector = Waiting("la Cuenta #101 con el Conector #301");
        var externalIdentity = Waiting("la identidad externa resuelta de la Conexión Técnica #201");
        var connection = Waiting("la resolución de identidad de la Conexión Técnica #201");
        var connector = Waiting("la resolución de identidad del Conector #301");
        var certificationConnector = Waiting("el Conector #301 de la certificación");
        var technicalResource = Waiting("el Recurso Técnico #401 del Conector #301");
        var campaign = Waiting("la Campaña #501");
        var modelEntity = Waiting("la entidad OrganizationUnit #601");
        var unresolved = Waiting("la Cuenta #999 con el Conector #998");
        db.ExecutionQueueItems.AddRange(
            person,
            directAccount,
            accountConnection,
            legacyAccountConnection,
            accountConnector,
            externalIdentity,
            connection,
            connector,
            certificationConnector,
            technicalResource,
            campaign,
            modelEntity,
            unresolved);
        await db.SaveChangesAsync();
        db.ExecutionQueueItemResources.AddRange(
            Resource(person, "person-access:00000000000000000079"),
            Resource(directAccount, "account:00000000000000000101"),
            Resource(accountConnection, "account-technical-connection:00000000000000000701"),
            Resource(legacyAccountConnection, "AccountTechnicalConnection:00000000000000000701"),
            Resource(accountConnector, "account-technical-connection:00000000000000000101:00000000000000000301"),
            Resource(externalIdentity, "external-identity:00000000000000000201:HASH-DE-PRUEBA"),
            Resource(connection, "technical-connection-resolution:00000000000000000201"),
            Resource(connector, "connector-resolution:00000000000000000301"),
            Resource(certificationConnector, "certification-connector:00000000000000000301"),
            Resource(technicalResource, "technical-resource:00000000000000000301:00000000000000000401"),
            Resource(campaign, "certification-campaign:00000000000000000501"),
            Resource(modelEntity, "model-entity:organizationunit:00000000000000000601"));
        await db.SaveChangesAsync();

        var service = new ExecutionQueueService(db);
        var personDetail = Assert.IsType<ExecutionQueueItemDto>(await service.GetByInternalIdAsync(person.Id));
        Assert.Equal(nameof(Person), personDetail.WaitingResourceReference!.EntityType);
        Assert.Equal(personPublicId, personDetail.WaitingResourceReference.EntityId);
        Assert.Contains("Julieta Martínez", personDetail.WaitingForResource, StringComparison.Ordinal);

        var directAccountDetail = Assert.IsType<ExecutionQueueItemDto>(await service.GetByInternalIdAsync(directAccount.Id));
        Assert.Equal(accountPublicId, directAccountDetail.WaitingResourceReference!.EntityId);

        var accountDetail = Assert.IsType<ExecutionQueueItemDto>(await service.GetByInternalIdAsync(accountConnection.Id));
        Assert.Equal(nameof(Account), accountDetail.WaitingResourceReference!.EntityType);
        Assert.Equal(accountPublicId, accountDetail.WaitingResourceReference.EntityId);
        Assert.Contains("jmartinez", accountDetail.WaitingForResource, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(connectorPublicId.ToString(), accountDetail.WaitingResourceReference.SecondaryText, StringComparison.Ordinal);
        Assert.DoesNotContain("#701", accountDetail.ProgressMessage, StringComparison.Ordinal);

        // Metrics alimenta HTTP y SignalR: debe conservar la misma referencia navegable que el detalle.
        var metrics = await service.MetricsAsync();
        var metricsAccount = Assert.Single(metrics.PendingItems, item => item.PublicId == accountConnection.PublicId);
        Assert.Equal(accountPublicId, metricsAccount.WaitingResourceReference!.EntityId);
        Assert.Contains("jmartinez", metricsAccount.WaitingForResource, StringComparison.OrdinalIgnoreCase);
        Assert.All(metrics.PendingItems, item => Assert.DoesNotMatch(@"#\d+", item.WaitingForResource));

        var legacyConnectionDetail = Assert.IsType<ExecutionQueueItemDto>(await service.GetByInternalIdAsync(legacyAccountConnection.Id));
        Assert.Equal(accountPublicId, legacyConnectionDetail.WaitingResourceReference!.EntityId);

        var accountConnectorDetail = Assert.IsType<ExecutionQueueItemDto>(await service.GetByInternalIdAsync(accountConnector.Id));
        Assert.Equal(accountPublicId, accountConnectorDetail.WaitingResourceReference!.EntityId);
        Assert.Contains(connectorPublicId.ToString(), accountConnectorDetail.WaitingResourceReference.SecondaryText, StringComparison.Ordinal);

        var externalIdentityDetail = Assert.IsType<ExecutionQueueItemDto>(await service.GetByInternalIdAsync(externalIdentity.Id));
        Assert.Equal(connectionPublicId, externalIdentityDetail.WaitingResourceReference!.EntityId);

        var connectionDetail = Assert.IsType<ExecutionQueueItemDto>(await service.GetByInternalIdAsync(connection.Id));
        Assert.Equal(connectionPublicId, connectionDetail.WaitingResourceReference!.EntityId);
        Assert.Equal("Directorio NOVA", connectionDetail.WaitingResourceReference.DisplayName);

        var connectorDetail = Assert.IsType<ExecutionQueueItemDto>(await service.GetByInternalIdAsync(connector.Id));
        Assert.Equal(connectorPublicId, connectorDetail.WaitingResourceReference!.EntityId);

        var certificationConnectorDetail = Assert.IsType<ExecutionQueueItemDto>(await service.GetByInternalIdAsync(certificationConnector.Id));
        Assert.Equal(connectorPublicId, certificationConnectorDetail.WaitingResourceReference!.EntityId);

        var resourceDetail = Assert.IsType<ExecutionQueueItemDto>(await service.GetByInternalIdAsync(technicalResource.Id));
        Assert.Equal(technicalResourcePublicId, resourceDetail.WaitingResourceReference!.EntityId);
        Assert.Contains(connectorPublicId.ToString(), resourceDetail.WaitingResourceReference.SecondaryText, StringComparison.Ordinal);

        var campaignDetail = Assert.IsType<ExecutionQueueItemDto>(await service.GetByInternalIdAsync(campaign.Id));
        Assert.Equal(campaignPublicId, campaignDetail.WaitingResourceReference!.EntityId);

        var modelDetail = Assert.IsType<ExecutionQueueItemDto>(await service.GetByInternalIdAsync(modelEntity.Id));
        Assert.Equal(nameof(OrganizationUnit), modelDetail.WaitingResourceReference!.EntityType);
        Assert.Equal(organizationUnitPublicId, modelDetail.WaitingResourceReference.EntityId);
        Assert.Contains("Ventas", modelDetail.WaitingForResource, StringComparison.Ordinal);

        var unresolvedDetail = Assert.IsType<ExecutionQueueItemDto>(await service.GetByInternalIdAsync(unresolved.Id));
        Assert.Null(unresolvedDetail.WaitingResourceReference);
        Assert.DoesNotContain("#999", unresolvedDetail.WaitingForResource, StringComparison.Ordinal);
        Assert.DoesNotContain("#998", unresolvedDetail.ProgressMessage, StringComparison.Ordinal);
        Assert.Contains("referencia pública no disponible", unresolvedDetail.WaitingForResource, StringComparison.OrdinalIgnoreCase);

        static ExecutionQueueItemResource Resource(ExecutionQueueItem item, string key) => new()
        {
            ExecutionQueueItemId = item.Id,
            ResourceKey = key,
            SafeDescription = item.WaitingForResource,
            ResourceSequence = 1,
            IsPrimary = true
        };
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, "frontend", "src"))
                && Directory.Exists(Path.Combine(directory.FullName, "backend", "src")))
            {
                return directory.FullName;
            }
            directory = directory.Parent;
        }
        throw new DirectoryNotFoundException("No se pudo localizar la raíz del repositorio SATAxis.");
    }

    private static SataxisDbContext CreateDatabase(params IInterceptor[] interceptors)
    {
        var optionsBuilder = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase("queue-operational-" + Guid.NewGuid().ToString("N"))
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning));
        if (interceptors.Length > 0)
        {
            optionsBuilder.AddInterceptors(interceptors);
        }
        var options = optionsBuilder.Options;
        var db = new SataxisDbContext(options);
        db.Database.EnsureCreated();
        return db;
    }

    private sealed class OneShotConcurrencyFailureInterceptor : SaveChangesInterceptor
    {
        private int _armed;

        public int FailuresInjected { get; private set; }
        public bool ObservedAtomicReconciliation { get; private set; }

        public void Arm()
        {
            _armed = 1;
        }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (eventData.Context is not null)
            {
                var modifiedTypes = eventData.Context.ChangeTracker.Entries()
                    .Where(x => x.State is EntityState.Added or EntityState.Modified)
                    .Select(x => x.Entity.GetType())
                    .ToHashSet();
                ObservedAtomicReconciliation |= modifiedTypes.Contains(typeof(ExecutionQueueItem))
                    && modifiedTypes.Contains(typeof(AccessRemediationTask));
            }

            if (Interlocked.Exchange(ref _armed, 0) == 1)
            {
                FailuresInjected++;
                throw new DbUpdateConcurrencyException("Conflicto optimista simulado.");
            }

            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }

    private sealed class PassiveQueueRuntime : IExecutionQueueJobRuntime
    {
        public CancellationToken Token => CancellationToken.None;
        public (long Current, long Total)? LastProgressCount { get; private set; }

        public Task UpdateProgressAsync(
            int? percent,
            long? current,
            long? total,
            string message,
            CancellationToken cancellationToken,
            string? checkpointToken = null)
        {
            if (current.HasValue && total.HasValue)
                LastProgressCount = (current.Value, total.Value);
            return Task.CompletedTask;
        }

        public Task EnsureCanContinueAsync(CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }
    }

    private static void AddQueueSettings(SataxisDbContext db)
    {
        db.SystemParameters.AddRange(
            Parameter("ExecutionQueueSettingsSchemaVersion", "267"),
            Parameter("ExecutionQueueEnabledQueues", "certification,iam-access,imports,platform-remediation,reports,notifications,scheduled,default"),
            Parameter("ExecutionQueuePaused", "false"),
            Parameter("ExecutionQueueWorkerThreads", "4"),
            Parameter("ExecutionQueuePollingSeconds", "1"),
            Parameter("ExecutionQueueLockMinutes", "10"));
    }

    private static async Task<ExecutionQueueItem> AddRemediationJobAsync(
        SataxisDbContext db,
        string taskNumber,
        long accountId,
        long connectorId,
        long accountTechnicalConnectionId,
        long? technicalPermissionId = null,
        string? remediationType = null,
        long? technicalRoleId = null,
        long? businessApplicationId = null,
        bool includeConnectorScope = true,
        string? queueName = null
    )
    {
        var task = new AccessRemediationTask
        {
            TaskNumber = taskNumber,
            RemediationType = remediationType ?? (technicalPermissionId.HasValue
                ? "AutomaticPermissionGrant"
                : technicalRoleId.HasValue
                    ? "AutomaticRoleGrant"
                    : "GovernedApplicationConnectorAccountRecipientSynchronization"),
            Status = AccessRemediationStatuses.PendingExecution,
            AccountId = accountId,
            BusinessApplicationId = businessApplicationId,
            ConnectorId = includeConnectorScope ? connectorId : null,
            AccountTechnicalConnectionId = includeConnectorScope ? accountTechnicalConnectionId : null,
            TechnicalPermissionId = technicalPermissionId,
            TechnicalRoleId = technicalRoleId,
            IsAutomatic = true,
            IsDryRunOnly = false
        };
        db.AccessRemediationTasks.Add(task);
        await db.SaveChangesAsync();
        var item = new ExecutionQueueItem
        {
            QueueName = queueName ?? ExecutionQueueNames.PlatformRemediation,
            JobType = ExecutionQueueTypes.AccessRemediationExecution,
            Status = ExecutionQueueStatuses.Queued,
            AvailableAt = DateTimeOffset.UtcNow.AddMinutes(-1),
            CorrelationId = Guid.NewGuid().ToString("N"),
            EntityType = nameof(AccessRemediationTask),
            EntityId = task.Id,
            PayloadJson = $"{{\"accessRemediationTaskId\":{task.Id}}}",
            MaxAttempts = 3
        };
        db.ExecutionQueueItems.Add(item);
        await db.SaveChangesAsync();
        return item;
    }

    private static Task<ExecutionQueueItemDto> AddModelJobAsync(
        ExecutionQueueService service,
        string entityType,
        long entityId,
        string operationType,
        IReadOnlyList<long> personIds,
        params EnqueueExecutionResourceRequest[] resources
    )
    {
        return service.EnqueueAsync(new EnqueueExecutionRequest(
            JobType: ExecutionQueueTypes.AccessModelReconciliation,
            QueueName: ExecutionQueueNames.IamAccess,
            PayloadJson: JsonSerializer.Serialize(new
            {
                operationType,
                personIds,
                requestToken = Guid.NewGuid().ToString("N"),
                entityType,
                entityId,
                beforeJson = new { entityType, entityId, revision = 1 },
                afterJson = new { entityType, entityId, revision = 2 },
                execute = true,
                dryRun = false
            }),
            Priority: "Normal",
            PriorityWeight: 50,
            AvailableAt: DateTimeOffset.UtcNow.AddSeconds(-1),
            RequestSource: "Prueba de secuenciación",
            EntityType: entityType,
            InternalEntityId: entityId,
            OperationType: operationType,
            Resources: resources));
    }

    private static Task<ExecutionQueueItemDto> AddPopulationJobAsync(
        ExecutionQueueService service,
        string jobType,
        string entityType,
        long entityId,
        string operationType,
        IReadOnlyList<long> personIds,
        bool dryRun = false
    )
    {
        return service.EnqueueAsync(new EnqueueExecutionRequest(
            JobType: jobType,
            QueueName: ExecutionQueueNames.IamAccess,
            PayloadJson: JsonSerializer.Serialize(new
            {
                entityId,
                personIds,
                execute = true,
                dryRun
            }),
            Priority: "Normal",
            PriorityWeight: 50,
            AvailableAt: DateTimeOffset.UtcNow.AddSeconds(-1),
            RequestSource: "Prueba de aislamiento poblacional",
            EntityType: entityType,
            InternalEntityId: entityId,
            OperationType: operationType));
    }

    private static Task<ExecutionQueueItemDto> AddTypedModelJobAsync(
        ExecutionQueueService service,
        string jobType,
        string entityType,
        long entityId,
        string operationType,
        IReadOnlyList<long> personIds
    )
    {
        return service.EnqueueAsync(new EnqueueExecutionRequest(
            JobType: jobType,
            QueueName: ExecutionQueueNames.IamAccess,
            PayloadJson: JsonSerializer.Serialize(new
            {
                operationType,
                personIds,
                requestToken = Guid.NewGuid().ToString("N"),
                beforeJson = new { entityType, entityId, revision = 1 },
                afterJson = new { entityType, entityId, revision = 2 },
                execute = true,
                dryRun = false
            }),
            Priority: "Normal",
            PriorityWeight: 50,
            AvailableAt: DateTimeOffset.UtcNow.AddSeconds(-1),
            RequestSource: "Prueba de secuenciación heterogénea",
            EntityType: entityType,
            InternalEntityId: entityId,
            OperationType: operationType));
    }

    private static Task<ExecutionQueueItemDto> AddCertificationJobAsync(
        ExecutionQueueService service,
        long campaignId,
        long connectorId
    )
    {
        return service.EnqueueAsync(new EnqueueExecutionRequest(
            JobType: CertificationCampaignQueueJobTypes.Execute,
            QueueName: ExecutionQueueNames.Certification,
            PayloadJson: JsonSerializer.Serialize(new { campaignId }),
            Priority: "High",
            PriorityWeight: 25,
            AvailableAt: DateTimeOffset.UtcNow.AddSeconds(-1),
            RequestSource: "Prueba de certificación concurrente",
            EntityType: nameof(CertificationCampaign),
            InternalEntityId: campaignId,
            MaxAttempts: 3,
            Resources:
            [
                new EnqueueExecutionResourceRequest(
                    $"certification-campaign:{campaignId:D20}",
                    $"la Campaña de Certificación #{campaignId}"),
                new EnqueueExecutionResourceRequest(
                    $"certification-connector:{connectorId:D20}",
                    $"la captura del Conector {connectorId}")
            ]));
    }

    private static void AddModelSnapshot(
        SataxisDbContext db,
        long executionQueueItemId,
        long entityId,
        string baseHash,
        string effectiveHash,
        DateTimeOffset? createdAt = null
    )
    {
        db.AccessChangeEntitySnapshots.Add(new AccessChangeEntitySnapshot
        {
            ExecutionQueueItemId = executionQueueItemId,
            EntityType = "OrganizationUnit",
            EntityId = entityId,
            BeforeJson = "{}",
            AfterJson = "{}",
            ReversalJson = "{}",
            BaseSnapshotHash = baseHash,
            EffectiveSnapshotHash = effectiveHash,
            Revision = 1,
            Status = AccessChangeSnapshotStatuses.PendingExecution,
            CreatedAt = createdAt ?? DateTimeOffset.UtcNow
        });
    }

    private static SystemParameter Parameter(
        string key,
        string value
    )
    {
        return new()
        {
            Key = key,
            Value = value,
            ValueType = "String",
            Group = "Worker",
            Description = "Prueba operativa de colas",
            IsEditable = true
        };
    }
}
