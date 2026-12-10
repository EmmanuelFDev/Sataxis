using Microsoft.EntityFrameworkCore.Migrations;

namespace SATAxis.Infrastructure.Migrations;

public partial class SchemaChange001
{
    private static void AddInitialSapRoleWriteAttempt(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable("SapRoleWriteAttempt", schema: "sataxis", columns: table => new
        {
            Id = table.Column<long>("bigint", nullable: false).Annotation("SqlServer:Identity", "1, 1"),
            AccessRemediationTaskId = table.Column<long>("bigint", nullable: false),
            AccountName = table.Column<string>("nvarchar(12)", maxLength: 12, nullable: false),
            SapClient = table.Column<string>("nvarchar(3)", maxLength: 3, nullable: false),
            TargetFingerprint = table.Column<string>("nvarchar(64)", maxLength: 64, nullable: false),
            ResolvedAt = table.Column<DateTimeOffset>("datetimeoffset", nullable: true),
            RecoveryExecutionQueueItemId = table.Column<long>("bigint", nullable: true),
            ResolutionJson = table.Column<string>("nvarchar(max)", nullable: false),
            CreatedAt = table.Column<DateTimeOffset>("datetimeoffset", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
            UpdatedAt = table.Column<DateTimeOffset>("datetimeoffset", nullable: true),
            DeletedAt = table.Column<DateTimeOffset>("datetimeoffset", nullable: true),
            CreatedBySysUserId = table.Column<long>("bigint", nullable: true),
            UpdatedBySysUserId = table.Column<long>("bigint", nullable: true),
            DeletedBySysUserId = table.Column<long>("bigint", nullable: true),
            IsDeleted = table.Column<bool>("bit", nullable: false, defaultValue: false),
            RowVersion = table.Column<byte[]>("rowversion", rowVersion: true, nullable: false),
            PublicId = table.Column<Guid>("uniqueidentifier", nullable: false, defaultValueSql: "NEWID()")
        }, constraints: table =>
        {
            table.PrimaryKey("PK_SapRoleWriteAttempt", x => x.Id);
            table.ForeignKey("FK_SapRoleWriteAttempt_AccessRemediationTask_AccessRemediationTaskId", x => x.AccessRemediationTaskId, principalSchema: "sataxis", principalTable: "AccessRemediationTask", principalColumn: "Id");
            table.ForeignKey("FK_SapRoleWriteAttempt_ExecutionQueueItem_RecoveryExecutionQueueItemId", x => x.RecoveryExecutionQueueItemId, principalSchema: "sataxis", principalTable: "ExecutionQueueItem", principalColumn: "Id");
            table.ForeignKey("FK_SapRoleWriteAttempt_SysUser_CreatedBySysUserId", x => x.CreatedBySysUserId, principalSchema: "sataxis", principalTable: "SysUser", principalColumn: "Id");
            table.ForeignKey("FK_SapRoleWriteAttempt_SysUser_UpdatedBySysUserId", x => x.UpdatedBySysUserId, principalSchema: "sataxis", principalTable: "SysUser", principalColumn: "Id");
            table.ForeignKey("FK_SapRoleWriteAttempt_SysUser_DeletedBySysUserId", x => x.DeletedBySysUserId, principalSchema: "sataxis", principalTable: "SysUser", principalColumn: "Id");
        });
        foreach (var column in new[] { "CreatedBySysUserId", "UpdatedBySysUserId", "DeletedBySysUserId", "RecoveryExecutionQueueItemId", "PublicId", "AccessRemediationTaskId" })
            migrationBuilder.CreateIndex("IX_SapRoleWriteAttempt_" + column, "SapRoleWriteAttempt", column,
                schema: "sataxis", unique: column is "PublicId" or "AccessRemediationTaskId");
        migrationBuilder.CreateIndex("IX_SapRoleWriteAttempt_AccountName_ResolvedAt", "SapRoleWriteAttempt", ["AccountName", "ResolvedAt"], schema: "sataxis");
    }
}
