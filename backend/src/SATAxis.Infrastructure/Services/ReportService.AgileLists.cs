using System.Globalization;
using SATAxis.Application.Agile;
using SATAxis.Application.Operations;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ReportService
{
    private const int AgileListBatchSize = 100;

    private async Task<List<Dictionary<string, string>>> BuildAgileStructureListRowsAsync(
        string kind,
        IReadOnlyDictionary<string, string> filters,
        int limit,
        CancellationToken cancellationToken
    )
    {
        var agile = _agileEnterprise
            ?? throw new InvalidOperationException("La consulta canónica de Organización Agile no está disponible para el reporte.");

        var requestedLimit = limit <= 0 ? int.MaxValue : limit;
        var page = 1;
        var rows = new List<Dictionary<string, string>>();
        var search = OptionalReportFilter(filters, "search");
        var status = NormalizeAgileStatusFilter(filters);
        var sortBy = AgileStructureListSortField(kind, OptionalReportFilter(filters, "sortBy") ?? string.Empty);
        var sortDir = string.Equals(OptionalReportFilter(filters, "sortDir"), "desc", StringComparison.OrdinalIgnoreCase)
            ? "desc"
            : "asc";
        var isSquad = string.Equals(kind, AgileStructureKinds.Squad, StringComparison.OrdinalIgnoreCase);

        while (rows.Count < requestedLimit)
        {
            var result = await agile.SearchStructuresAsync(
                kind,
                search,
                page,
                AgileListBatchSize,
                cancellationToken,
                status: status,
                sortBy: sortBy,
                sortDir: sortDir);

            if (result.Items.Count == 0)
            {
                break;
            }

            foreach (var item in result.Items)
            {
                var row = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["__sort_id"] = item.Id.ToString(),
                    ["nombre"] = item.Name,
                    ["codigo"] = item.Code,
                    ["identidades_vigentes"] = item.MemberCount.ToString(CultureInfo.InvariantCulture),
                    ["tareas_pendientes"] = FormatAgilePendingOperations(item.PendingOperations, item.GovernedOperations),
                    ["estado"] = StatusLabel(item.Status)
                };

                if (isSquad)
                {
                    row["tribe"] = string.IsNullOrWhiteSpace(item.ParentName) ? "—" : item.ParentName;
                    row["dueno_producto"] = string.IsNullOrWhiteSpace(item.ProductOwnerName) ? "Sin responsable" : item.ProductOwnerName;
                    row["lider_tecnico"] = string.IsNullOrWhiteSpace(item.TechnicalLeadName) ? "Sin responsable" : item.TechnicalLeadName;
                    row["responsable_funcional"] = string.IsNullOrWhiteSpace(item.FunctionalOwnerName) ? "Sin responsable" : item.FunctionalOwnerName;
                }
                else
                {
                    row["responsable"] = string.IsNullOrWhiteSpace(item.OwnerName) ? "Sin responsable" : item.OwnerName;
                }

                rows.Add(row);

                if (rows.Count >= requestedLimit)
                {
                    break;
                }
            }

            if (page * AgileListBatchSize >= result.Total)
            {
                break;
            }
            page++;
        }

        return rows;
    }

    private async Task<List<Dictionary<string, string>>> BuildAgileRolesListRowsAsync(
        IReadOnlyDictionary<string, string> filters,
        int limit,
        CancellationToken cancellationToken
    )
    {
        var agile = _agileEnterprise
            ?? throw new InvalidOperationException("La consulta canónica de Organización Agile no está disponible para el reporte.");

        var requestedLimit = limit <= 0 ? int.MaxValue : limit;
        var page = 1;
        var rows = new List<Dictionary<string, string>>();
        var search = OptionalReportFilter(filters, "search");
        var status = NormalizeAgileStatusFilter(filters);
        var sortBy = AgileRoleListSortField(OptionalReportFilter(filters, "sortBy") ?? string.Empty);
        var sortDir = string.Equals(OptionalReportFilter(filters, "sortDir"), "desc", StringComparison.OrdinalIgnoreCase)
            ? "desc"
            : "asc";

        while (rows.Count < requestedLimit)
        {
            var result = await agile.SearchRolesAsync(
                search,
                page,
                AgileListBatchSize,
                cancellationToken,
                status: status,
                sortBy: sortBy,
                sortDir: sortDir);

            if (result.Items.Count == 0)
            {
                break;
            }

            foreach (var item in result.Items)
            {
                rows.Add(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["__sort_id"] = item.Id.ToString(),
                    ["nombre"] = item.Name,
                    ["codigo"] = item.Code,
                    ["configuraciones"] = item.StructureConfigurationCount.ToString(CultureInfo.InvariantCulture),
                    ["identidades_vigentes"] = item.AssignedPeople.ToString(CultureInfo.InvariantCulture),
                    ["tareas_pendientes"] = FormatAgilePendingOperations(item.PendingOperations, item.GovernedOperations),
                    ["estado"] = StatusLabel(item.Status)
                });

                if (rows.Count >= requestedLimit)
                {
                    break;
                }
            }

            if (page * AgileListBatchSize >= result.Total)
            {
                break;
            }
            page++;
        }

        return rows;
    }

    private async Task<List<Dictionary<string, string>>> BuildAgileRoleConfigurationsListRowsAsync(
        IReadOnlyDictionary<string, string> filters,
        int limit,
        CancellationToken cancellationToken
    )
    {
        var agile = _agileEnterprise
            ?? throw new InvalidOperationException("La consulta canónica de Organización Agile no está disponible para el reporte.");

        var requestedLimit = limit <= 0 ? int.MaxValue : limit;
        var page = 1;
        var rows = new List<Dictionary<string, string>>();
        var search = OptionalReportFilter(filters, "search");
        var status = NormalizeAgileStatusFilter(filters);
        var structureType = OptionalReportFilter(filters, "structureType")
            ?? OptionalReportFilter(filters, "tipo_estructura");
        var sortBy = AgileRoleConfigurationListSortField(OptionalReportFilter(filters, "sortBy") ?? string.Empty);
        var sortDir = string.Equals(OptionalReportFilter(filters, "sortDir"), "desc", StringComparison.OrdinalIgnoreCase)
            ? "desc"
            : "asc";

        while (rows.Count < requestedLimit)
        {
            var result = await agile.SearchStructureRoleConfigurationsAsync(
                string.IsNullOrWhiteSpace(structureType) ? null : structureType,
                null,
                null,
                search,
                page,
                AgileListBatchSize,
                cancellationToken,
                sortBy: sortBy,
                sortDir: sortDir,
                status: status);

            if (result.Items.Count == 0)
            {
                break;
            }

            foreach (var item in result.Items)
            {
                rows.Add(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["__sort_id"] = item.Id.ToString(),
                    ["rol_agile"] = item.AgileRoleName,
                    ["codigo_rol_agile"] = item.AgileRoleCode,
                    ["tipo_estructura"] = AgileStructureLabel(item.StructureType),
                    ["estructura"] = item.StructureName,
                    ["acceso_tecnico"] = FormatAgileTechnicalAccessSummary(
                        item.TechnicalRoleCount,
                        item.TechnicalPermissionCount),
                    ["identidades_vigentes"] = item.AssignedPeople.ToString(CultureInfo.InvariantCulture),
                    ["tareas_pendientes"] = FormatAgilePendingOperations(item.PendingOperations, item.GovernedOperations),
                    ["estado"] = StatusLabel(item.Status)
                });

                if (rows.Count >= requestedLimit)
                {
                    break;
                }
            }

            if (page * AgileListBatchSize >= result.Total)
            {
                break;
            }
            page++;
        }

        return rows;
    }

    private async Task<List<Dictionary<string, string>>> BuildAgileOverviewListRowsAsync(
        IReadOnlyDictionary<string, string> filters,
        int limit,
        CancellationToken cancellationToken
    )
    {
        var agile = _agileEnterprise
            ?? throw new InvalidOperationException("La consulta canónica de Organización Agile no está disponible para el reporte.");

        var requestedLimit = limit <= 0 ? int.MaxValue : limit;
        var page = 1;
        var rows = new List<Dictionary<string, string>>();
        var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var search = OptionalReportFilter(filters, "search");
        var status = NormalizeAgileStatusFilter(filters);
        var kind = OptionalReportFilter(filters, "kind")
            ?? OptionalReportFilter(filters, "tipo");
        var sortBy = AgileOverviewListSortField(OptionalReportFilter(filters, "sortBy") ?? string.Empty);
        var sortDir = string.Equals(OptionalReportFilter(filters, "sortDir"), "desc", StringComparison.OrdinalIgnoreCase)
            ? "desc"
            : "asc";

        while (rows.Count < requestedLimit)
        {
            var result = await agile.GetOverviewAsync(
                search,
                cancellationToken,
                status: status,
                page: page,
                pageSize: AgileListBatchSize,
                kind: string.IsNullOrWhiteSpace(kind) ? null : kind,
                sortBy: sortBy,
                sortDir: sortDir);

            if (result.Nodes.Count == 0)
            {
                break;
            }

            foreach (var node in result.Nodes)
            {
                if (!seenKeys.Add(node.Key))
                {
                    continue;
                }

                rows.Add(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["__sort_id"] = node.Key,
                    ["nombre"] = node.Name,
                    ["codigo"] = node.Code,
                    ["tipo"] = AgileStructureLabel(node.Kind),
                    ["tareas_pendientes"] = FormatAgilePendingOperations(node.PendingOperations, node.GovernedOperations),
                    ["estado"] = StatusLabel(node.Status)
                });

                if (rows.Count >= requestedLimit)
                {
                    break;
                }
            }

            if (page * AgileListBatchSize >= result.Total)
            {
                break;
            }
            page++;
        }

        return rows;
    }

    private static string? NormalizeAgileStatusFilter(IReadOnlyDictionary<string, string> filters)
    {
        var raw = OptionalReportFilter(filters, "status")
            ?? OptionalReportFilter(filters, "statusFilter")
            ?? OptionalReportFilter(filters, "estado")
            ?? string.Empty;
        if (string.IsNullOrWhiteSpace(raw) || raw.Equals("all", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }
        return raw.Trim();
    }

    internal static string FormatAgilePendingOperations(
        IReadOnlyList<GovernedOperationSummaryDto>? pendingOperations,
        IReadOnlyList<GovernedOperationSummaryDto>? governedOperations
    )
    {
        var source = pendingOperations ?? governedOperations;
        if (source is null || source.Count == 0)
        {
            return string.Empty;
        }
        return string.Join(
            "\u001F",
            source
                .Where(operation => operation.AdministrativeClosure is null)
                .Select(GovernedOperationPresentation.Label)
                .Where(label => !string.IsNullOrWhiteSpace(label))
                .Distinct(StringComparer.OrdinalIgnoreCase));
    }

    private static string FormatAgileTechnicalAccessSummary(int roles, int permissions)
    {
        if (roles <= 0 && permissions <= 0)
        {
            return "Ninguno";
        }
        var roleText = roles > 0 ? $"{roles} {(roles == 1 ? "rol" : "roles")}" : string.Empty;
        var permissionText = permissions > 0 ? $"{permissions} {(permissions == 1 ? "permiso" : "permisos")}" : string.Empty;
        if (roleText.Length > 0 && permissionText.Length > 0)
        {
            return $"{roleText} · {permissionText}";
        }
        return roleText.Length > 0 ? roleText : permissionText;
    }

    private static string AgileStructureLabel(string? kind) => (kind ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        "tribe" => "Tribe",
        "squad" => "Squad",
        "chapter" => "Chapter",
        "guild" => "Guild",
        _ => string.IsNullOrWhiteSpace(kind) ? "—" : kind.Trim()
    };

    private static string AgileStructureListSortField(string kind, string sortBy)
    {
        var isSquad = string.Equals(kind, AgileStructureKinds.Squad, StringComparison.OrdinalIgnoreCase);
        return sortBy.Trim().ToLowerInvariant() switch
        {
            "" or "name" or "nombre" => "name",
            "code" or "codigo" => "code",
            "tribe" or "parentname" when isSquad => "tribe",
            "ownername" or "responsable" => "ownerName",
            "productownername" or "dueno_producto" when isSquad => "productOwnerName",
            "technicalleadname" or "lider_tecnico" when isSquad => "technicalLeadName",
            "functionalownername" or "responsable_funcional" when isSquad => "functionalOwnerName",
            "membercount" or "identidades_vigentes" => "memberCount",
            "status" or "estado" => "status",
            _ => "name"
        };
    }

    private static string AgileRoleListSortField(string sortBy) => sortBy.Trim().ToLowerInvariant() switch
    {
        "" or "name" or "nombre" => "name",
        "code" or "codigo" => "code",
        "structureconfigurationcount" or "configuraciones" => "structureConfigurationCount",
        "assignedpeople" or "identidades_vigentes" => "assignedPeople",
        "status" or "estado" => "status",
        _ => "name"
    };

    private static string AgileRoleConfigurationListSortField(string sortBy) => sortBy.Trim().ToLowerInvariant() switch
    {
        "" or "agilerole" or "rol_agile" => "agileRole",
        "structuretype" or "tipo_estructura" => "structureType",
        "structure" or "estructura" => "structure",
        "assignedpeople" or "identidades_vigentes" => "assignedPeople",
        "status" or "estado" => "status",
        _ => "agileRole"
    };

    private static string AgileOverviewListSortField(string sortBy) => sortBy.Trim().ToLowerInvariant() switch
    {
        "" or "kind" or "tipo" => "kind",
        "name" or "nombre" => "name",
        "status" or "estado" => "status",
        _ => "kind"
    };
}
