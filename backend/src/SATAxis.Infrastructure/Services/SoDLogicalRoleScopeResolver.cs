using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Services;

internal static class SoDLogicalRoleScopeResolver
{
    internal static async Task<IReadOnlyDictionary<long, IReadOnlyCollection<(long ApplicationId, long PlatformId)>>> ResolveAsync(
        SataxisDbContext db, IEnumerable<long> candidateIds, CancellationToken cancellationToken)
    {
        var ids = candidateIds.Distinct().ToArray();
        var logicalIds = await db.TechnicalRoles.AsNoTracking().Where(role => ids.Contains(role.Id)
            && role.MaterializationMode == TechnicalRoleMaterializationModes.LogicalContainer)
            .Select(role => role.Id).ToArrayAsync(cancellationToken);
        if (logicalIds.Length == 0) return new Dictionary<long, IReadOnlyCollection<(long, long)>>();
        var scopes = await new TechnicalRoleGraphResolutionService(db).ResolveDestinationsAsync(logicalIds, cancellationToken);
        var connectorIds = scopes.Values.SelectMany(values => values).Select(scope => scope.ConnectorId).Distinct().ToArray();
        var platforms = await db.Connectors.AsNoTracking().Where(connector => connectorIds.Contains(connector.Id))
            .ToDictionaryAsync(connector => connector.Id, connector => connector.TechnicalConnection.TechnicalPlatformId, cancellationToken);
        if (platforms.Count != connectorIds.Length)
            throw new InvalidOperationException("No se pudieron resolver los destinos del contenedor para comprobar el ámbito SoD.");
        return logicalIds.ToDictionary(id => id, id => (IReadOnlyCollection<(long, long)>)scopes[id]
            .Select(scope => (scope.ApplicationId, platforms[scope.ConnectorId])).Distinct().ToArray());
    }
}
