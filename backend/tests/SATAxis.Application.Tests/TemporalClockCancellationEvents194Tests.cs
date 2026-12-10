using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed class TemporalClockCancellationEvents194Tests
{
    [Theory]
    [InlineData("AgileExpiration:AgileRole:123", "SATAxis.AgileExpiration", "Cancelled", 1, false)]
    [InlineData("AgileExpiration:AgileRole:123", "SATAxis.AgileExpiration", "Cancelled", 0, true)]
    [InlineData("AgileExpiration:AgileRole:123", "SATAxis.AgileExpiration", "Failed", 0, false)]
    [InlineData("AgileExpiration:AgileRole:123", "SATAxis.AgileExpiration", "Completed", 0, false)]
    [InlineData("AgileExpiration:AgileRole:123", "SATAxis.AgileExpiration", "Queued", 0, false)]
    [InlineData("AgileExpiration:AgileRole:123", "Otro origen", "Cancelled", 0, false)]
    [InlineData("ReportDefinition", "SATAxis.ReportExport", "Cancelled", 0, false)]
    [InlineData("TechnicalAccessExpiration", "SATAxis.TechnicalAccessExpiration", "Cancelled", 0, false)]
    [InlineData("PersonAgileRoleAssignment", "SATAxis.AccessChange", "Cancelled", 0, false)]
    [InlineData("AgileExpiration:Person:123", "SATAxis.AgileExpiration", "Cancelled", 0, false)]
    public void ClockSilenceEvent194KeepsBegunFailuresAndExplicitBusinessCancellations(string entityType, string source, string status, int attempts, bool started)
    {
        var task = new ExecutionQueueItem
        {
            JobType = ExecutionQueueTypes.AccessModelReconciliation,
            EntityType = entityType, EntityId = 1, RequestSource = source,
            OperationType = ExecutionOperationTypes.Expire, Status = status,
            Attempts = attempts, StartedAt = started ? DateTimeOffset.UtcNow.AddMinutes(-1) : null
        };
        Assert.False(TemporalCatalogNotice.IsUnstartedCancelledClock(task));
    }
}
