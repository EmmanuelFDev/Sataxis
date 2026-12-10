using System.Net;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

internal static class CatalogCommandApprovalSqlAssertions
{
    public static async Task VerifyNoticeAsync(SataxisDbContext db, long approverId, Guid taskId, Guid flowId)
    {
        var notice = await db.UserNotifications.AsNoTracking().Include(x => x.Occurrence)
            .SingleAsync(x => x.RecipientSysUserId == approverId && x.Occurrence.SourceId == taskId
                && x.Occurrence.Kind == "ApprovalPending");
        Assert.Equal(flowId, notice.Occurrence.ApprovalWorkflowId);
    }

    public static async Task VerifyRejectedRetryAsync(
        PartialUpdateSqlFixture fixture,
        Func<Task<HttpResponseMessage>> submit,
        Func<SataxisDbContext, Task<string>> readName,
        Func<SataxisDbContext, long, Task> apply,
        ICurrentSysUserService approver,
        long approverId,
        string expectedName)
    {
        await using var db = fixture.CreateContext();
        var originalName = await readName(db);
        using (var response = await submit()) Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var rejectedTask = await db.ExecutionQueueItems.AsNoTracking().SingleAsync();
        Assert.Equal(ExecutionQueueStatuses.Paused, rejectedTask.Status);
        var rejectedFlow = await db.ApprovalWorkflows.AsNoTracking().SingleAsync();
        var firstNotice = await db.UserNotifications.AsNoTracking().Include(x => x.Occurrence)
            .SingleAsync(x => x.RecipientSysUserId == approverId && x.Occurrence.Kind == "ApprovalPending");
        Assert.Equal(rejectedTask.PublicId, firstNotice.Occurrence.SourceId);
        Assert.Equal(rejectedFlow.PublicId, firstNotice.Occurrence.ApprovalWorkflowId);
        Assert.Equal(originalName, await readName(db));

        var decisions = new AccessChangeTaskApplicationService(db, approver);
        Assert.Equal(UseCaseHttpStatus.Ok, (await decisions.RejectAsync(rejectedTask.PublicId,
            new("Rechazo de prueba antes de aplicar el cambio", rejectedFlow.PublicId))).Status);
        Assert.Equal(originalName, await readName(db));
        Assert.Null((await db.AccessChangeEntitySnapshots.AsNoTracking()
            .SingleAsync(x => x.ExecutionQueueItemId == rejectedTask.Id)).AppliedAt);

        using (var response = await submit()) Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        db.ChangeTracker.Clear();
        var approvedTask = await db.ExecutionQueueItems.SingleAsync(x => x.Id != rejectedTask.Id);
        var approvedFlow = await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == approvedTask.PublicId);
        Assert.NotEqual(rejectedFlow.PublicId, approvedFlow.PublicId);
        var notices = await db.UserNotifications.AsNoTracking().Include(x => x.Occurrence)
            .Where(x => x.RecipientSysUserId == approverId && x.Occurrence.Kind == "ApprovalPending").ToArrayAsync();
        Assert.Equal(2, notices.Length);
        Assert.Contains(notices, x => x.Occurrence.SourceId == approvedTask.PublicId
            && x.Occurrence.ApprovalWorkflowId == approvedFlow.PublicId);
        Assert.Equal(originalName, await readName(db));
        Assert.Equal(UseCaseHttpStatus.Ok, (await decisions.ApproveAsync(approvedTask.PublicId,
            new("Nueva solicitud revisada y aprobada", approvedFlow.PublicId))).Status);
        approvedTask.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        await apply(db, approvedTask.Id);

        await using var verify = fixture.CreateContext();
        Assert.Equal(expectedName, await readName(verify));
        Assert.Equal("Rejected",
            (await verify.ApprovalWorkflows.SingleAsync(x => x.PublicId == rejectedFlow.PublicId)).Status);
        Assert.Equal("Approved",
            (await verify.ApprovalWorkflows.SingleAsync(x => x.PublicId == approvedFlow.PublicId)).Status);
        Assert.Null((await verify.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == rejectedTask.Id)).AppliedAt);
        Assert.NotNull((await verify.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == approvedTask.Id)).AppliedAt);
        Assert.Equal(2, await verify.UserNotifications.CountAsync(x => x.RecipientSysUserId == approverId
            && x.Occurrence.Kind == "ApprovalPending"));
    }
}
