using SATAxis.Application.Auth;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class BusinessApplicationConnectorRegressionTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("Person"), InlineData("Account")]
    public async Task ManualSynchronizationWithoutApprovalKeepsOptionalReasonAbsentAndItsInitiator(string entity)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var (db, definition) = await CreateExternalResolutionTestContextAsync("CommandLine", "CommandLine", "consulta", fixture.CreateContext().Database.GetConnectionString());
        await using (db)
        {
            var seed = await ManualSeedAsync(db, definition);
            var policy = await db.ActionGovernancePolicies.SingleAsync(value => value.EntityType == entity
                && value.OperationType == ExecutionOperationTypes.SynchronizeAccess);
            policy.ExecutionMode = ActionExecutionModes.Immediate;
            policy.RequiredApprovalCount = 0;
            policy.ApprovalLevels = [];
            policy.OperationReasonMode = nameof(ActionOperationReasonMode.Optional);
            await db.SaveChangesAsync();
            var service = ManualService(db, seed.Requester);
            var response = entity == "Person"
                ? await service.RequestPersonSynchronizationAsync(seed.Person.PublicId, "", new("ConnectorApplications"))
                : await service.RequestAccountSynchronizationAsync(seed.Person.PublicId, seed.Accounts[0].PublicId, null, null, "");
            Assert.Equal(UseCaseHttpStatus.Ok, response.Status);
            var origin = await db.ExecutionQueueItems.SingleAsync();
            Assert.Equal("WaitingManual", WorkerDispatchMetadata.ReadFromResult(origin.ResultJson)?.Status);
            Assert.Empty(await db.ApprovalWorkflows.ToArrayAsync());
            Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
            await DispatchManualSynchronizationAsync(db, origin, seed.Requester);
            await service.ApplyByInternalTaskIdAsync(origin.Id);
            using var payload = JsonDocument.Parse(origin.PayloadJson);
            Assert.Null(payload.RootElement.GetProperty("reason").GetString());
            var task = await db.AccessRemediationTasks.OrderBy(item => item.Id).FirstAsync();
            using var context = JsonDocument.Parse(task.OperationReasonContextJson);
            Assert.Equal("Absent", context.RootElement.GetProperty("origin").GetString());
            Assert.Equal(seed.Requester.PublicId, context.RootElement.GetProperty("initiatorUserId").GetGuid());
        }
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("Person", false), InlineData("Account", false), InlineData("Person", true), InlineData("Account", true)]
    public async Task ManualSynchronizationHasOneApprovalForTheWholeSelectionSql(string entity, bool reject)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var (db, definition) = await CreateExternalResolutionTestContextAsync("CommandLine", "CommandLine", "consulta", fixture.CreateContext().Database.GetConnectionString());
        await using (db)
        {
            var seed = await ManualSeedAsync(db, definition);
            var service = ManualService(db, seed.Requester);
            var response = entity == "Person"
                ? await service.RequestPersonSynchronizationAsync(seed.Person.PublicId, "Control completo", new("ConnectorApplications"))
                : await service.RequestAccountSynchronizationAsync(seed.Person.PublicId, seed.Accounts[0].PublicId, null, null, "Control completo");
            Assert.Equal(UseCaseHttpStatus.Ok, response.Status);
            var root = await db.ExecutionQueueItems.SingleAsync();
            Assert.Single(await db.ApprovalWorkflows.ToArrayAsync()); Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
            // El mismo pedido no crea otro flujo ni divide el conjunto por Cuenta/Aplicación.
            if (entity == "Person") await service.RequestPersonSynchronizationAsync(seed.Person.PublicId, "Control completo", new("ConnectorApplications"));
            else await service.RequestAccountSynchronizationAsync(seed.Person.PublicId, seed.Accounts[0].PublicId, null, null, "Control completo");
            Assert.Single(await db.ExecutionQueueItems.ToArrayAsync());
            if (reject)
            {
                Assert.Equal(UseCaseHttpStatus.Ok, (await new AccessChangeTaskApplicationService(db, new ManualActor(seed.Approver))
                    .RejectAsync(root.PublicId, new("No autorizado"))).Status);
                Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync()); return;
            }
            await ManualRunningAsync(db, root);
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.ApplyByInternalTaskIdAsync(root.Id));
            await ManualApproveAsync(db, root, seed.Approver);
            var connector = await db.Connectors.SingleAsync(); connector.Name = "Conector corregido"; await db.SaveChangesAsync();
            // Una Cuenta nueva después de aprobar no se incorpora al alcance autorizado.
            db.Accounts.Add(new Account { PersonId = seed.Person.Id, Username = "posterior", TechnicalPlatformId = seed.Accounts[0].TechnicalPlatformId });
            await db.SaveChangesAsync();
            var result = await service.ApplyByInternalTaskIdAsync(root.Id);
            Assert.Equal(entity == "Person" ? 4 : 2, result.GeneratedTasks);
            var children = await db.AccessRemediationTasks.OrderBy(x => x.Id).ToArrayAsync();
            Assert.Equal(entity == "Person" ? 6 : 3, children.Length);
            Assert.All(children, x => Assert.Contains(x.AccountId, seed.Accounts.Select(a => (long?)a.Id)));
            Assert.All(children, x => Assert.Equal(0, x.RequiredApprovalCount));
            await service.ApplyByInternalTaskIdAsync(root.Id);
            Assert.Equal(children.Length, await db.AccessRemediationTasks.CountAsync());
            Assert.NotNull((await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == root.Id)).AppliedAt);
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SynchronizationResolvesApplicationsForTheSelectedAccountWithoutRecipientLinks()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var connection = fixture.CreateContext();
        var (db, definition) = await CreateExternalResolutionTestContextAsync("CommandLine", "CommandLine", "consulta",
            connection.Database.GetConnectionString());
        await using (db)
        {
            var seed = await ManualSeedAsync(db, definition);
            var owner = new Person { EmployeeNumber = "RESP-SYNC", FirstName = "Ana", LastName = "Vera" };
            // Las dos Aplicaciones de prueba tienen el mismo responsable. La decisión conserva ambos destinos.
            db.SystemParameters.Add(new() { Key = "AllowMultipleSimultaneousPersonFunctions", Value = "true" });
            db.Persons.Add(owner);
            await db.SaveChangesAsync();
            seed.Approver.PersonId = owner.Id;
            var applications = await db.BusinessApplications.OrderBy(x => x.Id).ToArrayAsync();
            foreach (var application in applications) application.FunctionalOwnerPersonId = owner.Id;
            var policy = await db.ActionGovernancePolicies.SingleAsync(x => x.EntityType == nameof(Person)
                && x.OperationType == ExecutionOperationTypes.SynchronizeAccess);
            policy.Flows = [new(Guid.NewGuid(), "Aplicaciones de la selección", [ExecutionOperationTypes.SynchronizeAccess],
                [new() { SourceId = "Targets.ApplicationFunctional" }])];
            await db.SaveChangesAsync();
            var account = seed.Accounts[1];
            var result = await ManualService(db, seed.Requester).RequestPersonSynchronizationAsync(seed.Person.PublicId,
                "Revisar destinos sin receptor previo", new("ConnectorApplications", [account.PublicId]));
            Assert.Equal(UseCaseHttpStatus.Ok, result.Status);
            var task = await db.ExecutionQueueItems.SingleAsync();
            var flow = await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == task.PublicId);
            Assert.Equal(2, flow.Resolution!.RequiredDecisions);
            Assert.Equal(applications.Select(x => $"Application.Functional:{x.Id}").Order(),
                flow.Resolution.Obligations.Select(x => Assert.Single(x.Responsibilities)).Order());
            Assert.All(flow.Resolution.Obligations, x => Assert.Equal(seed.Approver.PublicId, x.UserId));
            Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
            Assert.False(await db.ApplicationConnectorAccountRecipients.AnyAsync(x => x.AccountTechnicalConnection.AccountId == account.Id));
        }
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("AcceptRisk"), InlineData("MarkFalsePositive")]
    public async Task ManualDeviationDecisionWaitsAndAppliesExactlyOnceSql(string operation)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var (db, definition) = await CreateExternalResolutionTestContextAsync("CommandLine", "CommandLine", "consulta", fixture.CreateContext().Database.GetConnectionString());
        await using (db)
        {
            var seed = await ManualSeedAsync(db, definition); var service = ManualService(db, seed.Requester);
            var deviation = await db.AccessDeviations.SingleAsync(); var version = deviation.RowVersion.ToArray();
            var response = await service.RequestDeviationDecisionAsync(deviation.PublicId, operation,
                new() { Comment = "Revisado", RowVersion = version });
            Assert.NotNull(Assert.IsType<AccessDeviationResponse>(response.Value).GovernedTask);
            Assert.Equal(AccessDeviationStatuses.Open, (await db.AccessDeviations.AsNoTracking().SingleAsync()).Status);
            var task = await db.ExecutionQueueItems.SingleAsync();
            var center = new UserNotificationCenterService(db, new ManualActor(seed.Approver));
            var notice = Assert.Single((await center.ListAsync(new() { RequiresAction = true }, false, default)).Items);
            Assert.True(notice.CanApprove); Assert.Equal("Ana Prueba", notice.Event!.Resource);
            Assert.Contains(notice.Event.Facts, x => x.Label == "Cuenta" && x.Value.Contains("uno"));
            Assert.Equal("accessDeviation", notice.Event.PrimaryResource!.Kind);
            var detail = (await center.DetailAsync(notice.Id, default))!;
            Assert.Contains(detail.Resources!, x => x.Kind == "accessDeviation" && x.Id == deviation.PublicId);
            Assert.Contains(detail.Resources!, x => x.Kind == "person" && x.Id == seed.Person.PublicId);
            Assert.Contains(detail.Context!.Changes, x => x.Field == "Estado" && x.After == (operation == "AcceptRisk" ? "Riesgo aceptado" : "Falso positivo"));
            await ManualRunningAsync(db, task);
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.ApplyByInternalTaskIdAsync(task.Id));
            await ManualApproveAsync(db, task, seed.Approver); await service.ApplyByInternalTaskIdAsync(task.Id);
            var saved = await db.AccessDeviations.AsNoTracking().SingleAsync();
            Assert.Equal(operation == "AcceptRisk" ? "AcceptedRisk" : "FalsePositive", saved.Status);
            var resolutionAudit = await db.AuditLogs.SingleAsync(x => x.TargetEntityPublicId == deviation.PublicId
                && x.Action == "AccessDeviation" + saved.Status);
            var reasonContext = OperationReasonContextStorage.Read(resolutionAudit.OperationReasonContextJson)!;
            Assert.Equal("HumanReused", reasonContext.Origin);
            Assert.Equal(seed.Requester.PublicId, reasonContext.AuthorUserId);
            Assert.Equal(seed.Requester.PublicId, reasonContext.InitiatorUserId);
            Assert.Equal(task.PublicId, reasonContext.OriginTaskId);
            Assert.Equal("Revisado", resolutionAudit.Justification);
            var finalVersion = saved.RowVersion; await service.ApplyByInternalTaskIdAsync(task.Id);
            Assert.Equal(finalVersion, (await db.AccessDeviations.AsNoTracking().SingleAsync()).RowVersion);
            var completed = await db.ExecutionQueueItems.SingleAsync(x => x.Id == task.Id);
            completed.Status = "Failed"; completed.StartedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
            Assert.Equal(UseCaseHttpStatus.BadRequest, (await new AccessChangeTaskApplicationService(db, new ManualActor(seed.Requester)).RevertAsync(task.PublicId)).Status);
            Assert.Equal(finalVersion, (await db.AccessDeviations.AsNoTracking().SingleAsync()).RowVersion);
        }
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("Grant", true), InlineData("Revoke", true), InlineData("Grant", false)]
    public async Task ManualRemediationAndSpecificAccessKeepIndependentApprovalsSql(string operation, bool hasIdentity)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var (db, definition) = await CreateExternalResolutionTestContextAsync("CommandLine", "CommandLine", "consulta", fixture.CreateContext().Database.GetConnectionString());
        await using (db)
        {
            var seed = await ManualSeedAsync(db, definition); var service = ManualService(db, seed.Requester);
            var deviation = await db.AccessDeviations.SingleAsync(); deviation.DeviationType = operation == "Grant" ? "MissingRequiredAccess" : "UnauthorizedAccess";
            if (!hasIdentity) { deviation.PersonId = null; deviation.AccountId = null; }
            await db.SaveChangesAsync();
            var request = new CreateAccessRemediationRequest(deviation.PublicId, null, null, operation + "TechnicalPermission", "Acceso directo", IsAutomatic: false, Justification: "Autorizado");
            var response = await service.RequestRemediationAsync(request); Assert.Null(response.Id); Assert.NotNull(response.GovernedTask);
            var root = await db.ExecutionQueueItems.SingleAsync(); Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
            await ManualApproveAsync(db, root, seed.Approver);
            var result = await service.ApplyByInternalTaskIdAsync(root.Id); Assert.NotNull(result.AccessRemediationTaskId);
            var child = await db.AccessRemediationTasks.SingleAsync(); Assert.Equal("PendingApproval", child.Status);
            var flows = await db.ApprovalWorkflows.OrderBy(x => x.Id).ToArrayAsync(); Assert.Equal(2, flows.Length);
            Assert.Equal("Approved", flows[0].Status); Assert.Equal("Pending", flows[1].Status);
            Assert.Equal(seed.Requester.Id, flows[1].RequesterSysUserId);
            var remediator = ManualRemediationService(db, seed.Approver);
            Assert.NotNull(await remediator.ApproveAsync(child.PublicId, "También apruebo este acceso", workflowId: flows[1].PublicId));
            Assert.Equal(2, await db.ApprovalWorkflowDecisions.CountAsync());
            await service.ApplyByInternalTaskIdAsync(root.Id); Assert.Single(await db.AccessRemediationTasks.ToArrayAsync());
        }
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false), InlineData(true)]
    public async Task ManualScheduledJobAuthorizesIntentAndPreservesRetrySql(bool changeDefinition)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var (db, definition) = await CreateExternalResolutionTestContextAsync("CommandLine", "CommandLine", "consulta", fixture.CreateContext().Database.GetConnectionString());
        await using (db)
        {
            var seed = await ManualSeedAsync(db, definition); var service = ManualService(db, seed.Requester);
            var job = await db.ScheduledJobs.SingleAsync(); var result = await service.RequestJobExecutionAsync(job.PublicId,
                operationReason: "Ejecución manual para revisar los datos");
            Assert.NotNull(result!.GovernedTask); var root = await db.ExecutionQueueItems.SingleAsync();
            using (var payload = JsonDocument.Parse(root.PayloadJson))
                Assert.Equal("Ejecución manual para revisar los datos", payload.RootElement.GetProperty("reason").GetString());
            await ManualApproveAsync(db, root, seed.Approver);
            job.LastResultMessage = "Resultado automático concurrente"; job.LastRunAt = DateTimeOffset.UtcNow;
            if (changeDefinition) job.ParametersJson = "{\"alcance\":\"otro\"}";
            await db.SaveChangesAsync();
            if (changeDefinition) { await Assert.ThrowsAsync<InvalidOperationException>(() => service.ApplyByInternalTaskIdAsync(root.Id)); return; }
            var applied = await service.ApplyByInternalTaskIdAsync(root.Id); Assert.NotNull(applied.ExecutionQueueItemId);
            var audit = await db.AuditLogs.SingleAsync(x => x.Action == "ApplyManualBusinessAction" && x.TargetEntityPublicId == job.PublicId);
            Assert.Equal("Ejecución manual para revisar los datos", audit.Justification);
            using (var context = JsonDocument.Parse(audit.OperationReasonContextJson))
                Assert.Equal(root.PublicId, context.RootElement.GetProperty("originTaskId").GetGuid());
            await service.ApplyByInternalTaskIdAsync(root.Id);
            var execution = Assert.Single(await db.ExecutionQueueItems.Where(x => x.JobType == ExecutionQueueTypes.ScheduledJob).ToArrayAsync());
            Assert.Equal(root.Id, execution.ParentExecutionQueueItemId);
        }
    }

    private static ManualBusinessActionService ManualService(SataxisDbContext db, SysUser user, Guid? key = null)
    {
        var audit = PartialUpdateSqlFixture.Audit(db); var queue = new ExecutionQueueService(db);
        var actor = new ManualActor(user) { ModelSubmissionKey = key };
        var tasks = new AccessChangeTaskApplicationService(db, actor, audit: audit);
        var effective = new EffectiveAccessCalculationService(db);
        return new(db, audit, tasks, ManualRemediationService(db, user), new AccessReconciliationService(db, audit),
            new AccessCatalogPublicBoundaryService(db), new ApplicationConnectorAccountRecipientAccessService(db, effective,
                new AccessGovernancePolicyService(db), audit, queue, modelTasks: tasks, requester: actor), new ScheduledJobService(db, queue),
            new ResourcePermissionEvaluator(db, actor));
    }
    private static AccessRemediationTaskService ManualRemediationService(SataxisDbContext db, SysUser user)
        => new(db, PartialUpdateSqlFixture.Audit(db), new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), new EffectiveAccessCalculationService(db), null!),
            new ManualActor(user), new ExecutionQueueService(db), changeTasks: new AccessChangeTaskApplicationService(db, new ManualActor(user)));
    private static async Task DispatchManualSynchronizationAsync(SataxisDbContext db, ExecutionQueueItem task, SysUser requester)
    {
        var tasks = new AccessChangeTaskApplicationService(db, new ManualActor(requester));
        Assert.Equal(UseCaseHttpStatus.Ok, (await tasks.ApplyNowAsync(new([task.PublicId], "Inicio manual de la revisión"))).Status);
        await ManualRunningAsync(db, task);
    }

    private static async Task ManualRunningAsync(SataxisDbContext db, ExecutionQueueItem task)
    { var current = await db.ExecutionQueueItems.SingleAsync(x => x.Id == task.Id); current.Status = "Running"; await db.SaveChangesAsync(); }
    private static async Task ManualApproveAsync(SataxisDbContext db, ExecutionQueueItem task, SysUser approver)
    {
        var current = await db.ExecutionQueueItems.SingleAsync(x => x.Id == task.Id); current.Status = "Paused"; await db.SaveChangesAsync();
        var flow = await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == task.PublicId && x.IsCurrent);
        var approval = await new AccessChangeTaskApplicationService(db, new ManualActor(approver)).ApproveAsync(task.PublicId, new("Revisado", flow.PublicId));
        Assert.True(approval.Status == UseCaseHttpStatus.Ok, JsonSerializer.Serialize(approval));
        await ManualRunningAsync(db, task);
    }
    private static async Task<ManualSeed> ManualSeedAsync(SataxisDbContext db, BusinessApplicationConnector definition)
    {
        var requester = new SysUser { Username = "solicita", Email = "s@example.invalid", IsActive = true };
        var approver = new SysUser { Username = "aprueba", Email = "a@example.invalid", IsActive = true };
        var role = new SysRole { Code = SysRoleCodes.IamAdministrator, Name = "Administrador", IsActive = true };
        var person = new Person { EmployeeNumber = "MANUAL", FirstName = "Ana", LastName = "Prueba" };
        var job = new ScheduledJob { Code = "LIST_PERSONS", Name = "Proceso", JobType = "Report", ScheduleType = "Manual" };
        var otherApp = new BusinessApplication { Code = "OTRA", Name = "Otra Aplicación" };
        db.AddRange(requester, approver, role, person, job, otherApp); await db.SaveChangesAsync();
        db.AddRange(new SysUserRole { SysUserId = requester.Id, SysRoleId = role.Id }, new SysUserRole { SysUserId = approver.Id, SysRoleId = role.Id });
        db.AddRange(ResourcePermissionCatalog.InitialPermissions(role.Code)
            .Select(permission => new SysRoleResourcePermission { SysRoleId = role.Id, PermissionKey = permission }));
        var connector = await db.Connectors.Include(x => x.TechnicalConnection).SingleAsync();
        var secondDefinition = new BusinessApplicationConnector { ConnectorId = connector.Id, BusinessApplicationId = otherApp.Id };
        var accounts = new[] { "uno", "dos" }.Select(name => new Account { Username = name, PersonId = person.Id, TechnicalPlatformId = connector.TechnicalConnection.TechnicalPlatformId }).ToArray();
        db.AddRange(accounts); db.Add(secondDefinition); await db.SaveChangesAsync();
        foreach (var account in accounts)
        {
            var identity = new AccountTechnicalConnection { AccountId = account.Id, ConnectorId = connector.Id, TechnicalConnectionId = connector.TechnicalConnectionId };
            db.Add(identity); await db.SaveChangesAsync();
            foreach (var link in account == accounts[0] ? new[] { definition, secondDefinition } : []) db.Add(new ApplicationConnectorAccountRecipient { PersonId = person.Id,
                AccountTechnicalConnectionId = identity.Id, BusinessApplicationConnectorId = link.Id });
        }
        var resource = new TechnicalAccessResource { Code = "ACCESO", TechnicalConnectionId = connector.TechnicalConnectionId, BusinessApplicationId = definition.BusinessApplicationId, ExternalReference = "grupo" };
        db.Add(resource); await db.SaveChangesAsync();
        var permission = new TechnicalPermission { Code = "ACCESO", Name = "Acceso", BusinessApplicationId = definition.BusinessApplicationId,
            ConnectorId = connector.Id, TechnicalAccessResourceId = resource.Id };
        db.Add(permission); await db.SaveChangesAsync();
        db.Add(new AccessDeviation { DeviationNumber = "D-MANUAL", DeviationType = "UnauthorizedAccess", Status = "Open", PersonId = person.Id,
            AccountId = accounts[0].Id, TechnicalPlatformId = accounts[0].TechnicalPlatformId, BusinessApplicationId = definition.BusinessApplicationId,
            ConnectorId = connector.Id, TechnicalPermissionId = permission.Id });
        db.Add(new AccessGovernancePolicy { Code = "ESPECIAL", Name = "Refuerzo del acceso", TechnicalPermissionId = permission.Id,
            RequiredApprovalCount = 1, ApprovalLevels = [new() { UserId = approver.PublicId }], Status = "Active" });
        foreach (var (entity, operation) in new[] { ("Person", "SynchronizeAccess"), ("Account", "SynchronizeAccess"),
            ("AccessDeviation", "Grant"), ("AccessDeviation", "Revoke"), ("AccessDeviation", "AcceptRisk"), ("AccessDeviation", "MarkFalsePositive"), ("ScheduledJob", "RunManually") })
            db.Add(new ActionGovernancePolicy { Code = entity + operation, Name = entity + operation, EntityType = entity, OperationType = operation,
                ExecutionMode = "Governed", RequiredApprovalCount = 1, ApprovalLevels = [new() { UserId = approver.PublicId }], Status = "Active" });
        await db.SaveChangesAsync(); return new(requester, approver, person, accounts);
    }
    private sealed record ManualSeed(SysUser Requester, SysUser Approver, Person Person, Account[] Accounts);
    private sealed class ManualActor(SysUser user) : ICurrentSysUserService
    {
        public Guid? ModelSubmissionKey { get; init; }
        public long? SysUserId => user.Id; public Guid? SysUserPublicId => user.PublicId; public string Username => user.Username;
        public IReadOnlyList<string> Roles => [SysRoleCodes.IamAdministrator]; public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba SQL de acciones manuales"; public string CorrelationId => "gobierno-manual";
        public string RequestPath => "/api"; public string HttpMethod => "POST";
    }
}
