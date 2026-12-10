using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class BusinessApplicationDefinitionSqlTests
{
    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task ExistingApplicationActivationWaitsForItsOwnApprovalAndKeepsItsDefinition(bool approve)
    {
        await using var fixture = Fixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver) = await ActorsAsync(db);
        var app = new BusinessApplication { Code = "ACTIVAR", Name = "Aplicación", Description = "Conservar", Status = "Inactive" };
        db.AddRange(app, ApplicationPolicy(nameof(BusinessApplication), ExecutionOperationTypes.Activate, approver)); await db.SaveChangesAsync();
        var model = Management(db, requester); var before = (await model.GetAsync(app.PublicId))!;
        var definition = JsonSerializer.SerializeToNode(PutBusinessApplicationRequest.From(before), Json)!.AsObject();
        definition["status"] = "Active";
        definition["operationReason"] = "Activar la Aplicación luego de revisar su definición.";
        var saved = (await model.UpdateAsync(app.PublicId, definition.Deserialize<PutBusinessApplicationRequest>(Json)!))!;
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == saved.ModelChangeTaskId);
        Assert.Equal(ExecutionOperationTypes.Activate, task.OperationType);
        var flow = await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == task.PublicId && x.IsCurrent);
        await CatalogCommandApprovalSqlAssertions.VerifyNoticeAsync(db, approver.Id, task.PublicId, flow.PublicId);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await model.PrepareModelPopulationAsync(task.Id);
        await Assert.ThrowsAsync<InvalidOperationException>(() => model.ApplyDefinitionModelAsync(task.Id));
        db.ChangeTracker.Clear(); task = await db.ExecutionQueueItems.SingleAsync();
        task.Status = ExecutionQueueStatuses.Paused; await db.SaveChangesAsync();
        var decisions = new AccessChangeTaskApplicationService(db, new ApplicationActor(approver));
        Assert.Equal(UseCaseHttpStatus.Ok, (approve ? await decisions.ApproveAsync(task.PublicId)
            : await decisions.RejectAsync(task.PublicId, new("No activar"))).Status);
        if (approve) await ApplyDefinitionAsync(db, requester, task);
        else
        {
            task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
            await Assert.ThrowsAsync<InvalidOperationException>(() => model.ApplyDefinitionModelAsync(task.Id));
        }
        await using var verify = fixture.CreateContext();
        var effective = await verify.BusinessApplications.SingleAsync();
        Assert.Equal(approve ? "Active" : "Inactive", effective.Status);
        Assert.Equal(before.Name, effective.Name); Assert.Equal(before.Description, effective.Description);
        Assert.Equal(approve, (await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt.HasValue);
    }
}
