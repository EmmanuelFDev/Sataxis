using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SATAxis.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class SchemaChange008 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                INSERT INTO [sataxis].[SysRoleResourcePermission] ([SysRoleId], [PermissionKey])
                SELECT r.[Id], p.[PermissionKey]
                FROM [sataxis].[SysRole] r
                CROSS JOIN (VALUES
                    (N'OrganizationUnitType.Read'), (N'OrganizationUnitType.Create'),
                    (N'OrganizationUnitType.UpdateAttributes'), (N'OrganizationUnitType.Activate'),
                    (N'OrganizationUnitType.Deactivate'), (N'OrganizationUnitType.Delete')
                ) p([PermissionKey])
                WHERE r.[IsDeleted] = 0 AND r.[CreationPending] = 0
                    AND (r.[Code] IN (N'SUPER_ADMIN', N'IAM_ADMIN')
                        OR (p.[PermissionKey] = N'OrganizationUnitType.Read' AND r.[Code] IN
                            (N'APPLICATION_OWNER', N'AREA_MANAGER', N'CERTIFIER', N'REMEDIATOR',
                             N'AUDITOR', N'CONNECTOR_OPERATOR', N'READ_ONLY_USER')));
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM [sataxis].[SysRoleResourcePermission] WHERE [PermissionKey] LIKE N'OrganizationUnitType.%';");
        }
    }
}
