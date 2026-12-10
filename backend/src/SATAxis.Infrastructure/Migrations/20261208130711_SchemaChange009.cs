using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SATAxis.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class SchemaChange009 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                INSERT INTO [sataxis].[SysRoleResourcePermission] ([SysRoleId], [PermissionKey])
                SELECT r.[Id], p.[PermissionKey]
                FROM [sataxis].[SysRole] r
                CROSS JOIN (VALUES
                    (N'Company.Read', 1), (N'Company.UpdateAttributes', 0),
                    (N'BusinessProcess.Read', 1), (N'BusinessProcess.Create', 0), (N'BusinessProcess.UpdateAttributes', 0),
                    (N'BusinessProcess.Activate', 0), (N'BusinessProcess.Deactivate', 0), (N'BusinessProcess.Delete', 0),
                    (N'CostCenter.Read', 1), (N'CostCenter.Create', 0), (N'CostCenter.UpdateAttributes', 0),
                    (N'CostCenter.Activate', 0), (N'CostCenter.Deactivate', 0), (N'CostCenter.Delete', 0),
                    (N'CostCenter.UpdateMembership', 0)
                ) p([PermissionKey], [IsRead])
                WHERE r.[IsDeleted] = 0 AND r.[CreationPending] = 0
                    AND (r.[Code] IN (N'SUPER_ADMIN', N'IAM_ADMIN') OR (p.[IsRead] = 1 AND r.[Code] IN
                        (N'APPLICATION_OWNER', N'AREA_MANAGER', N'CERTIFIER', N'REMEDIATOR',
                         N'AUDITOR', N'CONNECTOR_OPERATOR', N'READ_ONLY_USER')))
                    AND NOT EXISTS (SELECT 1 FROM [sataxis].[SysRoleResourcePermission] g
                        WHERE g.[SysRoleId] = r.[Id] AND g.[PermissionKey] = p.[PermissionKey]);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DELETE FROM [sataxis].[SysRoleResourcePermission]
                WHERE [PermissionKey] LIKE N'Company.%' OR [PermissionKey] LIKE N'BusinessProcess.%'
                    OR [PermissionKey] LIKE N'CostCenter.%';
                """);
        }
    }
}
