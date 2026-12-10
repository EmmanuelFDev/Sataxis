using Microsoft.EntityFrameworkCore;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker;

namespace SATAxis.Application.Tests;

public sealed partial class TemporaryPrimaryMovementSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("Alta")]
    [InlineData("Regla cambió")]
    [InlineData("Reutilización")]
    [InlineData("Reutilización aprobada")]
    [InlineData("Reutilización por nombre")]
    [InlineData("Colisión")]
    [InlineData("Nombre no literal")]
    [InlineData("Predeterminada")]
    public async Task WorkerResolvesFormalLogicalAccountsAccordingToPolicy(string scenarioName)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var scenario = await SeedRecipientMovementAsync(fixture);
        await using var db = fixture.CreateContext();
        var personId = scenario.Person.Id;
        var expectedName = $"auto.{scenario.Person.EmployeeNumber}";
        var source = await db.ExecutionQueueItems.SingleAsync(item => item.Id == scenario.OriginId);
        source.JobType = ExecutionQueueTypes.AccessModelReconciliation;
        source.RequestSource = FormalLogicalAccountCause.FormalLifecycleSource;
        source.EntityId = scenario.Target.Id;
        source.ResultJson = new PolicyAccessReconciliationCheckpoint(nameof(PersonOrganizationalAssignment), scenario.Target.Id,
            new Dictionary<long, PolicyAccessReconciliationScope>
            {
                [personId] = new([], [], [scenario.TargetPermission.Id], AccountIds: [scenario.Account.Id],
                    ReconcileAccountSelection: true, GrantTechnicalPermissionIds: [scenario.TargetPermission.Id])
            }).Write("{}");
        var scope = PolicyAccessReconciliationCheckpoint.Read(source.ResultJson)!.PersonScopes[personId];
        await TemporalAccessDestinationBinding.CaptureAsync(db, source, default);
        var usesKnownIdentity = scenarioName is "Reutilización" or "Reutilización aprobada";
        var sameUnlinkedName = scenarioName == "Reutilización por nombre";
        if (usesKnownIdentity)
            db.SystemParameters.Add(new SystemParameter { Key = LogicalAccountRecipientPolicy.ExistingLinkKey,
                Value = LogicalAccountRecipientPolicy.AutomaticLink });
        if (!usesKnownIdentity)
            (await db.Accounts.SingleAsync(row => row.Id == scenario.Account.Id)).Status = "Inactive";
        if (scenarioName != "Predeterminada")
            db.SystemParameters.Add(new SystemParameter { Key = LogicalAccountRecipientPolicy.ActionKey, Value = LogicalAccountRecipientPolicy.AttemptAutomatic });
        if (!usesKnownIdentity)
            db.SystemParameters.Add(new SystemParameter { Key = AccountNamePolicyResolver.GlobalExpressionKey,
                Value = scenarioName == "Nombre no literal" ? "*{{EmployeeNumber}}*" : "auto.{{EmployeeNumber}}" });
        if (scenarioName is "Colisión" or "Reutilización por nombre")
        {
            var occupied = new Account { Username = expectedName, TechnicalPlatformId = scenario.Account.TechnicalPlatformId,
                PersonId = scenarioName == "Reutilización por nombre" ? personId : null };
            occupied.NormalizeUsername();
            db.Accounts.Add(occupied);
            await db.SaveChangesAsync();
            // Una colisión pertenece al Conector. El nombre solo en otra Cuenta
            // de la misma Plataforma no autoriza reutilizarla ni bloquea el alta.
            if (!sameUnlinkedName)
                await AddExistingAccountIdentityAsync(db, occupied, await db.Connectors.SingleAsync());
        }
        var evaluation = new ExecutionQueueItem
        {
            JobType = ExecutionQueueTypes.AccessModelPersonReconciliation, EntityType = nameof(Person), EntityId = personId,
            ParentExecutionQueueItemId = source.Id, Status = ExecutionQueueStatuses.Running,
            LockedByWorkerName = "evaluacion-formal", LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10)
        };
        db.ExecutionQueueItems.Add(evaluation);
        await db.SaveChangesAsync();
        var actor = new WorkerCurrentSysUserService();
        var model = new ApplicationConnectorAccountRecipientAccessService(db, new EffectiveAccessCalculationService(db),
            new AccessGovernancePolicyService(db), PartialUpdateSqlFixture.Audit(db),
            modelTasks: new AccessChangeTaskApplicationService(db, actor), requester: actor);
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var result = await model.ReconcilePolicyAccountsByInternalIdAsync(personId, "Evaluación de Cuenta",
                internalOriginExecutionQueueItemId: evaluation.Id, reconciliationScope: scope);
            Assert.Equal("PendingAccountResolution", result.Outcome);
        }
        var incident = await db.AccessDeviations.SingleAsync();
        var jobs = await db.ExecutionQueueItems.Where(item => item.JobType == ExecutionQueueTypes.ResolveLogicalAccountRequirement).ToArrayAsync();
        Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
        if (scenarioName == "Predeterminada")
        {
            Assert.Empty(jobs);
            Assert.Equal(AccessDeviationStatuses.Open, incident.Status);
            db.SystemParameters.Add(new SystemParameter { Key = LogicalAccountRecipientPolicy.ActionKey,
                Value = LogicalAccountRecipientPolicy.AttemptAutomatic });
            await db.SaveChangesAsync();
            await model.ReconcilePolicyAccountsByInternalIdAsync(personId, "Reevaluación con política nueva",
                internalOriginExecutionQueueItemId: evaluation.Id, reconciliationScope: scope);
            Assert.False(await db.ExecutionQueueItems.AnyAsync(item => item.JobType == ExecutionQueueTypes.ResolveLogicalAccountRequirement));
            return;
        }
        var job = Assert.Single(jobs);
        Assert.Equal(evaluation.Id, job.ParentExecutionQueueItemId);
        var queue = new ExecutionQueueService(db);
        Assert.Null(await queue.ClaimNextAsync("worker-logico", TimeSpan.FromMinutes(5)));
        evaluation.Status = ExecutionQueueStatuses.Completed;
        await db.SaveChangesAsync();

        var approver = new SysUser { Username = "aprobador.automatico", Email = "aprobador@example.invalid", IsActive = true };
        var role = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administración", IsActive = true };
        db.AddRange(approver, role);
        await db.SaveChangesAsync();
        db.SysUserRoles.Add(new SysUserRole { SysUserId = approver.Id, SysRoleId = role.Id });
        var create = scenarioName is "Alta" or "Regla cambió" || sameUnlinkedName;
        var requiresApproval = create || scenarioName == "Reutilización aprobada";
        db.ActionGovernancePolicies.Add(new ActionGovernancePolicy
        {
            Code = "CUENTA-AUTOMATICA", Name = "Gobierno de Cuenta automática", EntityType = nameof(Account),
            OperationType = create ? ExecutionOperationTypes.Create : ExecutionOperationTypes.UpdateConnectors,
            ExecutionMode = requiresApproval ? ActionExecutionModes.Governed : ActionExecutionModes.Immediate,
            RequiredApprovalCount = requiresApproval ? 1 : 0, ApprovalLevels = requiresApproval ? [new() { UserId = approver.PublicId }] : [], Status = "Active"
        });
        await db.SaveChangesAsync();
        var claimed = await queue.ClaimNextAsync("worker-logico", TimeSpan.FromMinutes(5));
        Assert.Equal(job.PublicId, claimed?.PublicId);
        var automatic = await model.ResolveLogicalAccountRequirementByInternalIdAsync(job.Id);
        if (scenarioName is "Colisión" or "Nombre no literal")
        {
            Assert.Equal("ManualRequired", automatic.Outcome);
            Assert.Equal(AccessDeviationStatuses.Open, (await db.AccessDeviations.AsNoTracking().SingleAsync()).Status);
            Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
            Assert.Equal(scenarioName == "Colisión" ? 2 : 1, await db.Accounts.CountAsync());
            return;
        }
        if (requiresApproval)
        {
            Assert.Equal("AwaitingAccountApplication", automatic.Outcome);
            var retry = await model.ResolveLogicalAccountRequirementByInternalIdAsync(job.Id);
            Assert.Equal(automatic, retry);
            Assert.Equal(sameUnlinkedName ? 2 : 1, await db.Accounts.CountAsync());
            Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
            var proposal = await db.ExecutionQueueItems.SingleAsync(item => item.PublicId == automatic.ApprovalTaskId);
            Assert.Equal(create ? ExecutionOperationTypes.Create : ExecutionOperationTypes.UpdateConnectors, proposal.OperationType);
            var workflow = await db.ApprovalWorkflows.SingleAsync();
            var decision = await new AccessChangeTaskApplicationService(db, new LogicalContinuationActor(approver))
                .ApproveAsync(proposal.PublicId, new("Autorizar la Cuenta lógica", workflow.PublicId));
            Assert.Equal(UseCaseHttpStatus.Ok, decision.Status);
            proposal.Status = ExecutionQueueStatuses.Running;
            await db.SaveChangesAsync();
            if (scenarioName == "Regla cambió")
            {
                var namePolicy = await db.SystemParameters.SingleAsync(row => row.Key == AccountNamePolicyResolver.GlobalExpressionKey);
                namePolicy.Value = "otra.{{EmployeeNumber}}";
                await db.SaveChangesAsync();
                namePolicy.Value = "auto.{{EmployeeNumber}}";
                await db.SaveChangesAsync();
                var conflict = await Assert.ThrowsAsync<InvalidOperationException>(() => model.ApplyCreationPlanByInternalIdAsync(proposal.Id));
                Assert.Contains("regla de nombres", conflict.Message);
                Assert.Single(await db.Accounts.ToArrayAsync());
                Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
                Assert.Equal(AccessDeviationStatuses.Open, (await db.AccessDeviations.AsNoTracking().SingleAsync()).Status);
                return;
            }
            await model.ApplyCreationPlanByInternalIdAsync(proposal.Id);
            await model.ApplyCreationPlanByInternalIdAsync(proposal.Id);
        }
        else Assert.Equal("Resolved", automatic.Outcome);

        var usesLiteralName = create || scenarioName == "Reutilización por nombre";
        var created = await db.ApplicationConnectorAccountRecipients.Where(row => row.BusinessApplicationConnectorId == scenario.TargetRelation.Id)
            .Select(row => row.AccountTechnicalConnection.Account).SingleAsync();
        Assert.NotNull(created);
        Assert.Equal(usesLiteralName ? expectedName : scenario.Account.Username, created.Username);
        Assert.False(created.IsMainAccount);
        Assert.False(created.IsPrivileged);
        if (create) Assert.Equal("Automática SATAxis", created.Source);
        Assert.Equal(sameUnlinkedName ? 3 : usesLiteralName ? 2 : 1, await db.Accounts.CountAsync());
        Assert.Equal(AccessDeviationStatuses.Closed, (await db.AccessDeviations.AsNoTracking().SingleAsync()).Status);
        var tasks = await db.AccessRemediationTasks.ToArrayAsync();
        Assert.Equal(usesLiteralName ? 1 : 0, tasks.Count(task => task.RemediationType == "GovernedAccountResolveOrLink"));
        var grant = Assert.Single(tasks.Where(task => task.RemediationType != "GovernedAccountResolveOrLink"));
        Assert.Equal(scenario.TargetPermission.Id, grant.TechnicalPermissionId);
        Assert.Equal(created.Id, grant.AccountId);
        Assert.Equal("GovernedPermissionGrant", grant.RemediationType);
        Assert.Equal("AlreadyResolved", (await model.ResolveLogicalAccountRequirementByInternalIdAsync(job.Id)).Outcome);
    }
}
