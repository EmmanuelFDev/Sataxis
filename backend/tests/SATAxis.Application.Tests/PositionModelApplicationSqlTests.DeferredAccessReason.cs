using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class PositionModelApplicationSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ManualExecutionCommentDoesNotReplaceMissingOperationReason()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (requester, _) = await ActorsAsync(db);
        var task = new AccessRemediationTask { TaskNumber = "MOTIVO-MANUAL",
            Status = AccessRemediationStatuses.Approved, RequiresJustification = true, IsAutomatic = false };
        db.Add(task); await db.SaveChangesAsync();
        var actor = new Actor(requester);
        var service = new AccessRemediationTaskService(db, new AuditWriter(db, actor, NullLogger<AuditWriter>.Instance), null!, actor);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => service.CompleteManualByInternalIdAsync(task.Id,
            new AccessRemediationManualCompletionRequest("Resultado", "Comentario de ejecución", "Evidencia")));
        Assert.Contains("comentario de ejecución es independiente", error.Message);
        Assert.Equal(string.Empty, task.Justification);
        Assert.Equal(AccessRemediationStatuses.Approved, task.Status);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task DerivedAccessReusesHumanReasonAndItsAuthorWithoutAnotherCapture()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (requester, approver) = await ActorsAsync(db);
        Assert.False(db.Database.HasPendingModelChanges());
        var reason = "La función de la persona cambió";
        var reasonContext = new OperationReasonContext("HumanCaptured", "Human", requester.PublicId,
            "Human", requester.PublicId, null, false);
        var origin = new ExecutionQueueItem { EntityType = nameof(Position), JobType = ExecutionQueueTypes.PositionModelApplication,
            OperationType = ExecutionOperationTypes.UpdateAttributes, RequestedBySysUserId = requester.Id,
            PayloadJson = JsonSerializer.Serialize(new { reason, reasonContext }), Status = ExecutionQueueStatuses.Completed };
        var levels = new List<ApprovalLevelDefinition> { new() { UserId = approver.PublicId } };
        var policy = new AccessGovernancePolicy { Code = "REUSO", Name = "Acceso aprobado", Status = "Active",
            RequiredApprovalCount = 1, ApprovalLevels = levels };
        db.AddRange(origin, policy); await db.SaveChangesAsync();
        var task = new AccessRemediationTask { TaskNumber = "MOTIVO-REUTILIZADO", Status = AccessRemediationStatuses.PendingApproval,
            GovernancePolicyIds = policy.PublicId.ToString(), EffectiveGovernancePolicyName = policy.Name,
            RequiredApprovalCount = 1, Justification = reason, ApprovalLevelsForNewWorkflow = levels,
            ApprovalOriginExecutionQueueItemId = origin.Id };
        db.Add(task); await db.SaveChangesAsync();
        Assert.Equal(AccessRemediationStatuses.PendingApproval, task.Status);
        Assert.Single(await db.ApprovalWorkflows.Where(x => x.SourceId == task.PublicId).ToArrayAsync());
        using var context = JsonDocument.Parse(task.OperationReasonContextJson);
        Assert.Equal("HumanReused", context.RootElement.GetProperty("origin").GetString());
        Assert.Equal(requester.PublicId, context.RootElement.GetProperty("authorUserId").GetGuid());
        Assert.Equal(origin.PublicId, context.RootElement.GetProperty("originTaskId").GetGuid());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PersonReconciliationRetainsTheModelRequestAuthor()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (requester, _) = await ActorsAsync(db);
        const string reason = "Restituir la función original";
        var context = new OperationReasonContext("HumanCaptured", "Human", requester.PublicId,
            "Human", requester.PublicId, null, false);
        var parent = new ExecutionQueueItem { EntityType = nameof(Position), JobType = ExecutionQueueTypes.PositionModelApplication,
            OperationType = ExecutionOperationTypes.UpdateAttributes, RequestedBySysUserId = requester.Id,
            PayloadJson = JsonSerializer.Serialize(new { reason, reasonContext = context }), Status = ExecutionQueueStatuses.Completed };
        db.Add(parent); await db.SaveChangesAsync();
        var inherited = OperationReasonContinuation.FromPayload(parent.PayloadJson, parent.PublicId)!;
        var child = new ExecutionQueueItem { EntityType = nameof(Person), JobType = ExecutionQueueTypes.AccessModelPersonReconciliation,
            ParentExecutionQueueItemId = parent.Id, PayloadJson = JsonSerializer.Serialize(new { Reason = inherited.Reason, reasonContext = inherited.Context }),
            Status = ExecutionQueueStatuses.Completed };
        db.Add(child); await db.SaveChangesAsync();
        var workerDetail = await NotificationContextQuery.ForExecutionAsync(db, child, "", default, includeTaskActors: true);
        Assert.Null(child.RequestedBySysUserId);
        Assert.Equal(requester.PublicId, workerDetail.TaskActors?.Requester?.UserId);
        Assert.Equal(requester.PublicId, workerDetail.TaskActors?.Initiator?.UserId);
        var derived = new AccessRemediationTask { TaskNumber = "PROCEDENCIA-DERIVADA", Justification = reason };
        db.Add(derived); await db.SaveChangesAsync();
        await SATAxis.Infrastructure.Operations.AccessRemediationTaskOriginRecorder.RecordAsync(db, derived, child.Id, default);
        using var saved = JsonDocument.Parse(derived.OperationReasonContextJson);
        Assert.Equal("HumanReused", saved.RootElement.GetProperty("origin").GetString());
        Assert.Equal(requester.PublicId, saved.RootElement.GetProperty("authorUserId").GetGuid());
        Assert.Equal(requester.PublicId, saved.RootElement.GetProperty("initiatorUserId").GetGuid());
        Assert.Equal(parent.PublicId, saved.RootElement.GetProperty("originTaskId").GetGuid());
        var detail = await SATAxis.Infrastructure.Operations.NotificationContextQuery.ForAccessAsync(db, derived, default);
        Assert.Equal(requester.Username, detail.OperationReasonAuthor);
        Assert.Equal(requester.Username, detail.OperationReasonInitiator);
        derived.OperationReasonContextJson = "{}";
        detail = await SATAxis.Infrastructure.Operations.NotificationContextQuery.ForAccessAsync(db, derived, default);
        Assert.Equal(requester.Username, detail.OperationReasonAuthor);
        Assert.Equal(requester.Username, detail.OperationReasonInitiator);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task DerivedAccessWaitsForHumanReasonAndStartsApprovalWithTheCurrentAssignee()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (requester, approver) = await ActorsAsync(db);
        var actor = new Actor(approver);
        var person = new Person { EmployeeNumber = "ORIGEN-MOTIVO", FirstName = "Ana", LastName = "Pérez", EmploymentStatus = "Active" };
        var successor = new SysUser { Username = "sucesor-motivo", IsActive = true, Email = "sucesor-motivo@example.invalid" };
        db.AddRange(person, successor); await db.SaveChangesAsync();
        var approverRole = await db.SysUserRoles.Where(link => link.SysUserId == approver.Id).Select(link => link.SysRoleId).SingleAsync();
        db.SysUserRoles.Add(new() { SysUserId = successor.Id, SysRoleId = approverRole });
        requester.PersonId = person.Id;
        var origin = new ExecutionQueueItem { EntityType = nameof(Position), JobType = ExecutionQueueTypes.PositionModelApplication,
            OperationType = ExecutionOperationTypes.UpdateAttributes, RequestedBySysUserId = requester.Id,
            PayloadJson = "{\"reason\":null}", Status = ExecutionQueueStatuses.Completed };
        var levels = new List<ApprovalLevelDefinition> { new() { UserId = approver.PublicId } };
        var policy = new AccessGovernancePolicy { Code = "MOTIVO", Name = "Acceso aprobado", Status = "Active",
            RequiredApprovalCount = 1, ApprovalLevels = levels };
        db.AddRange(origin, policy); await db.SaveChangesAsync();
        var task = new AccessRemediationTask { TaskNumber = "MOTIVO-PENDIENTE", Status = AccessRemediationStatuses.PendingApproval,
            GovernancePolicyIds = policy.PublicId.ToString(), EffectiveGovernancePolicyName = policy.Name,
            RequiredApprovalCount = 1, RequiresJustification = true, ApprovalLevelsForNewWorkflow = levels,
            ApprovalOriginExecutionQueueItemId = origin.Id };
        db.Add(task); await db.SaveChangesAsync();
        db.Set<AccessRemediationTaskOrigin>().Add(new() { AccessRemediationTaskId = task.Id, ExecutionQueueItemId = origin.Id });
        await db.SaveChangesAsync();
        Assert.Equal(AccessRemediationStatuses.Created, task.Status);
        Assert.Empty(await db.ApprovalWorkflows.Where(x => x.SourceId == task.PublicId).ToArrayAsync());
        using (var pending = JsonDocument.Parse(task.OperationReasonContextJson))
            Assert.Equal(origin.PublicId, pending.RootElement.GetProperty("originTaskId").GetGuid());
        var originalVersion = task.RowVersion.ToArray();
        policy.ApprovalLevels = [new() { UserId = successor.PublicId }]; await db.SaveChangesAsync();
        var service = new AccessRemediationTaskService(db, new AuditWriter(db, actor, NullLogger<AuditWriter>.Instance), null!, actor);
        var currentVersion = task.RowVersion.ToArray();
        await Assert.ThrowsAsync<SATAxis.Application.Common.ResourceVersionConflictException>(() => service.SupplyOperationReasonAsync(task.PublicId,
            new SupplyOperationReasonRequest { RowVersion = originalVersion, OperationReason = "No debe guardarse" }));
        await Assert.ThrowsAsync<System.ComponentModel.DataAnnotations.ValidationException>(() => service.SupplyOperationReasonAsync(task.PublicId,
            new SupplyOperationReasonRequest { RowVersion = currentVersion, OperationReason = "  " }));
        await Assert.ThrowsAsync<InvalidOperationException>(() => new AccessRemediationTaskService(db, new FailingAudit(), null!, actor)
            .SupplyOperationReasonAsync(task.PublicId, new SupplyOperationReasonRequest { RowVersion = currentVersion, OperationReason = "Motivo que debe revertirse" }));
        db.ChangeTracker.Clear();
        task = await db.AccessRemediationTasks.SingleAsync();
        Assert.Equal(AccessRemediationStatuses.Created, task.Status);
        Assert.Equal("", task.Justification);
        Assert.Empty(await db.ApprovalWorkflows.ToArrayAsync());
        var response = await service.SupplyOperationReasonAsync(task.PublicId,
            new SupplyOperationReasonRequest { RowVersion = currentVersion, OperationReason = "La función ya no necesita el acceso" });
        Assert.Equal(AccessRemediationStatuses.PendingApproval, response!.Status);
        Assert.Equal("La función ya no necesita el acceso", response.Justification);
        Assert.Equal("{\"reason\":null}", (await db.ExecutionQueueItems.SingleAsync(x => x.Id == origin.Id)).PayloadJson);
        var flow = await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == task.PublicId);
        Assert.Equal(successor.PublicId, Assert.Single(flow.Levels).UserId);
        Assert.Equal(requester.Id, flow.RequesterSysUserId);
        var audit = await db.AuditLogs.SingleAsync(x => x.Action == "RemediationReasonProvided");
        Assert.Equal("La función ya no necesita el acceso", audit.Justification);
        using var context = JsonDocument.Parse(audit.OperationReasonContextJson);
        Assert.Equal("HumanProvidedLater", context.RootElement.GetProperty("origin").GetString());
        Assert.Equal(approver.PublicId, context.RootElement.GetProperty("authorUserId").GetGuid());
        var history = await service.ListEventsAsync(task.PublicId, 1, 20);
        var reasonEvent = Assert.Single(history.Items.Where(x => x.Action == "RemediationReasonProvided"));
        Assert.Equal("La función ya no necesita el acceso", reasonEvent.OperationReason);
        Assert.Equal(approver.Username, reasonEvent.OperationReasonAuthor);
        Assert.Equal(requester.Username, reasonEvent.OperationReasonInitiator);
        Assert.Equal(person.FullName, reasonEvent.OperationReasonInitiatorPersonName);
        Assert.True(string.IsNullOrEmpty(reasonEvent.OperationReasonAuthorPersonName));
        var detail = await NotificationContextQuery.ForAccessAsync(db, task, default, includeTaskActors: true);
        Assert.Null(task.CreatedBySysUserId);
        Assert.Equal(requester.PublicId, detail.TaskActors?.Requester?.UserId);
        Assert.Equal(requester.Username, detail.TaskActors?.Requester?.Username);
        Assert.Equal(person.FullName, detail.TaskActors?.Requester?.PersonName);
        Assert.Equal(requester.PublicId, detail.TaskActors?.Initiator?.UserId);
        Assert.Equal(approver.PublicId, detail.TaskActors?.ReasonAuthor?.UserId);
        Assert.Equal("", detail.TaskActors?.ReasonAuthor?.PersonName);
        Assert.Equal(approver.Username, detail.OperationReasonAuthor);
        Assert.Equal(requester.Username, detail.OperationReasonInitiator);
    }
}
