using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Configuration;
using SATAxis.Application.TestData;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

public sealed partial class TestDataSetsSqlTests
{
    [Theory, InlineData("default"), InlineData("DEMO")]
    public async Task AdministrativeSetEvent194KeepsItsRealCycleAndUnrelatedHistory(string identifier)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await SetupAsync(fixture);
        var actor = await SetNoticeActor194Async(fixture);
        var historyId = Guid.NewGuid();
        await using (var setup = fixture.CreateContext())
        {
            setup.Add(new Person { EmployeeNumber = "AJENA-194", FirstName = "Ajena", LastName = "Conservada", EmploymentStatus = "Active" });
            setup.Add(new NotificationOccurrence { PublicId = historyId, EventKey = "historia-ajena-194", SourceType = "History", SourceId = Guid.NewGuid(),
                Kind = "ProcessResult", Title = "Historia ajena", OccurredAt = DateTimeOffset.UtcNow, PermissionModule = "system-parameters" });
            await setup.SaveChangesAsync();
        }
        var tasks = new List<Guid>();
        foreach (var jobType in new[] { TestDataQueueJobTypes.Load, TestDataQueueJobTypes.Remove, TestDataQueueJobTypes.Load,
                     TestDataQueueJobTypes.Load, TestDataQueueJobTypes.Deactivate, TestDataQueueJobTypes.Activate, TestDataQueueJobTypes.Remove })
        {
            await using var db = new SataxisDbContext(fixture.Options, actor);
            var queue = new ExecutionQueueService(db, actor); var service = NoticeService194(db, queue);
            await RequestSet194Async(service, jobType, identifier);
            var row = await db.ExecutionQueueItems.OrderByDescending(x => x.Id).FirstAsync();
            await RequestSet194Async(service, jobType, identifier); // Solicitud pendiente repetida: conserva la misma causa.
            Assert.Equal(tasks.Count + 1, await db.ExecutionQueueItems.CountAsync());
            Assert.Empty(await db.NotificationOccurrences.Where(x => x.SourceId == row.PublicId).ToArrayAsync());
            var result = await ExecuteSet194Async(fixture, db, queue, service, row.Id);
            Assert.Equal(identifier, result.SetIdentifier);
            tasks.Add(row.PublicId);
            await using var read = fixture.CreateContext();
            var facts = await read.NotificationOccurrences.Where(x => x.SourceId == row.PublicId).OrderBy(x => x.OccurredAt).ToArrayAsync();
            Assert.Equal(new[] { "ProcessStarted", "ProcessResult" }, facts.Select(x => x.Kind));
            Assert.All(facts, x => { Assert.Equal(nameof(ExecutionQueueItem), x.ResourceType); Assert.Equal(row.PublicId, x.ResourceId);
                Assert.StartsWith("independent-process:", x.EventKey); Assert.Contains(identifier, x.Summary); });
            Assert.Equal("Success", facts[1].Severity);
            var copies = await read.UserNotifications.Where(x => x.Occurrence.SourceId == row.PublicId).ToArrayAsync();
            Assert.Equal(2, copies.Length); Assert.All(copies, x => Assert.Equal(actor.SysUserId, x.RecipientSysUserId));
            var startCopy = await read.UserNotifications.SingleAsync(x => x.NotificationOccurrenceId == facts[0].Id);
            var detail = await new UserNotificationCenterService(read, actor).DetailAsync(startCopy.PublicId, default);
            Assert.NotNull(detail); Assert.Equal("Started", detail.Notification.State!.Code);
            Assert.Empty(detail.Notification.Event!.Facts); // No toma las cifras del resultado posterior.
            Assert.True(await read.Persons.AnyAsync(x => x.EmployeeNumber == "AJENA-194" && x.EmploymentStatus == "Active"));
            Assert.True(await read.NotificationOccurrences.AnyAsync(x => x.PublicId == historyId));
        }
        await using var verify = fixture.CreateContext();
        Assert.Equal(1 + tasks.Count * 2, await verify.NotificationOccurrences.CountAsync());
        Assert.Single(await verify.Persons.ToArrayAsync());
        Assert.Equal(tasks.Count, await verify.ExecutionQueueItems.CountAsync());
        Assert.DoesNotContain(await verify.NotificationOccurrences.ToArrayAsync(), x => x.EventKey.StartsWith("queue:"));
    }

    [Fact]
    public async Task AdministrativeSetEvent194RetriesTheSameCauseWithoutBorrowingAnotherSetOrFailure()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await SetupAsync(fixture);
        var actor = await SetNoticeActor194Async(fixture);
        await using var db = new SataxisDbContext(fixture.Options, actor); var queue = new ExecutionQueueService(db, actor);
        var service = NoticeService194(db, queue, fail: true);
        await service.RequestLoadAsync("Prueba de fallo", setIdentifier: "DEMO");
        var row = await db.ExecutionQueueItems.SingleAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => ExecuteSet194Async(fixture, db, queue, service, row.Id));
        var failure = await db.NotificationOccurrences.SingleAsync(x => x.SourceId == row.PublicId && x.Kind == "ProcessResult");
        Assert.Equal("Error", failure.Severity);
        Assert.True(await db.Persons.AnyAsync()); // El fallo después de insertar no se presenta como carga completa.
        await Assert.ThrowsAsync<TestDataSetConflictException>(() => service.RequestLoadAsync("Set incorrecto", setIdentifier: "default"));
        Assert.Single(await db.ExecutionQueueItems.ToArrayAsync());
        await queue.RetryAsync(row.PublicId, "Reintento de prueba");
        await ExecuteSet194Async(fixture, db, queue, NoticeService194(db, queue), row.Id);
        await using var read = fixture.CreateContext();
        var facts = await read.NotificationOccurrences.Where(x => x.SourceId == row.PublicId).ToArrayAsync();
        Assert.Equal(2, facts.Count(x => x.Kind == "ProcessStarted")); Assert.Equal(2, facts.Count(x => x.Kind == "ProcessResult"));
        Assert.Single(await read.ExecutionQueueItems.ToArrayAsync());
        var copy = await read.UserNotifications.SingleAsync(x => x.NotificationOccurrenceId == failure.Id);
        var detail = await new UserNotificationCenterService(read, actor).DetailAsync(copy.PublicId, default);
        Assert.NotNull(detail); Assert.Equal("CompletedAfterRetry", detail.Notification.State!.Code);
        Assert.Empty(detail.Notification.Event!.Facts); Assert.Contains("DEMO", detail.Notification.Summary);
        Assert.True((await NoticeService194(read, new ExecutionQueueService(read)).GetStatusAsync()).IsLoaded);
        await read.HardDeleteAsync<SysUserRole>(await read.SysUserRoles.Select(x => x.Id).ToArrayAsync());
        var basic = await new UserNotificationCenterService(read, actor).DetailAsync(copy.PublicId, default);
        Assert.NotNull(basic); Assert.Null(basic.Context); Assert.False(basic.CanOpenOrigin);
        Assert.Equal("CompletedAfterRetry", basic.Notification.State!.Code);
    }

    [Fact]
    public async Task AdministrativeSetEvent194RollsBackAndCancelsWithoutInventingAStartOrDeliveryEvents()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await SetupAsync(fixture);
        var actor = await SetNoticeActor194Async(fixture);
        await using var db = new SataxisDbContext(fixture.Options, actor); var queue = new ExecutionQueueService(db, actor);
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            await NoticeService194(db, queue).RequestLoadAsync("Rollback", setIdentifier: "DEMO");
            await transaction.RollbackAsync();
        });
        db.ChangeTracker.Clear(); Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync()); Assert.Empty(await db.NotificationOccurrences.ToArrayAsync());
        await NoticeService194(db, queue).RequestRemoveAsync("Retiro cancelado", setIdentifier: "DEMO");
        var row = await db.ExecutionQueueItems.SingleAsync();
        await queue.PauseAsync(row.PublicId, "Pausa privada"); await queue.ResumeAsync(row.PublicId, "Reanudar");
        await queue.CancelByInternalIdAsync(row.Id, "Cancelación privada");
        await using var read = fixture.CreateContext();
        var facts = await read.NotificationOccurrences.ToArrayAsync();
        Assert.DoesNotContain(facts, x => x.Kind == "ProcessStarted"); Assert.Equal(2, facts.Count(x => x.Kind == "ProcessControl"));
        Assert.Equal("Warning", Assert.Single(facts, x => x.Kind == "ProcessResult").Severity);
        Assert.DoesNotContain(facts, x => x.Summary.Contains("privada"));
        var count = facts.Length; var copies = await read.UserNotifications.CountAsync();
        var delivery = new ExecutionQueueItem { JobType = ExecutionQueueTypes.Notification, Status = ExecutionQueueStatuses.Running,
            RequestedBySysUserId = actor.SysUserId, StartedAt = DateTimeOffset.UtcNow };
        read.Add(delivery); await read.SaveChangesAsync();
        delivery.Status = ExecutionQueueStatuses.Completed; delivery.FinishedAt = DateTimeOffset.UtcNow; await read.SaveChangesAsync();
        var deliveryQueue = new ExecutionQueueService(read, actor);
        var pendingDelivery = await deliveryQueue.EnqueueAsync(new(ExecutionQueueTypes.Notification, ExecutionQueueNames.Imports, "{}"));
        await deliveryQueue.PauseAsync(pendingDelivery.PublicId, "Pausa de entrega");
        await deliveryQueue.ResumeAsync(pendingDelivery.PublicId, "Reanudar entrega");
        await deliveryQueue.CancelByInternalIdAsync(pendingDelivery.Id, "Cancelar entrega");
        read.ChangeTracker.Clear();
        var internalControls = await read.NotificationOccurrences.Where(x => x.ExecutionId == delivery.PublicId || x.ExecutionId == pendingDelivery.PublicId).ToArrayAsync();
        Assert.Equal(2, internalControls.Length); Assert.All(internalControls, x => Assert.Equal("WorkerControl", x.SourceType));
        Assert.Equal(count + internalControls.Length, await read.NotificationOccurrences.CountAsync());
        Assert.Equal(copies, await read.UserNotifications.CountAsync());
        Assert.Empty(await read.Persons.ToArrayAsync());
    }

    private static DemoDataService NoticeService194(SataxisDbContext db, IExecutionQueueService queue, bool fail = false)
        => new(db, queue, [new MinimalTestDataSet(db, DefaultDefinition() with { ExpectedCounts = new(1, 0, 0, 0) }) { FailAfterInsert = fail },
            new MinimalTestDataSet(db, TestDataSetCatalogTests.Definition("DEMO")) { FailAfterInsert = fail }]);

    private static Task<DemoDataStatusDto> RequestSet194Async(DemoDataService service, string jobType, string identifier) => jobType switch
    {
        TestDataQueueJobTypes.Load => service.RequestLoadAsync("Carga de prueba", setIdentifier: identifier),
        TestDataQueueJobTypes.Remove => service.RequestRemoveAsync("Retiro de prueba", setIdentifier: identifier),
        TestDataQueueJobTypes.Activate => service.RequestActivateAsync("Activación de prueba", setIdentifier: identifier),
        _ => service.RequestDeactivateAsync("Desactivación de prueba", setIdentifier: identifier)
    };

    private static async Task<DemoDataStatusDto> ExecuteSet194Async(PartialUpdateSqlFixture fixture, SataxisDbContext db,
        ExecutionQueueService queue, DemoDataService service, long id)
    {
        var services = new ServiceCollection(); services.AddSingleton(fixture.Options); services.AddScoped<SataxisDbContext>();
        services.AddScoped<IExecutionQueueService>(provider => new ExecutionQueueService(provider.GetRequiredService<SataxisDbContext>()));
        using var provider = services.BuildServiceProvider();
        var claimed = await queue.ClaimNextAsync("set-event194", TimeSpan.FromMinutes(10)); Assert.NotNull(claimed); Assert.Equal(id, claimed.Id);
        await using var runtime = new ExecutionQueueJobRuntime(provider.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<ExecutionQueueJobRuntime>.Instance, id, "set-event194", TimeSpan.FromMinutes(10), 4, 1, CancellationToken.None);
        try
        {
            var result = Assert.IsType<DemoDataStatusDto>(await new TestDataQueueJobHandler(service, new ReadyDatabase()).HandleAsync(
                new(claimed, QueuePayload.Parse(claimed.PayloadJson), runtime), default));
            await queue.CompleteOwnedByInternalIdAsync(id, "set-event194", new(true, JsonSerializer.Serialize(result)));
            return result;
        }
        catch (InvalidOperationException)
        {
            await queue.CompleteOwnedByInternalIdAsync(id, "set-event194", new(false, ErrorMessage: "Fallo controlado de la carga", Retryable: false));
            throw;
        }
    }

    private static async Task<SetNoticeActor194> SetNoticeActor194Async(PartialUpdateSqlFixture fixture)
    {
        await using var db = fixture.CreateContext();
        var user = new SysUser { Username = "solicitante-set194", DisplayName = "Solicitante", Email = "solicitante-set194@example.invalid", IsActive = true };
        var other = new SysUser { Username = "ajeno-set194", DisplayName = "Ajeno", Email = "ajeno-set194@example.invalid", IsActive = true };
        var role = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administrador", IsActive = true };
        db.AddRange(user, other, role); await db.SaveChangesAsync();
        db.Add(new SysUserRole { SysUserId = user.Id, SysRoleId = role.Id }); await db.SaveChangesAsync();
        return new(user);
    }

    private sealed class SetNoticeActor194(SysUser user) : ICurrentSysUserService
    {
        public long? SysUserId => user.Id;
        public Guid? SysUserPublicId => user.PublicId;
        public string Username => user.Username;
        public IReadOnlyList<string> Roles => [SysRoleCodes.SuperAdministrator];
        public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba SQL de administración de sets";
        public string CorrelationId => "set-event194";
        public string RequestPath => "/api/configuration/demo";
        public string HttpMethod => "POST";
    }
}
