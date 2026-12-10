using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Infrastructure.Persistence;

/// <summary>La versión de cada modelo incluye sus vínculos editables.</summary>
internal static class EditableModelVersionPersistence
{
    public static async Task TouchChangedParentsAsync(SataxisDbContext db, CancellationToken cancellationToken)
    {
        // Entries detecta cambios en todo el grafo. Capturarlo una vez evita repetir
        // ese trabajo por cada familia; actualizar padres no modifica los vínculos.
        var entries = db.ChangeTracker.Entries().ToArray();
        var changes = entries.Where(entry => entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            .ToLookup(entry => entry.Entity.GetType());
        await TouchAsync<TechnicalConnection>(db, entries, changes[typeof(TechnicalConnectionParameter)], nameof(TechnicalConnectionParameter.TechnicalConnectionId), cancellationToken);
        await TouchAsync<Connector>(db, entries, changes[typeof(ConnectorOperationConfiguration)], nameof(ConnectorOperationConfiguration.ConnectorId), cancellationToken);
        await TouchAsync<AgileTribe>(db, entries, changes[typeof(AgileTribeBusinessProcess)], nameof(AgileTribeBusinessProcess.AgileTribeId), cancellationToken);
        await TouchAsync<TechnicalRole>(db, entries, changes[typeof(TechnicalRolePermission)], nameof(TechnicalRolePermission.TechnicalRoleId), cancellationToken);
        await TouchAsync<TechnicalPermission>(db, entries, changes[typeof(TechnicalRolePermission)], nameof(TechnicalRolePermission.TechnicalPermissionId), cancellationToken);
        await TouchAsync<TechnicalRole>(db, entries, changes[typeof(TechnicalRoleComposition)], nameof(TechnicalRoleComposition.ReceivingTechnicalRoleId), cancellationToken);
        await TouchAsync<TechnicalRole>(db, entries, changes[typeof(TechnicalRoleOperation)], nameof(TechnicalRoleOperation.TechnicalRoleId), cancellationToken);
        await TouchAsync<TechnicalPermission>(db, entries, changes[typeof(TechnicalPermissionOperation)], nameof(TechnicalPermissionOperation.TechnicalPermissionId), cancellationToken);
        var resourceIds = entries.Where(entry => entry.Entity is TechnicalAccessResource
                && (entry.State == EntityState.Deleted
                    || entry.State == EntityState.Modified && entry.Properties.Any(property => property.IsModified
                        && property.Metadata.Name != nameof(TechnicalAccessResource.RowVersion)
                        && !TechnicalAccessResourceIdentityPersistence.IsObservationMetadata(property.Metadata.Name))))
            .Select(entry => ((TechnicalAccessResource)entry.Entity).Id).ToArray();
        foreach (var batch in resourceIds.Chunk(900))
        {
            foreach (var role in await db.TechnicalRoles.IgnoreQueryFilters()
                         .Where(value => value.TechnicalAccessResourceId.HasValue && batch.Contains(value.TechnicalAccessResourceId.Value)).ToListAsync(cancellationToken))
                TouchParent(db, role);
            foreach (var permission in await db.TechnicalPermissions.IgnoreQueryFilters()
                         .Where(value => batch.Contains(value.TechnicalAccessResourceId)).ToListAsync(cancellationToken))
                TouchParent(db, permission);
        }
        await TouchAsync<OrganizationUnitPosition>(db, entries, changes[typeof(OrganizationUnitPositionLaborRole)], nameof(OrganizationUnitPositionLaborRole.OrganizationUnitPositionId), cancellationToken);
        await TouchAsync<Position>(db, entries, changes[typeof(PositionLaborRole)], nameof(PositionLaborRole.PositionId), cancellationToken);
        await TouchAsync<LaborRole>(db, entries, changes[typeof(LaborRoleTechnicalRoleRequirement)], nameof(LaborRoleTechnicalRoleRequirement.LaborRoleId), cancellationToken);
        await TouchAsync<LaborRole>(db, entries, changes[typeof(LaborRoleTechnicalPermissionRequirement)], nameof(LaborRoleTechnicalPermissionRequirement.LaborRoleId), cancellationToken);
    }

    private static async Task TouchAsync<TParent>(SataxisDbContext db, IReadOnlyList<EntityEntry> entries,
        IEnumerable<EntityEntry> changedLinks, string foreignKey, CancellationToken cancellationToken)
        where TParent : SATAxis.Domain.Common.PublicEntity
    {
        var ids = new HashSet<long>();
        foreach (var entry in changedLinks)
        {
            var property = entry.Property(foreignKey);
            if (property.CurrentValue is long current && current > 0) ids.Add(current);
            if (entry.State != EntityState.Added && property.OriginalValue is long original && original > 0) ids.Add(original);
        }
        if (ids.Count == 0) return;
        var tracked = entries.Where(entry => entry.Entity is TParent parent && parent.Id > 0)
            .ToDictionary(entry => ((TParent)entry.Entity).Id);
        foreach (var batch in ids.Where(id => !tracked.ContainsKey(id)).Chunk(900))
            foreach (var application in await db.Set<TParent>().IgnoreQueryFilters()
                         .Where(application => batch.Contains(application.Id)).ToListAsync(cancellationToken))
                tracked[application.Id] = db.Entry(application);
        foreach (var id in ids)
        {
            if (!tracked.TryGetValue(id, out var parent)
                || parent.State is EntityState.Added or EntityState.Deleted) continue;
            TouchParent(db, (TParent)parent.Entity);
        }
    }

    private static void TouchParent<TParent>(SataxisDbContext db, TParent parent) where TParent : SATAxis.Domain.Common.PublicEntity
    {
        var entry = db.Entry(parent);
        if (entry.State is EntityState.Added or EntityState.Deleted) return;
        parent.UpdatedAt = DateTimeOffset.UtcNow;
        entry.Property(value => value.UpdatedAt).IsModified = true;
    }
}
