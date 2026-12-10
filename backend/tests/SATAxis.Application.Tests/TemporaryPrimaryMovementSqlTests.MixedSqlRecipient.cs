using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker;

namespace SATAxis.Application.Tests;

public sealed partial class TemporaryPrimaryMovementSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("SqlEntitlementTable", true)]
    [InlineData("SqlEntitlementTable", false)]
    [InlineData("SqlDatabaseRole", true)]
    [InlineData("SqlDatabaseRole", false)]
    public async Task MixedMovementKeepsItsSqlRecipientResolutionAndOriginalAccessDirections(string mechanismKind, bool automatic)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedRecipientMovementAsync(fixture, applyMovement: false, directTarget: true);
        await using var db = fixture.CreateContext();
        var platform = new TechnicalPlatform { Code = "SQL-MIXTO", Name = "SQL de la prueba" };
        var approver = new SysUser { Username = "operador.mixto", Email = "mixto@example.invalid", IsActive = true };
        var role = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administración", IsActive = true };
        db.AddRange(platform, approver, role);
        await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = "SQL-MIXTO", Name = "SQL sin consulta física",
            Type = TechnicalConnectionTypes.SqlServer, TechnicalPlatformId = platform.Id,
            ConfigurationJson = """{"connectionString":"Server=inaccesible.invalid;Database=Prueba;Integrated Security=True;Connect Timeout=1"}""" };
        db.Add(connection);
        await db.SaveChangesAsync();
        var mechanism = new ConnectorAccessMechanismConfiguration { Id = Guid.NewGuid(), Name = "Acceso SQL",
            Kind = mechanismKind, Table = "AccesosPrueba192", AccountColumn = "Usuario", AccessColumn = "Permiso" };
        var connector = new Connector { Code = "SQL-MIXTO", Name = "SQL del destino", TechnicalConnectionId = connection.Id,
            SupportsRemediation = true, ReadOnlyMode = false,
            OperationalConfigurationJson = JsonSerializer.Serialize(new { mechanisms = new[] { mechanism }, accountSource = "Native" },
                new JsonSerializerOptions(JsonSerializerDefaults.Web)) };
        var otherConnector = new Connector { Code = "OTRO-SQL", Name = "Otro Conector SQL", TechnicalConnectionId = connection.Id };
        db.AddRange(connector, otherConnector);
        await db.SaveChangesAsync();
        var relation = new BusinessApplicationConnector { BusinessApplicationId = seed.TargetRelation.BusinessApplicationId,
            ConnectorId = connector.Id };
        db.Add(relation);
        var permission = await db.TechnicalPermissions.SingleAsync(row => row.Id == seed.TargetPermission.Id);
        permission.ConnectorId = connector.Id; permission.Action = mechanismKind; permission.AccessMechanismId = mechanism.Id;
        var resource = await db.TechnicalAccessResources.SingleAsync(row => row.Id == permission.TechnicalAccessResourceId);
        resource.TechnicalConnectionId = connection.Id; resource.ResourceType = TechnicalAccessResourceTypes.DefaultForAction(mechanismKind);
        resource.ExternalReferenceType = mechanismKind; resource.ExternalReference = "ACCESO_DESTINO";
        await db.SaveChangesAsync();
        var identity = await AddRecipientCandidateAsync(db, seed.Person.Id, platform.Id, connector.Id, connection.Id, "cuenta_sql_existente");
        identity.ExternalAccountId = null; identity.ExternalAccountIdType = null;
        identity.ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.PendingResolution;
        var otherIdentity = await AddRecipientCandidateAsync(db, seed.Person.Id, platform.Id, otherConnector.Id, connection.Id, "otra_cuenta_sql");
        var account = await db.Accounts.SingleAsync(row => row.Id == identity.AccountId);
        db.SysUserRoles.Add(new SysUserRole { SysUserId = approver.Id, SysRoleId = role.Id });
        db.ActionGovernancePolicies.Add(new ActionGovernancePolicy
        {
            Code = "VINCULAR-SQL", Name = "Gobierno del vínculo SQL", EntityType = nameof(Account),
            OperationType = ExecutionOperationTypes.UpdateConnectors,
            ExecutionMode = automatic ? ActionExecutionModes.Governed : ActionExecutionModes.Immediate,
            RequiredApprovalCount = automatic ? 1 : 0, ApprovalLevels = automatic ? [new() { UserId = approver.PublicId }] : [],
            Status = "Active"
        });
        await db.SaveChangesAsync();
        var source = await db.PersonOrganizationalAssignments.SingleAsync();
        var pair = await db.OrganizationUnitPositions.SingleAsync(row => row.Id == seed.Target.OrganizationUnitPositionId);
        var at = DateTimeOffset.UtcNow.AddMinutes(-1);
        const string reason = "Traslado con altas SQL y bajas de AD";
        var rows = await new LogicalAccountRequirementPlanner(db).ForFormalAssignmentAsync(seed.Person.Id, at,
            new(pair.Id, null, source.Id), at, default);
        var row = Assert.Single(rows);
        Assert.Equal(LogicalAccountRequirementStatus.ReusableAccount, row.Status);
        Assert.Equal(account.PublicId, row.ReusableAccountId);
        var accepted = await LogicalAccountDecisionValidation.AcceptAsync(db, approver.PublicId,
            [new(row.ApplicationId, row.ConnectorId, row.IsReturn, row.PreviewVersion,
                automatic ? LogicalAccountDecisionMode.Automatic : LogicalAccountDecisionMode.Deferred)], rows, default);
        source.ValidTo = at;
        seed.Target.ValidFrom = at;
        db.Add(seed.Target);
        await db.SaveChangesAsync();
        var origin = new ExecutionQueueItem
        {
            JobType = ExecutionQueueTypes.AccessModelReconciliation, OperationType = ExecutionOperationTypes.Move,
            EntityType = nameof(PersonOrganizationalAssignment), EntityId = seed.Target.Id,
            RequestSource = FormalLogicalAccountCause.FormalLifecycleSource, Status = ExecutionQueueStatuses.Completed,
            RequestedBySysUserId = approver.Id,
            PayloadJson = JsonSerializer.Serialize(new { reason, logicalAccountDecisions = accepted })
        };
        db.Add(origin);
        await db.SaveChangesAsync();
        await new OrganizationalAssignmentReconciliationCheckpointService(db).CaptureAsync(origin, seed.Person.Id,
            seed.Target.Id, source.Id, default);
        var frozen = origin.ResultJson;
        var checkpoint = PolicyAccessReconciliationCheckpoint.Read(frozen)!;
        var scope = checkpoint.PersonScopes[seed.Person.Id];
        Assert.Null(checkpoint.IndependentFormalPermissionIds);
        Assert.Contains(account.Id, scope.AccountIds!);
        Assert.Equal(new[] { permission.Id }, scope.GrantTechnicalPermissionIds);
        Assert.Equal(new[] { seed.SourcePermission.Id }, scope.RemovedTechnicalPermissionIds);
        var evaluation = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelPersonReconciliation,
            EntityType = nameof(Person), EntityId = seed.Person.Id, ParentExecutionQueueItemId = origin.Id, Status = ExecutionQueueStatuses.Running };
        db.Add(evaluation);
        await db.SaveChangesAsync();
        var worker = new WorkerCurrentSysUserService();
        var model = new ApplicationConnectorAccountRecipientAccessService(db, new EffectiveAccessCalculationService(db),
            new AccessGovernancePolicyService(db), PartialUpdateSqlFixture.Audit(db),
            modelTasks: new AccessChangeTaskApplicationService(db, worker), requester: worker);
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var result = await model.ReconcilePolicyAccountsByInternalIdAsync(seed.Person.Id, reason,
                internalOriginExecutionQueueItemId: evaluation.Id, reconciliationScope: scope);
            Assert.True(result.Outcome == "PendingAccountResolution", result.Message);
            Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
        }
        var registration = await db.ExecutionQueueItems.SingleAsync(item => item.JobType == ExecutionQueueTypes.LogicalAccountRequirement);
        var cause = FormalLogicalAccountCause.Read(registration);
        Assert.True(cause.RequiresPackage);
        Assert.False(cause.Partitioned);
        Assert.Equal(new[] { permission.Id }, cause.PermissionIds);
        Assert.Equal(account.PublicId, cause.Decision?.ReusableAccountId);
        var incident = await db.AccessDeviations.SingleAsync();
        Assert.Equal(AccessDeviationTypes.MissingRecipientAccount, incident.DeviationType);
        var jobs = await db.ExecutionQueueItems.Where(item => item.JobType == ExecutionQueueTypes.ResolveLogicalAccountRequirement).ToArrayAsync();
        Assert.Equal(automatic ? 1 : 0, jobs.Length);
        evaluation.Status = ExecutionQueueStatuses.Completed;
        await db.SaveChangesAsync();
        if (automatic)
        {
            var job = Assert.Single(jobs);
            Assert.Equal(job.Id, (await new ExecutionQueueService(db).ClaimNextAsync("reutilizar-sql", TimeSpan.FromMinutes(5)))?.Id);
            var pending = await model.ResolveLogicalAccountRequirementByInternalIdAsync(job.Id);
            Assert.Equal("AwaitingAccountApplication", pending.Outcome);
            Assert.Equal(pending, await model.ResolveLogicalAccountRequirementByInternalIdAsync(job.Id));
            Assert.False(await db.ApplicationConnectorAccountRecipients.AnyAsync(link => link.BusinessApplicationConnectorId == relation.Id));
            Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
            var proposal = await db.ExecutionQueueItems.SingleAsync(item => item.PublicId == pending.ApprovalTaskId);
            var workflow = await db.ApprovalWorkflows.SingleAsync();
            Assert.Equal(UseCaseHttpStatus.Ok, (await new AccessChangeTaskApplicationService(db, new LogicalContinuationActor(approver))
                .ApproveAsync(proposal.PublicId, new("Autorizar el vínculo SQL", workflow.PublicId))).Status);
            proposal.Status = ExecutionQueueStatuses.Running;
            await db.SaveChangesAsync();
            await model.ApplyCreationPlanByInternalIdAsync(proposal.Id);
            await model.ApplyCreationPlanByInternalIdAsync(proposal.Id);
        }
        else
        {
            var actor = new LogicalContinuationActor(approver);
            var resolver = new ApplicationConnectorAccountRecipientAccessService(db, new EffectiveAccessCalculationService(db),
                new AccessGovernancePolicyService(db), PartialUpdateSqlFixture.Audit(db),
                modelTasks: new AccessChangeTaskApplicationService(db, actor), requester: actor);
            var response = await resolver.ResolveRecipientAccountDeviationAsync(incident.PublicId,
                new ResolveRecipientAccountDeviationRequest(account.PublicId, "Seleccionar la Cuenta SQL existente") { RowVersion = incident.RowVersion });
            Assert.True(response.Status == UseCaseHttpStatus.Ok, JsonSerializer.Serialize(response.Value));
        }
        var receiver = await db.ApplicationConnectorAccountRecipients.SingleAsync(link => link.BusinessApplicationConnectorId == relation.Id);
        Assert.Equal(identity.Id, receiver.AccountTechnicalConnectionId);
        Assert.Equal(3, await db.Accounts.CountAsync());
        // Preparar el vínculo puede encolar identidad, pero todavía no concede ni revoca permisos.
        var identityTask = Assert.Single(await db.AccessRemediationTasks.ToArrayAsync());
        Assert.Equal("GovernedAccountResolveOrLink", identityTask.RemediationType);
        Assert.Equal(account.Id, identityTask.AccountId);
        Assert.Equal(receiver.Id, identityTask.ApplicationConnectorAccountRecipientId);
        var bundle = await db.ExecutionQueueItems.SingleAsync(item => item.RequestSource == LogicalAccountPackageContinuation.Source);
        var resumed = PolicyAccessReconciliationCheckpoint.Read(bundle.ResultJson)!.PersonScopes[seed.Person.Id];
        Assert.Equal(scope.GrantTechnicalPermissionIds, resumed.GrantTechnicalPermissionIds);
        Assert.Equal(scope.RemovedTechnicalPermissionIds, resumed.RemovedTechnicalPermissionIds);
        var continued = await DispatchPackageContinuationAsync(db, model, bundle);
        Assert.True(continued.Outcome == "TasksScheduled", continued.Message);
        Assert.Empty(continued.Deviations);
        var repeated = await DispatchPackageContinuationAsync(db, model, bundle);
        Assert.Equal(0, repeated.GeneratedTasks);
        var tasks = await db.AccessRemediationTasks.Where(task => task.RemediationType == "GovernedPermissionGrant"
            || task.RemediationType == "GovernedPermissionRevoke").ToArrayAsync();
        Assert.Equal(2, tasks.Length);
        Assert.Contains(tasks, task => task.AccountId == account.Id && task.TechnicalPermissionId == permission.Id
            && task.RemediationType == "GovernedPermissionGrant");
        Assert.Contains(tasks, task => task.AccountId == seed.Account.Id && task.TechnicalPermissionId == seed.SourcePermission.Id
            && task.RemediationType == "GovernedPermissionRevoke");
        Assert.DoesNotContain(tasks, task => task.AccountId == otherIdentity.AccountId || task.TechnicalPermissionId == seed.UnrelatedPermission.Id);
        Assert.Equal(frozen, (await db.ExecutionQueueItems.AsNoTracking().SingleAsync(item => item.Id == origin.Id)).ResultJson);
    }
}
