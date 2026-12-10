using System.Data;
using Microsoft.EntityFrameworkCore;
using SATAxis.Infrastructure.Operations;
using SATAxis.Application.Common;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Application.Tests;

public sealed partial class PersonDefinitionGovernanceSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false)] [InlineData(true)]
    public async Task FutureAdditionalRoleCannotBeDuplicatedByAnImmediateOrGovernedRequest(bool immediate)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (_, _, role) = await CatalogAsync(db);
        var person = Existing("FUTURE"); db.Add(person); await db.SaveChangesAsync();
        db.Add(new PersonAdditionalLaborRoleAssignment { PersonId = person.Id, LaborRoleId = role.Id, ValidFrom = DateTimeOffset.UtcNow.AddDays(1) });
        await db.SaveChangesAsync();
        if (immediate) await ExplicitGovernanceTestPolicies.ImmediateAsync(db, nameof(PersonAdditionalLaborRoleAssignment));
        await Assert.ThrowsAsync<ResourceVersionConflictException>(() => Impact(db).AssignLaborRoleAsync(person.PublicId, role.PublicId, new(Reason: "No duplicar el período")));
        Assert.Single(await db.PersonAdditionalLaborRoleAssignments.ToArrayAsync()); Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task GenericQueueUsesTheSameAdditionalRoleProposalInsteadOfBypassingItsPolicy()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (requester, approver) = await ActorsAsync(db); await PoliciesAsync(db, approver);
        var (_, _, role) = await CatalogAsync(db); var person = Existing("GENERIC"); db.Add(person); await db.SaveChangesAsync();
        var queue = new Infrastructure.Services.ExecutionQueueService(db, new Actor(requester), PartialUpdateSqlFixture.Audit(db));
        var result = await queue.EnqueueAsync(new EnqueueExecutionRequest(ExecutionQueueTypes.LaborRoleAssignment,
            PayloadJson: System.Text.Json.JsonSerializer.Serialize(new { personId = person.Id, laborRoleId = role.Id, reason = "Desde cola genérica" })));
        Assert.Equal(ExecutionQueueTypes.FormalOrganizationLifecycle, result.JobType);
        Assert.Empty(await db.PersonAdditionalLaborRoleAssignments.ToArrayAsync());
        var task = await db.ExecutionQueueItems.SingleAsync(); var flow = await db.ApprovalWorkflows.SingleAsync();
        Assert.Equal(requester.Id, flow.RequesterSysUserId);
        db.ChangeTracker.Clear();
        Assert.Equal(UseCaseHttpStatus.Ok, (await Tasks(db, approver).ApproveAsync(task.PublicId, new("Apruebo asignación batch", flow.PublicId))).Status);
        await RunHandlerAsync(db, task.Id, requester);
        Assert.Single(await db.PersonAdditionalLaborRoleAssignments.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task OrganizationalCreationWaitsForItsOwnPolicyAndFreezesOnlyItsRequestedAccesses()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (requester, approver) = await ActorsAsync(db); await PoliciesAsync(db, approver);
        var (pair, _, _) = await CatalogAsync(db); var person = Existing("ORG"); db.Add(person); await db.SaveChangesAsync();
        var request = new CreatePersonOrganizationalAssignmentRequest(person.PublicId, pair.PublicId, true,
            DateTimeOffset.UtcNow.AddDays(1), DateTimeOffset.UtcNow.AddDays(5), "Asignación organizativa solicitada por prueba.");
        var response = await Assignments(db, requester).CreateAsync(request);
        Assert.IsType<GovernedUpdateReceipt>(response.Value); Assert.Empty(await db.PersonOrganizationalAssignments.ToArrayAsync());
        Assert.Single(await db.ExecutionQueueItems.ToArrayAsync()); var task = await db.ExecutionQueueItems.SingleAsync();
        var flow = await db.ApprovalWorkflows.SingleAsync(); Assert.Equal(nameof(Person), ModelChangeApprovalRequirements.Read(task.PayloadJson).Single().EntityType);
        Assert.Equal(UseCaseHttpStatus.Ok, (await Tasks(db, approver).ApproveAsync(task.PublicId, new("Apruebo asignación", flow.PublicId))).Status);
        await RunHandlerAsync(db, task.Id, requester); await RunHandlerAsync(db, task.Id, requester);
        var assignment = await db.PersonOrganizationalAssignments.SingleAsync();
        Assert.Equal(request.ValidFrom, assignment.ValidFrom); Assert.Equal(request.ValidTo, assignment.ValidTo); Assert.True(assignment.IsPrimary);
        var child = await db.ExecutionQueueItems.SingleAsync(x => x.ParentExecutionQueueItemId == task.Id);
        Assert.Equal(ExecutionQueueStatuses.Scheduled, child.Status); Assert.Equal(request.ValidFrom, child.AvailableAt);
        Assert.Single(await db.ApprovalWorkflows.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PrimaryChangeKeepsEveryOriginalPeriodUntilApprovedThenCreatesBothContinuationsOnce()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (requester, approver) = await ActorsAsync(db);
        var (pair, other, _) = await CatalogAsync(db); var person = Existing("PRIMARY"); db.Add(person); await db.SaveChangesAsync();
        var start = DateTimeOffset.UtcNow.AddDays(-5); var at = DateTimeOffset.UtcNow.AddDays(1); var end = at.AddDays(4);
        var original = new PersonOrganizationalAssignment { PersonId = person.Id, OrganizationUnitPositionId = pair.Id, IsPrimary = true, ValidFrom = start, ValidTo = end };
        var target = new PersonOrganizationalAssignment { PersonId = person.Id, OrganizationUnitPositionId = other.Id, IsPrimary = false, ValidFrom = start };
        db.AddRange(original, target); await db.SaveChangesAsync(); var versions = new[] { original.RowVersion.ToArray(), target.RowVersion.ToArray() };
        db.Add(new ActionGovernancePolicy { Code = "PRIMARY", Name = "Principal", EntityType = nameof(Person),
            OperationType = ExecutionOperationTypes.UpdatePrimaryOrganizationalPosition, ExecutionMode = "Governed", Status = "Active",
            RequiredApprovalCount = 1, ApprovalLevels = [new() { UserId = approver.PublicId }] }); await db.SaveChangesAsync();
        Assert.Equal(UseCaseHttpStatus.Accepted, (await Assignments(db, requester).MakePrimaryAsync(target.PublicId, new(at, "Cambio de principal"))).Status);
        var before = await db.PersonOrganizationalAssignments.AsNoTracking().OrderBy(x => x.Id).ToArrayAsync(); Assert.Equal(2, before.Length);
        Assert.Equal(versions[0], before[0].RowVersion); Assert.Equal(versions[1], before[1].RowVersion);
        var task = await db.ExecutionQueueItems.SingleAsync(); var flow = await db.ApprovalWorkflows.SingleAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await Tasks(db, approver).ApproveAsync(task.PublicId, new("Apruebo ambos períodos", flow.PublicId))).Status);
        await RunHandlerAsync(db, task.Id, requester); await RunHandlerAsync(db, task.Id, requester);
        db.ChangeTracker.Clear(); var rows = await db.PersonOrganizationalAssignments.OrderBy(x => x.Id).ToArrayAsync(); Assert.Equal(4, rows.Length);
        Assert.Equal(at, rows[0].ValidTo); Assert.Equal(at, rows[1].ValidTo);
        using (var proposed = System.Text.Json.JsonDocument.Parse((await db.AccessChangeEntitySnapshots.SingleAsync()).AfterJson))
        {
            var plannedIds = proposed.RootElement.GetProperty("periods").EnumerateArray().Select(x => x.GetProperty("id").GetGuid()).Order().ToArray();
            Assert.Equal(plannedIds, rows.Select(x => x.PublicId).Order().ToArray());
        }
        var newPrimary = Assert.Single(rows.Where(x => x.ContinuationOfAssignmentId == target.Id));
        Assert.True(newPrimary.IsPrimary); Assert.Equal(at, newPrimary.ValidFrom); Assert.Null(newPrimary.ValidTo);
        var oldPrimary = Assert.Single(rows.Where(x => x.ContinuationOfAssignmentId == original.Id));
        Assert.False(oldPrimary.IsPrimary); Assert.Equal(end, oldPrimary.ValidTo);
        Assert.Single(await db.ExecutionQueueItems.Where(x => x.ParentExecutionQueueItemId == task.Id).ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AdditionalRolePreviewValidatesAndPreservesTheSelectedAccountThroughApproval()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver) = await ActorsAsync(db);
        await PoliciesAsync(db, approver);
        var (_, _, role) = await CatalogAsync(db);
        var person = Existing("ROL-CUENTA");
        db.Add(person);
        var permission = await AddAgileLogicalAccountDestinationAsync(db);
        db.Add(new LaborRoleTechnicalPermissionRequirement { LaborRoleId = role.Id, TechnicalPermissionId = permission.Id });
        await db.SaveChangesAsync();
        var service = Impact(db, requester);
        var need = Assert.Single((await service.PreviewLaborRoleAccountsAsync(person.PublicId, role.PublicId))!);
        Assert.Empty(await db.PersonAdditionalLaborRoleAssignments.ToArrayAsync());
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
        var decision = new LogicalAccountRequirementDecision(need.ApplicationId, need.ConnectorId, false,
            need.PreviewVersion, LogicalAccountDecisionMode.Deferred);
        await Assert.ThrowsAsync<ResourceVersionConflictException>(() => service.AssignLaborRoleAsync(person.PublicId, role.PublicId,
            new(Reason: "Vista previa desactualizada", LogicalAccountDecisions: [decision with { PreviewVersion = "anterior" }])));
        var saved = await service.AssignLaborRoleAsync(person.PublicId, role.PublicId,
            new(Reason: "Asignación con Cuenta diferida", LogicalAccountDecisions: [decision]));
        var task = await db.ExecutionQueueItems.SingleAsync(row => row.PublicId == saved!.ModelChangeTask!.Id);
        var flow = await db.ApprovalWorkflows.SingleAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await Tasks(db, approver).ApproveAsync(task.PublicId, new("Apruebo", flow.PublicId))).Status);
        await RunHandlerAsync(db, task.Id, requester);
        var evaluation = await db.ExecutionQueueItems.SingleAsync(row => row.RequestSource == PersonDefinitionContinuation.Source);
        using var payload = System.Text.Json.JsonDocument.Parse(evaluation.PayloadJson);
        var accepted = System.Text.Json.JsonSerializer.Deserialize<AcceptedLogicalAccountDecision[]>(
            payload.RootElement.GetProperty("logicalAccountDecisions").GetRawText())!;
        Assert.Equal(LogicalAccountDecisionMode.Deferred, Assert.Single(accepted).Mode);
        Assert.Equal(need.ApplicationId, accepted[0].ApplicationId);
        Assert.Empty(await db.Accounts.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AdditionalRoleIsDeferredAndARepeatedEffectiveAssignmentDoesNotChangeNotesOrCreateWork()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (requester, approver) = await ActorsAsync(db); await PoliciesAsync(db, approver);
        var (_, _, role) = await CatalogAsync(db); var person = Existing("ROLE"); db.Add(person); await db.SaveChangesAsync();
        var result = await Impact(db, requester).AssignLaborRoleAsync(person.PublicId, role.PublicId, new(Reason: "Solicitud original"));
        Assert.NotNull(result?.ModelChangeTask); Assert.Empty(await db.PersonAdditionalLaborRoleAssignments.ToArrayAsync());
        var task = await db.ExecutionQueueItems.SingleAsync(); var flow = await db.ApprovalWorkflows.SingleAsync();
        await Assert.ThrowsAsync<ResourceVersionConflictException>(() => Impact(db, requester).AssignLaborRoleAsync(person.PublicId, role.PublicId, new(Reason: "Repetido pendiente")));
        Assert.Equal(UseCaseHttpStatus.Ok, (await Tasks(db, approver).ApproveAsync(task.PublicId, new("Apruebo Rol", flow.PublicId))).Status);
        await RunHandlerAsync(db, task.Id, requester); await RunHandlerAsync(db, task.Id, requester);
        var assignment = await db.PersonAdditionalLaborRoleAssignments.AsNoTracking().SingleAsync();
        var repeated = await Impact(db, requester).AssignLaborRoleAsync(person.PublicId, role.PublicId, new(Reason: "No agregar esta nota"));
        Assert.True(repeated?.Success); Assert.Null(repeated?.ModelChangeTask);
        Assert.Equal(assignment.RowVersion, (await db.PersonAdditionalLaborRoleAssignments.AsNoTracking().SingleAsync()).RowVersion);
        Assert.Equal("Solicitud original", assignment.Notes); Assert.Equal(2, await db.ExecutionQueueItems.CountAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ConcurrentAssignmentChangeBlocksTheWholePrimaryProposalWithoutClosingAnyPeriod()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (pair, other, _) = await CatalogAsync(db);
        var person = Existing("VERSION"); db.Add(person); await db.SaveChangesAsync();
        var original = new PersonOrganizationalAssignment { PersonId = person.Id, OrganizationUnitPositionId = pair.Id, IsPrimary = true, ValidFrom = DateTimeOffset.UtcNow.AddDays(-2) };
        var target = new PersonOrganizationalAssignment { PersonId = person.Id, OrganizationUnitPositionId = other.Id, ValidFrom = original.ValidFrom };
        db.AddRange(original, target); await db.SaveChangesAsync();
        await Assignments(db).MakePrimaryAsync(target.PublicId, new(DateTimeOffset.UtcNow.AddDays(1), "Cambio"));
        var task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await using (var otherDb = fixture.CreateContext())
        {
            var current = await otherDb.PersonOrganizationalAssignments.SingleAsync(x => x.Id == original.Id);
            current.AssignmentSource = "Cambio concurrente"; await otherDb.SaveChangesAsync();
        }
        await Assert.ThrowsAsync<InvalidOperationException>(() => Assignments(db).ApplyDefinitionByInternalTaskIdAsync(task.Id));
        db.ChangeTracker.Clear(); var rows = await db.PersonOrganizationalAssignments.ToArrayAsync();
        Assert.Equal(2, rows.Length); Assert.All(rows, row => Assert.Null(row.ValidTo));
        Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AssignmentApplicationAllowsLeaseRenewalAndProgressWhileTheBusinessTransactionRemainsOpen()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (pair, _, _) = await CatalogAsync(db);
        var person = Existing("LEASE"); db.Add(person); await db.SaveChangesAsync();
        await Assignments(db).CreateAsync(new(person.PublicId, pair.PublicId, true, DateTimeOffset.UtcNow, null));
        var task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            await Assignments(db).ApplyDefinitionByInternalTaskIdAsync(task.Id);
            await using var heartbeat = fixture.CreateContext(); using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            Assert.Equal(1, await heartbeat.ExecutionQueueItems.Where(x => x.Id == task.Id).ExecuteUpdateAsync(update => update
                .SetProperty(x => x.LastHeartbeatAt, DateTimeOffset.UtcNow).SetProperty(x => x.ProgressPercent, 61)
                .SetProperty(x => x.LockedUntil, DateTimeOffset.UtcNow.AddMinutes(10)), timeout.Token));
            await tx.RollbackAsync();
        });
        db.ChangeTracker.Clear(); Assert.Empty(await db.PersonOrganizationalAssignments.ToArrayAsync());
        Assert.Equal(61, (await db.ExecutionQueueItems.SingleAsync()).ProgressPercent);
        Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
    }
}
