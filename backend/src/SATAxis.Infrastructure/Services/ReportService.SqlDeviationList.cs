namespace SATAxis.Infrastructure.Services;

public sealed partial class ReportService
{
    private SqlProjectionSelection DeviationListNativeProjection(IReadOnlyDictionary<string, string> filters, bool isoInstants = false)
    {
        // Una fila por desvío. Todas las referencias son 0:1 por su PK;
        // ni detecciones históricas ni remediaciones multiplican la raíz.
        static string TextTrim(string expression) => "TRIM(" + ReportSqlLiteral(SqlWhitespace) + " FROM " + expression + ")";
        var statuses = NativeStatuses.Concat(["Open", "InReview", "RemediationPending", "Remediated", "Excepted", "Accepted"]).Distinct().ToArray();
        var fields = new Dictionary<string, string>
        {
            ["__sort_id"] = "CONVERT(nvarchar(32),d.Id)",
            ["__deviation_id"] = "d.Id",
            ["__raw_status"] = "d.Status",
            ["deteccion"] = "CASE WHEN NULLIF(" + ReportSqlTrim("d.DeviationNumber") + ",N'') IS NULL THEN LEFT(LOWER(CONVERT(nvarchar(36),d.PublicId)),8) ELSE d.DeviationNumber END",
            ["tipo"] = ExactDeviationLabel(ReportSqlTrim("d.DeviationType"),
                ["ExcessAccess", "UnexpectedAccess", "MissingAccess", "OrphanAccount", "MatrixMismatch", "SoDConflict"],
                DeviationTypeLabel, "COALESCE(NULLIF(" + ReportSqlTrim("d.DeviationType") + ",N''),N'Desvío')"),
            ["persona"] = "CASE WHEN person.Id IS NULL THEN N'Sin identidad' ELSE " + TextTrim("CONCAT(person.FirstName,N' ',person.LastName)") + " END",
            ["cuenta"] = "CASE WHEN account.Id IS NULL THEN N'Sin cuenta' ELSE COALESCE(account.Username,N'Sin cuenta') END",
            ["plataforma_tecnica"] = "COALESCE(platform.Name,N'—')", ["aplicacion"] = "COALESCE(app.Name,N'—')",
            ["acceso"] = "CASE WHEN d.TechnicalRoleId IS NOT NULL THEN COALESCE(technicalRole.Name,N'—') WHEN d.TechnicalPermissionId IS NOT NULL THEN COALESCE(permission.Name,N'—') ELSE N'—' END",
            ["criticidad"] = ExactDeviationLabel("d.Severity", ["Critical", "High", "Medium", "Low"], SeverityLabel, ReportSqlValue("d.Severity")),
            ["detectado"] = isoInstants ? "CONVERT(nvarchar(48),COALESCE(d.SourceDetectedAt,d.CreatedAt),127)"
                : ReportSqlDate("COALESCE(d.SourceDetectedAt,d.CreatedAt)"),
            ["__sort_detectado"] = "CONVERT(nvarchar(48),COALESCE(d.SourceDetectedAt,d.CreatedAt),127)",
            ["estado"] = ExactDeviationLabel(ReportSqlTrim("d.Status"), statuses,
                DeviationStatusLabel, ReportSqlValue(ReportSqlTrim("d.Status")))
        };
        var timeZone = RequiredReportTimeZone().Id;
        if (TimeZoneInfo.TryConvertIanaIdToWindowsId(timeZone, out var windowsZone)) timeZone = windowsZone;
        var parameters = new Dictionary<string, object?> { ["@reportTimeZone"] = timeZone };
        var where = new List<string> { "d.IsDeleted=0" };
        var personId = TryGuidFilter(filters, "personId");
        var applicationId = TryGuidFilter(filters, "businessApplicationId");
        var campaignId = TryGuidFilter(filters, "campaignId", "certificationCampaignId");
        if (personId.HasValue)
        {
            parameters["@deviation_person_id"] = personId.Value;
            where.Add("person.PublicId=@deviation_person_id");
        }
        if (applicationId.HasValue)
        {
            parameters["@deviation_application_id"] = applicationId.Value;
            where.Add("app.PublicId=@deviation_application_id");
        }
        if (campaignId.HasValue)
        {
            parameters["@deviation_campaign_id"] = campaignId.Value;
            where.Add("campaign.PublicId=@deviation_campaign_id");
        }
        foreach (var (key, column) in new[] { ("status", "Status"), ("criticality", "Severity") })
        {
            var value = OptionalReportFilter(filters, key)?.Trim();
            if (string.IsNullOrWhiteSpace(value) || value.Equals("all", StringComparison.OrdinalIgnoreCase)) continue;
            parameters["@deviation_" + key] = value; where.Add("d." + column + "=@deviation_" + key);
        }
        var query = "SELECT " + string.Join(',', fields.Select(pair => pair.Value + " AS " + ReportSqlName(pair.Key)))
            + " FROM sataxis.AccessDeviation d LEFT JOIN sataxis.Person person ON person.Id=d.PersonId"
            + " LEFT JOIN sataxis.Account account ON account.Id=d.AccountId LEFT JOIN sataxis.TechnicalPlatform platform ON platform.Id=d.TechnicalPlatformId"
            + " LEFT JOIN sataxis.BusinessApplication app ON app.Id=d.BusinessApplicationId LEFT JOIN sataxis.TechnicalRole technicalRole ON technicalRole.Id=d.TechnicalRoleId"
            + " LEFT JOIN sataxis.TechnicalPermission permission ON permission.Id=d.TechnicalPermissionId"
            + " LEFT JOIN sataxis.CertificationCampaign campaign ON campaign.Id=d.CertificationCampaignId WHERE " + string.Join(" AND ", where);
        var sort = OptionalReportFilter(filters, "sortBy")?.Trim().ToLowerInvariant() switch
        {
            "severity" or "criticidad" => "criticidad", "person" or "persona" => "persona",
            "status" or "estado" => "estado", "type" or "tipo" => "tipo", _ => "detectado"
        };
        var direction = OptionalReportFilter(filters, "sortDir")?.Equals("asc", StringComparison.OrdinalIgnoreCase) == true ? "ASC" : "DESC";
        var primary = sort == "detectado" ? "TRY_CONVERT(datetimeoffset,__sort_detectado)"
            : sort == "criticidad" ? ReportSqlCriticalityRank("criticidad") : TextTrim(ReportSqlName(sort)) + " COLLATE Modern_Spanish_100_CI_AI";
        var order = (sort == "criticidad" ? "" : "CASE WHEN NULLIF(" + TextTrim(ReportSqlName(sort)) + ",N'') IS NULL THEN 1 ELSE 0 END,")
            + primary + " " + direction + ",TRY_CONVERT(bigint,__sort_id)";
        // Conservar los indicadores anteriores. La columna visible se llama
        // criticidad; el indicador histórico Críticos/Altos consulta severidad.
        string StateCount(params string[] candidates)
        {
            // Traducir después de agrupar los estados crudos evita repetir la
            // presentación por cada desvío. BIN2 y longitud mantienen casos y
            // espacios distintos, incluso para estados desconocidos.
            var label = ExactDeviationLabel(ReportSqlTrim("states.RawStatus"), statuses,
                DeviationStatusLabel, ReportSqlValue(ReportSqlTrim("states.RawStatus")));
            return "(SELECT COALESCE(SUM(states.Occurrences),0) FROM (SELECT __raw_status COLLATE Latin1_General_100_BIN2 RawStatus,"
                + "COUNT_BIG(*) Occurrences FROM ReportRows GROUP BY __raw_status COLLATE Latin1_General_100_BIN2,DATALENGTH(__raw_status)) states"
                + " CROSS APPLY(SELECT " + label + " AS Estado) translated WHERE " + ReportSqlContainsAny("translated.Estado", candidates) + ")";
        }
        var aggregates = new Dictionary<string, string>
        {
            ["Detecciones"] = "COUNT_BIG(*)", ["Críticos/Altos"] = "CAST(0 AS bigint)",
            ["Abiertos"] = StateCount("Abierto", "Open", "Pendiente", "Review"),
            ["Remediados"] = StateCount("Remediado", "Verificada", "Cerrado", "Closed"),
            ["Personas"] = "COUNT_BIG(DISTINCT CASE WHEN persona<>N'—' AND NOT " + ReportSqlContainsAny("persona", "no identificada", "sin identificar")
                + " THEN UPPER(persona) COLLATE Latin1_General_100_BIN2 END)"
        };
        var extra = filters.Where(pair => pair.Key.StartsWith("field_", StringComparison.OrdinalIgnoreCase)
            || pair.Key.StartsWith("column_", StringComparison.OrdinalIgnoreCase)).ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase);
        return SelectProjection("LIST_ACCESS_DEVIATIONS", new(query, fields.Keys.ToArray(), order, aggregates), extra, parameters)
            with { SeparateAggregates = true };
    }

    private async Task<SqlProjectionSelection> PrepareScalarExportKeysAsync(SqlProjectionSelection selection, string keyColumn, CancellationToken ct,
        SqlProjection? scalarSource = null)
    {
        // Ordenar sólo las claves evita que cada join y el orden final arrastren
        // todas las celdas anchas. El Snapshot conserva el conjunto y su orden.
        var table = ReportSqlName("#ReportExportKeys_" + Guid.NewGuid().ToString("N"));
        var sqlKey = ReportSqlName(keyColumn);
        var previousRelease = selection.Release;
        async ValueTask Release()
        {
            try
            {
                await using var drop = ProjectionCommand("DROP TABLE IF EXISTS " + table + ";", new Dictionary<string, object?>());
                drop.CommandTimeout = 5;
                await drop.ExecuteNonQueryAsync(CancellationToken.None);
            }
            catch { /* El rollback o el cierre también retiran la temporal sin ocultar el error original. */ }
            finally { if (previousRelease is not null) await previousRelease(); }
        }
        try
        {
            // Sin parámetros: la temporal debe pertenecer a esta conexión,
            // no al ámbito de un sp_executesql que termina con el CREATE.
            await using (var create = ProjectionCommand("CREATE TABLE " + table
                + "(Ordinal bigint NOT NULL PRIMARY KEY,RowId bigint NOT NULL UNIQUE);", new Dictionary<string, object?>()))
                await create.ExecuteNonQueryAsync(ct);
            await using (var insert = ProjectionCommand(ProjectionCte(selection) + "INSERT INTO " + table
                + "(Ordinal,RowId) SELECT ROW_NUMBER() OVER(ORDER BY " + selection.Order
                + ")," + sqlKey + " FROM ReportRows;", selection.Parameters))
                await insert.ExecuteNonQueryAsync(ct);
            // Los filtros locales ya determinaron las claves. Transportar ISO
            // permite localizar la celda una vez en el presentador compartido.
            var readSource = scalarSource ?? selection.Source;
            return selection with
            {
                Source = readSource with
                {
                    Query = "SELECT source.*,keys.Ordinal AS __export_ordinal FROM (" + readSource.Query + ") source JOIN "
                        + table + " keys ON keys.RowId=source." + sqlKey,
                    Columns = readSource.Columns.Concat(["__export_ordinal"]).ToArray()
                },
                Predicate = "1=1",
                Order = "__export_ordinal",
                ExportOrdinalColumn = "__export_ordinal",
                Release = Release,
                TemporaryTable = table
            };
        }
        catch { await Release(); throw; }
    }

    private static string ExactDeviationLabel(string expression, IEnumerable<string> values, Func<string, string> label, string fallback)
        // Misma comparación exacta de Auditoría: caso y longitud de bytes.
        // Evita concatenar un LOB con un centinela para cada comparación.
        => "CASE " + string.Join(' ', values.Select(value => "WHEN " + expression + " COLLATE Latin1_General_100_BIN2="
            + ReportSqlLiteral(value) + " AND DATALENGTH(" + expression + ")=DATALENGTH(" + ReportSqlLiteral(value)
            + ") THEN " + ReportSqlLiteral(label(value))))
            + " ELSE " + fallback + " END";
}
