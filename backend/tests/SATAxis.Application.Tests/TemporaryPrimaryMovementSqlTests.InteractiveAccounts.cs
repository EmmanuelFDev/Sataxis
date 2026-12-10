using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker;

namespace SATAxis.Application.Tests;

public sealed partial class TemporaryPrimaryMovementSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("Identidad del Conector")]
    [InlineData("Nombre único")]
    [InlineData("Identidad modificada")]
    [InlineData("Ambiguo")]
    public async Task InteractivePreviewReusesOnlyTheProposedCompatibleAccount(string scenarioName)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var scenario = await SeedRecipientMovementAsync(fixture, applyMovement: false, directTarget: true,
            ambiguous: scenarioName == "Ambiguo");
        await using var db = fixture.CreateContext();
        var requester = new SysUser { Username = "reutilizar.192", Email = "reutilizar192@example.invalid", IsActive = true };
        db.AddRange(requester, ImmediatePositionAssignmentPolicy(),
            new ActionGovernancePolicy { Code = "ALTA-192", Name = "Crear Cuenta lógica",
                EntityType = nameof(Account), OperationType = ExecutionOperationTypes.Create,
                ExecutionMode = ActionExecutionModes.Immediate, Status = "Active" },
            new ActionGovernancePolicy { Code = "VINCULO-192", Name = "Vincular Cuenta lógica",
                EntityType = nameof(Account), OperationType = ExecutionOperationTypes.UpdateConnectors,
                ExecutionMode = ActionExecutionModes.Immediate, Status = "Active" });
        var candidate = await db.Accounts.SingleAsync(account => account.Id == scenario.Account.Id);
        if (scenarioName == "Nombre único")
        {
            var identity = await db.AccountTechnicalConnections.SingleAsync();
            identity.IsDeleted = true;
            candidate.Username = "cuenta." + scenario.Person.EmployeeNumber;
            candidate.NormalizeUsername();
            db.Add(new SystemParameter { Key = AccountNamePolicyResolver.GlobalExpressionKey, Value = "cuenta.{{EmployeeNumber}}" });
        }
        await db.SaveChangesAsync();

        var command = await CreateInteractiveAssignmentRequestAsync(db, scenario);
        var service = Service(db);
        var preview = await service.PreviewAssignmentApprovalAsync(command, requester.PublicId);
        var row = Assert.Single(Assert.IsType<ApprovalPreviewDto>(preview.Value).LogicalAccountRequirements!);
        if (scenarioName == "Ambiguo")
        {
            Assert.Equal(LogicalAccountRequirementStatus.AmbiguousAccount, row.Status);
            Assert.Null(row.ReusableAccountId);
            Assert.Null(row.ProposedName);
            var invalid = await service.CreateAsync(command with { LogicalAccountDecisions =
                [new(row.ApplicationId, row.ConnectorId, row.IsReturn, row.PreviewVersion, LogicalAccountDecisionMode.Automatic)]
            });
            Assert.Equal(UseCaseHttpStatus.BadRequest, invalid.Status);
            Assert.Empty(await db.ExecutionQueueItems.Where(item => item.JobType == ExecutionQueueTypes.ResolveLogicalAccountRequirement).ToArrayAsync());
            return;
        }
        Assert.Equal(scenarioName == "Nombre único" ? LogicalAccountRequirementStatus.MissingAccount : LogicalAccountRequirementStatus.ReusableAccount, row.Status);
        Assert.Equal(scenarioName == "Nombre único" ? (Guid?)null : candidate.PublicId, row.ReusableAccountId);
        Assert.Equal(candidate.Username, row.ProposedName);
        Assert.False(await db.ApplicationConnectorAccountRecipients.AnyAsync(link => link.BusinessApplicationConnectorId == scenario.TargetRelation.Id));
        Assert.Equal(UseCaseHttpStatus.Created, (await service.CreateAsync(command with { LogicalAccountDecisions =
            [new(row.ApplicationId, row.ConnectorId, row.IsReturn, row.PreviewVersion, LogicalAccountDecisionMode.Automatic)]
        })).Status);

        var (model, job) = await PrepareInteractiveAccountJobAsync(db, scenario.Person.Id);
        if (scenarioName == "Identidad modificada")
        {
            candidate.IdentityRevision = Guid.NewGuid();
            await db.SaveChangesAsync();
        }
        var resolution = await model.ResolveLogicalAccountRequirementByInternalIdAsync(job.Id);
        Assert.Equal(scenarioName == "Identidad modificada" ? "ManualRequired" : "Resolved", resolution.Outcome);
        if (scenarioName == "Nombre único")
        {
            var created = Assert.Single(await db.Accounts.Where(account => account.Id != candidate.Id).ToArrayAsync());
            Assert.Equal(candidate.Username, created.Username);
            Assert.Equal(created.Id, await db.ApplicationConnectorAccountRecipients.Where(link => link.BusinessApplicationConnectorId == scenario.TargetRelation.Id)
                .Select(link => link.AccountTechnicalConnection.AccountId).SingleAsync());
            return;
        }
        Assert.Equal(candidate.Id, Assert.Single(await db.Accounts.ToArrayAsync()).Id);
        var target = await db.ApplicationConnectorAccountRecipients
            .Where(link => link.BusinessApplicationConnectorId == scenario.TargetRelation.Id)
            .Select(link => (long?)link.AccountTechnicalConnection.AccountId).SingleOrDefaultAsync();
        Assert.Equal(scenarioName == "Identidad modificada" ? (long?)null : candidate.Id, target);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task InteractiveManualDraftWaitsForAccountApprovalBeforeCreatingAndContinuing()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var scenario = await SeedRecipientMovementAsync(fixture, applyMovement: false, directTarget: true);
        await using var db = fixture.CreateContext();
        var requester = new SysUser { Username = "manual.192", Email = "manual192@example.invalid", IsActive = true };
        var approver = new SysUser { Username = "aprobador.192", Email = "apr192@example.invalid", IsActive = true };
        var role = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administración", IsActive = true };
        db.AddRange(requester, approver, role, ImmediatePositionAssignmentPolicy());
        (await db.Accounts.SingleAsync()).Status = "Inactive";
        await db.SaveChangesAsync();
        db.SysUserRoles.AddRange(new SysUserRole { SysUserId = requester.Id, SysRoleId = role.Id },
            new SysUserRole { SysUserId = approver.Id, SysRoleId = role.Id });
        db.ActionGovernancePolicies.Add(new ActionGovernancePolicy
        {
            Code = "MANUAL-192", Name = "Aprobar Cuenta", EntityType = nameof(Account), OperationType = ExecutionOperationTypes.Create,
            ExecutionMode = ActionExecutionModes.Governed, RequiredApprovalCount = 1,
            ApprovalLevels = [new() { UserId = approver.PublicId }], Status = "Active"
        });
        await db.SaveChangesAsync();
        var actor = new LogicalContinuationActor(requester);
        var service = new PersonOrganizationalAssignmentLifecycleService(db, PartialUpdateSqlFixture.Audit(db),
            new AccessChangeTaskApplicationService(db, actor), currentSysUser: actor);
        var command = await CreateInteractiveAssignmentRequestAsync(db, scenario);
        var preview = await service.PreviewAssignmentApprovalAsync(command, requester.PublicId);
        var row = Assert.Single(Assert.IsType<ApprovalPreviewDto>(preview.Value).LogicalAccountRequirements!);
        const string reason = "Motivo del alta manual de Cuenta";
        var decision = new LogicalAccountRequirementDecision(row.ApplicationId, row.ConnectorId, row.IsReturn, row.PreviewVersion,
            LogicalAccountDecisionMode.Manual, ManualAccount: new("cuenta_elegida", "Dominio", "Observaciones", true, false, reason));
        var invalid = await service.CreateAsync(command with { LogicalAccountDecisions = [decision with { ManualAccount = null }] });
        Assert.Equal(UseCaseHttpStatus.BadRequest, invalid.Status);
        Assert.Equal(UseCaseHttpStatus.Created, (await service.CreateAsync(command with { LogicalAccountDecisions = [decision] })).Status);
        Assert.Single(await db.Accounts.ToArrayAsync());

        var (model, job) = await PrepareInteractiveAccountJobAsync(db, scenario.Person.Id);
        var pending = await model.ResolveLogicalAccountRequirementByInternalIdAsync(job.Id);
        Assert.Equal("AwaitingAccountApplication", pending.Outcome);
        Assert.Equal(pending, await model.ResolveLogicalAccountRequirementByInternalIdAsync(job.Id));
        Assert.Single(await db.Accounts.ToArrayAsync());
        Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
        var task = await db.ExecutionQueueItems.SingleAsync(item => item.PublicId == pending.ApprovalTaskId);
        Assert.Equal(reason, OperationReasonContextStorage.ReadReason(task.PayloadJson));
        Assert.Equal(requester.PublicId, OperationReasonContextStorage.ReadReused(task.PayloadJson, task.PublicId)?.AuthorUserId);

        var workflow = await db.ApprovalWorkflows.SingleAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await new AccessChangeTaskApplicationService(db, new LogicalContinuationActor(approver))
            .ApproveAsync(task.PublicId, new("Autorizar alta manual", workflow.PublicId))).Status);
        task.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        await model.ApplyCreationPlanByInternalIdAsync(task.Id);
        await model.ApplyCreationPlanByInternalIdAsync(task.Id);
        var created = Assert.Single(await db.Accounts.Where(account => account.Username == "cuenta_elegida").ToArrayAsync());
        Assert.Equal("Manual SATAxis", created.Source);
        Assert.Equal("Dominio", created.Domain);
        Assert.Equal("Observaciones", created.Notes);
        Assert.True(created.IsPrivileged);
        Assert.False(created.IsMainAccount);
        var continuation = await db.ExecutionQueueItems.SingleAsync(item => item.RequestSource == FormalLogicalAccountCause.ContinuationSource);
        var scope = PolicyAccessReconciliationCheckpoint.Read(continuation.ResultJson)!.PersonScopes[scenario.Person.Id];
        Assert.Equal(new[] { created.Id }, scope.AccountIds);
        Assert.Equal(new[] { scenario.TargetPermission.Id }, scope.GrantTechnicalPermissionIds);
    }

    private static ActionGovernancePolicy ImmediatePositionAssignmentPolicy() => new()
    {
        Code = "ASIGNACION-192", Name = "Alta formal", EntityType = nameof(Person),
        OperationType = ExecutionOperationTypes.AssignOrganizationalPosition,
        ExecutionMode = ActionExecutionModes.Immediate, Status = "Active"
    };

    private static async Task<CreatePersonOrganizationalAssignmentRequest> CreateInteractiveAssignmentRequestAsync(
        SataxisDbContext db, RecipientMovementScenario scenario)
    {
        var pairId = await db.OrganizationUnitPositions.Where(row => row.Id == scenario.Target.OrganizationUnitPositionId)
            .Select(row => row.PublicId).SingleAsync();
        return new(scenario.Person.PublicId, pairId, false, DateTimeOffset.UtcNow.AddMinutes(-1), null);
    }

    private static async Task<(ApplicationConnectorAccountRecipientAccessService Model, ExecutionQueueItem Job)>
        PrepareInteractiveAccountJobAsync(SataxisDbContext db, long personId)
    {
        var origin = await db.ExecutionQueueItems.SingleAsync(item => item.RequestSource == PersonDefinitionContinuation.Source);
        var evaluation = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelPersonReconciliation,
            EntityType = nameof(Person), EntityId = personId, ParentExecutionQueueItemId = origin.Id, Status = ExecutionQueueStatuses.Running };
        db.Add(evaluation);
        await db.SaveChangesAsync();
        var worker = new WorkerCurrentSysUserService();
        var model = new ApplicationConnectorAccountRecipientAccessService(db, new EffectiveAccessCalculationService(db),
            new AccessGovernancePolicyService(db), PartialUpdateSqlFixture.Audit(db),
            modelTasks: new AccessChangeTaskApplicationService(db, worker), requester: worker);
        var scope = PolicyAccessReconciliationCheckpoint.Read(origin.ResultJson)!.PersonScopes[personId];
        var result = await model.ReconcilePolicyAccountsByInternalIdAsync(personId, "Evaluar necesidad de Cuenta de la asignación",
            internalOriginExecutionQueueItemId: evaluation.Id, reconciliationScope: scope);
        Assert.True(result.Outcome == "PendingAccountResolution", JsonSerializer.Serialize(new { result.Outcome, result.Message }));
        var job = await db.ExecutionQueueItems.SingleAsync(item => item.JobType == ExecutionQueueTypes.ResolveLogicalAccountRequirement);
        origin.Status = ExecutionQueueStatuses.Completed;
        evaluation.Status = ExecutionQueueStatuses.Completed;
        job.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        return (model, job);
    }
}
