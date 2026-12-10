using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Api.Controllers;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

public sealed partial class CompanyModelGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CompanyCreationRemainsUnavailableOverHttpAndDoesNotReserveAnything()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, _, _) = await SeedAsync(db);
        var count = await db.Companies.CountAsync();
        await fixture.StartAsync(provider =>
        {
            var context = provider.GetRequiredService<SataxisDbContext>();
            return new CompaniesController(new CrudService<Company>(context, PartialUpdateSqlFixture.Audit(context)),
                null!, Service(context, requester));
        });
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        using var response = await fixture.Client.PostAsJsonAsync("/api/companies", CreationRequest());
        Assert.Equal(HttpStatusCode.NotImplemented, response.StatusCode);
        Assert.Contains("COMPANY_CREATION_NOT_IMPLEMENTED", await response.Content.ReadAsStringAsync());
        Assert.Equal(count, await db.Companies.IgnoreQueryFilters().CountAsync());
        Assert.Empty(await db.ExecutionQueueItems.ToListAsync());
        Assert.Empty(await db.AccessChangeEntitySnapshots.ToListAsync());
        Assert.Empty(await db.NotificationOccurrences.ToArrayAsync());
        Assert.Empty(await db.UserNotifications.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CompanyCreationStaysUnusableUntilItsApprovalAndRealWorkerApplication()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver, _) = await SeedAsync(db);
        await CreationPolicyAsync(db, approver);
        var model = Service(db, requester);
        var result = Assert.IsType<CompanyModelSaveResponse>((await model.CreateAsync(CreationRequest())).Value);
        Assert.True(result.CreationPending);
        Assert.NotNull(result.GovernedTask);
        Assert.False(await db.Companies.AnyAsync(x => x.PublicId == result.Id));
        Assert.True((await model.GetForManagementAsync(result.Id))!.CreationPending);
        Assert.Empty((await new EnterpriseLookupService(db).SearchByPublicIdsAsync("companies", "NUEVA", 1, 20)).Items);
        var boundary = new RelationshipPublicBoundaryService(db);
        var reference = await boundary.ResolveAsync(new SaveOrganizationUnitTypeRequest(result.Id, "TIPO", "Tipo", "", "Active"));
        Assert.NotEqual(OperationStatus.Success, reference.Status);
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == result.GovernedTask!.Id);
        Assert.Equal(ExecutionQueueStatuses.Paused, task.Status);
        Assert.Single(await db.UserNotifications.Where(x => x.RecipientSysUserId == approver.Id
            && x.Occurrence.SourceId == task.PublicId && x.Occurrence.Kind == "ApprovalPending").ToArrayAsync());
        await using (var fresh = fixture.CreateContext())
        {
            var workflow = await fresh.ApprovalWorkflows.SingleAsync(x => x.SourceId == task.PublicId && x.IsCurrent);
            Assert.True(await new ApprovalWorkflowService(fresh).IsEligibleAsync(workflow, approver.Id, default));
            Assert.False(await fresh.Companies.AnyAsync(x => x.PublicId == result.Id));
        }
        Assert.Equal(UseCaseHttpStatus.Forbidden, (await new AccessChangeTaskApplicationService(db, new Actor(requester))
            .ApproveAsync(task.PublicId, new("Intento del solicitante"))).Status);
        await ApproveAndApplyCreationAsync(db, model, task, approver);
        await using var verify = fixture.CreateContext();
        var company = await verify.Companies.SingleAsync(x => x.PublicId == result.Id);
        var definition = CreationRequest();
        Assert.False(company.CreationPending);
        Assert.Equal(definition.Code, company.Code);
        Assert.Equal(definition.Name, company.Name);
        Assert.Equal(definition.LegalName, company.LegalName);
        Assert.Equal(definition.TaxId, company.TaxId);
        Assert.Equal(definition.Description, company.Description);
        var version = company.RowVersion.ToArray();
        Assert.NotNull((await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        await model.ApplyByInternalTaskIdAsync(task.Id);
        Assert.Equal(version, (await verify.Companies.AsNoTracking().SingleAsync(x => x.PublicId == result.Id)).RowVersion);
        var appliedAudit = await verify.AuditLogs.SingleAsync(x => x.Action == "ApplyCompanyCreation");
        Assert.Equal(definition.OperationReason, appliedAudit.Justification);
        using (var context = JsonDocument.Parse(appliedAudit.OperationReasonContextJson))
            Assert.Equal(task.PublicId, context.RootElement.GetProperty("originTaskId").GetGuid());
        Assert.Empty(await verify.ExecutionQueueItems.Where(x => x.ParentExecutionQueueItemId == task.Id).ToListAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task RejectedCompanyDraftRequiresCreateAgainEvenWhenAttributeUpdatesAreImmediate()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver, _) = await SeedAsync(db);
        await CreationPolicyAsync(db, approver);
        var attributePolicy = await db.ActionGovernancePolicies.SingleAsync(x => x.OperationType == ExecutionOperationTypes.UpdateAttributes);
        attributePolicy.ExecutionMode = ActionExecutionModes.Immediate;
        attributePolicy.RequiredApprovalCount = 0;
        attributePolicy.ApprovalLevels = [];
        await db.SaveChangesAsync();
        var model = Service(db, requester);
        var created = Assert.IsType<CompanyModelSaveResponse>((await model.CreateAsync(CreationRequest())).Value);
        var decisions = new AccessChangeTaskApplicationService(db, new Actor(approver));
        Assert.Equal(UseCaseHttpStatus.Ok, (await decisions.RejectAsync(created.GovernedTask!.Id, new("Alta rechazada"))).Status);
        var draft = (await model.GetForManagementAsync(created.Id))!;
        var request = Request(draft, 1);
        var reissued = Assert.IsType<CompanyModelSaveResponse>((await model.SaveAsync(draft.PublicId, request)).Value);
        Assert.True(reissued.CreationPending);
        Assert.Equal(ExecutionOperationTypes.Create, reissued.GovernedTask!.OperationType);
        Assert.Equal(ExecutionQueueStatuses.Paused, reissued.GovernedTask.Status);
        Assert.Equal(1, reissued.GovernedTask.WorkerDispatch!.RequiredApprovalCount);
        Assert.False(await db.Companies.AnyAsync(x => x.PublicId == draft.PublicId));
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == reissued.GovernedTask.Id);
        await ApproveAndApplyCreationAsync(db, model, task, approver);
        Assert.Equal(request.Name, (await db.Companies.AsNoTracking().SingleAsync(x => x.PublicId == draft.PublicId)).Name);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CompanyCreationRequiresReasonReservesCodesAndRollsBackRegistrationFailure()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver, _) = await SeedAsync(db);
        await CreationPolicyAsync(db, approver);
        var model = Service(db, requester);
        Assert.Equal(UseCaseHttpStatus.BadRequest, (await model.CreateAsync(CreationRequest(reason: ""))).Status);
        Assert.Empty(await db.ExecutionQueueItems.ToListAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(() => Service(db, requester,
            new FailingAfterAudit(PartialUpdateSqlFixture.Audit(db))).CreateAsync(CreationRequest()));
        await using (var verify = fixture.CreateContext())
        {
            Assert.False(await verify.Companies.IgnoreQueryFilters().AnyAsync(x => x.Code == "NUEVA"));
            Assert.Empty(await verify.ExecutionQueueItems.ToListAsync());
        }
        db.ChangeTracker.Clear();
        var created = Assert.IsType<CompanyModelSaveResponse>((await model.CreateAsync(CreationRequest())).Value);
        await Assert.ThrowsAsync<InvalidOperationException>(() => model.CreateAsync(CreationRequest()));
        var draft = (await model.GetForManagementAsync(created.Id))!;
        await Assert.ThrowsAsync<InvalidOperationException>(() => model.SaveAsync(draft.PublicId, Request(draft, 1)));
        Assert.Single(await db.ExecutionQueueItems.ToListAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CompanyCreationApplicationRollsBackAuditFailureAndRejectsConcurrentDraftChanges()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver, _) = await SeedAsync(db);
        await CreationPolicyAsync(db, approver);
        var model = Service(db, requester);
        var created = Assert.IsType<CompanyModelSaveResponse>((await model.CreateAsync(CreationRequest())).Value);
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == created.GovernedTask!.Id);
        await new AccessChangeTaskApplicationService(db, new Actor(approver)).ApproveAsync(task.PublicId, new("Revisado"));
        task.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => Service(db, requester,
            new FailingAfterAudit(PartialUpdateSqlFixture.Audit(db))).ApplyByInternalTaskIdAsync(task.Id));
        await using (var verify = fixture.CreateContext())
        {
            Assert.False(await verify.Companies.AnyAsync(x => x.PublicId == created.Id));
            Assert.True((await verify.Companies.IgnoreQueryFilters().SingleAsync(x => x.PublicId == created.Id)).CreationPending);
            Assert.Null((await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
            var draft = await verify.Companies.IgnoreQueryFilters().SingleAsync(x => x.PublicId == created.Id);
            draft.Name = "Cambio concurrente";
            await verify.SaveChangesAsync();
        }
        await Assert.ThrowsAsync<ResourceVersionConflictException>(() => model.ApplyByInternalTaskIdAsync(task.Id));
        await using var final = fixture.CreateContext();
        Assert.False(await final.Companies.AnyAsync(x => x.PublicId == created.Id));
        Assert.Null((await final.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CompanyCreationAndReissueWithoutVotesUseTheWorkerAndOnlyTheCreatePolicy()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver, _) = await SeedAsync(db);
        var initialCompanyCount = await db.Companies.CountAsync();
        var policy = await CreationPolicyAsync(db, approver);
        var model = Service(db, requester, new AuditWriter(db, new Actor(requester), NullLogger<AuditWriter>.Instance));
        var created = Assert.IsType<CompanyModelSaveResponse>((await model.CreateAsync(CreationRequest())).Value);
        await new AccessChangeTaskApplicationService(db, new Actor(approver)).RejectAsync(created.GovernedTask!.Id, new("Revisar alta"));
        policy.ExecutionMode = ActionExecutionModes.Immediate; policy.RequiredApprovalCount = 0; policy.ApprovalLevels = [];
        await db.SaveChangesAsync();
        var draft = (await model.GetForManagementAsync(created.Id))!;
        var reissued = Assert.IsType<CompanyModelSaveResponse>((await model.SaveAsync(created.Id, Request(draft, 1))).Value);
        var another = Assert.IsType<CompanyModelSaveResponse>((await model.CreateAsync(CreationRequest("OTRA"))).Value);
        foreach (var reservation in new[] { reissued, another })
        {
            Assert.True(reservation.CreationPending);
            var task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == reservation.GovernedTask!.Id);
            Assert.Equal(ExecutionOperationTypes.Create, task.OperationType);
            Assert.False(await db.ApprovalWorkflows.AnyAsync(x => x.SourceId == task.PublicId));
            task.Status = ExecutionQueueStatuses.Running;
            await db.SaveChangesAsync();
            await model.ApplyByInternalTaskIdAsync(task.Id);
            Assert.False((await model.GetForManagementAsync(reservation.Id))!.CreationPending);
        }
        Assert.Equal(initialCompanyCount + 2, await db.Companies.CountAsync());
        Assert.Equal(3, await db.ExecutionQueueItems.CountAsync());
        var directAudit = await db.AuditLogs.SingleAsync(x => x.Action == "ApplyCompanyCreation" && x.TargetEntityPublicId == another.Id);
        Assert.Equal("Alta institucional de prueba", directAudit.Justification);
        using var directContext = JsonDocument.Parse(directAudit.OperationReasonContextJson);
        Assert.Equal("HumanReused", directContext.RootElement.GetProperty("origin").GetString());
        Assert.Equal(requester.PublicId, directContext.RootElement.GetProperty("authorUserId").GetGuid());
        var draftAudit = await db.AuditLogs.SingleAsync(x => x.Action == "ApplyCompanyCreation" && x.TargetEntityPublicId == reissued.Id);
        Assert.Equal("Cambio institucional de prueba", draftAudit.Justification);
    }

    private static CreateCompanyRequest CreationRequest(string code = "NUEVA", string reason = "Alta institucional de prueba") => new()
    { Code = code, Name = "Empresa nueva", LegalName = "Razón social nueva", TaxId = "CUIT-PRUEBA", Description = "Definición completa", OperationReason = reason };

    private static async Task<ActionGovernancePolicy> CreationPolicyAsync(SataxisDbContext db, SysUser approver)
    {
        var policy = new ActionGovernancePolicy { Code = "ALTA_EMPRESA", Name = "Alta de Empresa", EntityType = nameof(Company),
            OperationType = ExecutionOperationTypes.Create, ExecutionMode = ActionExecutionModes.Governed, RequiredApprovalCount = 1,
            Status = GovernancePolicyStatuses.Active, ApprovalLevels = [new() { UserId = approver.PublicId }] };
        db.ActionGovernancePolicies.Add(policy); await db.SaveChangesAsync(); return policy;
    }

    private static async Task ApproveAndApplyCreationAsync(SataxisDbContext db, CompanyModelService model, ExecutionQueueItem task, SysUser approver)
    {
        Assert.Equal(UseCaseHttpStatus.Ok, (await new AccessChangeTaskApplicationService(db, new Actor(approver))
            .ApproveAsync(task.PublicId, new("Alta revisada"))).Status);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        var item = (await new ExecutionQueueService(db).GetByInternalIdAsync(task.Id))!;
        var handler = new AccessImpactQueueJobHandler(null!, null!, null!, null!, null!, null!, null!, companies: model);
        await handler.HandleAsync(new ExecutionQueueJobContext(item, QueuePayload.Parse(item.PayloadJson), new Runtime()), CancellationToken.None);
    }
}
