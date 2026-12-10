using System.Data;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Persistence;

/// <summary>ExecuteDelete omite ChangeTracker: la baja física de un vínculo también invalida la versión de su agregado.</summary>
internal static class EditableAggregateLinkDeletion
{
    public static Task<int> ExecuteAsync<TLink>(SataxisDbContext db, IReadOnlyCollection<long> ids,
        Func<CancellationToken, Task<int>> delete, CancellationToken cancellationToken) where TLink : class
    {
        if (typeof(TLink) == typeof(TechnicalRolePermission))
            return DeleteAsync<TLink, TechnicalRole>(db, ids, nameof(TechnicalRolePermission.TechnicalRoleId),
                ct => DeleteAsync<TLink, TechnicalPermission>(db, ids, nameof(TechnicalRolePermission.TechnicalPermissionId), delete, ct), cancellationToken);
        if (typeof(TLink) == typeof(TechnicalRoleComposition))
            return DeleteAsync<TLink, TechnicalRole>(db, ids, nameof(TechnicalRoleComposition.ReceivingTechnicalRoleId), delete, cancellationToken);
        if (typeof(TLink) == typeof(TechnicalRoleOperation))
            return DeleteAsync<TLink, TechnicalRole>(db, ids, nameof(TechnicalRoleOperation.TechnicalRoleId), delete, cancellationToken);
        if (typeof(TLink) == typeof(TechnicalPermissionOperation))
            return DeleteAsync<TLink, TechnicalPermission>(db, ids, nameof(TechnicalPermissionOperation.TechnicalPermissionId), delete, cancellationToken);
        if (typeof(TLink) == typeof(AgileTribeBusinessProcess))
            return DeleteAsync<TLink, AgileTribe>(db, ids, nameof(AgileTribeBusinessProcess.AgileTribeId), delete, cancellationToken);
        if (typeof(TLink) == typeof(OrganizationUnitPositionLaborRole))
            return DeleteAsync<TLink, OrganizationUnitPosition>(db, ids, nameof(OrganizationUnitPositionLaborRole.OrganizationUnitPositionId), delete, cancellationToken);
        if (typeof(TLink) == typeof(PositionLaborRole))
            return DeleteAsync<TLink, Position>(db, ids, nameof(PositionLaborRole.PositionId), delete, cancellationToken);
        if (typeof(TLink) == typeof(LaborRoleTechnicalRoleRequirement) || typeof(TLink) == typeof(LaborRoleTechnicalPermissionRequirement))
            return DeleteAsync<TLink, LaborRole>(db, ids, nameof(LaborRoleTechnicalRoleRequirement.LaborRoleId), delete, cancellationToken);
        if (typeof(TLink) == typeof(BusinessApplicationBusinessProcess)
            || typeof(TLink) == typeof(BusinessApplicationConnector))
            return DeleteAsync<TLink, BusinessApplication>(db, ids, nameof(BusinessApplicationConnector.BusinessApplicationId), delete, cancellationToken);
        return delete(cancellationToken);
    }

    private static async Task<int> DeleteAsync<TLink, TParent>(SataxisDbContext db, IReadOnlyCollection<long> ids,
        string foreignKey, Func<CancellationToken, Task<int>> delete, CancellationToken cancellationToken)
        where TLink : class where TParent : PublicEntity
    {
        if (ids.Count == 0) return 0;
        // InMemory sólo acompaña pruebas de lógica; la atomicidad de este camino se prueba con SQL Server.
        if (!db.Database.IsRelational()) return await delete(cancellationToken);
        return await SataxisEfTransaction.ExecuteAsync(db, async ct =>
        {
            var parentIds = new HashSet<long>();
            foreach (var batch in ids.Distinct().Chunk(900))
                parentIds.UnionWith(await db.Set<TLink>().AsNoTracking().IgnoreQueryFilters()
                    .Where(link => batch.Contains(EF.Property<long>(link, "Id")))
                    .Select(link => EF.Property<long>(link, foreignKey)).ToListAsync(ct));
            var parents = new List<TParent>();
            foreach (var batch in parentIds.Chunk(900))
                parents.AddRange(await db.Set<TParent>().AsNoTracking().IgnoreQueryFilters()
                    .Where(parent => batch.Contains(parent.Id)).ToListAsync(ct));
            var tracked = db.ChangeTracker.Entries<TParent>().Where(entry => parentIds.Contains(entry.Entity.Id))
                .ToDictionary(entry => entry.Entity.Id);
            foreach (var parent in parents)
                if (tracked.TryGetValue(parent.Id, out var entry)
                    && !entry.Property(value => value.RowVersion).OriginalValue.AsSpan().SequenceEqual(parent.RowVersion))
                    throw new DbUpdateConcurrencyException("El agregado cambió antes de retirar su vínculo.");
            var affected = await delete(ct);
            var now = DateTimeOffset.UtcNow;
            foreach (var parent in parents)
            {
                var changed = await db.Set<TParent>().IgnoreQueryFilters()
                    .Where(value => value.Id == parent.Id && value.RowVersion == parent.RowVersion)
                    .ExecuteUpdateAsync(update => update.SetProperty(value => value.UpdatedAt, (DateTimeOffset?)now), ct);
                if (changed != 1) throw new DbUpdateConcurrencyException("El agregado cambió al retirar su vínculo.");
                if (!tracked.TryGetValue(parent.Id, out var entry)) continue;
                var version = await db.Set<TParent>().AsNoTracking().IgnoreQueryFilters().Where(value => value.Id == parent.Id)
                    .Select(value => value.RowVersion).SingleAsync(ct);
                entry.Property(value => value.RowVersion).OriginalValue = version;
                entry.Property(value => value.RowVersion).CurrentValue = version;
                if (!entry.Property(value => value.UpdatedAt).IsModified)
                {
                    entry.Property(value => value.UpdatedAt).OriginalValue = now;
                    entry.Property(value => value.UpdatedAt).CurrentValue = now;
                }
            }
            return affected;
        }, cancellationToken, IsolationLevel.Serializable);
    }
}
