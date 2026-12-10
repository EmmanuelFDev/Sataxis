using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SATAxis.Infrastructure.Migrations;

public partial class SchemaChange001
{
    private static void CreateAccountDiscoverySchema(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(name: "AccountSourceRevision", schema: "sataxis", table: "Connector", type: "uniqueidentifier", nullable: false);
        migrationBuilder.AddColumn<Guid>(name: "AccountSourceRevision", schema: "sataxis", table: "TechnicalConnection", type: "uniqueidentifier", nullable: false);
        migrationBuilder.AddColumn<string>(name: "AccountNameInputRevisionsJson", schema: "sataxis", table: "Person", type: "nvarchar(4000)", maxLength: 4000, nullable: false, defaultValue: "{}");
        migrationBuilder.CreateTable(name: "AccountDiscoveryExecution", schema: "sataxis", columns: table => new
        {
            Id = table.Column<long>(type: "bigint", nullable: false).Annotation("SqlServer:Identity", "1, 1"),
            CertificationCampaignRunId = table.Column<long>(type: "bigint", nullable: false),
            InheritedExecutionId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
            ConnectorId = table.Column<long>(type: "bigint", nullable: false),
            PolicySnapshotJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
            PersonInputsJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
            PersonCoverageJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
            ApplicationIdsJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
            SourceRevision = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
            ExternalScope = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
            ExternalAccountIdType = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
            Status = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
            Error = table.Column<string>(type: "nvarchar(max)", nullable: false),
            EnumeratedCount = table.Column<long>(type: "bigint", nullable: false),
            ComparedCount = table.Column<long>(type: "bigint", nullable: false),
            BatchCount = table.Column<long>(type: "bigint", nullable: false),
            ElapsedMilliseconds = table.Column<long>(type: "bigint", nullable: false),
            EnumerationComplete = table.Column<bool>(type: "bit", nullable: false),
            StartedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
            FinishedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
            CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
            UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
            DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
            CreatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
            UpdatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
            DeletedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
            IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
            RowVersion = table.Column<byte[]>(type: "rowversion", nullable: false, rowVersion: true),
            PublicId = table.Column<Guid>(type: "uniqueidentifier", nullable: false, defaultValueSql: "NEWID()"),
        }, constraints: table => table.PrimaryKey("PK_AccountDiscoveryExecution", x => x.Id));
        migrationBuilder.CreateIndex(name: "IX_AccountDiscoveryExecution_PublicId", schema: "sataxis", table: "AccountDiscoveryExecution", column: "PublicId", unique: true);
        migrationBuilder.CreateIndex(name: "IX_AccountDiscoveryExecution_CertificationCampaignRunId_ConnectorId", schema: "sataxis", table: "AccountDiscoveryExecution", columns: new[] { "CertificationCampaignRunId", "ConnectorId" }, unique: true);
        migrationBuilder.CreateIndex(name: "IX_AccountDiscoveryExecution_ConnectorId", schema: "sataxis", table: "AccountDiscoveryExecution", column: "ConnectorId");
        migrationBuilder.CreateTable(name: "AccountDiscoveryObservation", schema: "sataxis", columns: table => new
        {
            Id = table.Column<long>(type: "bigint", nullable: false).Annotation("SqlServer:Identity", "1, 1"),
            AccountDiscoveryExecutionId = table.Column<long>(type: "bigint", nullable: false),
            ExternalAccountId = table.Column<string>(type: "nvarchar(512)", maxLength: 512, nullable: false, collation: "Latin1_General_100_BIN2"),
            AccountName = table.Column<string>(type: "nvarchar(max)", maxLength: 4096, nullable: false),
            CandidatePersonIdsJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
            DependencyRevision = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
            Status = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
            Message = table.Column<string>(type: "nvarchar(max)", nullable: false),
            PersonId = table.Column<long>(type: "bigint", nullable: true),
            AccountId = table.Column<long>(type: "bigint", nullable: true),
            AccountIdentityRevision = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
            AccountOwnershipResolutionId = table.Column<long>(type: "bigint", nullable: true),
            CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
            UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
            DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
            CreatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
            UpdatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
            DeletedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
            IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
            RowVersion = table.Column<byte[]>(type: "rowversion", nullable: false, rowVersion: true),
            PublicId = table.Column<Guid>(type: "uniqueidentifier", nullable: false, defaultValueSql: "NEWID()"),
        }, constraints: table => table.PrimaryKey("PK_AccountDiscoveryObservation", x => x.Id));
        migrationBuilder.CreateIndex(name: "IX_AccountDiscoveryObservation_PublicId", schema: "sataxis", table: "AccountDiscoveryObservation", column: "PublicId", unique: true);
        migrationBuilder.CreateIndex(name: "IX_AccountDiscoveryObservation_AccountDiscoveryExecutionId_ExternalAccountId", schema: "sataxis", table: "AccountDiscoveryObservation", columns: new[] { "AccountDiscoveryExecutionId", "ExternalAccountId" }, unique: true);
        migrationBuilder.CreateIndex(name: "IX_AccountDiscoveryObservation_PersonId", schema: "sataxis", table: "AccountDiscoveryObservation", column: "PersonId");
        migrationBuilder.CreateIndex(name: "IX_AccountDiscoveryObservation_AccountId", schema: "sataxis", table: "AccountDiscoveryObservation", column: "AccountId");
        migrationBuilder.CreateIndex(name: "IX_AccountDiscoveryObservation_AccountOwnershipResolutionId", schema: "sataxis", table: "AccountDiscoveryObservation", column: "AccountOwnershipResolutionId");
        migrationBuilder.CreateTable(name: "AccountOwnershipResolution", schema: "sataxis", columns: table => new
        {
            Id = table.Column<long>(type: "bigint", nullable: false).Annotation("SqlServer:Identity", "1, 1"),
            AccountDiscoveryObservationId = table.Column<long>(type: "bigint", nullable: false),
            PersonId = table.Column<long>(type: "bigint", nullable: false),
            DecidedBySysUserId = table.Column<long>(type: "bigint", nullable: false),
            Reason = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
            DependencyRevision = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
            DecidedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
            CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
            UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
            DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
            CreatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
            UpdatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
            DeletedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
            IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
            RowVersion = table.Column<byte[]>(type: "rowversion", nullable: false, rowVersion: true),
            PublicId = table.Column<Guid>(type: "uniqueidentifier", nullable: false, defaultValueSql: "NEWID()"),
        }, constraints: table => table.PrimaryKey("PK_AccountOwnershipResolution", x => x.Id));
        migrationBuilder.CreateIndex(name: "IX_AccountOwnershipResolution_PublicId", schema: "sataxis", table: "AccountOwnershipResolution", column: "PublicId", unique: true);
        migrationBuilder.CreateIndex(name: "IX_AccountOwnershipResolution_AccountDiscoveryObservationId", schema: "sataxis", table: "AccountOwnershipResolution", column: "AccountDiscoveryObservationId");
        migrationBuilder.CreateIndex(name: "IX_AccountOwnershipResolution_PersonId", schema: "sataxis", table: "AccountOwnershipResolution", column: "PersonId");
        migrationBuilder.CreateIndex(name: "IX_AccountOwnershipResolution_DecidedBySysUserId", schema: "sataxis", table: "AccountOwnershipResolution", column: "DecidedBySysUserId");
        migrationBuilder.CreateIndex(name: "IX_AccountDiscoveryExecution_CreatedBySysUserId", schema: "sataxis", table: "AccountDiscoveryExecution", column: "CreatedBySysUserId");
        migrationBuilder.AddForeignKey(name: "FK_AccountDiscoveryExecution_SysUser_CreatedBySysUserId", schema: "sataxis", table: "AccountDiscoveryExecution", column: "CreatedBySysUserId", principalSchema: "sataxis", principalTable: "SysUser", principalColumn: "Id", onDelete: ReferentialAction.NoAction);
        migrationBuilder.CreateIndex(name: "IX_AccountDiscoveryExecution_UpdatedBySysUserId", schema: "sataxis", table: "AccountDiscoveryExecution", column: "UpdatedBySysUserId");
        migrationBuilder.AddForeignKey(name: "FK_AccountDiscoveryExecution_SysUser_UpdatedBySysUserId", schema: "sataxis", table: "AccountDiscoveryExecution", column: "UpdatedBySysUserId", principalSchema: "sataxis", principalTable: "SysUser", principalColumn: "Id", onDelete: ReferentialAction.NoAction);
        migrationBuilder.CreateIndex(name: "IX_AccountDiscoveryExecution_DeletedBySysUserId", schema: "sataxis", table: "AccountDiscoveryExecution", column: "DeletedBySysUserId");
        migrationBuilder.AddForeignKey(name: "FK_AccountDiscoveryExecution_SysUser_DeletedBySysUserId", schema: "sataxis", table: "AccountDiscoveryExecution", column: "DeletedBySysUserId", principalSchema: "sataxis", principalTable: "SysUser", principalColumn: "Id", onDelete: ReferentialAction.NoAction);
        migrationBuilder.CreateIndex(name: "IX_AccountDiscoveryObservation_CreatedBySysUserId", schema: "sataxis", table: "AccountDiscoveryObservation", column: "CreatedBySysUserId");
        migrationBuilder.AddForeignKey(name: "FK_AccountDiscoveryObservation_SysUser_CreatedBySysUserId", schema: "sataxis", table: "AccountDiscoveryObservation", column: "CreatedBySysUserId", principalSchema: "sataxis", principalTable: "SysUser", principalColumn: "Id", onDelete: ReferentialAction.NoAction);
        migrationBuilder.CreateIndex(name: "IX_AccountDiscoveryObservation_UpdatedBySysUserId", schema: "sataxis", table: "AccountDiscoveryObservation", column: "UpdatedBySysUserId");
        migrationBuilder.AddForeignKey(name: "FK_AccountDiscoveryObservation_SysUser_UpdatedBySysUserId", schema: "sataxis", table: "AccountDiscoveryObservation", column: "UpdatedBySysUserId", principalSchema: "sataxis", principalTable: "SysUser", principalColumn: "Id", onDelete: ReferentialAction.NoAction);
        migrationBuilder.CreateIndex(name: "IX_AccountDiscoveryObservation_DeletedBySysUserId", schema: "sataxis", table: "AccountDiscoveryObservation", column: "DeletedBySysUserId");
        migrationBuilder.AddForeignKey(name: "FK_AccountDiscoveryObservation_SysUser_DeletedBySysUserId", schema: "sataxis", table: "AccountDiscoveryObservation", column: "DeletedBySysUserId", principalSchema: "sataxis", principalTable: "SysUser", principalColumn: "Id", onDelete: ReferentialAction.NoAction);
        migrationBuilder.CreateIndex(name: "IX_AccountOwnershipResolution_CreatedBySysUserId", schema: "sataxis", table: "AccountOwnershipResolution", column: "CreatedBySysUserId");
        migrationBuilder.AddForeignKey(name: "FK_AccountOwnershipResolution_SysUser_CreatedBySysUserId", schema: "sataxis", table: "AccountOwnershipResolution", column: "CreatedBySysUserId", principalSchema: "sataxis", principalTable: "SysUser", principalColumn: "Id", onDelete: ReferentialAction.NoAction);
        migrationBuilder.CreateIndex(name: "IX_AccountOwnershipResolution_UpdatedBySysUserId", schema: "sataxis", table: "AccountOwnershipResolution", column: "UpdatedBySysUserId");
        migrationBuilder.AddForeignKey(name: "FK_AccountOwnershipResolution_SysUser_UpdatedBySysUserId", schema: "sataxis", table: "AccountOwnershipResolution", column: "UpdatedBySysUserId", principalSchema: "sataxis", principalTable: "SysUser", principalColumn: "Id", onDelete: ReferentialAction.NoAction);
        migrationBuilder.CreateIndex(name: "IX_AccountOwnershipResolution_DeletedBySysUserId", schema: "sataxis", table: "AccountOwnershipResolution", column: "DeletedBySysUserId");
        migrationBuilder.AddForeignKey(name: "FK_AccountOwnershipResolution_SysUser_DeletedBySysUserId", schema: "sataxis", table: "AccountOwnershipResolution", column: "DeletedBySysUserId", principalSchema: "sataxis", principalTable: "SysUser", principalColumn: "Id", onDelete: ReferentialAction.NoAction);
        migrationBuilder.AddForeignKey(name: "FK_AccountDiscoveryExecution_CertificationCampaignRun_CertificationCampaignRunId", schema: "sataxis", table: "AccountDiscoveryExecution", column: "CertificationCampaignRunId", principalSchema: "sataxis", principalTable: "CertificationCampaignRun", principalColumn: "Id", onDelete: ReferentialAction.NoAction);
        migrationBuilder.AddForeignKey(name: "FK_AccountDiscoveryExecution_Connector_ConnectorId", schema: "sataxis", table: "AccountDiscoveryExecution", column: "ConnectorId", principalSchema: "sataxis", principalTable: "Connector", principalColumn: "Id", onDelete: ReferentialAction.NoAction);
        migrationBuilder.AddForeignKey(name: "FK_AccountDiscoveryObservation_AccountDiscoveryExecution_AccountDiscoveryExecutionId", schema: "sataxis", table: "AccountDiscoveryObservation", column: "AccountDiscoveryExecutionId", principalSchema: "sataxis", principalTable: "AccountDiscoveryExecution", principalColumn: "Id", onDelete: ReferentialAction.NoAction);
        migrationBuilder.AddForeignKey(name: "FK_AccountDiscoveryObservation_Person_PersonId", schema: "sataxis", table: "AccountDiscoveryObservation", column: "PersonId", principalSchema: "sataxis", principalTable: "Person", principalColumn: "Id", onDelete: ReferentialAction.NoAction);
        migrationBuilder.AddForeignKey(name: "FK_AccountDiscoveryObservation_Account_AccountId", schema: "sataxis", table: "AccountDiscoveryObservation", column: "AccountId", principalSchema: "sataxis", principalTable: "Account", principalColumn: "Id", onDelete: ReferentialAction.NoAction);
        migrationBuilder.AddForeignKey(name: "FK_AccountDiscoveryObservation_AccountOwnershipResolution_AccountOwnershipResolutionId", schema: "sataxis", table: "AccountDiscoveryObservation", column: "AccountOwnershipResolutionId", principalSchema: "sataxis", principalTable: "AccountOwnershipResolution", principalColumn: "Id", onDelete: ReferentialAction.NoAction);
        migrationBuilder.AddForeignKey(name: "FK_AccountOwnershipResolution_AccountDiscoveryObservation_AccountDiscoveryObservationId", schema: "sataxis", table: "AccountOwnershipResolution", column: "AccountDiscoveryObservationId", principalSchema: "sataxis", principalTable: "AccountDiscoveryObservation", principalColumn: "Id", onDelete: ReferentialAction.NoAction);
        migrationBuilder.AddForeignKey(name: "FK_AccountOwnershipResolution_Person_PersonId", schema: "sataxis", table: "AccountOwnershipResolution", column: "PersonId", principalSchema: "sataxis", principalTable: "Person", principalColumn: "Id", onDelete: ReferentialAction.NoAction);
        migrationBuilder.AddForeignKey(name: "FK_AccountOwnershipResolution_SysUser_DecidedBySysUserId", schema: "sataxis", table: "AccountOwnershipResolution", column: "DecidedBySysUserId", principalSchema: "sataxis", principalTable: "SysUser", principalColumn: "Id", onDelete: ReferentialAction.NoAction);
    }

    private static void DropAccountDiscoverySchema(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(name: "FK_AccountDiscoveryObservation_AccountOwnershipResolution_AccountOwnershipResolutionId", schema: "sataxis", table: "AccountDiscoveryObservation");
        migrationBuilder.DropTable(name: "AccountOwnershipResolution", schema: "sataxis");
        migrationBuilder.DropTable(name: "AccountDiscoveryObservation", schema: "sataxis");
        migrationBuilder.DropTable(name: "AccountDiscoveryExecution", schema: "sataxis");
        migrationBuilder.DropColumn(name: "AccountNameInputRevisionsJson", schema: "sataxis", table: "Person");
        migrationBuilder.DropColumn(name: "AccountSourceRevision", schema: "sataxis", table: "Connector");
        migrationBuilder.DropColumn(name: "AccountSourceRevision", schema: "sataxis", table: "TechnicalConnection");
    }
}
