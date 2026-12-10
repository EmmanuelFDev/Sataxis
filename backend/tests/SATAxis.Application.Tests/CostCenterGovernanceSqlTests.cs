using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

public sealed partial class CostCenterGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task CenterCodeRequiresApproval() => VerifyAttributeAsync("code");
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task CenterNameRequiresApproval() => VerifyAttributeAsync("name");
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task CenterCompanyRequiresApproval() => VerifyAttributeAsync("companyId");
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task CenterPersonSelectionRequiresApproval() => VerifyAttributeAsync("personIds");
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task CenterActivationRequiresApproval() => VerifyAttributeAsync("activate");

    private static async Task VerifyAttributeAsync(string field)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db);
        if (field == "activate") { data.Type.Status = "Inactive"; await db.SaveChangesAsync(); }
        var request = Request(data, field); var model = Service(db, data);
        var response = Assert.IsType<CostCenterResponse>((await SaveAsync(model, data, request)).Value);
        Assert.NotNull(response.GovernedTask); Assert.Equal("Original", response.Name); Assert.Empty(response.Persons!);
        var task = await db.ExecutionQueueItems.SingleAsync(); await RunningAsync(db, task);
        await Assert.ThrowsAsync<InvalidOperationException>(() => model.ApplyByInternalTaskIdAsync(task.Id));
        await ApproveAllAsync(db, data, task); await RunningAsync(db, task);
        var queued = (await new ExecutionQueueService(db).GetByInternalIdAsync(task.Id))!;
        var handler = new AccessImpactQueueJobHandler(null!, null!, null!, null!, null!, null!, null!, costCenters: model);
        await handler.HandleAsync(new(queued, QueuePayload.Parse(queued.PayloadJson), new Runtime()), CancellationToken.None);
        await using var verify = fixture.CreateContext(); var saved = await verify.CostCenters.SingleAsync();
        Assert.Equal(request.Code, saved.Code); Assert.Equal(request.Name, saved.Name); Assert.Equal(request.Status, saved.Status);
        Assert.Equal(field == "companyId" ? data.Company.Id : null, saved.CompanyId);
        Assert.Equal(field == "personIds" ? data.Type.Id : null, (await verify.Persons.SingleAsync()).CostCenterId);
        var version = saved.RowVersion.ToArray(); await model.ApplyByInternalTaskIdAsync(task.Id);
        Assert.Equal(version, (await verify.CostCenters.AsNoTracking().SingleAsync()).RowVersion);
        Assert.NotNull((await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        var appliedAudit = await verify.AuditLogs.SingleAsync(x => x.Action == "Update" && x.TargetEntityType == nameof(CostCenter));
        Assert.Equal(request.OperationReason, appliedAudit.Justification);
        using (var context = JsonDocument.Parse(appliedAudit.OperationReasonContextJson))
            Assert.Equal(task.PublicId, context.RootElement.GetProperty("originTaskId").GetGuid());
        if (field == "personIds")
        {
            var relationAudit = await verify.AuditLogs.SingleAsync(x => x.Action == "SyncPersons" && x.TargetEntityType == nameof(CostCenter));
            Assert.Equal(appliedAudit.Justification, relationAudit.Justification);
            using var context = JsonDocument.Parse(relationAudit.OperationReasonContextJson);
            Assert.Equal(task.PublicId, context.RootElement.GetProperty("originTaskId").GetGuid());
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CenterAttributesPeopleAndDeactivationWaitForBothIndependentApprovals()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db);
        data.Person.CostCenterId = data.Type.Id; await db.SaveChangesAsync(); var model = Service(db, data);
        await SaveAsync(model, data, Request(data, "mixed"));
        var task = await db.ExecutionQueueItems.SingleAsync(); var flows = await db.ApprovalWorkflows.OrderBy(x => x.Id).ToArrayAsync(); Assert.Equal(2, flows.Length);
        var approvals = new AccessChangeTaskApplicationService(db, new Actor(data.Approver));
        Assert.Equal(UseCaseHttpStatus.Ok, (await approvals.ApproveAsync(task.PublicId, new("Primera revisión", flows[0].PublicId))).Status);
        await RunningAsync(db, task); await Assert.ThrowsAsync<InvalidOperationException>(() => model.ApplyByInternalTaskIdAsync(task.Id));
        await using (var verify = fixture.CreateContext())
        {
            var unchanged = await verify.CostCenters.SingleAsync(); Assert.Equal("Original", unchanged.Name); Assert.Equal("Active", unchanged.Status);
            Assert.Equal(data.Type.Id, (await verify.Persons.SingleAsync()).CostCenterId);
        }
        task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Paused; await db.SaveChangesAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await approvals.ApproveAsync(task.PublicId, new("Segunda revisión", flows[1].PublicId))).Status);
        await RunningAsync(db, task); await model.ApplyByInternalTaskIdAsync(task.Id);
        await using var final = fixture.CreateContext(); var saved = await final.CostCenters.SingleAsync();
        Assert.Equal("Nuevo", saved.Name); Assert.Equal("Inactive", saved.Status); Assert.Null((await final.Persons.SingleAsync()).CostCenterId);
        Assert.Equal(2, await final.ApprovalWorkflowDecisions.CountAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CenterCreationDoesNotAssignPeopleBeforeItsApprovalAndCannotBypassCreateAfterRejection()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db); var model = Service(db, data);
        var created = Assert.IsType<CostCenterResponse>((await model.CreateAsync(new("ALTA", "Alta", null, "Active", [data.Person.PublicId], "Alta solicitada"))).Value);
        var draft = await db.CostCenters.SingleAsync(x => x.PublicId == created.Id);
        Assert.True(draft.CreationPending); Assert.Equal("Inactive", draft.Status); Assert.Null((await db.Persons.AsNoTracking().SingleAsync()).CostCenterId);
        var first = await db.ExecutionQueueItems.SingleAsync(); var flow = await db.ApprovalWorkflows.SingleAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await new AccessChangeTaskApplicationService(db, new Actor(data.Approver))
            .RejectAsync(first.PublicId, new("Revisar el alta", flow.PublicId))).Status);
        var activate = await db.ActionGovernancePolicies.SingleAsync(x => x.OperationType == ExecutionOperationTypes.Activate);
        activate.ExecutionMode = ActionExecutionModes.Immediate; activate.RequiredApprovalCount = 0; activate.ApprovalLevels = []; await db.SaveChangesAsync();
        var put = new PutCostCenterRequest { RowVersion = created.RowVersion, Code = created.Code, Name = created.Name,
            CompanyId = null, Status = "Active", PersonIds = [data.Person.PublicId], OperationReason = "Alta revisada" };
        await model.UpdateAsync(created.Id, put, new([], []));
        var second = await db.ExecutionQueueItems.OrderByDescending(x => x.Id).FirstAsync(); Assert.Equal(ExecutionOperationTypes.Create, second.OperationType);
        await ApproveAllAsync(db, data, second); await RunningAsync(db, second); await model.ApplyByInternalTaskIdAsync(second.Id);
        await using var verify = fixture.CreateContext(); var saved = await verify.CostCenters.SingleAsync(x => x.Id == draft.Id);
        Assert.False(saved.CreationPending); Assert.Equal("Active", saved.Status); Assert.Equal(draft.Id, (await verify.Persons.SingleAsync()).CostCenterId);
        var creationAudit = await verify.AuditLogs.SingleAsync(x => x.Action == "ApplyCostCenterCreation");
        Assert.Equal("Alta revisada", creationAudit.Justification);
        using (var context = JsonDocument.Parse(creationAudit.OperationReasonContextJson))
            Assert.Equal(second.PublicId, context.RootElement.GetProperty("originTaskId").GetGuid());
        Assert.Null((await verify.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == first.Id)).AppliedAt);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CenterSelectionFreezesThePeopleAlreadyPresentAndTheRequestedPeople()
    {
        foreach (var addUnapprovedPerson in new[] { false, true })
        {
            await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
            await using var db = fixture.CreateContext(); var data = await SeedAsync(db); var model = Service(db, data);
            await SaveAsync(model, data, Request(data, "personIds")); var task = await db.ExecutionQueueItems.SingleAsync();
            await ApproveAllAsync(db, data, task); await RunningAsync(db, task);
            await using (var concurrent = fixture.CreateContext())
            {
                if (addUnapprovedPerson) concurrent.Add(new Person { EmployeeNumber = "OTRA", FirstName = "Otra", LastName = "Identidad", CostCenterId = data.Type.Id });
                else (await concurrent.Persons.SingleAsync()).FirstName = "Cambio posterior";
                await concurrent.SaveChangesAsync();
            }
            await Assert.ThrowsAsync<InvalidOperationException>(() => model.ApplyByInternalTaskIdAsync(task.Id));
            await using var verify = fixture.CreateContext(); Assert.Null((await verify.Persons.SingleAsync(x => x.Id == data.Person.Id)).CostCenterId);
            Assert.Null((await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CenterNoOpAndPendingProposalKeepTheCurrentModelAndRejectCompetingDeletion()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db); var model = Service(db, data);
        Assert.Null(Assert.IsType<CostCenterResponse>((await SaveAsync(model, data, Request(data, "same"))).Value).GovernedTask);
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
        await SaveAsync(model, data, Request(data, "name"));
        Assert.Equal(UseCaseHttpStatus.Conflict, (await SaveAsync(model, data, Request(data, "code"))).Status);
        Assert.Equal(UseCaseHttpStatus.Conflict, (await Lifecycle(db, data).DeleteCostCenterAsync(data.Type.PublicId, operationReason: "Baja solicitada")).Status);
        Assert.Single(await db.ExecutionQueueItems.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CenterAuditFailureRollsBackPeopleModelAndCheckpointTogether()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db); var model = Service(db, data);
        await SaveAsync(model, data, Request(data, "personIds")); var task = await db.ExecutionQueueItems.SingleAsync();
        await ApproveAllAsync(db, data, task); await RunningAsync(db, task);
        var originalVersion = data.Type.RowVersion.ToArray();
        await Assert.ThrowsAsync<InvalidOperationException>(() => Service(db, data, new FailingAudit()).ApplyByInternalTaskIdAsync(task.Id));
        await using (var verify = fixture.CreateContext())
        {
            Assert.Null((await verify.Persons.SingleAsync()).CostCenterId); Assert.Equal(originalVersion, (await verify.CostCenters.SingleAsync()).RowVersion);
            Assert.Null((await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        }
        await model.ApplyByInternalTaskIdAsync(task.Id);
        await using var final = fixture.CreateContext(); Assert.Equal(data.Type.Id, (await final.Persons.SingleAsync()).CostCenterId);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CenterApplicationAllowsHeartbeatAndProgressBeforeTheBusinessCommit()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); Seeded data; long taskId;
        const string worker = "Worker de Centros de Costo";
        await using (var setup = fixture.CreateContext())
        {
            data = await SeedAsync(setup, false); await SaveAsync(Service(setup, data), data, Request(data, "personIds"));
            var task = await setup.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Running;
            task.LockedByWorkerName = worker; task.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10); await setup.SaveChangesAsync(); taskId = task.Id;
        }
        await using var business = fixture.CreateContext();
        await SataxisEfTransaction.ExecuteAsync(business, async ct =>
        {
            await Service(business, data).ApplyByInternalTaskIdAsync(taskId, ct);
            await using var runtime = fixture.CreateContext(); var queue = new ExecutionQueueService(runtime);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await queue.HeartbeatByInternalIdAsync(taskId, worker, TimeSpan.FromMinutes(10), deadline.Token);
            Assert.Equal(80, (await queue.UpdateOwnedProgressByInternalIdAsync(taskId, worker, TimeSpan.FromMinutes(10), new(80, 1, 1, "Centro aplicado"), deadline.Token))!.ProgressPercent);
        }, isolationLevel: IsolationLevel.Serializable);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task DirectModelChangeCenterMixedPoliciesApplyTheWholeSaveAfterAnyRequiredVote()
    {
        foreach (var governedState in new[] { false, true })
        {
            await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
            await using var db = fixture.CreateContext(); var data = await SeedAsync(db);
            var attributes = await db.ActionGovernancePolicies.SingleAsync(x => x.OperationType == ExecutionOperationTypes.UpdateAttributes);
            attributes.ExecutionMode = ActionExecutionModes.Immediate; attributes.RequiredApprovalCount = 0; attributes.ApprovalLevels = [];
            if (!governedState)
            {
                var state = await db.ActionGovernancePolicies.SingleAsync(x => x.OperationType == ExecutionOperationTypes.Deactivate);
                state.ExecutionMode = ActionExecutionModes.Immediate; state.RequiredApprovalCount = 0; state.ApprovalLevels = [];
            }
            await db.SaveChangesAsync(); var model = Service(db, data);
            var response = Assert.IsType<CostCenterResponse>((await model.UpdateLocalAsync(data.Type.PublicId, Request(data, "mixed"),
                new(["code", "name", "companyId", "status", "personIds"], []), Guid.NewGuid(), default)).Value);
            var proposal = Assert.IsType<AccessChangeTaskDto>(response.GovernedTask);
            if (governedState)
            {
                Assert.Equal("Original", response.Name); Assert.Equal("Active", response.Status);
                Assert.Equal(ModelChangeRequestStatuses.PendingApproval, proposal.ApplicationStatus);
                var flow = await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == proposal.Id);
                var approval = new AccessChangeTaskApplicationService(db, new Actor(data.Approver), audit: PartialUpdateSqlFixture.Audit(db));
                proposal = Assert.IsType<AccessChangeTaskDto>((await approval.ApproveAsync(proposal.Id, new("Revisado", flow.PublicId))).Value);
            }
            Assert.Equal(ModelChangeRequestStatuses.Applied, proposal.ApplicationStatus);
            await using var verify = fixture.CreateContext(); var saved = await verify.CostCenters.SingleAsync();
            Assert.Equal("Nuevo", saved.Name); Assert.Equal("Inactive", saved.Status);
            Assert.False(await verify.ExecutionQueueItems.AnyAsync(x => x.JobType != ExecutionQueueTypes.Notification));
            Assert.Single(await verify.ModelChangeAttempts.Where(x => x.Result == "Applied").ToArrayAsync());
        }
    }

    private static Task<UseCaseResponse> SaveAsync(CostCenterApplicationService model, Seeded data, PutCostCenterRequest request)
        => model.UpdateAsync(data.Type.PublicId, request, new(["code", "name", "companyId", "status", "personIds"], []));
    private static CostCenterApplicationService Service(SataxisDbContext db, Seeded data, IAuditWriter? audit = null)
        => new(db, new RelationshipPublicBoundaryService(db), Lifecycle(db, data), audit ?? PartialUpdateSqlFixture.Audit(db), new AccessChangeTaskApplicationService(db, new Actor(data.Requester)));
    private static PutCostCenterRequest Request(Seeded data, string field) => new()
    {
        RowVersion = data.Type.RowVersion.ToArray(), Code = field == "code" ? "NUEVO" : data.Type.Code,
        Name = field is "name" or "mixed" ? "Nuevo" : data.Type.Name, CompanyId = field == "companyId" ? data.Company.PublicId : null,
        Status = field == "mixed" ? "Inactive" : field == "activate" ? "Active" : data.Type.Status,
        PersonIds = field == "personIds" ? [data.Person.PublicId] : [], OperationReason = "Cambio solicitado"
    };
    private static async Task<Seeded> SeedAsync(SataxisDbContext db, bool approvals = true)
    {
        var requester = new SysUser { Username = "solicitante", DisplayName = "Solicitante", Email = "solicitante@example.invalid", IsActive = true };
        var approver = new SysUser { Username = "aprobador", DisplayName = "Aprobador", Email = "aprobador@example.invalid", IsActive = true };
        var role = new SysRole { Code = SysRoleCodes.IamAdministrator, Name = "Administrador IAM", IsActive = true };
        var center = new CostCenter { Code = "CENTRO", Name = "Original", Status = "Active" };
        var company = new Company { Code = "EMP", Name = "Empresa", LegalName = "Empresa" };
        var person = new Person { EmployeeNumber = "P1", FirstName = "Persona", LastName = "Original" };
        db.AddRange(requester, approver, role, center, company, person, new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" }); await db.SaveChangesAsync();
        db.AddRange(new SysUserRole { SysUserId = requester.Id, SysRoleId = role.Id }, new SysUserRole { SysUserId = approver.Id, SysRoleId = role.Id });
        foreach (var operation in new[] { ExecutionOperationTypes.Create, ExecutionOperationTypes.UpdateAttributes, ExecutionOperationTypes.Activate, ExecutionOperationTypes.Deactivate, ExecutionOperationTypes.Delete })
            db.Add(new ActionGovernancePolicy { Code = "CENTRO_" + operation, Name = "Centro " + operation, EntityType = nameof(CostCenter), OperationType = operation,
                ExecutionMode = ActionExecutionModes.Governed, Status = GovernancePolicyStatuses.Active, RequiredApprovalCount = approvals ? 1 : 0,
                ApprovalLevels = approvals ? [new() { UserId = approver.PublicId }] : [] });
        await db.SaveChangesAsync(); return new(requester, approver, center, company, person);
    }
    private static async Task ApproveAllAsync(SataxisDbContext db, Seeded data, ExecutionQueueItem task)
    {
        var pending = await db.ExecutionQueueItems.SingleAsync(x => x.Id == task.Id); pending.Status = ExecutionQueueStatuses.Paused; await db.SaveChangesAsync();
        foreach (var flow in await db.ApprovalWorkflows.Where(x => x.SourceId == task.PublicId && x.IsCurrent).ToArrayAsync())
            Assert.Equal(UseCaseHttpStatus.Ok, (await new AccessChangeTaskApplicationService(db, new Actor(data.Approver)).ApproveAsync(task.PublicId, new("Revisado", flow.PublicId))).Status);
    }
    private static async Task RunningAsync(SataxisDbContext db, ExecutionQueueItem task)
    { var current = await db.ExecutionQueueItems.SingleAsync(x => x.Id == task.Id); current.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync(); }
    private sealed record Seeded(SysUser Requester, SysUser Approver, CostCenter Type, Company Company, Person Person);
    private sealed class Actor(SysUser user) : ICurrentSysUserService
    {
        public long? SysUserId => user.Id; public Guid? SysUserPublicId => user.PublicId; public string Username => user.Username;
        public IReadOnlyList<string> Roles => [SysRoleCodes.IamAdministrator]; public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba SQL de Centros de Costo"; public string CorrelationId => "centros-costo";
        public string RequestPath => "/api/costcenters"; public string HttpMethod => "PUT";
    }
    private sealed class Runtime : IExecutionQueueJobRuntime
    {
        public CancellationToken Token => CancellationToken.None;
        public Task EnsureCanContinueAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task UpdateProgressAsync(int? percent, long? current, long? total, string message, CancellationToken cancellationToken, string? checkpointToken = null) => Task.CompletedTask;
    }
    private sealed class FailingAudit : IAuditWriter
    {
        public Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId, object? oldValues = null, object? newValues = null,
            string result = "Success", string justification = "", CancellationToken cancellationToken = default, string? module = null, string? category = null,
            string? severity = null, string? eventType = null, string? message = null, string? errorCode = null, string? source = null,
            Guid? sysUserPublicIdOverride = null, string? usernameOverride = null) => throw new InvalidOperationException("Fallo de auditoría de prueba.");
    }
}
