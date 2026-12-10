namespace SATAxis.Application.Auth;

public static class ActionGovernancePolicyPermissions
{
    public const string Read = "ActionGovernancePolicy.Read";
    public const string Create = "ActionGovernancePolicy.Create";
    public const string UpdateAttributes = "ActionGovernancePolicy.UpdateAttributes";
    public const string Activate = "ActionGovernancePolicy.Activate";
    public const string Deactivate = "ActionGovernancePolicy.Deactivate";
    public const string Delete = "ActionGovernancePolicy.Delete";
    public const string ManageAgileExpiration = "ActionGovernancePolicy.ManageAgileExpiration";
}

public static class AccessGovernancePolicyPermissions
{
    public const string Read = "AccessGovernancePolicy.Read";
    public const string Create = "AccessGovernancePolicy.Create";
    public const string UpdateAttributes = "AccessGovernancePolicy.UpdateAttributes";
    public const string Activate = "AccessGovernancePolicy.Activate";
    public const string Deactivate = "AccessGovernancePolicy.Deactivate";
    public const string Delete = "AccessGovernancePolicy.Delete";
}

public static class ChangeTaskPermissions
{
    public const string Read = "ChangeTask.Read";
    public const string Dispatch = "ChangeTask.Dispatch";
    public const string RetryDispatch = "ChangeTask.RetryDispatch";
    public const string Withdraw = "ChangeTask.Withdraw";
    public const string AcknowledgeAgileExpiration = "ChangeTask.AcknowledgeAgileExpiration";
}

public static class TechnicalPlatformPermissions
{
    public const string Read = "TechnicalPlatform.Read";
    public const string Create = "TechnicalPlatform.Create";
    public const string UpdateAttributes = "TechnicalPlatform.UpdateAttributes";
    public const string Activate = "TechnicalPlatform.Activate";
    public const string Deactivate = "TechnicalPlatform.Deactivate";
    public const string Delete = "TechnicalPlatform.Delete";
}

public static class TechnicalRolePermissions
{
    public const string Read = "TechnicalRole.Read";
    public const string Create = "TechnicalRole.Create";
    public const string UpdateAttributes = "TechnicalRole.UpdateAttributes";
    public const string Activate = "TechnicalRole.Activate";
    public const string Deactivate = "TechnicalRole.Deactivate";
    public const string Delete = "TechnicalRole.Delete";
    public const string ChangeTechnicalComposition = "TechnicalRole.ChangeTechnicalComposition";
    public const string ConfigureOperations = "TechnicalRole.ConfigureOperations";
}

public static class TechnicalPermissionPermissions
{
    public const string Read = "TechnicalPermission.Read";
    public const string Create = "TechnicalPermission.Create";
    public const string UpdateAttributes = "TechnicalPermission.UpdateAttributes";
    public const string Activate = "TechnicalPermission.Activate";
    public const string Deactivate = "TechnicalPermission.Deactivate";
    public const string Delete = "TechnicalPermission.Delete";
    public const string ConfigureOperations = "TechnicalPermission.ConfigureOperations";
}

public static class AgileTribePermissions
{
    public const string Read = "AgileTribe.Read";
    public const string Create = "AgileTribe.Create";
    public const string UpdateAttributes = "AgileTribe.UpdateAttributes";
    public const string UpdateValidity = "AgileTribe.UpdateValidity";
    public const string Activate = "AgileTribe.Activate";
    public const string Deactivate = "AgileTribe.Deactivate";
    public const string Delete = "AgileTribe.Delete";
}

public static class AgileSquadPermissions
{
    public const string Read = "AgileSquad.Read";
    public const string Create = "AgileSquad.Create";
    public const string UpdateAttributes = "AgileSquad.UpdateAttributes";
    public const string UpdateValidity = "AgileSquad.UpdateValidity";
    public const string Activate = "AgileSquad.Activate";
    public const string Deactivate = "AgileSquad.Deactivate";
    public const string Delete = "AgileSquad.Delete";
}

