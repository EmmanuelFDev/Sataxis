using System.Globalization;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.LaborRoles;
using SATAxis.Application.Operations;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class OrganizationTreeCatalogService
{
    public async Task<PagedResult<OrganizationTechnicalAccessTableItem>> TechnicalAccessAsync(
        bool roles, OrganizationCatalogTableRequest request, CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var assignments = await AssignmentsAsync(request, now, cancellationToken);
        var expected = await ExpectedTechnicalOriginsAsync(assignments, now, cancellationToken);
        var origins = roles ? expected.Roles : expected.Permissions;
        var ids = origins.Select(origin => origin.Id).Distinct().ToArray();
        var definitions = await TechnicalDefinitionsAsync(roles, ids, cancellationToken);
        var byId = definitions.ToDictionary(definition => definition.InternalId);
        var term = request.Search?.Trim();
        var comparer = StringComparer.Create(CultureInfo.GetCultureInfo("es"), true);
        bool Contains(string? value) => AccentInsensitiveText.Contains(value, term);
        var rows = origins.Where(origin => byId.ContainsKey(origin.Id))
            .Select(origin => new TechnicalRow(byId[origin.Id], origin.Source))
            .Where(row => !request.EntityId.HasValue || row.Definition.Id == request.EntityId)
            .Where(row => request.Source is null || row.Source == request.Source)
            .Where(row => string.IsNullOrEmpty(term) || Contains(row.Definition.Name) || Contains(row.Definition.Code)
                || Contains(row.Definition.Description) || Contains(row.Definition.TechnicalPlatformName)
                || Contains(row.Definition.ApplicationName) || Contains(row.Definition.ConnectorName));
        if (request.Status == "Active") rows = rows.Where(row => row.Definition.Status is "" or "Active" or "Activo");
        else if (request.Status == "Inactive") rows = rows.Where(row => row.Definition.Status is "Inactive" or "Inactivo");
        var filtered = rows.ToArray();
        var total = filtered.Length;
        var trackingOrder = string.Equals(request.SortBy, "governance", StringComparison.OrdinalIgnoreCase);
        var pending = trackingOrder ? await EntityPendingOperationSummaryQuery.VisibleAsync(db,
            roles ? "TechnicalRole" : "TechnicalPermission", filtered.Select(row => row.Definition)
                .DistinctBy(definition => definition.InternalId).ToDictionary(definition => definition.InternalId, definition => definition.Id), cancellationToken) : null;
        string Key(TechnicalRow row) => request.SortBy?.ToLowerInvariant() switch {
            "technicalplatformname" => row.Definition.TechnicalPlatformName ?? "",
            "applicationname" => row.Definition.ApplicationName ?? "",
            "connectorname" => row.Definition.ConnectorName ?? "",
            "criticality" => row.Definition.Criticality switch { "High" => "Alta", "Low" => "Baja", "Critical" => "Crítica", "None" => "Ninguna", _ => "Media" },
            "status" => row.Definition.Status switch { "" or "Active" or "Activo" => "Activo", "Inactive" or "Inactivo" => "Inactivo", "Pending" => "Pendiente", _ => row.Definition.Status },
            "source" => row.Source,
            "governance" => GovernedOperationPresentation.Label(pending?.GetValueOrDefault(row.Definition.InternalId)?.FirstOrDefault()),
            _ => row.Definition.Name,
        };
        var ordered = filtered.OrderBy(row => string.IsNullOrWhiteSpace(Key(row)));
        var sorted = string.Equals(request.SortDir, "desc", StringComparison.OrdinalIgnoreCase)
            ? ordered.ThenByDescending(Key, comparer) : ordered.ThenBy(Key, comparer);
        var (page, size) = Paging(request);
        var visible = sorted.ThenBy(row => row.Definition.Name, comparer).ThenBy(row => row.Definition.InternalId)
            .ThenBy(row => row.Source, comparer).Skip((page - 1) * size).Take(size).ToArray();
        var identities = visible.Select(row => row.Definition).DistinctBy(definition => definition.InternalId)
            .ToDictionary(definition => definition.InternalId, definition => definition.Id);
        var summaries = await GovernedOperationSummaryQuery.LatestByEntityAsync(db, roles ? "TechnicalRole" : "TechnicalPermission",
            identities, cancellationToken);
        pending ??= await EntityPendingOperationSummaryQuery.VisibleAsync(db, roles ? "TechnicalRole" : "TechnicalPermission",
            visible.Select(row => row.Definition).DistinctBy(definition => definition.InternalId)
                .ToDictionary(definition => definition.InternalId, definition => definition.Id), cancellationToken);
        var items = visible.Select(row => {
            var operations = summaries.GetValueOrDefault(row.Definition.InternalId) ?? [];
            return new OrganizationTechnicalAccessTableItem(new TechnicalAccessTableItem(row.Definition, operations,
                operations.FirstOrDefault(GovernedOperationPresentation.BlocksTechnicalModel)?.TaskId)
                { PendingOperations = pending.GetValueOrDefault(row.Definition.InternalId) ?? [] }, row.Source);
        }).ToArray();
        return new(items, total, page, size);
    }

    private async Task<(IReadOnlyList<TechnicalOrigin> Roles, IReadOnlyList<TechnicalOrigin> Permissions)> ExpectedTechnicalOriginsAsync(
        IQueryable<PersonOrganizationalAssignment> assignments, DateTimeOffset effectiveAt, CancellationToken cancellationToken)
    {
        var people = await assignments.Select(assignment => assignment.PersonId).Distinct().ToArrayAsync(cancellationToken);
        var roles = new HashSet<TechnicalOrigin>();
        var permissions = new HashSet<TechnicalOrigin>();
        foreach (var personId in people)
        {
            // Una única autoridad para acceso esperado: no inferirlo de ObservedState ni SourceSummary.
            // El mismo DbContext no admite cálculos paralelos.
            var calculation = await effectiveAccess.CalculateAsync(personId, effectiveAt, cancellationToken);
            if (calculation is null) continue;
            var roleNames = calculation.Roles.ToDictionary(role => role.AccessId, role => role.Name);
            void AddOrigins(IEnumerable<EffectiveTechnicalAccess> accesses, HashSet<TechnicalOrigin> target)
            {
                foreach (var access in accesses.Where(access => access.Expected))
                foreach (var origin in access.ExpectedOrigins)
                    target.Add(new TechnicalOrigin(access.AccessId, ExpectedSource(origin, roleNames)));
            }
            AddOrigins(calculation.Roles, roles);
            AddOrigins(calculation.Permissions, permissions);
        }
        return (roles.ToArray(), permissions.ToArray());
    }

    private static string ExpectedSource(EffectiveAccessOrigin origin, IReadOnlyDictionary<long, string> roleNames)
    {
        var category = origin.SourceType switch {
            "FormalPositionRole" => "Posición",
            "FormalContextualRole" => "Unidad y posición",
            "FormalAdditionalRole" => "Asignación adicional",
            "PersonAgileRoleAssignment" => "Agile",
            "AuthorizedException" => "Excepción autorizada",
            "TechnicalAssignmentSource" => "Asignación técnica",
            _ => "Acceso esperado",
        };
        var source = $"{category}: {origin.SourceName}";
        return origin.ParentTechnicalRoleId is long parentId && roleNames.TryGetValue(parentId, out var parentName)
            ? $"{source} · Heredado de {parentName}" : source;
    }

    private sealed record TechnicalOrigin(long Id, string Source);
    private sealed record TechnicalRow(TechnicalAccessCatalogItem Definition, string Source);
}
