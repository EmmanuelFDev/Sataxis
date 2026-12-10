using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ReportService
{
    private SqlProjectionSelection DetectionNativeProjection(IReadOnlyDictionary<string, string> filters,
        DateTimeOffset? from, DateTimeOffset? to, IReadOnlyDictionary<string, string> aggregates, bool isoInstants = false)
    {
        static string Trim(string expression) => "TRIM(" + ReportSqlLiteral(SqlWhitespace) + " FROM " + expression + ")";
        static string OrBlank(string expression, string fallback) => "CASE WHEN NULLIF(" + Trim(expression)
            + ",N'') IS NULL THEN " + ReportSqlLiteral(fallback) + " ELSE " + expression + " END";
        static string UsableName(string expression) => "CASE WHEN UPPER(" + Trim(expression)
            + ") COLLATE Latin1_General_100_BIN2 IN(N'',N'—',N'-',N'NULL') THEN NULL ELSE " + Trim(expression) + " END";
        string Date(string expression) => isoInstants ? "CONVERT(nvarchar(48)," + expression + ",127)" : ReportSqlDate(expression);
        var findingText = "LOWER(CONCAT(deviation.DeviationType,N' ',problem.Status)) COLLATE Latin1_General_100_BIN2";
        string Has(string value) => "CHARINDEX(" + ReportSqlLiteral(value) + "," + findingText + ")>0";
        var finding = "CASE WHEN deviation.DeviationType COLLATE Latin1_General_100_BIN2="
            + ReportSqlLiteral(AccessDeviationTypes.UnknownExternalAccess) + " AND DATALENGTH(deviation.DeviationType)=DATALENGTH("
            + ReportSqlLiteral(AccessDeviationTypes.UnknownExternalAccess) + ") THEN N'Acceso externo sin correlación'"
            + " WHEN " + Has("sod") + " THEN N'Exceso de privilegios'"
            + " WHEN " + Has("unauthorized") + " OR " + Has("revoked") + " THEN N'Acceso indebido detectado'"
            + " WHEN " + Has("missing") + " THEN N'Rol requerido faltante'"
            + " WHEN " + Has("terminated") + " THEN N'Usuario dado de baja con acceso'"
            + " WHEN " + Has("orphan") + " THEN N'Cuenta huérfana'"
            + " WHEN " + Has("matrix") + " OR " + Has("mismatch") + " THEN N'Fuera del perfil esperado'"
            + " ELSE N'Rol no justificado' END";
        string[] statuses = [AccessDeviationStatuses.Open, AccessDeviationStatuses.InReview,
            AccessDeviationStatuses.PendingRemediation, AccessDeviationStatuses.Remediated,
            AccessDeviationStatuses.FalsePositive, AccessDeviationStatuses.AcceptedRisk, AccessDeviationStatuses.Closed,
            "Active", "Inactive", "Terminated", "Completed", "Running", "Pending"];
        var evidenceDate = ReportSqlDate("detection.EvidenceAt");
        var personName = Trim("CONCAT(person.FirstName,N' ',person.LastName)");
        var fields = new Dictionary<string, string>
        {
            ["__sort_id"] = "RIGHT(REPLICATE(N'0',20)+CONVERT(nvarchar(20),detection.Id),20)",
            ["__default_date"] = "CONVERT(nvarchar(48),detection.DetectedAt,127)",
            ["__detection_id"] = "detection.Id",
            ["deteccion"] = "LOWER(CONVERT(nvarchar(36),detection.PublicId))",
            ["detectado"] = Date("detection.DetectedAt"), ["evidencia_fecha"] = Date("detection.EvidenceAt"),
            ["origen"] = OrBlank("detection.OriginKey", "—"),
            ["resultado_comparacion"] = OrBlank("detection.ComparisonResult", "—"),
            ["desvio"] = "problem.CaseNumber", ["codigo"] = "problem.CaseNumber",
            ["persona"] = "CASE WHEN person.Id IS NULL THEN N'—' WHEN NULLIF(" + personName
                + ",N'') IS NULL THEN person.EmployeeNumber ELSE " + personName + " END",
            ["legajo"] = "COALESCE(person.EmployeeNumber,N'—')", ["cuenta"] = "COALESCE(account.Username,N'—')",
            ["plataforma_tecnica"] = "COALESCE(platform.Name,N'—')", ["aplicacion"] = "COALESCE(app.Name,N'—')",
            ["rol"] = "COALESCE(technicalRole.Name,N'—')", ["permiso"] = "COALESCE(permission.Name,N'—')",
            ["rol_permiso"] = "COALESCE(" + UsableName("technicalRole.Name") + "," + UsableName("permission.Name") + ",N'—')",
            ["tipo_objetivo"] = "CASE WHEN technicalRole.Id IS NOT NULL THEN N'Rol Técnico' WHEN permission.Id IS NOT NULL THEN N'Permiso Técnico' ELSE N'Acceso técnico' END",
            ["tipo"] = finding, ["hallazgo"] = finding,
            ["estado"] = ExactDeviationLabel("problem.Status", statuses, TranslateAccessDeviationStatus, ReportSqlValue("problem.Status")),
            ["severidad"] = ExactDeviationLabel("detection.Severity", ["Critical", "High", "Medium", "Low"], SeverityLabel, ReportSqlValue("detection.Severity")),
            ["descripcion"] = "detection.Description", ["detalle"] = "detection.Description",
            ["recomendacion"] = OrBlank("deviation.RecommendedAction", "Solicitar justificación o regularizar acceso"),
            ["vencimiento"] = Date("problem.DueDate"), ["modificado"] = Date("deviation.UpdatedAt"),
            ["creado"] = Date("detection.CreatedAt"),
            ["evidencia"] = "CASE WHEN NULLIF(" + Trim("detection.OriginKey") + ",N'') IS NULL THEN "
                + evidenceDate + " ELSE detection.OriginKey+N' · '+" + evidenceDate + " END"
        };
        var query = "SELECT " + string.Join(',', fields.Select(pair => pair.Value + " AS " + ReportSqlName(pair.Key)))
            + " FROM sataxis.AccessDeviationDetection detection JOIN sataxis.AccessDeviation deviation ON deviation.Id=detection.AccessDeviationId"
            + " JOIN sataxis.AccessDeviationCase problem ON problem.Id=detection.AccessDeviationCaseId"
            + " LEFT JOIN sataxis.Account account ON account.Id=deviation.AccountId"
            + " LEFT JOIN sataxis.Person person ON person.Id=COALESCE(deviation.PersonId,account.PersonId)"
            + " LEFT JOIN sataxis.TechnicalPlatform platform ON platform.Id=COALESCE(deviation.TechnicalPlatformId,account.TechnicalPlatformId)"
            + " LEFT JOIN sataxis.BusinessApplication app ON app.Id=deviation.BusinessApplicationId"
            + " LEFT JOIN sataxis.TechnicalRole technicalRole ON technicalRole.Id=deviation.TechnicalRoleId"
            + " LEFT JOIN sataxis.TechnicalPermission permission ON permission.Id=deviation.TechnicalPermissionId"
            + " WHERE detection.IsDeleted=0 AND deviation.IsDeleted=0 AND problem.IsDeleted=0"
            + " AND (@dateFrom IS NULL OR detection.DetectedAt>=@dateFrom) AND (@dateTo IS NULL OR detection.DetectedAt<=@dateTo)";
        var timeZone = RequiredReportTimeZone().Id;
        if (TimeZoneInfo.TryConvertIanaIdToWindowsId(timeZone, out var windowsZone)) timeZone = windowsZone;
        var parameters = new Dictionary<string, object?> { ["@dateFrom"] = from, ["@dateTo"] = to, ["@reportTimeZone"] = timeZone };
        var selection = SelectProjection("CERT_DEVIATIONS", new(query, fields.Keys.ToArray(),
            "TRY_CONVERT(datetimeoffset,__default_date) DESC,__sort_id COLLATE Latin1_General_100_BIN2 DESC", aggregates), filters, parameters)
            with { SeparateAggregates = true };
        if (filters.TryGetValue("sortBy", out var requestedSort) && requestedSort.Trim().Equals("detectado", StringComparison.OrdinalIgnoreCase))
        {
            // El constructor canónico ordena esta columna presentada con
            // precisión de segundos. No requiere formatear y parsear la zona.
            var instant = "TRY_CONVERT(datetimeoffset,__default_date)";
            var direction = filters.GetValueOrDefault("sortDir")?.Equals("desc", StringComparison.OrdinalIgnoreCase) == true ? "DESC" : "ASC";
            selection = selection with { Order = "DATEADD(nanosecond,-DATEPART(nanosecond," + instant + ")," + instant + ") "
                + direction + ",__sort_id COLLATE Latin1_General_100_BIN2" };
        }
        return selection;
    }
}
