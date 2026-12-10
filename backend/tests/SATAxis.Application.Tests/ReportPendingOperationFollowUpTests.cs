using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class ReportPendingOperationFollowUpTests
{
    [Theory]
    [InlineData(nameof(AgileTribe))]
    [InlineData(nameof(AgileRole))]
    [InlineData(nameof(TechnicalRole))]
    [InlineData(nameof(TechnicalPermission))]
    [InlineData(nameof(PersonOrganizationalAssignment))]
    public void PendingReportColumnsKeepExplicitEmptyScopesAndExcludeClosedHistory(string entityType)
    {
        var row = new ExecutionQueueItem { EntityType = entityType, OperationType = ExecutionOperationTypes.UpdateAttributes,
            JobType = ExecutionQueueTypes.AccessModelReconciliation, Status = ExecutionQueueStatuses.Failed };
        var pending = GovernedOperationSummaryFactory.Create(row, Guid.NewGuid(), null, null, new(0, 0, 0, 0, 0));
        var closed = pending with { AdministrativeClosure = new(1, row.PublicId, Guid.NewGuid(), DateTimeOffset.UtcNow,
            "Seguimiento revisado", "alcance", 1) };
        Assert.Empty(ReportService.FormatAgilePendingOperations([], [pending]));
        Assert.Empty(ReportService.FormatAgilePendingOperations(null, [closed]));
        Assert.NotEmpty(ReportService.FormatAgilePendingOperations([pending], [closed]));
        Assert.NotEmpty(ReportService.FormatAgilePendingOperations(null, [pending]));
    }
}
