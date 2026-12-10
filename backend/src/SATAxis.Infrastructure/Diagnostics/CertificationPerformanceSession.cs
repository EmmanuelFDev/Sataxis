using System.Reflection;

namespace SATAxis.Infrastructure.Diagnostics;

// Sólo memoria: medir dentro de una transacción nunca consulta ni escribe en SQL,
// publica progreso o espera un logger. El informe se guarda fuera del negocio.
internal sealed class CertificationPerformanceSession : IDisposable
{
    private const int MaximumMeasurements = 512;
    private static readonly AsyncLocal<CertificationPerformanceSession?> Current = new();
    private readonly CertificationPerformanceSession? _previous;
    private readonly TimeProvider _clock;
    private readonly object _gate = new();
    private readonly Dictionary<(string Phase, Guid? ConnectorId), CertificationPerformanceMeasurement> _measurements = new();
    private readonly Dictionary<Guid, long> _identityScopeCounts = new();
    private readonly List<IdentityTrackedGraphSample> _identityGraphSamples = [];
    private int _reservedIdentityGraphSamples;
    private int _droppedIdentityGraphSamples;
    private readonly Guid _campaignId;
    private readonly Guid? _queueItemId;
    private readonly DateTimeOffset _startedAt;
    private readonly long _started;
    private Measurement? _stage;
    private int _droppedMeasurements;
    private bool _finished;

    internal CertificationPerformanceSession(Guid campaignId, Guid? queueItemId, TimeProvider? clock = null)
    {
        _clock = clock ?? TimeProvider.System;
        _campaignId = campaignId;
        _queueItemId = queueItemId;
        _startedAt = _clock.GetUtcNow();
        _started = _clock.GetTimestamp();
        _previous = Current.Value;
        Current.Value = this;
    }

    internal static bool IsActive => Current.Value is { _finished: false };

    internal static Measurement? Measure(string phase, Guid? connectorId = null)
        => Current.Value is { _finished: false } session ? new Measurement(session, phase, connectorId) : null;

    internal static Measurement? MeasureIdentityDetection(string phase, Guid connectorId)
        => Current.Value is { _finished: false } session
            ? new Measurement(session, "identidad.persistencia.deteccion." + phase, connectorId)
                { AggregatePhase = "identidad.persistencia.deteccion" }
            : null;

    internal static long NextIdentityScopeOrdinal(Guid connectorId)
    {
        if (Current.Value is not { _finished: false } session) return 0;
        lock (session._gate)
        {
            if (!session._identityScopeCounts.TryGetValue(connectorId, out var previous)
                && session._identityScopeCounts.Count >= MaximumMeasurements)
            {
                session._droppedIdentityGraphSamples++;
                return 0;
            }
            return session._identityScopeCounts[connectorId] = previous + 1;
        }
    }

    internal static bool TryReserveIdentityGraphSample()
    {
        if (Current.Value is not { _finished: false } session) return false;
        lock (session._gate)
        {
            if (session._reservedIdentityGraphSamples >= 256)
            {
                session._droppedIdentityGraphSamples++;
                return false;
            }
            session._reservedIdentityGraphSamples++;
            return true;
        }
    }

    internal static void RecordIdentityGraph(IdentityTrackedGraphSample sample)
    {
        if (Current.Value is not { _finished: false } session) return;
        lock (session._gate) session._identityGraphSamples.Add(sample);
    }

    internal static async Task<T> MeasureAsync<T>(string phase, Guid? connectorId, Func<Task<T>> action)
    {
        using var measurement = Measure(phase, connectorId);
        var result = await action();
        measurement?.Complete();
        return result;
    }

    internal void StartStage(string phase)
    {
        _stage?.Complete();
        _stage?.Dispose();
        _stage = new Measurement(this, phase, null);
    }

    internal CertificationPerformanceReport Finish(Guid runId, string outcome)
    {
        if (outcome == "Completada") _stage?.Complete();
        _stage?.Dispose();
        _stage = null;
        lock (_gate)
        {
            _finished = true;
            var assembly = typeof(CertificationPerformanceSession).Assembly;
            return new(1, _campaignId, runId, _queueItemId, outcome,
                assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                    ?? assembly.GetName().Version?.ToString() ?? string.Empty,
                assembly.ManifestModule.ModuleVersionId, _startedAt, _clock.GetUtcNow(),
                _clock.GetElapsedTime(_started).TotalMilliseconds, _droppedMeasurements,
                _measurements.Values.OrderBy(x => x.StartedAtUtc).ThenBy(x => x.Phase, StringComparer.Ordinal).ToArray())
            {
                IdentityGraphSamples = _identityGraphSamples.ToArray(),
                DroppedIdentityGraphSamples = _droppedIdentityGraphSamples
            };
        }
    }

    private void Record(Measurement measurement, bool completed, long items)
    {
        var elapsed = _clock.GetElapsedTime(measurement.Started).TotalMilliseconds;
        var finishedAt = _clock.GetUtcNow();
        lock (_gate)
        {
            if (_finished) return;
            // Si se alcanza el límite, priorizar el agregado histórico sobre el detalle nuevo.
            if (measurement.AggregatePhase is { } aggregate) RecordPhase(aggregate);
            RecordPhase(measurement.Phase);
        }

        void RecordPhase(string phase)
        {
            var key = (phase, measurement.ConnectorId);
            if (_measurements.TryGetValue(key, out var previous))
            {
                _measurements[key] = previous with
                {
                    Invocations = previous.Invocations + 1,
                    InterruptedInvocations = previous.InterruptedInvocations + (completed ? 0 : 1),
                    Items = previous.Items + items,
                    ElapsedMilliseconds = previous.ElapsedMilliseconds + elapsed,
                    MaximumMilliseconds = Math.Max(previous.MaximumMilliseconds, elapsed),
                    StartedAtUtc = previous.StartedAtUtc <= measurement.StartedAt ? previous.StartedAtUtc : measurement.StartedAt,
                    FinishedAtUtc = previous.FinishedAtUtc >= finishedAt ? previous.FinishedAtUtc : finishedAt
                };
            }
            else if (_measurements.Count < MaximumMeasurements)
            {
                _measurements.Add(key, new(phase, measurement.ConnectorId, 1,
                    completed ? 0 : 1, items, elapsed, elapsed, measurement.StartedAt, finishedAt));
            }
            else
            {
                _droppedMeasurements++;
            }
        }
    }

    public void Dispose()
    {
        _stage?.Dispose();
        _stage = null;
        _finished = true;
        Current.Value = _previous;
    }

    internal sealed class Measurement : IDisposable
    {
        private readonly CertificationPerformanceSession _owner;
        private bool _completed;
        private long _items;
        private int _disposed;
        internal string Phase { get; }
        internal Guid? ConnectorId { get; }
        internal DateTimeOffset StartedAt { get; }
        internal long Started { get; }
        internal string? AggregatePhase { get; init; }

        internal Measurement(CertificationPerformanceSession owner, string phase, Guid? connectorId)
        {
            _owner = owner;
            Phase = phase;
            ConnectorId = connectorId;
            StartedAt = owner._clock.GetUtcNow();
            Started = owner._clock.GetTimestamp();
        }

        internal void Complete(long items = 0)
        {
            _items = items;
            _completed = true;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
                _owner.Record(this, _completed, _items);
        }
    }
}
