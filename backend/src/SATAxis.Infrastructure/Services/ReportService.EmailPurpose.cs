using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ReportService
{
    // Proveedores de listados soportados por BuildReportRowsAsync. No se acepta una finalidad enviada por el cliente.
    private static readonly HashSet<string> ListExportProviders = new(StringComparer.OrdinalIgnoreCase)
    {
        "LIST_PERSONS", "LIST_APPLICATIONS", "LIST_AGILE_TRIBES", "LIST_AGILE_SQUADS",
        "LIST_AGILE_CHAPTERS", "LIST_AGILE_GUILDS", "LIST_AGILE_ROLES", "LIST_AGILE_ROLE_CONFIGURATIONS",
        "LIST_AGILE_OVERVIEW", "LIST_ORGANIZATION_UNITS", "LIST_ORGANIZATION_UNIT_TYPES",
        "LIST_BUSINESS_PROCESSES", "LIST_COST_CENTERS", "LIST_POSITIONS", "LIST_LABOR_ROLES",
        "LIST_TECHNICAL_PLATFORMS", "LIST_TECHNICAL_ROLES", "LIST_TECHNICAL_PERMISSIONS", "LIST_ACCOUNTS",
        "LIST_TECHNICAL_CONNECTIONS", "LIST_CONNECTORS", "LIST_SYS_USERS", "LIST_SYS_GROUPS", "LIST_SYS_ROLES",
        "LIST_ACCESS_CHANGE_TASKS", "LIST_ACCESS_REMEDIATION_TASKS", "LIST_ACTION_GOVERNANCE_POLICIES",
        "LIST_ACCESS_GOVERNANCE_POLICIES", "LIST_CERTIFICATION_CAMPAIGNS", "LIST_CERTIFICATION_RUNS",
        "LIST_ACCESS_DEVIATIONS", "LIST_ACCESS_POLICY_EXCEPTIONS"
    };

    internal static string ReportEmailPurpose(string effectiveProvider)
        => ListExportProviders.Contains(effectiveProvider) ? ReportExportPurposes.List : ReportExportPurposes.Report;
}
