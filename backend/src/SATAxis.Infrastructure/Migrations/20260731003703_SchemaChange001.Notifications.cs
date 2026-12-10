using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable
namespace SATAxis.Infrastructure.Migrations;

public partial class SchemaChange001
{
    private static void AddInitialNotificationCenter(MigrationBuilder migrationBuilder)
    {
            migrationBuilder.AddColumn<Guid>(name: "NotificationCycleId", schema: "sataxis", table: "AccessRemediationTask", type: "uniqueidentifier", nullable: false);
            migrationBuilder.AddColumn<string>(
                name: "NotificationRecipientUserIds",
                schema: "sataxis",
                table: "ScheduledJob",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<string>(
                name: "RecoveryOfFailureEventKey",
                schema: "sataxis",
                table: "ExecutionQueueItem",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<long>(
                name: "TechnicalOwnerPersonId",
                schema: "sataxis",
                table: "Connector",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Flows",
                schema: "sataxis",
                table: "ActionGovernancePolicy",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<string>(
                name: "Flows",
                schema: "sataxis",
                table: "AccessGovernancePolicy",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.CreateTable(
                name: "ApprovalWorkflow",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SourceType = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    SourceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OperationType = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    ProposalHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    ReportCycleId = table.Column<Guid>(type: "uniqueidentifier", nullable: false, defaultValueSql: "NEWID()"),
                    ReportSnapshotJson = table.Column<string>(type: "nvarchar(max)", nullable: false, defaultValue: "{}"),
                    IsCurrent = table.Column<bool>(type: "bit", nullable: false),
                    Title = table.Column<string>(type: "nvarchar(512)", maxLength: 512, nullable: false),
                    ResourceType = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    ResourceInternalId = table.Column<long>(type: "bigint", nullable: true),
                    ResourceId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RequesterSysUserId = table.Column<long>(type: "bigint", nullable: true),
                    Levels = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CurrentLevel = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    AllowRequesterSelfApproval = table.Column<bool>(type: "bit", nullable: false),
                    ResolvedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    DeletedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    ResolutionJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    PublicId = table.Column<Guid>(type: "uniqueidentifier", nullable: false, defaultValueSql: "NEWID()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApprovalWorkflow", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ApprovalWorkflow_SysUser_CreatedBySysUserId",
                        column: x => x.CreatedBySysUserId,
                        principalSchema: "sataxis",
                        principalTable: "SysUser",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ApprovalWorkflow_SysUser_DeletedBySysUserId",
                        column: x => x.DeletedBySysUserId,
                        principalSchema: "sataxis",
                        principalTable: "SysUser",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ApprovalWorkflow_SysUser_UpdatedBySysUserId",
                        column: x => x.UpdatedBySysUserId,
                        principalSchema: "sataxis",
                        principalTable: "SysUser",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "NotificationBulkOperation",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SysUserId = table.Column<long>(type: "bigint", nullable: false),
                    OperationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Action = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    SelectedIdsJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CompletedIdsJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Omitted = table.Column<int>(type: "int", nullable: false),
                    Modified = table.Column<int>(type: "int", nullable: false),
                    IsCompleted = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    DeletedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    PublicId = table.Column<Guid>(type: "uniqueidentifier", nullable: false, defaultValueSql: "NEWID()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_NotificationBulkOperation", x => x.Id);
                    table.ForeignKey(
                        name: "FK_NotificationBulkOperation_SysUser_CreatedBySysUserId",
                        column: x => x.CreatedBySysUserId,
                        principalSchema: "sataxis",
                        principalTable: "SysUser",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_NotificationBulkOperation_SysUser_DeletedBySysUserId",
                        column: x => x.DeletedBySysUserId,
                        principalSchema: "sataxis",
                        principalTable: "SysUser",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_NotificationBulkOperation_SysUser_UpdatedBySysUserId",
                        column: x => x.UpdatedBySysUserId,
                        principalSchema: "sataxis",
                        principalTable: "SysUser",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "NotificationOccurrence",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    EventKey = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    OccurredAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Title = table.Column<string>(type: "nvarchar(512)", maxLength: 512, nullable: false),
                    Summary = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    Severity = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    SourceType = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    SourceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ResourceType = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    ResourceId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    PermissionModule = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    PermissionAction = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Reference = table.Column<string>(type: "nvarchar(512)", maxLength: 512, nullable: false),
                    ApprovalLevel = table.Column<int>(type: "int", nullable: true),
                    ApprovalWorkflowId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ExecutionId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    AccessCycleKey = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    ContextJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    DeletedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    PublicId = table.Column<Guid>(type: "uniqueidentifier", nullable: false, defaultValueSql: "NEWID()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_NotificationOccurrence", x => x.Id);
                    table.ForeignKey(
                        name: "FK_NotificationOccurrence_SysUser_CreatedBySysUserId",
                        column: x => x.CreatedBySysUserId,
                        principalSchema: "sataxis",
                        principalTable: "SysUser",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_NotificationOccurrence_SysUser_DeletedBySysUserId",
                        column: x => x.DeletedBySysUserId,
                        principalSchema: "sataxis",
                        principalTable: "SysUser",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_NotificationOccurrence_SysUser_UpdatedBySysUserId",
                        column: x => x.UpdatedBySysUserId,
                        principalSchema: "sataxis",
                        principalTable: "SysUser",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "NotificationFollowUp", schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false).Annotation("SqlServer:Identity", "1, 1"),
                    NotificationOccurrenceId = table.Column<long>(type: "bigint", nullable: false),
                    EvidenceKey = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: false),
                    EvidenceEventId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    State = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    OccurredAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    IsFinal = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_NotificationFollowUp", x => x.Id);
                    table.ForeignKey(name: "FK_NotificationFollowUp_NotificationOccurrence_NotificationOccurrenceId",
                        column: x => x.NotificationOccurrenceId, principalSchema: "sataxis", principalTable: "NotificationOccurrence", principalColumn: "Id", onDelete: ReferentialAction.Cascade);
                });
            migrationBuilder.CreateIndex("IX_NotificationFollowUp_NotificationOccurrenceId_EvidenceKey", "NotificationFollowUp",
                new[] { "NotificationOccurrenceId", "EvidenceKey" }, "sataxis", unique: true);
            migrationBuilder.CreateIndex("IX_NotificationOccurrence_ExecutionId", "NotificationOccurrence", "ExecutionId", "sataxis");
            migrationBuilder.CreateIndex("IX_NotificationOccurrence_SourceId_AccessCycleKey", "NotificationOccurrence",
                new[] { "SourceId", "AccessCycleKey" }, "sataxis");

            migrationBuilder.CreateTable(
                name: "ApprovalWorkflowDecision",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ApprovalWorkflowId = table.Column<long>(type: "bigint", nullable: false),
                    ObligationId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Level = table.Column<int>(type: "int", nullable: false),
                    SysUserId = table.Column<long>(type: "bigint", nullable: false),
                    Username = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    UserPublicId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UserDisplayName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false, defaultValue: ""),
                    UserEmail = table.Column<string>(type: "nvarchar(320)", maxLength: 320, nullable: false, defaultValue: ""),
                    Decision = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    Comment = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                    DecidedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    DeletedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    PublicId = table.Column<Guid>(type: "uniqueidentifier", nullable: false, defaultValueSql: "NEWID()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApprovalWorkflowDecision", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ApprovalWorkflowDecision_ApprovalWorkflow_ApprovalWorkflowId",
                        column: x => x.ApprovalWorkflowId,
                        principalSchema: "sataxis",
                        principalTable: "ApprovalWorkflow",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ApprovalWorkflowDecision_SysUser_CreatedBySysUserId",
                        column: x => x.CreatedBySysUserId,
                        principalSchema: "sataxis",
                        principalTable: "SysUser",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ApprovalWorkflowDecision_SysUser_DeletedBySysUserId",
                        column: x => x.DeletedBySysUserId,
                        principalSchema: "sataxis",
                        principalTable: "SysUser",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ApprovalWorkflowDecision_SysUser_UpdatedBySysUserId",
                        column: x => x.UpdatedBySysUserId,
                        principalSchema: "sataxis",
                        principalTable: "SysUser",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "UserNotification",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    NotificationOccurrenceId = table.Column<long>(type: "bigint", nullable: false),
                    RecipientSysUserId = table.Column<long>(type: "bigint", nullable: false),
                    ReceiptReason = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    IsRead = table.Column<bool>(type: "bit", nullable: false),
                    ReadAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    IsArchived = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    DeletedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    PublicId = table.Column<Guid>(type: "uniqueidentifier", nullable: false, defaultValueSql: "NEWID()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UserNotification", x => x.Id);
                    table.ForeignKey(
                        name: "FK_UserNotification_NotificationOccurrence_NotificationOccurrenceId",
                        column: x => x.NotificationOccurrenceId,
                        principalSchema: "sataxis",
                        principalTable: "NotificationOccurrence",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_UserNotification_SysUser_CreatedBySysUserId",
                        column: x => x.CreatedBySysUserId,
                        principalSchema: "sataxis",
                        principalTable: "SysUser",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_UserNotification_SysUser_DeletedBySysUserId",
                        column: x => x.DeletedBySysUserId,
                        principalSchema: "sataxis",
                        principalTable: "SysUser",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_UserNotification_SysUser_RecipientSysUserId",
                        column: x => x.RecipientSysUserId,
                        principalSchema: "sataxis",
                        principalTable: "SysUser",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_UserNotification_SysUser_UpdatedBySysUserId",
                        column: x => x.UpdatedBySysUserId,
                        principalSchema: "sataxis",
                        principalTable: "SysUser",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(name: "IX_ApprovalWorkflow_ReportCycleId_Id", schema: "sataxis", table: "ApprovalWorkflow", columns: new[] { "ReportCycleId", "Id" });
            migrationBuilder.CreateIndex(name: "IX_ApprovalWorkflow_CreatedAt_Id", schema: "sataxis", table: "ApprovalWorkflow", columns: new[] { "CreatedAt", "Id" });
            migrationBuilder.CreateIndex(name: "IX_ApprovalWorkflowDecision_DecidedAt_ApprovalWorkflowId", schema: "sataxis", table: "ApprovalWorkflowDecision", columns: new[] { "DecidedAt", "ApprovalWorkflowId" });
            migrationBuilder.CreateIndex(name: "IX_ApprovalWorkflowDecision_ApprovalWorkflowId", schema: "sataxis", table: "ApprovalWorkflowDecision", column: "ApprovalWorkflowId");

            migrationBuilder.CreateIndex(
                name: "IX_Connector_TechnicalOwnerPersonId",
                schema: "sataxis",
                table: "Connector",
                column: "TechnicalOwnerPersonId");

            migrationBuilder.CreateIndex(
                name: "IX_ApprovalWorkflow_CreatedBySysUserId",
                schema: "sataxis",
                table: "ApprovalWorkflow",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ApprovalWorkflow_DeletedBySysUserId",
                schema: "sataxis",
                table: "ApprovalWorkflow",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ApprovalWorkflow_PublicId",
                schema: "sataxis",
                table: "ApprovalWorkflow",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ApprovalWorkflow_SourceType_SourceId_OperationType_IsCurrent",
                schema: "sataxis",
                table: "ApprovalWorkflow",
                columns: new[] { "SourceType", "SourceId", "OperationType", "IsCurrent" },
                unique: true,
                filter: "[IsCurrent] = 1 AND [IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_ApprovalWorkflow_Status",
                schema: "sataxis",
                table: "ApprovalWorkflow",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_ApprovalWorkflow_UpdatedBySysUserId",
                schema: "sataxis",
                table: "ApprovalWorkflow",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ApprovalWorkflowDecision_ApprovalWorkflowId_ObligationId",
                schema: "sataxis", table: "ApprovalWorkflowDecision",
                columns: new[] { "ApprovalWorkflowId", "ObligationId" }, unique: true,
                filter: "[ObligationId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ApprovalWorkflowDecision_ApprovalWorkflowId_Level",
                schema: "sataxis",
                table: "ApprovalWorkflowDecision",
                columns: new[] { "ApprovalWorkflowId", "Level" },
                unique: true, filter: "[ObligationId] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ApprovalWorkflowDecision_ApprovalWorkflowId_SysUserId",
                schema: "sataxis",
                table: "ApprovalWorkflowDecision",
                columns: new[] { "ApprovalWorkflowId", "SysUserId" },
                unique: true, filter: "[ObligationId] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ApprovalWorkflowDecision_CreatedBySysUserId",
                schema: "sataxis",
                table: "ApprovalWorkflowDecision",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ApprovalWorkflowDecision_DeletedBySysUserId",
                schema: "sataxis",
                table: "ApprovalWorkflowDecision",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ApprovalWorkflowDecision_PublicId",
                schema: "sataxis",
                table: "ApprovalWorkflowDecision",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ApprovalWorkflowDecision_UpdatedBySysUserId",
                schema: "sataxis",
                table: "ApprovalWorkflowDecision",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_NotificationBulkOperation_CreatedBySysUserId",
                schema: "sataxis",
                table: "NotificationBulkOperation",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_NotificationBulkOperation_DeletedBySysUserId",
                schema: "sataxis",
                table: "NotificationBulkOperation",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_NotificationBulkOperation_PublicId",
                schema: "sataxis",
                table: "NotificationBulkOperation",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_NotificationBulkOperation_SysUserId_OperationId",
                schema: "sataxis",
                table: "NotificationBulkOperation",
                columns: new[] { "SysUserId", "OperationId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_NotificationBulkOperation_UpdatedBySysUserId",
                schema: "sataxis",
                table: "NotificationBulkOperation",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_NotificationOccurrence_CreatedBySysUserId",
                schema: "sataxis",
                table: "NotificationOccurrence",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_NotificationOccurrence_DeletedBySysUserId",
                schema: "sataxis",
                table: "NotificationOccurrence",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_NotificationOccurrence_EventKey",
                schema: "sataxis",
                table: "NotificationOccurrence",
                column: "EventKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_NotificationOccurrence_PublicId",
                schema: "sataxis",
                table: "NotificationOccurrence",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_NotificationOccurrence_UpdatedBySysUserId",
                schema: "sataxis",
                table: "NotificationOccurrence",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_UserNotification_CreatedBySysUserId",
                schema: "sataxis",
                table: "UserNotification",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_UserNotification_DeletedBySysUserId",
                schema: "sataxis",
                table: "UserNotification",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_UserNotification_NotificationOccurrenceId_RecipientSysUserId",
                schema: "sataxis",
                table: "UserNotification",
                columns: new[] { "NotificationOccurrenceId", "RecipientSysUserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_UserNotification_PublicId",
                schema: "sataxis",
                table: "UserNotification",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_UserNotification_RecipientSysUserId_IsArchived_CreatedAt_Id",
                schema: "sataxis",
                table: "UserNotification",
                columns: new[] { "RecipientSysUserId", "IsArchived", "CreatedAt", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_UserNotification_UpdatedBySysUserId",
                schema: "sataxis",
                table: "UserNotification",
                column: "UpdatedBySysUserId");

            migrationBuilder.AddForeignKey(
                name: "FK_Connector_Person_TechnicalOwnerPersonId",
                schema: "sataxis",
                table: "Connector",
                column: "TechnicalOwnerPersonId",
                principalSchema: "sataxis",
                principalTable: "Person",
                principalColumn: "Id");
    }

    private static void RemoveInitialNotificationCenter(MigrationBuilder migrationBuilder)
    {
            migrationBuilder.DropColumn(name: "NotificationCycleId", schema: "sataxis", table: "AccessRemediationTask");
            migrationBuilder.DropForeignKey(
                name: "FK_Connector_Person_TechnicalOwnerPersonId",
                schema: "sataxis",
                table: "Connector");

            migrationBuilder.DropTable(
                name: "ApprovalWorkflowDecision",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "NotificationBulkOperation",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "UserNotification",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "ApprovalWorkflow",
                schema: "sataxis");

            migrationBuilder.DropTable(name: "NotificationFollowUp", schema: "sataxis");

            migrationBuilder.DropTable(
                name: "NotificationOccurrence",
                schema: "sataxis");

            migrationBuilder.DropIndex(
                name: "IX_Connector_TechnicalOwnerPersonId",
                schema: "sataxis",
                table: "Connector");

            migrationBuilder.DropColumn(
                name: "NotificationRecipientUserIds",
                schema: "sataxis",
                table: "ScheduledJob");

            migrationBuilder.DropColumn(
                name: "RecoveryOfFailureEventKey",
                schema: "sataxis",
                table: "ExecutionQueueItem");

            migrationBuilder.DropColumn(
                name: "TechnicalOwnerPersonId",
                schema: "sataxis",
                table: "Connector");

            migrationBuilder.DropColumn(
                name: "Flows",
                schema: "sataxis",
                table: "ActionGovernancePolicy");

            migrationBuilder.DropColumn(
                name: "Flows",
                schema: "sataxis",
                table: "AccessGovernancePolicy");
    }
}
