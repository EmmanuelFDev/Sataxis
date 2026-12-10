using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class RemainingCatalogGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task DirectModelChangeGroupTemplateAndRulePreserveApprovalsAndChildren()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver, first, second) = await SeedAsync(db);
        var group = await Groups(db, requester).SaveLocalDefinitionAsync(null,
            new() { Name = "Grupo reservado", Description = "Detalle", OperationReason = "Alta de grupo" }, Guid.NewGuid(), default);
        Assert.True(group.Status == OperationStatus.Success, group.Error);
        var template = await Templates(db, requester).SaveLocalDefinitionAsync(null,
            new("PLANTILLA", "Plantilla", "Detalle", "ByUser", null, null)
            { Fields = [new("cuenta", "Cuenta", "Text", true, 1, "")], OperationReason = "Alta de plantilla" },
            null, Guid.NewGuid(), default);
        Assert.True(template.Status == OperationStatus.Success, template.Error);
        var rule = await Rules(db, requester).SaveLocalDefinitionAsync(null, RuleRequest(first, second), null, Guid.NewGuid(), default);
        Assert.True(rule.Status == OperationStatus.Success, rule.Error);
        Assert.Empty(await db.MatrixTemplateFields.ToListAsync());
        Assert.True(group.Value!.CreationPending);
        Assert.True(template.Value!.CreationPending);
        Assert.True(rule.Value!.CreationPending);
        var decisions = new AccessChangeTaskApplicationService(db, new Actor(approver), audit: PartialUpdateSqlFixture.Audit(db));
        foreach (var proposal in new[] { group.Value.GovernedTask!, template.Value.GovernedTask!, rule.Value.GovernedTask! })
        {
            Assert.Equal("PendingApproval", proposal.ApplicationStatus);
            var flow = await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == proposal.Id);
            var response = await decisions.ApproveAsync(proposal.Id, new("Revisado", flow.PublicId));
            Assert.Equal("Applied", Assert.IsType<AccessChangeTaskDto>(response.Value).ApplicationStatus);
        }
        await using var check = fixture.CreateContext();
        Assert.True(await check.MatrixGroups.AnyAsync(x => x.PublicId == group.Value.Id && !x.CreationPending));
        Assert.True(await check.MatrixTemplates.AnyAsync(x => x.PublicId == template.Value.Id && !x.CreationPending));
        Assert.Single(await check.MatrixTemplateFields.Where(x => x.InternalName == "cuenta").ToListAsync());
        Assert.True(await check.SoDRules.AnyAsync(x => x.PublicId == rule.Value.Id && x.Status == "Active" && !x.CreationPending));
        Assert.Equal(3, await check.ModelChangeAttempts.CountAsync(x => x.Result == "Applied"));

        var deletions = new[]
        {
            await Groups(db, requester).DeleteLocalMatrixGroupAsync(group.Value.Id, "Retiro de grupo", Guid.NewGuid(), default),
            await Templates(db, requester).DeleteLocalMatrixTemplateAsync(template.Value.Id, "Retiro de plantilla", Guid.NewGuid(), default),
            await Rules(db, requester).DeleteLocalSoDRuleAsync(rule.Value.Id, "Retiro de regla", Guid.NewGuid(), default)
        };
        Assert.Single(await check.MatrixTemplateFields.AsNoTracking().Where(x => !x.IsDeleted).ToListAsync());
        foreach (var deletion in deletions)
        {
            var task = Assert.IsType<AccessChangeTaskDto>(deletion.Value);
            Assert.Equal("PendingApproval", task.ApplicationStatus);
            var flow = await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == task.Id);
            var approved = await decisions.ApproveAsync(task.Id, new("Retiro aprobado", flow.PublicId));
            Assert.Equal("Applied", Assert.IsType<AccessChangeTaskDto>(approved.Value).ApplicationStatus);
        }
        Assert.True(await check.MatrixGroups.IgnoreQueryFilters().AnyAsync(x => x.PublicId == group.Value.Id && x.IsDeleted));
        Assert.True(await check.MatrixTemplates.IgnoreQueryFilters().AnyAsync(x => x.PublicId == template.Value.Id && x.IsDeleted));
        Assert.True(await check.MatrixTemplateFields.IgnoreQueryFilters().AnyAsync(x => x.InternalName == "cuenta" && x.IsDeleted));
        Assert.True(await check.SoDRules.IgnoreQueryFilters().AnyAsync(x => x.PublicId == rule.Value.Id && x.IsDeleted));
        Assert.Equal(6, await check.ModelChangeAttempts.CountAsync(x => x.Result == "Applied"));
        Assert.False(await check.ExecutionQueueItems.AnyAsync(x => x.JobType != ExecutionQueueTypes.Notification));
    }
}
