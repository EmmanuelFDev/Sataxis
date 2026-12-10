using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Application.Abstractions;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker;

namespace SATAxis.Application.Tests;

public sealed class WorkerManualControlTests
{
    // InMemory comprueba el flujo de comando/feedback. No acredita locks, leases,
    // semántica relacional ni el inicio real de un servicio Windows.
    [Theory]
    [InlineData("Correcto")]
    [InlineData("FallaPreparacion")]
    [InlineData("FallaConfirmacion")]
    public async Task ManualRestartPreservesTheCommandAndOnlyStopsAfterSuccessfulConfirmation(string scenario)
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase("worker-manual-" + Guid.NewGuid().ToString("N"))
            .ConfigureWarnings(x => x.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options;
        await using var db = new SataxisDbContext(options);
        await db.Database.EnsureCreatedAsync();
        var command = new WorkerControlCommand { CommandType = WorkerControlCommandTypes.RestartService };
        db.WorkerControlCommands.Add(command);
        await db.SaveChangesAsync();
        var restart = new ManualRestart(scenario);
        var lifetime = new Lifetime();
        using var services = new ServiceCollection()
            .AddSingleton<IManualWorkerRestart>(restart)
            .AddSingleton<IHostApplicationLifetime>(lifetime).BuildServiceProvider();
        using var worker = new ExecutionQueueWorker(services, NullLogger<ExecutionQueueWorker>.Instance);
        var queue = new ExecutionQueueService(db);
        var settings = new WorkerRuntimeSettingsDto(1, 20, 10, false, "Information", 1, []);

        Assert.True(await worker.TryProcessSupervisorCommandAsync(queue, "worker-manual-test", settings, CancellationToken.None));
        Assert.Equal(1, restart.Prepared);
        if (scenario == "Correcto")
        {
            Assert.Equal(WorkerControlCommandStatuses.Completed, command.Status);
            Assert.Equal(1, restart.Committed);
            Assert.Contains("Reinicio manual preparado", command.ResultMessage);
            await lifetime.Stopped.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(1, lifetime.Stops);
        }
        else
        {
            Assert.Equal(WorkerControlCommandStatuses.Failed, command.Status);
            Assert.Contains("El Worker continúa activo", command.ErrorMessage);
            Assert.Equal(0, lifetime.Stops);
            Assert.False(lifetime.Stopped.Task.IsCompleted);
        }
    }

    private sealed class ManualRestart(string scenario) : IManualWorkerRestart
    {
        internal int Prepared;
        internal int Committed;
        public Task<IPreparedWorkerRestart> PrepareAsync(CancellationToken cancellationToken)
        {
            Prepared++;
            if (scenario == "FallaPreparacion") throw new InvalidOperationException("Fallo de preparación inyectado.");
            return Task.FromResult<IPreparedWorkerRestart>(new PreparedRestart(this, scenario));
        }
        private sealed class PreparedRestart(ManualRestart owner, string scenario) : IPreparedWorkerRestart
        {
            public Task CommitAsync(CancellationToken cancellationToken)
            {
                if (scenario == "FallaConfirmacion") throw new InvalidOperationException("Fallo de confirmación inyectado.");
                owner.Committed++;
                return Task.CompletedTask;
            }
            public void Dispose() { }
        }
    }

    private sealed class Lifetime : IHostApplicationLifetime
    {
        internal int Stops;
        internal readonly TaskCompletionSource Stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public CancellationToken ApplicationStarted => CancellationToken.None;
        public CancellationToken ApplicationStopping => CancellationToken.None;
        public CancellationToken ApplicationStopped => CancellationToken.None;
        public void StopApplication() { Interlocked.Increment(ref Stops); Stopped.TrySetResult(); }
    }
}
