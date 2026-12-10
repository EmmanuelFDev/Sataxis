using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed class TemporalCatalogNoticeEvents194Tests
{
    [Theory]
    [InlineData("Person", "Completed")]
    [InlineData("Account", "Running")]
    [InlineData("Account", "Failed")]
    [InlineData("Account", "Cancelled")]
    public void TechnicalExpirationRejectsAnUnrelatedOrUnfinishedContext(string sourceType, string status)
    {
        var task = new ExecutionQueueItem
        {
            EntityType = TechnicalAccessExpirationRegistration.Entity,
            EntityId = 7,
            RequestSource = TechnicalAccessExpirationRegistration.Source,
            JobType = ExecutionQueueTypes.AccessModelReconciliation,
            OperationType = ExecutionOperationTypes.Expire,
            Status = status,
            PayloadJson = "{}"
        };

        Assert.True(TemporalCatalogNotice.IsTask(task));
        Assert.False(TemporalCatalogNotice.Matches(task, sourceType, 7));
    }
}
