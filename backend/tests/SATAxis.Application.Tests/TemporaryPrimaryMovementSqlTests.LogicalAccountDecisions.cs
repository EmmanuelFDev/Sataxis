using System.Net;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Application.Abstractions;
using SATAxis.Infrastructure.Data;
using System.Text.Json;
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
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task FormalCreationKeepsTheDecisionAndOverridesUnattendedPolicy(bool automatic, bool governed)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var scenario = await SeedRecipientMovementAsync(fixture, applyMovement: false, directTarget: true);
        await using var db = fixture.CreateContext();
        var app = await db.BusinessApplications.SingleAsync(row => row.Id == scenario.TargetRelation.BusinessApplicationId);
        var pair = await db.OrganizationUnitPositions.SingleAsync(row => row.Id == scenario.Target.OrganizationUnitPositionId);
        var user = new SysUser { Username = "revisor.192", Email = "revisor192@example.invalid", IsActive = true, PersonId = scenario.Person.Id };
        var delegateUser = new SysUser { Username = "delegado.192", Email = "delegado192@example.invalid", IsActive = true };
        var role = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administrador", IsActive = true };
        db.AddRange(user, delegateUser, role,
            new SystemParameter { Key = AccountNamePolicyResolver.GlobalExpressionKey, Value = "cuenta.{{EmployeeNumber}}" },
            new SystemParameter { Key = LogicalAccountRecipientPolicy.ActionKey,
                Value = automatic ? LogicalAccountRecipientPolicy.AssignIncident : LogicalAccountRecipientPolicy.AttemptAutomatic },
            new ActionGovernancePolicy { Code = "FORMAL-192", Name = "Alta de asignación formal", EntityType = nameof(Person),
                OperationType = ExecutionOperationTypes.AssignOrganizationalPosition,
                ExecutionMode = governed ? ActionExecutionModes.Governed : ActionExecutionModes.Immediate, Status = "Active" },
            new ActionGovernancePolicy { Code = "ACCOUNT-192", Name = "Alta de Cuenta lógica", EntityType = nameof(Account),
                OperationType = ExecutionOperationTypes.Create, ExecutionMode = ActionExecutionModes.Immediate, Status = "Active" });
        app.TechnicalOwnerPersonId = scenario.Person.Id;
        (await db.Accounts.SingleAsync()).Status = "Inactive";
        await db.SaveChangesAsync();
        db.SysUserRoles.AddRange(new SysUserRole { SysUserId = user.Id, SysRoleId = role.Id },
            new SysUserRole { SysUserId = delegateUser.Id, SysRoleId = role.Id });
        await db.SaveChangesAsync();
        var service = Service(db);
        var command = new CreatePersonOrganizationalAssignmentRequest(scenario.Person.PublicId, pair.PublicId, false,
            DateTimeOffset.UtcNow.AddMinutes(-1), null);
        var preview = await service.PreviewAssignmentApprovalAsync(command, user.PublicId);
        Assert.Equal(UseCaseHttpStatus.Ok, preview.Status);
        var row = Assert.Single(Assert.IsType<ApprovalPreviewDto>(preview.Value).LogicalAccountRequirements!);
        Assert.Equal(user.PublicId, row.SuggestedAssignee?.Id);
        var decision = new LogicalAccountRequirementDecision(row.ApplicationId, row.ConnectorId, row.IsReturn, row.PreviewVersion,
            automatic ? LogicalAccountDecisionMode.Automatic : LogicalAccountDecisionMode.Deferred,
            automatic ? null : delegateUser.PublicId);
        var stale = await service.CreateAsync(command with { LogicalAccountDecisions = [decision with { PreviewVersion = "desactualizada" }] });
        Assert.Equal(UseCaseHttpStatus.Conflict, stale.Status);
        Assert.Single(await db.PersonOrganizationalAssignments.ToArrayAsync());

        var response = await service.CreateAsync(command with { LogicalAccountDecisions = [decision] });
        Assert.True(response.Status == UseCaseHttpStatus.Created, JsonSerializer.Serialize(response.Value));
        if (governed)
        {
            var proposal = await RunningAsync(db, ExecutionOperationTypes.AssignRelation);
            await service.ApplyDefinitionByInternalTaskIdAsync(proposal);
        }
        var origin = await db.ExecutionQueueItems.SingleAsync(item => item.RequestSource == PersonDefinitionContinuation.Source);
        var evaluation = new ExecutionQueueItem
        {
            JobType = ExecutionQueueTypes.AccessModelPersonReconciliation, EntityType = nameof(Person), EntityId = scenario.Person.Id,
            ParentExecutionQueueItemId = origin.Id, Status = ExecutionQueueStatuses.Running
        };
        db.Add(evaluation);
        await db.SaveChangesAsync();
        var actor = new WorkerCurrentSysUserService();
        var model = new ApplicationConnectorAccountRecipientAccessService(db, new EffectiveAccessCalculationService(db),
            new AccessGovernancePolicyService(db), PartialUpdateSqlFixture.Audit(db),
            modelTasks: new AccessChangeTaskApplicationService(db, actor), requester: actor);
        var scope = PolicyAccessReconciliationCheckpoint.Read(origin.ResultJson)!.PersonScopes[scenario.Person.Id];
        Assert.Contains(scenario.TargetPermission.Id, scope.GrantTechnicalPermissionIds!);
        var calculation = await new EffectiveAccessCalculationService(db).CalculateAsync(scenario.Person.Id, DateTimeOffset.UtcNow);
        Assert.Contains(calculation!.Permissions, permission => permission.AccessId == scenario.TargetPermission.Id && permission.Expected);
        var evaluationResult = await model.ReconcilePolicyAccountsByInternalIdAsync(scenario.Person.Id, "Evaluar alta formal",
            internalOriginExecutionQueueItemId: evaluation.Id, reconciliationScope: scope);
        Assert.True(evaluationResult.Outcome == "PendingAccountResolution",
            JsonSerializer.Serialize(new { evaluationResult.Outcome, evaluationResult.Message, Scope = scope }));
        var registration = await db.ExecutionQueueItems.SingleAsync(item => item.JobType == ExecutionQueueTypes.LogicalAccountRequirement);
        Assert.Equal(decision.Mode, FormalLogicalAccountCause.Read(registration).Decision?.Mode);
        var incident = await db.AccessDeviations.SingleAsync();
        Assert.Equal(automatic ? user.Id : delegateUser.Id, incident.AssignedSysUserId);
        Assert.Equal(automatic ? LogicalAccountRecipientSource.ApplicationTechnicalOwner : LogicalAccountRecipientSource.ExplicitUser,
            FormalLogicalAccountCause.Read(registration).Assignment?.Source);
        var jobs = await db.ExecutionQueueItems.Where(item => item.JobType == ExecutionQueueTypes.ResolveLogicalAccountRequirement).ToArrayAsync();
        Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
        if (!automatic)
        {
            var attention194 = Assert.Single(await db.NotificationOccurrences.Where(x => x.SourceType == "LogicalAccountRequirement").ToArrayAsync());
            Assert.Equal("ProcessAttention", attention194.Kind);
            Assert.Equal(delegateUser.Id, Assert.Single(await db.UserNotifications.Where(x => x.NotificationOccurrenceId == attention194.Id).ToArrayAsync()).RecipientSysUserId);
            Assert.Empty(jobs);
            Assert.Single(await db.Accounts.ToArrayAsync());
            return;
        }

        var job = Assert.Single(jobs);
        origin.Status = ExecutionQueueStatuses.Completed;
        evaluation.Status = ExecutionQueueStatuses.Completed;
        job.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        var resolved = await model.ResolveLogicalAccountRequirementByInternalIdAsync(job.Id);
        Assert.Equal("Resolved", resolved.Outcome);
        Assert.Contains(await db.NotificationOccurrences.Where(x => x.SourceType == "LogicalAccountRequirement").ToArrayAsync(), x => x.Kind == "ProcessResult");
        Assert.True(await db.Accounts.AnyAsync(account => account.Username == row.ProposedName));
        Assert.Single(await db.ExecutionQueueItems.Where(item => item.RequestSource == FormalLogicalAccountCause.ContinuationSource).ToArrayAsync());
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FormalMovementStoresEachDecisionWithItsOwnTransition(bool http)
    {
        var requester = new SysUser { Username = "mov.192", Email = "mov192@example.invalid", IsActive = true };
        await using var fixture = new PartialUpdateSqlFixture
        {
            ConfigureServices = services => services.AddSingleton<ICurrentSysUserService>(new LogicalContinuationActor(requester))
        };
        await fixture.InitializeAsync();
        var scenario = await SeedRecipientMovementAsync(fixture, applyMovement: false, directTarget: true);
        await using var db = fixture.CreateContext();
        db.AddRange(requester, new SystemParameter { Key = AccountNamePolicyResolver.GlobalExpressionKey, Value = "cuenta.{{EmployeeNumber}}" });
        (await db.Accounts.SingleAsync()).Status = "Inactive";
        await db.SaveChangesAsync();
        var source = await db.PersonOrganizationalAssignments.SingleAsync();
        var pairId = await db.OrganizationUnitPositions.Where(row => row.Id == scenario.Target.OrganizationUnitPositionId)
            .Select(row => row.PublicId).SingleAsync();
        var start = DateTimeOffset.UtcNow.AddHours(1);
        var command = new MovePersonOrganizationalAssignmentRequest(pairId, start, true, start.AddDays(1),
            Convert.ToBase64String(source.RowVersion), "Motivo de prueba para el traslado");
        var service = Service(db);
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        json.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter());
        var route = $"/api/personorganizationalassignments/{source.PublicId}/move";
        var originalTaskCount = await db.ExecutionQueueItems.CountAsync();
        var personVersion = await db.Persons.AsNoTracking().Where(row => row.Id == scenario.Person.Id)
            .Select(row => row.RowVersion).SingleAsync();
        ApprovalPreviewDto preview;
        if (http)
        {
            await fixture.StartAsync(provider => new PersonOrganizationalAssignmentsController(
                Service(provider.GetRequiredService<SataxisDbContext>()), null!, null!));
            var body = JsonSerializer.Serialize(command, json);
            Assert.Equal(HttpStatusCode.Unauthorized, await fixture.SendAsync(HttpMethod.Post, route + "/approval-preview", body));
            fixture.SetRole(SysRoleCodes.ReadOnlyUser);
            Assert.Equal(HttpStatusCode.Forbidden, await fixture.SendAsync(HttpMethod.Post, route + "/approval-preview", body));
            fixture.SetRole(SysRoleCodes.SuperAdministrator);
            Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Post, route + "/approval-preview", body));
            preview = JsonSerializer.Deserialize<ApprovalPreviewDto>(fixture.LastResponseBody, json)!;
            await using var check = fixture.CreateContext();
            Assert.Equal(personVersion, await check.Persons.Where(row => row.Id == scenario.Person.Id).Select(row => row.RowVersion).SingleAsync());
            Assert.Single(await check.PersonOrganizationalAssignments.ToArrayAsync());
            Assert.Single(await check.Accounts.ToArrayAsync());
            Assert.Equal(originalTaskCount, await check.ExecutionQueueItems.CountAsync());
        }
        else
        {
            var response = await service.PreviewMovementApprovalAsync(source.PublicId, command, requester.PublicId);
            Assert.Equal(UseCaseHttpStatus.Ok, response.Status);
            preview = Assert.IsType<ApprovalPreviewDto>(response.Value);
        }
        var rows = preview.LogicalAccountRequirements!;
        Assert.Equal(2, rows.Count);
        var decisions = rows.Select(row => new LogicalAccountRequirementDecision(row.ApplicationId, row.ConnectorId,
            row.IsReturn, row.PreviewVersion, row.IsReturn ? LogicalAccountDecisionMode.Deferred : LogicalAccountDecisionMode.Automatic)).ToArray();
        var stale = command with { EffectiveAt = start.AddMinutes(15), LogicalAccountDecisions = decisions };
        var accepted = command with { LogicalAccountDecisions = decisions };
        if (http)
        {
            Assert.Equal(HttpStatusCode.Conflict, await fixture.SendAsync(HttpMethod.Post, route, JsonSerializer.Serialize(stale, json)));
            Assert.Equal(originalTaskCount, await db.ExecutionQueueItems.CountAsync());
            fixture.SetRole(SysRoleCodes.ReadOnlyUser);
            Assert.Equal(HttpStatusCode.Forbidden, await fixture.SendAsync(HttpMethod.Post, route, JsonSerializer.Serialize(accepted, json)));
            fixture.SetRole(SysRoleCodes.SuperAdministrator);
            Assert.Equal(HttpStatusCode.Created, await fixture.SendAsync(HttpMethod.Post, route, JsonSerializer.Serialize(accepted, json)));
            db.ChangeTracker.Clear();
        }
        else
        {
            Assert.Equal(UseCaseHttpStatus.Conflict, (await service.MoveAsync(source.PublicId, stale)).Status);
            var response = await service.MoveAsync(source.PublicId, accepted);
            Assert.True(response.Status == UseCaseHttpStatus.Created, JsonSerializer.Serialize(response.Value));
        }
        var task = await db.ExecutionQueueItems.SingleAsync(item => item.JobType == ExecutionQueueTypes.FormalOrganizationLifecycle
            && item.OperationType == ExecutionOperationTypes.Move && item.Id != scenario.OriginId);
        var dispatch = await new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser())
            .ApplyNowAsync(new([task.PublicId]));
        Assert.Equal(UseCaseHttpStatus.Ok, dispatch.Status);
        var claimed = await new ExecutionQueueService(db).ClaimNextAsync("prueba-elecciones", TimeSpan.FromMinutes(5));
        Assert.Equal(task.Id, claimed?.Id);
        var taskId = task.Id;
        Assert.Equal(UseCaseHttpStatus.Ok, (await service.ApplyMovementByInternalIdAsync(source.Id, taskId)).Status);
        var transitions = await db.ExecutionQueueItems.Where(item => item.ParentExecutionQueueItemId == taskId
            && item.JobType == ExecutionQueueTypes.AccessModelReconciliation).ToArrayAsync();
        var preparation = await db.ExecutionQueueItems.SingleAsync(item => item.RequestSource == ScheduledLogicalAccountPreparation.Source);
        Assert.Equal(taskId, preparation.ParentExecutionQueueItemId);
        Assert.Equal(ExecutionQueueStatuses.Queued, preparation.Status);
        Assert.Equal(2, transitions.Length);
        foreach (var transition in transitions)
        {
            using var payload = JsonDocument.Parse(transition.PayloadJson);
            var returning = payload.RootElement.GetProperty("isReturn").GetBoolean();
            var decision = Assert.Single(payload.RootElement.GetProperty("logicalAccountDecisions").Deserialize<AcceptedLogicalAccountDecision[]>()!);
            var expected = Assert.Single(decisions.Where(row => row.IsReturn == returning));
            Assert.Equal(returning, decision.IsReturn);
            Assert.Equal(expected.Mode, decision.Mode);
            Assert.Equal(expected.ApplicationId, decision.ApplicationId);
            Assert.Equal(expected.ConnectorId, decision.ConnectorId);
        }
    }
}
