using System.Globalization;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ReportService
{
    // El catálogo y el reporte comparten la selección SQL de claves. El DTO de
    // catálogo conserva su hidratación y nunca materializa todas las filas para ordenar.
    internal async Task<(long[] Ids, int Total, int Page)> ReadTechnicalCatalogKeyPageAsync(bool roles,
        string? search, Guid? applicationId, Guid? connectorId, string? status,
        int page, int size, string? direction, CancellationToken ct)
    {
        var code = roles ? "LIST_TECHNICAL_ROLES" : "LIST_TECHNICAL_PERMISSIONS";
        var filters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        { ["sortBy"] = "governance", ["sortDir"] = direction ?? "asc", ["selectedColumns"] = "nombre", ["status"] = status ?? "all" };
        if (!string.IsNullOrWhiteSpace(search)) filters["search"] = search;
        if (applicationId.HasValue) filters["businessApplicationId"] = applicationId.Value.ToString();
        if (connectorId.HasValue) filters["connectorId"] = connectorId.Value.ToString();
        var result = await ReadTechnicalListKeyPageAsync(code, filters, page, size, ct);
        return (result.Ids, result.Total, result.Page);
    }

    internal sealed record TechnicalListKeyPage(long[] Ids, int Total, int Page, IReadOnlyDictionary<long, string> Environments);

    internal async Task<TechnicalListKeyPage> ReadTechnicalListKeyPageAsync(string code, IReadOnlyDictionary<string, string> filters,
        int page, int size, CancellationToken ct)
    {
        await using var selection = await TechnicalNativeProjectionAsync(code, filters, ct, exporting: false);
        var summary = await ReadProjectionSummaryAsync(selection, ct);
        page = Math.Clamp(page, 1, Math.Max(1, (int)Math.Ceiling(summary.Total / (double)size)));
        var ids = new List<long>(size);
        var environments = new Dictionary<long, string>();
        string[] columns = code == "LIST_CONNECTORS" ? ["__sort_id", "ambiente"] : ["__sort_id"];
        await foreach (var row in ReadProjectionRowsAsync(selection, columns, ct, (long)(page - 1) * size, size))
        {
            var id = long.Parse(row["__sort_id"], CultureInfo.InvariantCulture);
            ids.Add(id);
            if (code == "LIST_CONNECTORS") environments[id] = row["ambiente"] == "Validación / QA" ? "QA" : "Production";
        }
        return new(ids.ToArray(), summary.Total, page, environments);
    }

    private static readonly string[] NativeLevels = ["None", "Low", "Medium", "High", "Critical"];
    private static readonly string[] NativeStatuses = ["Active", "Inactive", "Disabled", "Blocked", "Pending", "Completed", "Failed", "Cancelled", "Terminated", "Closed", "Running"];
    private static string NativeLabel(string expression, IEnumerable<string> values, Func<string, string> label)
        => "CASE UPPER(" + ReportSqlTrim(expression) + ") " + string.Join(' ', values.Select(value =>
            "WHEN " + ReportSqlLiteral(value.ToUpperInvariant()) + " THEN " + ReportSqlLiteral(label(value))))
            + " ELSE " + ReportSqlValue(expression) + " END";

    private async Task<SqlProjectionSelection> TechnicalNativeProjectionAsync(string code,
        IReadOnlyDictionary<string, string> filters, CancellationToken ct, bool exporting)
    {
        code = code.ToUpperInvariant();
        var parameters = new Dictionary<string, object?>();
        var where = new List<string> { "e.IsDeleted=0" };
        var fields = new Dictionary<string, string>
        {
            ["__sort_id"] = "CONVERT(nvarchar(32),e.Id)", ["__order_id"] = "CONVERT(nvarchar(32),e.Id)",
            ["__public_id"] = "LOWER(CONVERT(nvarchar(36),e.PublicId))", ["tareas_pendientes"] = "N''",
            ["__sort_governance"] = "N''"
        };
        var search = OptionalReportFilter(filters, "search")?.Trim();
        var status = NormalizeTechnicalCatalogStatusFilter(filters);
        if (!string.IsNullOrWhiteSpace(status)) { parameters["@nativeStatus"] = status; where.Add("e.Status=@nativeStatus"); }
        void Scope(string column, string key, string? alias = null)
        {
            var raw = OptionalReportFilter(filters, key) ?? (alias is null ? null : OptionalReportFilter(filters, alias));
            if (!string.IsNullOrWhiteSpace(raw) && (!Guid.TryParse(raw, out var parsed) || parsed == Guid.Empty))
            { where.Add("1=0"); return; }
            if (Guid.TryParse(raw, out var value) && value != Guid.Empty)
            { var parameter = "@native" + key; parameters[parameter] = value; where.Add(column + "=" + parameter); }
        }
        void Search(params string[] expressions)
        {
            if (string.IsNullOrWhiteSpace(search)) return;
            parameters["@nativeSearch"] = search;
            where.Add("(" + string.Join(" OR ", expressions.Select(expression => "CHARINDEX(@nativeSearch," + expression + " COLLATE Latin1_General_100_CI_AS)>0")) + ")");
        }
        void Names()
        {
            fields["nombre"] = "e.Name"; fields["codigo"] = "e.Code";
            fields["estado"] = NativeLabel("e.Status", NativeStatuses, StatusLabel);
        }
        var connectionTypes = new[] { "ActiveDirectoryLdap", "SqlServer", "OracleDatabase", "PostgreSql", "MySql", "Db2", "GenericOdbc", "GenericDatabase", "PowerShell", "CommandLine", "SapRoles", "SapHr", "SapHana", "SapSuccessFactors", "AS400Adapter", "TestData" };
        string FullName(string alias) => ReportSqlTrim("CONCAT(" + alias + ".FirstName,N' '," + alias + ".LastName)");
        string Owner(string key, string alias) => "CASE WHEN e." + key + " IS NULL THEN N'Sin responsable' WHEN " + alias + ".Id IS NULL THEN N'Responsable no disponible' ELSE COALESCE(NULLIF(CONCAT_WS(N' · ',NULLIF(" + FullName(alias) + ",N''),NULLIF(" + ReportSqlTrim(alias + ".EmployeeNumber") + ",N'')),N''),N'Responsable no disponible') END";
        string from; string entityType;
        switch (code)
        {
            case "LIST_APPLICATIONS":
                entityType = "BusinessApplication"; Names();
                from = "sataxis.BusinessApplication e";
                fields["procesos_negocio"] = "COALESCE((SELECT STRING_AGG(CONVERT(nvarchar(max),p.Name),N' · ') WITHIN GROUP(ORDER BY p.Name,p.Code,l.Id) FROM sataxis.BusinessApplicationBusinessProcess l JOIN sataxis.BusinessProcess p ON p.Id=l.BusinessProcessId AND p.IsDeleted=0 WHERE l.BusinessApplicationId=e.Id AND l.IsDeleted=0),N'')";
                fields["criticidad"] = NativeLabel("e.Criticality", NativeLevels, SeverityLabel);
                fields["__sort_estado"] = fields["estado"];
                fields["__sort_criticidad"] = NativeLabel("e.Criticality", NativeLevels, v => CatalogLevelDisplayOrdering.SortValues(v).Label);
                fields["__sort_criticidad_known"] = "CASE WHEN UPPER(e.Criticality) IN(N'NONE',N'LOW',N'MEDIUM',N'HIGH',N'CRITICAL') THEN N'1' ELSE N'0' END";
                fields["__sort_criticidad_empty"] = "CASE WHEN NULLIF(" + ReportSqlTrim("e.Criticality") + ",N'') IS NULL THEN N'1' ELSE N'0' END";
                var process = OptionalReportFilter(filters, "businessProcessId") ?? OptionalReportFilter(filters, "proceso_negocio");
                if (Guid.TryParse(process, out var processId) && processId != Guid.Empty)
                {
                    parameters["@nativeProcess"] = processId;
                    where.Add("EXISTS(SELECT 1 FROM sataxis.BusinessApplicationBusinessProcess l JOIN sataxis.BusinessProcess p ON p.Id=l.BusinessProcessId AND p.IsDeleted=0 WHERE l.BusinessApplicationId=e.Id AND l.IsDeleted=0 AND p.PublicId=@nativeProcess)");
                }
                Search("e.Code", "e.Name"); break;
            case "LIST_TECHNICAL_PLATFORMS":
                entityType = "TechnicalPlatform"; Names();
                from = "sataxis.TechnicalPlatform e LEFT JOIN sataxis.Person ot ON ot.Id=e.TechnicalOwnerPersonId AND ot.IsDeleted=0 LEFT JOIN sataxis.Person ofu ON ofu.Id=e.FunctionalOwnerPersonId AND ofu.IsDeleted=0 LEFT JOIN sataxis.Person os ON os.Id=e.SecurityOwnerPersonId AND os.IsDeleted=0";
                fields["tipo"] = NativeLabel("e.Type", ["Directory", "Database", "CoreBanking", "Legacy", "Application", "Infrastructure"], TechnicalPlatformTypeLabel);
                fields["responsable_tecnico"] = Owner("TechnicalOwnerPersonId", "ot");
                fields["responsable_funcional"] = Owner("FunctionalOwnerPersonId", "ofu");
                fields["responsable_seguridad"] = Owner("SecurityOwnerPersonId", "os");
                fields["criticidad"] = NativeLabel("e.Criticality", NativeLevels, SeverityLabel);
                Search("e.Code", "e.Name", "e.Type", fields["tipo"], "e.Description"); break;
            case "LIST_ACCOUNTS":
                entityType = "Account";
                from = "sataxis.Account e LEFT JOIN sataxis.TechnicalPlatform p ON p.Id=e.TechnicalPlatformId AND p.IsDeleted=0 LEFT JOIN sataxis.Person pe ON pe.Id=e.PersonId AND pe.IsDeleted=0";
                fields["cuenta"] = "e.Username"; fields["legajo"] = "COALESCE(NULLIF(pe.EmployeeNumber,N''),N'—')";
                fields["plataforma_tecnica"] = "COALESCE(NULLIF(p.Name,N''),N'Sin plataforma')";
                fields["tipo"] = NativeLabel("e.AccountType", ["Named", "Technical", "Shared", "Service", "Personal"], TechnicalAccountTypeLabel);
                fields["dominio"] = "COALESCE(NULLIF(e.Domain,N''),N'Sin dominio')";
                fields["persona"] = "CASE WHEN e.PersonId IS NULL THEN N'Sin asociar' WHEN pe.Id IS NULL OR NULLIF(" + FullName("pe") + ",N'') IS NULL THEN N'Sin dato' ELSE " + FullName("pe") + " END";
                fields["clasificacion"] = "CASE WHEN e.IsPrivileged=1 THEN N'Privilegiada' ELSE N'Estándar' END";
                fields["estado"] = NativeLabel("e.Status", NativeStatuses, TechnicalAccountStatusLabel);
                Scope("p.PublicId", "technicalPlatformId"); Scope("pe.PublicId", "personId");
                Search("e.Username", fields["dominio"], fields["persona"], "pe.EmployeeNumber", "p.Name", "p.Code"); break;
            case "LIST_TECHNICAL_CONNECTIONS":
                entityType = "TechnicalConnection"; Names();
                from = "sataxis.TechnicalConnection e LEFT JOIN sataxis.TechnicalPlatform p ON p.Id=e.TechnicalPlatformId AND p.IsDeleted=0";
                fields["tipo"] = NativeLabel("e.Type", connectionTypes, TechnicalConnectorTypeLabel);
                fields["plataforma_tecnica"] = "COALESCE(NULLIF(p.Name,N''),N'Sin plataforma')";
                fields["cantidad_conectores"] = "CONVERT(nvarchar(32),(SELECT COUNT_BIG(*) FROM sataxis.Connector c WHERE c.TechnicalConnectionId=e.Id AND c.IsDeleted=0))";
                Scope("p.PublicId", "technicalPlatformId");
                Search("e.Code", "e.Name", "e.Type", fields["tipo"], "e.Description", "p.Name"); break;
            case "LIST_CONNECTORS":
                entityType = "Connector"; Names();
                from = "sataxis.Connector e LEFT JOIN sataxis.TechnicalConnection tc ON tc.Id=e.TechnicalConnectionId AND tc.IsDeleted=0 LEFT JOIN sataxis.TechnicalPlatform p ON p.Id=tc.TechnicalPlatformId AND p.IsDeleted=0";
                fields["tipo"] = NativeLabel("tc.Type", connectionTypes, TechnicalConnectorTypeLabel);
                fields["plataforma_tecnica"] = "COALESCE(NULLIF(p.Name,N''),N'Sin plataforma')";
                fields["conexion"] = "COALESCE(NULLIF(tc.Name,N''),N'Sin conexión')";
                fields["ambiente"] = "CASE WHEN EXISTS(SELECT 1 FROM OPENJSON(CASE WHEN ISJSON(e.OperationalConfigurationJson)=1 THEN e.OperationalConfigurationJson ELSE N'{}' END) j WHERE LOWER(j.[key]) IN(N'mode',N'environment') AND CHARINDEX(N'qa',LOWER(j.value))>0) THEN N'Validación / QA' ELSE N'Producción' END";
                Scope("p.PublicId", "technicalPlatformId"); Scope("tc.PublicId", "technicalConnectionId");
                Search("e.Code", "e.Name", "e.Description"); break;
            case "LIST_TECHNICAL_PERMISSIONS":
            case "LIST_TECHNICAL_ROLES":
                var roles = code == "LIST_TECHNICAL_ROLES";
                entityType = roles ? "TechnicalRole" : "TechnicalPermission"; Names();
                from = "sataxis." + entityType + " e LEFT JOIN sataxis.BusinessApplication a ON a.Id=e.BusinessApplicationId LEFT JOIN sataxis.Connector c ON c.Id=e.ConnectorId LEFT JOIN sataxis.TechnicalConnection tc ON tc.Id=c.TechnicalConnectionId LEFT JOIN sataxis.TechnicalPlatform p ON p.Id=tc.TechnicalPlatformId";
                if (roles)
                    where.Add("(e.MaterializationMode=N'LogicalContainer' OR (e.MaterializationMode=N'PlatformEntitlement' AND a.Id IS NOT NULL AND a.IsDeleted=0 AND c.Id IS NOT NULL AND c.IsDeleted=0 AND p.Id IS NOT NULL AND p.IsDeleted=0))");
                else
                {
                    from += " JOIN sataxis.TechnicalAccessResource re ON re.Id=e.TechnicalAccessResourceId";
                    where.Add("a.IsDeleted=0 AND c.IsDeleted=0 AND p.IsDeleted=0 AND re.IsDeleted=0 AND re.TechnicalConnectionId=tc.Id AND EXISTS(SELECT 1 FROM sataxis.BusinessApplicationConnector b WHERE b.IsDeleted=0 AND b.BusinessApplicationId=a.Id AND b.ConnectorId=c.Id)");
                }
                fields["plataforma_tecnica"] = "COALESCE(NULLIF(p.Name,N''),N'—')";
                fields["aplicacion"] = "COALESCE(NULLIF(a.Name,N''),N'—')"; fields["conector"] = "COALESCE(NULLIF(c.Name,N''),N'—')";
                fields["criticidad"] = NativeLabel("e.Criticality", NativeLevels, SeverityLabel);
                fields["__sort_platform"] = "p.Name"; fields["__sort_application"] = "a.Name"; fields["__sort_connector"] = "c.Name";
                fields["__sort_status"] = NativeLabel("e.Status", NativeStatuses, StatusLabel);
                fields["__sort_criticality"] = NativeLabel("e.Criticality", NativeLevels, v => v.ToUpperInvariant() switch { "HIGH" => "Alta", "LOW" => "Baja", "CRITICAL" => "Crítica", "NONE" => "Ninguna", _ => "Media" });
                if (roles)
                {
                    var destination = TechnicalRoleDestinationSql.Predicate("e.Id", filters, parameters);
                    if (destination is not null) where.Add(destination);
                }
                else { Scope("a.PublicId", "businessApplicationId"); Scope("c.PublicId", "connectorId"); }
                Search(roles ? ["e.Name", "e.Code", "e.Description", "p.Name", "a.Name", "c.Name"] : ["e.Name", "e.Code", "e.Description", "e.Action", "re.ResourcePath", "p.Name", "a.Name", "c.Name"]);
                break;
            default: throw new ArgumentException("La familia no pertenece al catálogo técnico.");
        }
        var columns = fields.Keys.ToArray();
        var query = "SELECT " + string.Join(',', fields.Select(p => p.Value + " AS " + ReportSqlName(p.Key))) + " FROM " + from + " WHERE " + string.Join(" AND ", where);
        var extra = filters.Where(p => p.Key.StartsWith("column_", StringComparison.OrdinalIgnoreCase) || p.Key.StartsWith("field_", StringComparison.OrdinalIgnoreCase))
            .ToDictionary(p => p.Key, p => p.Value, StringComparer.OrdinalIgnoreCase);
        var source = new SqlProjection(query, columns, NativeTechnicalOrder(code, filters), DefaultStagedListAggregates(columns));
        var selection = SelectProjection(code, source, extra.Where(p => !IsGovernanceColumnFilter(p.Key))
            .ToDictionary(p => p.Key, p => p.Value, StringComparer.OrdinalIgnoreCase), parameters)
            with { SeparateAggregates = code == "LIST_ACCOUNTS" };
        return await WithGovernanceProjectionAsync(code, entityType, selection, filters, extra, exporting, ct);
    }

    // Contar cada DISTINCT por separado evita combinar los grupos mediante spools.
    // Se conserva exactamente la expresión canónica y el corte Snapshot del llamador.
    private async Task<(int Total, IReadOnlyDictionary<string, string> Kpis)> ReadSeparateProjectionSummaryAsync(
        SqlProjectionSelection selection, CancellationToken ct)
    {
        var sql = ProjectionCte(selection) + "SELECT (SELECT COUNT_BIG(*) FROM ReportRows) AS [Total]"
            + string.Concat(selection.Source.Aggregates.Select(pair =>
                $",(SELECT TOP(1) {pair.Value} FROM ReportRows) AS {ReportSqlName(pair.Key)}")) + ";";
        await using var command = ProjectionCommand(sql, selection.Parameters);
        await using var reader = await command.ExecuteReaderAsync(ct);
        await reader.ReadAsync(ct);
        var total = checked((int)reader.GetInt64(0));
        var kpis = new Dictionary<string, string>();
        for (var index = 1; index < reader.FieldCount; index++)
            kpis[reader.GetName(index)] = reader.IsDBNull(index) ? "0"
                : Convert.ToString(reader.GetValue(index), CultureInfo.InvariantCulture) ?? "0";
        return (total, kpis);
    }

    private static string NativeTechnicalOrder(string code, IReadOnlyDictionary<string, string> filters)
    {
        var requested = OptionalReportFilter(filters, "sortBy")?.Trim().ToLowerInvariant();
        var direction = OptionalReportFilter(filters, "sortDir")?.Equals("desc", StringComparison.OrdinalIgnoreCase) == true ? "DESC" : "ASC";
        if (requested is "governance" or "tareas_pendientes")
        {
            var field = code is "LIST_APPLICATIONS" or "LIST_TECHNICAL_ROLES" or "LIST_TECHNICAL_PERMISSIONS"
                ? "__sort_governance" : "tareas_pendientes";
            var secondary = code == "LIST_ACCOUNTS" ? "cuenta" : "nombre";
            return $"CASE WHEN DATALENGTH([{field}])=0 THEN 1 ELSE 0 END,[{field}] COLLATE Modern_Spanish_100_CI_AS {direction},[{secondary}] COLLATE Modern_Spanish_100_CI_AS,TRY_CONVERT(bigint,__sort_id)";
        }
        if (code == "LIST_APPLICATIONS")
        {
            var order = ApplicationListSortField(requested ?? "") switch
            {
                "code" => "codigo COLLATE DATABASE_DEFAULT " + direction,
                "status" => "__sort_estado COLLATE DATABASE_DEFAULT " + direction,
                "criticality" => "TRY_CONVERT(int,__sort_criticidad_empty),TRY_CONVERT(int,__sort_criticidad_known) DESC,__sort_criticidad COLLATE DATABASE_DEFAULT " + direction,
                _ => "CASE WHEN nombre=N'' THEN 1 ELSE 0 END,nombre COLLATE DATABASE_DEFAULT " + direction + ",CASE WHEN codigo=N'' THEN 1 ELSE 0 END,codigo COLLATE DATABASE_DEFAULT " + direction
            };
            return order + ",TRY_CONVERT(bigint,__sort_id)";
        }
        if (code is "LIST_TECHNICAL_ROLES" or "LIST_TECHNICAL_PERMISSIONS")
        {
            var field = requested switch { "technicalplatformname" => "__sort_platform", "applicationname" => "__sort_application", "connectorname" => "__sort_connector", "criticality" => "__sort_criticality", "status" => "__sort_status", _ => "nombre" };
            return ReportSqlName(field) + " COLLATE DATABASE_DEFAULT " + direction + (field == "nombre" ? "" : ",nombre COLLATE DATABASE_DEFAULT") + ",TRY_CONVERT(bigint,__sort_id)";
        }
        var sort = (code, requested) switch
        {
            ("LIST_TECHNICAL_PLATFORMS", "technicalownerpersonid" or "responsable_tecnico") => "responsable_tecnico",
            ("LIST_TECHNICAL_PLATFORMS", "functionalownerpersonid" or "responsable_funcional") => "responsable_funcional",
            ("LIST_TECHNICAL_PLATFORMS", "securityownerpersonid" or "responsable_seguridad") => "responsable_seguridad",
            ("LIST_TECHNICAL_PLATFORMS", "criticality" or "criticidad") => "criticidad",
            ("LIST_ACCOUNTS", "technicalplatform" or "plataforma_tecnica") => "plataforma_tecnica",
            ("LIST_ACCOUNTS", "accounttype" or "tipo") => "tipo",
            ("LIST_ACCOUNTS", "domain" or "dominio") => "dominio",
            ("LIST_ACCOUNTS", "person" or "persona") => "persona",
            ("LIST_ACCOUNTS", "isprivileged" or "clasificacion") => "clasificacion",
            ("LIST_ACCOUNTS", "status" or "estado") => "estado",
            ("LIST_ACCOUNTS", _) => "cuenta",
            (_, "type" or "tipo") => "tipo",
            (_, "platform" or "plataforma_tecnica") when code != "LIST_TECHNICAL_PLATFORMS" => "plataforma_tecnica",
            ("LIST_TECHNICAL_CONNECTIONS", "connectorcount" or "cantidad_conectores") => "cantidad_conectores",
            ("LIST_CONNECTORS", "connection" or "conexion") => "conexion",
            ("LIST_CONNECTORS", "environment" or "ambiente") => "ambiente",
            (_, "status" or "estado") => "estado", (_, "code" or "codigo") => "codigo", _ => "nombre"
        };
        var key = sort switch
        {
            "criticidad" => "CASE UPPER(" + ReportSqlTrim("criticidad") + ") WHEN N'BAJA' THEN 1 WHEN N'MEDIA' THEN 2 WHEN N'ALTA' THEN 3 WHEN N'CRÍTICA' THEN 4 ELSE 0 END",
            "clasificacion" => "CASE WHEN clasificacion=N'Privilegiada' THEN 1 ELSE 0 END",
            "cantidad_conectores" => "TRY_CONVERT(bigint,cantidad_conectores)", _ => null
        };
        return CanonicalListSqlOrder(sort, filters, code == "LIST_ACCOUNTS" ? "cuenta" : "nombre", key, key is null ? null : "1=0");
    }

}
