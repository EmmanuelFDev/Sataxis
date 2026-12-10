using System.Collections.Frozen;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Auditing;

/// <summary>
/// Clasificación única y familias explícitas de alias para acciones auditables.
/// Compartida por el formateador de cambios, el centro de auditoría (/audit) y AUD_ACTIVITY.
/// </summary>
public static class AuditActionCatalog
{
    private static readonly FrozenSet<string> CreationActions = new[]
    {
        ExecutionOperationTypes.Create,
        "ApplyPersonCreation",
        "ApplyCompanyCreation",
        "CreateBusinessProcess",
        "CreateCampaignDraft",
        "CreateCompany",
        "CreateCostCenter",
        "CreateOrganizationUnitType",
        "CreatePerson",
        "CreateTechnicalPlatform",
        "CreateMatrixVersion",
        "AddMatrixTemplateField",
        "BusinessApplicationConnectorCreated",
        "PersonAccountsCreated",
        "RequestPersonCreation",
        "RequestCompanyCreation",
        "RequestPersonAccountCreation",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenSet<string> DeletionActions = new[]
    {
        ExecutionOperationTypes.Delete,
        "SoftDelete",
        "DeleteBusinessApplication",
        "DeleteBusinessApplicationConnector",
        "DeleteConnector",
        "DeleteSoDRule",
        "DeleteTechnicalConnection",
        "DeleteTechnicalPlatform",
        "RequestDelete",
        "RequestBusinessApplicationConnectorDeletion",
        "RequestBusinessApplicationDeletion",
        "RequestCertificationCampaignDeletion",
        "RequestConnectorDeletion",
        "RequestPersonDeletion",
        "RequestReportDefinitionDeletion",
        "RequestScheduledJobDeletion",
        "RequestSoDRuleDeletion",
        "RequestSysGroupDeletion",
        "RequestSysRoleDeletion",
        "RequestSysUserDeletion",
        "RequestTechnicalConnectionDeletion",
        "RequestTechnicalPermissionDeletion",
        "RequestTechnicalPlatformDeletion",
        "RequestTechnicalRoleDeletion",
        "ApplicationConnectorAccountRecipientRetired",
        "ApplicationConnectorAccountRecipientRetirementRequested",
        "ReportDeleted",
        "ReportRunDeleted",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenSet<string> GovernedRequestActions = new[]
    {
        "RequestModelChange",
        "RequestManualBusinessAction",
        "RequestUpdate",
        "RequestDelete",
        "RequestAccessPolicyExceptionRevocation",
        "RequestAccountModelChange",
        "RequestAdditionalLaborRole",
        "RequestAgileModelChange",
        "RequestBusinessApplicationConnectorDeletion",
        "RequestBusinessApplicationDefinition",
        "RequestBusinessApplicationDeletion",
        "RequestBusinessProcessChange",
        "RequestCertificationCampaignDeletion",
        "RequestCompanyAttributesChange",
        "RequestCompanyCreation",
        "RequestConnectorDeletion",
        "RequestCostCenterChange",
        "RequestDiscoveredAccountOwnership",
        "RequestLinkAccountPerson",
        "RequestMainAccountChange",
        "RequestMatrixVersionPublication",
        "RequestOrganizationUnitChange",
        "RequestOrganizationUnitTypeChange",
        "RequestOrganizationalAssignment",
        "RequestPersonAccountCreation",
        "RequestPersonChange",
        "RequestPersonCreation",
        "RequestPersonDeletion",
        "RequestReportDefinitionChange",
        "RequestReportDefinitionDeletion",
        "RequestScheduledJobChange",
        "RequestScheduledJobDeletion",
        "RequestSoDRuleDeletion",
        "RequestSysGroupDeletion",
        "RequestSysRoleDeletion",
        "RequestSysSecurityChange",
        "RequestSysUserDeletion",
        "RequestTechnicalConfigurationChange",
        "RequestTechnicalConnectionDeletion",
        "RequestTechnicalPermissionDeletion",
        "RequestTechnicalPlatformChange",
        "RequestTechnicalPlatformDeletion",
        "RequestTechnicalRoleDeletion",
        "RequestUnlinkAccountPerson",
        "RequestValidityExtension",
        "ApplicationConnectorAccountRecipientRetirementRequested",
        "ProposeTechnicalPermissionModel",
        "ProposeTechnicalRoleModel",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenSet<string> ExplicitDataChangeActions = new[]
    {
        ExecutionOperationTypes.Create,
        "Update",
        ExecutionOperationTypes.UpdateAttributes,
        "SoftDelete",
        ExecutionOperationTypes.Delete,
        ExecutionOperationTypes.Move,
        ExecutionOperationTypes.Activate,
        ExecutionOperationTypes.Deactivate,
        "Revoke",
        "Revert",
        "ApplyAccountModelChange",
        "ApplyAgileModelChange",
        "ApplyAgileStructureRoleConfigurationChange",
        "ApplyBusinessApplicationDefinition",
        "ApplyCompanyCreation",
        "ApplyDiscoveredAccountOwnership",
        "ApplyLaborRoleModelChange",
        "ApplyLinkAccountPerson",
        "ApplyMainAccountChange",
        "ApplyManualBusinessAction",
        "ApplyPersonCreation",
        "ApplyReportDefinitionChange",
        "ApplyScheduledJobConfiguration",
        "ApplyTechnicalModelProposal",
        "ApplyUnlinkAccountPerson",
        "ApplicationConnectorAccountRecipientAccessSaved",
        "ApplicationConnectorAccountRecipientRetired",
        "ApplicationConnectorAccountRecipientRetirementRequested",
        "BusinessApplicationConnectorConfigured",
        "BusinessApplicationConnectorCreated",
        "CertificationCampaignDraftUpdated",
        "CreateBusinessProcess",
        "CreateCampaignDraft",
        "CreateCompany",
        "CreateCostCenter",
        "CreateMatrixVersion",
        "CreateOrganizationUnitType",
        "CreatePerson",
        "CreateTechnicalPlatform",
        "DeleteBusinessApplication",
        "DeleteBusinessApplicationConnector",
        "DeleteConnector",
        "DeleteSoDRule",
        "DeleteTechnicalConnection",
        "DeleteTechnicalPlatform",
        "EnterpriseConfigurationUpdated",
        "PersonAccountUpdated",
        "PersonAccountsCreated",
        "ProposeTechnicalPermissionModel",
        "ProposeTechnicalRoleModel",
        "PublishMatrixVersion",
        "ReplaceCredentials",
        "RequestAccessPolicyExceptionRevocation",
        "RequestAccountModelChange",
        "RequestAdditionalLaborRole",
        "RequestAgileModelChange",
        "RequestBusinessApplicationConnectorDeletion",
        "RequestBusinessApplicationDefinition",
        "RequestBusinessApplicationDeletion",
        "RequestBusinessProcessChange",
        "RequestCertificationCampaignDeletion",
        "RequestCompanyAttributesChange",
        "RequestCompanyCreation",
        "RequestConnectorDeletion",
        "RequestCostCenterChange",
        "RequestDelete",
        "RequestDiscoveredAccountOwnership",
        "RequestLinkAccountPerson",
        "RequestMainAccountChange",
        "RequestManualBusinessAction",
        "RequestMatrixVersionPublication",
        "RequestModelChange",
        "RequestOrganizationUnitChange",
        "RequestOrganizationUnitTypeChange",
        "RequestOrganizationalAssignment",
        "RequestPersonAccountCreation",
        "RequestPersonChange",
        "RequestPersonCreation",
        "RequestPersonDeletion",
        "RequestReportDefinitionChange",
        "RequestReportDefinitionDeletion",
        "RequestScheduledJobChange",
        "RequestScheduledJobDeletion",
        "RequestSoDRuleDeletion",
        "RequestSysGroupDeletion",
        "RequestSysRoleDeletion",
        "RequestSysSecurityChange",
        "RequestSysUserDeletion",
        "RequestTechnicalConfigurationChange",
        "RequestTechnicalConnectionDeletion",
        "RequestTechnicalPermissionDeletion",
        "RequestTechnicalPlatformChange",
        "RequestTechnicalPlatformDeletion",
        "RequestTechnicalRoleDeletion",
        "RequestUnlinkAccountPerson",
        "RequestUpdate",
        "RequestValidityExtension",
        "ResolveAmbiguousAccountOwnership",
        "SaveBusinessApplicationDefinition",
        "SaveCostCenter",
        "SaveOrganizationUnit",
        "UpdateBusinessProcess",
        "UpdateCompany",
        "UpdateConnectorOperationConfiguration",
        "UpdateNotificationSettings",
        "UpdateOrganizationUnitType",
        "UpdatePositionMetadata",
        "UpdateReportDefinition",
        "UpdateScheduledJobConfiguration",
        "UpdateTechnicalPlatform",
        "AddMatrixTemplateField",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Familias explícitas de alias para filtrado de acciones de auditoría.
    /// No se infieren equivalencias por prefijos ni coincidencias parciales.
    /// </summary>
    private static readonly IReadOnlyList<string[]> ExplicitActionAliasFamilies =
    [
        ["Baja de registro", ExecutionOperationTypes.Delete, "SoftDelete"],
        ["Inicio de sesión correcto", "LoginSucceeded", "LoginSuccess"],
        ["Remediación automática ejecutada", "AutomatedRemediationRun", "AutomatedRemediationExecuted"],
        ["Reporte eliminado", "ReportDeleted", "ReportRunDeleted"],
    ];

    private static readonly FrozenDictionary<string, string[]> AliasLookup = BuildAliasLookup();

    private static FrozenDictionary<string, string[]> BuildAliasLookup()
    {
        var map = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var family in ExplicitActionAliasFamilies)
        {
            foreach (var member in family)
            {
                map[member] = family;
            }
        }
        return map.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }

    public static bool IsDataChange(AuditLog log)
        => IsDataChange(log.Action, log.TargetEntityType, log.Category);

    public static bool IsDataChange(string? action, string? targetEntityType, string? category)
    {
        if (string.Equals(category, "CambioDatos", StringComparison.OrdinalIgnoreCase))
            return true;
        if (string.IsNullOrWhiteSpace(action))
            return false;
        var trimmed = action.Trim();
        if (ExplicitDataChangeActions.Contains(trimmed))
            return true;
        return string.Equals(targetEntityType, nameof(Person), StringComparison.OrdinalIgnoreCase)
               && string.Equals(trimmed, "ApplyPersonCreation", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsCoreCrudDataChangeAction(string? action)
        => !string.IsNullOrWhiteSpace(action)
           && action.Trim() is ExecutionOperationTypes.Create or "Update" or "SoftDelete"
               or ExecutionOperationTypes.Delete or ExecutionOperationTypes.Move;

    public static bool IsCreation(string? action, string? targetEntityType = null)
        => !string.IsNullOrWhiteSpace(action)
           && (CreationActions.Contains(action.Trim())
               || (string.Equals(targetEntityType, nameof(Person), StringComparison.OrdinalIgnoreCase)
                   && string.Equals(action.Trim(), "ApplyPersonCreation", StringComparison.OrdinalIgnoreCase)));

    public static bool IsDeletion(string? action)
        => !string.IsNullOrWhiteSpace(action) && DeletionActions.Contains(action.Trim());

    public static bool IsGovernedRequest(string? action)
        => !string.IsNullOrWhiteSpace(action) && GovernedRequestActions.Contains(action.Trim());

    public static IReadOnlyList<string> ExpandFilterAliases(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return [];
        var trimmed = value.Trim();
        return AliasLookup.TryGetValue(trimmed, out var family) ? family : [trimmed];
    }
}
