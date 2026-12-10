using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SATAxis.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class SchemaChange010 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                INSERT INTO [sataxis].[SysRoleResourcePermission] ([SysRoleId], [PermissionKey])
                SELECT r.[Id], p.[PermissionKey]
                FROM [sataxis].[SysRole] r
                CROSS JOIN (VALUES
                    (N'OrganizationUnit.Read', 1),
                    (N'OrganizationUnit.Create', 0),
                    (N'OrganizationUnit.UpdateAttributes', 0),
                    (N'OrganizationUnit.Activate', 0),
                    (N'OrganizationUnit.Deactivate', 0),
                    (N'OrganizationUnit.Delete', 0),
                    (N'OrganizationUnit.Move', 0),
                    (N'OrganizationUnit.AddPosition', 0),
                    (N'OrganizationUnit.RemovePosition', 0),
                    (N'OrganizationUnit.AddContextualLaborRole', 0),
                    (N'OrganizationUnit.RemoveContextualLaborRole', 0),
                    (N'LaborRole.Read', 1),
                    (N'LaborRole.Create', 0),
                    (N'LaborRole.UpdateAttributes', 0),
                    (N'LaborRole.Activate', 0),
                    (N'LaborRole.Deactivate', 0),
                    (N'LaborRole.Delete', 0),
                    (N'LaborRole.ChangeTechnicalComposition', 0),
                    (N'Person.Read', 1),
                    (N'Person.Create', 0),
                    (N'Person.UpdateAttributes', 0),
                    (N'Person.Activate', 0),
                    (N'Person.Deactivate', 0),
                    (N'Person.Delete', 0),
                    (N'Person.AddAdditionalLaborRole', 0),
                    (N'Person.RemoveAdditionalLaborRole', 0),
                    (N'Person.AssignOrganizationalPosition', 0),
                    (N'Person.MoveOrganizationalPosition', 0),
                    (N'Person.RemoveOrganizationalAssignment', 0),
                    (N'Person.UpdatePrimaryOrganizationalPosition', 0),
                    (N'Person.CancelOrganizationalSchedule', 0),
                    (N'Person.SynchronizeAccess', 0),
                    (N'Person.ManageAccessExclusions', 0)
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
                WHERE [PermissionKey] LIKE N'OrganizationUnit.%' OR [PermissionKey] LIKE N'LaborRole.%'
                    OR [PermissionKey] LIKE N'Person.%';
                """);
        }
    }
}