public static class AgileChapterPermissions
{
    public const string Read = "AgileChapter.Read";
    public const string Create = "AgileChapter.Create";
    public const string UpdateAttributes = "AgileChapter.UpdateAttributes";
    public const string Activate = "AgileChapter.Activate";
    public const string Deactivate = "AgileChapter.Deactivate";
    public const string Delete = "AgileChapter.Delete";
}

public static class AgileGuildPermissions
{
    public const string Read = "AgileGuild.Read";
    public const string Create = "AgileGuild.Create";
    public const string UpdateAttributes = "AgileGuild.UpdateAttributes";
    public const string Activate = "AgileGuild.Activate";
    public const string Deactivate = "AgileGuild.Deactivate";
    public const string Delete = "AgileGuild.Delete";
}

public static class AgileRolePermissions
{
    public const string Read = "AgileRole.Read";
    public const string Create = "AgileRole.Create";
    public const string UpdateAttributes = "AgileRole.UpdateAttributes";
    public const string Activate = "AgileRole.Activate";
    public const string Deactivate = "AgileRole.Deactivate";
    public const string Delete = "AgileRole.Delete";
    public const string AssignStructureRole = "AgileRole.AssignStructureRole";
    public const string RemoveStructureRole = "AgileRole.RemoveStructureRole";
    public const string ActivateStructureRole = "AgileRole.ActivateStructureRole";
    public const string DeactivateStructureRole = "AgileRole.DeactivateStructureRole";
    public const string UpdateStructureRoleValidity = "AgileRole.UpdateStructureRoleValidity";
    public const string ChangeTechnicalComposition = "AgileRole.ChangeTechnicalComposition";
}

public static class BusinessApplicationPermissions
{
    public const string Read = "BusinessApplication.Read";
    public const string Create = "BusinessApplication.Create";
    public const string UpdateAttributes = "BusinessApplication.UpdateAttributes";
    public const string Activate = "BusinessApplication.Activate";
    public const string Deactivate = "BusinessApplication.Deactivate";
    public const string Delete = "BusinessApplication.Delete";
    public const string UpdateConnectors = "BusinessApplication.UpdateConnectors";
    public const string UpdateExternalIdentifier = "BusinessApplication.UpdateExternalIdentifier";
}

public static class AccountPermissions
{
    public const string Read = "Account.Read";
    public const string Create = "Account.Create";
    public const string UpdateAttributes = "Account.UpdateAttributes";
    public const string Activate = "Account.Activate";
    public const string Deactivate = "Account.Deactivate";
    public const string Delete = "Account.Delete";
    public const string UpdateConnectors = "Account.UpdateConnectors";
    public const string UpdateMainAccount = "Account.UpdateMainAccount";
    public const string UpdateOwnership = "Account.UpdateOwnership";
    public const string SynchronizeAccess = "Account.SynchronizeAccess";
    public const string ReadRecipients = "Account.ReadRecipients";
    public const string ManageRecipients = "Account.ManageRecipients";
    public const string ReadDiscovery = "Account.ReadDiscovery";
    public const string PreviewDiscovery = "Account.PreviewDiscovery";
    public const string ResolveDiscoveryOwnership = "Account.ResolveDiscoveryOwnership";
    public const string EvaluateNamePolicy = "Account.EvaluateNamePolicy";
}

public static class ConnectorPermissions
{
    public const string Read = "Connector.Read";
    public const string Create = "Connector.Create";
    public const string UpdateAttributes = "Connector.UpdateAttributes";
    public const string Activate = "Connector.Activate";
    public const string Deactivate = "Connector.Deactivate";
    public const string Delete = "Connector.Delete";
    public const string ConfigureOperations = "Connector.ConfigureOperations";
    public const string TestConnection = "Connector.TestConnection";
    public const string PreviewData = "Connector.PreviewData";
    public const string ExecuteRead = "Connector.ExecuteRead";
    public const string ReadExecutionDetails = "Connector.ReadExecutionDetails";
    public const string ReadRawSnapshots = "Connector.ReadRawSnapshots";
}

