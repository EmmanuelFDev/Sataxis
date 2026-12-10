using SATAxis.Application.Auth;
using SATAxis.Api.Security;
using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SATAxis.Api.Controllers;
using SATAxis.Application.Abstractions;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed partial class ExecutionQueueOperationalTests
{
    [Fact]
    public void WorkerBulkActionEndpointUsesOneApplyRouteAndOperationalPermissions()
    {
        var method = typeof(ExecutionQueueController).GetMethod(nameof(ExecutionQueueController.Apply));

        Assert.NotNull(method);
        Assert.Equal("apply", method!.GetCustomAttribute<HttpPostAttribute>()?.Template);
        var authorization = method.GetCustomAttribute<ResourcePermissionAttribute>()!;
        var requirement = Assert.IsType<ResourcePermissionRequirement>(Assert.Single(authorization.GetRequirements()));
        Assert.Equal([WorkerPermissions.Observe, WorkerPermissions.Retry, WorkerPermissions.Pause, WorkerPermissions.Resume, WorkerPermissions.Cancel], requirement.AnyOf);
    }

    [Fact]
    public async Task WorkerBulkPauseAppliesOneReasonToEverySelectedJob()
    {
        await using var db = CreateDatabase();
        var first = new ExecutionQueueItem { Status = ExecutionQueueStatuses.Queued, JobType = "Test.First" };
        var second = new ExecutionQueueItem { Status = ExecutionQueueStatuses.Running, JobType = "Test.Second" };
        db.ExecutionQueueItems.AddRange(first, second);
        await db.SaveChangesAsync();

        var result = await new ExecutionQueueService(db).ExecuteBulkActionAsync(
            new ExecutionQueueBulkActionRequest(
                new[] { first.PublicId, second.PublicId },
                "pause",
                "Mantenimiento coordinado"));

        Assert.Equal(2, result.AffectedCount);
        Assert.Equal(2, result.Items.Count);
        db.ChangeTracker.Clear();
        var persisted = await db.ExecutionQueueItems.OrderBy(item => item.Id).ToListAsync();
        Assert.Equal(ExecutionQueueStatuses.Paused, persisted[0].Status);
        Assert.Equal(ExecutionQueueStatuses.Running, persisted[1].Status);
        Assert.All(persisted, item =>
        {
            Assert.True(item.PauseRequested);
            Assert.Equal("Mantenimiento coordinado", item.PauseReason);
        });
    }

    [Fact]
    public async Task WorkerBulkActionRejectsTheWholeSelectionBeforeChangingAnyJob()
    {
        await using var db = CreateDatabase();
        var eligible = new ExecutionQueueItem { Status = ExecutionQueueStatuses.Queued, JobType = "Test.Eligible" };
        var invalid = new ExecutionQueueItem { Status = ExecutionQueueStatuses.Completed, JobType = "Test.Invalid" };
        db.ExecutionQueueItems.AddRange(eligible, invalid);
        await db.SaveChangesAsync();

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new ExecutionQueueService(db).ExecuteBulkActionAsync(
                new ExecutionQueueBulkActionRequest(
                    new[] { eligible.PublicId, invalid.PublicId },
                    "pause",
                    "Mantenimiento coordinado")));

        Assert.Contains(invalid.PublicId.ToString(), exception.Message, StringComparison.Ordinal);
        Assert.Contains("No se aplicó ninguna acción", exception.Message, StringComparison.Ordinal);
        db.ChangeTracker.Clear();
        Assert.Equal(ExecutionQueueStatuses.Queued,
            (await db.ExecutionQueueItems.SingleAsync(item => item.PublicId == eligible.PublicId)).Status);
        Assert.Empty(await db.ExecutionQueueItemLogs.ToListAsync());
    }
}
