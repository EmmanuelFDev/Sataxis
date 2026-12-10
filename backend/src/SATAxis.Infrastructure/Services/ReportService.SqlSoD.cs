using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ReportService
{
    private static string ReportSqlPersonName(string person)
        => $"CASE WHEN {person}.Id IS NULL THEN N'—' WHEN NULLIF({ReportSqlTrim($"CONCAT({person}.FirstName,{person}.LastName)")},N'') IS NULL"
            + $" THEN {person}.EmployeeNumber ELSE CONCAT_WS(N' ',CASE WHEN NULLIF({ReportSqlTrim(person + ".FirstName")},N'') IS NULL THEN NULL ELSE {person}.FirstName END,"
            + $"CASE WHEN NULLIF({ReportSqlTrim(person + ".LastName")},N'') IS NULL THEN NULL ELSE {person}.LastName END) END";

    private static string ReportSqlContainsAny(string expression, params string[] candidates)
        => "(" + string.Join(" OR ", candidates.Select(candidate => $"CHARINDEX({ReportSqlUpper(ReportSqlLiteral(candidate))},{ReportSqlUpper(expression)})>0")) + ")";

    private static string ReportSqlDeviationStatus(string expression) => $"CASE {expression} COLLATE Latin1_General_100_BIN2"
        + " WHEN N'Open' THEN N'Abierto' WHEN N'InReview' THEN N'En revisión' WHEN N'PendingRemediation' THEN N'Pendiente de remediación'"
        + " WHEN N'Remediated' THEN N'Remediado' WHEN N'FalsePositive' THEN N'Falso positivo' WHEN N'AcceptedRisk' THEN N'Riesgo aceptado'"
        + $" WHEN N'Closed' THEN N'Cerrado' ELSE {ReportSqlStatus(expression)} END";

    private SqlProjectionSelection SoDProjection(IReadOnlyDictionary<string, string> filters, DateTimeOffset? from, DateTimeOffset? to)
    {
        var timeZone = RequiredReportTimeZone().Id;
        if (TimeZoneInfo.TryConvertIanaIdToWindowsId(timeZone, out var windowsZone)) timeZone = windowsZone;
        var parameters = new Dictionary<string, object?> { ["@dateFrom"] = from, ["@dateTo"] = to, ["@reportTimeZone"] = timeZone };
        var conflict = "N'SOD-'+CASE WHEN x.Id<10000 THEN RIGHT(N'0000'+CONVERT(nvarchar(20),x.Id),4) ELSE CONVERT(nvarchar(20),x.Id) END";
        var columns = new Dictionary<string, string>
        {
            ["__sort_id"] = "RIGHT(REPLICATE(N'0',20)+CONVERT(nvarchar(20),x.Id),20)", ["__detected_at"] = "x.DetectedAt",
            ["conflicto"] = conflict, ["regla"] = "COALESCE(sodRule.Name,sodRule.Code,N'Regla SoD')", ["codigo"] = $"COALESCE(sodRule.Code,{conflict})",
            ["persona"] = ReportSqlPersonName("person"), ["legajo"] = "ISNULL(person.EmployeeNumber,N'—')", ["cuenta"] = "ISNULL(account.Username,N'—')",
            ["plataforma_tecnica"] = "ISNULL(platform.Name,N'—')", ["aplicacion"] = "ISNULL(app.Name,N'—')",
            ["acceso_a"] = "COALESCE(roleA.Name,permissionA.Name,N'Acceso A')", ["acceso_b"] = "COALESCE(roleB.Name,permissionB.Name,N'Acceso B')",
            ["tipo_conflicto"] = "ISNULL(sodRule.IncompatibilityType,N'Conflicto de segregación')", ["estado"] = ReportSqlDeviationStatus("x.Status"),
            ["severidad"] = "CASE x.Severity COLLATE Latin1_General_100_BIN2 WHEN N'Critical' THEN N'Crítica' WHEN N'High' THEN N'Alta' WHEN N'Medium' THEN N'Media' WHEN N'Low' THEN N'Baja' ELSE " + ReportSqlValue("x.Severity") + " END",
            ["detalle"] = $"CASE WHEN NULLIF({ReportSqlTrim("x.Details")},N'') IS NULL THEN ISNULL(sodRule.Description,N'Combinación de accesos incompatibles') ELSE x.Details END",
            ["recomendacion"] = "N'Remover uno de los accesos incompatibles o registrar excepción aprobada'", ["detectado"] = ReportSqlDate("x.DetectedAt")
        };
        var query = "SELECT " + string.Join(',', columns.Select(pair => pair.Value + " AS " + ReportSqlName(pair.Key)))
            + " FROM " + ReportSqlTable<SoDViolation>("x")
            + ReportSqlReference<SoDViolation>("x", nameof(SoDViolation.SoDRule), "sodRule")
            + ReportSqlReference<SoDViolation>("x", nameof(SoDViolation.Account), "account")
            + " LEFT JOIN " + ReportSqlTable<Person>("person") + " ON person.Id=COALESCE(x.PersonId,account.PersonId)"
            + " LEFT JOIN " + ReportSqlTable<TechnicalPlatform>("platform") + " ON platform.Id=COALESCE(x.TechnicalPlatformId,sodRule.TechnicalPlatformId,account.TechnicalPlatformId)"
            + " LEFT JOIN " + ReportSqlTable<BusinessApplication>("app") + " ON app.Id=COALESCE(x.BusinessApplicationId,sodRule.BusinessApplicationId)"
            + " LEFT JOIN " + ReportSqlTable<TechnicalRole>("roleA") + " ON roleA.Id=sodRule.FirstTechnicalRoleId"
            + " LEFT JOIN " + ReportSqlTable<TechnicalRole>("roleB") + " ON roleB.Id=sodRule.SecondTechnicalRoleId"
            + " LEFT JOIN " + ReportSqlTable<TechnicalPermission>("permissionA") + " ON permissionA.Id=sodRule.FirstTechnicalPermissionId"
            + " LEFT JOIN " + ReportSqlTable<TechnicalPermission>("permissionB") + " ON permissionB.Id=sodRule.SecondTechnicalPermissionId"
            + " WHERE x.IsDeleted=0 AND (@dateFrom IS NULL OR x.DetectedAt>=@dateFrom) AND (@dateTo IS NULL OR x.DetectedAt<=@dateTo)";
        var aggregates = new Dictionary<string, string>
        {
            ["Detecciones"] = "COUNT_BIG(*)",
            ["Críticos/Altos"] = "COUNT_BIG(CASE WHEN " + ReportSqlContainsAny("severidad", "Crítica", "Critica", "Alta", "Critical", "High") + " THEN 1 END)",
            ["Abiertos"] = "COUNT_BIG(CASE WHEN " + ReportSqlContainsAny("estado", "Abierto", "Open", "Pendiente", "Review") + " THEN 1 END)",
            ["Remediados"] = "COUNT_BIG(CASE WHEN " + ReportSqlContainsAny("estado", "Remediado", "Verificada", "Cerrado", "Closed") + " THEN 1 END)",
            ["Personas"] = "COUNT_BIG(DISTINCT CASE WHEN persona<>N'—' AND NOT " + ReportSqlContainsAny("persona", "no identificada", "sin identificar")
                + " THEN UPPER(persona) COLLATE Latin1_General_100_BIN2 END)"
        };
        return SelectProjection("SOD_CONFLICTS", new(query, columns.Keys.ToArray(), "[__detected_at] DESC,[__sort_id] COLLATE Latin1_General_100_BIN2", aggregates), filters, parameters);
    }
}
