using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Fotografía de responsables propios y de la Plataforma concreta de una Conexión o Conector.</summary>
internal static class CatalogResponsibilityNotice
{
    internal sealed record Owner(string Function, long? PersonId);
    internal sealed record Snapshot(string Name, Owner[] Owners)
    {
        internal System.Text.Json.JsonElement PublicValues { get; init; }
    }

    internal static async Task CaptureAppliedAsync(SataxisDbContext db, PublicEntity entity, IReadOnlyCollection<string> operations,
        CancellationToken ct, long? taskId = null, Snapshot? before = null, string? factTitle = null, object? beforeValues = null,
        ModelChangeRequest? request = null, object? afterValues = null)
        => await FormalCatalogNotice.CaptureAsync(db, entity, operations, [], ct, taskId,
            contextualRecipients: await RecipientsAsync(db, before, await ReadAsync(db, entity, ct), ct), factTitle: factTitle,
            beforeValues: beforeValues ?? before?.PublicValues, request: request, afterValues: afterValues);

    internal static async Task<Snapshot> ReadAsync(SataxisDbContext db, PublicEntity entity, CancellationToken ct)
    {
        var (name, owners) = entity switch
        {
            BusinessApplication x => (x.Name, new Owner[] { new("funcional de Aplicación", x.FunctionalOwnerPersonId), new("técnico de Aplicación", x.TechnicalOwnerPersonId) }),
            TechnicalPlatform x => (x.Name, PlatformOwners(x)),
            Connector x => (x.Name, new Owner[] { new("técnico de Conector", x.TechnicalOwnerPersonId) }),
            TechnicalConnection x => (x.Name, Array.Empty<Owner>()),
            AgileTribe x => (x.Name, new Owner[] { new("Tribe Owner", x.TribeOwnerPersonId) }),
            AgileSquad x => (x.Name, new Owner[] { new("Producto de Squad", x.ProductOwnerPersonId), new("técnico de Squad", x.TechnicalLeadPersonId), new("funcional de Squad", x.FunctionalOwnerPersonId) }),
            AgileChapter x => (x.Name, new Owner[] { new("Chapter Lead", x.ChapterLeadPersonId) }),
            AgileGuild x => (x.Name, new Owner[] { new("Community Lead", x.CommunityLeadPersonId) }),
            AgileRole x => (x.Name, Array.Empty<Owner>()),
            AccessGovernancePolicy x => (x.Name, Array.Empty<Owner>()),
            SoDRule x => (x.Name, Array.Empty<Owner>()),
            CertificationCampaign x => (x.Name, new Owner[] { new("de Campaña de Certificación", x.OwnerPersonId) }),
            SecurityMatrix x => (x.Name, new Owner[] { new("de Matriz de Seguridad", x.OwnerPersonId) }),
            MatrixTemplate x => (x.Name, Array.Empty<Owner>()),
            MatrixGroup x => (x.Name, Array.Empty<Owner>()),
            ReportDefinition x => (x.Name, Array.Empty<Owner>()),
            ScheduledJob x => (x.Name, Array.Empty<Owner>()),
            _ => throw new InvalidOperationException("El recurso no conserva una fuente de responsabilidades de catálogo admitida.")
        };
        long? platformId = entity switch
        {
            TechnicalConnection x => x.TechnicalPlatformId,
            Connector x => await db.TechnicalConnections.IgnoreQueryFilters().Where(row => row.Id == x.TechnicalConnectionId)
                .Select(row => (long?)row.TechnicalPlatformId).SingleAsync(ct),
            _ => null
        };
        if (platformId.HasValue)
        {
            var platform = await db.TechnicalPlatforms.IgnoreQueryFilters().AsNoTracking().SingleAsync(row => row.Id == platformId, ct);
            owners = owners.Concat(PlatformOwners(platform).Select(owner => owner with { Function = owner.Function + ": " + platform.Name })).ToArray();
        }
        if (entity is AccessGovernancePolicy policy)
            owners = await ScopeOwnersAsync(db, policy.BusinessApplicationId, policy.TechnicalPlatformId, policy.ConnectorId, ct);
        if (entity is SoDRule rule)
            owners = await ScopeOwnersAsync(db, rule.BusinessApplicationId, rule.TechnicalPlatformId, null, ct);
        if (entity is SecurityMatrix matrix)
            owners = owners.Concat(await ScopeOwnersAsync(db, matrix.BusinessApplicationId, matrix.TechnicalPlatformId, null, ct)).Distinct().ToArray();
        if (entity is MatrixTemplate template)
            owners = await ScopeOwnersAsync(db, template.BusinessApplicationId, template.TechnicalPlatformId, null, ct);
        var roleIds = entity switch
        {
            AccessGovernancePolicy p => new[] { p.TechnicalRoleId },
            SoDRule r => new[] { r.FirstTechnicalRoleId, r.SecondTechnicalRoleId }, _ => []
        };
        var permissionIds = entity switch
        {
            AccessGovernancePolicy p => new[] { p.TechnicalPermissionId },
            SoDRule r => new[] { r.FirstTechnicalPermissionId, r.SecondTechnicalPermissionId }, _ => []
        };
        var requestedRoles = roleIds.OfType<long>().Distinct().ToArray();
        if (requestedRoles.Length > 0)
        {
            var destinations = await new SATAxis.Infrastructure.Services.TechnicalRoleGraphResolutionService(db)
                .ResolveDestinationsAsync(requestedRoles, ct);
            foreach (var target in destinations.Values.SelectMany(x => x).Distinct())
                owners = owners.Concat(await ScopeOwnersAsync(db, target.ApplicationId, null, target.ConnectorId, ct)).Distinct().ToArray();
        }
        foreach (var target in await db.TechnicalPermissions.IgnoreQueryFilters().Where(x => permissionIds.Contains(x.Id))
                     .Select(x => new { x.BusinessApplicationId, x.ConnectorId }).ToArrayAsync(ct))
            owners = owners.Concat(await ScopeOwnersAsync(db, target.BusinessApplicationId, null, target.ConnectorId, ct)).Distinct().ToArray();
        return new(name, owners) { PublicValues = NotificationCatalogContext.Values(db, entity) };
    }

