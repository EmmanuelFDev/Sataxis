using System.Globalization;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ReportService
{
    internal async Task<(long[] Ids, int Total, int Page)> ReadFormalListKeyPageAsync(string code,
        IReadOnlyDictionary<string,string> filters, int requestedPage, int size, CancellationToken ct)
    {
        await using var selection = await FormalNativeProjectionAsync(code, filters, ct, exporting: false, catalog: true);
        var summary = await ReadProjectionSummaryAsync(selection, ct);
        var page = Math.Clamp(requestedPage, 1, Math.Max(1, (int)Math.Ceiling(summary.Total / (double)size)));
        var ids = new List<long>(size);
        await foreach (var row in ReadProjectionRowsAsync(selection, ["__sort_id"], ct, (long)(page - 1) * size, size))
            ids.Add(long.Parse(row["__sort_id"], CultureInfo.InvariantCulture));
        return (ids.ToArray(), summary.Total, page);
    }

    private async Task<SqlProjectionSelection> FormalNativeProjectionAsync(string code,
        IReadOnlyDictionary<string, string> filters, CancellationToken ct, bool exporting, bool catalog = false)
    {
        code = code.ToUpperInvariant();
        var entity = code switch
        {
            "LIST_ORGANIZATION_UNITS" => nameof(OrganizationUnit), "LIST_ORGANIZATION_UNIT_TYPES" => nameof(OrganizationUnitType),
            "LIST_BUSINESS_PROCESSES" => nameof(BusinessProcess), "LIST_COST_CENTERS" => nameof(CostCenter),
            "LIST_POSITIONS" => nameof(Position), "LIST_LABOR_ROLES" => nameof(LaborRole),
            _ => throw new ArgumentException("El listado de Organización Formal no está disponible.")
        };
        var fields = new Dictionary<string, string>
        {
            ["__sort_id"] = "CONVERT(nvarchar(32),e.Id)", ["__public_id"] = "LOWER(CONVERT(nvarchar(36),e.PublicId))",
            ["nombre"] = "e.Name", ["codigo"] = "e.Code", ["estado"] = NativeLabel("e.Status", NativeStatuses, StatusLabel),
            ["tareas_pendientes"] = "N''", ["__sort_governance"] = "N''"
        };
        var from = "sataxis." + entity + " e";
        var unitTable = entity == nameof(OrganizationUnit) && (catalog || OptionalReportFilter(filters, "catalogScope") == "table");
        var searchFields = new List<string> { "e.Name", "e.Code" };
        if (entity != nameof(CostCenter)) searchFields.Add("e.Description");
        if (entity == nameof(OrganizationUnit))
        {
            from += " LEFT JOIN sataxis.OrganizationUnitType t ON t.Id=e.OrganizationUnitTypeId LEFT JOIN sataxis.Person p ON p.Id=e.ResponsiblePersonId";
            fields["tipo"] = "COALESCE(NULLIF(t.Name,N''),N'—')";
            fields["__sort_tipo"] = "COALESCE(t.Name,N'')";
            fields["__sort_responsable"] = "TRIM(COALESCE(p.FirstName,N'')+N' '+COALESCE(p.LastName,N''))";
            fields["responsable"] = "COALESCE(NULLIF(" + fields["__sort_responsable"] + ",N''),N'Sin responsable')";
            searchFields.Add("t.Name");
            if (unitTable)
            {
                // El catálogo usa los mismos catálogos de Personas/Empresas que
                // el consumidor anterior; un registro eliminado no aporta etiqueta.
                from += " AND p.IsDeleted=0 LEFT JOIN sataxis.Company company ON company.Id=e.CompanyId AND company.IsDeleted=0";
                fields["__sort_responsable"] = "COALESCE(p.FirstName,N'')+N' '+COALESCE(p.LastName,N'')";
                fields["__catalog_person_code"] = "COALESCE(p.EmployeeNumber,N'')";
                fields["__catalog_company"] = "COALESCE(company.Name,N'')";
                fields["__catalog_created_at"] = "CONVERT(nvarchar(48),e.CreatedAt,127)";
                fields["__catalog_updated_at"] = "CONVERT(nvarchar(48),e.UpdatedAt,127)";
                fields["__catalog_status"] = "CASE WHEN EXISTS(SELECT 1 FROM sataxis.ExecutionQueueItem task WHERE task.IsDeleted=0"
                    + " AND task.EntityType=" + ReportSqlLiteral(nameof(OrganizationUnit)) + " AND task.EntityId=e.Id AND task.JobType=" + ReportSqlLiteral(ExecutionQueueTypes.FormalOrganizationLifecycle)
                    + " AND task.OperationType=" + ReportSqlLiteral(ExecutionOperationTypes.Delete) + " AND task.Status IN("
                    + string.Join(',', new[] { ExecutionQueueStatuses.Paused, ExecutionQueueStatuses.Scheduled, ExecutionQueueStatuses.Queued,
                        ExecutionQueueStatuses.Retry, ExecutionQueueStatuses.Running }.Select(ReportSqlLiteral)) + "))"
                    + " THEN N'Eliminación pendiente' WHEN e.Status=N'Active' THEN N'Activo' ELSE N'Inactivo' END";
            }
        }
        if (entity == nameof(Position))
        {
            from += " LEFT JOIN sataxis.Person p ON p.Id=e.ResponsiblePersonId";
            fields["__sort_responsable"] = "TRIM(COALESCE(p.FirstName,N'')+N' '+COALESCE(p.LastName,N''))";
            fields["responsable"] = "COALESCE(NULLIF(" + fields["__sort_responsable"] + ",N''),N'Sin asignar')";
        }
        if (entity is nameof(Position) or nameof(LaborRole))
        {
            fields["criticidad"] = NativeLabel("e.Criticality", NativeLevels, SeverityLabel);
            fields["__sort_criticidad"] = "CONVERT(nvarchar(32),CASE UPPER(TRIM(e.Criticality)) WHEN N'LOW' THEN 1 WHEN N'BAJA' THEN 1 WHEN N'MEDIUM' THEN 2 WHEN N'MEDIA' THEN 2 WHEN N'HIGH' THEN 3 WHEN N'ALTA' THEN 3 WHEN N'CRITICAL' THEN 4 WHEN N'CRÍTICA' THEN 4 WHEN N'CRITICA' THEN 4 ELSE 0 END)";
        }
        if (entity == nameof(LaborRole)) fields["modificado"] = "CONVERT(nvarchar(48),COALESCE(e.UpdatedAt,e.CreatedAt),127)";
        var parameters = new Dictionary<string, object?>();
        var where = new List<string> { "e.IsDeleted=0" };
        if ((catalog || OptionalReportFilter(filters,"catalogScope") == "table") && entity == nameof(OrganizationUnit)) where.Add("t.IsDeleted=0");
        var status = NormalizeFormalOrgStatusFilter(filters);
        if (!string.IsNullOrWhiteSpace(status)) { where.Add("e.Status=@formalStatus"); parameters["@formalStatus"] = status; }
        if (unitTable && Guid.TryParse(OptionalReportFilter(filters, "organizationUnitTypeId"), out var organizationUnitTypeId))
        {
            where.Add("t.PublicId=@organizationUnitTypeId");
            parameters["@organizationUnitTypeId"] = organizationUnitTypeId;
        }
        if (unitTable && Guid.TryParse(OptionalReportFilter(filters, "responsiblePersonId"), out var responsiblePersonId))
        {
            where.Add("p.PublicId=@responsiblePersonId");
            parameters["@responsiblePersonId"] = responsiblePersonId;
        }
        var search = OptionalReportFilter(filters, "search")?.Trim();
        if (!string.IsNullOrWhiteSpace(search))
        {
            parameters["@formalSearch"] = search;
            var searchCollation = unitTable ? "Modern_Spanish_100_CI_AS" : "Modern_Spanish_100_CI_AI";
            where.Add("(" + string.Join(" OR ", searchFields.Select(field => "CHARINDEX(@formalSearch," + field + " COLLATE " + searchCollation + ")>0")) + ")");
        }
        var requested = OptionalReportFilter(filters, "sortBy")?.ToLowerInvariant() ?? "name";
        var sort = requested switch
        {
            "code" or "codigo" => "codigo", "typename" or "tipo" when entity == nameof(OrganizationUnit) => "__sort_tipo",
            "responsiblepersonid" or "responsiblepersonname" or "responsable" when fields.ContainsKey("__sort_responsable") => "__sort_responsable",
            "criticality" or "criticidad" when fields.ContainsKey("criticidad") => "__sort_criticidad",
            "updatedat" or "modificado" when entity == nameof(LaborRole) => "modificado",
            "status" or "estado" => "estado", "governance" or "tareas_pendientes" => "tareas_pendientes", _ => "nombre"
        };
        var primary = sort == "__sort_criticidad" ? "TRY_CONVERT(int,__sort_criticidad)"
            : sort == "modificado" ? "TRY_CONVERT(datetimeoffset,modificado)" : null;
        var order = CanonicalListSqlOrder(sort, filters, primaryKey: primary, missing: primary is null ? null : "1=0");
        if (unitTable && requested is not ("governance" or "tareas_pendientes"))
            order = OrganizationUnitTableOrder(requested, filters);
        IReadOnlyDictionary<string, string> aggregates = DefaultStagedListAggregates(fields.Keys.ToArray());
        if (entity is nameof(OrganizationUnit) or nameof(OrganizationUnitType))
        {
            var companies = entity == nameof(OrganizationUnit) ? "COUNT_BIG(CASE WHEN __sort_tipo=N'Empresa' THEN 1 END)" : "CAST(0 AS bigint)";
            aggregates = new Dictionary<string, string>
            {
                ["Filas"] = "COUNT_BIG(*)", ["Activos"] = "COUNT_BIG(CASE WHEN estado=N'Activo' THEN 1 END)",
                ["Empresas"] = companies, ["Unidades organizativas"] = "COUNT_BIG(*)-" + companies, ["Personas"] = "CAST(0 AS bigint)"
            };
        }
        var query = "SELECT " + string.Join(',', fields.Select(pair => pair.Value + " AS " + ReportSqlName(pair.Key)))
            + " FROM " + from + " WHERE " + string.Join(" AND ", where);
        var extra = filters.Where(pair => pair.Key.StartsWith("field_", StringComparison.OrdinalIgnoreCase) || pair.Key.StartsWith("column_", StringComparison.OrdinalIgnoreCase))
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase);
        var selection = SelectProjection(code, new(query, fields.Keys.ToArray(), order, aggregates), extra.Where(pair => !IsGovernanceColumnFilter(pair.Key))
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase), parameters);
        return await WithGovernanceProjectionAsync(code, entity, selection, filters, extra, exporting, ct);
    }

    private static string OrganizationUnitTableOrder(string requested, IReadOnlyDictionary<string, string> filters)
    {
        var direction = OptionalReportFilter(filters, "sortDir")?.Equals("desc", StringComparison.OrdinalIgnoreCase) == true ? "DESC" : "ASC";
        var fields = requested switch
        {
            "typename" or "tipo" => new[] { "__sort_tipo" },
            "companyid" => ["__catalog_company"],
            "responsiblepersonid" or "responsiblepersonname" or "responsable" => ["__sort_responsable", "__catalog_person_code"],
            "status" or "estado" => ["__catalog_status"],
            "createdat" => ["__catalog_created_at"],
            "updatedat" => ["__catalog_updated_at"],
            "code" or "codigo" => ["codigo"],
            _ => ["nombre", "codigo"]
        };
        var instant = requested is "createdat" or "updatedat";
        var expressions = fields.Select(field =>
        {
            var value = ReportSqlTrim(ReportSqlName(field));
            return "CASE WHEN NULLIF(" + value + ",N'') IS NULL THEN 1 ELSE 0 END,"
                + (instant ? "TRY_CONVERT(datetimeoffset," + ReportSqlName(field) + ")" : value + " COLLATE Modern_Spanish_100_CI_AI")
                + " " + direction;
        });
        // Los códigos son únicos. El resto de columnas conserva el desempate
        // por PublicId textual que usaba orderOrganizationUnits en el navegador.
        return string.Join(',', expressions) + ",__public_id COLLATE Latin1_General_100_BIN2";
    }
}
