using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class AccessDeviationRecipientProposalStateTests
{
    [Fact]
    public async Task RecipientProposalKeepsTheOpenDeviationUnavailableUntilTheAccountChangeIsApplied()
    {
        await using var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase($"recipient-proposal-{Guid.NewGuid():N}").Options);
        var account = new Account { Username = "cuenta.receptora" };
        var deviation = new AccessDeviation
        {
            DeviationNumber = "CTA-REC-1",
            DeviationType = AccessDeviationTypes.MissingRecipientAccount,
            Status = AccessDeviationStatuses.Open
        };
        db.AddRange(account, deviation);
        await db.SaveChangesAsync();

        var task = new ExecutionQueueItem
        {
            EntityType = nameof(Account),
            EntityId = account.Id,
            JobType = ExecutionQueueTypes.AccessModelReconciliation,
            OperationType = ExecutionOperationTypes.UpdateConnectors,
            Status = ExecutionQueueStatuses.Paused
        };
        db.Add(task);
        await db.SaveChangesAsync();
        var before = JsonSerializer.Serialize(new
        {
            Incident = new { deviation.Id, deviation.PublicId, Status = AccessDeviationStatuses.Open }
        });
        db.Add(new AccessChangeEntitySnapshot
        {
            ExecutionQueueItemId = task.Id,
            EntityType = nameof(Account),
            EntityId = account.Id,
            BeforeJson = before,
            AfterJson = JsonSerializer.Serialize(new
            {
                Incident = new { deviation.Id, deviation.PublicId, Status = AccessDeviationStatuses.Closed }
            })
        });
        await db.SaveChangesAsync();

        var service = new AccessRemediationTaskService(db, null!, null!, null!);
        var pending = (await service.GetDeviationContextAsync(deviation.PublicId))!;
        Assert.False(pending.CanStartNewDecision);
        Assert.Contains(pending.GovernedOperations!, operation => operation.TaskId == task.PublicId);
        var state = Assert.Single(await GovernedOperationSummaryQuery.CurrentStatesByEntityAsync<AccessDeviation>(db,
            nameof(AccessDeviation), [deviation.PublicId]));
        Assert.Contains(state.PendingOperations, operation => operation.TaskId == task.PublicId);

        task.Status = ExecutionQueueStatuses.Completed;
        (await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();

        var applied = (await service.GetDeviationContextAsync(deviation.PublicId))!;
        Assert.True(applied.CanStartNewDecision);
        Assert.DoesNotContain(applied.GovernedOperations!, operation => operation.TaskId == task.PublicId);
    }
}
