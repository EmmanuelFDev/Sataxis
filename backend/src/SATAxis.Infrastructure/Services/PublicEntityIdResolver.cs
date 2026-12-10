using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Common;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Services;

internal static class PublicEntityIdResolver
{
    public static Task<long?> ResolveHistoricalCampaignIdAsync(
        SataxisDbContext db,
        Guid? publicId,
        CancellationToken cancellationToken
    )
    {
        if (!publicId.HasValue || publicId.Value == Guid.Empty)
        {
            return Task.FromResult<long?>(null);
        }
        // La campaña es el origen histórico; su baja no elimina el hallazgo ni la evidencia.
        return db.CertificationCampaigns.AsNoTracking().IgnoreQueryFilters()
            .Where(campaign => campaign.PublicId == publicId.Value)
            .Select(campaign => (long?)campaign.Id)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public static Task<long?> ResolveIdAsync<TEntity>(
        SataxisDbContext db,
        Guid? publicId,
        CancellationToken cancellationToken
    )
        where TEntity : PublicEntity
    {
        if (!publicId.HasValue || publicId.Value == Guid.Empty)
        {
            return Task.FromResult<long?>(null);
        }
        var query = db.Set<TEntity>().AsNoTracking();
        if (typeof(TEntity) == typeof(SATAxis.Domain.Entities.TechnicalPlatform))
            query = query.Where(entity => !EF.Property<bool>(entity, nameof(SATAxis.Domain.Entities.TechnicalPlatform.CreationPending)));
        if (typeof(TEntity) == typeof(SATAxis.Domain.Entities.BusinessApplication) && db.ApplicationDefinitionExecution is null)
            query = query.Where(entity => !EF.Property<bool>(entity, nameof(SATAxis.Domain.Entities.BusinessApplication.CreationPending)));
        return query
            .AsNoTracking()
            .Where(entity =>
                !entity.IsDeleted &&
                entity.PublicId == publicId.Value)
            .Select(entity => (long?)entity.Id)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public static async Task<long> ResolveRequiredIdAsync<TEntity>(
        SataxisDbContext db,
        Guid publicId,
        string entityLabel,
        CancellationToken cancellationToken
    )
        where TEntity : PublicEntity
    {
        var id = await ResolveIdAsync<TEntity>(db, publicId, cancellationToken);
        if (!id.HasValue)
        {
            throw new InvalidOperationException($"{entityLabel} inexistente.");
        }

        return id.Value;
    }
}
