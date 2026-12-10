using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Diagnostics;

namespace SATAxis.Infrastructure.Services;

/// <summary>Libera sólo evidencia nueva de esta captura después de un guardado confirmado.</summary>
internal sealed class ConnectorObservationTrackingScope : IDisposable
{
    private readonly SataxisDbContext _db;
    private readonly long _runId;
    private readonly Guid _connectorId;
    private readonly Dictionary<object, EntityEntry> _owned = new(ReferenceEqualityComparer.Instance);
    private readonly List<EntityEntry> _saving = [];
    private readonly HashSet<object> _persisted = new(ReferenceEqualityComparer.Instance);

    internal ConnectorObservationTrackingScope(SataxisDbContext db, long runId, Guid connectorId)
    {
        _db = db;
        _runId = runId;
        _connectorId = connectorId;
        db.ChangeTracker.Tracked += Tracked;
        db.SavingChanges += Saving;
        db.SavedChanges += Saved;
    }

    private bool HasTransaction => _db.Database.CurrentTransaction is not null
        || System.Transactions.Transaction.Current is not null;

    private void Tracked(object? sender, EntityTrackedEventArgs args)
    {
        if (args.FromQuery || args.Entry.State != EntityState.Added) return;
        var runId = args.Entry.Entity switch
        {
            DetectedTechnicalAccess access => access.ConnectorRunId,
            DetectedAccount account => account.ConnectorRunId,
            DetectedIdentity identity => identity.ConnectorRunId,
            _ => (long?)null
        };
        if (runId == _runId) _owned.TryAdd(args.Entry.Entity, args.Entry);
    }

    private void Saving(object? sender, SavingChangesEventArgs args)
    {
        _saving.Clear();
        // No asumir commit de una transacción del llamador ni aceptación manual de cambios.
        if (HasTransaction || !_db.ChangeTracker.AutoDetectChangesEnabled) return;
        foreach (var entry in _owned.Values)
            if (entry.State is EntityState.Added or EntityState.Modified) _saving.Add(entry);
    }

    private void Saved(object? sender, SavedChangesEventArgs args)
    {
        if (HasTransaction) return;
        foreach (var entry in _saving)
            if (entry.State == EntityState.Unchanged) _persisted.Add(entry.Entity);
        _saving.Clear();
    }

    internal int ReleasePersisted()
    {
        if (_persisted.Count == 0 || HasTransaction || !_db.ChangeTracker.AutoDetectChangesEnabled) return 0;
        using var timing = CertificationPerformanceSession.Measure("captura.observaciones.liberarseguimiento", _connectorId);
        var released = 0;
        foreach (var entity in _persisted)
        {
            var entry = _owned[entity];
            // Detectar sólo esta observación: una edición posterior al guardado no puede perderse.
            entry.DetectChanges();
            if (entry.State == EntityState.Unchanged)
            {
                entry.State = EntityState.Detached;
                _owned.Remove(entity);
                released++;
            }
            else if (entry.State == EntityState.Detached) _owned.Remove(entity);
        }
        _persisted.Clear();
        timing?.Complete(released);
        return released;
    }

    public void Dispose()
    {
        _db.ChangeTracker.Tracked -= Tracked;
        _db.SavingChanges -= Saving;
        _db.SavedChanges -= Saved;
        // Un fallo o cancelación conserva las entidades y los cambios pendientes del contexto.
    }
}
