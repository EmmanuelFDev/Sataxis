using SATAxis.Infrastructure.Data;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace SATAxis.Infrastructure.Diagnostics;

// Acota el desglose al contexto que persiste esta identidad. Sólo memoria;
// no detecta cambios, no consulta SQL y no publica progreso dentro de la transacción.
internal sealed class IdentityPersistencePerformanceScope : IDisposable
{
    private static readonly AsyncLocal<IdentityPersistencePerformanceScope?> Current = new();
    private readonly IdentityPersistencePerformanceScope? _previous;
    private readonly SataxisDbContext _db;
    private readonly Guid _connectorId;
    private readonly long _identityOrdinal;
    private int _detectionOrdinal;
    private string? _phase;
    private bool _disposed;
    private CertificationPerformanceSession.Measurement? _detection;

    private IdentityPersistencePerformanceScope(SataxisDbContext db, Guid connectorId)
    {
        _db = db;
        _connectorId = connectorId;
        _identityOrdinal = CertificationPerformanceSession.NextIdentityScopeOrdinal(connectorId);
        _previous = Current.Value;
        Current.Value = this;
        db.ChangeTracker.DetectingAllChanges += Detecting;
        db.ChangeTracker.DetectedAllChanges += Detected;
    }

    internal static IdentityPersistencePerformanceScope? Begin(SataxisDbContext db, Guid connectorId)
        => CertificationPerformanceSession.IsActive ? new(db, connectorId) : null;

    internal static PhaseMeasurement? Measure(SataxisDbContext db, string phase)
        => Current.Value is { _disposed: false } scope && ReferenceEquals(scope._db, db)
            && CertificationPerformanceSession.IsActive
            ? new PhaseMeasurement(scope, phase)
            : null;

    private void Detecting(object? sender, DetectChangesEventArgs args)
    {
        if (!ReferenceEquals(Current.Value, this)) return;
        _detection?.Dispose();
        _detectionOrdinal++;
        var phase = _phase ?? "sinclasificar";
        if ((_identityOrdinal == 1 || _identityOrdinal > 0 && _identityOrdinal % 64 == 0)
            && CertificationPerformanceSession.TryReserveIdentityGraphSample())
        {
            using var graph = CertificationPerformanceSession.Measure("identidad.persistencia.grafo.muestreo", _connectorId);
            var sample = IdentityTrackedGraphReader.Read(_db, _connectorId, _identityOrdinal, _detectionOrdinal, phase);
            CertificationPerformanceSession.RecordIdentityGraph(sample);
            graph?.Complete(sample.TrackedEntities);
        }
        // El cronómetro excluye el muestreo; total y desglose usan exactamente el mismo intervalo.
        _detection = CertificationPerformanceSession.MeasureIdentityDetection(phase, _connectorId);
    }

    private void Detected(object? sender, DetectedChangesEventArgs args)
    {
        if (!ReferenceEquals(Current.Value, this)) return;
        _detection?.Complete();
        _detection?.Dispose();
        _detection = null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _db.ChangeTracker.DetectingAllChanges -= Detecting;
        _db.ChangeTracker.DetectedAllChanges -= Detected;
        _detection?.Dispose();
        Current.Value = _previous;
    }

    // Detalle privado del alcance: clasifica detecciones síncronas y asíncronas anidadas.
    internal sealed class PhaseMeasurement : IDisposable
    {
        private readonly IdentityPersistencePerformanceScope _scope;
        private readonly string? _previousPhase;
        private readonly CertificationPerformanceSession.Measurement? _measurement;
        private bool _disposed;

        internal PhaseMeasurement(IdentityPersistencePerformanceScope scope, string phase)
        {
            _scope = scope;
            _previousPhase = scope._phase;
            scope._phase = phase;
            _measurement = CertificationPerformanceSession.Measure("identidad.persistencia." + phase, scope._connectorId);
        }

        internal void Complete(long items = 0) => _measurement?.Complete(items);

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _measurement?.Dispose();
            _scope._phase = _previousPhase;
        }
    }
}
