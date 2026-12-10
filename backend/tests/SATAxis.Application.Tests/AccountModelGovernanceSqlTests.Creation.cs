using System.Data;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed partial class AccountModelGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task LogicalAccountCreationWaitsForItsCreationPolicyAndAppliesOnce()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var creation = await CreationSeedAsync(db, true);
        var owner = new Person { EmployeeNumber = "RESP-ALTA-CUENTA", FirstName = "Ana", LastName = "Vera" };
        db.Add(owner);
        await db.SaveChangesAsync();
        creation.Data.Approver.PersonId = owner.Id;
        creation.Data.NewConnector.TechnicalOwnerPersonId = owner.Id;
        var policy = await db.ActionGovernancePolicies.SingleAsync(x => x.EntityType == nameof(Account)
            && x.OperationType == ExecutionOperationTypes.Create);
        policy.Flows = [new(Guid.NewGuid(), "Alta de Cuenta", [ExecutionOperationTypes.Create],
            [new() { SourceId = "Targets.ConnectorTechnical" }])];
        await db.SaveChangesAsync();
        var model = Model(db, creation.Data.Requester);
        var response = await model.CreateAccountsByConnectorAsync(creation.Person.PublicId,
            creation.Request with { Username = "  alta.gobernada  ", Domain = "  CORP  ", Notes = "  Plan aprobado completo  ", Reason = "  Crear Cuenta lógica de prueba  " });
        Assert.Equal(UseCaseHttpStatus.Ok, response.Status);
        var prepared = Assert.IsType<PersonAccountCreationResponse>(response.Value);
        Assert.Equal("Crear Cuenta lógica", prepared.Task!.OperationLabel);
        Assert.Single(prepared.Task.ApprovalRequirements);
        Assert.All(prepared.Task.ApprovalRequirements, flow => Assert.Contains("Cuenta", flow.OperationLabel));
        var task = await db.ExecutionQueueItems.SingleAsync();
        Assert.Null(task.ParentExecutionQueueItemId);
        Assert.Equal(nameof(Person), task.EntityType); Assert.Equal(creation.Person.Id, task.EntityId);
        var flows = await db.ApprovalWorkflows.OrderBy(x => x.Id).ToArrayAsync(); Assert.Single(flows);
        var obligation = Assert.Single(flows[0].Resolution!.Obligations);
        Assert.Equal($"Connector.Technical:{creation.Data.NewConnector.Id}", Assert.Single(obligation.Responsibilities));
        Assert.All(flows, flow => Assert.DoesNotContain("Persona", flow.Title));
        var decisions = new AccessChangeTaskApplicationService(db, new Actor(creation.Data.Approver));
        await AssertCreationUnchangedAsync(fixture, creation.Person.Id);
        var workspace = Assert.IsType<ApplicationConnectorAccountRecipientAccessWorkspace>((await model.GetAsync(creation.Person.PublicId)).Value);
        Assert.True(Assert.Single(workspace.CreationOperations!).IsPending);
        Assert.Equal(UseCaseHttpStatus.Conflict, (await model.CreateAccountsByConnectorAsync(creation.Person.PublicId, creation.Request)).Status);
        foreach (var flow in flows.Take(flows.Length - 1))
        {
            Assert.Equal(UseCaseHttpStatus.Ok, (await decisions.ApproveAsync(task.PublicId, new("Aprobar esta parte del plan", flow.PublicId))).Status);
            await AssertCreationUnchangedAsync(fixture, creation.Person.Id);
        }
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => model.ApplyCreationPlanByInternalIdAsync(task.Id));
        task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Paused; await db.SaveChangesAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await decisions.ApproveAsync(task.PublicId, new("Aprobar la última parte", flows[0].PublicId,
            obligation.Level, obligation.Id, flows[0].ReportCycleId, Convert.ToBase64String(flows[0].RowVersion)))).Status);
        Assert.Equal(UseCaseHttpStatus.Ok, (await decisions.ApplyNowAsync(new([task.PublicId]))).Status);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        var handler = new AccessImpactQueueJobHandler(null!, null!, null!, null!, null!, null!, null!, accountModels: model);
        await handler.HandleAsync(new((await new ExecutionQueueService(db).GetByInternalIdAsync(task.Id))!, QueuePayload.Parse(task.PayloadJson), new Runtime()), default);
        db.ChangeTracker.Clear();
        var account = await db.Accounts.SingleAsync(x => x.PersonId == creation.Person.Id);
        Assert.True(account.IsMainAccount); Assert.Equal("alta.gobernada", account.Username);
        Assert.Equal(creation.Data.NewRelation.Id, (await db.ApplicationConnectorAccountRecipients.SingleAsync(x => x.PersonId == creation.Person.Id)).BusinessApplicationConnectorId);
        Assert.NotNull((await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        Assert.Single(await db.ApprovalWorkflowDecisions.Where(x => x.SysUserId == creation.Data.Approver.Id).ToArrayAsync());
        var identityTask = await db.AccessRemediationTasks.SingleAsync(x => x.AccountId == account.Id && x.RemediationType == "GovernedAccountResolveOrLink");
        Assert.Equal("Crear Cuenta lógica de prueba", identityTask.Justification);
        var inheritedReason = OperationReasonContextStorage.Read(identityTask.OperationReasonContextJson);
        Assert.NotNull(inheritedReason);
        Assert.Equal("HumanReused", inheritedReason!.Origin);
        Assert.Equal(creation.Data.Requester.PublicId, inheritedReason.AuthorUserId);
        Assert.Equal(task.PublicId, inheritedReason.OriginTaskId);
        Assert.True(await db.AccessRemediationTaskOrigins.AnyAsync(x => x.AccessRemediationTaskId == identityTask.Id
            && x.ExecutionQueueItemId == task.Id));
        var accessTasks = await db.AccessRemediationTasks.Where(x => x.AccountId == account.Id
            && (x.TechnicalRoleId.HasValue || x.TechnicalPermissionId.HasValue)).ToArrayAsync();
        Assert.NotEmpty(accessTasks);
        Assert.All(accessTasks, accessTask =>
        {
            Assert.Equal("Crear Cuenta lógica de prueba", accessTask.Justification);
            var context = OperationReasonContextStorage.Read(accessTask.OperationReasonContextJson);
            Assert.NotNull(context);
            Assert.Equal("HumanReused", context!.Origin);
            Assert.Equal(creation.Data.Requester.PublicId, context.AuthorUserId);
            Assert.Equal(task.PublicId, context.OriginTaskId);
        });
        Assert.False(await db.AccessRemediationTasks.AnyAsync(x => x.RemediationType == "GovernedAccountCreate"));
        var taskCount = await db.AccessRemediationTasks.CountAsync(); var version = account.RowVersion.ToArray();
        await model.ApplyCreationPlanByInternalIdAsync(task.Id);
        Assert.Equal(taskCount, await db.AccessRemediationTasks.CountAsync()); Assert.Equal(version, account.RowVersion);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task RejectingLogicalAccountCreationCancelsTheOtherFlowsWithoutCreatingDraftAccounts()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var creation = await CreationSeedAsync(db, true);
        Assert.Equal(UseCaseHttpStatus.Ok, (await Model(db, creation.Data.Requester).CreateAccountsByConnectorAsync(creation.Person.PublicId, creation.Request)).Status);
        var task = await db.ExecutionQueueItems.SingleAsync(); var flow = await db.ApprovalWorkflows.FirstAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await new AccessChangeTaskApplicationService(db, new Actor(creation.Data.Approver))
            .RejectAsync(task.PublicId, new("No autorizar el plan", flow.PublicId))).Status);
        Assert.Equal(ExecutionQueueStatuses.Rejected, task.Status);
        Assert.Empty(await db.ApprovalWorkflows.Where(x => x.Status == "Cancelled").ToArrayAsync());
        await AssertCreationUnchangedAsync(fixture, creation.Person.Id);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task LogicalAccountReplicationPreservesUseFirstAndExplicitOmissions()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var creation = await CreationSeedAsync(db, false);
        await AddCreationExpectedTargetAsync(db, creation.Data, creation.Data.OldConnector, creation.Data.OldApplication);
        var omitted = await AddCreationConnectorAsync(db, creation.Data, "OMITIDO");
        var request = creation.Request with { Replicate = true, IsMainAccount = false, Decisions = [
            new(creation.Data.NewConnector.PublicId, "Create"), new(creation.Data.OldConnector.PublicId, "UseFirst"), new(omitted.PublicId, "Omit")] };
        Assert.Equal(UseCaseHttpStatus.Ok, (await Model(db, creation.Data.Requester).CreateAccountsByConnectorAsync(creation.Person.PublicId, request)).Status);
        var task = await db.ExecutionQueueItems.SingleAsync(); Assert.Single(ModelChangeApprovalRequirements.Read(task.PayloadJson));
        await AssertCreationUnchangedAsync(fixture, creation.Person.Id);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await Model(db, creation.Data.Requester).ApplyCreationPlanByInternalIdAsync(task.Id);
        var account = await db.Accounts.SingleAsync(x => x.PersonId == creation.Person.Id); Assert.False(account.IsMainAccount);
        var links = await db.ApplicationConnectorAccountRecipients.Where(x => x.PersonId == creation.Person.Id).ToArrayAsync();
        Assert.Equal(2, links.Length); Assert.All(links, link => Assert.Equal(account.Id,
            db.AccountTechnicalConnections.Single(x => x.Id == link.AccountTechnicalConnectionId).AccountId));
        Assert.False(await db.AccountTechnicalConnections.AnyAsync(x => x.AccountId == account.Id && x.ConnectorId == omitted.Id));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task LogicalAccountCreationRejectsAnExpandedApprovedConnectorScope()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        CreationSeed creation; long taskId;
        await using (var db = fixture.CreateContext())
        {
            creation = await CreationSeedAsync(db, false);
            var request = creation.Request with { Replicate = true, IsMainAccount = false };
            Assert.Equal(UseCaseHttpStatus.Ok, (await Model(db, creation.Data.Requester).CreateAccountsByConnectorAsync(creation.Person.PublicId, request)).Status);
            var task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync(); taskId = task.Id;
            await AddCreationConnectorAsync(db, creation.Data, "POSTERIOR");
        }
        await using var applying = fixture.CreateContext();
        await Assert.ThrowsAsync<InvalidOperationException>(() => Model(applying, creation.Data.Requester).ApplyCreationPlanByInternalIdAsync(taskId));
        await AssertCreationUnchangedAsync(fixture, creation.Person.Id);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task LogicalAccountCreationRejectsARepointedApplicationUsingAFreshSnapshot()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var creation = await CreationSeedAsync(db, false);
        Assert.Equal(UseCaseHttpStatus.Ok, (await Model(db, creation.Data.Requester).CreateAccountsByConnectorAsync(creation.Person.PublicId, creation.Request)).Status);
        var task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await using (var concurrent = fixture.CreateContext())
        {
            var relation = await concurrent.BusinessApplicationConnectors.SingleAsync(x => x.Id == creation.Data.NewRelation.Id);
            relation.BusinessApplicationId = creation.Data.OldApplication.Id;
            var role = await concurrent.TechnicalRoles.SingleAsync(x => x.ConnectorId == creation.Data.NewConnector.Id);
            role.BusinessApplicationId = creation.Data.OldApplication.Id; await concurrent.SaveChangesAsync();
        }
        // El aplicador usa el mismo contexto que preparó el plan: no debe confiar en entidades seguidas obsoletas.
        await Assert.ThrowsAsync<InvalidOperationException>(() => Model(db, creation.Data.Requester).ApplyCreationPlanByInternalIdAsync(task.Id));
        await AssertCreationUnchangedAsync(fixture, creation.Person.Id);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task LogicalAccountCreationRollsBackItsLinksMainSelectionTasksAndAuditCheckpoint()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        CreationSeed creation; long taskId;
        await using (var db = fixture.CreateContext())
        {
            creation = await CreationSeedAsync(db, false);
            Assert.Equal(UseCaseHttpStatus.Ok, (await Model(db, creation.Data.Requester).CreateAccountsByConnectorAsync(creation.Person.PublicId, creation.Request)).Status);
            var task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync(); taskId = task.Id;
        }
        await using var applying = fixture.CreateContext();
        await Assert.ThrowsAsync<InvalidOperationException>(() => Model(applying, creation.Data.Requester, new FailingAudit()).ApplyCreationPlanByInternalIdAsync(taskId));
        await AssertCreationUnchangedAsync(fixture, creation.Person.Id);
        Assert.Null((await applying.AccessChangeEntitySnapshots.AsNoTracking().SingleAsync()).AppliedAt);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ImmediateLogicalAccountCreationRollsBackWhenItsAuditFails()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var creation = await CreationSeedAsync(db, false);
        foreach (var policy in await db.ActionGovernancePolicies.ToArrayAsync()) policy.ExecutionMode = ActionExecutionModes.Immediate;
        await db.SaveChangesAsync();
        Assert.Equal(UseCaseHttpStatus.Conflict, (await Model(db, creation.Data.Requester, new FailingAudit())
            .CreateAccountsByConnectorAsync(creation.Person.PublicId, creation.Request)).Status);
        await AssertCreationUnchangedAsync(fixture, creation.Person.Id);
        await using var verify = fixture.CreateContext(); Assert.Empty(await verify.ExecutionQueueItems.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task LogicalAccountCreationAllowsItsHeartbeatAndProgressWithTheBusinessTransactionOpen()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        CreationSeed creation; long taskId; const string worker = "Worker de alta lógica";
        await using (var db = fixture.CreateContext())
        {
            creation = await CreationSeedAsync(db, false);
            Assert.Equal(UseCaseHttpStatus.Ok, (await Model(db, creation.Data.Requester).CreateAccountsByConnectorAsync(creation.Person.PublicId, creation.Request)).Status);
            var task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Running;
            task.LockedByWorkerName = worker; task.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10);
            task.LastHeartbeatAt = DateTimeOffset.UtcNow.AddMinutes(-1); await db.SaveChangesAsync(); taskId = task.Id;
        }
        await using var business = fixture.CreateContext();
        await SataxisEfTransaction.ExecuteAsync(business, async ct =>
        {
            await Model(business, creation.Data.Requester).ApplyCreationPlanByInternalIdAsync(taskId, ct);
            Assert.NotNull(business.Database.CurrentTransaction);
            await using var runtime = fixture.CreateContext(); var queue = new ExecutionQueueService(runtime);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await queue.HeartbeatByInternalIdAsync(taskId, worker, TimeSpan.FromMinutes(10), timeout.Token);
            Assert.Equal(90, (await queue.UpdateOwnedProgressByInternalIdAsync(taskId, worker, TimeSpan.FromMinutes(10),
                new(90, 1, 1, "Plan de Cuentas aplicado"), timeout.Token))!.ProgressPercent);
        }, isolationLevel: IsolationLevel.Serializable);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task LogicalAccountCreationRequiresOriginalReuseVersionsAndAppliesBothAccountsTogether()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var creation = await CreationSeedAsync(db, false); var data = creation.Data;
        await AddCreationExpectedTargetAsync(db, data, data.OldConnector, data.OldApplication);
        data.Account.Status = "Active"; await db.SaveChangesAsync();
        var request = creation.Request with { Replicate = true, IsMainAccount = false, Decisions = [
            new(data.NewConnector.PublicId, "Create"), new(data.OldConnector.PublicId, "UseExisting", data.Account.PublicId)] };
        var model = Model(db, data.Requester);
        Assert.Equal(UseCaseHttpStatus.BadRequest, (await model.CreateAccountsByConnectorAsync(data.Person.PublicId, request)).Status);
        request = request with { Decisions = [request.Decisions[0], request.Decisions[1] with { RowVersion = new byte[8] }] };
        Assert.Equal(UseCaseHttpStatus.Conflict, (await model.CreateAccountsByConnectorAsync(data.Person.PublicId, request)).Status);
        request = request with { Decisions = [request.Decisions[0], request.Decisions[1] with { RowVersion = data.Account.RowVersion.ToArray() }] };
        Assert.Equal(UseCaseHttpStatus.Ok, (await model.CreateAccountsByConnectorAsync(data.Person.PublicId, request)).Status);
        Assert.False(await db.Accounts.AnyAsync(x => x.Username == request.Username));
        Assert.Equal(UseCaseHttpStatus.Conflict, (await model.UpdateAccountAsync(data.Person.PublicId, data.Previous.PublicId,
            new() { Username = data.Previous.Username, Domain = data.Previous.Domain, IsPrivileged = false,
                Notes = "No modificar durante el plan", OperationReason = "Prueba", Status = data.Previous.Status, RowVersion = data.Previous.RowVersion })).Status);
        var task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await model.ApplyCreationPlanByInternalIdAsync(task.Id);
        var created = await db.Accounts.SingleAsync(x => x.Username == request.Username); Assert.False(created.IsMainAccount);
        Assert.True((await db.Accounts.SingleAsync(x => x.Id == data.Previous.Id)).IsMainAccount);
        var assigned = await db.ApplicationConnectorAccountRecipients.Where(x => x.PersonId == data.Person.Id && x.Status == "Active")
            .Select(x => new { x.BusinessApplicationConnectorId, x.AccountTechnicalConnection.AccountId }).ToArrayAsync();
        Assert.Equal(2, assigned.Length);
        Assert.Contains(assigned, x => x.BusinessApplicationConnectorId == data.NewRelation.Id && x.AccountId == created.Id);
        Assert.Contains(assigned, x => x.BusinessApplicationConnectorId == data.OldRelation.Id && x.AccountId == data.Account.Id);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task LogicalAccountCreationRejectsAReusedAccountChangedAfterPreparation()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var creation = await CreationSeedAsync(db, false); var data = creation.Data;
        await AddCreationExpectedTargetAsync(db, data, data.OldConnector, data.OldApplication);
        data.Account.Status = "Active"; await db.SaveChangesAsync();
        var request = creation.Request with { Replicate = true, IsMainAccount = false, Decisions = [
            new(data.NewConnector.PublicId, "Create"), new(data.OldConnector.PublicId, "UseExisting", data.Account.PublicId, data.Account.RowVersion.ToArray())] };
        Assert.Equal(UseCaseHttpStatus.Ok, (await Model(db, data.Requester).CreateAccountsByConnectorAsync(data.Person.PublicId, request)).Status);
        var task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await using (var concurrent = fixture.CreateContext())
        {
            var account = await concurrent.Accounts.SingleAsync(x => x.Id == data.Account.Id);
            account.Notes = "Edición posterior"; await concurrent.SaveChangesAsync();
        }
        await Assert.ThrowsAsync<ResourceVersionConflictException>(() => Model(db, data.Requester).ApplyCreationPlanByInternalIdAsync(task.Id));
        await using var verify = fixture.CreateContext();
        Assert.False(await verify.Accounts.AnyAsync(x => x.Username == request.Username));
        Assert.Equal("Edición posterior", (await verify.Accounts.SingleAsync(x => x.Id == data.Account.Id)).Notes);
        Assert.Equal(1, await verify.ApplicationConnectorAccountRecipients.CountAsync());
        Assert.Empty(await verify.AccessRemediationTasks.ToArrayAsync());
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LogicalAccountCreationRevalidatesItsPersonAndCancellationPreservesTheEffectiveModel(bool changeIdentity)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var creation = await CreationSeedAsync(db, true);
        var model = Model(db, creation.Data.Requester);
        Assert.Equal(UseCaseHttpStatus.Ok, (await model.CreateAccountsByConnectorAsync(creation.Person.PublicId, creation.Request)).Status);
        var task = await db.ExecutionQueueItems.SingleAsync();
        var decisions = new AccessChangeTaskApplicationService(db, new Actor(creation.Data.Approver));
        foreach (var flow in await db.ApprovalWorkflows.OrderBy(x => x.Id).ToArrayAsync())
            Assert.Equal(UseCaseHttpStatus.Ok, (await decisions.ApproveAsync(task.PublicId, new("Aprobar el plan", flow.PublicId))).Status);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await using (var concurrent = fixture.CreateContext())
        {
            var person = await concurrent.Persons.SingleAsync(x => x.Id == creation.Person.Id);
            person.Notes = "Cambio posterior";
            if (changeIdentity) person.EmployeeNumber += "-otro";
            await concurrent.SaveChangesAsync();
        }
        if (!changeIdentity)
        {
            var frozen = task.PayloadJson;
            await model.ApplyCreationPlanByInternalIdAsync(task.Id);
            await model.ApplyCreationPlanByInternalIdAsync(task.Id);
            await using var applied = fixture.CreateContext();
            Assert.Equal("Cambio posterior", (await applied.Persons.SingleAsync(x => x.Id == creation.Person.Id)).Notes);
            Assert.Equal(creation.Request.Username, (await applied.Accounts.SingleAsync(x => x.PersonId == creation.Person.Id)).Username);
            Assert.Equal(frozen, (await applied.ExecutionQueueItems.SingleAsync(x => x.Id == task.Id)).PayloadJson);
            Assert.NotNull((await applied.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == task.Id)).AppliedAt);
            Assert.Single(await applied.ApprovalWorkflows.Where(x => x.SourceId == task.PublicId && x.Status == "Approved").ToArrayAsync());
            return;
        }
        await Assert.ThrowsAsync<InvalidOperationException>(() => model.ApplyCreationPlanByInternalIdAsync(task.Id));
        task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Paused; await db.SaveChangesAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await decisions.RevertAsync(task.PublicId)).Status);
        await AssertCreationUnchangedAsync(fixture, creation.Person.Id);
        await using var verify = fixture.CreateContext();
        Assert.Equal("Cambio posterior", (await verify.Persons.SingleAsync(x => x.Id == creation.Person.Id)).Notes);
        Assert.Equal(ExecutionQueueStatuses.Cancelled, (await verify.ExecutionQueueItems.SingleAsync()).Status);
        Assert.Single(await verify.ApprovalWorkflows.Where(x => x.Status == "Approved").ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task LogicalAccountCreationHttpEnforcesPermissionsAndRejectsUnknownIntentOrInvalidDecisions()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); CreationSeed creation;
        await using (var db = fixture.CreateContext()) creation = await CreationSeedAsync(db, true);
        await fixture.StartAsync(sp =>
        {
            var model = Model(sp.GetRequiredService<SataxisDbContext>(), creation.Data.Requester);
            return new PersonApplicationConnectorAccountRecipientsController(model, accountModels: model);
        });
        var route = $"/api/persons/{creation.Person.PublicId}/applicationconnectoraccountrecipients/accounts";
        var body = JsonSerializer.SerializeToNode(creation.Request, new JsonSerializerOptions(JsonSerializerDefaults.Web))!.AsObject();
        Assert.Equal(HttpStatusCode.Unauthorized, await fixture.SendAsync(HttpMethod.Post, route, body.ToJsonString()));
        fixture.SetRole("Auditor"); Assert.Equal(HttpStatusCode.Forbidden, await fixture.SendAsync(HttpMethod.Post, route, body.ToJsonString()));
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        var invalid = (JsonObject)body.DeepClone(); invalid["executeExternalCreation"] = true;
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Post, route, invalid.ToJsonString()));
        invalid = (JsonObject)body.DeepClone(); invalid["decisions"]![0]!["otraPropiedad"] = true;
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Post, route, invalid.ToJsonString()));
        invalid = (JsonObject)body.DeepClone(); invalid["decisions"] = null;
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Post, route, invalid.ToJsonString()));
        invalid = (JsonObject)body.DeepClone(); invalid["decisions"]![0] = null;
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Post, route, invalid.ToJsonString()));
        Assert.Equal(HttpStatusCode.NotFound, await fixture.SendAsync(HttpMethod.Post,
            route.Replace(creation.Person.PublicId.ToString(), Guid.NewGuid().ToString()), body.ToJsonString()));
        await using (var verify = fixture.CreateContext()) Assert.Empty(await verify.ExecutionQueueItems.ToArrayAsync());
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Post, route, body.ToJsonString()));
        await AssertCreationUnchangedAsync(fixture, creation.Person.Id);
        await using var final = fixture.CreateContext();
        Assert.Single(await final.ApprovalWorkflows.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task LogicalAccountCreationBlocksAnInactiveRecipientOfAnotherAccountBeforeRequestingApproval()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var creation = await CreationSeedAsync(db, true); var data = creation.Data;
        await AddCreationExpectedTargetAsync(db, data, data.OldConnector, data.OldApplication);
        var request = creation.Request with { FirstConnectorId = data.OldConnector.PublicId, IsMainAccount = false,
            Decisions = [new(data.OldConnector.PublicId, "Create")] };
        Assert.Equal(UseCaseHttpStatus.Conflict, (await Model(db, data.Requester).CreateAccountsByConnectorAsync(data.Person.PublicId, request)).Status);
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync()); Assert.Empty(await db.ApprovalWorkflows.ToArrayAsync());
        Assert.Equal(data.OldRecipient.Id, (await db.ApplicationConnectorAccountRecipients.SingleAsync()).Id);
        Assert.False(await db.Accounts.AnyAsync(x => x.Username == request.Username));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ConcurrentLogicalAccountCreationRegistersOneCompletePlanForThePerson()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); CreationSeed creation;
        await using (var seed = fixture.CreateContext()) creation = await CreationSeedAsync(seed, true);
        await using var first = fixture.CreateContext(); await using var second = fixture.CreateContext();
        var results = await Task.WhenAll(Model(first, creation.Data.Requester).CreateAccountsByConnectorAsync(creation.Person.PublicId, creation.Request),
            Model(second, creation.Data.Requester).CreateAccountsByConnectorAsync(creation.Person.PublicId, creation.Request));
        Assert.Single(results.Where(x => x.Status == UseCaseHttpStatus.Ok));
        Assert.Single(results.Where(x => x.Status == UseCaseHttpStatus.Conflict));
        await using var verify = fixture.CreateContext(); Assert.Single(await verify.ExecutionQueueItems.ToArrayAsync());
        Assert.Single(await verify.ApprovalWorkflows.ToArrayAsync());
        await AssertCreationUnchangedAsync(fixture, creation.Person.Id);
    }

    private static async Task<CreationSeed> CreationSeedAsync(SataxisDbContext db, bool approvals)
    {
        var data = await SeedAsync(db, approvals);
        var person = new Person { EmployeeNumber = "ALTA", FirstName = "Alta", LastName = "Gobernada" };
        db.AddRange(person, new SystemParameter { Key = AccountCreationParameters.AllowAccountReuseOnReplication, Value = "true" },
            new ActionGovernancePolicy { Code = "CREATE_ACCOUNT", Name = "Crear Cuenta lógica", EntityType = nameof(Account),
                OperationType = ExecutionOperationTypes.Create, ExecutionMode = ActionExecutionModes.Governed, Status = "Active",
                RequiredApprovalCount = approvals ? 1 : 0, ApprovalLevels = approvals ? [new() { UserId = data.Approver.PublicId }] : [] });
        await db.SaveChangesAsync();
        var laborRoleId = await db.PersonAdditionalLaborRoleAssignments.Where(x => x.PersonId == data.Person.Id).Select(x => x.LaborRoleId).SingleAsync();
        db.Add(new PersonAdditionalLaborRoleAssignment { PersonId = person.Id, LaborRoleId = laborRoleId, AssignmentReason = "Prueba de alta", AssignmentSource = "Test" });
        await db.SaveChangesAsync();
        return new(data, person, new("alta.gobernada", null, data.NewConnector.PublicId, false,
            [new(data.NewConnector.PublicId, "Create")], false, "Plan aprobado completo", "Crear Cuenta lógica de prueba"));
    }

    private static async Task AddCreationExpectedTargetAsync(SataxisDbContext db, Seeded data, Connector connector, BusinessApplication application)
    {
        var role = new TechnicalRole { Code = connector.Code, Name = connector.Name, BusinessApplicationId = application.Id, ConnectorId = connector.Id,
            MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement, DefaultTargetScope = TechnicalRoleOperationTargetScopes.RoleOnly };
        db.Add(role); await db.SaveChangesAsync();
        var laborRoleId = await db.PersonAdditionalLaborRoleAssignments.Where(x => x.PersonId == data.Person.Id).Select(x => x.LaborRoleId).SingleAsync();
        db.Add(new LaborRoleTechnicalRoleRequirement { LaborRoleId = laborRoleId, TechnicalRoleId = role.Id }); await db.SaveChangesAsync();
    }

    private static async Task<Connector> AddCreationConnectorAsync(SataxisDbContext db, Seeded data, string code)
    {
        var connector = new Connector { Code = code, Name = code, TechnicalConnectionId = data.NewConnector.TechnicalConnectionId };
        db.Add(connector); await db.SaveChangesAsync();
        db.Add(new BusinessApplicationConnector { BusinessApplicationId = data.NewRelation.BusinessApplicationId, ConnectorId = connector.Id });
        await AddCreationExpectedTargetAsync(db, data, connector, await db.BusinessApplications.SingleAsync(x => x.Id == data.NewRelation.BusinessApplicationId));
        return connector;
    }

    private static async Task AssertCreationUnchangedAsync(PartialUpdateSqlFixture fixture, long personId)
    {
        await using var verify = fixture.CreateContext();
        Assert.False(await verify.Accounts.AnyAsync(x => x.PersonId == personId));
        Assert.False(await verify.ApplicationConnectorAccountRecipients.AnyAsync(x => x.PersonId == personId));
        Assert.False(await verify.AccessRemediationTasks.AnyAsync(x => x.PersonId == personId));
        Assert.False(await verify.AccessChangeEntitySnapshots.AnyAsync(x => x.AppliedAt.HasValue));
    }

    private sealed record CreationSeed(Seeded Data, Person Person, CreatePersonAccountsByConnectorRequest Request);
}
