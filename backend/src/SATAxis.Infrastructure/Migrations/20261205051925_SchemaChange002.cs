using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SATAxis.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class SchemaChange002 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // En las primeras instalaciones 001 estos nombres eran nvarchar(max), no indexables.
            // Validar bytes, incluidos espacios finales y pares sustitutos, antes de reducir el tipo.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID(N'sataxis.TechnicalPermission')
                    AND name = N'Name' AND system_type_id = TYPE_ID(N'nvarchar') AND max_length = -1)
                BEGIN
                    IF EXISTS (SELECT 1 FROM [sataxis].[TechnicalPermission] WHERE DATALENGTH([Name]) > 360 OR [Name] IS NULL)
                        THROW 51001, N'No se puede actualizar TechnicalPermission.Name. Hay nombres nulos o mayores que la capacidad de 180 caracteres. Se conservaron los datos.', 1;
                    ALTER TABLE [sataxis].[TechnicalPermission] ALTER COLUMN [Name] nvarchar(180) NOT NULL;
                END;

                IF EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID(N'sataxis.TechnicalRole')
                    AND name = N'Name' AND system_type_id = TYPE_ID(N'nvarchar') AND max_length = -1)
                BEGIN
                    IF EXISTS (SELECT 1 FROM [sataxis].[TechnicalRole] WHERE DATALENGTH([Name]) > 360 OR [Name] IS NULL)
                        THROW 51001, N'No se puede actualizar TechnicalRole.Name. Hay nombres nulos o mayores que la capacidad de 180 caracteres. Se conservaron los datos.', 1;
                    ALTER TABLE [sataxis].[TechnicalRole] ALTER COLUMN [Name] nvarchar(180) NOT NULL;
                END;
                """);

            // Bases de QA con la misma 001 publicada antes de completar sus índices.
            // Son índices de la línea base. Down debe conservarlos también en instalaciones nuevas.
            migrationBuilder.Sql("""
                IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'[sataxis].[ApprovalWorkflowDecision]')
                    AND name = N'IX_ApprovalWorkflowDecision_ApprovalWorkflowId')
                    CREATE INDEX [IX_ApprovalWorkflowDecision_ApprovalWorkflowId]
                        ON [sataxis].[ApprovalWorkflowDecision] ([ApprovalWorkflowId]);

                IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'[sataxis].[ExecutionQueueItem]')
                    AND name = N'IX_ExecutionQueueItem_JobType_Status')
                    CREATE INDEX [IX_ExecutionQueueItem_JobType_Status]
                        ON [sataxis].[ExecutionQueueItem] ([JobType], [Status])
                        WHERE [IsDeleted] = 0;

                IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'[sataxis].[ExecutionQueueItem]')
                    AND name = N'IX_ExecutionQueueItem_RequestSource_EntityType_EntityId')
                    CREATE INDEX [IX_ExecutionQueueItem_RequestSource_EntityType_EntityId]
                        ON [sataxis].[ExecutionQueueItem] ([RequestSource], [EntityType], [EntityId])
                        INCLUDE ([Status], [Attempts])
                        WHERE [IsDeleted] = 0;

                IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'[sataxis].[TechnicalPermission]')
                    AND name = N'IX_TechnicalPermission_VisibleName')
                    CREATE INDEX [IX_TechnicalPermission_VisibleName]
                        ON [sataxis].[TechnicalPermission] ([Name], [Id])
                        INCLUDE ([Code], [PublicId], [BusinessApplicationId], [ConnectorId], [TechnicalAccessResourceId], [Status], [Criticality])
                        WHERE [IsDeleted] = 0;

                IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'[sataxis].[TechnicalRole]')
                    AND name = N'IX_TechnicalRole_VisibleName')
                    CREATE INDEX [IX_TechnicalRole_VisibleName]
                        ON [sataxis].[TechnicalRole] ([Name], [Id])
                        INCLUDE ([Code], [PublicId], [BusinessApplicationId], [ConnectorId], [MaterializationMode], [Status], [Criticality])
                        WHERE [IsDeleted] = 0;
                """);

            migrationBuilder.CreateTable(
                name: "PersonAccessExclusion",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    PersonId = table.Column<long>(type: "bigint", nullable: false),
                    OrganizationUnitId = table.Column<long>(type: "bigint", nullable: true),
                    PositionId = table.Column<long>(type: "bigint", nullable: true),
                    AgileRoleId = table.Column<long>(type: "bigint", nullable: true),
                    TribeId = table.Column<long>(type: "bigint", nullable: true),
                    SquadId = table.Column<long>(type: "bigint", nullable: true),
                    ChapterId = table.Column<long>(type: "bigint", nullable: true),
                    GuildId = table.Column<long>(type: "bigint", nullable: true),
                    LaborRoleId = table.Column<long>(type: "bigint", nullable: true),
                    TechnicalRoleId = table.Column<long>(type: "bigint", nullable: true),
                    TechnicalPermissionId = table.Column<long>(type: "bigint", nullable: true),
                    PendingPositionAssignmentId = table.Column<long>(type: "bigint", nullable: true),
                    PendingAgileAssignmentId = table.Column<long>(type: "bigint", nullable: true),
                    WithdrawsId = table.Column<long>(type: "bigint", nullable: true),
                    Reason = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                    RemovalReason = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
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
                    table.PrimaryKey("PK_PersonAccessExclusion", x => x.Id);
                    table.CheckConstraint("CK_PersonAccessExclusion_Context", "([OrganizationUnitId] IS NOT NULL AND [PositionId] IS NOT NULL AND [AgileRoleId] IS NULL AND [PendingAgileAssignmentId] IS NULL AND (IIF([TribeId] IS NULL,0,1)+IIF([SquadId] IS NULL,0,1)+IIF([ChapterId] IS NULL,0,1)+IIF([GuildId] IS NULL,0,1))=0) OR ([OrganizationUnitId] IS NULL AND [PositionId] IS NULL AND [AgileRoleId] IS NOT NULL AND [PendingPositionAssignmentId] IS NULL AND [LaborRoleId] IS NULL AND (IIF([TribeId] IS NULL,0,1)+IIF([SquadId] IS NULL,0,1)+IIF([ChapterId] IS NULL,0,1)+IIF([GuildId] IS NULL,0,1))=1)");
                    table.CheckConstraint("CK_PersonAccessExclusion_Target", "IIF([LaborRoleId] IS NULL,0,1)+IIF([TechnicalRoleId] IS NULL,0,1)+IIF([TechnicalPermissionId] IS NULL,0,1)=1");
                    table.CheckConstraint("CK_PersonAccessExclusion_Withdrawal", "[WithdrawsId] IS NULL OR [PendingPositionAssignmentId] IS NOT NULL OR [PendingAgileAssignmentId] IS NOT NULL");
                    table.ForeignKey(
                        name: "FK_PersonAccessExclusion_AgileChapter_ChapterId",
                        column: x => x.ChapterId,
                        principalSchema: "sataxis",
                        principalTable: "AgileChapter",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_PersonAccessExclusion_AgileGuild_GuildId",
                        column: x => x.GuildId,
                        principalSchema: "sataxis",
                        principalTable: "AgileGuild",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_PersonAccessExclusion_AgileRole_AgileRoleId",
                        column: x => x.AgileRoleId,
                        principalSchema: "sataxis",
                        principalTable: "AgileRole",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_PersonAccessExclusion_AgileSquad_SquadId",
                        column: x => x.SquadId,
                        principalSchema: "sataxis",
                        principalTable: "AgileSquad",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_PersonAccessExclusion_AgileTribe_TribeId",
                        column: x => x.TribeId,
                        principalSchema: "sataxis",
                        principalTable: "AgileTribe",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_PersonAccessExclusion_LaborRole_LaborRoleId",
                        column: x => x.LaborRoleId,
                        principalSchema: "sataxis",
                        principalTable: "LaborRole",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_PersonAccessExclusion_OrganizationUnit_OrganizationUnitId",
                        column: x => x.OrganizationUnitId,
                        principalSchema: "sataxis",
                        principalTable: "OrganizationUnit",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_PersonAccessExclusion_PersonAccessExclusion_WithdrawsId",
                        column: x => x.WithdrawsId,
                        principalSchema: "sataxis",
                        principalTable: "PersonAccessExclusion",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_PersonAccessExclusion_PersonAgileRoleAssignment_PendingAgileAssignmentId",
                        column: x => x.PendingAgileAssignmentId,
                        principalSchema: "sataxis",
                        principalTable: "PersonAgileRoleAssignment",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_PersonAccessExclusion_PersonOrganizationalAssignment_PendingPositionAssignmentId",
                        column: x => x.PendingPositionAssignmentId,
                        principalSchema: "sataxis",
                        principalTable: "PersonOrganizationalAssignment",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_PersonAccessExclusion_Person_PersonId",
                        column: x => x.PersonId,
                        principalSchema: "sataxis",
                        principalTable: "Person",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_PersonAccessExclusion_Position_PositionId",
                        column: x => x.PositionId,
                        principalSchema: "sataxis",
                        principalTable: "Position",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_PersonAccessExclusion_SysUser_CreatedBySysUserId",
                        column: x => x.CreatedBySysUserId,
                        principalSchema: "sataxis",
                        principalTable: "SysUser",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_PersonAccessExclusion_SysUser_DeletedBySysUserId",
                        column: x => x.DeletedBySysUserId,
                        principalSchema: "sataxis",
                        principalTable: "SysUser",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_PersonAccessExclusion_SysUser_UpdatedBySysUserId",
                        column: x => x.UpdatedBySysUserId,
                        principalSchema: "sataxis",
                        principalTable: "SysUser",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_PersonAccessExclusion_TechnicalPermission_TechnicalPermissionId",
                        column: x => x.TechnicalPermissionId,
                        principalSchema: "sataxis",
                        principalTable: "TechnicalPermission",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_PersonAccessExclusion_TechnicalRole_TechnicalRoleId",
                        column: x => x.TechnicalRoleId,
                        principalSchema: "sataxis",
                        principalTable: "TechnicalRole",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_PersonAccessExclusion_AgileRoleId_SquadId_TribeId_ChapterId_GuildId_PersonId",
                schema: "sataxis",
                table: "PersonAccessExclusion",
                columns: new[] { "AgileRoleId", "SquadId", "TribeId", "ChapterId", "GuildId", "PersonId" });

            migrationBuilder.CreateIndex(
                name: "IX_PersonAccessExclusion_ChapterId",
                schema: "sataxis",
                table: "PersonAccessExclusion",
                column: "ChapterId");

            migrationBuilder.CreateIndex(
                name: "IX_PersonAccessExclusion_CreatedBySysUserId",
                schema: "sataxis",
                table: "PersonAccessExclusion",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_PersonAccessExclusion_DeletedBySysUserId",
                schema: "sataxis",
                table: "PersonAccessExclusion",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_PersonAccessExclusion_GuildId",
                schema: "sataxis",
                table: "PersonAccessExclusion",
                column: "GuildId");

            migrationBuilder.CreateIndex(
                name: "IX_PersonAccessExclusion_LaborRoleId",
                schema: "sataxis",
                table: "PersonAccessExclusion",
                column: "LaborRoleId");

            migrationBuilder.CreateIndex(
                name: "IX_PersonAccessExclusion_OrganizationUnitId",
                schema: "sataxis",
                table: "PersonAccessExclusion",
                column: "OrganizationUnitId");

            migrationBuilder.CreateIndex(
                name: "IX_PersonAccessExclusion_PendingAgileAssignmentId",
                schema: "sataxis",
                table: "PersonAccessExclusion",
                column: "PendingAgileAssignmentId");

            migrationBuilder.CreateIndex(
                name: "IX_PersonAccessExclusion_PendingPositionAssignmentId",
                schema: "sataxis",
                table: "PersonAccessExclusion",
                column: "PendingPositionAssignmentId");

            migrationBuilder.CreateIndex(
                name: "IX_PersonAccessExclusion_PositionId_OrganizationUnitId_PersonId",
                schema: "sataxis",
                table: "PersonAccessExclusion",
                columns: new[] { "PositionId", "OrganizationUnitId", "PersonId" });

            migrationBuilder.CreateIndex(
                name: "IX_PersonAccessExclusion_PublicId",
                schema: "sataxis",
                table: "PersonAccessExclusion",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PersonAccessExclusion_SquadId",
                schema: "sataxis",
                table: "PersonAccessExclusion",
                column: "SquadId");

            migrationBuilder.CreateIndex(
                name: "IX_PersonAccessExclusion_TechnicalPermissionId",
                schema: "sataxis",
                table: "PersonAccessExclusion",
                column: "TechnicalPermissionId");

            migrationBuilder.CreateIndex(
                name: "IX_PersonAccessExclusion_TechnicalRoleId",
                schema: "sataxis",
                table: "PersonAccessExclusion",
                column: "TechnicalRoleId");

            migrationBuilder.CreateIndex(
                name: "IX_PersonAccessExclusion_TribeId",
                schema: "sataxis",
                table: "PersonAccessExclusion",
                column: "TribeId");

            migrationBuilder.CreateIndex(
                name: "IX_PersonAccessExclusion_UpdatedBySysUserId",
                schema: "sataxis",
                table: "PersonAccessExclusion",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_PersonAccessExclusion_WithdrawsId",
                schema: "sataxis",
                table: "PersonAccessExclusion",
                column: "WithdrawsId");

            migrationBuilder.CreateIndex(
                name: "UX_PersonAccessExclusion_ContextTarget",
                schema: "sataxis",
                table: "PersonAccessExclusion",
                columns: new[] { "PersonId", "OrganizationUnitId", "PositionId", "AgileRoleId", "TribeId", "SquadId", "ChapterId", "GuildId", "LaborRoleId", "TechnicalRoleId", "TechnicalPermissionId", "PendingPositionAssignmentId", "PendingAgileAssignmentId" },
                unique: true,
                filter: "[IsDeleted] = 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PersonAccessExclusion",
                schema: "sataxis");
        }
    }
}
