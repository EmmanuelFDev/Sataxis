namespace SATAxis.Application.Abstractions;

/// <summary>
/// Catálogo cerrado de entidades que pueden viajar por el canal gobernado de SignalR.
/// Mantiene el contrato del backend alineado con el discriminante validado por el frontend.
/// </summary>
public static class GovernedRealtimeEntityTypes
{
    private static readonly IReadOnlyDictionary<string, string> CanonicalNames =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Tribe"] = "Tribe",
            ["Squad"] = "Squad",
            ["Chapter"] = "Chapter",
            ["Guild"] = "Guild",
            ["AgileTribe"] = "Tribe",
            ["AgileSquad"] = "Squad",
            ["AgileChapter"] = "Chapter",
            ["AgileGuild"] = "Guild",
            ["AgileRole"] = "AgileRole",
            ["AgileStructureRoleConfiguration"] = "AgileStructureRoleConfiguration",
            ["Person"] = "Person",
            ["LaborRole"] = "LaborRole",
            ["Position"] = "Position",
            ["BusinessProcess"] = "BusinessProcess",
            ["OrganizationUnitType"] = "OrganizationUnitType",
            ["CostCenter"] = "CostCenter",
            ["OrganizationUnit"] = "OrganizationUnit",
            ["ActionGovernancePolicy"] = "ActionGovernancePolicy",
            ["AccessGovernancePolicy"] = "AccessGovernancePolicy",
            ["PersonOrganizationalAssignment"] = "PersonOrganizationalAssignment",
            ["OrganizationUnitPosition"] = "OrganizationUnitPosition",
            ["Account"] = "Account",
            ["AccountRecipientRetentionPolicy"] = "AccountRecipientRetentionPolicy",
            ["BusinessApplication"] = "BusinessApplication",
            ["TechnicalPlatform"] = "TechnicalPlatform",
            ["TechnicalConnection"] = "TechnicalConnection",
            ["Connector"] = "Connector",
            ["TechnicalRole"] = "TechnicalRole",
            ["TechnicalPermission"] = "TechnicalPermission",
            ["TechnicalAccessResource"] = "TechnicalAccessResource",
            ["CertificationCampaign"] = "CertificationCampaign",
            ["CertificationCampaignRun"] = "CertificationCampaignRun",
            ["AccessDeviation"] = "AccessDeviation",
            ["AccessPolicyException"] = "AccessPolicyException",
            ["SoDRule"] = "SoDRule",
            ["ReportDefinition"] = "ReportDefinition",
            ["ReportRun"] = "ReportRun",
            ["ScheduledJob"] = "ScheduledJob",
            ["SysUser"] = "SysUser",
            ["SysGroup"] = "SysGroup",
            ["SysRole"] = "SysRole",
            ["AccessChangeTask"] = "AccessChangeTask",
            ["AccessRemediationTask"] = "AccessRemediationTask",
            ["AccountTechnicalConnection"] = "AccountTechnicalConnection",
            ["ApplicationConnectorAccountRecipient"] = "ApplicationConnectorAccountRecipient",
            ["BusinessApplicationConnector"] = "BusinessApplicationConnector",
            ["OrganizationUnitPositionLaborRole"] = "OrganizationUnitPositionLaborRole",
            ["PersonAdditionalLaborRoleAssignment"] = "PersonAdditionalLaborRoleAssignment",
            ["PersonAgileRoleAssignment"] = "PersonAgileRoleAssignment",
            ["PositionLaborRole"] = "PositionLaborRole",
            ["Company"] = "Company",
            ["MatrixGroup"] = "MatrixGroup",
            ["MatrixTemplate"] = "MatrixTemplate",
            ["SecurityMatrix"] = "SecurityMatrix"
        };

    public static bool TryNormalize(string? entityType, out string canonicalEntityType)
    {
        var candidate = entityType?.Trim();
        if (candidate is not null && CanonicalNames.TryGetValue(candidate, out var canonical))
        {
            canonicalEntityType = canonical;
            return true;
        }

        canonicalEntityType = string.Empty;
        return false;
    }

    public static string NormalizeRequired(string entityType)
    {
        if (TryNormalize(entityType, out var canonicalEntityType))
            return canonicalEntityType;

        throw new ArgumentException(
            $"El tipo de entidad '{entityType}' no pertenece al contrato de tiempo real gobernado.",
            nameof(entityType));
    }
}
