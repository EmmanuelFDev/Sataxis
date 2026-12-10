using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Application.Positions;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class JointModelApprovalSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PositionApprovalRecoversAutomaticallyWhenAResponsiblePersonIsAssigned()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, originalApprover, position) = await SeedAsync(db);
        var person = new Person { FirstName = "Ana", LastName = "Vera", EmployeeNumber = "001" };
        db.Persons.Add(person);
        await db.SaveChangesAsync();
        originalApprover.PersonId = person.Id;
        var policy = await db.ActionGovernancePolicies.SingleAsync(x => x.OperationType == ExecutionOperationTypes.UpdateAttributes);
        policy.Flows = [new(Guid.NewGuid(), "Atributos", [ExecutionOperationTypes.UpdateAttributes],
            [new() { SourceId = "Position.Responsible" }])];
        await db.SaveChangesAsync();

        var model = PositionService(db, requester);
        var original = (await model.GetAsync(position.PublicId))!;
        var proposal = PutPositionLaborRoleModelRequest.From(original).ToSaveRequest()
            with { Name = "Posición corregida", Reason = "Propuesta de atributos" };
        var preview = Assert.Single((await model.PreviewApprovalsAsync(position.PublicId, proposal, requester.PublicId)).Flows);
        Assert.Equal(1, preview.ConfiguredLevelCount);
        Assert.Null(preview.RequiredDecisionCount);
        Assert.NotNull(preview.Issue);
        Assert.Equal("UnassignedResponsibility", preview.ResolutionDiagnostic?.Code);
        Assert.Equal("Position.Responsible", preview.ResolutionDiagnostic?.SourceId);
        Assert.Equal(1, preview.ResolutionDiagnostic?.Level);
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
        Assert.Empty(await db.ApprovalWorkflows.ToArrayAsync());
        await model.SaveAsync(position.PublicId, proposal);
        var task = await db.ExecutionQueueItems.SingleAsync();
        var blocked = await db.ApprovalWorkflows.SingleAsync();
        Assert.NotNull(blocked.Resolution?.BlockReason);
        Assert.Equal(preview.Issue, blocked.Resolution!.BlockReason);
        var unresolved = Assert.Single(blocked.Resolution!.Obligations);
        Assert.Null(unresolved.UserId);
        var cycle = blocked.ReportCycleId;

        position.ResponsiblePersonId = person.Id;
        await db.SaveChangesAsync();

        var current = await db.ApprovalWorkflows.SingleAsync();
        Assert.Equal(blocked.PublicId, current.PublicId);
        Assert.Equal(cycle, current.ReportCycleId);
        Assert.Null(current.Resolution?.BlockReason);
        Assert.Equal(originalApprover.PublicId, Assert.Single(current.Resolution!.Obligations).UserId);
        Assert.True(await new ApprovalWorkflowService(db).IsEligibleAsync(current, originalApprover.Id, CancellationToken.None));
        var service = new AccessChangeTaskApplicationService(db, new Actor(requester), audit: PartialUpdateSqlFixture.Audit(db));
        Assert.Empty((await service.GetByIdAsync(task.PublicId))!.PreviousApprovalCycles);

        var previousDesignation = Assert.Single(current.Resolution!.Obligations);
        var previousVersion = Convert.ToBase64String(current.RowVersion);
        await using (var replacementDb = fixture.CreateContext())
        {
            var successor = new Person { FirstName = "María", LastName = "Vera", EmployeeNumber = "002" };
            replacementDb.Persons.Add(successor);
            await replacementDb.SaveChangesAsync();
            (await replacementDb.Positions.SingleAsync(x => x.Id == position.Id)).ResponsiblePersonId = successor.Id;
            await replacementDb.SaveChangesAsync();
        }
        await using var voteDb = fixture.CreateContext();
        var decision = new ApprovalWorkflowService(voteDb);
        await Assert.ThrowsAsync<InvalidOperationException>(() => decision.DecideAsync("Model", task.PublicId,
            new Actor(originalApprover), true, "", CancellationToken.None, current.PublicId, 1,
            previousDesignation.Id, cycle, previousVersion));
        Assert.Empty(await voteDb.ApprovalWorkflowDecisions.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SamePersonApprovesBothPoliciesAndTheWholePositionChangesOnlyAfterBoth()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        Assert.False(db.Database.HasPendingModelChanges());
        var (requester, approver, position) = await SeedAsync(db);
        var model = PositionService(db, requester);
        var original = (await model.GetAsync(position.PublicId))!;
        var pending = await model.SaveAsync(position.PublicId, PutPositionLaborRoleModelRequest.From(original).ToSaveRequest()
            with { Name = "Nombre aprobado", Status = "Inactive", Reason = "Cambio solicitado" });
        Assert.Equal("Original", pending.Name);
        Assert.Equal("Active", pending.Status);
        Assert.Equal(original.RowVersion, pending.RowVersion);
        var task = await db.ExecutionQueueItems.SingleAsync();
        var flows = await db.ApprovalWorkflows.OrderBy(x => x.OperationType).ToArrayAsync();
        Assert.Equal(2, flows.Length);
        Assert.Single(flows.Select(flow => flow.ReportCycleId).Distinct());
        Assert.All(flows, flow => Assert.Equal("Pending", flow.Status));
        Assert.Equal(2, await db.UserNotifications.CountAsync(x => x.RecipientSysUserId == approver.Id
            && x.Occurrence.SourceId == task.PublicId && x.Occurrence.Kind == "ApprovalPending"));
        var decisions = new AccessChangeTaskApplicationService(db, new Actor(approver));
        await Assert.ThrowsAsync<InvalidOperationException>(() => decisions.ApproveAsync(task.PublicId, new("Sin identificar flujo")));
        db.ChangeTracker.Clear();
        task = await db.ExecutionQueueItems.SingleAsync();
        var first = await decisions.ApproveAsync(task.PublicId, new("Apruebo estado", flows[0].PublicId));
        Assert.Equal(UseCaseHttpStatus.Ok, first.Status);
        Assert.Equal("Paused", task.Status);
        Assert.Equal("Original", (await db.Positions.AsNoTracking().SingleAsync()).Name);
        Assert.Equal("Active", (await db.Positions.AsNoTracking().SingleAsync()).Status);
        Assert.Single(await db.ApprovalWorkflowDecisions.ToArrayAsync());
        // Ni un despacho incorrecto puede saltar el flujo que todavía falta.
        task.Status = "Running";
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => model.ApplyProposedModelByInternalTaskIdAsync(task.Id));
        db.ChangeTracker.Clear();
        task = await db.ExecutionQueueItems.SingleAsync();
        task.Status = "Paused";
        await db.SaveChangesAsync();
        var second = await decisions.ApproveAsync(task.PublicId, new("Apruebo atributos", flows[1].PublicId));
        Assert.Equal(UseCaseHttpStatus.Ok, second.Status);
        Assert.Equal(2, await db.ApprovalWorkflowDecisions.CountAsync(x => x.SysUserId == approver.Id));
        Assert.All(await db.ApprovalWorkflows.ToArrayAsync(), flow => Assert.Equal("Approved", flow.Status));
        Assert.Equal("Original", (await db.Positions.AsNoTracking().SingleAsync()).Name);
        task.Status = "Running";
        await db.SaveChangesAsync();
        await model.ApplyProposedModelByInternalTaskIdAsync(task.Id);
        var applied = await db.Positions.AsNoTracking().SingleAsync();
        Assert.Equal("Nombre aprobado", applied.Name);
        Assert.Equal("Inactive", applied.Status);
        var version = Convert.ToBase64String(applied.RowVersion);
        await model.ApplyProposedModelByInternalTaskIdAsync(task.Id);
        Assert.Equal(version, Convert.ToBase64String((await db.Positions.AsNoTracking().SingleAsync()).RowVersion));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task RejectingOnePolicyCancelsTheOtherAndPreservesTheEffectiveModel()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver, position) = await SeedAsync(db);
        var model = PositionService(db, requester);
        var original = (await model.GetAsync(position.PublicId))!;
        await model.SaveAsync(position.PublicId, PutPositionLaborRoleModelRequest.From(original).ToSaveRequest()
            with { Description = "Propuesta", Status = "Inactive", Reason = "Cambio solicitado" });
        var task = await db.ExecutionQueueItems.SingleAsync();
        var flow = await db.ApprovalWorkflows.FirstAsync();
        var response = await new AccessChangeTaskApplicationService(db, new Actor(approver))
            .RejectAsync(task.PublicId, new("No corresponde el cambio completo"));
        Assert.Equal(UseCaseHttpStatus.Ok, response.Status);
        db.ChangeTracker.Clear();
        Assert.Equal("Rejected", (await db.ExecutionQueueItems.SingleAsync()).Status);
        Assert.Equal(new[] { "Cancelled", "Rejected" }, await db.ApprovalWorkflows.OrderBy(x => x.Status).Select(x => x.Status).ToArrayAsync());
        Assert.Single(await db.ApprovalWorkflowDecisions.ToArrayAsync());
        var actual = await db.Positions.SingleAsync();
        Assert.Equal("Active", actual.Status);
        Assert.Equal("", actual.Description);
        Assert.Equal(original.RowVersion, Convert.ToBase64String(actual.RowVersion));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ConcurrentIndependentDecisionsKeepBothVotesAndDoNotApplyAnOutdatedProposal()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver, position) = await SeedAsync(db);
        var model = PositionService(db, requester);
        var original = (await model.GetAsync(position.PublicId))!;
        await model.SaveAsync(position.PublicId, PutPositionLaborRoleModelRequest.From(original).ToSaveRequest()
            with { Name = "Propuesta", Status = "Inactive", Reason = "Cambio solicitado" });
        var task = await db.ExecutionQueueItems.SingleAsync();
        var flows = await db.ApprovalWorkflows.OrderBy(x => x.Id).ToArrayAsync();
        await using var first = fixture.CreateContext();
        await using var second = fixture.CreateContext();
        var results = await Task.WhenAll(
            new AccessChangeTaskApplicationService(first, new Actor(approver)).ApproveAsync(task.PublicId, new("Uno", flows[0].PublicId)),
            new AccessChangeTaskApplicationService(second, new Actor(approver)).ApproveAsync(task.PublicId, new("Dos", flows[1].PublicId)));
        Assert.All(results, result => Assert.Equal(UseCaseHttpStatus.Ok, result.Status));
        db.ChangeTracker.Clear();
        Assert.Equal(2, await db.ApprovalWorkflowDecisions.CountAsync());
        Assert.All(await db.ApprovalWorkflows.ToArrayAsync(), flow => Assert.Equal("Approved", flow.Status));
        var actual = await db.Positions.SingleAsync();
        actual.Description = "Cambio concurrente";
        task = await db.ExecutionQueueItems.SingleAsync();
        task.Status = "Running";
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<ResourceVersionConflictException>(() => model.ApplyProposedModelByInternalTaskIdAsync(task.Id));
        db.ChangeTracker.Clear();
        actual = await db.Positions.SingleAsync();
        Assert.Equal("Original", actual.Name);
        Assert.Equal("Active", actual.Status);
        Assert.Equal("Cambio concurrente", actual.Description);
        Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task OperationWithoutApprovalWaitsForTheOtherFrozenPolicy()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver, position) = await SeedAsync(db);
        var attributes = await db.ActionGovernancePolicies.SingleAsync(x => x.OperationType == "UpdateAttributes");
        attributes.ExecutionMode = "Immediate";
        attributes.RequiredApprovalCount = 0;
        attributes.ApprovalLevels = [];
        await db.SaveChangesAsync();
        var model = PositionService(db, requester);
        var original = (await model.GetAsync(position.PublicId))!;
        await model.SaveAsync(position.PublicId, PutPositionLaborRoleModelRequest.From(original).ToSaveRequest()
            with { Name = "Propuesta conjunta", Status = "Inactive", Reason = "Cambio solicitado" });
        var task = await db.ExecutionQueueItems.SingleAsync();
        Assert.Single(await db.ApprovalWorkflows.ToArrayAsync());
        Assert.Equal("Original", (await db.Positions.AsNoTracking().SingleAsync()).Name);
        var flow = await db.ApprovalWorkflows.SingleAsync();
        var response = await new AccessChangeTaskApplicationService(db, new Actor(approver))
            .ApproveAsync(task.PublicId, new("Apruebo la propuesta recibida", flow.PublicId));
        Assert.Equal(UseCaseHttpStatus.Ok, response.Status);
        // Una autorización ya completa conserva la misma propuesta al cambiar la designación.
        var statePolicy = await db.ActionGovernancePolicies.SingleAsync(x => x.OperationType == "Deactivate");
        statePolicy.ApprovalLevels = [new() { UserId = requester.PublicId, LevelId = statePolicy.ApprovalLevels[0].LevelId }];
        await db.SaveChangesAsync();
        task.Status = "Running";
        await db.SaveChangesAsync();
        await model.ApplyProposedModelByInternalTaskIdAsync(task.Id);
        var actual = await db.Positions.AsNoTracking().SingleAsync();
        Assert.Equal("Propuesta conjunta", actual.Name);
        Assert.Equal("Inactive", actual.Status);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task RejectionPreservesAnEarlierIndependentApprovalAndBlocksTheWholeChange()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver, position) = await SeedAsync(db);
        var model = PositionService(db, requester);
        var original = (await model.GetAsync(position.PublicId))!;
        await model.SaveAsync(position.PublicId, PutPositionLaborRoleModelRequest.From(original).ToSaveRequest()
            with { Name = "No debe aplicarse", Status = "Inactive", Reason = "Cambio solicitado" });
        var task = await db.ExecutionQueueItems.SingleAsync();
        var flows = await db.ApprovalWorkflows.OrderBy(x => x.OperationType).ToArrayAsync();
        var decisions = new AccessChangeTaskApplicationService(db, new Actor(approver));
        Assert.Equal(UseCaseHttpStatus.Forbidden, (await new AccessChangeTaskApplicationService(db, new Actor(requester))
            .ApproveAsync(task.PublicId, new("Intento de autoaprobación", flows[0].PublicId))).Status);
        Assert.Equal(UseCaseHttpStatus.Ok, (await decisions.ApproveAsync(task.PublicId, new("Apruebo este alcance", flows[0].PublicId))).Status);
        Assert.Equal(UseCaseHttpStatus.Ok, (await decisions.RejectAsync(task.PublicId, new("Rechazo el otro alcance"))).Status);
        db.ChangeTracker.Clear();
        Assert.Equal(new[] { "Approved", "Rejected" }, await db.ApprovalWorkflows.OrderBy(x => x.Status).Select(x => x.Status).ToArrayAsync());
        Assert.Equal(2, await db.ApprovalWorkflowDecisions.CountAsync(x => x.SysUserId == approver.Id));
        Assert.Equal(original.RowVersion, Convert.ToBase64String((await db.Positions.SingleAsync()).RowVersion));
        Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        task = await db.ExecutionQueueItems.SingleAsync();
        task.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => model.ApplyProposedModelByInternalTaskIdAsync(task.Id));
        db.ChangeTracker.Clear();
        Assert.Equal("Original", (await db.Positions.SingleAsync()).Name);
        Assert.Equal("Active", (await db.Positions.SingleAsync()).Status);
    }

    private static async Task<(SysUser Requester, SysUser Approver, Position Position)> SeedAsync(SataxisDbContext db)
    {
        var role = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administrador", IsActive = true };
        var requester = new SysUser { Username = "solicitante", Email = "solicitante@example.invalid", DisplayName = "Solicitante", IsActive = true };
        var approver = new SysUser { Username = "aprobador", Email = "aprobador@example.invalid", DisplayName = "Aprobador", IsActive = true };
        var position = new Position { Code = "P", Name = "Original", Status = "Active", Criticality = "Medium", Description = "" };
        db.AddRange(role, requester, approver, position, new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" });
        await db.SaveChangesAsync();
        db.SysUserRoles.AddRange(new SysUserRole { SysUserId = requester.Id, SysRoleId = role.Id }, new SysUserRole { SysUserId = approver.Id, SysRoleId = role.Id });
        foreach (var operation in new[] { ExecutionOperationTypes.UpdateAttributes, ExecutionOperationTypes.Deactivate })
            db.ActionGovernancePolicies.Add(new ActionGovernancePolicy { Code = operation, Name = operation, EntityType = nameof(Position), OperationType = operation,
                ExecutionMode = "Governed", Status = "Active", RequiredApprovalCount = 1, ApprovalLevels = [new() { UserId = approver.PublicId }] });
        await db.SaveChangesAsync();
        return (requester, approver, position);
    }

    private static PositionLaborRoleModelService PositionService(SataxisDbContext db, SysUser user) =>
        new(db, PartialUpdateSqlFixture.Audit(db), new AccessChangeTaskApplicationService(db, new Actor(user)), new AccessImpactPopulationQuery(db), null!);

    private sealed class Actor(SysUser user) : ICurrentSysUserService
    {
        public long? SysUserId => user.Id;
        public Guid? SysUserPublicId => user.PublicId;
        public string Username => user.Username;
        public IReadOnlyList<string> Roles => [SysRoleCodes.SuperAdministrator];
        public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba de aprobación conjunta";
        public string CorrelationId => "aprobacion-conjunta";
        public string RequestPath => "/api/accesschangetasks";
        public string HttpMethod => "POST";
    }
}
