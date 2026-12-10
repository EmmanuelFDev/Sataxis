using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed class OperationFinalNoticeTests
{
    [Theory]
    [InlineData("Catalog", "ProcessResult", "catalog:")]
    [InlineData("Execution", "ProcessResult", "independent-process:")]
    [InlineData("Model", "ProcessResult", "governedresult:")]
    [InlineData("Model", "ProcessResult", "queue:")]
    [InlineData("ConnectorProcess", "ConnectorFailure", "queue:")]
    [InlineData("Organizational", "OrganizationalEvent", "org:")]
    public async Task HistoricalFailureClosesTheOperationAcrossChangingKeysAndAllowsOnlyOneFullRecovery(string source, string kind, string prefix)
    {
        await using var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var operation = Guid.NewGuid();
        var original = new NotificationOccurrence { SourceId = operation, ExecutionId = operation, SourceType = source,
            Kind = kind, Severity = "Error", EventKey = prefix + operation + ":result:Failed:old-variable-hash", Title = "Fallo histórico" };
        db.Add(original); await db.SaveChangesAsync();
        Assert.False(await OperationFinalNotice.CanPublishAsync(db, operation, "Failed", false, default));
        Assert.False(await OperationFinalNotice.CanPublishAsync(db, operation, "Cancelled", false, default));
        Assert.False(await OperationFinalNotice.CanPublishAsync(db, operation, "Completed", true, default));
        Assert.True(await OperationFinalNotice.CanPublishAsync(db, operation, "Completed", false, default));
        Assert.True(await OperationFinalNotice.CanPublishAsync(db, Guid.NewGuid(), "Failed", false, default));
        db.Add(new NotificationOccurrence { SourceId = operation, ExecutionId = operation, SourceType = source,
            Kind = "ProcessResult", Severity = "Success", EventKey = prefix + operation + ":result:Completed:1" });
        await db.SaveChangesAsync();
        Assert.False(await OperationFinalNotice.CanPublishAsync(db, operation, "Completed", false, default));
        Assert.False(await OperationFinalNotice.CanPublishAsync(db, operation, "Failed", false, default));
        Assert.Equal("Fallo histórico", original.Title); Assert.Equal("Error", original.Severity);
    }
}
