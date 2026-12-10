namespace SATAxis.Worker;

internal sealed class WorkerFailureState
{
    private int _failed;
    internal bool Failed => Volatile.Read(ref _failed) != 0;
    internal void MarkFailure() => Interlocked.Exchange(ref _failed, 1);
}
