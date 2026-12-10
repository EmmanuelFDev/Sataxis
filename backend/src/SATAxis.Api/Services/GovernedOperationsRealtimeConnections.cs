using System.Collections.Concurrent;
using SATAxis.Application.Abstractions;

namespace SATAxis.Api.Services;

public sealed class GovernedOperationsRealtimeConnections
{
    private readonly ConcurrentDictionary<string, Connection> _connections = new(StringComparer.Ordinal);
    internal IReadOnlyCollection<Connection> Snapshot() => _connections.Values.ToArray();

    internal void Add(string id, ICurrentSysUserService actor) => _connections.TryAdd(id, new(id, actor));
    internal void Remove(string id) => _connections.TryRemove(id, out _);

    internal sealed class Connection(string id, ICurrentSysUserService actor)
    {
        private long _cursor;
        private readonly SemaphoreSlim _send = new(1, 1);
        internal string Id { get; } = id;
        internal ICurrentSysUserService Actor { get; } = actor;
        internal Guid StreamId { get; } = Guid.NewGuid();
        internal async Task SendAsync(Func<long, Task> publish, CancellationToken ct)
        {
            await _send.WaitAsync(ct);
            try { await publish(++_cursor); }
            finally { _send.Release(); }
        }
    }
}
