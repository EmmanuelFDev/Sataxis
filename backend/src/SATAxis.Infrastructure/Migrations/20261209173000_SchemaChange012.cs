using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SATAxis.Infrastructure.Migrations
{
    public partial class SchemaChange012 : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                INSERT INTO [sataxis].[SysRoleResourcePermission] ([SysRoleId], [PermissionKey])
                SELECT role.[Id], defaults.[PermissionKey]
                FROM (VALUES
                    (N'SUPER_ADMIN', N'CertificationCampaign.ReadAcrossCompanies'),
                    (N'IAM_ADMIN', N'CertificationCampaign.ReadAcrossCompanies'),
                    (N'SUPER_ADMIN', N'CertificationCampaign.ManageWithinCompany'),
                    (N'IAM_ADMIN', N'CertificationCampaign.ManageWithinCompany'),
                    (N'AREA_MANAGER', N'CertificationCampaign.ManageWithinCompany'),
                    (N'SUPER_ADMIN', N'CertificationCampaign.ManageAcrossCompanies'),
                    (N'IAM_ADMIN', N'CertificationCampaign.ManageAcrossCompanies'),
                    (N'SUPER_ADMIN', N'CertificationCampaignRun.AnnotateOtherVerifiers'),
                    (N'IAM_ADMIN', N'CertificationCampaignRun.AnnotateOtherVerifiers'),
                    (N'SUPER_ADMIN', N'CertificationCampaignRun.VerifyOtherVerifiers'),
                    (N'IAM_ADMIN', N'CertificationCampaignRun.VerifyOtherVerifiers'),
                    (N'SUPER_ADMIN', N'TechnicalConnection.UpdateAuthenticationConnection'),
                    (N'IAM_ADMIN', N'TechnicalConnection.UpdateAuthenticationConnection'),
                    (N'REMEDIATOR', N'AccessOperation.ReceiveMissingReasonAlerts'),
                    (N'SUPER_ADMIN', N'Configuration.VerifyInstallerConnectivity'),
                    (N'SUPER_ADMIN', N'SysRole.Create'),
                    (N'SUPER_ADMIN', N'SysRole.Activate'),
                    (N'SUPER_ADMIN', N'SysGroup.Create'),
                    (N'SUPER_ADMIN', N'SysGroup.Activate'),
                    (N'SUPER_ADMIN', N'SecurityAdministration.ManagePrivilegedAccess'),
                    (N'SUPER_ADMIN', N'SysRole.Read'),
                    (N'SUPER_ADMIN', N'SysRole.UpdateSystemPermissions'),
                    (N'SUPER_ADMIN', N'SysUser.Read'),
                    (N'SUPER_ADMIN', N'SysUser.Create'),
                    (N'SUPER_ADMIN', N'SysUser.Activate'),
                    (N'SUPER_ADMIN', N'SysUser.UpdateAuthentication'),
                    (N'SUPER_ADMIN', N'SysUser.UpdateSystemAssignments'),
                    (N'SUPER_ADMIN', N'SysGroup.Read'),
                    (N'SUPER_ADMIN', N'SysGroup.UpdateSystemRoles')
                ) AS defaults ([RoleCode], [PermissionKey])
                JOIN [sataxis].[SysRole] AS role ON role.[Code] = defaults.[RoleCode]
                WHERE role.[IsSystemRole] = 1 AND role.[IsDeleted] = 0
                    AND NOT EXISTS (
                        SELECT 1 FROM [sataxis].[SysRoleResourcePermission] AS grantRow
                        WHERE grantRow.[SysRoleId] = role.[Id] AND grantRow.[PermissionKey] = defaults.[PermissionKey]
                    );
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Conservar las concesiones que un administrador pudo editar después de la actualización.
        }
    }
}
