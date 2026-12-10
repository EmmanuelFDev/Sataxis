using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SATAxis.Infrastructure.Migrations
{
    public partial class SchemaChange014 : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                INSERT INTO [sataxis].[SysRoleResourcePermission]
                    ([SysRoleId], [PermissionKey], [GrantedAt], [GrantedBySysUserId])
                SELECT currentGrant.[SysRoleId], split.[NewKey], currentGrant.[GrantedAt], currentGrant.[GrantedBySysUserId]
                FROM [sataxis].[SysRoleResourcePermission] AS currentGrant
                JOIN (VALUES
                    (N'AgileTribe.UpdateAttributes', N'AgileTribe.UpdateValidity'),
                    (N'AgileSquad.UpdateAttributes', N'AgileSquad.UpdateValidity')
                ) AS split([OldKey], [NewKey]) ON currentGrant.[PermissionKey] = split.[OldKey]
                WHERE NOT EXISTS (
                    SELECT 1 FROM [sataxis].[SysRoleResourcePermission] AS existing
                    WHERE existing.[SysRoleId] = currentGrant.[SysRoleId] AND existing.[PermissionKey] = split.[NewKey]
                );

                DELETE FROM [sataxis].[SysRoleResourcePermission]
                WHERE [PermissionKey] IN (
                    N'Approval.DecideAccess', N'Approval.DecideModel',
                    N'NotificationAdministration.ReadApprovers', N'ActionGovernancePolicy.ManageSettings',
                    N'ChangeTask.ExtendAgileExpiration'
                );
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Los permisos retirados no se vuelven a conceder automáticamente.
        }
    }
}
