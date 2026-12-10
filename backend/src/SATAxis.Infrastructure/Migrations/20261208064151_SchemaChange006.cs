using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SATAxis.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class SchemaChange006 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SysRoleResourcePermission",
                schema: "sataxis",
                columns: table => new
                {
                    SysRoleId = table.Column<long>(type: "bigint", nullable: false),
                    PermissionKey = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false),
                    GrantedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    GrantedBySysUserId = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SysRoleResourcePermission", x => new { x.SysRoleId, x.PermissionKey });
                    table.ForeignKey(
                        name: "FK_SysRoleResourcePermission_SysRole_SysRoleId",
                        column: x => x.SysRoleId,
                        principalSchema: "sataxis",
                        principalTable: "SysRole",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_SysRoleResourcePermission_SysUser_GrantedBySysUserId",
                        column: x => x.GrantedBySysUserId,
                        principalSchema: "sataxis",
                        principalTable: "SysUser",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SysRoleResourcePermission_GrantedBySysUserId",
                schema: "sataxis",
                table: "SysRoleResourcePermission",
                column: "GrantedBySysUserId");

            // Los Roles existentes conservan el acceso que protegían los endpoints de Posición.
            migrationBuilder.Sql("""
                INSERT INTO [sataxis].[SysRoleResourcePermission] ([SysRoleId], [PermissionKey])
                SELECT r.[Id], p.[PermissionKey]
                FROM [sataxis].[SysRole] AS r
                CROSS JOIN (VALUES
                    (N'Position.Read', 0),
                    (N'Position.Create', 1),
                    (N'Position.UpdateAttributes', 1),
                    (N'Position.Activate', 1),
                    (N'Position.Deactivate', 1),
                    (N'Position.Delete', 1),
                    (N'Position.AddLaborRole', 1),
                    (N'Position.RemoveLaborRole', 1)
                ) AS p ([PermissionKey], [RequiresAdmin])
                WHERE r.[IsDeleted] = 0 AND r.[CreationPending] = 0
                    AND (p.[RequiresAdmin] = 0 OR r.[Code] IN (N'SUPER_ADMIN', N'IAM_ADMIN'));
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SysRoleResourcePermission",
                schema: "sataxis");
        }
    }
}
