using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Matrices;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

public sealed partial class MatrixPublicationGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task TheOperationalHandlerAppliesEffectiveHeaderChangesWithoutPublishingAnotherVersionAndReplaysOnlyOnce()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedPublishedAsync(db); var service = Service(db, seed.Requester);
        var current = await new MatrixPublicBoundaryService(db).ToMatrixResponseAsync(seed.Matrix);
        var requested = await service.UpdateDefinitionAsync(seed.Matrix.PublicId, WithName(current, "Aplicado por handler"));
        Assert.NotNull(requested.Value!.GovernedTask);
        var task = await db.ExecutionQueueItems.SingleAsync(); await ApproveAsync(db, seed.Approver, task);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        var queueItem = await new ExecutionQueueService(db).GetByInternalIdAsync(task.Id);
        var handler = new AccessImpactQueueJobHandler(null!, null!, null!, null!, null!, null!, null!, securityMatrices: service);
        var context = new ExecutionQueueJobContext(queueItem!, QueuePayload.Parse(queueItem!.PayloadJson), new MatrixQueueRuntime());
        Assert.NotNull(await handler.HandleAsync(context, default));
        Assert.NotNull(await handler.HandleAsync(context, default));
        await using var verify = fixture.CreateContext(); var matrix = await verify.SecurityMatrices.SingleAsync();
        Assert.Equal("Aplicado por handler", matrix.Name); Assert.True(matrix.IsBaseline); Assert.Equal(seed.Version.Id, matrix.PublishedVersionId);
        Assert.Single(await verify.SecurityMatrixVersions.ToArrayAsync());
        Assert.Equal(1, await verify.AuditLogs.CountAsync(x => x.Action == "Update" && x.TargetEntityType == nameof(SecurityMatrix)));
        Assert.NotNull((await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
    }

    private sealed class MatrixQueueRuntime : IExecutionQueueJobRuntime
    {
        public CancellationToken Token => CancellationToken.None;
        public Task UpdateProgressAsync(int? percent, long? current, long? total, string message, CancellationToken cancellationToken,
            string? checkpointToken = null) => Task.CompletedTask;
        public Task EnsureCanContinueAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
