using System;
using Microsoft.EntityFrameworkCore.Migrations;

namespace SATAxis.Infrastructure.Migrations;

public partial class SchemaChange001
{
    private static void AddInitialAccessDeviationTracking(MigrationBuilder migrationBuilder)
    {
            migrationBuilder.AddColumn<long>(
                name: "AccessDeviationCaseId",
                schema: "sataxis",
                table: "AccessDeviation",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "ConnectorId",
                schema: "sataxis",
                table: "AccessDeviation",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "SourceDetectedAt",
                schema: "sataxis",
                table: "AccessDeviation",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "SourceEvidenceAt",
                schema: "sataxis",
                table: "AccessDeviation",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "AccessDeviationCase",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    IdentityKey = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    TargetKey = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    CaseNumber = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CompanyId = table.Column<long>(type: "bigint", nullable: true),
                    Category = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    ComparisonResult = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Severity = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    AssignedSysUserId = table.Column<long>(type: "bigint", nullable: true),
                    DueDate = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ResolutionNotes = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    FirstDetectedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    LastDetectedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    LastEvidenceAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ResolvedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DetectionCount = table.Column<int>(type: "int", nullable: false),
                    StateHistoryJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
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
                    table.PrimaryKey("PK_AccessDeviationCase", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AccessDeviationCase_Company_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "sataxis",
                        principalTable: "Company",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_AccessDeviationCase_SysUser_AssignedSysUserId",
                        column: x => x.AssignedSysUserId,
                        principalSchema: "sataxis",
                        principalTable: "SysUser",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_AccessDeviationCase_SysUser_CreatedBySysUserId",
                        column: x => x.CreatedBySysUserId,
                        principalSchema: "sataxis",
                        principalTable: "SysUser",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_AccessDeviationCase_SysUser_DeletedBySysUserId",
                        column: x => x.DeletedBySysUserId,
                        principalSchema: "sataxis",
                        principalTable: "SysUser",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_AccessDeviationCase_SysUser_UpdatedBySysUserId",
                        column: x => x.UpdatedBySysUserId,
                        principalSchema: "sataxis",
                        principalTable: "SysUser",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "AccessDeviationDetection",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    AccessDeviationCaseId = table.Column<long>(type: "bigint", nullable: false),
                    AccessDeviationId = table.Column<long>(type: "bigint", nullable: false),
                    OriginKey = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    CertificationCampaignRunId = table.Column<long>(type: "bigint", nullable: true),
                    AccessReconciliationRunId = table.Column<long>(type: "bigint", nullable: true),
                    DetectedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    EvidenceAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ComparisonResult = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Description = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Severity = table.Column<string>(type: "nvarchar(max)", nullable: false),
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
                    table.PrimaryKey("PK_AccessDeviationDetection", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AccessDeviationDetection_AccessDeviationCase_AccessDeviationCaseId",
                        column: x => x.AccessDeviationCaseId,
                        principalSchema: "sataxis",
                        principalTable: "AccessDeviationCase",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_AccessDeviationDetection_AccessDeviation_AccessDeviationId",
                        column: x => x.AccessDeviationId,
                        principalSchema: "sataxis",
                        principalTable: "AccessDeviation",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_AccessDeviationDetection_AccessReconciliationRun_AccessReconciliationRunId",
                        column: x => x.AccessReconciliationRunId,
                        principalSchema: "sataxis",
                        principalTable: "AccessReconciliationRun",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_AccessDeviationDetection_CertificationCampaignRun_CertificationCampaignRunId",
                        column: x => x.CertificationCampaignRunId,
                        principalSchema: "sataxis",
                        principalTable: "CertificationCampaignRun",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_AccessDeviationDetection_SysUser_CreatedBySysUserId",
                        column: x => x.CreatedBySysUserId,
                        principalSchema: "sataxis",
                        principalTable: "SysUser",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_AccessDeviationDetection_SysUser_DeletedBySysUserId",
                        column: x => x.DeletedBySysUserId,
                        principalSchema: "sataxis",
                        principalTable: "SysUser",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_AccessDeviationDetection_SysUser_UpdatedBySysUserId",
                        column: x => x.UpdatedBySysUserId,
                        principalSchema: "sataxis",
                        principalTable: "SysUser",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_AccessDeviation_AccessDeviationCaseId",
                schema: "sataxis",
                table: "AccessDeviation",
                column: "AccessDeviationCaseId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessDeviation_ConnectorId",
                schema: "sataxis",
                table: "AccessDeviation",
                column: "ConnectorId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessDeviationCase_AssignedSysUserId",
                schema: "sataxis",
                table: "AccessDeviationCase",
                column: "AssignedSysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessDeviationCase_CompanyId_Status",
                schema: "sataxis",
                table: "AccessDeviationCase",
                columns: new[] { "CompanyId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_AccessDeviationCase_CreatedBySysUserId",
                schema: "sataxis",
                table: "AccessDeviationCase",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessDeviationCase_DeletedBySysUserId",
                schema: "sataxis",
                table: "AccessDeviationCase",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessDeviationCase_IdentityKey",
                schema: "sataxis",
                table: "AccessDeviationCase",
                column: "IdentityKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AccessDeviationCase_PublicId",
                schema: "sataxis",
                table: "AccessDeviationCase",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AccessDeviationCase_TargetKey",
                schema: "sataxis",
                table: "AccessDeviationCase",
                column: "TargetKey");

            migrationBuilder.CreateIndex(
                name: "IX_AccessDeviationCase_UpdatedBySysUserId",
                schema: "sataxis",
                table: "AccessDeviationCase",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessDeviationDetection_AccessDeviationCaseId_DetectedAt",
                schema: "sataxis",
                table: "AccessDeviationDetection",
                columns: new[] { "AccessDeviationCaseId", "DetectedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_AccessDeviationDetection_AccessDeviationId",
                schema: "sataxis",
                table: "AccessDeviationDetection",
                column: "AccessDeviationId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessDeviationDetection_AccessReconciliationRunId",
                schema: "sataxis",
                table: "AccessDeviationDetection",
                column: "AccessReconciliationRunId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessDeviationDetection_CertificationCampaignRunId",
                schema: "sataxis",
                table: "AccessDeviationDetection",
                column: "CertificationCampaignRunId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessDeviationDetection_CreatedBySysUserId",
                schema: "sataxis",
                table: "AccessDeviationDetection",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessDeviationDetection_DeletedBySysUserId",
                schema: "sataxis",
                table: "AccessDeviationDetection",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessDeviationDetection_OriginKey",
                schema: "sataxis",
                table: "AccessDeviationDetection",
                column: "OriginKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AccessDeviationDetection_PublicId",
                schema: "sataxis",
                table: "AccessDeviationDetection",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AccessDeviationDetection_UpdatedBySysUserId",
                schema: "sataxis",
                table: "AccessDeviationDetection",
                column: "UpdatedBySysUserId");

            migrationBuilder.AddForeignKey(
                name: "FK_AccessDeviation_AccessDeviationCase_AccessDeviationCaseId",
                schema: "sataxis",
                table: "AccessDeviation",
                column: "AccessDeviationCaseId",
                principalSchema: "sataxis",
                principalTable: "AccessDeviationCase",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_AccessDeviation_Connector_ConnectorId",
                schema: "sataxis",
                table: "AccessDeviation",
                column: "ConnectorId",
                principalSchema: "sataxis",
                principalTable: "Connector",
                principalColumn: "Id");
    }

    private static void RemoveInitialAccessDeviationTracking(MigrationBuilder migrationBuilder)
    {
            migrationBuilder.DropForeignKey(
                name: "FK_AccessDeviation_AccessDeviationCase_AccessDeviationCaseId",
                schema: "sataxis",
                table: "AccessDeviation");

            migrationBuilder.DropForeignKey(
                name: "FK_AccessDeviation_Connector_ConnectorId",
                schema: "sataxis",
                table: "AccessDeviation");

            migrationBuilder.DropTable(
                name: "AccessDeviationDetection",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "AccessDeviationCase",
                schema: "sataxis");

            migrationBuilder.DropIndex(
                name: "IX_AccessDeviation_AccessDeviationCaseId",
                schema: "sataxis",
                table: "AccessDeviation");

            migrationBuilder.DropIndex(
                name: "IX_AccessDeviation_ConnectorId",
                schema: "sataxis",
                table: "AccessDeviation");

            migrationBuilder.DropColumn(
                name: "AccessDeviationCaseId",
                schema: "sataxis",
                table: "AccessDeviation");

            migrationBuilder.DropColumn(
                name: "ConnectorId",
                schema: "sataxis",
                table: "AccessDeviation");

            migrationBuilder.DropColumn(
                name: "SourceDetectedAt",
                schema: "sataxis",
                table: "AccessDeviation");

            migrationBuilder.DropColumn(
                name: "SourceEvidenceAt",
                schema: "sataxis",
                table: "AccessDeviation");
    }
}
