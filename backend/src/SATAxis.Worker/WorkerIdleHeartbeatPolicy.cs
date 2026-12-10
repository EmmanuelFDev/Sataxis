namespace SATAxis.Worker;

public sealed class WorkerIdleHeartbeatPolicy
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(20);
    private DateTimeOffset? _lastPublishedAt;
    private string? _lastStatus;
    private int _lastThreads;
    private long _lastConfigVersion;

    public bool ShouldPublish(string status, int threads, long configVersion, DateTimeOffset now)
    {
        return !_lastPublishedAt.HasValue
            || !string.Equals(_lastStatus, status, StringComparison.Ordinal)
            || _lastThreads != threads
            || _lastConfigVersion != configVersion
            || now < _lastPublishedAt.Value
            || now - _lastPublishedAt.Value >= Interval;
    }

    public void MarkPublished(string status, int threads, long configVersion, DateTimeOffset now)
    {
        _lastStatus = status;
        _lastThreads = threads;
        _lastConfigVersion = configVersion;
        _lastPublishedAt = now;
    }

    public void Reset() => _lastPublishedAt = null;
}
