using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class TemporalClockCancellationEvents194SqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("AgileActivation", "SATAxis.AgileValidity")]
    [InlineData("AgileExpiration", "SATAxis.AgileExpiration")]
    [InlineData("AgileValidityExtension", "SATAxis.AgileExpiration")]
    [InlineData("AccessPolicyExceptionExpiration", "SATAxis.AccessPolicyException")]
    public async Task CancelledUnstartedClockEvent194KeepsItsQueueEvidenceWithoutInventingAProcessResult(string prefix, string source)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var requester = new SysUser { Username = "calendario194", Email = "calendario194@example.invalid", IsActive = true };
        db.Add(requester);
        await db.SaveChangesAsync();
        var end = DateTimeOffset.UtcNow.AddDays(10);
        var exception = prefix == "AccessPolicyExceptionExpiration";
        var clock = new ExecutionQueueItem
        {
            JobType = ExecutionQueueTypes.AccessModelReconciliation,
            EntityType = exception ? prefix + ":" + (end.UtcTicks - 1) : prefix + ":" + nameof(AgileRole) + ":" + end.UtcTicks,
            EntityId = 1,
            OperationType = prefix == "AgileActivation" ? ExecutionOperationTypes.Activate : ExecutionOperationTypes.Expire,
            RequestSource = source,
            RequestedBySysUserId = requester.Id,
            Status = ExecutionQueueStatuses.Scheduled,
            AvailableAt = end,
            PayloadJson = JsonSerializer.Serialize(new { sourceType = exception ? nameof(AccessPolicyException) : nameof(AgileRole), sourceId = 1, activationAt = end, expirationAt = end })
        };
        db.Add(clock);
        await db.SaveChangesAsync();
        Assert.Empty(await db.NotificationOccurrences.ToArrayAsync());
        var queue = new ExecutionQueueService(db);
        var result = await queue.CancelAsync(clock.PublicId, "Se sustituyó el calendario antes de comenzar.");
        Assert.NotNull(result);
        Assert.Equal(ExecutionQueueStatuses.Cancelled, result.Status);
        await using var verify = fixture.CreateContext();
        var stored = await verify.ExecutionQueueItems.SingleAsync(x => x.Id == clock.Id);
        Assert.Equal(ExecutionQueueStatuses.Cancelled, stored.Status);
        Assert.Equal(0, stored.Attempts);
        Assert.Null(stored.StartedAt);
        Assert.NotNull(stored.FinishedAt);
        Assert.Equal(source, stored.RequestSource);
        Assert.Equal(clock.PayloadJson, stored.PayloadJson);
        Assert.Empty(await verify.NotificationOccurrences.ToArrayAsync());
        Assert.Empty(await verify.UserNotifications.ToArrayAsync());
        Assert.Empty(await verify.AccessRemediationTasks.ToArrayAsync());
    }
}
