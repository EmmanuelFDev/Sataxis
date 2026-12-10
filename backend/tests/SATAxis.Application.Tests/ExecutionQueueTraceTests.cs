using System.Text.Json;
using System.Reflection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using SATAxis.Api.Controllers;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Migrations;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class ExecutionQueueTraceTests
{
    [Fact]
    public void ChildSummaryReplacesFailedAttemptsWithTheirDetachedRetries()
    {
        var failedAttemptId = 10L;
        var rows = new[]
        {
            new ExecutionQueueDescendantRow(failedAttemptId, 1, Guid.NewGuid(), ExecutionQueueStatuses.Failed, 1),
            new ExecutionQueueDescendantRow(20, failedAttemptId, Guid.NewGuid(), ExecutionQueueStatuses.Completed, 1, true),
            new ExecutionQueueDescendantRow(30, 1, Guid.NewGuid(), ExecutionQueueStatuses.Failed, 1),
        };

        var history = ExecutionQueueDescendantQuery.HistoricalFailureIds(1, rows, new HashSet<long>());
        var summary = Assert.IsType<ExecutionQueueChildSummaryDto>(ExecutionQueueDescendantQuery.Summary(rows, history));

        Assert.Equal(2, summary.Total);
        Assert.Equal(1, summary.Completed);
        Assert.Equal(1, summary.Failed);
        Assert.Equal(1, summary.FailedRequiringAttention);
        Assert.Equal(1, summary.HistoricalFailed);
    }

    [Fact]
    public void BulkAccessDispatchEndpointUsesThePublicApplyRoute()
    {
        var method = typeof(AccessRemediationTasksController).GetMethod(
            nameof(AccessRemediationTasksController.Apply));

        Assert.NotNull(method);
        Assert.Equal("apply", method!.GetCustomAttribute<HttpPostAttribute>()?.Template);
    }

    [Fact]
    public async Task BulkAccessDispatchQueuesEveryEligibleTaskWithItsOwnTrace()
    {
        await using var db = CreateDatabase();
        var first = EligibleBulkTask("LOTE-1");
        var second = EligibleBulkTask("LOTE-2");
        db.AccessRemediationTasks.AddRange(first, second);
        await db.SaveChangesAsync();
        var audit = new CapturingAuditWriter();
        var service = new AccessRemediationTaskService(
            db, audit, null!, await ChangeTaskTestActor.CreateAsync(db), new ExecutionQueueService(db));

        var result = await service.ApplyAsync(new ApplyAccessRemediationTasksRequest(
            new[] { first.PublicId, second.PublicId }, "Se habilitó la ventana de cambios"));

        Assert.Equal(2, result.QueuedCount);
        Assert.Equal(2, result.Items.Count);
        Assert.All(result.Items, item => Assert.Equal(ExecutionQueueTypes.AccessRemediationExecution, item.JobType));
        Assert.Equal(2, await db.ExecutionQueueItems.CountAsync(item =>
            item.EntityType == nameof(AccessRemediationTask)));
        Assert.All(await db.AccessRemediationTasks.ToListAsync(), task =>
        {
            Assert.Equal(AccessRemediationStatuses.PendingExecution, task.Status);
            Assert.Equal("Motivo persistido y aprobado", task.Justification);
        });
        Assert.All(await db.ExecutionQueueItems.ToListAsync(), item =>
        {
            using var payload = JsonDocument.Parse(item.PayloadJson);
            Assert.Equal("Se habilitó la ventana de cambios", payload.RootElement.GetProperty("dispatchReason").GetString());
        });
        Assert.Equal(2, audit.Reasons.Count);
        Assert.All(audit.Reasons, value => Assert.Equal("Se habilitó la ventana de cambios", value));
        Assert.Equal(new[] { false, false }, audit.RequiredFlags);
    }

    [Theory, InlineData("Required", null, false), InlineData("Required", "Ventana autorizada", true),
     InlineData("Optional", null, true), InlineData("Hidden", "Texto de integración", true)]
    public async Task DispatchUsesGeneralReasonModeWithoutChangingTheOriginal(string mode, string? reason, bool allowed)
    {
        await using var db = CreateDatabase();
        db.SystemParameters.Add(new SystemParameter { Key = GovernanceParameterKeys.OperationReasonMode, Value = mode });
        var task = EligibleBulkTask("MOTIVO-DESPACHO"); db.AccessRemediationTasks.Add(task); await db.SaveChangesAsync();
        var audit = new CapturingAuditWriter();
        var service = new AccessRemediationTaskService(db, audit, null!, await ChangeTaskTestActor.CreateAsync(db), new ExecutionQueueService(db));
        if (!allowed)
        {
            await Assert.ThrowsAsync<System.ComponentModel.DataAnnotations.ValidationException>(() =>
                service.QueueAsync(task.PublicId, new(reason)));
            Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
            Assert.Equal(AccessRemediationStatuses.Approved, task.Status);
            return;
        }
        await service.QueueAsync(task.PublicId, new(reason));
        Assert.Equal("Motivo persistido y aprobado", task.Justification);
        using var payload = JsonDocument.Parse((await db.ExecutionQueueItems.SingleAsync()).PayloadJson);
        Assert.Equal(reason, payload.RootElement.GetProperty("dispatchReason").GetString());
        Assert.Equal(reason ?? string.Empty, Assert.Single(audit.Reasons));
        Assert.Equal(mode == "Required", Assert.Single(audit.RequiredFlags));
    }

    [Theory, InlineData(false), InlineData(true)]
    public async Task DispatchRejectsAnOversizedReasonBeforeEnqueue(bool bulk)
    {
        await using var db = CreateDatabase();
        var task = EligibleBulkTask("MOTIVO-LARGO"); db.AccessRemediationTasks.Add(task); await db.SaveChangesAsync();
        var service = new AccessRemediationTaskService(db, new NullAuditWriter(), null!, await ChangeTaskTestActor.CreateAsync(db), new ExecutionQueueService(db));
        var reason = new string('x', 4001);
        if (bulk)
            await Assert.ThrowsAsync<System.ComponentModel.DataAnnotations.ValidationException>(() => service.ApplyAsync(new([task.PublicId], reason)));
        else
            await Assert.ThrowsAsync<System.ComponentModel.DataAnnotations.ValidationException>(() => service.QueueAsync(task.PublicId, new(reason)));
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
        Assert.Equal("Motivo persistido y aprobado", task.Justification);
    }

    [Fact]
    public async Task BulkAccessDispatchRejectsTheWholeSelectionBeforeQueueingAnyInvalidTask()
    {
        await using var db = CreateDatabase();
        var eligible = EligibleBulkTask("LOTE-VALIDO");
        var missingJustification = EligibleBulkTask("LOTE-INVALIDO");
        missingJustification.RequiresJustification = true;
        missingJustification.Justification = string.Empty;
        db.AccessRemediationTasks.AddRange(eligible, missingJustification);
        await db.SaveChangesAsync();
        var service = new AccessRemediationTaskService(
            db, new NullAuditWriter(), null!, await ChangeTaskTestActor.CreateAsync(db), new ExecutionQueueService(db));

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => service.ApplyAsync(
            new ApplyAccessRemediationTasksRequest(new[] { eligible.PublicId, missingJustification.PublicId })));

        Assert.Contains(missingJustification.TaskNumber, exception.Message, StringComparison.Ordinal);
        Assert.Empty(await db.ExecutionQueueItems.ToListAsync());
        Assert.All(await db.AccessRemediationTasks.ToListAsync(), task =>
            Assert.Equal(AccessRemediationStatuses.Approved, task.Status));
    }

    [Theory, InlineData(false), InlineData(true)]
    public async Task ManualAccessDispatchAndRetryRequireTheirOwnPermission(bool retryOnly)
    {
        await using var db = CreateDatabase();
        var initial = EligibleBulkTask("DESPACHO-INICIAL");
        var retry = EligibleBulkTask("REINTENTO");
        retry.Status = AccessRemediationStatuses.Failed;
        retry.ResultSummary = "{\"phase\":\"AntesDePlataforma\"}";
        db.AccessRemediationTasks.AddRange(initial, retry);
        await db.SaveChangesAsync();
        var actor = await ChangeTaskTestActor.CreateAsync(db, dispatch: !retryOnly, retryDispatch: retryOnly);
        var service = new AccessRemediationTaskService(db, new NullAuditWriter(), null!, actor, new ExecutionQueueService(db));
        var allowed = retryOnly ? retry : initial;
        var denied = retryOnly ? initial : retry;

        Assert.True((await service.GetOperationalAsync(allowed.PublicId))!.ActionCapabilities!.CanQueue.Allowed);
        Assert.False((await service.GetOperationalAsync(denied.PublicId))!.ActionCapabilities!.CanQueue.Allowed);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.QueueAsync(denied.PublicId, new()));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.ApplyAsync(new([allowed.PublicId, denied.PublicId])));
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
        Assert.NotNull(await service.QueueAsync(allowed.PublicId, new()));
        Assert.Single(await db.ExecutionQueueItems.ToArrayAsync());
    }

    [Theory]
    [InlineData("{}", false, false)]
    [InlineData("{\"externalMutationStarted\":true}", false, false)]
    [InlineData("{\"phase\":\"AntesDePlataforma\"}", false, true)]
    [InlineData("{}", true, true)]
    public async Task ManualResubmissionPreservesFailedHistoryUnlessRetryIsSafe(string result, bool dryRun, bool allowed)
    {
        await using var db = CreateDatabase();
        var task = new AccessRemediationTask { TaskNumber = "REENVIO", TechnicalPermissionId = 1,
            IsAutomatic = true, IsDryRunOnly = dryRun, Status = AccessRemediationStatuses.Failed,
            ResultSummary = result, ErrorMessage = "Fallo histórico", Justification = "Motivo original",
            WorkerDispatchMetadataJson = WorkerDispatchMetadata.Serialize(WorkerDispatchMetadata.Create(
                WorkerDispatchGroups.TechnicalAccessChange, WorkerDispatchModes.AutomaticAfterApproval,
                WorkerDispatchStatuses.Queued, "", "", 0, 0)) };
        db.AccessRemediationTasks.Add(task);
        await db.SaveChangesAsync();
        var service = new AccessRemediationTaskService(db, new NullAuditWriter(), null!, await ChangeTaskTestActor.CreateAsync(db), new ExecutionQueueService(db));
        var row = (await service.GetOperationalAsync(task.PublicId))!;
        Assert.Equal(!allowed, row.RetryBlockReason is not null);
        if (allowed)
        {
            Assert.NotNull(await service.QueueAsync(task.PublicId, new QueueAccessRemediationRequest("Reintento controlado")));
            Assert.Equal(AccessRemediationStatuses.PendingExecution, task.Status);
            var job = Assert.Single(await db.ExecutionQueueItems.ToListAsync());
            Assert.Null(job.ParentExecutionQueueItemId); // Un reenvío manual no inventa un padre histórico.
            Assert.Equal(task.Id, job.EntityId);
            Assert.Contains("\"manualRetry\":true", job.PayloadJson);
            using (var payload = JsonDocument.Parse(job.PayloadJson))
                Assert.Equal("Reintento controlado", payload.RootElement.GetProperty("dispatchReason").GetString());
            Assert.Equal("Motivo original", task.Justification);
            Assert.Equal(WorkerDispatchModes.Manual, WorkerDispatchMetadata.Read(task.WorkerDispatchMetadataJson)!.Mode);
            Assert.Equal(result, task.ResultSummary);
            Assert.Empty(await db.Set<AccessRemediationTaskOrigin>().ToListAsync());
        }
        else
        {
            var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => service.QueueAsync(
                task.PublicId, new QueueAccessRemediationRequest("Reintento controlado")));
            Assert.Equal(row.RetryBlockReason, exception.Message);
            db.ChangeTracker.Clear();
            var stored = await db.AccessRemediationTasks.SingleAsync();
            Assert.Equal(AccessRemediationStatuses.Failed, stored.Status);
            Assert.Equal(result, stored.ResultSummary);
            Assert.Equal("Fallo histórico", stored.ErrorMessage);
            Assert.Equal("Motivo original", stored.Justification);
            Assert.Empty(await db.ExecutionQueueItems.ToListAsync());
        }
    }

    private static AccessRemediationTask EligibleBulkTask(string taskNumber) => new()
    {
        TaskNumber = taskNumber,
        TechnicalPermissionId = 1,
        RemediationType = "GovernedPermissionGrant",
        Status = AccessRemediationStatuses.Approved,
        IsAutomatic = true,
        RequiredApprovalCount = 1,
        ApprovalCount = 1,
        RequiresJustification = true,
        Justification = "Motivo persistido y aprobado"
    };

    [Fact]
    public async Task AutomaticDispatchKeepsTheActualParentWhenTheTaskIsReused()
    {
        await using var db = CreateDatabase();
        var first = new ExecutionQueueItem { CorrelationId = "Primer cambio" };
        var second = new ExecutionQueueItem { CorrelationId = "Segundo cambio" };
        db.ExecutionQueueItems.AddRange(first, second);
        var task = new AccessRemediationTask { TaskNumber = "TRAZA-AUTO", TechnicalPermissionId = 1,
            IsAutomatic = true, IsDryRunOnly = false, Status = AccessRemediationStatuses.PendingExecution,
            WorkerDispatchMetadataJson = WorkerDispatchMetadata.Serialize(WorkerDispatchMetadata.Create(
                WorkerDispatchGroups.TechnicalAccessChange, WorkerDispatchModes.AutomaticAfterApproval,
                WorkerDispatchStatuses.PendingApproval, "", "", 0, 0)) };
        db.AccessRemediationTasks.Add(task);
        await db.SaveChangesAsync();
        var dispatcher = new AutomaticAccessRemediationDispatcher(db, new NullAuditWriter(), new ExecutionQueueService(db));
        Assert.True(await dispatcher.TryQueueAsync(task, "Prueba", default, originExecutionQueueItemId: first.Id));
        Assert.False(await dispatcher.TryQueueAsync(task, "Prueba", default, originExecutionQueueItemId: second.Id));
        var job = Assert.Single(await db.ExecutionQueueItems.Where(x => x.EntityId == task.Id
            && x.EntityType == nameof(AccessRemediationTask)).ToListAsync());
        Assert.Equal(first.Id, job.ParentExecutionQueueItemId);
        Assert.Equal(first.CorrelationId, job.CorrelationId);
    }

    [Fact]
    public async Task SharedTasksAreCountedOnceAndIdentityIsNotAccessVerification()
    {
        await using var db = CreateDatabase();
        var first = new ExecutionQueueItem { JobType = "Cambio de modelo", Status = "Completed" };
        var second = new ExecutionQueueItem { JobType = "Otro cambio" };
        db.ExecutionQueueItems.AddRange(first, second);
        var access = new AccessRemediationTask { TaskNumber = "ACC-1", PersonId = 1, TechnicalPermissionId = 1,
            RemediationType = "GovernedPermissionGrant", Status = "Failed" };
        var identity = new AccessRemediationTask { TaskNumber = "ID-1", PersonId = 1,
            RemediationType = "GovernedAccountResolveOrLink", Status = "Verified" };
        db.AccessRemediationTasks.AddRange(access, identity);
        await db.SaveChangesAsync();
        db.Set<AccessRemediationTaskOrigin>().AddRange(
            new() { ExecutionQueueItemId = first.Id, AccessRemediationTaskId = access.Id },
            new() { ExecutionQueueItemId = second.Id, AccessRemediationTaskId = access.Id },
            new() { ExecutionQueueItemId = first.Id, AccessRemediationTaskId = identity.Id });
        var child = new ExecutionQueueItem { EntityType = nameof(AccessRemediationTask), EntityId = access.Id,
            ParentExecutionQueueItemId = first.Id, Status = "Failed" };
        var manual = new ExecutionQueueItem { EntityType = nameof(AccessRemediationTask), EntityId = access.Id,
            Status = "Queued" };
        db.ExecutionQueueItems.AddRange(child, manual);
        await db.SaveChangesAsync();
        var service = new ExecutionQueueTraceService(db);
        var result = Assert.IsType<ExecutionQueueTracePage>(await service.GetAsync(first.PublicId));
        Assert.True(result.Summary.HasRecordedAssociations);
        Assert.Equal("Completed", result.QueueStatus);
        Assert.Equal(1, result.Summary.Persons);
        Assert.Equal(2, result.Summary.TaskCount);
        Assert.Equal(1, result.Summary.AccessTaskStatuses["Failed"]);
        Assert.Equal(1, result.Summary.IdentityTaskStatuses["Verified"]);
        Assert.Equal(2, result.Summary.JobCount);
        Assert.Equal(1, result.Summary.OriginCount);
        var jobs = (await service.GetAsync(first.PublicId, "jobs"))!;
        Assert.Equal("Trabajo derivado", jobs.Relations.Items.Single(x => x.Id == child.PublicId).Relationship);
        Assert.Equal("Trabajo de una operación asociada", jobs.Relations.Items.Single(x => x.Id == manual.PublicId).Relationship);
        var childTrace = (await service.GetAsync(child.PublicId, "origins"))!;
        Assert.Equal(first.PublicId, childTrace.ParentQueueItemId);
        Assert.Equal(2, childTrace.Relations.Total);
        Assert.Equal(1, childTrace.Summary.JobCount); // No se incluye a sí mismo.
        Assert.Null(manual.ParentExecutionQueueItemId);
        var serialized = JsonSerializer.Serialize(result);
        Assert.DoesNotContain("Internal", serialized);
        Assert.DoesNotContain("AccessRemediationTaskId", serialized);
    }

    [Fact]
    public async Task TracePaginatesAllRelationsAndDoesNotInferHistoricalOrigins()
    {
        await using var db = CreateDatabase();
        var root = new ExecutionQueueItem { Status = "Completed", CorrelationId = "Compartida" };
        var historical = new ExecutionQueueItem { Status = "Completed", CorrelationId = root.CorrelationId };
        db.ExecutionQueueItems.AddRange(root, historical);
        var tasks = Enumerable.Range(1, 53).Select(i => new AccessRemediationTask
        { TaskNumber = $"T-{i}", PersonId = i, TechnicalPermissionId = 1, Status = i == 53 ? "Verified" : "Failed" }).ToArray();
        db.AccessRemediationTasks.AddRange(tasks);
        await db.SaveChangesAsync();
        db.Set<AccessRemediationTaskOrigin>().AddRange(tasks.Select(x => new AccessRemediationTaskOrigin
        { ExecutionQueueItemId = root.Id, AccessRemediationTaskId = x.Id }));
        await db.SaveChangesAsync();
        var service = new ExecutionQueueTraceService(db);
        var last = (await service.GetAsync(root.PublicId, page: 99, pageSize: 20))!;
        Assert.Equal(3, last.Relations.Page);
        Assert.Equal(53, last.Relations.Total);
        Assert.Equal(13, last.Relations.Items.Count);
        Assert.Equal(tasks[40].PublicId, last.Relations.Items[0].Id);
        Assert.Equal(52, last.Summary.AccessTaskStatuses["Failed"]);
        var unknown = (await service.GetAsync(historical.PublicId))!;
        Assert.False(unknown.Summary.HasRecordedAssociations);
        Assert.Empty(unknown.Relations.Items);
        Assert.Equal(0, unknown.Summary.Persons);
        Assert.Null(await service.GetAsync(Guid.NewGuid()));
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.GetAsync(root.PublicId, "invalid"));
    }

    [Fact]
    public async Task FailureSummaryShowsLeafCausesWithoutDuplicatingPropagatedParents()
    {
        await using var db = CreateDatabase();
        var root = new ExecutionQueueItem { JobType = "Cambio de modelo", Status = ExecutionQueueStatuses.Completed };
        db.ExecutionQueueItems.Add(root);
        await db.SaveChangesAsync();
        var person = new Person { FirstName = "Ana", LastName = "Búsqueda", EmployeeNumber = "BUS-001" };
        db.Persons.Add(person);
        await db.SaveChangesAsync();
        var propagated = new ExecutionQueueItem
        {
            ParentExecutionQueueItemId = root.Id,
            JobType = "Orquestación derivada",
            Status = ExecutionQueueStatuses.Failed,
            ErrorMessage = "Un trabajo derivado terminó con error."
        };
        db.ExecutionQueueItems.Add(propagated);
        await db.SaveChangesAsync();
        var leaf = new ExecutionQueueItem
        {
            ParentExecutionQueueItemId = propagated.Id,
            JobType = "Aplicación de acceso",
            EntityType = nameof(Person),
            EntityId = person.Id,
            Status = ExecutionQueueStatuses.Failed,
            ErrorMessage = "La cuenta externa no existe.",
            CorrelationId = "corr-hoja"
        };
        var independent = new ExecutionQueueItem
        {
            ParentExecutionQueueItemId = root.Id,
            JobType = "Aplicación independiente",
            Status = ExecutionQueueStatuses.Failed,
            ErrorMessage = "La plataforma no respondió."
        };
        db.ExecutionQueueItems.AddRange(leaf, independent);
        await db.SaveChangesAsync();

        var result = Assert.IsType<ExecutionQueueFailurePage>(
            await new ExecutionQueueTraceService(db).GetFailuresAsync(root.PublicId));

        Assert.Equal(3, result.AffectedCount);
        Assert.Equal(2, result.CurrentFailureCount);
        Assert.Equal(0, result.HistoricalFailureCount);
        Assert.Equal(2, result.Items.Total);
        Assert.DoesNotContain(result.Items.Items, item => item.Id == propagated.PublicId);
        Assert.Contains(result.Items.Items, item => item.Id == leaf.PublicId
            && item.Message == "La cuenta externa no existe."
            && item.CorrelationId == "corr-hoja");
        Assert.Equal(2, result.Causes.Count);

        var filtered = Assert.IsType<ExecutionQueueFailurePage>(
            await new ExecutionQueueTraceService(db).GetFailuresAsync(root.PublicId, search: "PLATAFORMA"));
        var filteredItem = Assert.Single(filtered.Items.Items);
        Assert.Equal(independent.PublicId, filteredItem.Id);
        Assert.Equal(1, filtered.Items.Total);

        foreach (var search in new[] { "ana busqueda", "bus-001", "cuenta externa", "CORR-HOJA" })
        {
            var match = Assert.IsType<ExecutionQueueFailurePage>(
                await new ExecutionQueueTraceService(db).GetFailuresAsync(root.PublicId, search: search));
            Assert.Equal(leaf.PublicId, Assert.Single(match.Items.Items).Id);
        }
    }

    [Fact]
    public async Task FailureSummarySeparatesAReplacedFailedAttemptFromTheCurrentResult()
    {
        await using var db = CreateDatabase();
        var root = new ExecutionQueueItem { JobType = "Cambio de modelo", Status = ExecutionQueueStatuses.Completed };
        var task = new AccessRemediationTask
        {
            TaskNumber = "ACC-HISTORICO",
            RemediationType = "GovernedPermissionGrant",
            Status = AccessRemediationStatuses.Verified
        };
        db.AddRange(root, task);
        await db.SaveChangesAsync();
        db.Set<AccessRemediationTaskOrigin>().Add(new()
        {
            ExecutionQueueItemId = root.Id,
            AccessRemediationTaskId = task.Id
        });
        var failedAttempt = new ExecutionQueueItem
        {
            ParentExecutionQueueItemId = root.Id,
            EntityType = nameof(AccessRemediationTask),
            EntityId = task.Id,
            JobType = ExecutionQueueTypes.AccessRemediationExecution,
            Status = ExecutionQueueStatuses.Failed,
            ErrorMessage = "Fallo del intento anterior."
        };
        db.ExecutionQueueItems.Add(failedAttempt);
        await db.SaveChangesAsync();
        var successfulRetry = new ExecutionQueueItem
        {
            EntityType = nameof(AccessRemediationTask),
            EntityId = task.Id,
            JobType = ExecutionQueueTypes.AccessRemediationExecution,
            Status = ExecutionQueueStatuses.Completed
        };
        db.ExecutionQueueItems.Add(successfulRetry);
        await db.SaveChangesAsync();

        var service = new ExecutionQueueTraceService(db);
        var current = Assert.IsType<ExecutionQueueFailurePage>(
            await service.GetFailuresAsync(root.PublicId));
        Assert.Equal(0, current.CurrentFailureCount);
        Assert.Equal(1, current.HistoricalFailureCount);
        Assert.Empty(current.Items.Items);

        var withHistory = Assert.IsType<ExecutionQueueFailurePage>(
            await service.GetFailuresAsync(root.PublicId, includeHistorical: true));
        var historical = Assert.Single(withHistory.Items.Items);
        Assert.Equal(failedAttempt.PublicId, historical.Id);
        Assert.True(historical.IsHistoricalAttempt);
        Assert.Null(historical.ActionCapabilities);
    }

    [Fact]
    public async Task ClosedFailuresRemainInHistoryAndReappearWhenTheirOutcomeChanges()
    {
        await using var db = CreateDatabase();
        var root = new ExecutionQueueItem { Status = ExecutionQueueStatuses.Completed };
        db.Add(root);
        await db.SaveChangesAsync();
        var reviewed = new ExecutionQueueItem
        {
            ParentExecutionQueueItemId = root.Id, Status = ExecutionQueueStatuses.Failed,
            ErrorMessage = "La sincronización tiene consultas sin completar."
        };
        var outstanding = new ExecutionQueueItem
        {
            ParentExecutionQueueItemId = root.Id, Status = ExecutionQueueStatuses.Failed,
            ErrorMessage = "La consulta todavía requiere verificación."
        };
        db.AddRange(reviewed, outstanding);
        await db.SaveChangesAsync();

        var snapshot = Assert.Single(await GovernedOperationSummaryQuery.ForTasksAsync(db, [reviewed.Id], false, default));
        reviewed.ResultJson = AdministrativeClosureMetadata.Record(reviewed.ResultJson,
            new(1, reviewed.PublicId, Guid.NewGuid(), DateTimeOffset.UtcNow,
                "El cambio se verificó en una sincronización posterior.", snapshot.AdministrativeClosureScopeVersion, 1));
        await db.SaveChangesAsync();

        var service = new ExecutionQueueTraceService(db);
        var current = Assert.IsType<ExecutionQueueFailurePage>(await service.GetFailuresAsync(root.PublicId));
        Assert.Equal(1, current.AffectedCount);
        Assert.Equal(1, current.HistoricalFailureCount);
        Assert.Equal(1, current.ClosedFailureCount);
        Assert.Equal(outstanding.PublicId, Assert.Single(current.Items.Items).Id);
        var withHistory = (await service.GetFailuresAsync(root.PublicId, includeHistorical: true))!;
        var historical = withHistory.Items.Items.Single(item => item.Id == reviewed.PublicId);
        Assert.True(historical.IsHistoricalAttempt);
        Assert.True(historical.IsAdministrativelyClosed);
        Assert.Null(historical.ActionCapabilities);

        var queue = new ExecutionQueueService(db);
        var summary = (await queue.GetAsync(root.PublicId))!.ChildSummary!;
        Assert.Equal(2, summary.Failed);
        Assert.Equal(1, summary.FailedRequiringAttention);
        Assert.Equal(1, summary.HistoricalFailed);
        Assert.Equal(outstanding.PublicId, summary.FirstFailedChildPublicId);
        var pending = await TaskPendingOperationSummaryQuery.ModelAsync(db, [root.Id], default,
            new Dictionary<long, ExecutionQueueChildSummaryDto?> { [root.Id] = summary });
        Assert.Equal(1, Assert.Single(pending[root.Id]).ChildSummary.Failed);

        var trace = (await service.GetAsync(root.PublicId, "jobs", status: "HistoricalFailure"))!;
        Assert.True(Assert.Single(trace.Relations.Items).IsHistoricalFailure);
        Assert.Equal(1, trace.Summary.JobStatuses["HistoricalFailure"]);
        var active = (await service.GetAsync(root.PublicId, "jobs", status: ExecutionQueueStatuses.Failed))!;
        Assert.Equal(outstanding.PublicId, Assert.Single(active.Relations.Items).Id);

        reviewed.ErrorMessage = "Un intento posterior produjo un resultado diferente.";
        await db.SaveChangesAsync();
        var reopened = (await service.GetFailuresAsync(root.PublicId))!;
        Assert.Equal(2, reopened.AffectedCount);
        Assert.Equal(0, reopened.ClosedFailureCount);

        reviewed.ErrorMessage = "La sincronización tiene consultas sin completar.";
        var remaining = Assert.Single(await GovernedOperationSummaryQuery.ForTasksAsync(db, [outstanding.Id], false, default));
        outstanding.ResultJson = AdministrativeClosureMetadata.Record(outstanding.ResultJson,
            new(1, outstanding.PublicId, Guid.NewGuid(), DateTimeOffset.UtcNow,
                "Verificación finalizada.", remaining.AdministrativeClosureScopeVersion, 1));
        await db.SaveChangesAsync();
        var closed = (await queue.GetAsync(root.PublicId))!.ChildSummary!;
        Assert.Equal(2, closed.HistoricalFailed);
        Assert.Empty((await TaskPendingOperationSummaryQuery.ModelAsync(db, [root.Id], default,
            new Dictionary<long, ExecutionQueueChildSummaryDto?> { [root.Id] = closed }))[root.Id]);
    }

    [Fact]
    public async Task DerivedQueueInheritsItsActualOriginCorrelationAndRejectsMissingParent()
    {
        await using var db = CreateDatabase();
        var parent = new ExecutionQueueItem { CorrelationId = "Origen comprobado" };
        db.ExecutionQueueItems.Add(parent);
        await db.SaveChangesAsync();
        var service = new ExecutionQueueService(db);
        var child = await service.EnqueueAsync(new EnqueueExecutionRequest("TraceTest",
            InternalParentExecutionQueueItemId: parent.Id));
        Assert.Equal(parent.CorrelationId, child.CorrelationId);
        var stored = await db.ExecutionQueueItems.SingleAsync(x => x.Id == child.Id);
        Assert.Equal(parent.Id, stored.ParentExecutionQueueItemId);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.EnqueueAsync(
            new EnqueueExecutionRequest("TraceTest", InternalParentExecutionQueueItemId: long.MaxValue)));
    }

    [Fact]
    public void OriginCannotBeForgedThroughThePublicAccessRequest()
    {
        var request = JsonSerializer.Deserialize<AccessImpactRequest>(
            "{\"InternalOriginExecutionQueueItemId\":123}", new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.Null(request!.InternalOriginExecutionQueueItemId);
        Assert.DoesNotContain("InternalOriginExecutionQueueItemId",
            JsonSerializer.Serialize(new AccessImpactRequest(InternalOriginExecutionQueueItemId: 123)));
    }

    [Fact]
    public void InitialSchemaAndSnapshotPreserveUniqueOriginAndHistoricalForeignKeys()
    {
        var migration = new SchemaChange001();
        var table = Assert.Single(migration.UpOperations.OfType<CreateTableOperation>()
            .Where(x => x.Name == nameof(AccessRemediationTaskOrigin)));
        Assert.Equal(5, table.ForeignKeys.Count);
        Assert.All(table.ForeignKeys, key => Assert.Equal(ReferentialAction.NoAction, key.OnDelete));
        var unique = Assert.Single(migration.UpOperations.OfType<CreateIndexOperation>()
            .Where(x => x.Table == table.Name && x.IsUnique));
        Assert.Equal(new[] { "ExecutionQueueItemId", "AccessRemediationTaskId" }, unique.Columns);
        Assert.Equal("[IsDeleted] = 0", unique.Filter);
        Assert.Contains(migration.DownOperations.OfType<DropTableOperation>(), x => x.Name == table.Name);
        var snapshot = new SataxisDbContextModelSnapshot().Model.FindEntityType(typeof(AccessRemediationTaskOrigin).FullName!)!;
        Assert.Equal(5, snapshot.GetForeignKeys().Count());
        Assert.Equal(table.Columns.Select(x => x.Name).OrderBy(x => x), snapshot.GetProperties().Select(x => x.Name).OrderBy(x => x));
        using var db = CreateDatabase();
        var live = db.Model.FindEntityType(typeof(AccessRemediationTaskOrigin))!;
        Assert.Equal(snapshot.GetIndexes().Select(x => x.GetDatabaseName()).OrderBy(x => x),
            live.GetIndexes().Select(x => x.GetDatabaseName()).OrderBy(x => x));
    }

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public async Task BulkAccessDispatchRollsBackEveryQueueItemWhenALateAuditFailsOnSqlServer()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var first = EligibleBulkTask("LOTE-SQL-1");
        first.TechnicalPermissionId = null;
        var second = EligibleBulkTask("LOTE-SQL-2");
        second.TechnicalPermissionId = null;
        db.AccessRemediationTasks.AddRange(first, second);
        await db.SaveChangesAsync();
        var service = new AccessRemediationTaskService(
            db, new FailOnSecondAuditWriter(), null!, await ChangeTaskTestActor.CreateAsync(db), new ExecutionQueueService(db));

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ApplyAsync(
            new ApplyAccessRemediationTasksRequest(new[] { first.PublicId, second.PublicId })));

        db.ChangeTracker.Clear();
        Assert.Empty(await db.ExecutionQueueItems.ToListAsync());
        Assert.All(await db.AccessRemediationTasks.ToListAsync(), task =>
            Assert.Equal(AccessRemediationStatuses.Approved, task.Status));
    }

    private static SataxisDbContext CreateDatabase()
    {
        var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase("queue-trace-" + Guid.NewGuid().ToString("N"))
            .ConfigureWarnings(x => x.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options);
        db.Database.EnsureCreated();
        return db;
    }

    private sealed class NullAuditWriter : IAuditWriter
    {
        public Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId,
            object? oldValues = null, object? newValues = null, string result = "Success", string justification = "",
            CancellationToken cancellationToken = default, string? module = null, string? category = null,
            string? severity = null, string? eventType = null, string? message = null, string? errorCode = null,
            string? source = null, Guid? sysUserPublicIdOverride = null, string? usernameOverride = null)
            => Task.CompletedTask;
    }

    private sealed class CapturingAuditWriter : IAuditWriter
    {
        public List<string> Reasons { get; } = [];
        public List<bool> RequiredFlags { get; } = [];
        public Task WriteCapturedOperationReasonAsync(string action, string targetEntityType, Guid? targetEntityPublicId,
            object? oldValues = null, object? newValues = null, string justification = "", bool required = false,
            CancellationToken cancellationToken = default, string? module = null, string? category = null,
            string? severity = null, string? eventType = null, string? message = null)
        {
            Reasons.Add(justification);
            RequiredFlags.Add(required);
            return Task.CompletedTask;
        }
        public Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId,
            object? oldValues = null, object? newValues = null, string result = "Success", string justification = "",
            CancellationToken cancellationToken = default, string? module = null, string? category = null,
            string? severity = null, string? eventType = null, string? message = null, string? errorCode = null,
            string? source = null, Guid? sysUserPublicIdOverride = null, string? usernameOverride = null)
        { Reasons.Add(justification); return Task.CompletedTask; }
    }

    private sealed class FailOnSecondAuditWriter : IAuditWriter
    {
        private int _calls;

        public Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId,
            object? oldValues = null, object? newValues = null, string result = "Success", string justification = "",
            CancellationToken cancellationToken = default, string? module = null, string? category = null,
            string? severity = null, string? eventType = null, string? message = null, string? errorCode = null,
            string? source = null, Guid? sysUserPublicIdOverride = null, string? usernameOverride = null)
        {
            if (Interlocked.Increment(ref _calls) == 2)
                throw new InvalidOperationException("Fallo tardío de auditoría simulado.");
            return Task.CompletedTask;
        }
    }
}
