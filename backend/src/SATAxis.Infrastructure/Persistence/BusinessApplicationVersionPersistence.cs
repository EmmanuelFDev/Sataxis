using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Persistence;

/// <summary>La versión de Aplicación incluye sus relaciones editables, también al cambiarlas desde otro caso de uso.</summary>
internal static class BusinessApplicationVersionPersistence
{
    public static async Task TouchChangedParentsAsync(SataxisDbContext db, CancellationToken cancellationToken)
    {
        var ids = new HashSet<long>();
        foreach (var entry in db.ChangeTracker.Entries().Where(entry =>
                     entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted).ToArray())
        {
            if (entry.Entity is not BusinessApplicationBusinessProcess and not BusinessApplicationConnector) continue;
            var property = entry.Property(nameof(BusinessApplicationConnector.BusinessApplicationId));
            if (property.CurrentValue is long current && current > 0) ids.Add(current);
            if (entry.State != EntityState.Added && property.OriginalValue is long original && original > 0) ids.Add(original);
        }
        if (ids.Count == 0) return;
        var tracked = db.ChangeTracker.Entries<BusinessApplication>()
            .Where(entry => entry.Entity.Id > 0).ToDictionary(entry => entry.Entity.Id);
        foreach (var batch in ids.Where(id => !tracked.ContainsKey(id)).Chunk(900))
            foreach (var application in await db.BusinessApplications.IgnoreQueryFilters()
                         .Where(application => batch.Contains(application.Id)).ToListAsync(cancellationToken))
                tracked[application.Id] = db.Entry(application);
        foreach (var id in ids)
        {
            if (!tracked.TryGetValue(id, out var parent)
                || parent.State is EntityState.Added or EntityState.Deleted) continue;
            parent.Entity.UpdatedAt = DateTimeOffset.UtcNow;
            parent.Property(application => application.UpdatedAt).IsModified = true;
        }
    }
}
