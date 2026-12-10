using System.Data.Common;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class ExecutionQueueReconciliationCheckpointSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AtomicScopeCapturePreservesInterleavedProgressLeaseAndApprovalMetadata()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var id = await SeedAsync(fixture);
        var interleave = new BeforeCheckpoint(async () =>
        {
            await using var other = fixture.CreateContext();
            var queue = new ExecutionQueueService(other);
            await queue.HeartbeatByInternalIdAsync(id, "Propietario", TimeSpan.FromMinutes(10));
            await queue.UpdateOwnedProgressByInternalIdAsync(id, "Propietario", TimeSpan.FromMinutes(10), new(55, 2, 3, "Progreso concurrente"));
            var current = await other.ExecutionQueueItems.SingleAsync();
            var json = JsonNode.Parse(current.ResultJson)!.AsObject(); json["operationalMarker"] = "Conservado";
            current.ResultJson = json.ToJsonString(); await other.SaveChangesAsync();
        });
        await using var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options).AddInterceptors(interleave).Options);
        var tracked = await db.ExecutionQueueItems.SingleAsync();
        var originalVersion = tracked.RowVersion.ToArray();
        var scope = new PolicyAccessReconciliationScope([], [11], [22], AccountIds: [33]);
        await ExecutionQueueReconciliationCheckpoint.CaptureAsync(db, tracked, 44, scope, default);
        await using var check = fixture.CreateContext(); var current = await check.ExecutionQueueItems.SingleAsync();
        Assert.True(interleave.Called);
        Assert.Equal(55, current.ProgressPercent); Assert.Equal("Propietario", current.LockedByWorkerName);
        Assert.NotEqual(originalVersion, current.RowVersion);
        var result = JsonNode.Parse(current.ResultJson)!;
        Assert.True(result["approved"]!.GetValue<bool>());
        Assert.Equal("autorización-original", result["approvalPayloadHash"]!.GetValue<string>());
        Assert.Equal("Conservado", result["operationalMarker"]!.GetValue<string>());
        Assert.Equal(JsonSerializer.Serialize(scope), JsonSerializer.Serialize(
            await ExecutionQueueReconciliationCheckpoint.CaptureAsync(db, tracked, 44, scope, default)));
        await Assert.ThrowsAsync<InvalidOperationException>(() => ExecutionQueueReconciliationCheckpoint.CaptureAsync(db, tracked, 44,
            new([], [999], []), default));
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("Propietario")]
    [InlineData("Cancelacion")]
    [InlineData("Intencion")]
    [InlineData("Entidad")]
    public async Task ChangedAuthorityCannotReceiveThePreviousWorkersScope(string change)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await SeedAsync(fixture);
        var interleave = new BeforeCheckpoint(async () =>
        {
            await using var other = fixture.CreateContext(); var current = await other.ExecutionQueueItems.SingleAsync();
            if (change == "Cancelacion") current.Status = ExecutionQueueStatuses.Cancelled;
            else if (change == "Intencion") current.PayloadJson = "{\"intent\":\"Modificada\"}";
            else if (change == "Entidad") current.EntityId++;
            else { current.LockedByWorkerName = "Otro propietario"; current.Attempts++; }
            await other.SaveChangesAsync();
        });
        await using var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options).AddInterceptors(interleave).Options);
        var tracked = await db.ExecutionQueueItems.SingleAsync();
        var error = await Assert.ThrowsAsync<SataxisExecutionException>(() => ExecutionQueueReconciliationCheckpoint.CaptureAsync(db, tracked, 44,
            new([], [11], []), default));
        Assert.Contains("AUTHORITY_CHANGED", error.ErrorCode);
        Assert.True(AccessRemediationExecutionPolicy.IsKnownBeforeExternalMutation(error.ResultJson));
        await using var check = fixture.CreateContext(); var current = await check.ExecutionQueueItems.SingleAsync();
        Assert.Null(PolicyAccessReconciliationCheckpoint.Read(current.ResultJson));
        Assert.Equal(change == "Cancelacion" ? ExecutionQueueStatuses.Cancelled : ExecutionQueueStatuses.Running, current.Status);
    }

    private static async Task<long> SeedAsync(PartialUpdateSqlFixture fixture)
    {
        await using var db = fixture.CreateContext();
        var queue = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessRemediationExecution,
            EntityType = nameof(AccessRemediationTask), EntityId = 12, Status = ExecutionQueueStatuses.Running,
            Attempts = 1, LockedByWorkerName = "Propietario", LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10),
            PayloadJson = "{}", ResultJson = "{\"approved\":true,\"approvalPayloadHash\":\"autorización-original\"}" };
        db.Add(queue); await db.SaveChangesAsync(); return queue.Id;
    }

    private sealed class BeforeCheckpoint(Func<Task> action) : DbCommandInterceptor
    {
        internal bool Called { get; private set; }
        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (!Called && command.CommandText.Contains("JSON_MODIFY", StringComparison.Ordinal))
            { Called = true; await action(); }
            return result;
        }
    }
}
