using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class CatalogDeletionDisplayQuerySqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task DisplayDeletionQueryKeepsUnresolvedFailuresAndExcludesRecoveredOrTerminalCommands()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        foreach (var entityType in new[] { nameof(ScheduledJob), nameof(BusinessApplication), nameof(SoDRule),
                     nameof(CostCenter), nameof(BusinessProcess), nameof(OrganizationUnitType) })
        {
            var statuses = new[] { "Paused", "Scheduled", "Queued", "Retry", "Running", "Failed",
                "Completed", "Cancelled", "Rejected", "Failed", "Failed", "Failed", "Failed", "Running" };
            var rows = statuses.Select((status, index) => new ExecutionQueueItem
            {
                EntityType = entityType, EntityId = index + 1,
                JobType = index is 10 or 11 ? "Trabajo ajeno al gobierno" : ExecutionQueueTypes.OperationalCatalogLifecycle,
                OperationType = index == 13 ? ExecutionOperationTypes.Create : ExecutionOperationTypes.Delete,
                Status = status, EntitySequence = index is 9 or 11 ? 1 : null, IsDeleted = index == 12
            }).ToArray();
            rows[9].WaitingReasonCode = OperationalRecoveryMetadata.WaitingReasonCode;
            rows[9].ResultJson = OperationalRecoveryMetadata.Record("{}", new(1, rows[9].PublicId,
                Guid.NewGuid(), DateTimeOffset.UtcNow, "Recuperar operabilidad para comprobar el orden.", "Failed", true));
            db.ExecutionQueueItems.AddRange(rows);
            await db.SaveChangesAsync();

            var expected = new[] { 0, 1, 2, 3, 4, 5, 11 }.Select(index => rows[index].PublicId).Order().ToArray();
            var actual = await CatalogDeletionDisplayQuery.Pending(db, entityType).Select(item => item.PublicId).ToArrayAsync();
            Assert.Equal(expected, actual.Order());
            // El predicado SQL y la metadata visible deben tomar la misma decisión.
            var visible = rows.Where(item => !item.IsDeleted && item.OperationType == ExecutionOperationTypes.Delete)
                .Where(item => GovernedOperationSummaryFactory.Create(item, null, null, null, new(0, 0, 0, 0, 0)).BlocksEntityOperations)
                .Select(item => item.PublicId).Order();
            Assert.Equal(expected, visible);
        }
    }
}
