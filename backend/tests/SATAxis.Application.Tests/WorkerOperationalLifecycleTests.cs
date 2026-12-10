using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Metadata;
using System.Reflection;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class WorkerOperationalLifecycleTests
{
    [Fact]
    public void WorkerControlCommandHasOptionalRequesterForeignKeyWithoutCascade()
    {
        using var db = CreateDbContext();
        var entity = db.Model.FindEntityType(typeof(WorkerControlCommand));
        Assert.NotNull(entity);

        var foreignKey = Assert.Single(entity!.GetForeignKeys(), candidate =>
            candidate.PrincipalEntityType.ClrType == typeof(SysUser)
            && Assert.Single(candidate.Properties).Name == nameof(WorkerControlCommand.RequestedBySysUserId));
        Assert.False(foreignKey.IsRequired);
        Assert.Equal(DeleteBehavior.NoAction, foreignKey.DeleteBehavior);
        Assert.Equal(nameof(WorkerControlCommand.RequestedBySysUserId), Assert.Single(foreignKey.Properties).Name);

        var index = Assert.Single(entity.GetIndexes(), candidate =>
            candidate.Properties.Count == 1
            && candidate.Properties[0].Name == nameof(WorkerControlCommand.RequestedBySysUserId));
        Assert.False(index.IsUnique);
        Assert.Null(index.GetFilter());
    }

    [Fact]
    public async Task WorkerHeartbeatUpdatesOneNodeAndControlCommandKeepsItsResult()
    {
        await using var db = CreateDbContext();
        var service = new ExecutionQueueService(db);

        await service.RegisterWorkerHeartbeatAsync("worker-prueba", 2, 1, "Running", 1);
        await service.RegisterWorkerHeartbeatAsync("worker-prueba", 4, 0, "Idle", 2);

        var node = await db.WorkerNodes.IgnoreQueryFilters().SingleAsync();
        Assert.False(node.IsDeleted);
        Assert.Equal(4, node.ConfiguredThreads);
        Assert.Equal(2, node.ConfigVersion);
        Assert.Equal(ProductVersion.BuildIdentity, node.ServiceVersion);

        var requested = await service.RequestControlCommandAsync(
            new RequestWorkerControlCommandRequest(WorkerControlCommandTypes.ReloadConfiguration, "Prueba"));
        var claimed = await service.ClaimControlCommandAsync("worker-prueba");
        Assert.NotNull(claimed);
        Assert.Equal(requested.InternalId, claimed!.InternalId);

        var completed = await service.CompleteControlCommandByInternalIdAsync(
            await db.WorkerControlCommands.Select(x => x.Id).SingleAsync(),
            new CompleteWorkerControlCommandRequest(true, "Configuración recargada", string.Empty));
        Assert.NotNull(completed);

        var stored = await db.WorkerControlCommands.IgnoreQueryFilters().SingleAsync();
        Assert.False(stored.IsDeleted);
        Assert.Equal(WorkerControlCommandStatuses.Completed, stored.Status);
        Assert.Equal("Configuración recargada", stored.ResultMessage);
        Assert.NotNull(stored.CompletedAt);
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task WorkerHeartbeatsKeepNodeAndLeaseSafeAcrossConcurrentScopes()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();

        await using (var seed = fixture.CreateContext())
        {
            await new ExecutionQueueService(seed)
                .RegisterWorkerHeartbeatAsync("worker-concurrente", 4, 1, "Running", 1);
        }

        await using var stale = fixture.CreateContext();
        var oldNode = await stale.WorkerNodes.SingleAsync(x => x.WorkerName == "worker-concurrente");
        await using (var competing = fixture.CreateContext())
        {
            var changed = await competing.WorkerNodes.SingleAsync(x => x.WorkerName == "worker-concurrente");
            changed.Status = "Idle";
            await competing.SaveChangesAsync();
        }

        oldNode.Status = "Standby";
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => stale.SaveChangesAsync());
        stale.ChangeTracker.Clear();

        await new ExecutionQueueService(stale)
            .RegisterWorkerHeartbeatAsync("worker-concurrente", 4, 1, "Running", 2);

        await using var verify = fixture.CreateContext();
        var stored = await verify.WorkerNodes.AsNoTracking().SingleAsync(x => x.WorkerName == "worker-concurrente");
        Assert.Equal("Running", stored.Status);
        Assert.Equal(2, stored.ConfigVersion);

        async Task PublishFromIndependentScopeAsync()
        {
            await using var scope = fixture.CreateContext();
            await new ExecutionQueueService(scope)
                .RegisterWorkerHeartbeatAsync("worker-alta-concurrente", 4, 1, "Running", 1);
        }

        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => PublishFromIndependentScopeAsync()));
        await using var verifyCreation = fixture.CreateContext();
        Assert.Single(await verifyCreation.WorkerNodes.AsNoTracking()
            .Where(x => x.WorkerName == "worker-alta-concurrente").ToArrayAsync());

        long queueItemId;
        await using (var seedQueue = fixture.CreateContext())
        {
            var item = new ExecutionQueueItem
            {
                QueueName = ExecutionQueueNames.Certification,
                JobType = "CertificationCampaign.Execute",
                Status = ExecutionQueueStatuses.Running,
                LockedByWorkerName = "worker-lease",
                LockedUntil = DateTimeOffset.UtcNow.AddMinutes(1),
                CorrelationId = Guid.NewGuid().ToString("N")
            };
            seedQueue.ExecutionQueueItems.Add(item);
            await seedQueue.SaveChangesAsync();
            queueItemId = item.Id;
        }
        await using (var first = fixture.CreateContext())
        {
            await new ExecutionQueueService(first)
                .HeartbeatByInternalIdAsync(queueItemId, "worker-lease", TimeSpan.FromMinutes(20));
        }
        DateTimeOffset? longerLease;
        await using (var read = fixture.CreateContext())
        {
            longerLease = await read.ExecutionQueueItems.AsNoTracking()
                .Where(x => x.Id == queueItemId).Select(x => x.LockedUntil).SingleAsync();
        }
        await using (var second = fixture.CreateContext())
        {
            await new ExecutionQueueService(second)
                .HeartbeatByInternalIdAsync(queueItemId, "worker-lease", TimeSpan.FromMinutes(1));
        }
        await using var verifyLease = fixture.CreateContext();
        var finalLease = await verifyLease.ExecutionQueueItems.AsNoTracking()
            .Where(x => x.Id == queueItemId).Select(x => x.LockedUntil).SingleAsync();
        Assert.Equal(longerLease, finalLease);
    }

    [Fact]
    public void WorkerBuildIdentityKeepsInformationalVersionMetadata()
    {
        var assembly = Assembly.GetEntryAssembly() ?? typeof(ProductVersion).Assembly;
        var informationalVersion = assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
            .InformationalVersion;

        if (string.IsNullOrWhiteSpace(informationalVersion))
        {
            Assert.Equal(ProductVersion.Current, ProductVersion.BuildIdentity);
            return;
        }

        Assert.Equal(informationalVersion, ProductVersion.BuildIdentity);
        Assert.Equal(informationalVersion.Split('+', 2)[0], ProductVersion.Current);
    }

    private static SataxisDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new SataxisDbContext(options);
    }
}
