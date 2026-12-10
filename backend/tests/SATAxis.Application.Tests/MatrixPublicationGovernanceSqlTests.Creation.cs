using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class MatrixPublicationGovernanceSqlTests
{
    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task FirstPublicationOfExistingDraftRequiresOnlyPublishDecision(bool rejectPublication)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedPublishedAsync(db);
        seed.Matrix.PublishedVersionId = null; seed.Matrix.IsBaseline = false; seed.Matrix.Status = SecurityMatrixStatuses.Loaded;
        seed.Version.Status = SecurityMatrixVersionStatuses.Loaded;
        db.Add(new ActionGovernancePolicy { Code = "CREAR", Name = "Crear Matriz", EntityType = nameof(SecurityMatrix),
            OperationType = ExecutionOperationTypes.Create, Status = GovernancePolicyStatuses.Active,
            RequiredApprovalCount = 1, ApprovalLevels = [new() { UserId = seed.Approver.PublicId }] });
        await db.SaveChangesAsync(); Assert.Empty(await db.ApprovalWorkflows.ToArrayAsync());
        var service = Service(db, seed.Requester);
        Assert.Equal(UseCaseHttpStatus.Created, (await service.SubmitForApprovalAsync(seed.Matrix.PublicId, operationReason: "Publicar matriz")).Status);
        var task = await db.ExecutionQueueItems.SingleAsync();
        var publish = await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == task.PublicId);
        Assert.EndsWith(ExecutionOperationTypes.PublishVersion, publish.OperationType, StringComparison.Ordinal);
        var approvals = new AccessChangeTaskApplicationService(db, new Actor(seed.Approver));
        Assert.Equal(SecurityMatrixVersionStatuses.PendingApproval, seed.Version.Status);
        Assert.False(seed.Matrix.IsBaseline); Assert.Null(seed.Matrix.PublishedVersionId);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        Assert.Equal(UseCaseHttpStatus.Conflict, (await service.ApplyPublishVersionByInternalIdAsync(seed.Matrix.Id, task.Id)).Status);
        task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Paused; await db.SaveChangesAsync();
        if (rejectPublication)
        {
            Assert.Equal(UseCaseHttpStatus.Ok, (await approvals.RejectAsync(task.PublicId, new("No publicar", publish.PublicId))).Status);
            Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
            Assert.Null((await db.SecurityMatrices.SingleAsync()).PublishedVersionId);
            return;
        }
        Assert.Equal(UseCaseHttpStatus.Ok, (await approvals.ApproveAsync(task.PublicId, new("Publicar revisado", publish.PublicId))).Status);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await service.ApplyPublishVersionByInternalIdAsync(seed.Matrix.Id, task.Id)).Status);
        Assert.True(seed.Matrix.IsBaseline); Assert.Equal(seed.Version.Id, seed.Matrix.PublishedVersionId);
        Assert.Equal(1, await db.ApprovalWorkflowDecisions.CountAsync());
    }
}
