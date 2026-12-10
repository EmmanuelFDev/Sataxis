namespace SATAxis.Application.Auth;

public static class ReportSourcePermissions
{
    public static readonly string[] UnavailableReportCodes = ["SOD_CONFLICTS", "LOAD_EVENTS"];

    public static bool IsUnavailable(string? code) =>
        code is not null && UnavailableReportCodes.Contains(code, StringComparer.OrdinalIgnoreCase);

    public static bool IsAuditReport(string code) => code.Equals("AUD_ACTIVITY", StringComparison.OrdinalIgnoreCase)
        || code.Equals("AUD_LOGIN", StringComparison.OrdinalIgnoreCase);

    public static bool IsCertificationResults(string code) =>
        code.Equals("CERT_CAMPAIGN_RESULTS", StringComparison.OrdinalIgnoreCase)
        || code.Equals("CERTIFICATION_EXECUTIVE_SUMMARY", StringComparison.OrdinalIgnoreCase);

    public static IReadOnlyList<string> RequireFor(string code, bool export)
    {
        if (!ReadByCode.TryGetValue(code, out var source))
            throw new UnauthorizedAccessException("La fuente del reporte no está habilitada.");
        if (!export) return [ReportCenterPermissions.Read, .. source];
        if (IsCertificationResults(code))
            return [ReportCenterPermissions.Read, ReportCenterPermissions.Export, .. source, CertificationCampaignPermissions.ReadRawCatalog];
        return IsAuditReport(code)
            ? [ReportCenterPermissions.Read, ReportCenterPermissions.Export, .. source, AuditLogPermissions.Export]
            : [ReportCenterPermissions.Read, ReportCenterPermissions.Export, .. source];
    }

    public static string ResolveCode(string? requestedCode, string? sourceCode)
    {
        var code = string.IsNullOrWhiteSpace(sourceCode) || sourceCode.Equals("CUSTOM_REPORT", StringComparison.OrdinalIgnoreCase)
            ? requestedCode?.Trim() ?? string.Empty : sourceCode.Trim();
        return code.Equals("CERTIFICATION_EXECUTIVE_SUMMARY", StringComparison.OrdinalIgnoreCase)
            ? "CERT_CAMPAIGN_RESULTS" : code;
    }

