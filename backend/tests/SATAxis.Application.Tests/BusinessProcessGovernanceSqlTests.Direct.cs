using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class BusinessProcessGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task DirectModelChangeBusinessProcessCreationAndUpdate()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var data = await SeedAsync(db, approvals: false);
        var model = Service(db, data);
        var result = await model.CreateLocalAsync(new(data.Company.PublicId, "ALTA", "Alta local", "", "Active")
            { OperationReason = "Alta de catálogo" }, Guid.NewGuid(), default);
        var created = Assert.IsType<BusinessProcessResponse>(result.Value);
        Assert.Equal("Applied", created.GovernedTask!.ApplicationStatus);
        var receipt = await db.AuditLogs.SingleAsync(x => x.TargetEntityPublicId == created.GovernedTask.Id && x.Action == "ApplyModelChange");
        Assert.Equal("Success", receipt.Result);
        Assert.Equal("Alta de catálogo", receipt.Justification);
        Assert.False((await db.BusinessProcesses.AsNoTracking().SingleAsync(x => x.Code == "ALTA")).CreationPending);
        var saved = await model.SaveLocalAsync(data.Type.PublicId, Request(data, "description"), Guid.NewGuid(), default);
        var updated = Assert.IsType<BusinessProcessResponse>(saved.Value);
        Assert.Equal("Applied", updated.GovernedTask!.ApplicationStatus);
        Assert.Contains("Nueva descripci", updated.GovernedTask.Snapshot!.EffectiveJson);
        Assert.Equal("Nueva descripción", updated.Description);
        Assert.Equal("Original", updated.Name);
        Assert.Equal(2, await db.ModelChangeAttempts.CountAsync(x => x.Result == "Applied"));
        Assert.Empty(await db.ExecutionQueueItems.Where(x => x.JobType != ExecutionQueueTypes.Notification).ToListAsync());
        Assert.Equal(2, await db.ModelChangeSnapshots.CountAsync(x => x.EffectiveJson != null));
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task DirectModelChangeBusinessProcessKeepsCompanyVersionUntilApproval()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var data = await SeedAsync(db);
        var result = await Service(db, data).SaveLocalAsync(data.Type.PublicId, Request(data, "companyId"), Guid.NewGuid(), default);
        var task = Assert.IsType<BusinessProcessResponse>(result.Value).GovernedTask!;
        Assert.Equal("PendingApproval", task.ApplicationStatus);
        var flow = await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == task.Id);
        await using (var other = fixture.CreateContext())
        {
            var company = await other.Companies.SingleAsync(x => x.Id == data.Company.Id);
            company.Name += " modificada";
            await other.SaveChangesAsync();
        }
        var actor = new AccessChangeTaskApplicationService(db, new Actor(data.Approver), audit: PartialUpdateSqlFixture.Audit(db));
        var detail = await actor.GetByIdAsync(task.Id);
        Assert.NotNull(detail);
        Assert.Equal("Cambio solicitado", detail.ChangeContext!.RequestReason);
        var approval = Assert.Single(detail.ApprovalRequirements);
        Assert.True(approval.CanApprove);
        Assert.Equal(1, approval.RequiredApprovalCount);
        Assert.Equal(0, approval.ApprovalCount);
        var response = await actor.ApproveAsync(task.Id, new("Revisado", flow.PublicId));
        var failed = Assert.IsType<AccessChangeTaskDto>(response.Value);
        Assert.Equal("Approved", failed.ApprovalStatus);
        Assert.Equal("Failed", failed.ApplicationStatus);
        Assert.Null(failed.Snapshot!.EffectiveJson);
        var receipt = await db.AuditLogs.SingleAsync(x => x.TargetEntityPublicId == task.Id && x.Action == "ApplyModelChange");
        Assert.Equal("Failed", receipt.Result);
        var context = OperationReasonContextStorage.Read(receipt.OperationReasonContextJson)!;
        Assert.Equal(task.Id, context.OriginTaskId);
        Assert.Equal("HumanReused", context.Origin);
        Assert.Null((await db.BusinessProcesses.AsNoTracking().SingleAsync(x => x.Id == data.Type.Id)).CompanyId);
        Assert.Single(await db.ApprovalWorkflowDecisions.ToListAsync());
        Assert.False(await db.NotificationOccurrences.AnyAsync(x => x.EventKey == CatalogModelNotice.Key(task.Id)));
    }
}