    internal static async Task<Snapshot> ReadApplicationAsync(SataxisDbContext db, BusinessApplication application, bool destinations, CancellationToken ct)
    {
        var result = await ReadAsync(db, application, ct);
        if (!destinations) return result;
        var connectors = await db.BusinessApplicationConnectors.IgnoreQueryFilters().Where(x => x.BusinessApplicationId == application.Id && !x.IsDeleted)
            .Select(x => x.Connector).ToArrayAsync(ct);
        var owners = result.Owners.ToList();
        foreach (var connector in connectors)
        {
            var captured = await ReadAsync(db, connector, ct);
            owners.AddRange(captured.Owners.Select(x => x with { Function = x.Function + ": " + captured.Name }));
        }
        return result with { Owners = owners.Distinct().ToArray() };
    }

    internal static async Task<Dictionary<long, string>> RecipientsAsync(SataxisDbContext db, Snapshot? before, Snapshot after, CancellationToken ct)
    {
        var owners = new List<(long Id, string Reason)>();
        foreach (var function in (before?.Owners ?? []).Select(x => x.Function).Concat(after.Owners.Select(x => x.Function)).Distinct(StringComparer.Ordinal))
        {
            var previous = (before?.Owners ?? []).Where(x => x.Function == function && x.PersonId.HasValue).Select(x => x.PersonId!.Value).ToHashSet();
            var current = after.Owners.Where(x => x.Function == function && x.PersonId.HasValue).Select(x => x.PersonId!.Value).ToHashSet();
            foreach (var id in previous.Except(current)) owners.Add((id, $"Responsable anterior {function}: {before!.Name}"));
            foreach (var id in current)
                owners.Add((id, $"{(before is not null && !previous.Contains(id) ? "Nuevo responsable" : "Responsable")} {function}: {after.Name}"));
        }
        return await ForPeopleAsync(db, owners, ct);
    }

    internal static async Task<Dictionary<long, string>> ForPeopleAsync(SataxisDbContext db, IEnumerable<(long Id, string Reason)> owners, CancellationToken ct)
    {
        var captured = owners.Distinct().ToArray();
        var recipients = new Dictionary<long, HashSet<string>>();
        var publisher = new NotificationPublisher(db);
        foreach (var personId in captured.Select(x => x.Id).Distinct())
            foreach (var userId in await publisher.UsersForPersonAsync(personId, ct))
            {
                if (!recipients.TryGetValue(userId, out var reasons)) recipients[userId] = reasons = new(StringComparer.Ordinal);
                reasons.UnionWith(captured.Where(x => x.Id == personId).Select(x => x.Reason));
            }
        return recipients.ToDictionary(x => x.Key, x => string.Join("; ", x.Value));
    }

    internal static void Merge(Dictionary<long, string> target, Dictionary<long, string> source)
    {
        foreach (var (id, reason) in source)
            target[id] = target.TryGetValue(id, out var existing)
                ? string.Join("; ", existing.Split("; ").Concat(reason.Split("; ")).Distinct(StringComparer.Ordinal)) : reason;
    }

    private static async Task<Owner[]> ScopeOwnersAsync(SataxisDbContext db, long? applicationId, long? platformId, long? connectorId, CancellationToken ct)
    {
        var resources = new List<PublicEntity>();
        if (applicationId.HasValue && await db.BusinessApplications.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(x => x.Id == applicationId, ct) is { } application) resources.Add(application);
        if (platformId.HasValue && await db.TechnicalPlatforms.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(x => x.Id == platformId, ct) is { } platform) resources.Add(platform);
        if (connectorId.HasValue && await db.Connectors.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(x => x.Id == connectorId, ct) is { } connector) resources.Add(connector);
        var owners = new List<Owner>();
        foreach (var resource in resources)
        {
            var snapshot = await ReadAsync(db, resource, ct);
            owners.AddRange(snapshot.Owners.Select(owner => owner with { Function = owner.Function + ": " + snapshot.Name }));
        }
        return owners.Distinct().ToArray();
    }

    private static Owner[] PlatformOwners(TechnicalPlatform x) =>
        [new("técnico de Plataforma", x.TechnicalOwnerPersonId), new("funcional de Plataforma", x.FunctionalOwnerPersonId), new("de seguridad de Plataforma", x.SecurityOwnerPersonId)];
}
