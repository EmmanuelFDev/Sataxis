using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SATAxis.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class SchemaChange007 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SysDirectoryAuthorizationSession",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SysUserId = table.Column<long>(type: "bigint", nullable: false),
                    DirectoryRevision = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    DirectoryIdentity = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    VerifiedGroupsJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    VerifiedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SysDirectoryAuthorizationSession", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SysDirectoryAuthorizationSession_SysUser_SysUserId",
                        column: x => x.SysUserId,
                        principalSchema: "sataxis",
                        principalTable: "SysUser",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SysDirectoryAuthorizationSession_ExpiresAt",
                schema: "sataxis",
                table: "SysDirectoryAuthorizationSession",
                column: "ExpiresAt");

            migrationBuilder.CreateIndex(
                name: "IX_SysDirectoryAuthorizationSession_SysUserId_VerifiedAt",
                schema: "sataxis",
                table: "SysDirectoryAuthorizationSession",
                columns: new[] { "SysUserId", "VerifiedAt" });

            migrationBuilder.Sql("""
                INSERT INTO [sataxis].[SysRoleResourcePermission] ([SysRoleId], [PermissionKey])
                SELECT [Id], N'Position.SynchronizeAccess'
                FROM [sataxis].[SysRole]
                WHERE [IsDeleted] = 0 AND [CreationPending] = 0
                    AND [Code] IN (N'SUPER_ADMIN', N'IAM_ADMIN');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM [sataxis].[SysRoleResourcePermission] WHERE [PermissionKey] = N'Position.SynchronizeAccess';");
            migrationBuilder.DropTable(
                name: "SysDirectoryAuthorizationSession",
                schema: "sataxis");
        }
    }
}
