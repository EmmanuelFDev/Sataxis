using System.Collections.Concurrent;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Auth;

namespace SATAxis.Api.Services;

public sealed class ExecutionQueueRealtimeSubscribers
{
    private readonly ConcurrentDictionary<string, ICurrentSysUserService> _connections = new();

    public bool HasSubscribers => !_connections.IsEmpty;

    public void Add(string connectionId, ICurrentSysUserService actor) => _connections.TryAdd(connectionId, actor);

    internal async Task<ExecutionQueueRealtimeAudience> ReadAudienceAsync(IResourcePermissionEvaluator permissions, CancellationToken ct)
    {
        var jobs = new List<string>();
        var metrics = new List<string>();
        var logs = new List<string>();
        var settings = new List<string>();
        foreach (var session in _connections.GroupBy(connection => (connection.Value.SysUserPublicId,
            connection.Value.DirectoryAuthorizationSessionId, connection.Value.DirectoryAuthorizationRevision)))
        {
            var keys = await permissions.ReadForSessionAsync(session.First().Value, ct);
            if (!keys.Contains(WorkerPermissions.Read, StringComparer.Ordinal)) continue;

            var connections = session.Select(connection => connection.Key).ToArray();
            jobs.AddRange(connections);
            if (keys.Contains(WorkerPermissions.ReadMetrics, StringComparer.Ordinal)) metrics.AddRange(connections);
            if (keys.Contains(WorkerPermissions.ReadLogs, StringComparer.Ordinal)) logs.AddRange(connections);
            if (keys.Contains(WorkerPermissions.ReadSettings, StringComparer.Ordinal)) settings.AddRange(connections);
        }
        return new(jobs, metrics, logs, settings);
    }

    public void Remove(string connectionId) => _connections.TryRemove(connectionId, out _);
}

internal sealed record ExecutionQueueRealtimeAudience(IReadOnlyList<string> Jobs, IReadOnlyList<string> Metrics,
    IReadOnlyList<string> Logs, IReadOnlyList<string> Settings);
