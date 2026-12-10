using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

internal sealed record SqlTableApplicationContext(string Identifier, string Scope)
{
    internal static async Task<SqlTableApplicationContext> ResolveAsync(SataxisDbContext db, long connectorId,
        long applicationId, ConnectorAccessMechanismConfiguration mechanism, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(mechanism.ApplicationColumn)) return new(string.Empty, string.Empty);
        var value = await db.BusinessApplicationConnectors.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.ConnectorId == connectorId && x.BusinessApplicationId == applicationId)
            .Select(x => x.ExternalApplicationIdentifier).SingleOrDefaultAsync(token);
        var normalized = SqlTableApplicationIdentifier.Normalize(value, mechanism.ApplicationIdentifierType);
        return new(normalized, SqlTableApplicationIdentifier.Scope(mechanism, normalized));
    }
}
