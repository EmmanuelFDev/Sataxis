using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

public sealed partial class PersonDefinitionGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ImpactAndGenericQueueRemovalUseTheSamePolicyAndKeepTheEffectiveSource()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (requester, approver) = await ActorsAsync(db);
        var assignment = await RemovalSourceAsync(db); await RemovalPolicyAsync(db, approver);
        var person = await db.Persons.SingleAsync(); var impact = RemovalImpact(db, requester);
        var request = new AccessImpactRequest(Reason: "Retirar este adicional");
        var result = await impact.RemoveLaborRoleAssignmentAsync(person.PublicId, assignment.PublicId, request);
        Assert.True(result!.Success); Assert.NotNull(result.ModelChangeTask);
        Assert.Single(await db.PersonAdditionalLaborRoleAssignments.ToArrayAsync());
        var queue = new ExecutionQueueService(db, currentSysUser: new Actor(requester), audit: PartialUpdateSqlFixture.Audit(db));
        var repeated = await queue.EnqueueAsync(new(ExecutionQueueTypes.LaborRoleRemoval, PayloadJson: JsonSerializer.Serialize(new
            { personId = person.Id, assignmentId = assignment.Id, reason = request.Reason, execute = true, dryRun = false })));
        var task = await db.ExecutionQueueItems.SingleAsync(); Assert.Equal(task.Id, repeated.Id);
        Assert.Equal(result.ModelChangeTask.Id, task.PublicId); Assert.Equal(ExecutionQueueTypes.FormalOrganizationLifecycle, task.JobType);
        Assert.Equal(ExecutionOperationTypes.Delete, task.OperationType); Assert.Equal(requester.Id, task.RequestedBySysUserId);
        Assert.Single(await db.ApprovalWorkflows.ToArrayAsync()); Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task RemovalApplierRejectsAnUnapprovedFlowThenTheRealHandlerAppliesOnce()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (requester, approver) = await ActorsAsync(db);
        var assignment = await RemovalSourceAsync(db); await RemovalPolicyAsync(db, approver);
        await RemovalImpact(db, requester).RemoveLaborRoleAssignmentByInternalIdAsync(assignment.PersonId, assignment.Id, new(Reason: "Retirar el Rol Laboral de esta Identidad"));
        var task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => RemovalLifecycle(db, requester)
            .ApplyDeletePersonAdditionalLaborRoleAssignmentByInternalIdAsync(assignment.Id, task.Id));
        Assert.Contains("todos sus flujos", error.Message);
        db.ChangeTracker.Clear(); Assert.Single(await db.PersonAdditionalLaborRoleAssignments.ToArrayAsync());
        task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Paused; await db.SaveChangesAsync();
        var flow = await db.ApprovalWorkflows.SingleAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await Tasks(db, approver).ApproveAsync(task.PublicId, new("Apruebo", flow.PublicId))).Status);
        await RunRemovalHandlerAsync(db, task.Id, requester); await RunRemovalHandlerAsync(db, task.Id, requester);
        Assert.Empty(await db.PersonAdditionalLaborRoleAssignments.IgnoreQueryFilters().ToArrayAsync());
        Assert.NotNull((await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        Assert.Single(await db.AuditLogs.Where(x => x.Action == "LaborRoleRemovedWithGovernedImpact").ToArrayAsync());
        Assert.Single(await db.ApprovalWorkflowDecisions.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task RemovalAuditFailureRollsBackTheSourceAndCheckpointBeforeAnIdempotentRetry()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (requester, _) = await ActorsAsync(db); var assignment = await RemovalSourceAsync(db);
        await RemovalLifecycle(db, requester).DeletePersonAdditionalLaborRoleAssignmentByInternalIdAsync(assignment.Id);
        var task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => RemovalLifecycle(db, requester, new FailingRemovalAudit())
            .ApplyDeletePersonAdditionalLaborRoleAssignmentByInternalIdAsync(assignment.Id, task.Id));
        db.ChangeTracker.Clear(); Assert.Single(await db.PersonAdditionalLaborRoleAssignments.ToArrayAsync());
        Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
        await RunRemovalHandlerAsync(db, task.Id, requester); await RunRemovalHandlerAsync(db, task.Id, requester);
        Assert.Empty(await db.PersonAdditionalLaborRoleAssignments.IgnoreQueryFilters().ToArrayAsync());
        Assert.NotNull((await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AuthorizedExpirationRemovesOnlyADueSourceAndReplaysWithoutAnotherApproval()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (requester, approver) = await ActorsAsync(db);
        await RemovalSourceAsync(db, DateTimeOffset.UtcNow.AddMinutes(-1)); await RemovalPolicyAsync(db, approver);
        Assert.Equal(1, await new PersonAdditionalLaborRoleExpirationService(db).DiscoverDueAsync(DateTimeOffset.UtcNow));
        Assert.Equal(0, await new PersonAdditionalLaborRoleExpirationService(db).DiscoverDueAsync(DateTimeOffset.UtcNow));
        var task = await db.ExecutionQueueItems.SingleAsync(); Assert.Empty(await db.ApprovalWorkflows.ToArrayAsync());
        await RunRemovalHandlerAsync(db, task.Id, requester); await RunRemovalHandlerAsync(db, task.Id, requester);
        Assert.Empty(await db.PersonAdditionalLaborRoleAssignments.IgnoreQueryFilters().ToArrayAsync());
        Assert.NotNull((await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        Assert.Empty(await db.ApprovalWorkflows.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ExpirationRevalidatesTheActualDueDateBeforeRemovingTheSource()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (requester, _) = await ActorsAsync(db);
        await RemovalSourceAsync(db, DateTimeOffset.UtcNow.AddDays(1));
        await new PersonAdditionalLaborRoleExpirationService(db).DiscoverDueAsync(DateTimeOffset.UtcNow.AddDays(2));
        var task = await db.ExecutionQueueItems.SingleAsync();
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => RunRemovalHandlerAsync(db, task.Id, requester));
        Assert.Contains("no está vencida", error.Message); db.ChangeTracker.Clear();
        Assert.Single(await db.PersonAdditionalLaborRoleAssignments.ToArrayAsync());
        Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task GenericRemovalCannotClaimExpirationAuthorityAndKeepsItsDateAfterApproval()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (requester, approver) = await ActorsAsync(db);
        var assignment = await RemovalSourceAsync(db); await RemovalPolicyAsync(db, approver);
        var later = DateTimeOffset.UtcNow.AddDays(2);
        var queue = new ExecutionQueueService(db, currentSysUser: new Actor(requester), audit: PartialUpdateSqlFixture.Audit(db));
        var receipt = await queue.EnqueueAsync(new(ExecutionQueueTypes.LaborRoleRemoval, PayloadJson: JsonSerializer.Serialize(new
            { personId = assignment.PersonId, assignmentId = assignment.Id, operationVariant = AdditionalLaborRoleRemovalRegistration.ExpirationVariant }),
            RequestSource: AdditionalLaborRoleRemovalRegistration.ExpirationSource, AvailableAt: later));
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.Id == receipt.Id);
        Assert.Equal(ExecutionQueueTypes.FormalOrganizationLifecycle, task.JobType);
        Assert.NotEqual(AdditionalLaborRoleRemovalRegistration.ExpirationSource, task.RequestSource); Assert.Equal(later, task.AvailableAt);
        var flow = await db.ApprovalWorkflows.SingleAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await Tasks(db, approver).ApproveAsync(task.PublicId, new("Apruebo", flow.PublicId))).Status);
        db.ChangeTracker.Clear(); task = await db.ExecutionQueueItems.SingleAsync();
        Assert.Equal(later, task.AvailableAt); Assert.NotEqual(ExecutionQueueStatuses.Queued, task.Status);
        Assert.Single(await db.PersonAdditionalLaborRoleAssignments.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task UnapprovedLegacyQueueRemovalCannotDeleteAnEffectiveSource()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (requester, approver) = await ActorsAsync(db);
        var assignment = await RemovalSourceAsync(db); await RemovalPolicyAsync(db, approver);
        var task = new ExecutionQueueItem { QueueName = ExecutionQueueNames.IamAccess, JobType = ExecutionQueueTypes.LaborRoleRemoval,
            EntityType = nameof(PersonAdditionalLaborRoleAssignment), EntityId = assignment.Id, OperationType = ExecutionOperationTypes.RemoveRelation,
            Status = ExecutionQueueStatuses.Running, PayloadJson = JsonSerializer.Serialize(new { personId = assignment.PersonId, assignmentId = assignment.Id }) };
        db.Add(task); await db.SaveChangesAsync();
        await new AdditionalLaborRoleReconciliationCheckpointService(db).CaptureAsync(task, default);
        await Assert.ThrowsAsync<InvalidOperationException>(() => RunRemovalHandlerAsync(db, task.Id, requester));
        db.ChangeTracker.Clear(); Assert.Single(await db.PersonAdditionalLaborRoleAssignments.ToArrayAsync());
        Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task RemovalAllowsLeaseRenewalAndProgressWhileItsBusinessTransactionIsStillOpen()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (requester, _) = await ActorsAsync(db); var assignment = await RemovalSourceAsync(db);
        await RemovalLifecycle(db, requester).DeletePersonAdditionalLaborRoleAssignmentByInternalIdAsync(assignment.Id);
        var task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            await RemovalLifecycle(db, requester).ApplyDeletePersonAdditionalLaborRoleAssignmentByInternalIdAsync(assignment.Id, task.Id);
            await using var heartbeat = fixture.CreateContext(); using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            Assert.Equal(1, await heartbeat.ExecutionQueueItems.Where(x => x.Id == task.Id).ExecuteUpdateAsync(update => update
                .SetProperty(x => x.LastHeartbeatAt, DateTimeOffset.UtcNow).SetProperty(x => x.ProgressPercent, 81)
                .SetProperty(x => x.LockedUntil, DateTimeOffset.UtcNow.AddMinutes(5)), timeout.Token));
            await transaction.RollbackAsync();
        });
        db.ChangeTracker.Clear(); Assert.Single(await db.PersonAdditionalLaborRoleAssignments.ToArrayAsync());
        Assert.Equal(81, (await db.ExecutionQueueItems.SingleAsync()).ProgressPercent);
        Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
    }

    private static async Task<PersonAdditionalLaborRoleAssignment> RemovalSourceAsync(SataxisDbContext db, DateTimeOffset? validTo = null)
    {
        var person = Existing("REMOVAL"); var role = new LaborRole { Code = "REMOVE", Name = "Rol a retirar" };
        db.AddRange(person, role); await db.SaveChangesAsync();
        var source = new PersonAdditionalLaborRoleAssignment { PersonId = person.Id, LaborRoleId = role.Id,
            ValidFrom = DateTimeOffset.UtcNow.AddDays(-5), ValidTo = validTo, Notes = "Conservar hasta aplicar" };
        db.Add(source); await db.SaveChangesAsync(); return source;
    }

    private static async Task RemovalPolicyAsync(SataxisDbContext db, SysUser approver)
    {
        db.Add(new ActionGovernancePolicy { Code = "REMOVAL", Name = "Baja adicional", EntityType = nameof(Person),
            OperationType = ExecutionOperationTypes.RemoveAdditionalLaborRole, ExecutionMode = ActionExecutionModes.Governed, Status = "Active",
            RequiredApprovalCount = 1, ApprovalLevels = [new() { UserId = approver.PublicId }] }); await db.SaveChangesAsync();
    }

    private static AccessImpactService RemovalImpact(SataxisDbContext db, SysUser actor, IAuditWriter? audit = null)
    {
        audit ??= PartialUpdateSqlFixture.Audit(db); var calculation = new EffectiveAccessCalculationService(db);
        return new(db, audit, calculation, null!, new ApplicationConnectorAccountRecipientAccessService(db, calculation,
            new AccessGovernancePolicyService(db), audit), modelTasks: Tasks(db, actor));
    }

    private static FormalOrganizationRelationshipLifecycleService RemovalLifecycle(SataxisDbContext db, SysUser actor, IAuditWriter? audit = null)
        => new(db, audit ?? PartialUpdateSqlFixture.Audit(db), Tasks(db, actor), new AccessImpactPopulationQuery(db), RemovalImpact(db, actor, audit));

    private static async Task RunRemovalHandlerAsync(SataxisDbContext db, long id, SysUser actor)
    {
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.Id == id); task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        var item = await new ExecutionQueueService(db).GetByInternalIdAsync(id);
        var handler = new AccessImpactQueueJobHandler(RemovalImpact(db, actor), null!, null!, null!, RemovalLifecycle(db, actor), null!, null!);
        await handler.HandleAsync(new ExecutionQueueJobContext(item!, QueuePayload.Parse(item!.PayloadJson), new QuietRuntime()), default);
    }

    private sealed class FailingRemovalAudit : IAuditWriter
    {
        public Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId, object? oldValues = null, object? newValues = null,
            string result = "Success", string justification = "", CancellationToken cancellationToken = default, string? module = null, string? category = null,
            string? severity = null, string? eventType = null, string? message = null, string? errorCode = null, string? source = null,
            Guid? sysUserPublicIdOverride = null, string? usernameOverride = null)
            => action == "LaborRoleRemovedWithGovernedImpact" ? throw new InvalidOperationException("Fallo simulado de auditoría de baja.") : Task.CompletedTask;
    }
}
