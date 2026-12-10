using SATAxis.Worker.QueueProcessing;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class ExecutionQueueReadCancellationTests
{
    [Fact]
    public async Task AdministrativeCancellationWaitsForTheOperationToReleaseItsResources()
    {
        var runtime = new ControlledRuntime();
        var context = new ExecutionQueueJobContext(null!, QueuePayload.Parse("{}"), runtime);
        var released = false;
        var operation = context.RunWithCancellationControlAsync(async token =>
        {
            try { await Task.Delay(Timeout.InfiniteTimeSpan, token); return 0; }
            finally { await Task.Delay(50); released = true; }
        }, CancellationToken.None);
        runtime.Failure = new ExecutionQueueControlRequestedException("Cancelación de prueba.", true);
        var error = await Assert.ThrowsAsync<ExecutionQueueControlRequestedException>(
            () => operation.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.True(error.Cancelled);
        Assert.True(released);
        Assert.False(runtime.Token.IsCancellationRequested);
    }

    [Fact]
    public async Task PauseDoesNotAbortTheReadAndRemainsAvailableAtTheNextCheckpoint()
    {
        var runtime = new ControlledRuntime { Failure = new ExecutionQueueControlRequestedException("Pausa de prueba.", false) };
        var context = new ExecutionQueueJobContext(null!, QueuePayload.Parse("{}"), runtime);
        var finish = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken observed = default;
        var operation = context.RunWithCancellationControlAsync(token => { observed = token; return finish.Task; }, default);
        await runtime.Checked.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(operation.IsCompleted);
        Assert.False(observed.IsCancellationRequested);
        finish.SetResult(7);
        Assert.Equal(7, await operation);
        var pause = await Assert.ThrowsAsync<ExecutionQueueControlRequestedException>(() => context.EnsureCanContinueAsync(default));
        Assert.False(pause.Cancelled);
    }

    [Fact]
    public async Task ExternalCancellationStopsTheReadWithoutBeingReclassifiedAsAdministrativeControl()
    {
        var context = new ExecutionQueueJobContext(null!, QueuePayload.Parse("{}"), new ControlledRuntime());
        using var stop = new CancellationTokenSource();
        var released = false;
        var operation = context.RunWithCancellationControlAsync(async token =>
        {
            try { await Task.Delay(Timeout.InfiniteTimeSpan, token); return 0; }
            finally { released = true; }
        }, stop.Token);
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.True(released);
    }

    [Fact]
    public async Task ControlFailureStopsTheReadAndPreservesItsOriginalCause()
    {
        var failure = new InvalidOperationException("No se pudo comprobar la reserva de prueba.");
        var runtime = new ControlledRuntime { Failure = failure };
        var context = new ExecutionQueueJobContext(null!, QueuePayload.Parse("{}"), runtime);
        var released = false;
        var operation = context.RunWithCancellationControlAsync(async token =>
        {
            try { await Task.Delay(Timeout.InfiniteTimeSpan, token); return 0; }
            finally { released = true; }
        }, default);
        var observed = await Assert.ThrowsAsync<InvalidOperationException>(() => operation.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Same(failure, observed);
        Assert.True(released);
    }

    [Fact]
    public async Task CompletedAndFailedOperationsDoNotLeaveControlPollingRunning()
    {
        var runtime = new ControlledRuntime();
        var context = new ExecutionQueueJobContext(null!, QueuePayload.Parse("{}"), runtime);
        Assert.Equal(3, await context.RunWithCancellationControlAsync(_ => Task.FromResult(3), default));
        var failure = new InvalidOperationException("Error de lectura de prueba.");
        Assert.Same(failure, await Assert.ThrowsAsync<InvalidOperationException>(() =>
            context.RunWithCancellationControlAsync<int>(_ => Task.FromException<int>(failure), default)));
        await Task.Delay(1100);
        Assert.False(runtime.Checked.Task.IsCompleted);
    }

    private sealed class ControlledRuntime : IExecutionQueueJobRuntime
    {
        private Exception? _failure;
        public Exception? Failure { set => Volatile.Write(ref _failure, value); }
        public TaskCompletionSource<bool> Checked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public CancellationToken Token => CancellationToken.None;
        public Task UpdateProgressAsync(int? percent, long? current, long? total, string message,
            CancellationToken cancellationToken, string? checkpointToken = null) => Task.CompletedTask;
        public Task EnsureCanContinueAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Checked.TrySetResult(true);
            if (Volatile.Read(ref _failure) is { } failure) throw failure;
            return Task.CompletedTask;
        }
    }
}
