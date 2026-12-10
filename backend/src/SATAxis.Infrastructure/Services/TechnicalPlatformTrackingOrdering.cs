using System.Globalization;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using System.Data;

namespace SATAxis.Infrastructure.Services;

/// <summary>Ordena el seguimiento real antes de paginar, sin reconstruir sus reglas de gobierno.</summary>
internal static class TechnicalPlatformTrackingOrdering
{
    public static async Task<PagedResult<TechnicalPlatform>> PageAsync(
        IQueryable<TechnicalPlatform> query, SataxisDbContext db, int page, int pageSize,
        string? direction, CancellationToken cancellationToken)
    {
        if (db.Database.IsSqlServer())
            return await SataxisEfTransaction.ExecuteReadOnlyAsync(db, async ct =>
            {
                var keys = await new ReportService(db).ReadGovernanceKeyPageAsync(nameof(TechnicalPlatform),
                    query.Select(platform => new { platform.Id, platform.PublicId, platform.Name }), page, pageSize, direction, ct);
                var byId = await query.Where(platform => keys.Ids.Contains(platform.Id)).ToDictionaryAsync(platform => platform.Id, ct);
                return new PagedResult<TechnicalPlatform>(keys.Ids.Where(byId.ContainsKey).Select(id => byId[id]).ToArray(), keys.Total, keys.Page, pageSize);
            }, cancellationToken, IsolationLevel.Snapshot);
        // Sólo identidades del catálogo filtrado; las entidades completas se leen para la página resultante.
        var identities = await query.Select(x => new { x.Id, x.PublicId, x.Name }).ToListAsync(cancellationToken);
        var summaries = await EntityPendingOperationSummaryQuery.VisibleAsync(db, "TechnicalPlatform",
            identities.ToDictionary(x => x.Id, x => x.PublicId), cancellationToken);
        var labels = identities.Select(x => new
        {
            x.Id, x.Name, Label = Label(summaries.GetValueOrDefault(x.Id)?.FirstOrDefault())
        });
        var comparer = StringComparer.Create(CultureInfo.GetCultureInfo("es"), ignoreCase: true);
        var sorted = string.Equals(direction, "desc", StringComparison.OrdinalIgnoreCase)
            ? labels.OrderBy(x => x.Label.Length == 0).ThenByDescending(x => x.Label, comparer)
                .ThenBy(x => x.Name, comparer).ThenBy(x => x.Id)
            : labels.OrderBy(x => x.Label.Length == 0).ThenBy(x => x.Label, comparer)
                .ThenBy(x => x.Name, comparer).ThenBy(x => x.Id);
        var ids = sorted.Skip((page - 1) * pageSize).Take(pageSize).Select(x => x.Id).ToArray();
        var rows = await query.Where(x => ids.Contains(x.Id)).ToDictionaryAsync(x => x.Id, cancellationToken);
        return new(ids.Where(rows.ContainsKey).Select(id => rows[id]).ToArray(), identities.Count, page, pageSize);
    }

    internal static string Label(GovernedOperationSummaryDto? operation) => GovernedOperationPresentation.Label(operation);
}