    public static IReadOnlyDictionary<string, string[]> ReadByCode { get; } = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
    {
        ["CERT_DEVIATIONS"] = [CertificationCampaignPermissions.ReadRawCatalog, CertificationCampaignRunPermissions.Read, AccessDeviationPermissions.Read],
        ["REMEDIATION"] = [CertificationCampaignPermissions.ReadRawCatalog, CertificationCampaignRunPermissions.Read, AccessDeviationPermissions.Read, ChangeTaskPermissions.Read],
        ["ORG_STRUCTURE"] = [OrganizationUnitPermissions.Read, OrganizationUnitTypePermissions.Read, PositionPermissions.Read],
        ["ORG_PERSONNEL_BY_POSITION"] = [PersonPermissions.Read, PositionPermissions.Read, OrganizationUnitPermissions.Read, LaborRolePermissions.Read],
        ["ACCESS_BY_PERSON"] = [PersonPermissions.Read, AccountPermissions.Read, TechnicalPlatformPermissions.Read, TechnicalRolePermissions.Read, TechnicalPermissionPermissions.Read],
        ["ACCESS_BY_TECHNICAL_PLATFORM"] = [PersonPermissions.Read, AccountPermissions.Read, TechnicalPlatformPermissions.Read, TechnicalRolePermissions.Read, TechnicalPermissionPermissions.Read],
        ["EXPECTED_MODEL"] = [PersonPermissions.Read, AccountPermissions.Read, PositionPermissions.Read, OrganizationUnitPermissions.Read, LaborRolePermissions.Read,
            AgileRolePermissions.Read, TechnicalPlatformPermissions.Read, TechnicalRolePermissions.Read, TechnicalPermissionPermissions.Read],
        ["CERT_RUN_DETAIL"] = [CertificationCampaignRunPermissions.Read, CertificationCampaignRunPermissions.ExportPdf],
        ["AUD_ACTIVITY"] = [AuditLogPermissions.Read, AuditLogPermissions.ReadDetails],
        ["AUD_LOGIN"] = [AuditLogPermissions.Read],
        ["LIST_SYS_USERS"] = [SysUserPermissions.Read],
        ["LIST_SYS_ROLES"] = [SysRolePermissions.Read],
        ["LIST_SYS_GROUPS"] = [SysGroupPermissions.Read],
        ["LIST_POSITIONS"] = [PositionPermissions.Read],
        ["LIST_ORGANIZATION_UNITS"] = [OrganizationUnitPermissions.Read],
        ["LIST_LABOR_ROLES"] = [LaborRolePermissions.Read],
        ["LIST_PERSONS"] = [PersonPermissions.Read],
        ["LIST_ORGANIZATION_UNIT_TYPES"] = [OrganizationUnitTypePermissions.Read],
        ["LIST_BUSINESS_PROCESSES"] = [BusinessProcessPermissions.Read],
        ["LIST_COST_CENTERS"] = [CostCenterPermissions.Read],
        ["LIST_AGILE_TRIBES"] = [AgileTribePermissions.Read],
        ["LIST_AGILE_SQUADS"] = [AgileSquadPermissions.Read],
        ["LIST_AGILE_CHAPTERS"] = [AgileChapterPermissions.Read],
        ["LIST_AGILE_GUILDS"] = [AgileGuildPermissions.Read],
        ["LIST_AGILE_ROLES"] = [AgileRolePermissions.Read],
        ["LIST_AGILE_ROLE_CONFIGURATIONS"] = [AgileRolePermissions.Read],
        ["LIST_AGILE_OVERVIEW"] = [AgileTribePermissions.Read, AgileSquadPermissions.Read, AgileChapterPermissions.Read, AgileGuildPermissions.Read],
        ["LIST_ACCOUNTS"] = [AccountPermissions.Read],
        ["LIST_APPLICATIONS"] = [BusinessApplicationPermissions.Read],
        ["LIST_CONNECTORS"] = [ConnectorPermissions.Read],
        ["LIST_TECHNICAL_PLATFORMS"] = [TechnicalPlatformPermissions.Read],
        ["LIST_TECHNICAL_ROLES"] = [TechnicalRolePermissions.Read],
        ["LIST_TECHNICAL_PERMISSIONS"] = [TechnicalPermissionPermissions.Read],
        ["LIST_ACTION_GOVERNANCE_POLICIES"] = [ActionGovernancePolicyPermissions.Read],
        ["LIST_ACCESS_GOVERNANCE_POLICIES"] = [AccessGovernancePolicyPermissions.Read],
        ["LIST_TECHNICAL_CONNECTIONS"] = [TechnicalConnectionPermissions.Read],
        ["LIST_ACCESS_CHANGE_TASKS"] = [ChangeTaskPermissions.Read],
        ["LIST_ACCESS_REMEDIATION_TASKS"] = [ChangeTaskPermissions.Read],
        ["APPROVAL_HISTORY"] = [ChangeTaskPermissions.Read],
        ["LIST_ACCESS_DEVIATIONS"] = [AccessDeviationPermissions.Read],
        ["LIST_ACCESS_POLICY_EXCEPTIONS"] = [AccessPolicyExceptionPermissions.Read],
        ["PLATFORM_CHANGE_EVIDENCE"] = [AccessOperationPermissions.ReadEvidence],
        ["LIST_CERTIFICATION_CAMPAIGNS"] = [CertificationCampaignPermissions.ReadRawCatalog, CertificationCampaignPermissions.Read],
        ["LIST_CERTIFICATION_RUNS"] = [CertificationCampaignPermissions.ReadRawCatalog, CertificationCampaignRunPermissions.Read],
        ["CERT_CAMPAIGN_RESULTS"] = [CertificationCampaignRunPermissions.Read],
        ["CERTIFICATION_EXECUTIVE_SUMMARY"] = [CertificationCampaignRunPermissions.Read]
    };
}
