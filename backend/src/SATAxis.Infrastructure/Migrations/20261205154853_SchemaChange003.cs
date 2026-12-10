using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SATAxis.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class SchemaChange003 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Sólo el primer corte. El bloqueo dura hasta confirmar la migración y evita
            // que un escritor anterior registre una solicitud entre el control y el DDL.
            migrationBuilder.Sql("""
                DECLARE @pendiente nvarchar(2048);
                ;WITH solicitudes AS (
                    SELECT Id, PublicId, Status, WaitingReasonCode, ResultJson
                    FROM [sataxis].[ExecutionQueueItem] WITH (TABLOCKX, HOLDLOCK)
                    WHERE IsDeleted = 0 AND JobType IN
                        ('OperationalCatalogLifecycle', 'FormalOrganizationLifecycle', 'TechnicalCatalogLifecycle')
                      AND EntityType IN ('SysUser','SysRole','SysGroup','Company','BusinessProcess',
                        'OrganizationUnitType','CostCenter','MatrixGroup','MatrixTemplate','SecurityMatrix',
                        'SoDRule','ReportDefinition','ScheduledJob','ActionGovernancePolicy','AccessGovernancePolicy','TechnicalPlatform','CertificationCampaign','Connector','AccessDeviation')
                      AND (EntityType <> 'AccessDeviation' OR OperationType IN ('AcceptRisk','MarkFalsePositive'))
                      AND (EntityType <> 'Connector' OR (OperationType = 'UpdateAttributes'
                        AND JSON_VALUE(CASE WHEN ISJSON(PayloadJson) = 1 THEN PayloadJson ELSE N'{}' END, '$.operationVariant') = 'ConnectorOperationsModel'))
                      AND NOT (EntityType = 'CertificationCampaign' AND OperationType NOT IN ('Create','UpdateAttributes','Delete','Schedule','RunManually'))
                      AND NOT (EntityType = 'ScheduledJob' AND OperationType = 'RunManually')
                    UNION ALL
                    SELECT hijo.Id, hijo.PublicId, hijo.Status, hijo.WaitingReasonCode, hijo.ResultJson
                    FROM [sataxis].[ExecutionQueueItem] hijo
                    INNER JOIN solicitudes padre ON padre.Id = hijo.ParentExecutionQueueItemId
                    WHERE hijo.IsDeleted = 0 AND hijo.JobType <> 'Notification'
                )
                SELECT TOP (1) @pendiente = CONCAT(N'Hay un cambio de catálogo pendiente ', PublicId,
                    N' (', Status, N'). Resuélvalo con la versión anterior antes de actualizar.')
                FROM solicitudes
                CROSS APPLY (VALUES (IIF(ISJSON(ResultJson) = 1, ResultJson, N'{}'))) evidencia(JsonSeguro)
                WHERE Status IN ('Paused','Scheduled','Queued','Running','Retry','Failed')
                  AND CASE WHEN Status = 'Failed' AND WaitingReasonCode = 'OperabilityRecovered'
                        AND ISJSON(ResultJson) = 1
                        AND JSON_VALUE(evidencia.JsonSeguro, '$.operationalRecovery.version') = '1'
                        AND TRY_CONVERT(uniqueidentifier, JSON_VALUE(evidencia.JsonSeguro, '$.operationalRecovery.executionQueueItemId')) = PublicId
                        AND JSON_VALUE(evidencia.JsonSeguro, '$.operationalRecovery.incidentsRemainOpen') = 'true'
                        AND TRY_CONVERT(uniqueidentifier, JSON_VALUE(evidencia.JsonSeguro, '$.operationalRecovery.recoveredBySysUserId'))
                            <> '00000000-0000-0000-0000-000000000000'
                        AND TRY_CONVERT(datetimeoffset, JSON_VALUE(evidencia.JsonSeguro, '$.operationalRecovery.recoveredAt')) IS NOT NULL
                        AND NULLIF(TRIM(JSON_VALUE(evidencia.JsonSeguro, '$.operationalRecovery.reason')), N'') IS NOT NULL
                        AND NULLIF(TRIM(JSON_VALUE(evidencia.JsonSeguro, '$.operationalRecovery.previousStatus')), N'') IS NOT NULL
                      THEN 0 ELSE 1 END = 1
                ORDER BY Id;
                IF @pendiente IS NOT NULL THROW 51003, @pendiente, 1;
                """);

            migrationBuilder.CreateTable(
                name: "ModelChangeRequest",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    EntityType = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    EntityId = table.Column<long>(type: "bigint", nullable: false),
                    OperationType = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    OperationVersion = table.Column<int>(type: "int", nullable: false),
                    RequestedBySysUserId = table.Column<long>(type: "bigint", nullable: false),
                    RequestSource = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    CorrelationId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    SubmissionKey = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    IntentHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    PolicyScopesJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    PayloadJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ResourceKeysJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ApprovalStatus = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    ApprovedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    AppliedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ScheduledAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ExecutionQueueItemId = table.Column<long>(type: "bigint", nullable: true),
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
                    table.PrimaryKey("PK_ModelChangeRequest", x => x.Id);
                    table.CheckConstraint("CK_ModelChangeRequest_Application", "([Status] = 'Applied' AND [AppliedAt] IS NOT NULL) OR ([Status] <> 'Applied' AND [AppliedAt] IS NULL)");
                    table.CheckConstraint("CK_ModelChangeRequest_Approval", "[Status] NOT IN ('Accepted','Applied','Scheduled','Failed') OR [ApprovalStatus] IN ('Approved','NotRequired')");
                    table.CheckConstraint("CK_ModelChangeRequest_Intent", "[EntityId] > 0 AND [SubmissionKey] <> '00000000-0000-0000-0000-000000000000' AND LEN([IntentHash]) = 64");
                    table.CheckConstraint("CK_ModelChangeRequest_Schedule", "([ScheduledAt] IS NULL AND [ExecutionQueueItemId] IS NULL AND [Status] <> 'Scheduled') OR ([ScheduledAt] IS NOT NULL AND [ExecutionQueueItemId] IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_ModelChangeRequest_ExecutionQueueItem_ExecutionQueueItemId",
                        column: x => x.ExecutionQueueItemId,
                        principalSchema: "sataxis",
                        principalTable: "ExecutionQueueItem",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ModelChangeRequest_SysUser_CreatedBySysUserId",
                        column: x => x.CreatedBySysUserId,
                        principalSchema: "sataxis",
                        principalTable: "SysUser",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ModelChangeRequest_SysUser_DeletedBySysUserId",
                        column: x => x.DeletedBySysUserId,
                        principalSchema: "sataxis",
                        principalTable: "SysUser",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ModelChangeRequest_SysUser_RequestedBySysUserId",
                        column: x => x.RequestedBySysUserId,
                        principalSchema: "sataxis",
                        principalTable: "SysUser",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ModelChangeRequest_SysUser_UpdatedBySysUserId",
                        column: x => x.UpdatedBySysUserId,
                        principalSchema: "sataxis",
                        principalTable: "SysUser",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "ModelChangeAttempt",
                schema: "sataxis",
                columns: table => new
                {
                    ModelChangeRequestId = table.Column<long>(type: "bigint", nullable: false),
                    Number = table.Column<int>(type: "int", nullable: false),
                    ActorSysUserId = table.Column<long>(type: "bigint", nullable: false),
                    Executor = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    StartedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    FinishedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Result = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: true),
                    FailureCode = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ModelChangeAttempt", x => new { x.ModelChangeRequestId, x.Number });
                    table.CheckConstraint("CK_ModelChangeAttempt_Executor", "[Executor] IN ('Api','Worker') AND [Number] > 0");
                    table.CheckConstraint("CK_ModelChangeAttempt_Result", "([FinishedAt] IS NULL AND [Result] IS NULL AND [FailureCode] IS NULL) OR ([FinishedAt] IS NOT NULL AND [FinishedAt] >= [StartedAt] AND [Result] IS NOT NULL AND (([Result] = 'Applied' AND [FailureCode] IS NULL) OR ([Result] = 'Failed' AND [FailureCode] IS NOT NULL)))");
                    table.ForeignKey(
                        name: "FK_ModelChangeAttempt_ModelChangeRequest_ModelChangeRequestId",
                        column: x => x.ModelChangeRequestId,
                        principalSchema: "sataxis",
                        principalTable: "ModelChangeRequest",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ModelChangeAttempt_SysUser_ActorSysUserId",
                        column: x => x.ActorSysUserId,
                        principalSchema: "sataxis",
                        principalTable: "SysUser",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "ModelChangeSnapshot",
                schema: "sataxis",
                columns: table => new
                {
                    ModelChangeRequestId = table.Column<long>(type: "bigint", nullable: false),
                    Revision = table.Column<int>(type: "int", nullable: false),
                    BeforeJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    AfterJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    EffectiveJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    ReversalJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ChangeReferenceNamesJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    BaseSnapshotHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    EffectiveSnapshotHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    ApplicationCheckpointJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ModelChangeSnapshot", x => x.ModelChangeRequestId);
                    table.ForeignKey(
                        name: "FK_ModelChangeSnapshot_ModelChangeRequest_ModelChangeRequestId",
                        column: x => x.ModelChangeRequestId,
                        principalSchema: "sataxis",
                        principalTable: "ModelChangeRequest",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_ModelChangeAttempt_ActorSysUserId",
                schema: "sataxis",
                table: "ModelChangeAttempt",
                column: "ActorSysUserId");

            migrationBuilder.CreateIndex(
                name: "UX_ModelChangeAttempt_Active",
                schema: "sataxis",
                table: "ModelChangeAttempt",
                column: "ModelChangeRequestId",
                unique: true,
                filter: "[FinishedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "UX_ModelChangeAttempt_Applied",
                schema: "sataxis",
                table: "ModelChangeAttempt",
                column: "ModelChangeRequestId",
                unique: true,
                filter: "[Result] = 'Applied'");

            migrationBuilder.CreateIndex(
                name: "IX_ModelChangeRequest_CreatedBySysUserId",
                schema: "sataxis",
                table: "ModelChangeRequest",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ModelChangeRequest_DeletedBySysUserId",
                schema: "sataxis",
                table: "ModelChangeRequest",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ModelChangeRequest_EntityType_EntityId_Status",
                schema: "sataxis",
                table: "ModelChangeRequest",
                columns: new[] { "EntityType", "EntityId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_ModelChangeRequest_ExecutionQueueItemId",
                schema: "sataxis",
                table: "ModelChangeRequest",
                column: "ExecutionQueueItemId",
                unique: true,
                filter: "[ExecutionQueueItemId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ModelChangeRequest_PublicId",
                schema: "sataxis",
                table: "ModelChangeRequest",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ModelChangeRequest_RequestedBySysUserId_SubmissionKey",
                schema: "sataxis",
                table: "ModelChangeRequest",
                columns: new[] { "RequestedBySysUserId", "SubmissionKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ModelChangeRequest_Status_CreatedAt_Id",
                schema: "sataxis",
                table: "ModelChangeRequest",
                columns: new[] { "Status", "CreatedAt", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_ModelChangeRequest_UpdatedBySysUserId",
                schema: "sataxis",
                table: "ModelChangeRequest",
                column: "UpdatedBySysUserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [sataxis].[ModelChangeRequest] WITH (TABLOCKX, HOLDLOCK))
                    THROW 51004, N'La reversión eliminaría el historial de cambios locales. Conserve el esquema y use una versión compatible.', 1;
                """);

            migrationBuilder.DropTable(
                name: "ModelChangeAttempt",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "ModelChangeSnapshot",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "ModelChangeRequest",
                schema: "sataxis");
        }
    }
}
