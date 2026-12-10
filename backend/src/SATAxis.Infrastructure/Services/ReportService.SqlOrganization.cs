using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ReportService
{
    private static string ReportSqlDate(string expression)
    {
        var local = $"({expression} AT TIME ZONE @reportTimeZone)";
        return $"CASE WHEN {expression} IS NULL THEN N'—' ELSE CONVERT(nvarchar(19),{local},120)+N' '+DATENAME(TZOFFSET,{local}) END";
    }

    private static string ReportSqlStatus(string expression) => $"CASE {expression} WHEN N'Active' THEN N'Activo' WHEN N'Inactive' THEN N'Inactivo'"
        + " WHEN N'Terminated' THEN N'Baja' WHEN N'Closed' THEN N'Cerrado' WHEN N'Completed' THEN N'Completado'"
        + $" WHEN N'Running' THEN N'En ejecución' WHEN N'Pending' THEN N'Pendiente' ELSE {ReportSqlValue(expression)} END";

    private SqlProjectionSelection OrganizationStructureProjection(IReadOnlyDictionary<string, string> filters,
        DateTimeOffset? from, DateTimeOffset? to)
    {
        var timeZone = RequiredReportTimeZone().Id;
        if (TimeZoneInfo.TryConvertIanaIdToWindowsId(timeZone, out var windowsZone)) timeZone = windowsZone;
        var parameters = new Dictionary<string, object?>
        {
            ["@dateFrom"] = from, ["@dateTo"] = to, ["@reportTimeZone"] = timeZone,
            ["@unitType"] = TryGuidFilter(filters, "organization_unit_type_public_id")
        };
        var companies = new Dictionary<string, string>
        {
            ["__sort_id"] = "N'company:'+RIGHT(REPLICATE(N'0',20)+CONVERT(nvarchar(20),company.Id),20)",
            ["__kind"] = "0", ["__organization_unit_type_id"] = "N''", ["tipo"] = "N'Empresa'",
            ["codigo"] = "company.Code", ["nombre"] = "company.Name", ["empresa"] = "company.Name",
            ["padre"] = "N'—'", ["estado"] = "N'Activo'", ["responsable"] = "N'—'",
            ["creado"] = ReportSqlDate("company.CreatedAt"), ["modificado"] = ReportSqlDate("company.UpdatedAt"),
            ["descripcion"] = "company.Description"
        };
        var units = new Dictionary<string, string>
        {
            ["__sort_id"] = "N'unit:'+RIGHT(REPLICATE(N'0',20)+CONVERT(nvarchar(20),unit.Id),20)",
            ["__kind"] = "1", ["__organization_unit_type_id"] = "ISNULL(LOWER(CONVERT(nvarchar(36),type.PublicId)),N'')",
            ["tipo"] = "ISNULL(type.Name,N'Unidad organizativa')", ["codigo"] = "unit.Code", ["nombre"] = "unit.Name",
            ["empresa"] = "ISNULL(company.Name,N'—')", ["padre"] = "COALESCE(parent.Name,company.Name,N'—')",
            ["estado"] = ReportSqlStatus("unit.Status"),
            ["responsable"] = "CASE WHEN person.Id IS NULL THEN N'—' WHEN NULLIF(" + ReportSqlTrim("CONCAT(person.FirstName,person.LastName)")
                + ",N'') IS NULL THEN person.EmployeeNumber ELSE CONCAT_WS(N' ',CASE WHEN NULLIF(" + ReportSqlTrim("person.FirstName")
                + ",N'') IS NULL THEN NULL ELSE person.FirstName END,CASE WHEN NULLIF(" + ReportSqlTrim("person.LastName")
                + ",N'') IS NULL THEN NULL ELSE person.LastName END) END",
            ["creado"] = ReportSqlDate("unit.CreatedAt"), ["modificado"] = ReportSqlDate("unit.UpdatedAt"),
            ["descripcion"] = "unit.Description"
        };
        static string Select(Dictionary<string, string> columns) => "SELECT " + string.Join(',', columns.Select(pair => pair.Value + " AS " + ReportSqlName(pair.Key)));
        var query = Select(companies) + " FROM " + ReportSqlTable<Company>("company")
            + " WHERE company.IsDeleted=0 AND company.CreationPending=0 AND @unitType IS NULL"
            + " AND (@dateFrom IS NULL OR company.CreatedAt>=@dateFrom) AND (@dateTo IS NULL OR company.CreatedAt<=@dateTo)"
            + " UNION ALL " + Select(units) + " FROM " + ReportSqlTable<OrganizationUnit>("unit")
            + ReportSqlReference<OrganizationUnit>("unit", nameof(OrganizationUnit.Company), "company")
            + ReportSqlReference<OrganizationUnit>("unit", nameof(OrganizationUnit.ParentOrganizationUnit), "parent")
            + ReportSqlReference<OrganizationUnit>("unit", nameof(OrganizationUnit.OrganizationUnitType), "type")
            + ReportSqlReference<OrganizationUnit>("unit", nameof(OrganizationUnit.ResponsiblePerson), "person")
            + " WHERE unit.IsDeleted=0 AND (@unitType IS NULL OR type.PublicId=@unitType)"
            + " AND (@dateFrom IS NULL OR unit.CreatedAt>=@dateFrom) AND (@dateTo IS NULL OR unit.CreatedAt<=@dateTo)";
        var aggregates = new Dictionary<string, string>
        {
            ["Filas"] = "COUNT_BIG(*)", ["Activos"] = "COUNT_BIG(CASE WHEN UPPER(estado) COLLATE Latin1_General_100_BIN2 IN(N'ACTIVO',N'ACTIVE') THEN 1 END)",
            ["Empresas"] = "COUNT_BIG(CASE WHEN UPPER(tipo) COLLATE Latin1_General_100_BIN2=N'EMPRESA' THEN 1 END)",
            ["Unidades organizativas"] = "COUNT_BIG(CASE WHEN UPPER(tipo) COLLATE Latin1_General_100_BIN2<>N'EMPRESA' THEN 1 END)",
            ["Personas"] = "CAST(0 AS bigint)"
        };
        return SelectProjection("ORG_STRUCTURE", new(query, companies.Keys.ToArray(), "[__kind],[nombre],[__sort_id] COLLATE Latin1_General_100_BIN2", aggregates), filters, parameters);
    }
}
