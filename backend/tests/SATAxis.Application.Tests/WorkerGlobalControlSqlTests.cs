using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

public sealed class WorkerGlobalControlSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task GlobalResumePreservesApprovalsAccessAuthorityDatesAndIndividualPauses()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var queue = Service(db); await queue.GetSettingsAsync();
        var approver = new SysUser { Username = "global-control-review" };
        var role = new SysRole { Code = SysRoleCodes.IamAdministrator, Name = "Administración" };
        db.AddRange(approver, role); await db.SaveChangesAsync();
        db.Add(new SysUserRole { SysUserId = approver.Id, SysRoleId = role.Id }); await db.SaveChangesAsync();
        var requirements = new[] { ExecutionOperationTypes.UpdateAttributes, ExecutionOperationTypes.Deactivate }
            .Select(operation => new ModelChangeApprovalRequirement(operation, null, "Política de prueba", null, "RequireApproval", 1,
                false, [new ApprovalLevelDefinition { UserId = approver.PublicId }])).ToArray();
        var model = Paused(ExecutionQueueTypes.AccessModelReconciliation);
        model.PayloadJson = JsonSerializer.Serialize(new { requiredApprovalCount = 2,
            operationTypes = requirements.Select(x => x.OperationType), approvalRequirements = requirements }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var due = DateTimeOffset.UtcNow.AddDays(2);
        var future = Paused(ExecutionQueueTypes.AccessModelReconciliation);
        future.EntityType = "AgileExpiration:PersonAgileRoleAssignment"; future.AvailableAt = due;
        future.PayloadJson = JsonSerializer.Serialize(new { expirationAt = due, requiredApprovalCount = 0 });
        var invalid = Paused(ExecutionQueueTypes.AccessModelReconciliation);
        invalid.EntityType = "AccessPolicyExceptionExpiration:AccessPolicyException";
        var individual = Paused("ReportGeneration"); individual.PauseReason = "Revisión individual después de Pausa global";
        var cancelled = Paused("ReportGeneration"); cancelled.CancelRequested = true;
        var task = new AccessRemediationTask { TaskNumber = "RMD-GLOBAL-CONTROL", Status = AccessRemediationStatuses.Approved,
            RequiredApprovalCount = 1, ApprovalCount = 0, ResultSummary = "{\"externalMutationStarted\":false}" };
        var historyTask = new AccessRemediationTask { TaskNumber = "RMD-GLOBAL-HISTORY", Status = AccessRemediationStatuses.Approved,
            ResultSummary = "{\"externalMutationStarted\":false}" };
        db.AddRange(model, future, invalid, individual, cancelled, task, historyTask); await db.SaveChangesAsync();
        var access = Paused(ExecutionQueueTypes.AccessRemediationExecution); access.EntityType = nameof(AccessRemediationTask); access.EntityId = task.Id;
        var historical = Paused(ExecutionQueueTypes.AccessRemediationExecution); historical.EntityType = nameof(AccessRemediationTask); historical.EntityId = historyTask.Id;
        db.AddRange(access, historical); await db.SaveChangesAsync();
        db.Add(new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessRemediationExecution, EntityType = nameof(AccessRemediationTask),
            EntityId = historyTask.Id, Status = ExecutionQueueStatuses.Completed });
        var snapshot = new AccessChangeEntitySnapshot { ExecutionQueueItemId = future.Id, EntityType = "PersonAgileRoleAssignment", Status = AccessChangeSnapshotStatuses.Paused };
        db.Add(snapshot); await db.SaveChangesAsync();
        var flows = await db.ApprovalWorkflows.Where(x => x.SourceId == model.PublicId && x.IsCurrent).OrderBy(x => x.Id).ToArrayAsync();
        Assert.Equal(2, flows.Length); flows[0].Status = "Approved"; await db.SaveChangesAsync();

        Assert.False((await queue.ResumeGlobalAsync("Reactivar sin omitir gobierno")).Paused);
        Assert.Equal(ExecutionQueueStatuses.Scheduled, future.Status); Assert.Equal(due, future.AvailableAt);
        Assert.Equal(AccessChangeSnapshotStatuses.PendingExecution, snapshot.Status);
        foreach (var retained in new[] { model, invalid, individual, cancelled, access, historical })
        { Assert.Equal(ExecutionQueueStatuses.Paused, retained.Status); Assert.True(retained.PauseRequested); }
        Assert.Equal("Revisión individual después de Pausa global", individual.PauseReason);
        var audit = await db.AuditLogs.OrderBy(x => x.Id).LastAsync();
        using var values = JsonDocument.Parse(audit.NewValuesJson);
        var context = values.RootElement.GetProperty("context");
        Assert.False(values.RootElement.GetProperty("snapshot").GetProperty("Paused").GetBoolean());
        Assert.Equal(1, context.GetProperty("AffectedWorkCount").GetInt32());
        Assert.Equal(5, context.GetProperty("RetainedWorkCount").GetInt32());
        Assert.Contains("flujos", (await db.ExecutionQueueItemLogs.SingleAsync(x => x.ExecutionQueueItemId == model.Id)).DetailsJson);
        flows[1].Status = "Approved"; task.ApprovalCount = 1; await db.SaveChangesAsync();
        await queue.ResumeGlobalAsync("Continuar después de las aprobaciones");
        Assert.Equal(ExecutionQueueStatuses.Queued, model.Status); Assert.Equal(ExecutionQueueStatuses.Queued, access.Status);
        Assert.Equal(ExecutionQueueStatuses.Paused, historical.Status); Assert.Equal(ExecutionQueueStatuses.Paused, invalid.Status);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PauseAndResumeAcrossTheWorkerAcknowledgmentPreserveOwnershipCheckpointAndRealFailures()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using (var initialize = fixture.CreateContext()) await Service(initialize).GetSettingsAsync();
        foreach (var outcome in new[] { "SinReconocer", "ReconocidaAntes", "ReconocidaDespués", "FalloTécnico", "Cancelación" })
        {
            var lease = DateTimeOffset.UtcNow.AddMinutes(10);
            long id;
            await using (var seed = fixture.CreateContext())
            {
                var item = new ExecutionQueueItem { JobType = "Test.GlobalControl", QueueName = ExecutionQueueNames.Default,
                    Status = ExecutionQueueStatuses.Running, LockedByWorkerName = "worker-control", LockedUntil = lease, Attempts = 1, MaxAttempts = 1,
                    ResultJson = "{\"workerCheckpointToken\":\"checkpoint-control\"}" };
                seed.Add(item); await seed.SaveChangesAsync(); id = item.Id;
                await Service(seed).PauseGlobalAsync("Interrupción de prueba");
            }
            CompleteExecutionQueueItemRequest completion;
            await using (var worker = fixture.CreateContext())
            {
                var item = (await new ExecutionQueueService(worker).GetByInternalIdAsync(id))!;
                var dispatcher = new ExecutionQueueJobDispatcher([], new ExecutionFailureClassifier(), NullLogger<ExecutionQueueJobDispatcher>.Instance);
                // Dispatcher real reconoce el control leyendo la fila SQL, antes de resolver un handler.
                completion = await dispatcher.ProcessAsync(item, new SqlPauseRuntime(fixture, id), default);
                Assert.Equal("EXECUTION_CONTROL_REQUESTED", completion.ErrorCode);
                if (outcome == "ReconocidaAntes")
                    Assert.Equal(ExecutionQueueStatuses.Paused, (await new ExecutionQueueService(worker)
                        .CompleteOwnedByInternalIdAsync(id, "worker-control", completion))!.Status);
            }
            await using (var controls = fixture.CreateContext())
            {
                await Service(controls).ResumeGlobalAsync("Retirar la pausa");
                var current = await controls.ExecutionQueueItems.SingleAsync(x => x.Id == id);
                Assert.False(current.PauseRequested); Assert.Equal(1, current.Attempts);
                Assert.Equal(outcome == "ReconocidaAntes" ? 2 : 1, current.MaxAttempts);
                if (outcome == "ReconocidaAntes")
                { Assert.Equal(ExecutionQueueStatuses.Queued, current.Status); Assert.Null(current.LockedUntil); continue; }
                Assert.Equal(ExecutionQueueStatuses.Running, current.Status);
                Assert.Equal("worker-control", current.LockedByWorkerName); Assert.Equal(lease, current.LockedUntil);
                if (outcome == "Cancelación") { current.CancelRequested = true; await controls.SaveChangesAsync(); }
            }
            await using (var worker = fixture.CreateContext())
            {
                if (outcome == "SinReconocer") completion = new(true, "{}");
                if (outcome == "FalloTécnico") completion = new(false, "{}", "Fallo real de prueba", ErrorCode: "TEST_TECHNICAL_FAILURE");
                var closed = (await new ExecutionQueueService(worker).CompleteOwnedByInternalIdAsync(id, "worker-control", completion))!;
                Assert.Equal(outcome switch { "SinReconocer" => ExecutionQueueStatuses.Completed, "FalloTécnico" => ExecutionQueueStatuses.Failed,
                    "Cancelación" => ExecutionQueueStatuses.Cancelled, _ => ExecutionQueueStatuses.Queued }, closed.Status);
                Assert.Contains("checkpoint-control", closed.ResultJson); Assert.Null(closed.LockedUntil);
                Assert.Equal(1, closed.Attempts);
                Assert.Equal(outcome == "ReconocidaDespués" ? 2 : 1, closed.MaxAttempts);
                if (outcome == "ReconocidaDespués") { Assert.Empty(closed.ErrorMessage); Assert.Null(closed.FinishedAt); }
            }
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task WithdrawnControlPreservesExternalOutcomeAndContinuesOnlyBeforeMutation()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        foreach (var phase in new[] { "Verificado", "Escritura", "Desconocido", "AntesDePlataforma" })
        {
            var verified = phase == "Verificado"; var beforeMutation = phase == "AntesDePlataforma";
            var task = new AccessRemediationTask { TaskNumber = "RMD-CONTROL-" + phase,
                Status = verified ? AccessRemediationStatuses.Verified : beforeMutation ? AccessRemediationStatuses.PendingExecution : AccessRemediationStatuses.Failed,
                IsDryRunOnly = false, ResultSummary = verified ? "{\"status\":\"Verified\"}" : beforeMutation
                    ? "{\"externalMutationStarted\":false}" : phase == "Desconocido" ? "{}" : "{\"externalMutationStarted\":true,\"phase\":\"Escritura\"}" };
            db.Add(task); await db.SaveChangesAsync();
            var item = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessRemediationExecution, EntityType = nameof(AccessRemediationTask),
                EntityId = task.Id, Status = ExecutionQueueStatuses.Running, LockedByWorkerName = "worker-external-control",
                LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10), Attempts = 1 };
            db.Add(item); await db.SaveChangesAsync();
            var closed = await new ExecutionQueueService(db).CompleteOwnedByInternalIdAsync(item.Id, "worker-external-control",
                new(false, "{}", "Pausa reconocida", ErrorCode: "EXECUTION_CONTROL_REQUESTED"));
            Assert.Equal(verified ? ExecutionQueueStatuses.Completed : beforeMutation ? ExecutionQueueStatuses.Queued : ExecutionQueueStatuses.Failed, closed!.Status);
            if (verified) Assert.Contains("Verified", closed.ResultJson);
            if (phase == "Escritura") Assert.Contains("externalMutationStarted", closed.ResultJson);
            Assert.Equal(verified ? AccessRemediationStatuses.Verified : beforeMutation ? AccessRemediationStatuses.PendingExecution : AccessRemediationStatuses.Failed, task.Status);
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task GlobalPauseIncludesWorkBeyondTheFirstFiveHundredAndSynchronizesItsModelSnapshot()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var queue = Service(db); await queue.GetSettingsAsync();
        db.AddRange(Enumerable.Range(0, 500).Select(_ => new ExecutionQueueItem { JobType = "Test.GlobalControl", Status = ExecutionQueueStatuses.Queued }));
        await db.SaveChangesAsync();
        var last = new ExecutionQueueItem { JobType = "Test.GlobalControl", Status = ExecutionQueueStatuses.Queued };
        db.Add(last); await db.SaveChangesAsync();
        var snapshot = new AccessChangeEntitySnapshot { ExecutionQueueItemId = last.Id, EntityType = "Test", Status = AccessChangeSnapshotStatuses.PendingExecution };
        db.Add(snapshot); await db.SaveChangesAsync();
        await queue.PauseGlobalAsync("Pausar todos los trabajos");
        Assert.Equal(501, await db.ExecutionQueueItems.CountAsync(x => x.PauseRequested && x.Status == ExecutionQueueStatuses.Paused));
        Assert.Equal(AccessChangeSnapshotStatuses.Paused, snapshot.Status);
        using var values = JsonDocument.Parse((await db.AuditLogs.OrderBy(x => x.Id).LastAsync()).NewValuesJson);
        Assert.True(values.RootElement.GetProperty("snapshot").GetProperty("Paused").GetBoolean());
        Assert.Equal(501, values.RootElement.GetProperty("context").GetProperty("AffectedWorkCount").GetInt32());
    }

    private static ExecutionQueueItem Paused(string jobType) => new() { JobType = jobType, QueueName = ExecutionQueueNames.Default,
        Status = ExecutionQueueStatuses.Paused, PauseRequested = true, PauseReason = "Pausa global: Prueba", PayloadJson = "{\"requiredApprovalCount\":0}" };

    private static ExecutionQueueService Service(SataxisDbContext db) => new(db, PartialUpdateSqlFixture.CurrentUser(), PartialUpdateSqlFixture.Audit(db));

    private sealed class SqlPauseRuntime(PartialUpdateSqlFixture fixture, long id) : IExecutionQueueJobRuntime
    {
        public CancellationToken Token => CancellationToken.None;
        public Task UpdateProgressAsync(int? percent, long? current, long? total, string message, CancellationToken cancellationToken,
            string? checkpointToken = null) => Task.CompletedTask;
        public async Task EnsureCanContinueAsync(CancellationToken cancellationToken)
        {
            await using var db = fixture.CreateContext();
            var item = await db.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.Id == id, cancellationToken);
            if (item.PauseRequested) throw new ExecutionQueueControlRequestedException(item.PauseReason, false);
        }
    }
}
