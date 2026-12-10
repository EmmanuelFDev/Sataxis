using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class RemainingCatalogGovernanceSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveSqlServer")]
    [InlineData(nameof(ActionGovernancePolicy))]
    [InlineData(nameof(AccessGovernancePolicy))]
    public async Task DirectModelChangePolicyCreationStaysInactiveUntilApproval(string entityType)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver, role, _) = await SeedAsync(db);
        db.ActionGovernancePolicies.Add(new() { Code = "APROBAR-POLITICAS", Name = "Aprobar políticas",
            EntityType = entityType, OperationType = "Create", ExecutionMode = "Governed", Status = "Active",
            RequiredApprovalCount = 1, ApprovalLevels = [new() { UserId = approver.PublicId }] });
        await db.SaveChangesAsync();

        var model = PolicyModels(db, requester);
        var creation = entityType == nameof(ActionGovernancePolicy)
            ? await model.SaveLocalActionAsync(null, new("NUEVA-CM", "Alta de CM", nameof(Person), "Delete", null, 0, "Active")
                { OperationReason = "Alta de política" }, null, Guid.NewGuid(), default)
            : await model.SaveLocalAccessAsync(null, new("NUEVA-PA", "Alta de PA", 1, false, true, true, "", null, null, "", "", role.PublicId,
                null, "Inactive", ApprovalLevels: [new() { UserId = approver.PublicId }]) { OperationReason = "Alta de política" },
                null, Guid.NewGuid(), default);
        Assert.Equal(UseCaseHttpStatus.Ok, creation.Status);
        var receipt = creation.Value is ActionGovernancePolicyDto cm ? cm.GovernedTask
            : Assert.IsType<AccessGovernancePolicyResponse>(creation.Value).GovernedTask;
        Assert.Equal("PendingApproval", receipt!.ApplicationStatus);
        var request = await db.ModelChangeRequests.AsNoTracking().SingleAsync();
        Assert.True(await GovernancePolicyCreationState.IsPendingAsync(db, entityType, request.EntityId, default));
        if (creation.Value is ActionGovernancePolicyDto)
            Assert.Equal("Inactive", (await db.ActionGovernancePolicies.AsNoTracking().SingleAsync(x => x.Id == request.EntityId)).Status);
        var flow = await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == receipt.Id);
        var decisions = new AccessChangeTaskApplicationService(db, new Actor(approver), audit: PartialUpdateSqlFixture.Audit(db));
        var approved = await decisions.ApproveAsync(receipt.Id, new("Aprobar política", flow.PublicId));
        Assert.Equal("Applied", Assert.IsType<AccessChangeTaskDto>(approved.Value).ApplicationStatus);
        await using var verify = fixture.CreateContext();
        Assert.False(await GovernancePolicyCreationState.IsPendingAsync(verify, entityType, request.EntityId, default));
        if (creation.Value is ActionGovernancePolicyDto)
            Assert.Equal("Active", (await verify.ActionGovernancePolicies.SingleAsync(x => x.Id == request.EntityId)).Status);
        else
            Assert.Equal("Inactive", (await verify.AccessGovernancePolicies.SingleAsync(x => x.Id == request.EntityId)).Status);
        Assert.False(await verify.ExecutionQueueItems.AnyAsync(x => x.JobType != ExecutionQueueTypes.Notification));
    }
}
