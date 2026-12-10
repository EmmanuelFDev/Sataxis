using System.Text.Json;
using SATAxis.Application.Common;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.AccountDiscovery;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker;

namespace SATAxis.Application.Tests;

public sealed partial class TemporaryPrimaryMovementSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("OtherConnector")]
    [InlineData("OtherConnection")]
    [InlineData("UnlinkedName")]
    [InlineData("ExactConnector")]
    [InlineData("OtherOwner")]
    [InlineData("Conflict")]
    public async Task LogicalAccountCandidateUsesOnlyTheExactConnectorAndNeverPlatformOrName(string scenario)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedRecipientMovementAsync(fixture, applyMovement: false, directTarget: true);
        await using var db = fixture.CreateContext();
        var identity = await db.AccountTechnicalConnections.SingleAsync();
        var original = await db.Connectors.SingleAsync();
        var connector = new Connector { Code = "DESTINO-EXACTO", Name = "Conector de destino", TechnicalConnectionId = original.TechnicalConnectionId };
        db.Add(connector); await db.SaveChangesAsync();
        db.Add(new BusinessApplicationConnector { BusinessApplicationId = seed.TargetRelation.BusinessApplicationId, ConnectorId = connector.Id });
        (await db.TechnicalPermissions.SingleAsync(row => row.Id == seed.TargetPermission.Id)).ConnectorId = connector.Id;
        var account = await db.Accounts.SingleAsync();
        account.Username = "cuenta." + seed.Person.EmployeeNumber; account.NormalizeUsername();
        db.Add(new SystemParameter { Key = AccountNamePolicyResolver.GlobalExpressionKey, Value = "cuenta.{{EmployeeNumber}}" });
        if (scenario is "ExactConnector" or "OtherOwner" or "Conflict") identity.ConnectorId = connector.Id;
        if (scenario == "Conflict") identity.ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Conflict;
        if (scenario == "UnlinkedName") identity.IsDeleted = true;
        if (scenario == "OtherConnection")
        {
            var connection = new TechnicalConnection { Code = "OTRA-CONEXION", Name = "Otra Conexión Técnica", TechnicalPlatformId = account.TechnicalPlatformId };
            db.Add(connection); await db.SaveChangesAsync();
            var foreign = new Connector { Code = "OTRO-CONECTOR", Name = "Otro Conector", TechnicalConnectionId = connection.Id };
            db.Add(foreign); await db.SaveChangesAsync();
            await AddExistingAccountIdentityAsync(db, account, foreign);
        }
        if (scenario == "OtherOwner")
        {
            var other = new Person { EmployeeNumber = "OTRA-PERSONA", FirstName = "Otra", LastName = "Persona" };
            db.Add(other); await db.SaveChangesAsync(); account.PersonId = other.Id;
        }
        await db.SaveChangesAsync();
        var at = DateTimeOffset.UtcNow.AddMinutes(1);
        var rows = await new LogicalAccountRequirementPlanner(db).ForFormalAssignmentAsync(seed.Person.Id, at,
            new(seed.Target.OrganizationUnitPositionId, null, seed.Source.Id), at, default);
        var row = Assert.Single(rows);
        Assert.Equal(connector.PublicId, row.ConnectorId);
        Assert.NotNull(row.TechnicalConnectionName);
        Assert.Equal(await db.TechnicalConnections.Where(connection => connection.Id == connector.TechnicalConnectionId).Select(connection => connection.PublicId).SingleAsync(), row.TechnicalConnectionId);
        if (scenario == "ExactConnector")
        {
            Assert.Equal(LogicalAccountRequirementStatus.ReusableAccount, row.Status);
            Assert.Equal(account.PublicId, Assert.Single(row.Candidates!).AccountId);
            Assert.False(row.AutomaticExistingLink);
            await Assert.ThrowsAsync<ResourceVersionConflictException>(() => LogicalAccountDecisionValidation.AcceptAsync(db, null, [], rows, default));
            var accepted = Assert.Single(await LogicalAccountDecisionValidation.AcceptAsync(db, null,
                [new(row.ApplicationId, row.ConnectorId, row.IsReturn, row.PreviewVersion, LogicalAccountDecisionMode.Reuse,
                    ExistingAccountId: account.PublicId)], rows, default));
            Assert.Equal(LogicalAccountDecisionMode.Reuse, accepted.Mode);
            Assert.Equal(account.PublicId, accepted.ReusableAccountId);
        }
        else
        {
            Assert.Empty(row.Candidates!); Assert.Null(row.ReusableAccountId); Assert.False(row.AutomaticExistingLink);
            Assert.Equal(scenario == "Conflict" ? LogicalAccountRequirementStatus.UnavailableRecipient : LogicalAccountRequirementStatus.MissingAccount, row.Status);
            if (scenario is "OtherConnector" or "OtherConnection" or "UnlinkedName") Assert.Equal(account.Username, row.ProposedName);
            if (scenario == "OtherOwner") { Assert.Null(row.ProposedName); Assert.Contains("Conector", row.NameIssue); }
            await Assert.ThrowsAsync<ResourceVersionConflictException>(() => LogicalAccountDecisionValidation.AcceptAsync(db, null,
                [new(row.ApplicationId, row.ConnectorId, row.IsReturn, row.PreviewVersion, LogicalAccountDecisionMode.Reuse,
                    ExistingAccountId: account.PublicId)], rows, default));
        }
        Assert.Single(await db.Accounts.ToArrayAsync());
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false, false)] [InlineData(false, true)] [InlineData(true, false)] [InlineData(true, true)]
    public async Task ExistingLinkPolicyIsIndependentOfUnattendedAccountCreation(bool automaticLink, bool automaticCreation)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedRecipientMovementAsync(fixture, directTarget: true);
        await using var db = fixture.CreateContext();
        (await db.Accounts.SingleAsync()).IsMainAccount = true;
        db.AddRange(new SystemParameter { Key = LogicalAccountRecipientPolicy.ExistingLinkKey,
                Value = automaticLink ? LogicalAccountRecipientPolicy.AutomaticLink : LogicalAccountRecipientPolicy.ExplicitLink },
            new SystemParameter { Key = LogicalAccountRecipientPolicy.ActionKey,
                Value = automaticCreation ? LogicalAccountRecipientPolicy.AttemptAutomatic : LogicalAccountRecipientPolicy.AssignIncident },
            new ActionGovernancePolicy { Code = "VINCULAR-EXISTENTE", Name = "Vínculo de Cuenta existente", EntityType = nameof(Account),
                OperationType = ExecutionOperationTypes.UpdateConnectors, Operations = { new() { OperationType = ExecutionOperationTypes.UpdateConnectors } }, Status = "Active", ExecutionMode = ActionExecutionModes.Immediate });
        var origin = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelReconciliation,
            OperationType = ExecutionOperationTypes.Move, EntityType = nameof(PersonOrganizationalAssignment), EntityId = seed.Target.Id,
            RequestSource = FormalLogicalAccountCause.FormalLifecycleSource, Status = ExecutionQueueStatuses.Completed };
        db.Add(origin); await db.SaveChangesAsync();
        await new OrganizationalAssignmentReconciliationCheckpointService(db).CaptureAsync(origin, seed.Person.Id, seed.Target.Id, seed.Source.Id, default);
        var scope = PolicyAccessReconciliationCheckpoint.Read(origin.ResultJson)!.PersonScopes[seed.Person.Id];
        var evaluation = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelPersonReconciliation,
            EntityType = nameof(Person), EntityId = seed.Person.Id, ParentExecutionQueueItemId = origin.Id, Status = ExecutionQueueStatuses.Running };
        db.Add(evaluation); await db.SaveChangesAsync();
        var worker = new WorkerCurrentSysUserService();
        var model = new ApplicationConnectorAccountRecipientAccessService(db, new EffectiveAccessCalculationService(db),
            new AccessGovernancePolicyService(db), PartialUpdateSqlFixture.Audit(db),
            modelTasks: new AccessChangeTaskApplicationService(db, worker), requester: worker);
        var outcome = await model.ReconcilePolicyAccountsByInternalIdAsync(seed.Person.Id, "Revisar política de vínculo",
            internalOriginExecutionQueueItemId: evaluation.Id, reconciliationScope: scope);
        Assert.Equal("PendingAccountResolution", outcome.Outcome);
        var jobs = await db.ExecutionQueueItems.Where(row => row.JobType == ExecutionQueueTypes.ResolveLogicalAccountRequirement).ToArrayAsync();
        Assert.Equal(automaticLink ? 1 : 0, jobs.Length);
        Assert.False(await db.ApplicationConnectorAccountRecipients.AnyAsync(row => row.BusinessApplicationConnectorId == seed.TargetRelation.Id));
        if (automaticLink)
        {
            evaluation.Status = ExecutionQueueStatuses.Completed; await db.SaveChangesAsync();
            var job = Assert.Single(jobs); job.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
            Assert.Equal("Resolved", (await model.ResolveLogicalAccountRequirementByInternalIdAsync(job.Id)).Outcome);
            Assert.Equal(seed.Account.Id, (await db.ApplicationConnectorAccountRecipients.SingleAsync(row => row.BusinessApplicationConnectorId == seed.TargetRelation.Id)).AccountTechnicalConnection.AccountId);
        }
        Assert.Single(await db.Accounts.ToArrayAsync());
        Assert.True((await db.Accounts.SingleAsync()).IsMainAccount);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task InteractiveReuseSelectsAnExactCandidateAndRejectsAChangedLinkPolicyPreview()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedRecipientMovementAsync(fixture, applyMovement: false, directTarget: true, ambiguous: true);
        await using var db = fixture.CreateContext();
        var actor = new SysUser { Username = "selector.192", Email = "selector@example.invalid", IsActive = true };
        var policy = new SystemParameter { Key = LogicalAccountRecipientPolicy.ExistingLinkKey, Value = LogicalAccountRecipientPolicy.AutomaticLink };
        db.AddRange(actor, policy, ImmediatePositionAssignmentPolicy(), new ActionGovernancePolicy { Code = "REUTILIZAR-192", Name = "Reutilizar Cuenta",
            EntityType = nameof(Account), OperationType = ExecutionOperationTypes.UpdateConnectors, Operations = { new() { OperationType = ExecutionOperationTypes.UpdateConnectors } }, Status = "Active", ExecutionMode = ActionExecutionModes.Immediate });
        await db.SaveChangesAsync();
        var command = await CreateInteractiveAssignmentRequestAsync(db, seed);
        var service = Service(db);
        var row = Assert.Single(Assert.IsType<ApprovalPreviewDto>((await service.PreviewAssignmentApprovalAsync(command, actor.PublicId)).Value).LogicalAccountRequirements!);
        Assert.Equal(2, row.Candidates!.Count); Assert.False(row.AutomaticExistingLink);
        var chosen = row.Candidates.Single(candidate => candidate.AccountId != seed.Account.PublicId);
        policy.Value = LogicalAccountRecipientPolicy.ExplicitLink; await db.SaveChangesAsync();
        var stale = await service.CreateAsync(command with { LogicalAccountDecisions = [new(row.ApplicationId, row.ConnectorId, row.IsReturn,
            row.PreviewVersion, LogicalAccountDecisionMode.Reuse, ExistingAccountId: chosen.AccountId)] });
        Assert.Equal(UseCaseHttpStatus.Conflict, stale.Status);
        var current = Assert.Single(Assert.IsType<ApprovalPreviewDto>((await service.PreviewAssignmentApprovalAsync(command, actor.PublicId)).Value).LogicalAccountRequirements!);
        Assert.NotEqual(row.PreviewVersion, current.PreviewVersion);
        Assert.Equal(UseCaseHttpStatus.Created, (await service.CreateAsync(command with { LogicalAccountDecisions =
            [new(current.ApplicationId, current.ConnectorId, current.IsReturn, current.PreviewVersion, LogicalAccountDecisionMode.Reuse,
                ExistingAccountId: chosen.AccountId)] })).Status);
        var assignment = await RunningAsync(db, ExecutionOperationTypes.AssignRelation, nameof(Person));
        await service.ApplyDefinitionByInternalTaskIdAsync(assignment);
        await new ExecutionQueueService(db).CompleteOwnedByInternalIdAsync(assignment, "prueba-movimientos", new(true));
        db.ChangeTracker.Clear();
        var (model, job) = await PrepareInteractiveAccountJobAsync(db, seed.Person.Id);
        var outcome = await model.ResolveLogicalAccountRequirementByInternalIdAsync(job.Id);
        Assert.Equal("AwaitingAccountApplication", outcome.Outcome);
        var preparation = await db.ExecutionQueueItems.SingleAsync(item => item.PublicId == outcome.ApprovalTaskId);
        Assert.Equal(ExecutionOperationTypes.UpdateConnectors, preparation.OperationType);
        Assert.Empty(await db.ApplicationConnectorAccountRecipients.Where(link => link.BusinessApplicationConnectorId == seed.TargetRelation.Id).ToArrayAsync());
        preparation.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        await model.ApplyCreationPlanByInternalIdAsync(preparation.Id);
        var selectedAccount = await db.ApplicationConnectorAccountRecipients.Where(link => link.BusinessApplicationConnectorId == seed.TargetRelation.Id)
            .Select(link => link.AccountTechnicalConnection.Account).SingleAsync();
        Assert.NotNull(selectedAccount);
        Assert.Equal(chosen.AccountId, selectedAccount.PublicId);
        Assert.Equal(2, await db.Accounts.CountAsync());
    }

    private static async Task AddExistingAccountIdentityAsync(SATAxis.Infrastructure.Data.SataxisDbContext db, Account account, Connector connector)
    {
        db.Add(new AccountTechnicalConnection { AccountId = account.Id, ConnectorId = connector.Id,
            TechnicalConnectionId = connector.TechnicalConnectionId, ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.PendingResolution });
        await db.SaveChangesAsync();
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task IncidentCandidateListAndCommandRejectAnotherConnectorOnTheSamePlatform()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedRecipientMovementAsync(fixture, directTarget: true);
        await using var db = fixture.CreateContext();
        var connector = await db.Connectors.SingleAsync();
        var foreign = new Connector { Code = "AJENO-192", Name = "Otro Conector", TechnicalConnectionId = connector.TechnicalConnectionId };
        db.Add(foreign); await db.SaveChangesAsync();
        var other = new Account { PersonId = seed.Person.Id, TechnicalPlatformId = seed.Account.TechnicalPlatformId,
            Username = seed.Account.Username, Domain = "OTRO", Status = "Active", AccountType = "Named" };
        other.NormalizeUsername(); db.Add(other); await db.SaveChangesAsync();
        await AddExistingAccountIdentityAsync(db, other, foreign);
        var incident = new AccessDeviation { PersonId = seed.Person.Id, BusinessApplicationId = seed.TargetRelation.BusinessApplicationId,
            BusinessApplicationConnectorId = seed.TargetRelation.Id, TechnicalPlatformId = seed.Account.TechnicalPlatformId,
            DeviationType = AccessDeviationTypes.MissingRecipientAccount, Status = AccessDeviationStatuses.Open, Description = "Receptor pendiente" };
        db.Add(incident); await db.SaveChangesAsync();
        var candidate = Assert.Single(await new AccessDeviationQueryService(db, null!).GetRecipientAccountsAsync(incident.PublicId));
        Assert.Equal(seed.Account.PublicId, candidate.Id); Assert.Equal(connector.PublicId, candidate.ConnectorId);
        Assert.Equal(connector.Name, candidate.ConnectorName); Assert.NotEmpty(candidate.TechnicalConnectionName);
        var worker = new WorkerCurrentSysUserService();
        var model = new ApplicationConnectorAccountRecipientAccessService(db, new EffectiveAccessCalculationService(db),
            new AccessGovernancePolicyService(db), PartialUpdateSqlFixture.Audit(db),
            modelTasks: new AccessChangeTaskApplicationService(db, worker), requester: worker);
        var originalTasks = await db.ExecutionQueueItems.CountAsync();
        var rejected = await model.ResolveRecipientAccountDeviationAsync(incident.PublicId,
            new(other.PublicId, "Intento de otro Conector") { RowVersion = incident.RowVersion });
        Assert.Equal(UseCaseHttpStatus.Conflict, rejected.Status);
        Assert.Equal(originalTasks, await db.ExecutionQueueItems.CountAsync());
        Assert.False(await db.ApplicationConnectorAccountRecipients.AnyAsync(link => link.BusinessApplicationConnectorId == seed.TargetRelation.Id));
        Assert.False(await db.AccountTechnicalConnections.AnyAsync(identity => identity.AccountId == other.Id && identity.ConnectorId == connector.Id));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ChangingExistingLinkPolicyStopsAnUnappliedAutomaticProposal()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedRecipientMovementAsync(fixture, directTarget: true);
        await using var db = fixture.CreateContext();
        var policy = new SystemParameter { Key = LogicalAccountRecipientPolicy.ExistingLinkKey, Value = LogicalAccountRecipientPolicy.AutomaticLink };
        db.Add(policy);
        var origin = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelReconciliation,
            OperationType = ExecutionOperationTypes.Move, EntityType = nameof(PersonOrganizationalAssignment), EntityId = seed.Target.Id,
            RequestSource = FormalLogicalAccountCause.FormalLifecycleSource, Status = ExecutionQueueStatuses.Completed };
        db.Add(origin); await db.SaveChangesAsync();
        await new OrganizationalAssignmentReconciliationCheckpointService(db).CaptureAsync(origin, seed.Person.Id, seed.Target.Id, seed.Source.Id, default);
        var scope = PolicyAccessReconciliationCheckpoint.Read(origin.ResultJson)!.PersonScopes[seed.Person.Id];
        var evaluation = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelPersonReconciliation,
            EntityType = nameof(Person), EntityId = seed.Person.Id, ParentExecutionQueueItemId = origin.Id, Status = ExecutionQueueStatuses.Running };
        db.Add(evaluation); await db.SaveChangesAsync();
        var worker = new WorkerCurrentSysUserService();
        var model = new ApplicationConnectorAccountRecipientAccessService(db, new EffectiveAccessCalculationService(db),
            new AccessGovernancePolicyService(db), PartialUpdateSqlFixture.Audit(db),
            modelTasks: new AccessChangeTaskApplicationService(db, worker), requester: worker);
        Assert.Equal("PendingAccountResolution", (await model.ReconcilePolicyAccountsByInternalIdAsync(seed.Person.Id, "Preparar vínculo automático",
            internalOriginExecutionQueueItemId: evaluation.Id, reconciliationScope: scope)).Outcome);
        evaluation.Status = ExecutionQueueStatuses.Completed;
        var job = await db.ExecutionQueueItems.SingleAsync(item => item.JobType == ExecutionQueueTypes.ResolveLogicalAccountRequirement);
        job.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        var pending = await model.ResolveLogicalAccountRequirementByInternalIdAsync(job.Id);
        Assert.Equal("AwaitingAccountApplication", pending.Outcome);
        var proposal = await db.ExecutionQueueItems.SingleAsync(item => item.PublicId == pending.ApprovalTaskId);
        Assert.Equal(origin.Id, proposal.ParentExecutionQueueItemId);
        var independentTasks = await db.AccessRemediationTasks.OrderBy(task => task.Id).Select(task => task.Id).ToArrayAsync();
        policy.Value = LogicalAccountRecipientPolicy.ExplicitLink;
        proposal.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        var rejected = await Assert.ThrowsAsync<InvalidOperationException>(() => model.ApplyCreationPlanByInternalIdAsync(proposal.Id));
        Assert.Contains("política", rejected.Message, StringComparison.OrdinalIgnoreCase);
        Assert.False(await db.ApplicationConnectorAccountRecipients.AnyAsync(link => link.BusinessApplicationConnectorId == seed.TargetRelation.Id));
        Assert.Single(await db.Accounts.ToArrayAsync());
        Assert.Equal(independentTasks, await db.AccessRemediationTasks.OrderBy(task => task.Id).Select(task => task.Id).ToArrayAsync());
    }
}
