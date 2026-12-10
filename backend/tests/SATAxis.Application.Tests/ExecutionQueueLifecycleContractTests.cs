using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using SATAxis.Application.Abstractions;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class ExecutionQueueLifecycleContractTests
{
    [Fact]
    public void QueueLogAndResourceHaveHistoricalNoActionForeignKeysAndUnfilteredIndexes()
    {
        using var db = CreateDbContext();
        var item = db.Model.FindEntityType(typeof(ExecutionQueueItem));
        var log = db.Model.FindEntityType(typeof(ExecutionQueueItemLog));
        var resource = db.Model.FindEntityType(typeof(ExecutionQueueItemResource));
        Assert.NotNull(item);
        Assert.NotNull(log);
        Assert.NotNull(resource);

        AssertForeignKey(item!, typeof(SysUser), nameof(ExecutionQueueItem.RequestedBySysUserId), required: false);
        AssertForeignKey(item!, typeof(ExecutionQueueItem), nameof(ExecutionQueueItem.PredecessorExecutionQueueItemId), required: false);
        AssertForeignKey(item!, typeof(ExecutionQueueItem), nameof(ExecutionQueueItem.ParentExecutionQueueItemId), required: false);
        AssertForeignKey(item!, typeof(ExecutionQueueItem), nameof(ExecutionQueueItem.WaitingForExecutionQueueItemId), required: false);
        AssertForeignKey(log!, typeof(ExecutionQueueItem), nameof(ExecutionQueueItemLog.ExecutionQueueItemId), required: true);
        AssertForeignKey(resource!, typeof(ExecutionQueueItem), nameof(ExecutionQueueItemResource.ExecutionQueueItemId), required: true);

        AssertUnfilteredIndex(item!, nameof(ExecutionQueueItem.RequestedBySysUserId));
        AssertUnfilteredIndex(item!, nameof(ExecutionQueueItem.PredecessorExecutionQueueItemId));
        AssertUnfilteredIndex(item!, nameof(ExecutionQueueItem.ParentExecutionQueueItemId));
        AssertUnfilteredIndex(item!, nameof(ExecutionQueueItem.WaitingForExecutionQueueItemId));
        AssertUnfilteredIndex(log!, nameof(ExecutionQueueItemLog.ExecutionQueueItemId));
        AssertUnfilteredIndex(resource!, nameof(ExecutionQueueItemResource.ExecutionQueueItemId));
        var resourceKeyIndex = Assert.Single(resource!.GetIndexes(), candidate =>
            candidate.IsUnique
            && candidate.Properties.Select(x => x.Name).SequenceEqual(new[]
            {
                nameof(ExecutionQueueItemResource.ExecutionQueueItemId),
                nameof(ExecutionQueueItemResource.ResourceKey)
            }));
        Assert.Null(resourceKeyIndex.GetFilter());
    }

    [Fact]
    public async Task CancellationPreservesQueueItemAndItsLogs()
    {
        await using var db = CreateDbContext();
        var service = new ExecutionQueueService(db);
        var queued = await service.EnqueueAsync(new EnqueueExecutionRequest(ExecutionQueueTypes.Notification));
        var waiting = await db.ExecutionQueueItems.SingleAsync(x => x.Id == queued.Id);
        waiting.WaitingForExecutionQueueItemId = queued.Id;
        waiting.WaitingForResource = "el acceso efectivo de la Persona #79";
        waiting.WaitingReasonCode = ExecutionQueueWaitingReasonCodes.ResourceBusy;
        waiting.ErrorMessage = "Error anterior conservado como evidencia histórica";
        await db.SaveChangesAsync();

        var cancelled = await service.CancelAsync(queued.PublicId, "Cancelación de prueba");

        Assert.NotNull(cancelled);
        Assert.Equal(ExecutionQueueStatuses.Cancelled, cancelled!.Status);
        var stored = await db.ExecutionQueueItems.IgnoreQueryFilters().SingleAsync(x => x.Id == queued.Id);
        Assert.False(stored.IsDeleted);
        Assert.True(stored.CancelRequested);
        Assert.Equal("Cancelación de prueba", stored.CancelReason);
        Assert.Equal("Error anterior conservado como evidencia histórica", stored.ErrorMessage);
        Assert.Null(stored.WaitingForExecutionQueueItemId);
        Assert.Empty(stored.WaitingForResource);
        Assert.Empty(stored.WaitingReasonCode);
        Assert.True(await db.ExecutionQueueItemLogs.IgnoreQueryFilters()
            .AnyAsync(x => x.ExecutionQueueItemId == queued.Id && !x.IsDeleted));
    }

    [Theory]
    [InlineData(ExecutionQueueStatuses.Completed)]
    [InlineData(ExecutionQueueStatuses.Cancelled)]
    [InlineData(ExecutionQueueStatuses.Rejected)]
    public async Task CancellationDoesNotReclassifyTerminalQueueItems(string terminalStatus)
    {
        await using var db = CreateDbContext();
        var service = new ExecutionQueueService(db);
        var queued = await service.EnqueueAsync(new EnqueueExecutionRequest(ExecutionQueueTypes.Notification));
        var stored = await db.ExecutionQueueItems.SingleAsync(x => x.Id == queued.Id);
        stored.Status = terminalStatus;
        stored.ErrorMessage = "Evidencia del estado terminal";
        await db.SaveChangesAsync();

        var result = await service.CancelAsync(queued.PublicId, "No debe reemplazar el estado terminal");

        Assert.NotNull(result);
        Assert.Equal(terminalStatus, result!.Status);
        Assert.Equal(terminalStatus, stored.Status);
        Assert.False(stored.CancelRequested);
        Assert.Equal("Evidencia del estado terminal", stored.ErrorMessage);
    }

    [Fact]
    [Trait("Category", "LegacyFrontendSourceInspection")]
    public void ApiAndFrontendDoNotExposeQueueDeletionAsArchive()
    {
        var root = FindRepositoryRoot();
        var controller = File.ReadAllText(Path.Combine(root, "backend", "src", "SATAxis.Api", "Controllers", "ExecutionQueueController.cs"));
        var queueServiceContract = File.ReadAllText(Path.Combine(root, "backend", "src", "SATAxis.Application", "Abstractions", "IExecutionQueueService.cs"));
        var service = File.ReadAllText(Path.Combine(root, "backend", "src", "SATAxis.Infrastructure", "Services", "ExecutionQueueService.cs"));
        var types = File.ReadAllText(Path.Combine(root, "frontend", "src", "features", "worker-operations", "workerOperationsTypes.ts"));
        var components = File.ReadAllText(Path.Combine(root, "frontend", "src", "features", "worker-operations", "components", "queue", "WorkerQueueCatalog.tsx"));

        Assert.DoesNotContain("{id}/delete", controller, StringComparison.Ordinal);
        Assert.DoesNotContain("[HttpDelete(\"{id}\")]", controller, StringComparison.Ordinal);
        Assert.DoesNotContain("Task<bool> DeleteAsync(Guid id, string reason", queueServiceContract, StringComparison.Ordinal);
        Assert.DoesNotContain("DeleteByInternalIdAsync(long id, string reason", service, StringComparison.Ordinal);
        Assert.DoesNotContain("'delete'", types, StringComparison.Ordinal);
        Assert.DoesNotContain(">Archivar</button>", components, StringComparison.Ordinal);
    }

    private static void AssertForeignKey(
        Microsoft.EntityFrameworkCore.Metadata.IEntityType entity,
        Type principalType,
        string propertyName,
        bool required
    )
    {
        var foreignKey = Assert.Single(entity.GetForeignKeys(), candidate =>
            candidate.PrincipalEntityType.ClrType == principalType
            && candidate.Properties.Count == 1
            && candidate.Properties[0].Name == propertyName);
        Assert.Equal(required, foreignKey.IsRequired);
        Assert.Equal(DeleteBehavior.NoAction, foreignKey.DeleteBehavior);
    }

    private static void AssertUnfilteredIndex(
        Microsoft.EntityFrameworkCore.Metadata.IEntityType entity,
        string propertyName
    )
    {
        var index = Assert.Single(entity.GetIndexes(), candidate =>
            candidate.Properties.Count == 1
            && candidate.Properties[0].Name == propertyName);
        Assert.False(
            index.IsUnique,
            $"El índice {index.GetDatabaseName()} de {entity.ClrType.Name}.{propertyName} debe permitir múltiples filas históricas.");
        Assert.Null(index.GetFilter());
    }

    private static SataxisDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new SataxisDbContext(options);
    }

    private static string FindRepositoryRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (Directory.Exists(Path.Combine(current.FullName, "backend"))
                && Directory.Exists(Path.Combine(current.FullName, "frontend")))
                return current.FullName;
            current = current.Parent;
        }

        throw new DirectoryNotFoundException("No se encontró la raíz del repositorio SATAxis.");
    }
}
