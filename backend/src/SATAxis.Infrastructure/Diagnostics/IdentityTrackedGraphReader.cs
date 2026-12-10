using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Diagnostics;

internal static class IdentityTrackedGraphReader
{
    internal static IdentityTrackedGraphSample Read(SataxisDbContext db, Guid connectorId,
        long identityOrdinal, int detectionOrdinal, string phase)
    {
        var automaticDetection = db.ChangeTracker.AutoDetectChangesEnabled;
        try
        {
            // Entries dispara detección automáticamente salvo que se suspenda aquí.
            // No acceder a valores ni navegaciones: evita lazy loading y datos sensibles.
            db.ChangeTracker.AutoDetectChangesEnabled = false;
            var counts = new Dictionary<IEntityType, int[]>();
            var total = 0;
            foreach (var entry in db.ChangeTracker.Entries())
            {
                total++;
                if (!counts.TryGetValue(entry.Metadata, out var states))
                    counts.Add(entry.Metadata, states = new int[5]);
                states[(int)entry.State]++;
            }
            var types = counts.OrderByDescending(x => x.Value.Sum())
                .ThenBy(x => x.Key.Name, StringComparer.Ordinal).Take(32)
                .Select(x => new IdentityTrackedEntityType(x.Key.ClrType.Name, x.Value.Sum(),
                    x.Value[(int)EntityState.Unchanged], x.Value[(int)EntityState.Added],
                    x.Value[(int)EntityState.Modified], x.Value[(int)EntityState.Deleted],
                    x.Key.GetProperties().Count(), x.Key.GetForeignKeys().Count(),
                    x.Key.GetNavigations().Count(n => !n.IsCollection),
                    x.Key.GetNavigations().Count(n => n.IsCollection) + x.Key.GetSkipNavigations().Count()))
                .ToArray();
            return new(connectorId, identityOrdinal, detectionOrdinal, phase, total,
                Math.Max(0, counts.Count - types.Length), types);
        }
        finally { db.ChangeTracker.AutoDetectChangesEnabled = automaticDetection; }
    }
}
