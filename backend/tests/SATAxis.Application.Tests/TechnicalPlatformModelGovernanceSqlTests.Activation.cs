using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class TechnicalPlatformModelGovernanceSqlTests
{
    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task ExistingPlatformActivationUsesItsOwnApprovalAndPreservesTheDefinition(bool approve)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver, platform, _) = await SeedAsync(db);
        platform.Status = "Inactive"; db.Add(Policy(ExecutionOperationTypes.Activate, approver)); await db.SaveChangesAsync();
        var model = Service(db, requester);
        var before = await ReadAsync(db, platform.PublicId);
        var definition = JsonSerializer.SerializeToNode(PutTechnicalPlatformRequest.From(before), Json)!.AsObject();
        definition["status"] = "Active";
        definition["operationReason"] = "Habilitar el uso de la Plataforma";
        var saved = Assert.IsType<TechnicalPlatformResponse>((await model.SaveAsync(before.Id,
            definition.Deserialize<PutTechnicalPlatformRequest>(Json)!)).Value);
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == saved.GovernedTask!.Id);
        Assert.Equal(ExecutionOperationTypes.Activate, task.OperationType);
        var flow = await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == task.PublicId && x.IsCurrent);
        await CatalogCommandApprovalSqlAssertions.VerifyNoticeAsync(db, approver.Id, task.PublicId, flow.PublicId);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => model.ApplyByInternalTaskIdAsync(task.Id));
        db.ChangeTracker.Clear(); task = await db.ExecutionQueueItems.SingleAsync();
        task.Status = ExecutionQueueStatuses.Paused; await db.SaveChangesAsync();
        var decisions = new AccessChangeTaskApplicationService(db, new Actor(approver));
        Assert.Equal(UseCaseHttpStatus.Ok, (approve ? await decisions.ApproveAsync(task.PublicId)
            : await decisions.RejectAsync(task.PublicId, new("No activar"))).Status);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        if (approve) await model.ApplyByInternalTaskIdAsync(task.Id);
        else await Assert.ThrowsAsync<InvalidOperationException>(() => model.ApplyByInternalTaskIdAsync(task.Id));
        await using var verify = fixture.CreateContext();
        var effective = await ReadAsync(verify, before.Id);
        Assert.Equal(approve ? "Active" : "Inactive", effective.Status);
        Assert.Equal(before.Name, effective.Name); Assert.Equal(before.Description, effective.Description);
        Assert.Equal(approve, (await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt.HasValue);
        if (approve)
        {
            await model.ApplyByInternalTaskIdAsync(task.Id);
            Assert.Equal(effective.RowVersion, (await ReadAsync(verify, before.Id)).RowVersion);
        }
    }
}
