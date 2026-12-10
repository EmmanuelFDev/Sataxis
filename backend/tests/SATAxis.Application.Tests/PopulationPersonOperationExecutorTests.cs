using Microsoft.Extensions.DependencyInjection;
using SATAxis.Application.Abstractions;
using SATAxis.Worker.QueueProcessing;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class PopulationPersonOperationExecutorTests
{
    [Fact]
    public async Task ConcurrencyBeforePlatformRetriesOnceWithANewDependencyScope()
    {
        var services = new ServiceCollection();
        services.AddScoped<ScopedMarker>();
        using var provider = services.BuildServiceProvider();
        var executor = new PopulationPersonOperationExecutor(
            provider.GetRequiredService<IServiceScopeFactory>());
        var scopeIds = new List<Guid>();

        var execution = await executor.ExecuteAsync(
            (attemptServices, _) =>
            {
                scopeIds.Add(attemptServices.GetRequiredService<ScopedMarker>().Id);
                if (scopeIds.Count == 1)
                {
                    throw CreateConcurrencyFailure("Conflicto transitorio controlado.");
                }

                return Task.FromResult("completado");
            },
            CancellationToken.None);

        Assert.Equal("completado", execution.Result);
        Assert.Single(execution.ConcurrencyConflicts);
        Assert.Equal(2, scopeIds.Count);
        Assert.NotEqual(scopeIds[0], scopeIds[1]);
    }

    [Fact]
    public async Task PersistentConcurrencyStopsAfterOneInternalRetryAndKeepsBothDiagnostics()
    {
        var services = new ServiceCollection();
        services.AddScoped<ScopedMarker>();
        using var provider = services.BuildServiceProvider();
        var executor = new PopulationPersonOperationExecutor(
            provider.GetRequiredService<IServiceScopeFactory>());
        var scopeIds = new List<Guid>();

        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => executor.ExecuteAsync<string>(
            (attemptServices, _) =>
            {
                scopeIds.Add(attemptServices.GetRequiredService<ScopedMarker>().Id);
                throw CreateConcurrencyFailure("Conflicto persistente controlado.");
            },
            CancellationToken.None));

        Assert.Equal(2, scopeIds.Count);
        Assert.NotEqual(scopeIds[0], scopeIds[1]);
        Assert.Equal(2, PopulationPersonOperationExecutor.ReadConcurrencyAttempts(failure).Count);
    }

    private static InvalidOperationException CreateConcurrencyFailure(
        string message
    )
    {
        var exception = new InvalidOperationException(message);
        PersistenceConcurrencyDiagnostic.Attach(
            exception,
            new PersistenceConcurrencyDiagnostic([]));
        return exception;
    }

    private sealed class ScopedMarker
    {
        public Guid Id { get; } = Guid.NewGuid();
    }
}