public static class TechnicalConnectionPermissions
{
    public const string UpdateAuthenticationConnection = "TechnicalConnection.UpdateAuthenticationConnection";
    public const string Read = "TechnicalConnection.Read";
    public const string Create = "TechnicalConnection.Create";
    public const string UpdateAttributes = "TechnicalConnection.UpdateAttributes";
    public const string Activate = "TechnicalConnection.Activate";
    public const string Deactivate = "TechnicalConnection.Deactivate";
    public const string Delete = "TechnicalConnection.Delete";
    public const string RotateCredentials = "TechnicalConnection.RotateCredentials";
}

public static class WorkerPermissions
{
    public const string Read = "Worker.Read";
    public const string ReadLogs = "Worker.ReadLogs";
    public const string ReadMetrics = "Worker.ReadMetrics";
    public const string ReadSettings = "Worker.ReadSettings";
    public const string UpdateSettings = "Worker.UpdateSettings";
    public const string ControlQueue = "Worker.ControlQueue";
    public const string RestartService = "Worker.RestartService";
    public const string RunDiagnostics = "Worker.RunDiagnostics";
    public const string ReportProgress = "Worker.ReportProgress";
    public const string Observe = "Worker.Observe";
    public const string Retry = "Worker.Retry";
    public const string Pause = "Worker.Pause";
    public const string Resume = "Worker.Resume";
    public const string Cancel = "Worker.Cancel";
    public const string ResolveOutcome = "Worker.ResolveOutcome";
    public const string CloseAdministrative = "Worker.CloseAdministrative";
    public const string RecoverOperability = "Worker.RecoverOperability";
}

public static class AccessDeviationPermissions
{
    public const string Read = "AccessDeviation.Read";
    public const string Assign = "AccessDeviation.Assign";
    public const string MarkFalsePositive = "AccessDeviation.MarkFalsePositive";
    public const string AcceptRisk = "AccessDeviation.AcceptRisk";
    public const string ResolveRecipient = "AccessDeviation.ResolveRecipient";
    public const string Grant = "AccessDeviation.Grant";
    public const string Revoke = "AccessDeviation.Revoke";
}

public static class AccessOperationPermissions
{
    public const string ReceiveMissingReasonAlerts = "AccessOperation.ReceiveMissingReasonAlerts";
    public const string Dispatch = "AccessOperation.Dispatch";
    public const string RetryDispatch = "AccessOperation.RetryDispatch";
    public const string Execute = "AccessOperation.Execute";
    public const string Verify = "AccessOperation.Verify";
    public const string RequestException = "AccessOperation.RequestException";
    public const string Review = "AccessOperation.Review";
    public const string ReadEvidence = "AccessOperation.ReadEvidence";
    public const string ReadHistory = "AccessOperation.ReadHistory";
}

public static class AccessReconciliationPermissions
{
    public const string Read = "AccessReconciliation.Read";
    public const string Run = "AccessReconciliation.Run";
}

public static class AccessPolicyExceptionPermissions
{
    public const string Read = "AccessPolicyException.Read";
    public const string Grant = "AccessPolicyException.Grant";
    public const string UpdateAttributes = "AccessPolicyException.UpdateAttributes";
    public const string ExtendValidity = "AccessPolicyException.ExtendValidity";
    public const string Revoke = "AccessPolicyException.Revoke";
}

public static class CertificationCampaignPermissions
{
    public const string ReadAcrossCompanies = "CertificationCampaign.ReadAcrossCompanies";
    public const string ManageWithinCompany = "CertificationCampaign.ManageWithinCompany";
    public const string ManageAcrossCompanies = "CertificationCampaign.ManageAcrossCompanies";
    public const string Read = "CertificationCampaign.Read";
    public const string Preview = "CertificationCampaign.Preview";
    public const string Create = "CertificationCampaign.Create";
    public const string UpdateAttributes = "CertificationCampaign.UpdateAttributes";
    public const string Delete = "CertificationCampaign.Delete";
    public const string RunManually = "CertificationCampaign.RunManually";
    public const string Schedule = "CertificationCampaign.Schedule";
    public const string CancelSchedule = "CertificationCampaign.CancelSchedule";
    public const string PauseSchedule = "CertificationCampaign.PauseSchedule";
    public const string ResumeSchedule = "CertificationCampaign.ResumeSchedule";
    public const string ReadRawCatalog = "CertificationCampaign.ReadRawCatalog";
}

