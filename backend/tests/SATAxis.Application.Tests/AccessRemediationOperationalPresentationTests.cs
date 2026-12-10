using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class AccessRemediationOperationalPresentationTests
{
    [Theory]
    [InlineData("Grant", "Otorgar acceso")]
    [InlineData("Revoke", "Revocar acceso")]
    public async Task ExplicitAccessOperationsKeepTheirTitleAndOriginalFailure(string type, string label)
    {
        await using var db = CreateDatabase();
        var task = new AccessRemediationTask
        {
            TaskNumber = "ETIQUETA", RemediationType = type, Status = "Failed",
            RecommendedAction = "La recomendación no es el título.",
            ResultSummary = "Resultado original.", ErrorMessage = "Fallo técnico original."
        };
        db.AccessRemediationTasks.Add(task);
        await db.SaveChangesAsync();

        var service = new AccessRemediationTaskService(db, null!, null!, null!);
        var row = (await service.GetOperationalAsync(task.PublicId))!;
        Assert.Equal(label, row.OperationLabel);
        Assert.Equal("Failed", row.Status);
        Assert.Equal(task.ResultSummary, row.ResultSummary);
        Assert.Equal(task.ErrorMessage, row.ErrorMessage);
        var json = System.Text.Json.JsonSerializer.SerializeToElement(row,
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        Assert.Equal(label, json.GetProperty("operationLabel").GetString());
        Assert.False(db.ChangeTracker.HasChanges());
    }

    [Fact]
    public async Task PublicIdentifierSearchFindsOnlyItsTask()
    {
        await using var db = CreateDatabase();
        var wanted = new AccessRemediationTask { TaskNumber = "BUSQUEDA-1" };
        db.AddRange(wanted, new AccessRemediationTask { TaskNumber = "BUSQUEDA-2" });
        await db.SaveChangesAsync();
        var service = new AccessRemediationTaskService(db, null!, null!, null!);
        var rows = await service.ListOperationalAsync(new(Search: wanted.PublicId.ToString("D")));
        Assert.Equal(wanted.PublicId, Assert.Single(rows).Id);
    }

    [Theory]
    [InlineData(false, false, "", "")]
    [InlineData(true, false, "High", "")]
    [InlineData(false, true, "", "Low")]
    [InlineData(true, true, "High", "Low")]
    public async Task RiskUsesOnlyItsRecordedSource(bool hasDeviation, bool hasItem, string severity, string criticality)
    {
        await using var db = CreateDatabase();
        var task = new AccessRemediationTask { TaskNumber = "RIESGO", Status = "PendingExecution" };
        if (hasDeviation)
        {
            var deviation = new AccessDeviation { Severity = "High" };
            db.AccessDeviations.Add(deviation);
            await db.SaveChangesAsync();
            task.AccessDeviationId = deviation.Id;
        }
        if (hasItem)
        {
            var item = new CertificationItem { Criticality = "Low" };
            db.CertificationItems.Add(item);
            await db.SaveChangesAsync();
            task.CertificationItemId = item.Id;
        }
        db.AccessRemediationTasks.Add(task);
        await db.SaveChangesAsync();
        var service = new AccessRemediationTaskService(db, null!, null!, null!);
        var row = (await service.GetOperationalAsync(task.PublicId))!;
        Assert.Equal(severity, row.Severity);
        Assert.Equal(criticality, row.Criticality);
        Assert.Null(row.WorkerDispatch);
        Assert.Null(row.RetryBlockReason);
        Assert.False(db.ChangeTracker.HasChanges());
    }

    [Fact]
    public async Task RecordedDispatchDoesNotReplaceLatestExecutionOrInventMissingMetadata()
    {
        await using var db = CreateDatabase();
        var decision = WorkerDispatchMetadata.Create(WorkerDispatchGroups.TechnicalAccessChange,
            WorkerDispatchModes.AutomaticAfterApproval, WorkerDispatchStatuses.Queued, "", "Política original", 1, 1);
        var task = new AccessRemediationTask { TaskNumber = "DESPACHO", TechnicalPermissionId = 1,
            IsDryRunOnly = false, Status = "Failed", ErrorMessage = "Error original",
            WorkerDispatchMetadataJson = WorkerDispatchMetadata.Serialize(decision) };
        db.AccessRemediationTasks.Add(task);
        await db.SaveChangesAsync();
        var job = new ExecutionQueueItem { EntityType = nameof(AccessRemediationTask), EntityId = task.Id,
            JobType = ExecutionQueueTypes.AccessRemediationExecution, Status = "Failed", ErrorMessage = "Fallo de cola" };
        db.ExecutionQueueItems.Add(job);
        await db.SaveChangesAsync();
        var service = new AccessRemediationTaskService(db, null!, null!, null!);
        var row = (await service.GetOperationalAsync(task.PublicId))!;
        Assert.Equal(WorkerDispatchStatuses.Queued, row.WorkerDispatch!.Status);
        Assert.Equal(decision.DecidedAt, row.WorkerDispatch.DecidedAt);
        Assert.Equal("Failed", row.ExecutionQueueStatus);
        Assert.Equal("Fallo de cola", row.ExecutionErrorMessage);
        Assert.Equal("Error original", row.ErrorMessage);
        Assert.NotNull(row.RetryBlockReason);
        task.WorkerDispatchMetadataJson = "{}";
        await db.SaveChangesAsync();
        Assert.Null((await service.GetOperationalAsync(task.PublicId))!.WorkerDispatch);
    }

    private static SataxisDbContext CreateDatabase()
        => new(new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase("remediation-presentation-" + Guid.NewGuid().ToString("N")).Options);
}
