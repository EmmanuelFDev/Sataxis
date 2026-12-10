using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class ExecutionQueueOperationalTests
{
    [Fact]
    public async Task CompletionLogStoresStructuredDiagnosticWithoutNestedOrTruncatedJson()
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        var workerName = "worker-structured-log";
        var longEvidence = new string('E', 3000);
        var nestedResultJson = JsonSerializer.Serialize(new
        {
            operation = "Grant",
            Message = "El permiso fue asignado y verificado.",
            evidence = longEvidence
        });
        var resultJson = JsonSerializer.Serialize(new
        {
            IsDryRun = false,
            Status = "Verified",
            ResultJson = nestedResultJson
        });
        var item = new ExecutionQueueItem
        {
            QueueName = ExecutionQueueNames.IamAccess,
            JobType = ExecutionQueueTypes.AccessRemediationExecution,
            Status = ExecutionQueueStatuses.Running,
            LockedByWorkerName = workerName,
            LockedUntil = DateTimeOffset.UtcNow.AddMinutes(5),
            StartedAt = DateTimeOffset.UtcNow.AddSeconds(-2),
            Attempts = 1,
            MaxAttempts = 3,
            CorrelationId = Guid.NewGuid().ToString("N")
        };
        db.ExecutionQueueItems.Add(item);
        await db.SaveChangesAsync();

        var service = new ExecutionQueueService(db);
        await service.CompleteOwnedByInternalIdAsync(
            item.Id,
            workerName,
            new CompleteExecutionQueueItemRequest(true, resultJson));

        var log = await db.ExecutionQueueItemLogs.AsNoTracking()
            .SingleAsync(row => row.ExecutionQueueItemId == item.Id
                && row.Message == "Ejecución finalizada correctamente.");
        using var details = JsonDocument.Parse(log.DetailsJson);
        var root = details.RootElement;
        Assert.Equal(ExecutionQueueLogDetailsV2.CurrentSchemaVersion,
            root.GetProperty("schemaVersion").GetInt32());
        var diagnostic = root.GetProperty("diagnostico");
        Assert.Equal(JsonValueKind.Object, diagnostic.ValueKind);
        Assert.Equal("El permiso fue asignado y verificado.",
            diagnostic.GetProperty("mensaje").GetString());
        var data = diagnostic.GetProperty("datos");
        Assert.Equal(JsonValueKind.Object, data.ValueKind);
        var nestedData = data.GetProperty("ResultJson");
        Assert.Equal(JsonValueKind.Object, nestedData.ValueKind);
        Assert.Equal("Grant", nestedData.GetProperty("operation").GetString());
        Assert.Equal(longEvidence, nestedData.GetProperty("evidence").GetString());
        Assert.DoesNotContain("detalle truncado", log.DetailsJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\\u0022operation", log.DetailsJson, StringComparison.OrdinalIgnoreCase);
    }
}
