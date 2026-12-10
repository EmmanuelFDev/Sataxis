using System.Data;
using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Configuration;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class WorkerSettingsInitializationSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public Task ConfigurationGetAndWorkerInitializeExistingParametersOnlyOnce()
        => ConcurrentInitializationAsync(apiFirst: true, seedParameters: true);

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public Task WorkerAndConfigurationGetInitializeMissingParametersOnlyOnce()
        => ConcurrentInitializationAsync(apiFirst: false, seedParameters: false);

    private static async Task ConcurrentInitializationAsync(bool apiFirst, bool seedParameters)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        if (seedParameters)
        {
            await using var seed = fixture.CreateContext();
            seed.SystemParameters.AddRange(
                Parameter("ExecutionQueueSettingsSchemaVersion", "0"),
                Parameter("ExecutionQueue.InitialConfigurationCompleted", "false"),
                Parameter("ExecutionQueueEnabledQueues", "iam-access"),
                Parameter("ExecutionQueueSettingsVersion", "1"));
            await seed.SaveChangesAsync();
        }

        var save = new InitializationSaveBoundary();
        var read = new SettingsReadBoundary();
        var demo = DispatchProxy.Create<IDemoDataService, DemoProxy>();
        await fixture.StartAsync(provider =>
        {
            var db = provider.GetRequiredService<SataxisDbContext>();
            return new EnterpriseConfigurationController(new EnterpriseConfigurationService(db,
                new ExecutionQueueService(db), demo, null!, PartialUpdateSqlFixture.Audit(db), null!), demo);
        }, apiFirst ? (IInterceptor)save : read);
        fixture.SetRole(SysRoleCodes.SuperAdministrator);

        await using var workerDb = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options)
            .AddInterceptors(apiFirst ? (IInterceptor)read : save).Options);
        var workerService = new ExecutionQueueService(workerDb);
        Task<HttpResponseMessage>? get = apiFirst ? fixture.Client.GetAsync("/api/configuration") : null;
        Task<WorkerRuntimeSettingsDto>? worker = apiFirst ? null : workerService.GetSettingsAsync();
        var waited = false;
        try
        {
            await save.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            if (apiFirst) worker = workerService.GetSettingsAsync();
            else get = fixture.Client.GetAsync("/api/configuration");
            await read.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            // El segundo proceso debe esperar el commit del inicializador.
            Task second = apiFirst ? worker! : get!;
            waited = await Task.WhenAny(second, Task.Delay(250)) != second;
        }
        finally
        {
            save.Release.TrySetResult(true);
        }
        var workerSettings = await worker!;
        using var response = await get!;
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(waited);
        var snapshot = (await response.Content.ReadFromJsonAsync<EnterpriseConfigurationSnapshotDto>())!;
        Assert.Equal(2, workerSettings.ConfigVersion);
        Assert.Equal(workerSettings.ConfigVersion, snapshot.Worker.ConfigVersion);
        Assert.All(ExecutionQueueNames.RequiredForEnterprise, name =>
            Assert.Contains(snapshot.Worker.Queues, queue => queue.QueueName == name && queue.Enabled));

        await using var check = fixture.CreateContext();
        var parameters = await check.SystemParameters.AsNoTracking().ToArrayAsync();
        Assert.Equal("true", parameters.Single(x => x.Key == "ExecutionQueue.InitialConfigurationCompleted").Value);
        Assert.Equal("1", parameters.Single(x => x.Key == "ExecutionQueueSettingsSchemaVersion").Value);
        Assert.Equal(parameters.Length, parameters.Select(x => x.Key).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        var before = parameters.ToDictionary(x => x.Key, x => Convert.ToBase64String(x.RowVersion));
        using var repeated = await fixture.Client.GetAsync("/api/configuration");
        Assert.Equal(HttpStatusCode.OK, repeated.StatusCode);
        var after = (await check.SystemParameters.AsNoTracking().ToArrayAsync())
            .ToDictionary(x => x.Key, x => Convert.ToBase64String(x.RowVersion));
        Assert.Equal(before.OrderBy(x => x.Key), after.OrderBy(x => x.Key));
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task InitializedReadPreservesDisabledQueuesAndAllowsHeartbeatInsideBusinessTransaction()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        const string workerName = "ejecutor-inicializacion";
        long itemId;
        await using (var seed = fixture.CreateContext())
        {
            seed.SystemParameters.AddRange(
                Parameter("ExecutionQueueSettingsSchemaVersion", "1"),
                Parameter("ExecutionQueue.InitialConfigurationCompleted", "true"),
                Parameter("ExecutionQueueEnabledQueues", "iam-access"),
                Parameter("ExecutionQueueSettingsVersion", "7"));
            var item = new ExecutionQueueItem
            {
                QueueName = ExecutionQueueNames.IamAccess, JobType = "PruebaInicializacion",
                Status = ExecutionQueueStatuses.Running, LockedByWorkerName = workerName,
                LockedUntil = DateTimeOffset.UtcNow.AddMinutes(1), CorrelationId = Guid.NewGuid().ToString("N")
            };
            seed.ExecutionQueueItems.Add(item);
            await seed.SaveChangesAsync();
            itemId = item.Id;
        }
        await using var businessDb = fixture.CreateContext();
        await SataxisEfTransaction.ExecuteAsync(businessDb, async ct =>
        {
            var settings = await new ExecutionQueueService(businessDb).GetSettingsAsync(ct);
            Assert.Equal(7, settings.ConfigVersion);
            Assert.Single(settings.Queues.Where(x => x.Enabled), x => x.QueueName == ExecutionQueueNames.IamAccess);
            // La consulta de trabajos activos no puede retener bloqueos de la cola.
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await using var heartbeatDb = fixture.CreateContext();
            var queue = new ExecutionQueueService(heartbeatDb);
            await queue.HeartbeatByInternalIdAsync(itemId, workerName, TimeSpan.FromMinutes(10), timeout.Token);
            var progress = await queue.UpdateOwnedProgressByInternalIdAsync(itemId, workerName,
                TimeSpan.FromMinutes(10), new UpdateExecutionQueueProgressRequest(25, 1, 4, "Procesando", "inicio"), timeout.Token);
            Assert.NotNull(progress);
        }, isolationLevel: IsolationLevel.Serializable);
        await using var verify = fixture.CreateContext();
        var stored = await verify.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.Id == itemId);
        Assert.NotNull(stored.LastHeartbeatAt);
        Assert.Equal(25, stored.ProgressPercent);
        Assert.Equal(7, (await new ExecutionQueueService(verify).GetSettingsAsync()).ConfigVersion);
    }

    private static SystemParameter Parameter(string key, string value) => new()
        { Key = key, Value = value, ValueType = "String", Group = "Worker", IsEditable = true };

    private sealed class InitializationSaveBoundary : SaveChangesInterceptor
    {
        public TaskCompletionSource<bool> Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<bool> Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            Entered.TrySetResult(true);
            await Release.Task.WaitAsync(cancellationToken);
            return result;
        }
    }

    private sealed class SettingsReadBoundary : DbCommandInterceptor
    {
        public TaskCompletionSource<bool> Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command, CommandExecutedEventData eventData,
            DbDataReader result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("[Key],", StringComparison.Ordinal)
                && command.CommandText.Contains("ExecutionQueue", StringComparison.Ordinal))
                Entered.TrySetResult(true);
            return ValueTask.FromResult(result);
        }
    }

    private class DemoProxy : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            => targetMethod?.Name == nameof(IDemoDataService.GetStatusAsync)
                ? Task.FromResult(new DemoDataStatusDto(false, false, "NotLoaded", 0, null, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0))
                : throw new InvalidOperationException("Esta prueba no puede ejecutar operaciones del escenario.");
    }
}
