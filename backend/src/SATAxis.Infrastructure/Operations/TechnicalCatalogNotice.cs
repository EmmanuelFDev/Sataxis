using Microsoft.EntityFrameworkCore;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Responsables de los destinos concretos del catálogo técnico, conservados al aplicar el comando.</summary>
internal static class TechnicalCatalogNotice
{
    internal static IEnumerable<(Guid ApplicationId, Guid ConnectorId)> RoleDestinations(params TechnicalRoleModelReadModel[] models)
    {
        foreach (var model in models)
        {
            if (model.BusinessApplicationId is { } application && model.ConnectorId is { } connector)
                yield return (application, connector);
            foreach (var destination in model.Destinations)
                yield return (destination.BusinessApplicationId, destination.ConnectorId);
        }
    }

    internal static async Task<Dictionary<long, string>> RecipientsAsync(SataxisDbContext db,
        IEnumerable<(Guid ApplicationId, Guid ConnectorId)> destinations, CancellationToken ct)
    {
        var pairs = destinations.Distinct().ToArray();
        var applicationIds = pairs.Select(pair => pair.ApplicationId).Distinct().ToArray();
        var connectorIds = pairs.Select(pair => pair.ConnectorId).Distinct().ToArray();
        var owners = new List<(long PersonId, string Reason)>();
        void Add(long? personId, string reason) { if (personId.HasValue) owners.Add((personId.Value, reason)); }
        foreach (var application in await db.BusinessApplications.IgnoreQueryFilters().Where(row => applicationIds.Contains(row.PublicId))
                     .Select(row => new { row.Name, row.FunctionalOwnerPersonId, row.TechnicalOwnerPersonId }).ToArrayAsync(ct))
        {
            Add(application.FunctionalOwnerPersonId, "Responsable funcional de Aplicación: " + application.Name);
            Add(application.TechnicalOwnerPersonId, "Responsable técnico de Aplicación: " + application.Name);
        }
        var connectors = await db.Connectors.IgnoreQueryFilters().Where(row => connectorIds.Contains(row.PublicId))
            .Select(row => new { row.Name, row.TechnicalOwnerPersonId, row.TechnicalConnection.TechnicalPlatformId }).ToArrayAsync(ct);
        foreach (var connector in connectors) Add(connector.TechnicalOwnerPersonId, "Responsable técnico de Conector: " + connector.Name);
        var platformIds = connectors.Select(row => row.TechnicalPlatformId).Distinct().ToArray();
        foreach (var platform in await db.TechnicalPlatforms.IgnoreQueryFilters().Where(row => platformIds.Contains(row.Id))
                     .Select(row => new { row.Name, row.TechnicalOwnerPersonId, row.FunctionalOwnerPersonId, row.SecurityOwnerPersonId }).ToArrayAsync(ct))
        {
            Add(platform.TechnicalOwnerPersonId, "Responsable técnico de Plataforma: " + platform.Name);
            Add(platform.FunctionalOwnerPersonId, "Responsable funcional de Plataforma: " + platform.Name);
            Add(platform.SecurityOwnerPersonId, "Responsable de seguridad de Plataforma: " + platform.Name);
        }
        var recipients = new Dictionary<long, HashSet<string>>();
        var publisher = new NotificationPublisher(db);
        foreach (var personId in owners.Select(owner => owner.PersonId).Distinct())
            foreach (var userId in await publisher.UsersForPersonAsync(personId, ct))
            {
                if (!recipients.TryGetValue(userId, out var reasons)) recipients[userId] = reasons = new(StringComparer.Ordinal);
                reasons.UnionWith(owners.Where(owner => owner.PersonId == personId).Select(owner => owner.Reason));
            }
        return recipients.ToDictionary(pair => pair.Key, pair => string.Join("; ", pair.Value));
    }
}
