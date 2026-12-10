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

public sealed partial class OrganizationUnitTypeGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task TypeCodeRequiresApproval() => VerifyAttributeAsync("code");
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task TypeNameRequiresApproval() => VerifyAttributeAsync("name");
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task TypeDescriptionRequiresApproval() => VerifyAttributeAsync("description");
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task TypeCompanyRequiresApproval() => VerifyAttributeAsync("companyId");
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task TypeActivationRequiresApproval() => VerifyAttributeAsync("activate");

    private static async Task VerifyAttributeAsync(string field)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db);
        if (field == "activate") { data.Type.Status = "Inactive"; await db.SaveChangesAsync(); }
        var original = data.Type.RowVersion.ToArray();
        var request = Request(data, field);
        var model = Service(db, data);
        var response = Assert.IsType<OrganizationUnitTypeResponse>((await model.SaveAsync(data.Type.PublicId, request)).Value);
        Assert.NotNull(response.GovernedTask);
        Assert.Equal(original, (await db.OrganizationUnitTypes.AsNoTracking().SingleAsync()).RowVersion);
        var task = await db.ExecutionQueueItems.SingleAsync();
        Assert.Equal(field == "activate" ? ExecutionOperationTypes.Activate : ExecutionOperationTypes.UpdateAttributes, task.OperationType);
        await RunningAsync(db, task);
        await Assert.ThrowsAsync<InvalidOperationException>(() => model.ApplyByInternalTaskIdAsync(task.Id));
        await ApproveAllAsync(db, data, task);
        await RunningAsync(db, task);
        var queued = (await new ExecutionQueueService(db).GetByInternalIdAsync(task.Id))!;
        var handler = new AccessImpactQueueJobHandler(null!, null!, null!, null!, null!, null!, null!, organizationUnitTypes: model);
        await handler.HandleAsync(new(queued, QueuePayload.Parse(queued.PayloadJson), new Runtime()), CancellationToken.None);
        await using var verify = fixture.CreateContext(); var saved = await verify.OrganizationUnitTypes.SingleAsync();
        Assert.Equal(request.Code, saved.Code); Assert.Equal(request.Name, saved.Name); Assert.Equal(request.Description, saved.Description);
        Assert.Equal(request.Status, saved.Status); Assert.Equal(field == "companyId" ? data.Company.Id : null, saved.CompanyId);
        var version = saved.RowVersion.ToArray(); await model.ApplyByInternalTaskIdAsync(task.Id);
        Assert.Equal(version, (await verify.OrganizationUnitTypes.AsNoTracking().SingleAsync()).RowVersion);
        Assert.Single(await verify.ExecutionQueueItems.ToArrayAsync());
        Assert.NotNull((await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        var appliedAudit = await verify.AuditLogs.SingleAsync(x => x.Action == "Update" && x.TargetEntityType == nameof(OrganizationUnitType));
        Assert.Equal(request.OperationReason, appliedAudit.Justification);
        using var reasonContext = JsonDocument.Parse(appliedAudit.OperationReasonContextJson);
        Assert.Equal("HumanReused", reasonContext.RootElement.GetProperty("origin").GetString());
        Assert.Equal(task.PublicId.ToString(), reasonContext.RootElement.GetProperty("originTaskId").GetString());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task TypeAttributesAndDeactivationHaveIndependentVotesAndOneAtomicApplication()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db);
        var model = Service(db, data);
        await model.SaveAsync(data.Type.PublicId, Request(data, "mixed"));
        var task = await db.ExecutionQueueItems.SingleAsync(); var flows = await db.ApprovalWorkflows.OrderBy(x => x.Id).ToArrayAsync();
        Assert.Equal(2, flows.Length);
        var approvals = new AccessChangeTaskApplicationService(db, new Actor(data.Approver));
        Assert.Equal(UseCaseHttpStatus.Ok, (await approvals.ApproveAsync(task.PublicId, new("Primera revisión", flows[0].PublicId))).Status);
        await RunningAsync(db, task);
        await Assert.ThrowsAsync<InvalidOperationException>(() => model.ApplyByInternalTaskIdAsync(task.Id));
        await using (var verify = fixture.CreateContext())
        {
            var unchanged = await verify.OrganizationUnitTypes.SingleAsync(); Assert.Equal("Original", unchanged.Name); Assert.Equal("Active", unchanged.Status);
        }
        var paused = await db.ExecutionQueueItems.SingleAsync(x => x.Id == task.Id); paused.Status = ExecutionQueueStatuses.Paused; await db.SaveChangesAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await approvals.ApproveAsync(task.PublicId, new("Segunda revisión", flows[1].PublicId))).Status);
        await RunningAsync(db, task); await model.ApplyByInternalTaskIdAsync(task.Id);
        await using var final = fixture.CreateContext(); var saved = await final.OrganizationUnitTypes.SingleAsync();
        Assert.Equal("Nuevo", saved.Name); Assert.Equal("Inactive", saved.Status); Assert.Equal(2, await final.ApprovalWorkflowDecisions.CountAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task TypeCreationIsInertAndARejectedDraftCannotUseActivationToBypassCreation()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db);
        var model = Service(db, data);
        var created = Assert.IsType<OrganizationUnitTypeResponse>((await model.CreateAsync(new(null, "ALTA", "Alta", "", "Active", "Alta solicitada"))).Value);
        var draft = await db.OrganizationUnitTypes.SingleAsync(x => x.PublicId == created.Id);
        Assert.Equal("Inactive", draft.Status); Assert.True(draft.CreationPending);
        Assert.Equal(UseCaseHttpStatus.BadRequest, (await new OrganizationTreeAdministrationService(db, null!, null!)
            .CreateAsync(new("UNI", "Unidad", "", "Active", draft.PublicId, null, null, null))).Status);
        Assert.Empty(await db.OrganizationUnits.ToArrayAsync());
        var first = await db.ExecutionQueueItems.SingleAsync(); var flow = await db.ApprovalWorkflows.SingleAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await new AccessChangeTaskApplicationService(db, new Actor(data.Approver))
            .RejectAsync(first.PublicId, new("Alta rechazada", flow.PublicId))).Status);
        // Aunque Activate sea Immediate, el borrador todavía exige Create.
        var activation = await db.ActionGovernancePolicies.SingleAsync(x => x.OperationType == ExecutionOperationTypes.Activate);
        activation.ExecutionMode = ActionExecutionModes.Immediate; activation.RequiredApprovalCount = 0; activation.ApprovalLevels = [];
        await db.SaveChangesAsync();
        await model.SaveAsync(draft.PublicId, new PutOrganizationUnitTypeRequest
        {
            RowVersion = created.RowVersion, CompanyId = created.CompanyId, Code = created.Code,
            Name = created.Name, Description = created.Description, Status = "Active", OperationReason = "Revisión del alta"
        });
        var second = await db.ExecutionQueueItems.OrderByDescending(x => x.Id).FirstAsync();
        Assert.Equal(ExecutionOperationTypes.Create, second.OperationType); Assert.NotEqual(first.Id, second.Id);
        Assert.Equal("Inactive", (await db.OrganizationUnitTypes.AsNoTracking().SingleAsync(x => x.Id == draft.Id)).Status);
        await ApproveAllAsync(db, data, second); await RunningAsync(db, second); await model.ApplyByInternalTaskIdAsync(second.Id);
        await using var verify = fixture.CreateContext(); var saved = await verify.OrganizationUnitTypes.SingleAsync(x => x.Id == draft.Id);
        Assert.False(saved.CreationPending); Assert.Equal("Active", saved.Status);
        Assert.Null((await verify.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == first.Id)).AppliedAt);
        Assert.NotNull((await verify.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == second.Id)).AppliedAt);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task DirectModelChangeResubmissionFinishesTheHistoricalTypeDraft()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db);
        var model = Service(db, data);
        var pending = Assert.IsType<OrganizationUnitTypeResponse>((await model.CreateAsync(new(null, "BORRADOR", "Borrador", "", "Inactive", "Alta solicitada"))).Value);
        var task = await db.ExecutionQueueItems.SingleAsync(); var flow = await db.ApprovalWorkflows.SingleAsync();
        await new AccessChangeTaskApplicationService(db, new Actor(data.Approver)).RejectAsync(task.PublicId, new("Revisar", flow.PublicId));
        var policy = await db.ActionGovernancePolicies.SingleAsync(x => x.OperationType == ExecutionOperationTypes.Create);
        policy.ExecutionMode = ActionExecutionModes.Immediate; policy.RequiredApprovalCount = 0; policy.ApprovalLevels = []; await db.SaveChangesAsync();
        var saved = Assert.IsType<OrganizationUnitTypeResponse>((await model.SaveLocalAsync(pending.Id, PutOrganizationUnitTypeRequest.From(pending), Guid.NewGuid(), default)).Value);
        Assert.Equal("Applied", saved.GovernedTask!.ApplicationStatus); Assert.False((await db.OrganizationUnitTypes.AsNoTracking().SingleAsync(x => x.PublicId == pending.Id)).CreationPending);
        var created = Assert.IsType<OrganizationUnitTypeResponse>((await model.CreateLocalAsync(new(null, "DIRECTA", "Directa", "", "Active"), Guid.NewGuid(), default)).Value);
        Assert.Equal("Active", created.Status); Assert.Equal("Applied", created.GovernedTask!.ApplicationStatus); Assert.Single(await db.ExecutionQueueItems.ToArrayAsync());
    }

    private static OrganizationUnitTypeModelService Service(SataxisDbContext db, Seeded data, IAuditWriter? audit = null)
        => new(db, new CrudService<OrganizationUnitType>(db, audit ?? PartialUpdateSqlFixture.Audit(db)), new RelationshipPublicBoundaryService(db),
            new AccessChangeTaskApplicationService(db, new Actor(data.Requester)), audit ?? PartialUpdateSqlFixture.Audit(db));

    private static PutOrganizationUnitTypeRequest Request(Seeded data, string field) => new()
    {
        RowVersion = data.Type.RowVersion.ToArray(), CompanyId = field == "companyId" ? data.Company.PublicId : null,
        Code = field == "code" ? "NUEVO" : data.Type.Code, Name = field is "name" or "mixed" ? "Nuevo" : data.Type.Name,
        Description = field == "description" ? "Nueva descripción" : data.Type.Description,
        Status = field == "mixed" ? "Inactive" : field == "activate" ? "Active" : data.Type.Status,
        OperationReason = "Cambio solicitado"
    };

    private static async Task<Seeded> SeedAsync(SataxisDbContext db, bool approvals = true)
    {
        var requester = new SysUser { Username = "solicitante", DisplayName = "Solicitante", Email = "solicitante@example.invalid", IsActive = true };
        var approver = new SysUser { Username = "aprobador", DisplayName = "Aprobador", Email = "aprobador@example.invalid", IsActive = true };
        var role = new SysRole { Code = SysRoleCodes.IamAdministrator, Name = "Administrador IAM", IsActive = true };
        var type = new OrganizationUnitType { Code = "TIPO", Name = "Original", Description = "Conservar", Status = "Active" };
        var company = new Company { Code = "EMP", Name = "Empresa", LegalName = "Empresa" };
        db.AddRange(requester, approver, role, type, company, new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" }); await db.SaveChangesAsync();
        db.AddRange(new SysUserRole { SysUserId = requester.Id, SysRoleId = role.Id }, new SysUserRole { SysUserId = approver.Id, SysRoleId = role.Id });
        foreach (var operation in new[] { ExecutionOperationTypes.Create, ExecutionOperationTypes.UpdateAttributes, ExecutionOperationTypes.Activate, ExecutionOperationTypes.Deactivate, ExecutionOperationTypes.Delete })
            db.Add(new ActionGovernancePolicy { Code = "TIPO_" + operation, Name = "Tipo " + operation, EntityType = nameof(OrganizationUnitType), OperationType = operation,
                ExecutionMode = ActionExecutionModes.Governed, Status = GovernancePolicyStatuses.Active, RequiredApprovalCount = approvals ? 1 : 0,
                ApprovalLevels = approvals ? [new() { UserId = approver.PublicId }] : [] });
        await db.SaveChangesAsync(); return new(requester, approver, type, company);
    }

    private static async Task ApproveAllAsync(SataxisDbContext db, Seeded data, ExecutionQueueItem task)
    {
        var pending = await db.ExecutionQueueItems.SingleAsync(x => x.Id == task.Id); pending.Status = ExecutionQueueStatuses.Paused; await db.SaveChangesAsync();
        foreach (var flow in await db.ApprovalWorkflows.Where(x => x.SourceId == task.PublicId && x.IsCurrent).ToArrayAsync())
            Assert.Equal(UseCaseHttpStatus.Ok, (await new AccessChangeTaskApplicationService(db, new Actor(data.Approver))
                .ApproveAsync(task.PublicId, new("Revisado", flow.PublicId))).Status);
    }

    private static async Task RunningAsync(SataxisDbContext db, ExecutionQueueItem task)
    {
        var current = await db.ExecutionQueueItems.SingleAsync(x => x.Id == task.Id); current.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
    }

    private sealed record Seeded(SysUser Requester, SysUser Approver, OrganizationUnitType Type, Company Company);
    private sealed class Actor(SysUser user) : ICurrentSysUserService
    {
        public long? SysUserId => user.Id; public Guid? SysUserPublicId => user.PublicId; public string Username => user.Username;
        public IReadOnlyList<string> Roles => [SysRoleCodes.IamAdministrator]; public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba SQL de Tipos de Unidad"; public string CorrelationId => "tipos-unidad";
        public string RequestPath => "/api/organizationunittypes"; public string HttpMethod => "PUT";
    }
    private sealed class Runtime : IExecutionQueueJobRuntime
    {
        public CancellationToken Token => CancellationToken.None;
        public Task EnsureCanContinueAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task UpdateProgressAsync(int? percent, long? current, long? total, string message, CancellationToken cancellationToken, string? checkpointToken = null) => Task.CompletedTask;
    }
}
