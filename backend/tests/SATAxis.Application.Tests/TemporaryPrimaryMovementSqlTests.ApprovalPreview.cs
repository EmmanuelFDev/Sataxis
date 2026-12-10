using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class TemporaryPrimaryMovementSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FormalProposalPreviewsOnlyNewDestinationsAndLeavesTheModelUntouched(bool move)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedRecipientMovementAsync(fixture, applyMovement: false);
        await using var db = fixture.CreateContext();
        var user = new SysUser { Username = "prueba.vista.previa", Email = "vista.previa@example.invalid", IsActive = true };
        db.AddRange(user, new SystemParameter
        {
            Key = AccountNamePolicyResolver.GlobalExpressionKey, Value = "{{EmployeeNumber}}"
        });
        var account = await db.Accounts.SingleAsync(row => row.Id == seed.Account.Id);
        account.Status = "Inactive";
        await db.SaveChangesAsync();

        var source = await db.PersonOrganizationalAssignments.AsNoTracking().SingleAsync();
        var pair = await db.OrganizationUnitPositions.SingleAsync(row => row.Id == seed.Target.OrganizationUnitPositionId);
        var at = DateTimeOffset.UtcNow.AddDays(1);
        var service = Service(db);
        var response = move
            ? await service.PreviewMovementApprovalAsync(source.PublicId,
                new(pair.PublicId, at, IsTemporary: true, ReturnAt: at.AddDays(2), RowVersion: Convert.ToBase64String(source.RowVersion)), user.PublicId)
            : await service.PreviewAssignmentApprovalAsync(
                new(seed.Person.PublicId, pair.PublicId, IsPrimary: false, at, ValidTo: null), user.PublicId);

        Assert.Equal(UseCaseHttpStatus.Ok, response.Status);
        var needs = Assert.IsType<ApprovalPreviewDto>(response.Value).LogicalAccountRequirements;
        Assert.NotNull(needs);
        var start = Assert.Single(needs.Where(row => !row.IsReturn));
        Assert.Equal("Aplicación DESTINO", start.ApplicationName);
        Assert.Equal(LogicalAccountRequirementStatus.MissingAccount, start.Status);
        Assert.Equal(seed.Person.EmployeeNumber, start.ProposedName);
        Assert.Equal(at, start.EffectiveAt);
        if (move)
        {
            var returning = Assert.Single(needs.Where(row => row.IsReturn));
            Assert.Equal("Aplicación ORIGEN", returning.ApplicationName);
            Assert.Equal(LogicalAccountRequirementStatus.UnavailableRecipient, returning.Status);
            Assert.Equal(at.AddDays(2), returning.EffectiveAt);
        }
        else
        {
            Assert.Single(needs);
            account.Username = seed.Person.EmployeeNumber;
            account.NormalizeUsername();
            await db.SaveChangesAsync();
            var collision = await service.PreviewAssignmentApprovalAsync(
                new(seed.Person.PublicId, pair.PublicId, IsPrimary: false, at, ValidTo: null), user.PublicId);
            var blocked = Assert.Single(Assert.IsType<ApprovalPreviewDto>(collision.Value).LogicalAccountRequirements!);
            Assert.Null(blocked.ProposedName);
            Assert.Contains("ya corresponde a una Cuenta", blocked.NameIssue);
        }

        await using var verify = fixture.CreateContext();
        var unchanged = await verify.PersonOrganizationalAssignments.SingleAsync();
        Assert.Equal(source.RowVersion, unchanged.RowVersion);
        Assert.Null(unchanged.ValidTo);
        Assert.Equal(1, await verify.Accounts.CountAsync());
        Assert.Equal(1, await verify.ApplicationConnectorAccountRecipients.CountAsync());
        Assert.Equal(1, await verify.ExecutionQueueItems.CountAsync());
        Assert.Empty(await verify.AccessDeviations.ToArrayAsync());
        Assert.Empty(await verify.AccessRemediationTasks.ToArrayAsync());
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ManualReturnAcceptsAccountDecisionsAtItsOwnEffectiveTime(bool scheduled)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedRecipientMovementAsync(fixture, applyMovement: false, directTarget: true);
        var clock = new MovementClock(DateTimeOffset.UtcNow);
        Guid targetPairId;
        await using (var db = fixture.CreateContext())
        {
            targetPairId = (await db.OrganizationUnitPositions.SingleAsync(row => row.Id == seed.Target.OrganizationUnitPositionId)).PublicId;
        }
        await ApplyMovementForScheduledReturnAsync(fixture, clock, targetPairId, temporary: true);

        await using var context = fixture.CreateContext();
        var movement = await context.PersonOrganizationalMovements.SingleAsync();
        var link = await context.ApplicationConnectorAccountRecipients.SingleAsync();
        link.IsDeleted = true;
        var requester = new SysUser { Username = "vuelta.192", Email = "vuelta192@example.invalid", IsActive = true };
        context.Add(requester);
        await context.SaveChangesAsync();
        var service = Service(context, clock);
        var command = new CancelOrganizationalPlanRequest(Convert.ToBase64String(movement.RowVersion), "Vuelta de prueba",
            scheduled ? clock.Now.AddHours(1) : null);
        var initialCount = await context.ExecutionQueueItems.CountAsync();
        var preview = await service.PreviewManualReturnApprovalAsync(movement.PublicId, command, requester.PublicId);
        var need = Assert.Single(Assert.IsType<ApprovalPreviewDto>(preview.Value).LogicalAccountRequirements!);
        Assert.Equal("Aplicación ORIGEN", need.ApplicationName);
        Assert.Equal(LogicalAccountRequirementStatus.ReusableAccount, need.Status);
        Assert.True(need.IsReturn);
        Assert.Equal(command.EffectiveAt ?? clock.Now, need.EffectiveAt);
        Assert.Equal(initialCount, await context.ExecutionQueueItems.CountAsync());

        var decision = new LogicalAccountRequirementDecision(need.ApplicationId, need.ConnectorId, true,
            need.PreviewVersion, LogicalAccountDecisionMode.Automatic);
        var stale = command with { LogicalAccountDecisions = [decision with { PreviewVersion = "anterior" }] };
        Assert.Equal(UseCaseHttpStatus.Conflict, (await service.CancelMovementAsync(movement.PublicId, stale)).Status);
        Assert.Equal(initialCount, await context.ExecutionQueueItems.CountAsync());
        clock.Now = clock.Now.AddSeconds(30);
        var submitted = command with { LogicalAccountDecisions = [decision] };
        Assert.Equal(UseCaseHttpStatus.Created, (await service.CancelMovementAsync(movement.PublicId, submitted)).Status);
        var queueId = await ClaimContinuationCommandAsync(context, ExecutionOperationTypes.UpdateAttributes);
        Assert.Equal(UseCaseHttpStatus.Ok, (await service.ApplyPlanCancellationByInternalIdAsync(movement.TargetAssignmentId, queueId)).Status);
        await CompleteContinuationCommandAsync(context, queueId, completeTransitions: false);

        var continuation = await context.PersonOrganizationalAssignments.SingleAsync(row => row.Id == movement.ReturnAssignmentId);
        var transition = await context.ExecutionQueueItems.SingleAsync(item => item.ParentExecutionQueueItemId == queueId
            && item.JobType == ExecutionQueueTypes.AccessModelReconciliation && item.EntityId == continuation.Id);
        Assert.Equal(command.EffectiveAt ?? clock.Now, continuation.ValidFrom);
        Assert.Contains(seed.SourcePermission.Id, PolicyAccessReconciliationCheckpoint.Read(transition.ResultJson)!
            .PersonScopes[seed.Person.Id].GrantTechnicalPermissionIds!);
        using var payload = JsonDocument.Parse(transition.PayloadJson);
        var accepted = Assert.Single(payload.RootElement.GetProperty("logicalAccountDecisions").Deserialize<AcceptedLogicalAccountDecision[]>()!);
        Assert.Equal(LogicalAccountDecisionMode.Automatic, accepted.Mode);
        Assert.Equal(need.ReusableAccountId, accepted.ReusableAccountId);
        var preparations = await context.ExecutionQueueItems.Where(item => item.RequestSource == ScheduledLogicalAccountPreparation.Source).ToArrayAsync();
        if (!scheduled)
        {
            Assert.Empty(preparations);
            return;
        }

        var preparation = Assert.Single(preparations);
        Assert.Equal(ExecutionQueueStatuses.Scheduled, transition.Status);
        preparation.Status = ExecutionQueueStatuses.Running;
        await context.SaveChangesAsync();
        var authority = await ScheduledLogicalAccountPreparation.ReadAuthorityAsync(context, preparation.Id, CancellationToken.None);
        Assert.NotNull(authority);
        Assert.Equal(seed.SourceRelation.Id, authority.RelationshipId);
        Assert.Equal(new[] { seed.SourcePermission.Id }, authority.PermissionIds);

        preparation.Status = ExecutionQueueStatuses.Paused;
        await context.SaveChangesAsync();
        var target = await context.PersonOrganizationalAssignments.SingleAsync(row => row.Id == movement.TargetAssignmentId);
        await CloseMovementPositionAsync(context, clock, target, clock.Now.AddMinutes(15), immediate: false);
        Assert.Equal(ExecutionQueueStatuses.Cancelled, preparation.Status);
        Assert.Equal(UseCaseHttpStatus.Created, (await service.CancelClosureAsync(target.PublicId,
            new(Convert.ToBase64String(target.RowVersion), "Recuperar la vuelta programada"))).Status);
        var restorationId = await ClaimContinuationCommandAsync(context, ExecutionOperationTypes.UpdateAttributes);
        Assert.Equal(UseCaseHttpStatus.Ok, (await service.ApplyPlanCancellationByInternalIdAsync(target.Id, restorationId)).Status);
        await CompleteContinuationCommandAsync(context, restorationId, completeTransitions: false);
        var restoredPreparation = await context.ExecutionQueueItems.SingleAsync(item =>
            item.RequestSource == ScheduledLogicalAccountPreparation.Source && item.ParentExecutionQueueItemId == restorationId);
        restoredPreparation.Status = ExecutionQueueStatuses.Running;
        await context.SaveChangesAsync();
        var restored = await ScheduledLogicalAccountPreparation.ReadAuthorityAsync(context, restoredPreparation.Id, CancellationToken.None);
        Assert.NotNull(restored);
        Assert.NotEqual(continuation.Id, restored.Origin.EntityId);
        Assert.Equal(authority.Decision, restored.Decision);
        Assert.Equal(authority.PermissionIds, restored.PermissionIds);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CancellingManualReturnRestoresTheOriginalAccountDecision()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedRecipientMovementAsync(fixture, applyMovement: false, directTarget: true);
        var clock = new MovementClock(DateTimeOffset.UtcNow);
        await using var db = fixture.CreateContext();
        var requester = new SysUser { Username = "recuperar.vuelta", Email = "recuperar.vuelta@example.invalid", IsActive = true };
        db.Add(requester);
        (await db.ApplicationConnectorAccountRecipients.SingleAsync()).IsDeleted = true;
        await db.SaveChangesAsync();
        var source = await db.PersonOrganizationalAssignments.SingleAsync();
        var pair = await db.OrganizationUnitPositions.SingleAsync(row => row.Id == seed.Target.OrganizationUnitPositionId);
        var start = clock.Now.AddHours(1);
        var command = new MovePersonOrganizationalAssignmentRequest(pair.PublicId, start, true, start.AddHours(5),
            Convert.ToBase64String(source.RowVersion), "Movimiento temporal con Cuenta diferida");
        var service = Service(db, clock);
        var preview = await service.PreviewMovementApprovalAsync(source.PublicId, command, requester.PublicId);
        var needs = Assert.IsType<ApprovalPreviewDto>(preview.Value).LogicalAccountRequirements!;
        Assert.Single(needs.Where(row => row.IsReturn));
        var decisions = needs.Select(row => new LogicalAccountRequirementDecision(row.ApplicationId, row.ConnectorId,
            row.IsReturn, row.PreviewVersion, LogicalAccountDecisionMode.Deferred)).ToArray();
        Assert.Equal(UseCaseHttpStatus.Created, (await service.MoveAsync(source.PublicId,
            command with { LogicalAccountDecisions = decisions })).Status);
        var queueId = await ClaimContinuationCommandAsync(db, ExecutionOperationTypes.Move);
        Assert.Equal(UseCaseHttpStatus.Ok, (await service.ApplyMovementByInternalIdAsync(source.Id, queueId)).Status);
        await CompleteContinuationCommandAsync(db, queueId, completeTransitions: false);
        var movement = await db.PersonOrganizationalMovements.SingleAsync();
        var originalReturnId = movement.ReturnAssignmentId;
        var outbound = await db.ExecutionQueueItems.SingleAsync(item => item.ParentExecutionQueueItemId == queueId
            && item.EntityId == movement.TargetAssignmentId && item.JobType == ExecutionQueueTypes.AccessModelReconciliation);
        await new ExecutionQueueService(db).CompleteByInternalIdAsync(outbound.Id, new(true, "{}", string.Empty));
        clock.Now = start.AddMinutes(1);
        await ScheduleReturnAsync(fixture, clock, clock.Now.AddHours(1));

        db.ChangeTracker.Clear();
        movement = await db.PersonOrganizationalMovements.SingleAsync();
        Assert.Equal(UseCaseHttpStatus.Created, (await service.CancelMovementAsync(movement.PublicId,
            new(Convert.ToBase64String(movement.RowVersion), "Conservar el retorno original"))).Status);
        var restorationId = await ClaimContinuationCommandAsync(db, ExecutionOperationTypes.UpdateAttributes);
        Assert.Equal(UseCaseHttpStatus.Ok, (await service.ApplyPlanCancellationByInternalIdAsync(movement.TargetAssignmentId, restorationId)).Status);
        await CompleteContinuationCommandAsync(db, restorationId, completeTransitions: false);
        Assert.NotEqual(originalReturnId, movement.ReturnAssignmentId);
        var restored = await db.ExecutionQueueItems.SingleAsync(item => item.ParentExecutionQueueItemId == restorationId
            && item.EntityId == movement.ReturnAssignmentId && item.JobType == ExecutionQueueTypes.AccessModelReconciliation);
        using var payload = JsonDocument.Parse(restored.PayloadJson);
        var accepted = Assert.Single(payload.RootElement.GetProperty("logicalAccountDecisions").Deserialize<AcceptedLogicalAccountDecision[]>()!);
        var original = Assert.Single(decisions.Where(row => row.IsReturn));
        Assert.Equal(original.ApplicationId, accepted.ApplicationId);
        Assert.Equal(original.ConnectorId, accepted.ConnectorId);
        Assert.Equal(LogicalAccountDecisionMode.Deferred, accepted.Mode);
        Assert.True(accepted.IsReturn);
        Assert.Empty(await db.ExecutionQueueItems.Where(item => item.RequestSource == ScheduledLogicalAccountPreparation.Source).ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ManualReturnApprovalUsesTheOriginalUnitAsItsDestination()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using (var db = fixture.CreateContext())
        {
            var originalUnit = await db.OrganizationUnits.SingleAsync();
            var destinationUnit = new OrganizationUnit { Code = "RETURN-DEST", Name = "Unidad del movimiento",
                OrganizationUnitTypeId = originalUnit.OrganizationUnitTypeId };
            db.Add(destinationUnit);
            await db.SaveChangesAsync();
            (await db.OrganizationUnitPositions.SingleAsync(pair => pair.PublicId == seed.Target)).OrganizationUnitId = destinationUnit.Id;
            await db.SaveChangesAsync();
        }
        var clock = new MovementClock(DateTimeOffset.UtcNow);
        await ApplyMovementForScheduledReturnAsync(fixture, clock, seed.Target, temporary: false);
        await using var context = fixture.CreateContext();
        var responsible = new Person { EmployeeNumber = "RETURN-RESP", FirstName = "Ana", LastName = "Origen" };
        var requester = new SysUser { Username = "solicitar.vuelta", Email = "solicitar.vuelta@example.invalid", IsActive = true };
        var role = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administración", IsActive = true };
        context.AddRange(responsible, requester, role);
        await context.SaveChangesAsync();
        var approver = new SysUser { Username = "aprobar.origen", Email = "aprobar.origen@example.invalid",
            IsActive = true, PersonId = responsible.Id };
        context.Add(approver);
        (await context.OrganizationUnits.SingleAsync(unit => unit.Code == "MOV-UNIT")).ResponsiblePersonId = responsible.Id;
        await context.SaveChangesAsync();
        context.SysUserRoles.AddRange(new SysUserRole { SysRoleId = role.Id, SysUserId = requester.Id },
            new SysUserRole { SysRoleId = role.Id, SysUserId = approver.Id });
        await context.SaveChangesAsync();
        const string operation = "MoveOrganizationalPosition";
        var policy = new SaveActionGovernancePolicyRequest("RETURN-APPROVE", "Aprobar vuelta", nameof(Person), operation,
            ActionExecutionModes.Governed, 1, GovernancePolicyStatuses.Active)
        {
            Flows = [new(Guid.NewGuid(), "Destino de vuelta", [operation], [new() { SourceId = "Unit.Destination" }])]
        };
        await new AccessChangeTaskApplicationService(context, PartialUpdateSqlFixture.CurrentUser()).CreateActionGovernancePolicyAsync(policy);
        var actor = new LogicalContinuationActor(requester);
        var service = new PersonOrganizationalAssignmentLifecycleService(context, PartialUpdateSqlFixture.Audit(context),
            new AccessChangeTaskApplicationService(context, actor), clock, actor);
        var movement = await context.PersonOrganizationalMovements.SingleAsync();
        var request = new CancelOrganizationalPlanRequest(Convert.ToBase64String(movement.RowVersion), "Volver al origen");
        var response = await service.PreviewManualReturnApprovalAsync(movement.PublicId, request, requester.PublicId);
        var flow = Assert.Single(Assert.IsType<ApprovalPreviewDto>(response.Value).Flows);
        Assert.Null(flow.Issue);
        Assert.Equal(approver.Username, Assert.Single(flow.Assignees).Username);

        Assert.Equal(UseCaseHttpStatus.Created, (await service.CancelMovementAsync(movement.PublicId, request)).Status);
        var workflow = await context.ApprovalWorkflows.SingleAsync();
        var proposal = await context.ExecutionQueueItems.SingleAsync(item => item.PublicId == workflow.SourceId);
        Assert.Equal(ExecutionQueueStatuses.Paused, proposal.Status);
        var decision = await new AccessChangeTaskApplicationService(context, new LogicalContinuationActor(approver))
            .ApproveAsync(proposal.PublicId, new("Aprobar el retorno", workflow.PublicId, workflow.CurrentLevel,
                Assert.Single(workflow.Resolution!.Obligations).Id, workflow.ReportCycleId, Convert.ToBase64String(workflow.RowVersion)));
        Assert.True(decision.Status == UseCaseHttpStatus.Ok, System.Text.Json.JsonSerializer.Serialize(decision));
        Assert.Equal(approver.Id, (await context.ApprovalWorkflowDecisions.SingleAsync()).SysUserId);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task MovementApprovalPreviewUsesTheEffectivePolicyAndLeavesTheAssignmentUntouched()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var requester = new SysUser { Username = "movimiento", Email = "movimiento@example.invalid", IsActive = true };
        var responsible = new Person { EmployeeNumber = "MOV-RESP", FirstName = "Ana", LastName = "Vera" };
        var approverRole = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administrador", IsActive = true };
        db.AddRange(requester, responsible, approverRole);
        await db.SaveChangesAsync();
        var approver = new SysUser { Username = "ana", IsActive = true, Email = "ana@example.invalid", PersonId = responsible.Id };
        db.Add(approver);
        (await db.OrganizationUnits.SingleAsync()).ResponsiblePersonId = responsible.Id;
        await db.SaveChangesAsync();
        db.SysUserRoles.Add(new() { SysUserId = approver.Id, SysRoleId = approverRole.Id });
        await db.SaveChangesAsync();
        const string operation = "MoveOrganizationalPosition";
        var policy = new SaveActionGovernancePolicyRequest("MOV-APPROVE", "Aprobar traslados", nameof(Person), operation,
            ActionExecutionModes.Governed, 1, GovernancePolicyStatuses.Active)
        {
            Flows = [new(Guid.NewGuid(), "Origen", [operation], [new() { SourceId = "Unit.Origin" }])]
        };
        var tasks = new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser(), audit: PartialUpdateSqlFixture.Audit(db));
        await tasks.CreateActionGovernancePolicyAsync(policy);

        var source = await db.PersonOrganizationalAssignments.AsNoTracking().SingleAsync();
        var request = new MovePersonOrganizationalAssignmentRequest(seed.Target, DateTimeOffset.UtcNow.AddDays(1),
            RowVersion: Convert.ToBase64String(source.RowVersion));
        var service = Service(db);
        var response = await service.PreviewMovementApprovalAsync(source.PublicId, request, requester.PublicId);
        Assert.Equal(UseCaseHttpStatus.Ok, response.Status);
        var flow = Assert.Single(Assert.IsType<ApprovalPreviewDto>(response.Value).Flows);
        Assert.Equal("Aprobar traslados", flow.Policy);
        Assert.Equal(1, flow.RequiredDecisionCount);
        Assert.Equal(approver.Username, Assert.Single(flow.Assignees).Username);
        Assert.Equal("Ana Vera", flow.Assignees[0].PersonName);
        Assert.Null((await db.PersonOrganizationalAssignments.AsNoTracking().SingleAsync()).ValidTo);
        Assert.Empty(db.ExecutionQueueItems);
        Assert.Empty(db.ApprovalWorkflows);

        await Assert.ThrowsAsync<ResourceVersionConflictException>(() => service.PreviewMovementApprovalAsync(
            source.PublicId, request with { RowVersion = Convert.ToBase64String(new byte[8]) }, requester.PublicId));
    }
}
