using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Application.Abstractions;
using SATAxis.Infrastructure;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker;

namespace SATAxis.Application.Tests;

public sealed class WorkerStartupResilienceTests
{
    [Fact]
    public async Task LongDatabaseOutageKeepsWaitingWithoutExhaustingWorkAttempts()
    {
        var attempts = 0;
        var elapsed = TimeSpan.Zero;
        var delays = new List<TimeSpan>();
        await WorkerStartupReadiness.WaitAsync(_ =>
        {
            if (++attempts <= 120)
                throw new SataxisExecutionException("SQL_CONNECTION_UNAVAILABLE", "SQL no está disponible.", true);
            return Task.CompletedTask;
        }, new ExecutionFailureClassifier(), NullLogger.Instance, CancellationToken.None,
        delayAsync: (delay, _) => { elapsed += delay; delays.Add(delay); return Task.CompletedTask; });

        Assert.Equal(121, attempts);
        Assert.True(elapsed > TimeSpan.FromSeconds(900));
        Assert.Equal(TimeSpan.FromSeconds(5), delays[0]);
        Assert.Equal(TimeSpan.FromSeconds(60), delays[^1]);
        Assert.All(delays, delay => Assert.InRange(delay.TotalSeconds, 5, 60));
    }

    [Fact]
    public async Task PerAttemptDeadlineCancelsTheProbeAndThenAllowsRecovery()
    {
        var attempts = 0;
        var cancelled = false;
        await WorkerStartupReadiness.WaitAsync(async ct =>
        {
            if (++attempts != 1) return;
            try { await Task.Delay(Timeout.InfiniteTimeSpan, ct); }
            finally { cancelled = ct.IsCancellationRequested; }
        }, new ExecutionFailureClassifier(), NullLogger.Instance, CancellationToken.None,
        attemptTimeout: TimeSpan.FromMilliseconds(25), delayAsync: (_, _) => Task.CompletedTask);
        Assert.True(cancelled);
        Assert.Equal(2, attempts);
    }

    [Fact]
    public async Task ManualStopCancelsTheWaitWithoutStartingAnotherAttempt()
    {
        using var stop = new CancellationTokenSource();
        var attempts = 0;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => WorkerStartupReadiness.WaitAsync(_ =>
        {
            attempts++;
            throw new SataxisExecutionException("SQL_CONNECTION_UNAVAILABLE", "SQL no está disponible.", true);
        }, new ExecutionFailureClassifier(), NullLogger.Instance, stop.Token,
        delayAsync: (_, ct) => { stop.Cancel(); return Task.Delay(Timeout.InfiniteTimeSpan, ct); }));
        Assert.Equal(1, attempts);
    }

    [Fact]
    public async Task InvalidRuntimeContractDoesNotRetryAuthenticationOrConsumeWork()
    {
        var attempts = 0;
        var waits = 0;
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => WorkerStartupReadiness.WaitAsync(_ =>
        {
            attempts++;
            throw new SataxisExecutionException("SQL_RUNTIME_LOGIN_INVALID", "La credencial fue rechazada.", false);
        }, new ExecutionFailureClassifier(), NullLogger.Instance, CancellationToken.None,
        delayAsync: (_, _) => { waits++; return Task.CompletedTask; }));
        Assert.Contains("SQL_RUNTIME_LOGIN_INVALID", failure.Message);
        Assert.Equal(1, attempts);
        Assert.Equal(0, waits);
    }

    [Fact]
    public void BuildingTheHostDoesNotResolveTheProtectedDatabaseConnection()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:DefaultConnection"] = "cadena inválida deliberada"
        }).Build();
        var services = new ServiceCollection().AddLogging();
        services.AddSataxisDatabaseLifecycle(configuration);
        using var provider = services.BuildServiceProvider();
        // Recién al pedir un contexto debe fallar el contrato de la conexión.
        Assert.Throws<ArgumentException>(() => provider.GetRequiredService<SataxisDbContext>());
    }

    [Theory]
    [InlineData(921, null, true)]
    [InlineData(922, null, true)]
    [InlineData(927, null, true)]
    [InlineData(53, null, true)]
    [InlineData(11001, null, true)]
    [InlineData(4060, null, true)]
    [InlineData(4060, "RECOVERING", true)]
    [InlineData(4060, "RESTORING", true)]
    [InlineData(4060, "ONLINE", false)]
    [InlineData(4060, "OFFLINE", false)]
    [InlineData(4060, "SUSPECT", false)]
    [InlineData(4060, "RECOVERY_PENDING", false)]
    [InlineData(18456, null, false)]
    [InlineData(926, null, false)]
    [InlineData(229, null, false)]
    [InlineData(208, null, false)]
    public void RuntimeAvailabilityDoesNotConfuseRecoveryWithPermanentFailures(int number, string? state, bool expected)
        => Assert.Equal(expected, RuntimeDatabaseReadinessService.CanWaitForDatabase([number], state));

    [Fact]
    public void DatabaseLoginFailureNeedsStateEvidenceButCannotHideAnExplicitPermanentCause()
    {
        Assert.True(RuntimeDatabaseReadinessService.CanWaitForDatabase([4060, 18456]));
        Assert.False(RuntimeDatabaseReadinessService.CanWaitForDatabase([4060, 18456], "ONLINE"));
        Assert.False(RuntimeDatabaseReadinessService.CanWaitForDatabase([4060, 229]));
        Assert.False(RuntimeDatabaseReadinessService.CanWaitForDatabase([921, 926]));
    }

    [Fact]
    public async Task RecoveryThatFinishesBeforeTheStateReadStillRetriesTheWholeContract()
    {
        var checks = 0;
        Assert.True(await RuntimeDatabaseReadinessService.ConfirmAvailabilityAfterStateAsync([4060], "ONLINE",
            () => { checks++; return Task.CompletedTask; }));
        Assert.Equal(1, checks);
    }

    [Fact]
    public async Task OnlineStateCannotHideAnAccessFailureOrMakeASuspectDatabaseReady()
    {
        var denied = new SataxisExecutionException("SQL_RUNTIME_LOGIN_INVALID", "No tiene acceso a la base.", false);
        var actual = await Assert.ThrowsAsync<SataxisExecutionException>(() =>
            RuntimeDatabaseReadinessService.ConfirmAvailabilityAfterStateAsync([4060], "ONLINE", () => throw denied));
        Assert.Same(denied, actual);
        Assert.False(await RuntimeDatabaseReadinessService.ConfirmAvailabilityAfterStateAsync([4060], "SUSPECT",
            () => throw new InvalidOperationException("No se debe probar acceso a una base SUSPECT.")));
    }
}
