using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using Xunit;

namespace SATAxis.Application.Tests;

[CollectionDefinition("BusinessEmailSql", DisableParallelization = true)]
public sealed class BusinessEmailSqlCollection : ICollectionFixture<BusinessEmailSqlFixture>;

public sealed class BusinessEmailSqlFixture : IAsyncLifetime
{
    internal PartialUpdateSqlFixture Database { get; } = new();
    public Task InitializeAsync() => Database.InitializeAsync();
    public async Task DisposeAsync() => await Database.DisposeAsync();
}

[Collection("BusinessEmailSql")]
public sealed class BusinessEmailSqlTests(BusinessEmailSqlFixture harness)
{
    [Fact]
    public async Task SqlRollbackAndConcurrentProducersKeepOneAtomicDeliveryAndTransportJob()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(9));
        var fixture = harness.Database;
        await using (var db = fixture.CreateContext()) await BusinessEmailDeliveryTests.ConfigureAsync(db, 1);
        await using (var db = fixture.CreateContext())
            await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                await using var transaction = await db.Database.BeginTransactionAsync(timeout.Token);
                await BusinessEmailDeliveryTests.StageAsync(db, "recipient@example.test", "rolled-back");
                await transaction.RollbackAsync(timeout.Token);
            });
        await using (var db = fixture.CreateContext()) { Assert.Empty(await db.Notifications.ToListAsync(timeout.Token)); Assert.Empty(await db.ExecutionQueueItems.ToListAsync(timeout.Token)); }
        async Task<Guid> ProduceAsync()
        {
            await using var db = fixture.CreateContext();
            return await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                await using var transaction = await db.Database.BeginTransactionAsync(timeout.Token);
                var notification = await BusinessEmailDeliveryTests.StageAsync(db, "recipient@example.test", "same-fact");
                await transaction.CommitAsync(timeout.Token);
                return notification.PublicId;
            });
        }
        var ids = await Task.WhenAll(ProduceAsync(), ProduceAsync());
        Assert.Equal(ids[0], ids[1]);
        await using var verify = fixture.CreateContext();
        var delivery = Assert.Single(await verify.Notifications.ToListAsync(timeout.Token));
        var queue = Assert.Single(await verify.ExecutionQueueItems.ToListAsync(timeout.Token));
        Assert.Equal(queue.Id, delivery.ExecutionQueueItemId); Assert.Equal(5, queue.MaxAttempts);
        Assert.Equal(8, delivery.RowVersion.Length);
        verify.Notifications.Add(new Notification { DeliveryKey = delivery.DeliveryKey, EmailType = "other", RecipientEmail = "other@example.test" });
        await Assert.ThrowsAsync<DbUpdateException>(() => verify.SaveChangesAsync(timeout.Token));
    }
}
