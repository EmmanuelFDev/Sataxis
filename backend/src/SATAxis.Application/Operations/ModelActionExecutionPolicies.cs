using System.Text.Json.Serialization;
using SATAxis.Application.Common;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public static class ModelActionExecutionPolicies
{
    public const string CompanyEntityType = "Company";
    public const string OrganizationUnitEntityType = "OrganizationUnit";
    public const string OrganizationUnitPositionEntityType = "OrganizationUnitPosition";
    public const string OrganizationUnitTypeEntityType = "OrganizationUnitType";
    public const string BusinessProcessEntityType = "BusinessProcess";
    public const string CostCenterEntityType = "CostCenter";
    public const string PositionEntityType = "Position";
    public const string LaborRoleEntityType = "LaborRole";
    public const string PersonEntityType = "Person";
    public const string TechnicalPlatformEntityType = "TechnicalPlatform";
    public const string BusinessApplicationEntityType = "BusinessApplication";
    public const string BusinessApplicationConnectorEntityType = "BusinessApplicationConnector";
    public const string ConnectorEntityType = "Connector";
    public const string TechnicalConnectionEntityType = "TechnicalConnection";
    public const string AccountEntityType = "Account";
    public const string AccountTechnicalConnectionEntityType = "AccountTechnicalConnection";
    public const string TechnicalRoleEntityType = "TechnicalRole";
    public const string TechnicalPermissionEntityType = "TechnicalPermission";
    public const string PersonOrganizationalAssignmentEntityType = "PersonOrganizationalAssignment";
    public const string PositionLaborRoleEntityType = "PositionLaborRole";
    public const string OrganizationUnitPositionLaborRoleEntityType = "OrganizationUnitPositionLaborRole";
    public const string PersonAdditionalLaborRoleAssignmentEntityType = "PersonAdditionalLaborRoleAssignment";
    public const string AgileTribeEntityType = "AgileTribe";
    public const string AgileSquadEntityType = "AgileSquad";
    public const string AgileChapterEntityType = "AgileChapter";
    public const string AgileGuildEntityType = "AgileGuild";
    public const string AgileRoleEntityType = "AgileRole";
    public const string AgileStructureRoleConfigurationEntityType = "AgileStructureRoleConfiguration";
    public const string PersonAgileRoleAssignmentEntityType = "PersonAgileRoleAssignment";
    public const string ScheduledJobEntityType = "ScheduledJob";
    public const string ReportDefinitionEntityType = "ReportDefinition";
    public const string CertificationCampaignEntityType = "CertificationCampaign";
    public const string MatrixGroupEntityType = "MatrixGroup";
    public const string MatrixTemplateEntityType = "MatrixTemplate";
    public const string SecurityMatrixEntityType = "SecurityMatrix";
    public const string AccessPolicyExceptionEntityType = "AccessPolicyException";
    public const string SoDRuleEntityType = "SoDRule";
    public const string SysUserEntityType = "SysUser";
    public const string SysGroupEntityType = "SysGroup";
    public const string SysRoleEntityType = "SysRole";

    private static readonly ActionExecutionPolicyDto[] Definitions =
    {
        new(nameof(ActionGovernancePolicy), ExecutionOperationTypes.Create, ActionExecutionModes.Immediate, 0, "Default", null, ActionExecutionModes.All),
        new(nameof(ActionGovernancePolicy), ExecutionOperationTypes.UpdateAttributes, ActionExecutionModes.Immediate, 0, "Default", null, ActionExecutionModes.All),
        new(nameof(ActionGovernancePolicy), ExecutionOperationTypes.Activate, ActionExecutionModes.Immediate, 0, "Default", null, ActionExecutionModes.All),
        new(nameof(ActionGovernancePolicy), ExecutionOperationTypes.Deactivate, ActionExecutionModes.Immediate, 0, "Default", null, ActionExecutionModes.All),
        new(nameof(ActionGovernancePolicy), ExecutionOperationTypes.Delete, ActionExecutionModes.Immediate, 0, "Default", null, ActionExecutionModes.All),
        new(nameof(AccessGovernancePolicy), ExecutionOperationTypes.Create, ActionExecutionModes.Immediate, 0, "Default", null, ActionExecutionModes.All),
        new(nameof(AccessGovernancePolicy), ExecutionOperationTypes.UpdateAttributes, ActionExecutionModes.Immediate, 0, "Default", null, ActionExecutionModes.All),
        new(nameof(AccessGovernancePolicy), ExecutionOperationTypes.Activate, ActionExecutionModes.Immediate, 0, "Default", null, ActionExecutionModes.All),
        new(nameof(AccessGovernancePolicy), ExecutionOperationTypes.Deactivate, ActionExecutionModes.Immediate, 0, "Default", null, ActionExecutionModes.All),
        new(nameof(AccessGovernancePolicy), ExecutionOperationTypes.Delete, ActionExecutionModes.Immediate, 0, "Default", null, ActionExecutionModes.All),
        new(PersonEntityType, ExecutionOperationTypes.Create, ActionExecutionModes.Governed, 0, "Default", null, ActionExecutionModes.All),
        new(PersonOrganizationalAssignmentEntityType, ExecutionOperationTypes.AssignRelation, ActionExecutionModes.Governed, 0, "Default", null, ActionExecutionModes.All),
        new(PersonAdditionalLaborRoleAssignmentEntityType, ExecutionOperationTypes.AssignRelation, ActionExecutionModes.Governed, 0, "Default", null, ActionExecutionModes.All),
        new(PersonEntityType, ExecutionOperationTypes.UpdateAttributes, ActionExecutionModes.Governed, 0, "Default", null, ActionExecutionModes.All),
        new(CertificationCampaignEntityType, ExecutionOperationTypes.Create, ActionExecutionModes.Governed, 0, "Default", null, ActionExecutionModes.All),
        new(CertificationCampaignEntityType, ExecutionOperationTypes.Activate, ActionExecutionModes.Governed, 0, "Default", null, ActionExecutionModes.All),
        new(CertificationCampaignEntityType, ExecutionOperationTypes.UpdateAttributes, ActionExecutionModes.Governed, 0, "Default", null, ActionExecutionModes.All),
        new(CertificationCampaignEntityType, ExecutionOperationTypes.Deactivate, ActionExecutionModes.Governed, 0, "Default", null, ActionExecutionModes.All),
        new(SecurityMatrixEntityType, ExecutionOperationTypes.Create, ActionExecutionModes.Governed, 0, "Default", null, ActionExecutionModes.All),
        new(SecurityMatrixEntityType, ExecutionOperationTypes.UpdateAttributes, ActionExecutionModes.Governed, 0, "Default", null, ActionExecutionModes.All),
        new(SysUserEntityType, ExecutionOperationTypes.Create, ActionExecutionModes.Governed, 0, "Default", null, ActionExecutionModes.All),
        new(SysUserEntityType, ExecutionOperationTypes.UpdateAttributes, ActionExecutionModes.Governed, 0, "Default", null, ActionExecutionModes.All),
        new(SysUserEntityType, ExecutionOperationTypes.Activate, ActionExecutionModes.Governed, 0, "Default", null, ActionExecutionModes.All),
        new(SysUserEntityType, ExecutionOperationTypes.Deactivate, ActionExecutionModes.Governed, 0, "Default", null, ActionExecutionModes.All),
        new(SysUserEntityType, ExecutionOperationTypes.AssignRelation, ActionExecutionModes.Governed, 0, "Default", null, ActionExecutionModes.All),
        new(SysUserEntityType, ExecutionOperationTypes.RemoveRelation, ActionExecutionModes.Governed, 0, "Default", null, ActionExecutionModes.All),
        new(MatrixGroupEntityType, ExecutionOperationTypes.Create, ActionExecutionModes.Governed, 0, "Default", null, ActionExecutionModes.All),
        new(MatrixGroupEntityType, ExecutionOperationTypes.UpdateAttributes, ActionExecutionModes.Governed, 0, "Default", null, ActionExecutionModes.All),
        new(MatrixTemplateEntityType, ExecutionOperationTypes.Create, ActionExecutionModes.Governed, 0, "Default", null, ActionExecutionModes.All),
        new(MatrixTemplateEntityType, ExecutionOperationTypes.UpdateAttributes, ActionExecutionModes.Governed, 0, "Default", null, ActionExecutionModes.All),
        new(SoDRuleEntityType, ExecutionOperationTypes.Create, ActionExecutionModes.Governed, 0, "Default", null, ActionExecutionModes.All),
        new(SoDRuleEntityType, ExecutionOperationTypes.UpdateAttributes, ActionExecutionModes.Governed, 0, "Default", null, ActionExecutionModes.All),
        new(SoDRuleEntityType, ExecutionOperationTypes.Activate, ActionExecutionModes.Governed, 0, "Default", null, ActionExecutionModes.All),
        new(SoDRuleEntityType, ExecutionOperationTypes.Deactivate, ActionExecutionModes.Governed, 0, "Default", null, ActionExecutionModes.All),
        new(SysGroupEntityType, ExecutionOperationTypes.Create, ActionExecutionModes.Governed, 0, "Default", null, ActionExecutionModes.All),
        new(SysGroupEntityType, ExecutionOperationTypes.UpdateAttributes, ActionExecutionModes.Governed, 0, "Default", null, ActionExecutionModes.All),
        new(SysGroupEntityType, ExecutionOperationTypes.Activate, ActionExecutionModes.Governed, 0, "Default", null, ActionExecutionModes.All),
        new(SysGroupEntityType, ExecutionOperationTypes.Deactivate, ActionExecutionModes.Governed, 0, "Default", null, ActionExecutionModes.All),
        new(SysGroupEntityType, ExecutionOperationTypes.AssignRelation, ActionExecutionModes.Governed, 0, "Default", null, ActionExecutionModes.All),
        new(SysGroupEntityType, ExecutionOperationTypes.RemoveRelation, ActionExecutionModes.Governed, 0, "Default", null, ActionExecutionModes.All),
        new(SysRoleEntityType, ExecutionOperationTypes.Create, ActionExecutionModes.Governed, 0, "Default", null, ActionExecutionModes.All),
        new(SysRoleEntityType, ExecutionOperationTypes.UpdateAttributes, ActionExecutionModes.Governed, 0, "Default", null, ActionExecutionModes.All),
        new(SysRoleEntityType, ExecutionOperationTypes.Activate, ActionExecutionModes.Governed, 0, "Default", null, ActionExecutionModes.All),
        new(SysRoleEntityType, ExecutionOperationTypes.Deactivate, ActionExecutionModes.Governed, 0, "Default", null, ActionExecutionModes.All),
        new(ConnectorEntityType, ExecutionOperationTypes.Create, ActionExecutionModes.Governed, 0, "Default", null, ActionExecutionModes.All),
        new(ConnectorEntityType, ExecutionOperationTypes.UpdateAttributes, ActionExecutionModes.Governed, 0, "Default", null, ActionExecutionModes.All),
        new(ConnectorEntityType, ExecutionOperationTypes.Activate, ActionExecutionModes.Governed, 0, "Default", null, ActionExecutionModes.All),
        new(ConnectorEntityType, ExecutionOperationTypes.Deactivate, ActionExecutionModes.Governed, 0, "Default", null, ActionExecutionModes.All),
        new(TechnicalConnectionEntityType, ExecutionOperationTypes.Create, ActionExecutionModes.Governed, 0, "Default", null, ActionExecutionModes.All),
        new(TechnicalConnectionEntityType, ExecutionOperationTypes.RotateCredentials, ActionExecutionModes.Governed, 0, "Default", null, ActionExecutionModes.All),
        new(TechnicalConnectionEntityType, ExecutionOperationTypes.UpdateAttributes, ActionExecutionModes.Governed, 0, "Default", null, ActionExecutionModes.All),
        new(TechnicalConnectionEntityType, ExecutionOperationTypes.Activate, ActionExecutionModes.Governed, 0, "Default", null, ActionExecutionModes.All),
        new(TechnicalConnectionEntityType, ExecutionOperationTypes.Deactivate, ActionExecutionModes.Governed, 0, "Default", null, ActionExecutionModes.All),

        new(BusinessApplicationEntityType, ExecutionOperationTypes.Create, ActionExecutionModes.Governed, 0, "Default", null, ActionExecutionModes.All),
        new(BusinessApplicationEntityType, ExecutionOperationTypes.UpdateAttributes, ActionExecutionModes.Governed, 0, "Default", null, ActionExecutionModes.All),
        new(BusinessApplicationConnectorEntityType, ExecutionOperationTypes.AssignRelation, ActionExecutionModes.Governed, 0, "Default", null, ActionExecutionModes.All),
        new(BusinessApplicationConnectorEntityType, ExecutionOperationTypes.UpdateAttributes, ActionExecutionModes.Governed, 0, "Default", null, ActionExecutionModes.All),
        new(TechnicalPlatformEntityType, ExecutionOperationTypes.Create, ActionExecutionModes.Governed,
            0, "Default", null, ActionExecutionModes.All),
        new(TechnicalPlatformEntityType, ExecutionOperationTypes.UpdateAttributes, ActionExecutionModes.Governed,
            0, "Default", null, ActionExecutionModes.All),
        new(TechnicalPlatformEntityType, ExecutionOperationTypes.Activate, ActionExecutionModes.Governed,
            0, "Default", null, ActionExecutionModes.All),
        new(TechnicalPlatformEntityType, ExecutionOperationTypes.Deactivate, ActionExecutionModes.Governed,
            0, "Default", null, ActionExecutionModes.All),
        new(AccountEntityType, ExecutionOperationTypes.Create, ActionExecutionModes.Governed,
            0, "Default", null, ActionExecutionModes.All),
        new(AccountEntityType, ExecutionOperationTypes.AssignRelation, ActionExecutionModes.Governed,
            0, "Default", null, ActionExecutionModes.All),
        new(AccountEntityType, ExecutionOperationTypes.RemoveRelation, ActionExecutionModes.Governed,
            0, "Default", null, ActionExecutionModes.All),
        new(CompanyEntityType, ExecutionOperationTypes.Create, ActionExecutionModes.Governed,
            0, "Default", null, ActionExecutionModes.All),
        new(CompanyEntityType, ExecutionOperationTypes.UpdateAttributes, ActionExecutionModes.Governed,
            0, "Default", null, ActionExecutionModes.All),
        new(OrganizationUnitEntityType, ExecutionOperationTypes.Create, ActionExecutionModes.Governed,
            0, "Default", null, ActionExecutionModes.All),
        new(OrganizationUnitEntityType, ExecutionOperationTypes.UpdateAttributes, ActionExecutionModes.Governed,
            0, "Default", null, ActionExecutionModes.All),
        new(OrganizationUnitEntityType, ExecutionOperationTypes.Move, ActionExecutionModes.Governed,
            0, "Default", null, ActionExecutionModes.All),
        new(OrganizationUnitPositionEntityType, ExecutionOperationTypes.Create, ActionExecutionModes.Governed,
            0, "Default", null, ActionExecutionModes.All),
        new(OrganizationUnitPositionLaborRoleEntityType, ExecutionOperationTypes.Create, ActionExecutionModes.Governed,
            0, "Default", null, ActionExecutionModes.All),
        new(
            OrganizationUnitEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Delete,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            OrganizationUnitPositionEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Delete,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            OrganizationUnitTypeEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Delete,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(OrganizationUnitTypeEntityType, ExecutionOperationTypes.Create, ActionExecutionModes.Governed,
            0, "Default", null, ActionExecutionModes.All),
        new(OrganizationUnitTypeEntityType, ExecutionOperationTypes.UpdateAttributes, ActionExecutionModes.Governed,
            0, "Default", null, ActionExecutionModes.All),
        new(OrganizationUnitTypeEntityType, ExecutionOperationTypes.Activate, ActionExecutionModes.Governed,
            0, "Default", null, ActionExecutionModes.All),
        new(OrganizationUnitTypeEntityType, ExecutionOperationTypes.Deactivate, ActionExecutionModes.Governed,
            0, "Default", null, ActionExecutionModes.All),
        new(BusinessProcessEntityType, ExecutionOperationTypes.Create, ActionExecutionModes.Governed,
            0, "Default", null, ActionExecutionModes.All),
        new(BusinessProcessEntityType, ExecutionOperationTypes.UpdateAttributes, ActionExecutionModes.Governed,
            0, "Default", null, ActionExecutionModes.All),
        new(BusinessProcessEntityType, ExecutionOperationTypes.Activate, ActionExecutionModes.Governed,
            0, "Default", null, ActionExecutionModes.All),
        new(BusinessProcessEntityType, ExecutionOperationTypes.Deactivate, ActionExecutionModes.Governed,
            0, "Default", null, ActionExecutionModes.All),
        new(
            BusinessProcessEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Delete,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(CostCenterEntityType, ExecutionOperationTypes.Create, ActionExecutionModes.Governed,
            0, "Default", null, ActionExecutionModes.All),
        new(CostCenterEntityType, ExecutionOperationTypes.UpdateAttributes, ActionExecutionModes.Governed,
            0, "Default", null, ActionExecutionModes.All),
        new(CostCenterEntityType, ExecutionOperationTypes.Activate, ActionExecutionModes.Governed,
            0, "Default", null, ActionExecutionModes.All),
        new(CostCenterEntityType, ExecutionOperationTypes.Deactivate, ActionExecutionModes.Governed,
            0, "Default", null, ActionExecutionModes.All),
        new(
            CostCenterEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Delete,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            PositionEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Delete,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            LaborRoleEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Delete,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            PersonEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Delete,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            TechnicalPlatformEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Delete,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            BusinessApplicationEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Delete,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            BusinessApplicationConnectorEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Delete,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            ConnectorEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Delete,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            TechnicalConnectionEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Delete,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            AccountEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Delete,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            TechnicalRoleEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Delete,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            TechnicalPermissionEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Delete,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            PersonOrganizationalAssignmentEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Delete,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(PersonAgileRoleAssignmentEntityType, SATAxis.Domain.Entities.ExecutionOperationTypes.UpdateAttributes,
            ActionExecutionModes.Governed, 0, "Default", null, new[] { ActionExecutionModes.Governed }),
        new(PersonOrganizationalAssignmentEntityType, SATAxis.Domain.Entities.ExecutionOperationTypes.Move,
            ActionExecutionModes.Governed, 0, "Default", null, new[] { ActionExecutionModes.Governed }),
        new(PersonOrganizationalAssignmentEntityType, SATAxis.Domain.Entities.ExecutionOperationTypes.UpdateAttributes,
            ActionExecutionModes.Governed, 0, "Default", null, new[] { ActionExecutionModes.Governed }),
        new(
            PositionLaborRoleEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Delete,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            OrganizationUnitPositionLaborRoleEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Delete,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            PersonAdditionalLaborRoleAssignmentEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Delete,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            LaborRoleEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.ChangeTechnicalComposition,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            AgileTribeEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Delete,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            AgileSquadEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Delete,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            AgileChapterEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Delete,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            AgileGuildEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Delete,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            AgileRoleEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Delete,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            AgileStructureRoleConfigurationEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.RemoveRelation,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            AgileStructureRoleConfigurationEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.ChangeTechnicalComposition,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            PersonAgileRoleAssignmentEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.RemoveRelation,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(ScheduledJobEntityType, ExecutionOperationTypes.Create, ActionExecutionModes.Governed,
            0, "Default", null, ActionExecutionModes.All),
        new(ScheduledJobEntityType, ExecutionOperationTypes.UpdateAttributes, ActionExecutionModes.Governed,
            0, "Default", null, ActionExecutionModes.All),
        new(ScheduledJobEntityType, ExecutionOperationTypes.Activate, ActionExecutionModes.Governed,
            0, "Default", null, ActionExecutionModes.All),
        new(ScheduledJobEntityType, ExecutionOperationTypes.Deactivate, ActionExecutionModes.Governed,
            0, "Default", null, ActionExecutionModes.All),
        new(
            ScheduledJobEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Delete,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(ReportDefinitionEntityType, ExecutionOperationTypes.Create, ActionExecutionModes.Governed,
            0, "Default", null, ActionExecutionModes.All),
        new(ReportDefinitionEntityType, ExecutionOperationTypes.UpdateAttributes, ActionExecutionModes.Governed,
            0, "Default", null, ActionExecutionModes.All),
        new(ReportDefinitionEntityType, ExecutionOperationTypes.Activate, ActionExecutionModes.Governed,
            0, "Default", null, ActionExecutionModes.All),
        new(ReportDefinitionEntityType, ExecutionOperationTypes.Deactivate, ActionExecutionModes.Governed,
            0, "Default", null, ActionExecutionModes.All),
        new(
            ReportDefinitionEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Delete,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            CertificationCampaignEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Delete,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            MatrixGroupEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Delete,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            SysUserEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Delete,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            SysGroupEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Delete,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            SysRoleEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Delete,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            MatrixTemplateEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Delete,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            SecurityMatrixEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Delete,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            SecurityMatrixEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.PublishVersion,
            ActionExecutionModes.Governed,
            1,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            AccessPolicyExceptionEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Grant,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            AccessPolicyExceptionEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.UpdateAttributes,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            AccessPolicyExceptionEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.ExtendValidity,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            AccessPolicyExceptionEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Revoke,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            SoDRuleEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Delete,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            PositionEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Create,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            PositionEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.UpdateAttributes,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            PositionEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Activate,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            PositionEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Deactivate,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            LaborRoleEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Create,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            LaborRoleEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Activate,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            LaborRoleEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.UpdateAttributes,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            LaborRoleEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Deactivate,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            TechnicalRoleEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Create,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            TechnicalRoleEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.UpdateAttributes,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            TechnicalRoleEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Activate,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            TechnicalRoleEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Deactivate,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            TechnicalPermissionEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Create,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            TechnicalPermissionEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.UpdateAttributes,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            TechnicalPermissionEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Activate,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            TechnicalPermissionEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Deactivate,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            AgileTribeEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Create,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            AgileTribeEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.UpdateAttributes,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            AgileTribeEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Activate,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            AgileTribeEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Deactivate,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            AgileSquadEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Create,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            AgileSquadEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.UpdateAttributes,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            AgileSquadEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Activate,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            AgileSquadEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Deactivate,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            AgileChapterEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Create,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            AgileChapterEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.UpdateAttributes,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            AgileChapterEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Activate,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            AgileChapterEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Deactivate,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            AgileGuildEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Create,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            AgileGuildEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.UpdateAttributes,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            AgileGuildEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Activate,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            AgileGuildEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Deactivate,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            AgileRoleEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Create,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            AgileRoleEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Activate,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            AgileRoleEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Deactivate,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            AgileRoleEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.UpdateAttributes,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            AgileStructureRoleConfigurationEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.AssignRelation,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            AgileStructureRoleConfigurationEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Activate,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            AgileStructureRoleConfigurationEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.UpdateAttributes,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            AgileStructureRoleConfigurationEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Deactivate,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            PersonAgileRoleAssignmentEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.AssignRelation,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            PositionLaborRoleEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Create,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            PositionLaborRoleEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.UpdateAttributes,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            OrganizationUnitPositionEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.UpdateAttributes,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            OrganizationUnitEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Activate,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            OrganizationUnitEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Deactivate,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            PersonEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Activate,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            PersonEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Deactivate,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            AccountEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.UpdateAttributes,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            BusinessApplicationEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Activate,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            BusinessApplicationEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Deactivate,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            AccountEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Activate,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            AccountEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Deactivate,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            ActionExecutionModes.All
        ),
        new(
            AccountTechnicalConnectionEntityType,
            SATAxis.Domain.Entities.ExecutionOperationTypes.Reconcile,
            ActionExecutionModes.Governed,
            0,
            "Default",
            null,
            new[] { ActionExecutionModes.Governed }
        )
    };

    public static IReadOnlyList<ActionExecutionPolicyDto> Defaults { get; } =
        ModelBusinessActionCatalog.All.Select(action => new ActionExecutionPolicyDto(
            action.EntityType, action.OperationType, ActionExecutionModes.Governed, 0, "Default", null,
            action.PolicyEntityType == PersonEntityType && (action.PolicyOperationType is "MoveOrganizationalPosition" or "CancelOrganizationalSchedule" or "UpdatePrimaryOrganizationalPosition"
                || action.PolicyOperationType.StartsWith("ExtendAgileAssignmentIn", StringComparison.Ordinal)
                || action.PolicyOperationType.StartsWith("RemoveAgileAssignmentIn", StringComparison.Ordinal))
                ? [ActionExecutionModes.Governed] : ActionExecutionModes.All)
        {
            PolicyEntityType = action.PolicyEntityType, PolicyOperationType = action.PolicyOperationType,
            EntityLabel = action.EntityLabel, OperationLabel = action.OperationLabel, IsShared = action.IsShared
        }).ToArray();

    public static ActionExecutionPolicyDto? Find(
        string entityType,
        string operationType
    )
    {
        return Definitions.FirstOrDefault(x => string.Equals(x.EntityType, entityType, StringComparison.OrdinalIgnoreCase) && string.Equals(x.OperationType, operationType, StringComparison.OrdinalIgnoreCase))
            ?? Defaults.FirstOrDefault(x => string.Equals(x.EntityType, entityType, StringComparison.OrdinalIgnoreCase)
                && string.Equals(x.OperationType, operationType, StringComparison.OrdinalIgnoreCase));
    }

    public static string? Validate(
        SaveActionGovernancePolicyRequest policy
    )
    {
        if (string.IsNullOrWhiteSpace(policy.Code)
            || string.IsNullOrWhiteSpace(policy.Name)
            || string.IsNullOrWhiteSpace(policy.EntityType)
            || policy.SelectedOperations().Count == 0
            || policy.SelectedOperations().Any(string.IsNullOrWhiteSpace))
        {
            return "La política debe indicar código, nombre, entidad y operación.";
        }
        if (policy.RequiredApprovalCount < 0)
        {
            return "La cantidad de aprobaciones requeridas no puede ser negativa.";
        }
        if (!string.IsNullOrWhiteSpace(policy.Status)
            && !GovernancePolicyStatuses.All.Contains(policy.Status, StringComparer.OrdinalIgnoreCase))
        {
            return "El estado debe ser Active o Inactive.";
        }
        string? canonicalEntity = null;
        var selected = new HashSet<string>(StringComparer.Ordinal);
        foreach (var operation in policy.SelectedOperations())
        {
            var action = ModelBusinessActionCatalog.Find(policy.EntityType, operation);
            var definition = action is null ? null : Find(action.PolicyEntityType, action.PolicyOperationType);
            if (definition is null)
                return $"La acción {policy.EntityType}/{operation} no pertenece al catálogo configurable.";
            canonicalEntity ??= definition.EntityType;
            if (definition.EntityType != canonicalEntity)
                return "Las operaciones seleccionadas deben pertenecer a la misma entidad de gobierno.";
            if (!selected.Add(definition.OperationType))
                return "Las operaciones de la política no pueden estar repetidas.";
            if (policy.ExecutionMode is not null && !ActionExecutionModes.All.Contains(policy.ExecutionMode, StringComparer.OrdinalIgnoreCase))
                return "El modo de ejecución heredado no es válido.";
        }
        return null;
    }
}
