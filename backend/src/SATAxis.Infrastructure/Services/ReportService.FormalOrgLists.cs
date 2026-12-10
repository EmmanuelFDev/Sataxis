using System.Globalization;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ReportService
{
    private static readonly CompareInfo FormalOrgSpanishCompare = CultureInfo.GetCultureInfo("es-AR").CompareInfo;

    private async Task<List<Dictionary<string, string>>> BuildOrganizationUnitsListRowsAsync(
        IReadOnlyDictionary<string, string> filters,
        int limit,
        CancellationToken cancellationToken
    )
    {
        var requestedLimit = limit <= 0 ? int.MaxValue : limit;
        var search = OptionalReportFilter(filters, "search")?.Trim();
        var status = NormalizeFormalOrgStatusFilter(filters);
        var sortBy = (OptionalReportFilter(filters, "sortBy") ?? "name").Trim().ToLowerInvariant();
        var desc = string.Equals(OptionalReportFilter(filters, "sortDir"), "desc", StringComparison.OrdinalIgnoreCase);

        var query = _db.OrganizationUnits.AsNoTracking().IgnoreQueryFilters()
            .Where(unit => !unit.IsDeleted);
        if (OptionalReportFilter(filters,"catalogScope") == "table")
            query = query.Where(unit => _db.OrganizationUnitTypes.IgnoreQueryFilters()
                .Any(type => type.Id == unit.OrganizationUnitTypeId && !type.IsDeleted));

        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(unit => unit.Status == status);
        }

        var units = await query
            .Select(unit => new
            {
                unit.Id,
                unit.PublicId,
                unit.Code,
                unit.Name,
                unit.Description,
                unit.Status,
                unit.OrganizationUnitTypeId,
                unit.ResponsiblePersonId
            })
            .ToListAsync(cancellationToken);

        var typeIds = units.Select(unit => unit.OrganizationUnitTypeId).Distinct().ToArray();
        var typesById = typeIds.Length == 0
            ? new Dictionary<long, string>()
            : await _db.OrganizationUnitTypes.AsNoTracking().IgnoreQueryFilters()
                .Where(type => typeIds.Contains(type.Id))
                .ToDictionaryAsync(type => type.Id, type => type.Name, cancellationToken);

        var personIds = units
            .Where(unit => unit.ResponsiblePersonId.HasValue)
            .Select(unit => unit.ResponsiblePersonId!.Value)
            .Distinct()
            .ToArray();
        var personsById = personIds.Length == 0
            ? new Dictionary<long, string>()
            : (await _db.Persons.AsNoTracking().IgnoreQueryFilters()
                .Where(person => personIds.Contains(person.Id))
                .Select(person => new { person.Id, person.FirstName, person.LastName })
                .ToListAsync(cancellationToken))
                .ToDictionary(person => person.Id, person => $"{person.FirstName} {person.LastName}".Trim());

        var items = units
            .Select(unit => new
            {
                unit.Id,
                unit.PublicId,
                unit.Code,
                unit.Name,
                unit.Description,
                unit.Status,
                TypeName = typesById.GetValueOrDefault(unit.OrganizationUnitTypeId) ?? string.Empty,
                ResponsibleName = unit.ResponsiblePersonId.HasValue
                    ? personsById.GetValueOrDefault(unit.ResponsiblePersonId.Value) ?? string.Empty
                    : string.Empty
            })
            .Where(item => string.IsNullOrWhiteSpace(search)
                || ContainsInsensitive(item.Code, search)
                || ContainsInsensitive(item.Name, search)
                || ContainsInsensitive(item.TypeName, search)
                || ContainsInsensitive(item.Description, search))
            .ToList();

        items.Sort((left, right) =>
        {
            var primary = sortBy switch
            {
                "typename" or "tipo" => CompareFormalOrgText(left.TypeName, right.TypeName, desc),
                "responsiblepersonid" or "responsable" => CompareFormalOrgText(left.ResponsibleName, right.ResponsibleName, desc),
                "status" or "estado" => CompareFormalOrgText(StatusLabel(left.Status), StatusLabel(right.Status), desc),
                "code" or "codigo" => CompareFormalOrgText(left.Code, right.Code, desc),
                _ => CompareFormalOrgText(left.Name, right.Name, desc)
            };
            if (primary != 0) return primary;
            var byName = CompareFormalOrgText(left.Name, right.Name, false);
            return byName != 0 ? byName : left.Id.CompareTo(right.Id);
        });

        var limited = items.Take(requestedLimit).ToList();
        var pendingByEntity = await LoadVisiblePendingOperationsAsync(
            nameof(OrganizationUnit),
            limited.ToDictionary(item => item.Id, item => item.PublicId),
            cancellationToken);

        return limited.Select(item => new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["__sort_id"] = item.Id.ToString(CultureInfo.InvariantCulture),
            ["nombre"] = item.Name,
            ["codigo"] = item.Code,
            ["tipo"] = string.IsNullOrWhiteSpace(item.TypeName) ? "—" : item.TypeName,
            ["responsable"] = string.IsNullOrWhiteSpace(item.ResponsibleName) ? "Sin responsable" : item.ResponsibleName,
            ["tareas_pendientes"] = pendingByEntity.GetValueOrDefault(item.Id) ?? string.Empty,
            ["estado"] = StatusLabel(item.Status)
        }).ToList();
    }

    private async Task<List<Dictionary<string, string>>> BuildOrganizationUnitTypesListRowsAsync(
        IReadOnlyDictionary<string, string> filters,
        int limit,
        CancellationToken cancellationToken
    )
    {
        var requestedLimit = limit <= 0 ? int.MaxValue : limit;
        var search = OptionalReportFilter(filters, "search")?.Trim();
        var status = NormalizeFormalOrgStatusFilter(filters);
        var sortBy = (OptionalReportFilter(filters, "sortBy") ?? "name").Trim().ToLowerInvariant();
        var desc = string.Equals(OptionalReportFilter(filters, "sortDir"), "desc", StringComparison.OrdinalIgnoreCase);

        var query = _db.OrganizationUnitTypes.AsNoTracking().IgnoreQueryFilters()
            .Where(item => !item.IsDeleted);

        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(item => item.Status == status);
        }

        var items = (await query
            .Select(item => new
            {
                item.Id,
                item.PublicId,
                item.Code,
                item.Name,
                item.Description,
                item.Status
            })
            .ToListAsync(cancellationToken))
            .Where(item => string.IsNullOrWhiteSpace(search)
                || ContainsInsensitive(item.Code, search)
                || ContainsInsensitive(item.Name, search)
                || ContainsInsensitive(item.Description, search))
            .ToList();

        items.Sort((left, right) =>
        {
            var primary = sortBy switch
            {
                "status" or "estado" => CompareFormalOrgText(StatusLabel(left.Status), StatusLabel(right.Status), desc),
                "code" or "codigo" => CompareFormalOrgText(left.Code, right.Code, desc),
                _ => CompareFormalOrgText(left.Name, right.Name, desc)
            };
            if (primary != 0) return primary;
            var byName = CompareFormalOrgText(left.Name, right.Name, false);
            return byName != 0 ? byName : left.Id.CompareTo(right.Id);
        });

        var limited = items.Take(requestedLimit).ToList();
        var pendingByEntity = await LoadVisiblePendingOperationsAsync(
            nameof(OrganizationUnitType),
            limited.ToDictionary(item => item.Id, item => item.PublicId),
            cancellationToken);

        return limited.Select(item => new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["__sort_id"] = item.Id.ToString(CultureInfo.InvariantCulture),
            ["nombre"] = item.Name,
            ["codigo"] = item.Code,
            ["tareas_pendientes"] = pendingByEntity.GetValueOrDefault(item.Id) ?? string.Empty,
            ["estado"] = StatusLabel(item.Status)
        }).ToList();
    }

    private async Task<List<Dictionary<string, string>>> BuildBusinessProcessesListRowsAsync(
        IReadOnlyDictionary<string, string> filters,
        int limit,
        CancellationToken cancellationToken
    )
    {
        var requestedLimit = limit <= 0 ? int.MaxValue : limit;
        var search = OptionalReportFilter(filters, "search")?.Trim();
        var status = NormalizeFormalOrgStatusFilter(filters);
        var sortBy = (OptionalReportFilter(filters, "sortBy") ?? "name").Trim().ToLowerInvariant();
        var desc = string.Equals(OptionalReportFilter(filters, "sortDir"), "desc", StringComparison.OrdinalIgnoreCase);

        var query = _db.BusinessProcesses.AsNoTracking().IgnoreQueryFilters()
            .Where(item => !item.IsDeleted);

        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(item => item.Status == status);
        }

        var items = (await query
            .Select(item => new
            {
                item.Id,
                item.PublicId,
                item.Code,
                item.Name,
                item.Description,
                item.Status
            })
            .ToListAsync(cancellationToken))
            .Where(item => string.IsNullOrWhiteSpace(search)
                || ContainsInsensitive(item.Code, search)
                || ContainsInsensitive(item.Name, search)
                || ContainsInsensitive(item.Description, search))
            .ToList();

        items.Sort((left, right) =>
        {
            var primary = sortBy switch
            {
                "status" or "estado" => CompareFormalOrgText(StatusLabel(left.Status), StatusLabel(right.Status), desc),
                "code" or "codigo" => CompareFormalOrgText(left.Code, right.Code, desc),
                _ => CompareFormalOrgText(left.Name, right.Name, desc)
            };
            if (primary != 0) return primary;
            var byName = CompareFormalOrgText(left.Name, right.Name, false);
            return byName != 0 ? byName : left.Id.CompareTo(right.Id);
        });

        var limited = items.Take(requestedLimit).ToList();
        var pendingByEntity = await LoadVisiblePendingOperationsAsync(
            nameof(BusinessProcess),
            limited.ToDictionary(item => item.Id, item => item.PublicId),
            cancellationToken);

        return limited.Select(item => new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["__sort_id"] = item.Id.ToString(CultureInfo.InvariantCulture),
            ["nombre"] = item.Name,
            ["codigo"] = item.Code,
            ["tareas_pendientes"] = pendingByEntity.GetValueOrDefault(item.Id) ?? string.Empty,
            ["estado"] = StatusLabel(item.Status)
        }).ToList();
    }

    private async Task<List<Dictionary<string, string>>> BuildCostCentersListRowsAsync(
        IReadOnlyDictionary<string, string> filters,
        int limit,
        CancellationToken cancellationToken
    )
    {
        var requestedLimit = limit <= 0 ? int.MaxValue : limit;
        var search = OptionalReportFilter(filters, "search")?.Trim();
        var status = NormalizeFormalOrgStatusFilter(filters);
        var sortBy = (OptionalReportFilter(filters, "sortBy") ?? "name").Trim().ToLowerInvariant();
        var desc = string.Equals(OptionalReportFilter(filters, "sortDir"), "desc", StringComparison.OrdinalIgnoreCase);

        var query = _db.CostCenters.AsNoTracking().IgnoreQueryFilters()
            .Where(item => !item.IsDeleted);

        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(item => item.Status == status);
        }

        var items = (await query
            .Select(item => new
            {
                item.Id,
                item.PublicId,
                item.Code,
                item.Name,
                item.Status
            })
            .ToListAsync(cancellationToken))
            .Where(item => string.IsNullOrWhiteSpace(search)
                || ContainsInsensitive(item.Code, search)
                || ContainsInsensitive(item.Name, search))
            .ToList();

        items.Sort((left, right) =>
        {
            var primary = sortBy switch
            {
                "status" or "estado" => CompareFormalOrgText(StatusLabel(left.Status), StatusLabel(right.Status), desc),
                "code" or "codigo" => CompareFormalOrgText(left.Code, right.Code, desc),
                _ => CompareFormalOrgText(left.Name, right.Name, desc)
            };
            if (primary != 0) return primary;
            var byName = CompareFormalOrgText(left.Name, right.Name, false);
            return byName != 0 ? byName : left.Id.CompareTo(right.Id);
        });

        var limited = items.Take(requestedLimit).ToList();
        var pendingByEntity = await LoadVisiblePendingOperationsAsync(
            nameof(CostCenter),
            limited.ToDictionary(item => item.Id, item => item.PublicId),
            cancellationToken);

        return limited.Select(item => new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["__sort_id"] = item.Id.ToString(CultureInfo.InvariantCulture),
            ["nombre"] = item.Name,
            ["codigo"] = item.Code,
            ["tareas_pendientes"] = pendingByEntity.GetValueOrDefault(item.Id) ?? string.Empty,
            ["estado"] = StatusLabel(item.Status)
        }).ToList();
    }

    private async Task<List<Dictionary<string, string>>> BuildPositionsListRowsAsync(
        IReadOnlyDictionary<string, string> filters,
        int limit,
        CancellationToken cancellationToken
    )
    {
        var requestedLimit = limit <= 0 ? int.MaxValue : limit;
        var search = OptionalReportFilter(filters, "search")?.Trim();
        var status = NormalizeFormalOrgStatusFilter(filters);
        var sortBy = (OptionalReportFilter(filters, "sortBy") ?? "name").Trim().ToLowerInvariant();
        var desc = string.Equals(OptionalReportFilter(filters, "sortDir"), "desc", StringComparison.OrdinalIgnoreCase);

        var query = _db.Positions.AsNoTracking().IgnoreQueryFilters()
            .Where(item => !item.IsDeleted);

        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(item => item.Status == status);
        }

        var positions = await query
            .Select(item => new
            {
                item.Id,
                item.PublicId,
                item.Code,
                item.Name,
                item.Description,
                item.Criticality,
                item.Status,
                item.ResponsiblePersonId
            })
            .ToListAsync(cancellationToken);

        var personIds = positions
            .Where(item => item.ResponsiblePersonId.HasValue)
            .Select(item => item.ResponsiblePersonId!.Value)
            .Distinct()
            .ToArray();
        var personsById = personIds.Length == 0
            ? new Dictionary<long, string>()
            : (await _db.Persons.AsNoTracking().IgnoreQueryFilters()
                .Where(person => personIds.Contains(person.Id))
                .Select(person => new { person.Id, person.FirstName, person.LastName })
                .ToListAsync(cancellationToken))
                .ToDictionary(person => person.Id, person => $"{person.FirstName} {person.LastName}".Trim());

        var items = positions
            .Select(item => new
            {
                item.Id,
                item.PublicId,
                item.Code,
                item.Name,
                item.Description,
                item.Criticality,
                item.Status,
                ResponsibleName = item.ResponsiblePersonId.HasValue
                    ? personsById.GetValueOrDefault(item.ResponsiblePersonId.Value) ?? string.Empty
                    : string.Empty
            })
            .Where(item => string.IsNullOrWhiteSpace(search)
                || ContainsInsensitive(item.Code, search)
                || ContainsInsensitive(item.Name, search)
                || ContainsInsensitive(item.Description, search))
            .ToList();

        items.Sort((left, right) =>
        {
            var primary = sortBy switch
            {
                "criticality" or "criticidad" => CompareFormalOrgCriticality(left.Criticality, right.Criticality, desc),
                "status" or "estado" => CompareFormalOrgText(StatusLabel(left.Status), StatusLabel(right.Status), desc),
                "code" or "codigo" => CompareFormalOrgText(left.Code, right.Code, desc),
                "responsable" or "responsiblepersonname" => CompareFormalOrgText(left.ResponsibleName, right.ResponsibleName, desc),
                _ => CompareFormalOrgText(left.Name, right.Name, desc)
            };
            if (primary != 0) return primary;
            var byName = CompareFormalOrgText(left.Name, right.Name, false);
            return byName != 0 ? byName : left.Id.CompareTo(right.Id);
        });

        var limited = items.Take(requestedLimit).ToList();
        var pendingByEntity = await LoadVisiblePendingOperationsAsync(
            nameof(Position),
            limited.ToDictionary(item => item.Id, item => item.PublicId),
            cancellationToken);

        return limited.Select(item => new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["__sort_id"] = item.Id.ToString(CultureInfo.InvariantCulture),
            ["nombre"] = item.Name,
            ["codigo"] = item.Code,
            ["criticidad"] = SeverityLabel(item.Criticality),
            ["responsable"] = string.IsNullOrWhiteSpace(item.ResponsibleName) ? "Sin asignar" : item.ResponsibleName,
            ["tareas_pendientes"] = pendingByEntity.GetValueOrDefault(item.Id) ?? string.Empty,
            ["estado"] = StatusLabel(item.Status)
        }).ToList();
    }

    private async Task<List<Dictionary<string, string>>> BuildLaborRolesListRowsAsync(
        IReadOnlyDictionary<string, string> filters,
        int limit,
        CancellationToken cancellationToken
    )
    {
        var requestedLimit = limit <= 0 ? int.MaxValue : limit;
        var search = OptionalReportFilter(filters, "search")?.Trim();
        var status = NormalizeFormalOrgStatusFilter(filters);
        var sortBy = (OptionalReportFilter(filters, "sortBy") ?? "name").Trim().ToLowerInvariant();
        var desc = string.Equals(OptionalReportFilter(filters, "sortDir"), "desc", StringComparison.OrdinalIgnoreCase);

        var query = _db.LaborRoles.AsNoTracking().IgnoreQueryFilters()
            .Where(item => !item.IsDeleted);

        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(item => item.Status == status);
        }

        var items = (await query
            .Select(item => new
            {
                item.Id,
                item.PublicId,
                item.Code,
                item.Name,
                item.Description,
                item.Criticality,
                item.Status,
                item.CreatedAt,
                item.UpdatedAt
            })
            .ToListAsync(cancellationToken))
            .Where(item => string.IsNullOrWhiteSpace(search)
                || ContainsInsensitive(item.Code, search)
                || ContainsInsensitive(item.Name, search)
                || ContainsInsensitive(item.Description, search))
            .ToList();

        items.Sort((left, right) =>
        {
            var primary = sortBy switch
            {
                "criticality" or "criticidad" => CompareFormalOrgCriticality(left.Criticality, right.Criticality, desc),
                "status" or "estado" => CompareFormalOrgText(StatusLabel(left.Status), StatusLabel(right.Status), desc),
                "code" or "codigo" => CompareFormalOrgText(left.Code, right.Code, desc),
                "updatedat" or "modificado" => CompareFormalOrgInstant(left.UpdatedAt ?? left.CreatedAt, right.UpdatedAt ?? right.CreatedAt, desc),
                _ => CompareFormalOrgText(left.Name, right.Name, desc)
            };
            if (primary != 0) return primary;
            var byName = CompareFormalOrgText(left.Name, right.Name, false);
            return byName != 0 ? byName : left.Id.CompareTo(right.Id);
        });

        var limited = items.Take(requestedLimit).ToList();
        var pendingByEntity = await LoadVisiblePendingOperationsAsync(
            nameof(LaborRole),
            limited.ToDictionary(item => item.Id, item => item.PublicId),
            cancellationToken);

        return limited.Select(item => new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["__sort_id"] = item.Id.ToString(CultureInfo.InvariantCulture),
            ["nombre"] = item.Name,
            ["codigo"] = item.Code,
            ["criticidad"] = SeverityLabel(item.Criticality),
            ["modificado"] = FormatDate(item.UpdatedAt ?? item.CreatedAt),
            ["tareas_pendientes"] = pendingByEntity.GetValueOrDefault(item.Id) ?? string.Empty,
            ["estado"] = StatusLabel(item.Status)
        }).ToList();
    }

    private async Task<Dictionary<long, string>> LoadVisiblePendingOperationsAsync(
        string entityType,
        Dictionary<long, Guid> identities,
        CancellationToken cancellationToken
    )
    {
        if (identities.Count == 0)
        {
            return new Dictionary<long, string>();
        }

        var latest = await GovernedOperationSummaryQuery.LatestByEntityAsync(
            _db,
            entityType,
            identities,
            cancellationToken);

        var visible = await EntityPendingOperationSummaryQuery.VisibleAsync(
            _db,
            entityType,
            identities,
            latest,
            cancellationToken);

        var result = new Dictionary<long, string>(identities.Count);
        foreach (var id in identities.Keys)
        {
            var pending = visible.GetValueOrDefault(id);
            var fallback = latest.GetValueOrDefault(id);
            result[id] = FormatAgilePendingOperations(pending, fallback);
        }

        return result;
    }

    private static string? NormalizeFormalOrgStatusFilter(IReadOnlyDictionary<string, string> filters)
    {
        var raw = OptionalReportFilter(filters, "status")
            ?? OptionalReportFilter(filters, "statusFilter")
            ?? OptionalReportFilter(filters, "estado")
            ?? string.Empty;
        if (string.IsNullOrWhiteSpace(raw) || raw.Equals("all", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return raw.Trim().ToLowerInvariant() switch
        {
            "active" or "activo" => "Active",
            "inactive" or "inactivo" => "Inactive",
            "pending" or "pendiente" => "Pending",
            _ => raw.Trim()
        };
    }

    private static bool ContainsInsensitive(string? value, string term)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        return FormalOrgSpanishCompare.IndexOf(
            value,
            term,
            CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;
    }

    private static int CompareFormalOrgText(string? left, string? right, bool descending)
    {
        var leftEmpty = string.IsNullOrWhiteSpace(left);
        var rightEmpty = string.IsNullOrWhiteSpace(right);
        if (leftEmpty != rightEmpty)
        {
            return leftEmpty ? 1 : -1;
        }
        if (leftEmpty)
        {
            return 0;
        }

        var comparison = FormalOrgSpanishCompare.Compare(
            left!.Trim(),
            right!.Trim(),
            CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace);
        return descending ? -comparison : comparison;
    }

    private static int CompareFormalOrgCriticality(string? left, string? right, bool descending)
    {
        var comparison = CriticalityRank(left).CompareTo(CriticalityRank(right));
        return descending ? -comparison : comparison;
    }

    private static int CompareFormalOrgInstant(DateTimeOffset left, DateTimeOffset right, bool descending)
    {
        var comparison = left.CompareTo(right);
        return descending ? -comparison : comparison;
    }

    private static int CriticalityRank(string? criticality) => (criticality ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        "low" or "baja" => 1,
        "medium" or "media" => 2,
        "high" or "alta" => 3,
        "critical" or "crítica" or "critica" => 4,
        _ => 0
    };
}
