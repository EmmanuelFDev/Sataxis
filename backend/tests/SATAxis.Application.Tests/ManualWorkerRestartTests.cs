using SATAxis.Worker;

namespace SATAxis.Application.Tests;

public sealed class ManualWorkerRestartTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MissingOrCancelledAuthorizationNeverRestartsAStoppedProcess(bool cancelledCommand)
    {
        using var authorization = new MemoryStream(cancelledCommand ? [0] : []);
        using var confirmation = new MemoryStream();
        var called = 0;
        var completed = await ManualWorkerRestart.CompleteRequestedRestartAsync(authorization, confirmation,
            _ => { called++; return Task.CompletedTask; }, _ => { called++; return Task.CompletedTask; }, CancellationToken.None);
        Assert.False(completed);
        Assert.Equal(0, called);
        Assert.Equal(new byte[] { 1 }, confirmation.ToArray());
    }

    [Fact]
    public async Task AnExplicitManualRequestWaitsForTheOriginalProcessAndStartsOnlyOnce()
    {
        using var authorization = new MemoryStream([1]);
        using var confirmation = new MemoryStream();
        var parentExit = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var starts = 0;
        var pending = ManualWorkerRestart.CompleteRequestedRestartAsync(authorization, confirmation,
            ct => parentExit.Task.WaitAsync(ct), _ => { starts++; return Task.CompletedTask; }, CancellationToken.None);
        Assert.Equal(0, starts);
        Assert.False(pending.IsCompleted);
        Assert.Equal(new byte[] { 1, 2 }, confirmation.ToArray());
        parentExit.SetResult();
        Assert.True(await pending);
        Assert.Equal(1, starts);
    }

    [Fact]
    public async Task CancellationDoesNotKillTheParentOrStartTheService()
    {
        using var authorization = new MemoryStream([1]);
        using var confirmation = new MemoryStream();
        using var stop = new CancellationTokenSource();
        var parentExit = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var starts = 0;
        var pending = ManualWorkerRestart.CompleteRequestedRestartAsync(authorization, confirmation,
            ct => parentExit.Task.WaitAsync(ct), _ => { starts++; return Task.CompletedTask; }, stop.Token);
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.False(parentExit.Task.IsCompleted);
        Assert.Equal(0, starts);
    }

    [Fact]
    public async Task FailedManualStartIsReportedWithoutAnAutomaticRestartLoop()
    {
        using var authorization = new MemoryStream([1]);
        using var confirmation = new MemoryStream();
        var starts = 0;
        await Assert.ThrowsAsync<InvalidOperationException>(() => ManualWorkerRestart.CompleteRequestedRestartAsync(
            authorization, confirmation, _ => Task.CompletedTask,
            _ => { starts++; throw new InvalidOperationException("Windows rechazó el inicio."); }, CancellationToken.None));
        Assert.Equal(1, starts);
    }
}
