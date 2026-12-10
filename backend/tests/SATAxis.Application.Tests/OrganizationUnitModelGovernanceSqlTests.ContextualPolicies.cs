using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class OrganizationUnitModelGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task RemovingTheWholePairUsesOnlyItsPrincipalDeletePolicy()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db);
        db.Add(new ActionGovernancePolicy { Code = "VINCULO", Name = "Eliminar Rol contextual",
            EntityType = nameof(OrganizationUnitPositionLaborRole), OperationType = ExecutionOperationTypes.Delete,
            Status = GovernancePolicyStatuses.Active, RequiredApprovalCount = 1,
            ApprovalLevels = [new() { UserId = data.Approver.PublicId }] });
        await db.SaveChangesAsync();
        var service = Service(db, data);
        await service.UpdateAsync("unit", data.Unit.PublicId, Request(data, "name") with
        { Name = data.Unit.Name, Positions = [], PositionVersions = [new(data.Pair.PublicId, data.Pair.RowVersion)] });
        var task = await db.ExecutionQueueItems.SingleAsync();
        var workflow = Assert.Single(await db.ApprovalWorkflows.ToArrayAsync());
        Assert.Equal(nameof(OrganizationUnit) + "/RemovePosition", workflow.OperationType);
        await ApproveAllAsync(db, data, task); await RunningAsync(db, task);
        await service.ApplyModelByInternalTaskIdAsync(task.Id);
        await using var final = fixture.CreateContext();
        Assert.Empty(await final.OrganizationUnitPositions.ToArrayAsync());
        Assert.Empty(await final.OrganizationUnitPositionLaborRoles.ToArrayAsync());
        Assert.Single(await final.ApprovalWorkflowDecisions.ToArrayAsync());
    }

    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task ContextualReplacementUsesItsOwnCreateAndDeletePoliciesInBothEditors(bool completeUnit)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db);
        foreach (var operation in new[] { ExecutionOperationTypes.Create, ExecutionOperationTypes.Delete })
            db.Add(new ActionGovernancePolicy { Code = "CONTEXTUAL" + operation, Name = "Contextual " + operation,
                EntityType = nameof(OrganizationUnitPositionLaborRole), OperationType = operation,
                Status = GovernancePolicyStatuses.Active, RequiredApprovalCount = 1,
                ApprovalLevels = [new() { UserId = data.Approver.PublicId }] });
        await db.SaveChangesAsync();
        var model = Service(db, data);
        var contextual = new OrganizationUnitPositionLifecycleService(db, PartialUpdateSqlFixture.Audit(db), Tasks(db, data), null!);
        if (completeUnit)
            await model.UpdateAsync("unit", data.Unit.PublicId, Request(data, "name") with
            { Positions = [new(data.Position.PublicId, [data.OtherRole.PublicId])], PositionVersions = [new(data.Pair.PublicId, data.Pair.RowVersion)] });
        else
        {
            await Assert.ThrowsAsync<System.ComponentModel.DataAnnotations.ValidationException>(() =>
                contextual.SyncLaborRolesAsync(data.Pair.PublicId, new([data.OtherRole.PublicId]) { RowVersion = data.Pair.RowVersion }));
            Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
            await contextual.SyncLaborRolesAsync(data.Pair.PublicId, new([data.OtherRole.PublicId])
            { RowVersion = data.Pair.RowVersion, OperationReason = "Cambió la función de la unidad" });
        }
        var task = await db.ExecutionQueueItems.SingleAsync();
        var flows = await db.ApprovalWorkflows.Where(x => x.SourceId == task.PublicId).OrderBy(x => x.Id).ToArrayAsync();
        Assert.Equal(completeUnit ? 3 : 2, flows.Length);
        Assert.Contains(flows, x => x.OperationType == nameof(OrganizationUnit) + "/AddContextualLaborRole");
        Assert.Contains(flows, x => x.OperationType == nameof(OrganizationUnit) + "/RemoveContextualLaborRole");
        var approvals = new AccessChangeTaskApplicationService(db, new Actor(data.Approver));
        foreach (var flow in flows.SkipLast(1))
            Assert.Equal(UseCaseHttpStatus.Ok, (await approvals.ApproveAsync(task.PublicId, new("Revisado", flow.PublicId))).Status);
        await using (var unchanged = fixture.CreateContext())
        {
            Assert.Equal(data.Role.Id, (await unchanged.OrganizationUnitPositionLaborRoles.SingleAsync()).LaborRoleId);
            Assert.Null((await unchanged.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        }
        Assert.Equal(UseCaseHttpStatus.Ok, (await approvals.ApproveAsync(task.PublicId, new("Última política", flows[^1].PublicId))).Status);
        await RunningAsync(db, task);
        if (completeUnit) await model.ApplyModelByInternalTaskIdAsync(task.Id);
        else
        {
            var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync();
            Assert.Equal(UseCaseHttpStatus.Ok, (await contextual.ApplyLaborRoleChangeByInternalIdAsync(data.Pair.Id, snapshot.AfterJson, task.Id)).Status);
        }
        await using var final = fixture.CreateContext();
        Assert.Equal(data.OtherRole.Id, (await final.OrganizationUnitPositionLaborRoles.SingleAsync()).LaborRoleId);
        Assert.Equal(flows.Length, await final.ApprovalWorkflowDecisions.CountAsync());
    }
}
