using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class SysSecurityModelGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task DirectModelChangeFailureWithoutVotesRequiresAllThreePermissionsAndAppliesOnce()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver, _, first, _) = await SeedAsync(db);
        await AssignmentPoliciesAsync(db, approver, immediate: true);
        var service = Service(db, requester);
        var saved = await service.SaveGroupModelAsync(null,
            new("VENTAS", "Ventas Norte", "", SysGroupSources.Internal, "", true)
            { SysUserIds = [requester.PublicId], SysRoleIds = [first.PublicId], OperationReason = TestOperationReason },
            null, default, localSubmissionKey: Guid.NewGuid());
        Assert.True(saved.Status == OperationStatus.Success, saved.Error);
        var request = await db.ModelChangeRequests.AsNoTracking().SingleAsync();
        Assert.Equal(ModelChangeRequestStatuses.Accepted, request.Status);
        var tasks = new AccessChangeTaskApplicationService(db, new Actor(requester), audit: PartialUpdateSqlFixture.Audit(db));
        var failed = await tasks.ApplyAtSaveAsync(request, (_, _) => throw new InvalidOperationException("Fallo de prueba"), default);
        Assert.Equal(ModelChangeRequestStatuses.Failed, failed.Status);
        Assert.Equal(ModelChangeApprovalStatuses.NotRequired, failed.ApprovalStatus);
        Assert.Empty(await db.ApprovalWorkflows.ToListAsync());
        Assert.False(await db.SysGroups.AnyAsync(x => x.Id == request.EntityId));
        Assert.False(await db.NotificationOccurrences.AnyAsync(x => x.EventKey == CatalogModelNotice.Key(request.PublicId)));
        var failureId = await db.UserNotifications.Where(x => x.RecipientSysUserId == requester.Id
            && x.Occurrence.SourceId == request.PublicId && x.Occurrence.Kind == "ProcessResult").Select(x => x.PublicId).SingleAsync();
        var center = new UserNotificationCenterService(db, new Actor(requester), PartialUpdateSqlFixture.Audit(db));
        var failure = await center.DetailAsync(failureId, default);
        Assert.NotNull(failure);
        Assert.Equal(request.PublicId, failure.Notification.SourceId);
        Assert.DoesNotContain("Fallo de prueba", failure.Notification.Summary);
        var observedFailure = Assert.Single(await center.OperationResultsAsync(new() { TaskIds = [request.PublicId] }, default));
        Assert.Equal("Failed", observedFailure.Outcome);
        Assert.False(observedFailure.ModelApplied);
        Assert.Equal(failureId, observedFailure.Notification.Id);
        Assert.Empty(await new UserNotificationCenterService(db, new Actor(approver))
            .OperationResultsAsync(new() { TaskIds = [request.PublicId] }, default));
        var retry = new RetryModelApplicationRequest(Convert.ToBase64String(failed.RowVersion), TestOperationReason);
        var item = new RetryApplicationItem(request.PublicId, retry.RowVersion);
        var batch = new ValidateRetryApplicationsRequest([item], TestOperationReason);
        var actor = await ChangeTaskTestActor.CreateAsync(db);
        var role = await db.SysRoles.SingleAsync(x => x.Code == "CHANGE_TASK_DISPATCH_TEST");
        foreach (var (view, dispatch, retryDispatch) in new[] { (true, false, true), (true, true, false), (false, true, true) })
        {
            await ChangeTaskTestActor.SetPermissionsAsync(db, role.Id, view, dispatch, retryDispatch);
            var denied = new AccessChangeTaskApplicationService(db, actor, audit: PartialUpdateSqlFixture.Audit(db));
            Assert.Equal(UseCaseHttpStatus.Forbidden, (await denied.RetryApplicationAsync(request.PublicId, retry, default)).Status);
            Assert.Equal(UseCaseHttpStatus.Forbidden, (await denied.ValidateRetryApplicationsAsync(batch, default)).Status);
        }
        Assert.Single(await db.ModelChangeAttempts.ToListAsync());
        await ChangeTaskTestActor.SetPermissionsAsync(db, role.Id, view: true, dispatch: true, retryDispatch: true);

        var validator = new AccessChangeTaskApplicationService(db, actor, audit: PartialUpdateSqlFixture.Audit(db));
        Assert.Equal(UseCaseHttpStatus.Ok, (await validator.ValidateRetryApplicationsAsync(batch, default)).Status);
        foreach (var invalid in new RetryApplicationItem[][] { [], [item, item], Enumerable.Range(0, 201).Select(_ => item with { Id = Guid.NewGuid() }).ToArray() })
            Assert.Equal(UseCaseHttpStatus.BadRequest, (await validator.ValidateRetryApplicationsAsync(batch with { Items = invalid }, default)).Status);
        foreach (var invalid in new RetryApplicationItem[][] { [item with { RowVersion = "otra" }], [item, item with { Id = Guid.NewGuid() }] })
            Assert.Equal(UseCaseHttpStatus.Conflict, (await validator.ValidateRetryApplicationsAsync(batch with { Items = invalid }, default)).Status);
        Assert.Single(await db.ModelChangeAttempts.ToListAsync());
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var ready = 0;
        async Task<UseCaseResponse> RetryAsync()
        {
            await using var connection = fixture.CreateContext();
            await connection.Database.OpenConnectionAsync(timeout.Token);
            var operation = new AccessChangeTaskApplicationService(connection, actor, audit: PartialUpdateSqlFixture.Audit(connection));
            if (Interlocked.Increment(ref ready) == 2) started.TrySetResult();
            await release.Task.WaitAsync(timeout.Token);
            return await operation.RetryApplicationAsync(request.PublicId, retry, timeout.Token);
        }

        var attempts = new[] { RetryAsync(), RetryAsync() };
        await started.Task.WaitAsync(timeout.Token);
        release.SetResult();
        var responses = await Task.WhenAll(attempts);
        Assert.Contains(responses, x => x.Status == UseCaseHttpStatus.Ok);
        Assert.Equal(UseCaseHttpStatus.Conflict, (await validator.ValidateRetryApplicationsAsync(batch, default)).Status);
        Assert.All(responses, x => Assert.True(x.Status is UseCaseHttpStatus.Ok or UseCaseHttpStatus.Conflict));
        await using var verify = fixture.CreateContext();
        Assert.Equal("Ventas Norte", (await verify.SysGroups.SingleAsync(x => x.Id == request.EntityId)).Name);
        Assert.Single(await verify.ModelChangeAttempts.Where(x => x.Result == "Applied").ToArrayAsync());
        Assert.Equal(2, await verify.ModelChangeAttempts.CountAsync());
        Assert.Single(await verify.NotificationOccurrences.Where(x => x.EventKey == CatalogModelNotice.Key(request.PublicId)).ToArrayAsync());
        var observedSuccess = Assert.Single(await new UserNotificationCenterService(verify, new Actor(requester))
            .OperationResultsAsync(new() { TaskIds = [request.PublicId] }, default));
        Assert.Equal("Completed", observedSuccess.Outcome);
        Assert.True(observedSuccess.ModelApplied);
        Assert.NotEqual(failureId, observedSuccess.Notification.Id);
        Assert.Single(await verify.AuditLogs.Where(x => x.TargetEntityPublicId == request.PublicId && x.Action == "RetryApplication").ToArrayAsync());
        Assert.False(await verify.ExecutionQueueItems.AnyAsync(x => x.JobType != ExecutionQueueTypes.Notification));
    }
}