public static class CertificationCampaignRunPermissions
{
    public const string AnnotateOtherVerifiers = "CertificationCampaignRun.AnnotateOtherVerifiers";
    public const string VerifyOtherVerifiers = "CertificationCampaignRun.VerifyOtherVerifiers";
    public const string Read = "CertificationCampaignRun.Read";
    public const string Pause = "CertificationCampaignRun.Pause";
    public const string Resume = "CertificationCampaignRun.Resume";
    public const string Cancel = "CertificationCampaignRun.Cancel";
    public const string Verify = "CertificationCampaignRun.Verify";
    public const string ExecuteAgain = "CertificationCampaignRun.ExecuteAgain";
    public const string RetryFailedSources = "CertificationCampaignRun.RetryFailedSources";
    public const string Remediate = "CertificationCampaignRun.Remediate";
    public const string GrantExceptions = "CertificationCampaignRun.GrantExceptions";
    public const string Annotate = "CertificationCampaignRun.Annotate";
    public const string ExportPdf = "CertificationCampaignRun.ExportPdf";
}

public static class ScheduledJobPermissions
{
    public const string Read = "ScheduledJob.Read";
    public const string Create = "ScheduledJob.Create";
    public const string UpdateAttributes = "ScheduledJob.UpdateAttributes";
    public const string Delete = "ScheduledJob.Delete";
    public const string Activate = "ScheduledJob.Activate";
    public const string Deactivate = "ScheduledJob.Deactivate";
    public const string RunManually = "ScheduledJob.RunManually";
    public const string ControlQueue = "ScheduledJob.ControlQueue";
}

public static class MatrixGroupPermissions
{
    public const string Read = "MatrixGroup.Read";
    public const string Create = "MatrixGroup.Create";
    public const string UpdateAttributes = "MatrixGroup.UpdateAttributes";
    public const string Delete = "MatrixGroup.Delete";
}

public static class MatrixTemplatePermissions
{
    public const string Read = "MatrixTemplate.Read";
    public const string Create = "MatrixTemplate.Create";
    public const string UpdateAttributes = "MatrixTemplate.UpdateAttributes";
    public const string UpdateFields = "MatrixTemplate.UpdateFields";
    public const string Delete = "MatrixTemplate.Delete";
}

public static class SecurityMatrixPermissions
{
    public const string Read = "SecurityMatrix.Read";
    public const string Create = "SecurityMatrix.Create";
    public const string UpdateAttributes = "SecurityMatrix.UpdateAttributes";
    public const string Delete = "SecurityMatrix.Delete";
    public const string CreateVersion = "SecurityMatrix.CreateVersion";
    public const string SubmitVersion = "SecurityMatrix.SubmitVersion";
    public const string DecideVersion = "SecurityMatrix.DecideVersion";
    public const string PublishVersion = "SecurityMatrix.PublishVersion";
    public const string ExportCsv = "SecurityMatrix.ExportCsv";
    public const string DownloadOriginal = "SecurityMatrix.DownloadOriginal";
}

public static class MatrixImportPermissions
{
    public const string Read = "MatrixImport.Read";
    public const string Prepare = "MatrixImport.Prepare";
    public const string Commit = "MatrixImport.Commit";
    public const string Cancel = "MatrixImport.Cancel";
    public const string DownloadSource = "MatrixImport.DownloadSource";
}

public static class SoDRulePermissions
{
    public const string Read = "SoDRule.Read";
    public const string Create = "SoDRule.Create";
    public const string UpdateAttributes = "SoDRule.UpdateAttributes";
    public const string Activate = "SoDRule.Activate";
    public const string Deactivate = "SoDRule.Deactivate";
    public const string Delete = "SoDRule.Delete";
}

