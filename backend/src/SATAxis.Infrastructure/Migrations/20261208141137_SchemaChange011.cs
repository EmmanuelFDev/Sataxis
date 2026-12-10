using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SATAxis.Infrastructure.Migrations
{
    public partial class SchemaChange011 : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                INSERT INTO [sataxis].[SysRoleResourcePermission] ([SysRoleId], [PermissionKey])
                SELECT r.[Id], p.[PermissionKey]
                FROM [sataxis].[SysRole] r
                CROSS JOIN (VALUES
                    (N'AgileTribe.Read', 1),
                    (N'AgileTribe.Create', 0),
                    (N'AgileTribe.UpdateAttributes', 0),
                    (N'AgileTribe.Activate', 0),
                    (N'AgileTribe.Deactivate', 0),
                    (N'AgileTribe.Delete', 0),
                    (N'AgileSquad.Read', 1),
                    (N'AgileSquad.Create', 0),
                    (N'AgileSquad.UpdateAttributes', 0),
                    (N'AgileSquad.Activate', 0),
                    (N'AgileSquad.Deactivate', 0),
                    (N'AgileSquad.Delete', 0),
                    (N'AgileChapter.Read', 1),
                    (N'AgileChapter.Create', 0),
                    (N'AgileChapter.UpdateAttributes', 0),
                    (N'AgileChapter.Activate', 0),
                    (N'AgileChapter.Deactivate', 0),
                    (N'AgileChapter.Delete', 0),
                    (N'AgileGuild.Read', 1),
                    (N'AgileGuild.Create', 0),
                    (N'AgileGuild.UpdateAttributes', 0),
                    (N'AgileGuild.Activate', 0),
                    (N'AgileGuild.Deactivate', 0),
                    (N'AgileGuild.Delete', 0),
                    (N'AgileRole.Read', 1),
                    (N'AgileRole.Create', 0),
                    (N'AgileRole.UpdateAttributes', 0),
                    (N'AgileRole.Activate', 0),
                    (N'AgileRole.Deactivate', 0),
                    (N'AgileRole.Delete', 0),
                    (N'AgileRole.AssignStructureRole', 0),
                    (N'AgileRole.RemoveStructureRole', 0),
                    (N'AgileRole.ActivateStructureRole', 0),
                    (N'AgileRole.DeactivateStructureRole', 0),
                    (N'AgileRole.UpdateStructureRoleValidity', 0),
                    (N'AgileRole.ChangeTechnicalComposition', 0),
                    (N'BusinessApplication.Read', 1),
                    (N'BusinessApplication.Create', 0),
                    (N'BusinessApplication.UpdateAttributes', 0),
                    (N'BusinessApplication.Activate', 0),
                    (N'BusinessApplication.Deactivate', 0),
                    (N'BusinessApplication.Delete', 0),
                    (N'BusinessApplication.UpdateConnectors', 0),
                    (N'BusinessApplication.UpdateExternalIdentifier', 0),
                    (N'Account.Read', 1),
                    (N'Account.Create', 0),
                    (N'Account.UpdateAttributes', 0),
                    (N'Account.Activate', 0),
                    (N'Account.Deactivate', 0),
                    (N'Account.Delete', 0),
                    (N'Account.UpdateConnectors', 0),
                    (N'Account.UpdateMainAccount', 0),
                    (N'Account.UpdateOwnership', 0),
                    (N'Account.SynchronizeAccess', 0),
                    (N'Account.ReadRecipients', 0),
                    (N'Account.ManageRecipients', 0),
                    (N'Account.ReadDiscovery', 0),
                    (N'Account.PreviewDiscovery', 0),
                    (N'Account.ResolveDiscoveryOwnership', 0),
                    (N'Account.EvaluateNamePolicy', 0),
                    (N'Connector.Read', 1),
                    (N'Connector.Create', 2),
                    (N'Connector.UpdateAttributes', 2),
                    (N'Connector.Activate', 2),
                    (N'Connector.Deactivate', 2),
                    (N'Connector.Delete', 2),
                    (N'Connector.ConfigureOperations', 2),
                    (N'Connector.TestConnection', 2),
                    (N'Connector.PreviewData', 2),
                    (N'Connector.ExecuteRead', 2),
                    (N'Connector.ReadExecutionDetails', 2),
                    (N'Connector.ReadRawSnapshots', 2),
                    (N'TechnicalConnection.Read', 1),
                    (N'TechnicalConnection.Create', 2),
                    (N'TechnicalConnection.UpdateAttributes', 2),
                    (N'TechnicalConnection.Activate', 2),
                    (N'TechnicalConnection.Deactivate', 2),
                    (N'TechnicalConnection.Delete', 2),
                    (N'TechnicalConnection.RotateCredentials', 2),
                    (N'ActionGovernancePolicy.Read', 1),
                    (N'ActionGovernancePolicy.Create', 3),
                    (N'ActionGovernancePolicy.UpdateAttributes', 3),
                    (N'ActionGovernancePolicy.Activate', 3),
                    (N'ActionGovernancePolicy.Deactivate', 3),
                    (N'ActionGovernancePolicy.Delete', 3),
                    (N'ActionGovernancePolicy.ManageSettings', 3),
                    (N'ActionGovernancePolicy.ManageAgileExpiration', 3),
                    (N'AccessGovernancePolicy.Read', 1),
                    (N'AccessGovernancePolicy.Create', 0),
                    (N'AccessGovernancePolicy.UpdateAttributes', 0),
                    (N'AccessGovernancePolicy.Activate', 0),
                    (N'AccessGovernancePolicy.Deactivate', 0),
                    (N'AccessGovernancePolicy.Delete', 0),
                    (N'CertificationCampaign.Read', 1),
                    (N'CertificationCampaign.Preview', 8),
                    (N'CertificationCampaign.Create', 8),
                    (N'CertificationCampaign.UpdateAttributes', 8),
                    (N'CertificationCampaign.Delete', 0),
                    (N'CertificationCampaign.RunManually', 8),
                    (N'CertificationCampaign.Schedule', 8),
                    (N'CertificationCampaign.CancelSchedule', 8),
                    (N'CertificationCampaign.PauseSchedule', 8),
                    (N'CertificationCampaign.ResumeSchedule', 8),
                    (N'CertificationCampaign.ReadRawCatalog', 0),
                    (N'CertificationCampaignRun.Read', 1),
                    (N'CertificationCampaignRun.Pause', 8),
                    (N'CertificationCampaignRun.Resume', 8),
                    (N'CertificationCampaignRun.Cancel', 8),
                    (N'CertificationCampaignRun.Verify', 1),
                    (N'CertificationCampaignRun.ExecuteAgain', 0),
                    (N'CertificationCampaignRun.RunDirect', 2),
                    (N'CertificationCampaignRun.RetryFailedSources', 0),
                    (N'CertificationCampaignRun.Remediate', 0),
                    (N'CertificationCampaignRun.GrantExceptions', 0),
                    (N'CertificationCampaignRun.Annotate', 8),
                    (N'CertificationCampaignRun.ExportPdf', 1),
                    (N'CertificationEvidencePackage.Read', 9),
                    (N'CertificationEvidencePackage.Generate', 9),
                    (N'ScheduledJob.Read', 1),
                    (N'ScheduledJob.Create', 0),
                    (N'ScheduledJob.UpdateAttributes', 0),
                    (N'ScheduledJob.Delete', 0),
                    (N'ScheduledJob.Activate', 0),
                    (N'ScheduledJob.Deactivate', 0),
                    (N'ScheduledJob.RunManually', 0),
                    (N'ScheduledJob.ControlQueue', 0),
                    (N'MatrixGroup.Read', 1),
                    (N'MatrixGroup.Create', 0),
                    (N'MatrixGroup.UpdateAttributes', 0),
                    (N'MatrixGroup.Delete', 0),
                    (N'MatrixTemplate.Read', 1),
                    (N'MatrixTemplate.Create', 0),
                    (N'MatrixTemplate.UpdateAttributes', 0),
                    (N'MatrixTemplate.UpdateFields', 0),
                    (N'MatrixTemplate.Delete', 0),
                    (N'SecurityMatrix.Read', 1),
                    (N'SecurityMatrix.Create', 0),
                    (N'SecurityMatrix.UpdateAttributes', 0),
                    (N'SecurityMatrix.Delete', 0),
                    (N'SecurityMatrix.CreateVersion', 0),
                    (N'SecurityMatrix.SubmitVersion', 0),
                    (N'SecurityMatrix.DecideVersion', 10),
                    (N'SecurityMatrix.PublishVersion', 0),
                    (N'SecurityMatrix.ExportCsv', 1),
                    (N'SecurityMatrix.DownloadOriginal', 0),
                    (N'MatrixImport.Read', 2),
                    (N'MatrixImport.Prepare', 2),
                    (N'MatrixImport.Commit', 2),
                    (N'MatrixImport.Cancel', 2),
                    (N'MatrixImport.DownloadSource', 2),
                    (N'SoDRule.Read', 1),
                    (N'SoDRule.Create', 0),
                    (N'SoDRule.UpdateAttributes', 0),
                    (N'SoDRule.Activate', 0),
                    (N'SoDRule.Deactivate', 0),
                    (N'SoDRule.Delete', 0),
                    (N'SoDViolation.Read', 9),
                    (N'SoDViolation.Scan', 9),
                    (N'SysUser.Read', 3),
                    (N'SysUser.Create', 3),
                    (N'SysUser.UpdateAttributes', 3),
                    (N'SysUser.Activate', 3),
                    (N'SysUser.Deactivate', 3),
                    (N'SysUser.Delete', 3),
                    (N'SysUser.UpdateAuthentication', 3),
                    (N'SysUser.UpdateSystemAssignments', 3),
                    (N'SysGroup.Read', 0),
                    (N'SysGroup.Create', 3),
                    (N'SysGroup.UpdateAttributes', 3),
                    (N'SysGroup.Activate', 3),
                    (N'SysGroup.Deactivate', 3),
                    (N'SysGroup.Delete', 3),
                    (N'SysGroup.UpdateSystemRoles', 3),
                    (N'SysRole.Read', 3),
                    (N'SysRole.Create', 3),
                    (N'SysRole.UpdateAttributes', 3),
                    (N'SysRole.Activate', 3),
                    (N'SysRole.Deactivate', 3),
                    (N'SysRole.Delete', 3),
                    (N'SysRole.UpdateSystemPermissions', 3),
                    (N'SecurityAdministration.ManagePrivilegedAccess', 3),
                    (N'Configuration.Read', 0),
                    (N'Configuration.UpdateGeneral', 0),
                    (N'Configuration.ManageDirectory', 3),
                    (N'Configuration.ManageMail', 0),
                    (N'Configuration.ManageGovernance', 3),
                    (N'Configuration.ManageTestData', 0),
                    (N'Configuration.ResetDatabase', 3),
                    (N'Configuration.ReadRawParameters', 3),
                    (N'NotificationAdministration.Read', 0),
                    (N'NotificationAdministration.ReadApprovers', 0),
                    (N'NotificationAdministration.ManageSettings', 3),
                    (N'Dashboard.ReadExecutive', 1),
                    (N'Dashboard.ReadInventories', 0),
                    (N'Dashboard.ReadAdvanced', 0),
                    (N'AuditLog.Read', 9),
                    (N'AuditLog.ReadDetails', 9),
                    (N'AuditLog.ReadTechnical', 9),
                    (N'ReportCenter.Read', 1),
                    (N'ReportCenter.Export', 1),
                    (N'ReportRun.Read', 1),
                    (N'ReportRun.Download', 1),
                    (N'ReportDefinition.Read', 0),
                    (N'ReportDefinition.Create', 0),
                    (N'ReportDefinition.UpdateAttributes', 0),
                    (N'ReportDefinition.Activate', 0),
                    (N'ReportDefinition.Deactivate', 0),
                    (N'ReportDefinition.Delete', 0),
                    (N'AuditLog.Export', 9),
                    (N'ChangeTask.Read', 0),
                    (N'ChangeTask.Dispatch', 0),
                    (N'ChangeTask.RetryDispatch', 0),
                    (N'ChangeTask.Withdraw', 0),
                    (N'ChangeTask.ExtendAgileExpiration', 0),
                    (N'ChangeTask.AcknowledgeAgileExpiration', 0),
                    (N'Approval.DecideModel', 0),
                    (N'Approval.DecideAccess', 4),
                    (N'Worker.Read', 1),
                    (N'Worker.ReadLogs', 1),
                    (N'Worker.ReadMetrics', 1),
                    (N'Worker.ReadSettings', 0),
                    (N'Worker.UpdateSettings', 0),
                    (N'Worker.ControlQueue', 0),
                    (N'Worker.RestartService', 0),
                    (N'Worker.RunDiagnostics', 0),
                    (N'Worker.ReportProgress', 0),
                    (N'Worker.Observe', 0),
                    (N'Worker.Retry', 0),
                    (N'Worker.Pause', 0),
                    (N'Worker.Resume', 0),
                    (N'Worker.Cancel', 0),
                    (N'Worker.ResolveOutcome', 0),
                    (N'Worker.CloseAdministrative', 0),
                    (N'Worker.RecoverOperability', 0),
                    (N'AccessDeviation.Read', 1),
                    (N'AccessDeviation.Assign', 6),
                    (N'AccessDeviation.MarkFalsePositive', 6),
                    (N'AccessDeviation.AcceptRisk', 6),
                    (N'AccessDeviation.ResolveRecipient', 4),
                    (N'AccessDeviation.Grant', 4),
                    (N'AccessDeviation.Revoke', 4),
                    (N'AccessOperation.Dispatch', 5),
                    (N'AccessOperation.RetryDispatch', 5),
                    (N'AccessOperation.Execute', 5),
                    (N'AccessOperation.Verify', 4),
                    (N'AccessOperation.RequestException', 7),
                    (N'AccessOperation.Review', 4),
                    (N'AccessPolicyException.Read', 1),
                    (N'AccessPolicyException.Grant', 0),
                    (N'AccessPolicyException.UpdateAttributes', 0),
                    (N'AccessPolicyException.ExtendValidity', 0),
                    (N'AccessPolicyException.Revoke', 0),
                    (N'AccessReconciliation.Read', 1),
                    (N'AccessReconciliation.Run', 2),
                    (N'AccessOperation.ReadEvidence', 1),
                    (N'AccessOperation.ReadHistory', 1),
                    (N'TechnicalPlatform.Read', 1),
                    (N'TechnicalPlatform.Create', 0),
                    (N'TechnicalPlatform.UpdateAttributes', 0),
                    (N'TechnicalPlatform.Activate', 0),
                    (N'TechnicalPlatform.Deactivate', 0),
                    (N'TechnicalPlatform.Delete', 0),
                    (N'TechnicalRole.Read', 1),
                    (N'TechnicalRole.Create', 0),
                    (N'TechnicalRole.UpdateAttributes', 0),
                    (N'TechnicalRole.Activate', 0),
                    (N'TechnicalRole.Deactivate', 0),
                    (N'TechnicalRole.Delete', 0),
                    (N'TechnicalRole.ChangeTechnicalComposition', 0),
                    (N'TechnicalRole.ConfigureOperations', 0),
                    (N'TechnicalRole.SynchronizeAccess', 0),
                    (N'TechnicalPermission.Read', 1),
                    (N'TechnicalPermission.Create', 0),
                    (N'TechnicalPermission.UpdateAttributes', 0),
                    (N'TechnicalPermission.Activate', 0),
                    (N'TechnicalPermission.Deactivate', 0),
                    (N'TechnicalPermission.Delete', 0),
                    (N'TechnicalPermission.ConfigureOperations', 0),
                    (N'Person.AssignAgileRoleInTribe', 0),
                    (N'Person.ExtendAgileAssignmentInTribe', 0),
                    (N'Person.RemoveAgileAssignmentInTribe', 0),
                    (N'Person.AssignAgileRoleInSquad', 0),
                    (N'Person.ExtendAgileAssignmentInSquad', 0),
                    (N'Person.RemoveAgileAssignmentInSquad', 0),
                    (N'Person.AssignAgileRoleInChapter', 0),
                    (N'Person.ExtendAgileAssignmentInChapter', 0),
                    (N'Person.RemoveAgileAssignmentInChapter', 0),
                    (N'Person.AssignAgileRoleInGuild', 0),
                    (N'Person.ExtendAgileAssignmentInGuild', 0),
                    (N'Person.RemoveAgileAssignmentInGuild', 0)
                ) p([PermissionKey], [GrantScope])
                WHERE r.[IsDeleted] = 0 AND r.[CreationPending] = 0
                    AND (r.[Code] = N'SUPER_ADMIN' OR (r.[Code] = N'IAM_ADMIN' AND p.[GrantScope] <> 3)
                        OR (p.[GrantScope] = 1 AND r.[Code] IN
                            (N'APPLICATION_OWNER', N'AREA_MANAGER', N'CERTIFIER', N'REMEDIATOR',
                             N'AUDITOR', N'CONNECTOR_OPERATOR', N'READ_ONLY_USER'))
                        OR (p.[GrantScope] = 2 AND r.[Code] = N'CONNECTOR_OPERATOR')
                        OR (p.[GrantScope] = 4 AND r.[Code] IN (N'CERTIFIER', N'REMEDIATOR'))
                        OR (p.[GrantScope] = 5 AND r.[Code] = N'REMEDIATOR')
                        OR (p.[GrantScope] = 6 AND r.[Code] IN (N'CERTIFIER', N'AUDITOR'))
                        OR (p.[GrantScope] = 7 AND r.[Code] IN (N'CERTIFIER', N'REMEDIATOR', N'AUDITOR'))
                        OR (p.[GrantScope] = 8 AND r.[Code] IN (N'CERTIFIER', N'APPLICATION_OWNER', N'AREA_MANAGER'))
                        OR (p.[GrantScope] = 9 AND r.[Code] = N'AUDITOR')
                        OR (p.[GrantScope] = 10 AND r.[Code] = N'APPLICATION_OWNER'))
                    AND NOT EXISTS (SELECT 1 FROM [sataxis].[SysRoleResourcePermission] g
                        WHERE g.[SysRoleId] = r.[Id] AND g.[PermissionKey] = p.[PermissionKey]);
                """);

            migrationBuilder.Sql("""
                ;WITH Menus AS (
                    SELECT r.Id, r.Code, parsed.Document,
                        CASE WHEN EXISTS (SELECT 1 FROM OPENJSON(parsed.Document) v WHERE v.[key] = 'version' AND v.[type] = 2
                            AND TRY_CONVERT(int, v.[value]) >= 3) THEN 1 ELSE 0 END AS Modern,
                        CASE WHEN EXISTS (SELECT 1 FROM OPENJSON(parsed.Document) v WHERE v.[key] = 'permissions' AND v.[type] = 4)
                            THEN 1 ELSE 0 END AS HasPermissionArray
                    FROM [sataxis].[SysRole] r
                    CROSS APPLY OPENJSON(CONCAT(N'[', CASE WHEN ISJSON(r.SysMenuPermissionsJson) = 1
                        THEN r.SysMenuPermissionsJson ELSE N'null' END, N']')) rootMenu
                    CROSS APPLY (VALUES (CASE WHEN rootMenu.[type] = 5 THEN rootMenu.[value] ELSE N'{}' END)) parsed(Document)
                    WHERE r.IsDeleted = 0 AND r.CreationPending = 0 AND rootMenu.[type] = 5
                ), Flags AS (
                    SELECT m.Id, m.Code, m.Modern, m.HasPermissionArray,
                        COALESCE(taskFlags.CanRead, 0) AS CanRead, COALESCE(taskFlags.CanDispatch, 0) AS CanDispatch,
                        COALESCE(taskFlags.CanRetry, 0) AS CanRetry, COALESCE(taskFlags.CanWithdraw, 0) AS CanWithdraw,
                        COALESCE(CASE WHEN m.Modern = 1 THEN approvalFlags.ModernDecide ELSE approvalFlags.LegacyDecide END, 0) AS CanDecide
                    FROM Menus m
                    OUTER APPLY (
                        SELECT TOP (1) rowItem.[value] AS MenuRow FROM OPENJSON(m.Document, '$.permissions') rowItem
                        WHERE m.HasPermissionArray = 1 AND JSON_VALUE(CASE WHEN rowItem.[type] = 5 THEN rowItem.[value] ELSE N'{}' END, '$.menuKey')
                            COLLATE Latin1_General_100_CI_AS = N'access-change-tasks'
                        ORDER BY TRY_CONVERT(int, rowItem.[key])
                    ) taskMenu
                    OUTER APPLY (
                        SELECT MAX(CASE WHEN f.[key] = 'view' THEN 1 ELSE 0 END) CanRead,
                            MAX(CASE WHEN f.[key] = 'dispatch' THEN 1 ELSE 0 END) CanDispatch,
                            MAX(CASE WHEN f.[key] = 'retryDispatch' THEN 1 ELSE 0 END) CanRetry,
                            MAX(CASE WHEN f.[key] = 'withdraw' THEN 1 ELSE 0 END) CanWithdraw
                        FROM OPENJSON(taskMenu.MenuRow) f WHERE f.[type] = 3 AND f.[value] = 'true'
                    ) taskFlags
                    OUTER APPLY (
                        SELECT TOP (1) rowItem.[value] AS MenuRow FROM OPENJSON(m.Document, '$.permissions') rowItem
                        WHERE m.HasPermissionArray = 1 AND JSON_VALUE(CASE WHEN rowItem.[type] = 5 THEN rowItem.[value] ELSE N'{}' END, '$.menuKey')
                            COLLATE Latin1_General_100_CI_AS = N'access-change-approve'
                        ORDER BY TRY_CONVERT(int, rowItem.[key])
                    ) approvalMenu
                    OUTER APPLY (
                        SELECT MAX(CASE WHEN f.[key] = 'decide' THEN 1 ELSE 0 END) ModernDecide,
                            MAX(CASE WHEN f.[key] IN ('view', 'create', 'edit', 'delete') THEN 1 ELSE 0 END) LegacyDecide
                        FROM OPENJSON(approvalMenu.MenuRow) f WHERE f.[type] = 3 AND f.[value] = 'true'
                    ) approvalFlags
                )
                INSERT INTO [sataxis].[SysRoleResourcePermission] ([SysRoleId], [PermissionKey])
                SELECT m.Id, action.PermissionKey FROM Flags m
                CROSS APPLY (VALUES
                    (N'ChangeTask.Read', CASE WHEN m.CanRead = 1 OR m.HasPermissionArray = 0 AND m.Code IN
                        (N'APPLICATION_OWNER', N'AREA_MANAGER', N'CERTIFIER', N'REMEDIATOR', N'AUDITOR', N'CONNECTOR_OPERATOR', N'READ_ONLY_USER') THEN 1 ELSE 0 END),
                    (N'ChangeTask.Dispatch', CASE WHEN m.Modern = 1 AND m.CanRead = 1 THEN m.CanDispatch ELSE 0 END),
                    (N'ChangeTask.RetryDispatch', CASE WHEN m.Modern = 1 AND m.CanRead = 1 THEN m.CanRetry ELSE 0 END),
                    (N'ChangeTask.Withdraw', CASE WHEN m.Modern = 1 AND m.CanRead = 1 THEN m.CanWithdraw ELSE 0 END),
                    (N'AccessOperation.Dispatch', CASE WHEN m.Modern = 1 AND m.CanRead = 1 THEN m.CanDispatch ELSE 0 END),
                    (N'AccessOperation.RetryDispatch', CASE WHEN m.Modern = 1 AND m.CanRead = 1 THEN m.CanRetry ELSE 0 END),
                    (N'Approval.DecideModel', m.CanDecide), (N'Approval.DecideAccess', m.CanDecide)
                ) action(PermissionKey, Allowed)
                WHERE action.Allowed = 1 AND NOT EXISTS (SELECT 1 FROM [sataxis].[SysRoleResourcePermission] g
                    WHERE g.[SysRoleId] = m.Id AND g.[PermissionKey] = action.PermissionKey);
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DELETE FROM [sataxis].[SysRoleResourcePermission]
                WHERE [PermissionKey] LIKE N'AgileTribe.%'
                    OR [PermissionKey] LIKE N'AgileSquad.%'
                    OR [PermissionKey] LIKE N'AgileChapter.%'
                    OR [PermissionKey] LIKE N'AgileGuild.%'
                    OR [PermissionKey] LIKE N'AgileRole.%'
                    OR [PermissionKey] LIKE N'BusinessApplication.%'
                    OR [PermissionKey] LIKE N'Account.%'
                    OR [PermissionKey] LIKE N'Connector.%'
                    OR [PermissionKey] LIKE N'TechnicalConnection.%'
                    OR [PermissionKey] LIKE N'TechnicalPlatform.%'
                    OR [PermissionKey] LIKE N'TechnicalRole.%'
                    OR [PermissionKey] LIKE N'TechnicalPermission.%'
                    OR [PermissionKey] LIKE N'ActionGovernancePolicy.%'
                    OR [PermissionKey] LIKE N'AccessGovernancePolicy.%'
                    OR [PermissionKey] LIKE N'ChangeTask.%'
                    OR [PermissionKey] LIKE N'MatrixGroup.%'
                    OR [PermissionKey] LIKE N'MatrixTemplate.%'
                    OR [PermissionKey] LIKE N'SecurityMatrix.%'
                    OR [PermissionKey] LIKE N'MatrixImport.%'
                    OR [PermissionKey] LIKE N'SoDRule.%'
                    OR [PermissionKey] LIKE N'SoDViolation.%'
                    OR [PermissionKey] LIKE N'SysUser.%'
                    OR [PermissionKey] LIKE N'SysGroup.%'
                    OR [PermissionKey] LIKE N'SysRole.%'
                    OR [PermissionKey] LIKE N'SecurityAdministration.%'
                    OR [PermissionKey] LIKE N'Configuration.%'
                    OR [PermissionKey] LIKE N'NotificationAdministration.%'
                    OR [PermissionKey] LIKE N'Dashboard.%'
                    OR [PermissionKey] LIKE N'AuditLog.%'
                    OR [PermissionKey] LIKE N'ReportCenter.%'
                    OR [PermissionKey] LIKE N'ReportRun.%'
                    OR [PermissionKey] LIKE N'ReportDefinition.%'
                    OR [PermissionKey] LIKE N'CertificationCampaign.%'
                    OR [PermissionKey] LIKE N'CertificationCampaignRun.%'
                    OR [PermissionKey] LIKE N'CertificationEvidencePackage.%'
                    OR [PermissionKey] LIKE N'ScheduledJob.%'
                    OR [PermissionKey] LIKE N'Approval.%'
                    OR [PermissionKey] LIKE N'Worker.%'
                    OR [PermissionKey] LIKE N'AccessOperation.%'
                    OR [PermissionKey] LIKE N'AccessDeviation.%'
                    OR [PermissionKey] LIKE N'AccessPolicyException.%'
                    OR [PermissionKey] LIKE N'AccessReconciliation.%'
                    OR [PermissionKey] IN (
                        N'Person.AssignAgileRoleInTribe',
                        N'Person.ExtendAgileAssignmentInTribe',
                        N'Person.RemoveAgileAssignmentInTribe',
                        N'Person.AssignAgileRoleInSquad',
                        N'Person.ExtendAgileAssignmentInSquad',
                        N'Person.RemoveAgileAssignmentInSquad',
                        N'Person.AssignAgileRoleInChapter',
                        N'Person.ExtendAgileAssignmentInChapter',
                        N'Person.RemoveAgileAssignmentInChapter',
                        N'Person.AssignAgileRoleInGuild',
                        N'Person.ExtendAgileAssignmentInGuild',
                        N'Person.RemoveAgileAssignmentInGuild'
                    );
                """);
        }
    }
}
