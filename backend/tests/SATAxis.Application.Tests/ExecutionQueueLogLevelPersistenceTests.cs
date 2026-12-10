using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class ExecutionQueueLogLevelPersistenceTests
{
    [Theory]
    [InlineData("Information")]
    [InlineData("Debug")]
    [InlineData("Warning")]
    [InlineData("Error")]
    [InlineData("Critical")]
    [InlineData("None")]
    public async Task ProgressNotificationIgnoresDiagnosticThresholdWithoutEnteringFunctionalFeed(string configuredLevel)
    {
        // Contrato de proyección y canal; la atomicidad SQL se prueba por separado.
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase("queue-log-level-" + Guid.NewGuid().ToString("N"))
            .Options;
        long itemId;
        try
        {
            await using (var db = new SataxisDbContext(options))
            {
                await db.Database.EnsureCreatedAsync();
                db.SystemParameters.Add(new SystemParameter
                {
                    Key = "ExecutionQueueItemLogLevel",
                    Value = configuredLevel
                });
                var item = new ExecutionQueueItem { JobType = "Prueba", Status = ExecutionQueueStatuses.Running };
                db.ExecutionQueueItems.Add(item);
                await db.SaveChangesAsync();
                itemId = item.Id;

                var service = new ExecutionQueueService(db);
                var cursor = await service.RealtimeChangesAsync(null);
                await service.UpdateProgressByInternalIdAsync(itemId,
                    new UpdateExecutionQueueProgressRequest(ProgressPercent: 25, ProgressMessage: "En curso"));
                var changes = await service.RealtimeChangesAsync(cursor.Cursor);
                Assert.Equal(25, Assert.Single(changes.ProgressUpdates).ProgressPercent);
                Assert.Empty(changes.Logs);
                Assert.Empty((await service.LogsByInternalIdAsync(new PagedRequest())).Items);
            }

            await using (var verification = new SataxisDbContext(options))
            {
                Assert.Equal(25, (await verification.ExecutionQueueItems.SingleAsync(x => x.Id == itemId)).ProgressPercent);
                Assert.Equal(1, await verification.ExecutionQueueItemLogs.CountAsync(x => x.ExecutionQueueItemId == itemId));
            }
        }
        finally
        {
            await using var cleanup = new SataxisDbContext(options);
            await cleanup.Database.EnsureDeletedAsync();
        }
    }
}