public static class SoDViolationPermissions
{
    public const string Read = "SoDViolation.Read";
    public const string Scan = "SoDViolation.Scan";
}

public static class SysUserPermissions
{
    public const string Read = "SysUser.Read";
    public const string Create = "SysUser.Create";
    public const string UpdateAttributes = "SysUser.UpdateAttributes";
    public const string Activate = "SysUser.Activate";
    public const string Deactivate = "SysUser.Deactivate";
    public const string Delete = "SysUser.Delete";
    public const string UpdateAuthentication = "SysUser.UpdateAuthentication";
    public const string UpdateSystemAssignments = "SysUser.UpdateSystemAssignments";
}

public static class SysGroupPermissions
{
    public const string Read = "SysGroup.Read";
    public const string Create = "SysGroup.Create";
    public const string UpdateAttributes = "SysGroup.UpdateAttributes";
    public const string Activate = "SysGroup.Activate";
    public const string Deactivate = "SysGroup.Deactivate";
    public const string Delete = "SysGroup.Delete";
    public const string UpdateSystemRoles = "SysGroup.UpdateSystemRoles";
}

public static class SysRolePermissions
{
    public const string Read = "SysRole.Read";
    public const string Create = "SysRole.Create";
    public const string UpdateAttributes = "SysRole.UpdateAttributes";
    public const string Activate = "SysRole.Activate";
    public const string Deactivate = "SysRole.Deactivate";
    public const string Delete = "SysRole.Delete";
    public const string UpdateSystemPermissions = "SysRole.UpdateSystemPermissions";
}

public static class SecurityAdministrationPermissions
{
    public static IReadOnlyList<string> RecoveryGrants { get; } = [
        SysRolePermissions.Read, SysRolePermissions.Create, SysRolePermissions.Activate, SysRolePermissions.UpdateSystemPermissions,
        SysUserPermissions.Read, SysUserPermissions.Create, SysUserPermissions.Activate,
        SysUserPermissions.UpdateAuthentication, SysUserPermissions.UpdateSystemAssignments,
        SysGroupPermissions.Read, SysGroupPermissions.Create, SysGroupPermissions.Activate, SysGroupPermissions.UpdateSystemRoles
    ];
}

public static class ConfigurationPermissions
{
    public const string VerifyInstallerConnectivity = "Configuration.VerifyInstallerConnectivity";
    public const string Read = "Configuration.Read";
    public const string UpdateGeneral = "Configuration.UpdateGeneral";
    public const string ManageDirectory = "Configuration.ManageDirectory";
    public const string ManageMail = "Configuration.ManageMail";
    public const string ManageGovernance = "Configuration.ManageGovernance";
    public const string ManageTestData = "Configuration.ManageTestData";
    public const string ResetDatabase = "Configuration.ResetDatabase";
}

public static class NotificationAdministrationPermissions
{
    public const string ManageSettings = "NotificationAdministration.ManageSettings";
}

public static class DashboardPermissions
{
    public const string ReadExecutive = "Dashboard.ReadExecutive";
    public const string ReadInventories = "Dashboard.ReadInventories";
    public const string ReadAdvanced = "Dashboard.ReadAdvanced";
}

public static class AuditLogPermissions
{
    public const string Read = "AuditLog.Read";
    public const string ReadDetails = "AuditLog.ReadDetails";
    public const string ReadTechnical = "AuditLog.ReadTechnical";
    public const string Export = "AuditLog.Export";
}

public static class ReportCenterPermissions
{
    public const string Read = "ReportCenter.Read";
    public const string Export = "ReportCenter.Export";
}

public static class ReportRunPermissions
{
    public const string Read = "ReportRun.Read";
    public const string Download = "ReportRun.Download";
}

public static class ReportDefinitionPermissions
{
    public const string Read = "ReportDefinition.Read";
    public const string Create = "ReportDefinition.Create";
    public const string UpdateAttributes = "ReportDefinition.UpdateAttributes";
    public const string Activate = "ReportDefinition.Activate";
    public const string Deactivate = "ReportDefinition.Deactivate";
    public const string Delete = "ReportDefinition.Delete";
}
