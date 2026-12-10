using System;
using Microsoft.EntityFrameworkCore.Migrations;
using SATAxis.Application.Operations;

#nullable disable

namespace SATAxis.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class SchemaChange001 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "sataxis");

            migrationBuilder.CreateTable(
                name: "AccessReconciliationResult",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    AccessReconciliationRunId = table.Column<long>(type: "bigint", nullable: false),
                    SecurityMatrixRowId = table.Column<long>(type: "bigint", nullable: true),
                    DetectedTechnicalAccessId = table.Column<long>(type: "bigint", nullable: true),
                    PersonId = table.Column<long>(type: "bigint", nullable: true),
                    AccountId = table.Column<long>(type: "bigint", nullable: true),
                    TechnicalPlatformId = table.Column<long>(type: "bigint", nullable: true),
                    BusinessApplicationId = table.Column<long>(type: "bigint", nullable: true),
                    TechnicalRoleId = table.Column<long>(type: "bigint", nullable: true),
                    TechnicalPermissionId = table.Column<long>(type: "bigint", nullable: true),
                    ResultType = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Severity = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    Details = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    DeletedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AccessReconciliationResult", x => x.Id);
                    table.CheckConstraint("CK_AccessReconciliationResult_SingleTarget", "[TechnicalRoleId] IS NULL OR [TechnicalPermissionId] IS NULL");
                });

            migrationBuilder.CreateTable(
                name: "AccessReconciliationRun",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    RunNumber = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    SecurityMatrixId = table.Column<long>(type: "bigint", nullable: true),
                    SecurityMatrixVersionId = table.Column<long>(type: "bigint", nullable: true),
                    ConnectorRunId = table.Column<long>(type: "bigint", nullable: true),
                    Status = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    StartedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    FinishedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    TotalComparedAccesses = table.Column<int>(type: "int", nullable: false),
                    MatchingAccesses = table.Column<int>(type: "int", nullable: false),
                    NonMatchingAccesses = table.Column<int>(type: "int", nullable: false),
                    DeviationCount = table.Column<int>(type: "int", nullable: false),
                    Summary = table.Column<string>(type: "nvarchar(max)", nullable: false),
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
                    table.PrimaryKey("PK_AccessReconciliationRun", x => x.Id);
                    table.CheckConstraint("CK_AccessReconciliationRun_MatrixRequiredForVersion", "[SecurityMatrixVersionId] IS NULL OR [SecurityMatrixId] IS NOT NULL");
                });

            migrationBuilder.CreateTable(
                name: "AccessRemediationEvidence",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    AccessRemediationTaskId = table.Column<long>(type: "bigint", nullable: false),
                    FileName = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ContentType = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    StorageReference = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ContentHash = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Notes = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    DeletedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AccessRemediationEvidence", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AgileRole",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Code = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(180)", maxLength: 180, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false, defaultValue: "Activo"),
                    ValidFrom = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ValidTo = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSDATETIMEOFFSET()"),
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
                    table.PrimaryKey("PK_AgileRole", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AuditLog",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Timestamp = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    SysUserPublicId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Username = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    RoleSnapshot = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    IpAddress = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    UserAgent = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Action = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    TargetEntityType = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    TargetEntityPublicId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    OldValuesJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    NewValuesJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ChangeReferenceNamesJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Result = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    CorrelationId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Justification = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    OperationReasonContextJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    EvidenceReference = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    EventCode = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false, defaultValue: ""),
                    Module = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, defaultValue: "SYS"),
                    Category = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, defaultValue: "Actividad"),
                    Severity = table.Column<string>(type: "nvarchar(8)", maxLength: 8, nullable: false, defaultValue: "I"),
                    EventType = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, defaultValue: "Application"),
                    Message = table.Column<string>(type: "nvarchar(1024)", maxLength: 1024, nullable: false, defaultValue: ""),
                    Source = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, defaultValue: "SATAxis.Api"),
                    RequestPath = table.Column<string>(type: "nvarchar(512)", maxLength: 512, nullable: false, defaultValue: ""),
                    HttpMethod = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false, defaultValue: ""),
                    ErrorCode = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false, defaultValue: ""),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    DeletedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AuditLog", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AutomatedRemediationRun",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    AccessRemediationTaskId = table.Column<long>(type: "bigint", nullable: false),
                    ConnectorId = table.Column<long>(type: "bigint", nullable: true),
                    IsDryRun = table.Column<bool>(type: "bit", nullable: false),
                    Operation = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    RequestPayloadJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    RequestedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ExecutedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ResultJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ErrorMessage = table.Column<string>(type: "nvarchar(max)", nullable: false),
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
                    table.PrimaryKey("PK_AutomatedRemediationRun", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CertificationEvidencePackageItem",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CertificationEvidencePackageId = table.Column<long>(type: "bigint", nullable: false),
                    EvidenceType = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    SourceEntityId = table.Column<long>(type: "bigint", nullable: true),
                    Name = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    EvidenceJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ContentHash = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    DeletedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CertificationEvidencePackageItem", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CertificationItem",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CertificationCampaignId = table.Column<long>(type: "bigint", nullable: false),
                    CertificationCampaignRunId = table.Column<long>(type: "bigint", nullable: false),
                    SequenceNumber = table.Column<int>(type: "int", nullable: false),
                    PersonId = table.Column<long>(type: "bigint", nullable: true),
                    AccountId = table.Column<long>(type: "bigint", nullable: true),
                    TechnicalPlatformId = table.Column<long>(type: "bigint", nullable: true),
                    BusinessApplicationId = table.Column<long>(type: "bigint", nullable: true),
                    TechnicalRoleId = table.Column<long>(type: "bigint", nullable: true),
                    TechnicalPermissionId = table.Column<long>(type: "bigint", nullable: true),
                    AccessKind = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CanonicalAccessKey = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    AccessCode = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    AccessDisplayName = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    AccessComparisonResult = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    IsExpectedAccess = table.Column<bool>(type: "bit", nullable: false),
                    IsObservedAccess = table.Column<bool>(type: "bit", nullable: false),
                    ExpectedAccessSourcesJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ObservedAccessSourcesJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    AccessEvaluationEvidenceJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    FulfillmentTargetSnapshotJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    EffectiveCapabilitiesSnapshotJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    TechnicalRoleResolutionSnapshotJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    EvaluationExplanation = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    EvaluatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    EvaluationVersion = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Criticality = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    EvidencePackageItemReference = table.Column<string>(type: "nvarchar(max)", nullable: false),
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
                    table.PrimaryKey("PK_CertificationItem", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Company",
                schema: "sataxis",
                columns: table => new
                {
                    CreationPending = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Code = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    LegalName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    TaxId = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Description = table.Column<string>(type: "nvarchar(max)", nullable: false),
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
                    table.PrimaryKey("PK_Company", x => x.Id);
                });

            migrationBuilder.InsertData(
                schema: "sataxis",
                table: "Company",
                columns: new[] { "PublicId", "Code", "Name", "LegalName", "TaxId", "Description" },
                values: new object[]
                {
                    DefaultCompanyDefinition.PublicId,
                    DefaultCompanyDefinition.Code,
                    DefaultCompanyDefinition.Name,
                    DefaultCompanyDefinition.LegalName,
                    DefaultCompanyDefinition.TaxId,
                    DefaultCompanyDefinition.Description
                });

            migrationBuilder.CreateTable(
                name: "TechnicalConnection",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Code = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(180)", maxLength: 180, nullable: false),
                    Type = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    TechnicalPlatformId = table.Column<long>(type: "bigint", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    ConfigurationJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Description = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CreationPending = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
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
                    table.PrimaryKey("PK_TechnicalConnection", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Connector",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Code = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(180)", maxLength: 180, nullable: false),
                    TechnicalConnectionId = table.Column<long>(type: "bigint", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    ReadOnlyMode = table.Column<bool>(type: "bit", nullable: false),
                    SupportsRemediation = table.Column<bool>(type: "bit", nullable: false),
                    OperationalConfigurationJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Description = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CreationPending = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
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
                    table.PrimaryKey("PK_Connector", x => x.Id);
                    table.UniqueConstraint("AK_Connector_Id_TechnicalConnectionId", x => new { x.Id, x.TechnicalConnectionId });
                });

            migrationBuilder.CreateTable(
                name: "TechnicalConnectionParameter",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TechnicalConnectionId = table.Column<long>(type: "bigint", nullable: false),
                    Key = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    Value = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    IsSensitive = table.Column<bool>(type: "bit", nullable: false),
                    ValueType = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    DeletedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TechnicalConnectionParameter", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ConnectorRawSnapshot",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ConnectorRunId = table.Column<long>(type: "bigint", nullable: false),
                    SourceType = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    ContentJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Hash = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    RecordCount = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    DeletedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ConnectorRawSnapshot", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ConnectorRun",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    RunNumber = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    ConnectorId = table.Column<long>(type: "bigint", nullable: false),
                    TechnicalConnectionId = table.Column<long>(type: "bigint", nullable: false),
                    TechnicalPlatformId = table.Column<long>(type: "bigint", nullable: false),
                    TechnicalConnectionType = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    ConnectionConfigurationFingerprint = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    OperationalConfigurationFingerprint = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    TriggeredBy = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    DryRun = table.Column<bool>(type: "bit", nullable: false),
                    StartedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    FinishedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    RecordsRead = table.Column<int>(type: "int", nullable: false),
                    RecordsNormalized = table.Column<int>(type: "int", nullable: false),
                    ErrorCount = table.Column<int>(type: "int", nullable: false),
                    WarningCount = table.Column<int>(type: "int", nullable: false),
                    Summary = table.Column<string>(type: "nvarchar(max)", nullable: false),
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
                    table.PrimaryKey("PK_ConnectorRun", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ConnectorRunLog",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ConnectorRunId = table.Column<long>(type: "bigint", nullable: false),
                    Timestamp = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Level = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Message = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    DetailsJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    DeletedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ConnectorRunLog", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ConnectorSyncError",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ConnectorRunId = table.Column<long>(type: "bigint", nullable: false),
                    Code = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    Message = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    RecordReference = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    DetailsJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    DeletedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ConnectorSyncError", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ConnectorSyncWarning",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ConnectorRunId = table.Column<long>(type: "bigint", nullable: false),
                    Code = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    Message = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    RecordReference = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    DetailsJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    DeletedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ConnectorSyncWarning", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "DetectedAccount",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ConnectorRunId = table.Column<long>(type: "bigint", nullable: false),
                    AccountId = table.Column<long>(type: "bigint", nullable: true),
                    PersonId = table.Column<long>(type: "bigint", nullable: true),
                    ExternalId = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Username = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    Domain = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    IsPrivileged = table.Column<bool>(type: "bit", nullable: false),
                    LastLoginAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    RawJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    DeletedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DetectedAccount", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "DetectedIdentity",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ConnectorRunId = table.Column<long>(type: "bigint", nullable: false),
                    PersonId = table.Column<long>(type: "bigint", nullable: true),
                    ExternalId = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    EmployeeNumber = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    DisplayName = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Email = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    RawJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    DeletedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DetectedIdentity", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "DetectedTechnicalAccess",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ConnectorRunId = table.Column<long>(type: "bigint", nullable: false),
                    PersonId = table.Column<long>(type: "bigint", nullable: true),
                    AccountId = table.Column<long>(type: "bigint", nullable: true),
                    TechnicalPlatformId = table.Column<long>(type: "bigint", nullable: true),
                    BusinessApplicationId = table.Column<long>(type: "bigint", nullable: true),
                    TechnicalRoleId = table.Column<long>(type: "bigint", nullable: true),
                    TechnicalPermissionId = table.Column<long>(type: "bigint", nullable: true),
                    ExternalTechnicalAccessId = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    TechnicalAccessCode = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    TechnicalAccessName = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Source = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    RawJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    DeletedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DetectedTechnicalAccess", x => x.Id);
                    table.CheckConstraint("CK_DetectedTechnicalAccess_SingleTarget", "[TechnicalRoleId] IS NULL OR [TechnicalPermissionId] IS NULL");
                });

            migrationBuilder.CreateTable(
                name: "ExecutionQueueItem",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    QueueName = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    JobType = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    OperationType = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    OperationVersion = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Priority = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    PriorityWeight = table.Column<int>(type: "int", nullable: false),
                    PayloadJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ChangeReferenceNamesJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ResourceKeysJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    RequestedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    RequestSource = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    EntityType = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    EntityId = table.Column<long>(type: "bigint", nullable: true),
                    EntitySequence = table.Column<long>(type: "bigint", nullable: true),
                    PredecessorExecutionQueueItemId = table.Column<long>(type: "bigint", nullable: true),
                    BaseSnapshotHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    ParentExecutionQueueItemId = table.Column<long>(type: "bigint", nullable: true),
                    CorrelationId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    AvailableAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    StartedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    FinishedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    LockedUntil = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    LockedByWorkerName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    Attempts = table.Column<int>(type: "int", nullable: false),
                    MaxAttempts = table.Column<int>(type: "int", nullable: false),
                    LastHeartbeatAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ProgressPercent = table.Column<int>(type: "int", nullable: false),
                    ProgressCurrent = table.Column<long>(type: "bigint", nullable: false),
                    ProgressTotal = table.Column<long>(type: "bigint", nullable: false),
                    ProgressMessage = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    WaitingForExecutionQueueItemId = table.Column<long>(type: "bigint", nullable: true),
                    WaitingForResource = table.Column<string>(type: "nvarchar(512)", maxLength: 512, nullable: false),
                    WaitingReasonCode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    LastProgressAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    PauseRequested = table.Column<bool>(type: "bit", nullable: false),
                    PausedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    PauseReason = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CancelRequested = table.Column<bool>(type: "bit", nullable: false),
                    CancelRequestedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CancelReason = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ResultJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ErrorMessage = table.Column<string>(type: "nvarchar(max)", nullable: false),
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
                    table.PrimaryKey("PK_ExecutionQueueItem", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ExecutionQueueItemLog",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ExecutionQueueItemId = table.Column<long>(type: "bigint", nullable: false),
                    Timestamp = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Level = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Message = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    DetailsJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    DeletedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExecutionQueueItemLog", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "LaborRoleTechnicalPermissionRequirement",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    LaborRoleId = table.Column<long>(type: "bigint", nullable: false),
                    TechnicalPermissionId = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    DeletedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LaborRoleTechnicalPermissionRequirement", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "LaborRoleTechnicalRoleRequirement",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    LaborRoleId = table.Column<long>(type: "bigint", nullable: false),
                    TechnicalRoleId = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    DeletedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LaborRoleTechnicalRoleRequirement", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "MatrixGroup",
                schema: "sataxis",
                columns: table => new
                {
                    CreationPending = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Code = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(240)", maxLength: 240, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(max)", nullable: false, defaultValue: ""),
                    SortOrder = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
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
                    table.PrimaryKey("PK_MatrixGroup", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "MatrixImportBatch",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ImportNumber = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    MatrixGroupId = table.Column<long>(type: "bigint", nullable: false),
                    MatrixId = table.Column<long>(type: "bigint", nullable: false),
                    TemplateId = table.Column<long>(type: "bigint", nullable: true),
                    FileName = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Delimiter = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    TotalRows = table.Column<int>(type: "int", nullable: false),
                    ValidRows = table.Column<int>(type: "int", nullable: false),
                    ErrorRows = table.Column<int>(type: "int", nullable: false),
                    WarningRows = table.Column<int>(type: "int", nullable: false),
                    CreatedVersionId = table.Column<long>(type: "bigint", nullable: true),
                    CommittedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Summary = table.Column<string>(type: "nvarchar(max)", nullable: false),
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
                    table.PrimaryKey("PK_MatrixImportBatch", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MatrixImportBatch_MatrixGroup_MatrixGroupId",
                        column: x => x.MatrixGroupId,
                        principalSchema: "sataxis",
                        principalTable: "MatrixGroup",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.NoAction);
                });

            migrationBuilder.CreateTable(
                name: "MatrixImportChange",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    BatchId = table.Column<long>(type: "bigint", nullable: false),
                    SecurityMatrixId = table.Column<long>(type: "bigint", nullable: false),
                    PreviousVersionId = table.Column<long>(type: "bigint", nullable: true),
                    NewVersionId = table.Column<long>(type: "bigint", nullable: false),
                    BusinessKey = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    NewValuesJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    DeletedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MatrixImportChange", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "MatrixImportCommit",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    BatchId = table.Column<long>(type: "bigint", nullable: false),
                    SecurityMatrixId = table.Column<long>(type: "bigint", nullable: false),
                    SecurityMatrixVersionId = table.Column<long>(type: "bigint", nullable: false),
                    RowsCommitted = table.Column<int>(type: "int", nullable: false),
                    ChangeSummary = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    DeletedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MatrixImportCommit", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "MatrixImportFile",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    BatchId = table.Column<long>(type: "bigint", nullable: false),
                    FileName = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ContentType = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    SizeBytes = table.Column<long>(type: "bigint", nullable: false),
                    Sha256 = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ContentBase64 = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    UploadedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    DeletedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MatrixImportFile", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MatrixImportFile_MatrixImportBatch_BatchId",
                        column: x => x.BatchId,
                        principalSchema: "sataxis",
                        principalTable: "MatrixImportBatch",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.NoAction);
                });

            migrationBuilder.CreateTable(
                name: "MatrixImportRow",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    BatchId = table.Column<long>(type: "bigint", nullable: false),
                    RowNumber = table.Column<int>(type: "int", nullable: false),
                    RawJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    DeletedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MatrixImportRow", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "MatrixImportWarning",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    BatchId = table.Column<long>(type: "bigint", nullable: false),
                    Code = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    Message = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    DeletedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MatrixImportWarning", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "MatrixTemplate",
                schema: "sataxis",
                columns: table => new
                {
                    CreationPending = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Code = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    MatrixType = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    TechnicalPlatformId = table.Column<long>(type: "bigint", nullable: true),
                    BusinessApplicationId = table.Column<long>(type: "bigint", nullable: true),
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
                    table.PrimaryKey("PK_MatrixTemplate", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "MatrixTemplateField",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    MatrixTemplateId = table.Column<long>(type: "bigint", nullable: false),
                    InternalName = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    DisplayName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    FieldType = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    IsRequired = table.Column<bool>(type: "bit", nullable: false),
                    SortOrder = table.Column<int>(type: "int", nullable: false),
                    Description = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    DeletedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MatrixTemplateField", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Notification",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Channel = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    RecipientSysUserId = table.Column<long>(type: "bigint", nullable: true),
                    Subject = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Body = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    SentAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    SourceEntityType = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    SourceEntityId = table.Column<long>(type: "bigint", nullable: true),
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
                    table.PrimaryKey("PK_Notification", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PlatformAccessChangeEvidence",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ExecutionQueueItemId = table.Column<long>(type: "bigint", nullable: true),
                    AccessRemediationTaskId = table.Column<long>(type: "bigint", nullable: true),
                    ConnectorId = table.Column<long>(type: "bigint", nullable: true),
                    PersonId = table.Column<long>(type: "bigint", nullable: true),
                    AccountId = table.Column<long>(type: "bigint", nullable: true),
                    TechnicalRoleId = table.Column<long>(type: "bigint", nullable: true),
                    TechnicalPermissionId = table.Column<long>(type: "bigint", nullable: true),
                    Operation = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    PlatformType = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Target = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false, defaultValue: ""),
                    CommandHash = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, defaultValue: ""),
                    RequestJson = table.Column<string>(type: "nvarchar(max)", nullable: false, defaultValue: "{}"),
                    ResultJson = table.Column<string>(type: "nvarchar(max)", nullable: false, defaultValue: "{}"),
                    VerificationJson = table.Column<string>(type: "nvarchar(max)", nullable: false, defaultValue: "{}"),
                    Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false, defaultValue: "Pending"),
                    StartedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    FinishedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Error = table.Column<string>(type: "nvarchar(max)", nullable: false, defaultValue: ""),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    DeletedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlatformAccessChangeEvidence", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Position",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Code = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(180)", maxLength: 180, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Criticality = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    ResponsiblePersonId = table.Column<long>(type: "bigint", nullable: true),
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
                    table.PrimaryKey("PK_Position", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PositionLaborRole",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    PositionId = table.Column<long>(type: "bigint", nullable: false),
                    LaborRoleId = table.Column<long>(type: "bigint", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false, defaultValue: "Active"),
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
                    table.PrimaryKey("PK_PositionLaborRole", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ReportDefinition",
                schema: "sataxis",
                columns: table => new
                {
                    CreationPending = table.Column<bool>(type: "bit", nullable: false),
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Code = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Category = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    DefaultFormat = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    QueryType = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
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
                    table.PrimaryKey("PK_ReportDefinition", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ReportRun",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    RunNumber = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    ReportDefinitionId = table.Column<long>(type: "bigint", nullable: true),
                    CertificationRunPublicId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ExportRequestId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ExportQueueItemPublicId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ExportRequestedBySysUserPublicId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    IncludesRestrictedSections = table.Column<bool>(type: "bit", nullable: false),
                    PdfSnapshotJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ReportCode = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false),
                    Format = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    RequestedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CompletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DateFrom = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DateTo = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    FiltersJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Content = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ContentType = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    Error = table.Column<string>(type: "nvarchar(max)", nullable: false),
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
                    table.PrimaryKey("PK_ReportRun", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ScheduledJob",
                schema: "sataxis",
                columns: table => new
                {
                    CreationPending = table.Column<bool>(type: "bit", nullable: false),
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Code = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    JobType = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    ScheduleType = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    CronExpression = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ParametersJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    IsEnabled = table.Column<bool>(type: "bit", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    LastRunAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    NextRunAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    LastResultMessage = table.Column<string>(type: "nvarchar(max)", nullable: false),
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
                    table.PrimaryKey("PK_ScheduledJob", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ScheduledJobRun",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ScheduledJobId = table.Column<long>(type: "bigint", nullable: false),
                    StartedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    FinishedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Status = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    ResultMessage = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    DetailsJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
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
                    table.PrimaryKey("PK_ScheduledJobRun", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ScheduledJobRun_ScheduledJob_ScheduledJobId",
                        column: x => x.ScheduledJobId,
                        principalSchema: "sataxis",
                        principalTable: "ScheduledJob",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.NoAction);
                });

            migrationBuilder.CreateTable(
                name: "SecurityMatrixApproval",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SecurityMatrixId = table.Column<long>(type: "bigint", nullable: false),
                    SecurityMatrixVersionId = table.Column<long>(type: "bigint", nullable: false),
                    ApproverSysUserId = table.Column<long>(type: "bigint", nullable: false),
                    Decision = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Comment = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    DecidedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    DeletedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SecurityMatrixApproval", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SecurityMatrixRow",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SecurityMatrixVersionId = table.Column<long>(type: "bigint", nullable: false),
                    RowNumber = table.Column<int>(type: "int", nullable: false),
                    PersonId = table.Column<long>(type: "bigint", nullable: true),
                    AccountId = table.Column<long>(type: "bigint", nullable: true),
                    TechnicalPlatformId = table.Column<long>(type: "bigint", nullable: true),
                    BusinessApplicationId = table.Column<long>(type: "bigint", nullable: true),
                    OrganizationUnitId = table.Column<long>(type: "bigint", nullable: true),
                    PositionId = table.Column<long>(type: "bigint", nullable: true),
                    TechnicalAccessResourceId = table.Column<long>(type: "bigint", nullable: true),
                    TechnicalRoleId = table.Column<long>(type: "bigint", nullable: true),
                    TechnicalPermissionId = table.Column<long>(type: "bigint", nullable: true),
                    ExpectedAccessType = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    ValidFrom = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ValidTo = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    SourceFile = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    SourceSheet = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    MatrixPattern = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    DynamicValuesJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    DeletedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SecurityMatrixRow", x => x.Id);
                    table.CheckConstraint("CK_SecurityMatrixRow_SingleTechnicalTarget", "[TechnicalRoleId] IS NULL OR [TechnicalPermissionId] IS NULL");
                });

            migrationBuilder.CreateTable(
                name: "SoDRule",
                schema: "sataxis",
                columns: table => new
                {
                    CreationPending = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Code = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    TechnicalPlatformId = table.Column<long>(type: "bigint", nullable: true),
                    BusinessApplicationId = table.Column<long>(type: "bigint", nullable: true),
                    FirstTechnicalRoleId = table.Column<long>(type: "bigint", nullable: true),
                    SecondTechnicalRoleId = table.Column<long>(type: "bigint", nullable: true),
                    FirstTechnicalPermissionId = table.Column<long>(type: "bigint", nullable: true),
                    SecondTechnicalPermissionId = table.Column<long>(type: "bigint", nullable: true),
                    IncompatibilityType = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    DefinitionSource = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    SuggestedBySecurityMatrixVersionId = table.Column<long>(type: "bigint", nullable: true),
                    Severity = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    RequiresAccessException = table.Column<bool>(type: "bit", nullable: false),
                    ValidFrom = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ValidTo = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Status = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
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
                    table.PrimaryKey("PK_SoDRule", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SoDViolation",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SoDRuleId = table.Column<long>(type: "bigint", nullable: false),
                    PersonId = table.Column<long>(type: "bigint", nullable: true),
                    AccountId = table.Column<long>(type: "bigint", nullable: true),
                    TechnicalPlatformId = table.Column<long>(type: "bigint", nullable: true),
                    BusinessApplicationId = table.Column<long>(type: "bigint", nullable: true),
                    Status = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Severity = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    Details = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    AccessDeviationId = table.Column<long>(type: "bigint", nullable: true),
                    DetectedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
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
                    table.PrimaryKey("PK_SoDViolation", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SysGroup",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CreationPending = table.Column<bool>(type: "bit", nullable: false),
                    Code = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    GroupSource = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    ExternalAccountName = table.Column<string>(type: "nvarchar(512)", maxLength: 512, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false, defaultValue: true),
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
                    table.PrimaryKey("PK_SysGroup", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SysGroupRole",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SysGroupId = table.Column<long>(type: "bigint", nullable: false),
                    SysRoleId = table.Column<long>(type: "bigint", nullable: false),
                    IsSystemAssignment = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    DeletedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SysGroupRole", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SysRole",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CreationPending = table.Column<bool>(type: "bit", nullable: false),
                    Code = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    SysMenuPermissionsJson = table.Column<string>(type: "nvarchar(max)", nullable: false, defaultValue: "{}"),
                    IsSystemRole = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false, defaultValue: true),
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
                    table.PrimaryKey("PK_SysRole", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SystemParameter",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Key = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    Value = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ValueType = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, defaultValue: "String"),
                    IsSensitive = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    Description = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Group = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, defaultValue: "General"),
                    IsEditable = table.Column<bool>(type: "bit", nullable: false, defaultValue: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    DeletedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SystemParameter", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SysUserGroup",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SysUserId = table.Column<long>(type: "bigint", nullable: false),
                    SysGroupId = table.Column<long>(type: "bigint", nullable: false),
                    Source = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, defaultValue: "Internal"),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    DeletedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SysUserGroup", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SysUserRole",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SysUserId = table.Column<long>(type: "bigint", nullable: false),
                    SysRoleId = table.Column<long>(type: "bigint", nullable: false),
                    IsSystemAssignment = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    DeletedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SysUserRole", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "TechnicalAccessResource",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Code = table.Column<string>(type: "nvarchar(450)", nullable: false),

                    TechnicalConnectionId = table.Column<long>(type: "bigint", nullable: false),
                    BusinessApplicationId = table.Column<long>(type: "bigint", nullable: true),
                    ParentTechnicalAccessResourceId = table.Column<long>(type: "bigint", nullable: true),
                    ResourceType = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    ExternalReference = table.Column<string>(type: "nvarchar(512)", maxLength: 512, nullable: false),
                    ExternalReferenceType = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    ExternalScope = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    ResourcePath = table.Column<string>(type: "nvarchar(2048)", maxLength: 2048, nullable: true),
                    ResolvedExternalReference = table.Column<string>(type: "nvarchar(512)", maxLength: 512, nullable: false),
                    ResolvedExternalReferenceType = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    ResolvedResourcePath = table.Column<string>(type: "nvarchar(2048)", maxLength: 2048, nullable: true),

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
                    table.PrimaryKey("PK_TechnicalAccessResource", x => x.Id);
                    table.CheckConstraint("CK_TechnicalAccessResource_ResourceType", "[ResourceType] COLLATE Latin1_General_100_BIN2 IN (N'Function', N'Screen', N'Transaction', N'Menu', N'Folder', N'License', N'Object', N'PlatformRole', N'ActiveDirectoryGroup')");
                });

            migrationBuilder.CreateTable(
                name: "WorkerControlCommand",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CommandType = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    RequestedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    RequestedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    AcknowledgedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CompletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    TargetWorkerName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ResultMessage = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ErrorMessage = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    DetailsJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    DeletedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkerControlCommand", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "WorkerNode",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    WorkerName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    MachineName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    ServiceVersion = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    ConfiguredThreads = table.Column<int>(type: "int", nullable: false),
                    ActiveThreads = table.Column<int>(type: "int", nullable: false),
                    ConfigVersion = table.Column<long>(type: "bigint", nullable: false),
                    LastHeartbeatAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    StartedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    DetailsJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    DeletedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkerNode", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CertificationItemAnnotation",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CertificationItemId = table.Column<long>(type: "bigint", nullable: false),
                    AnnotationNumber = table.Column<int>(type: "int", nullable: false),
                    Comment = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    FileName = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    ContentType = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    FileSize = table.Column<long>(type: "bigint", nullable: false),
                    ContentHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    FileContent = table.Column<byte[]>(type: "varbinary(max)", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    DeletedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CertificationItemAnnotation", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CertificationItemAnnotation_CertificationItem",
                        column: x => x.CertificationItemId,
                        principalSchema: "sataxis",
                        principalTable: "CertificationItem",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "CostCenter",
                schema: "sataxis",
                columns: table => new
                {
                    CreationPending = table.Column<bool>(type: "bit", nullable: false),
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Code = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false),
                    CompanyId = table.Column<long>(type: "bigint", nullable: true),
                    Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false, defaultValue: "Active"),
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
                    table.PrimaryKey("PK_CostCenter", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CostCenter_Company_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "sataxis",
                        principalTable: "Company",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "OrganizationUnitType",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CompanyId = table.Column<long>(type: "bigint", nullable: true),
                    Code = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false, defaultValue: ""),
                    Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false, defaultValue: "Active"),
                    CreationPending = table.Column<bool>(type: "bit", nullable: false),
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
                    table.PrimaryKey("PK_OrganizationUnitType", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OrganizationUnitType_Company_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "sataxis",
                        principalTable: "Company",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "ConnectorOperationConfiguration",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ConnectorId = table.Column<long>(type: "bigint", nullable: false),
                    OperationType = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    ExecutionMode = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    CommandTemplate = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    TimeoutSeconds = table.Column<int>(type: "int", nullable: false),
                    MaxRetries = table.Column<int>(type: "int", nullable: false),
                    IdempotencyMode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    DeletedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ConnectorOperationConfiguration", x => x.Id);
                    table.CheckConstraint("CK_ConnectorOperationConfiguration_MaxRetries", "[MaxRetries] >= 0 AND [MaxRetries] <= 10");
                    table.CheckConstraint("CK_ConnectorOperationConfiguration_TimeoutSeconds", "[TimeoutSeconds] >= 5 AND [TimeoutSeconds] <= 3600");
                    table.ForeignKey(
                        name: "FK_ConnectorOperationConfiguration_Connector_ConnectorId",
                        column: x => x.ConnectorId,
                        principalSchema: "sataxis",
                        principalTable: "Connector",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "AccessChangeEntitySnapshot",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ExecutionQueueItemId = table.Column<long>(type: "bigint", nullable: false),
                    EntityType = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    EntityId = table.Column<long>(type: "bigint", nullable: false),
                    BeforeJson = table.Column<string>(type: "nvarchar(max)", nullable: false, defaultValue: "{}"),
                    AfterJson = table.Column<string>(type: "nvarchar(max)", nullable: false, defaultValue: "{}"),
                    ReversalJson = table.Column<string>(type: "nvarchar(max)", nullable: false, defaultValue: "{}"),
                    ChangeReferenceNamesJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    BaseSnapshotHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, defaultValue: ""),
                    EffectiveSnapshotHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, defaultValue: ""),
                    Revision = table.Column<int>(type: "int", nullable: false),
                    RebasedFromExecutionQueueItemId = table.Column<long>(type: "bigint", nullable: true),
                    Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false, defaultValue: "PendingApproval"),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    ApplicationCheckpointJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    AppliedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    RevertedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AccessChangeEntitySnapshot", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AccessChangeEntitySnapshot_ExecutionQueueItem",
                        column: x => x.ExecutionQueueItemId,
                        principalSchema: "sataxis",
                        principalTable: "ExecutionQueueItem",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_AccessChangeEntitySnapshot_RebasedFromExecutionQueueItem",
                        column: x => x.RebasedFromExecutionQueueItemId,
                        principalSchema: "sataxis",
                        principalTable: "ExecutionQueueItem",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "ExecutionQueueItemResource",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ExecutionQueueItemId = table.Column<long>(type: "bigint", nullable: false),
                    ResourceKey = table.Column<string>(type: "nvarchar(512)", maxLength: 512, nullable: false),
                    ResourceSequence = table.Column<long>(type: "bigint", nullable: false),
                    AccessMode = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    IsPrimary = table.Column<bool>(type: "bit", nullable: false),
                    SafeDescription = table.Column<string>(type: "nvarchar(512)", maxLength: 512, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    DeletedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExecutionQueueItemResource", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ExecutionQueueItemResource_ExecutionQueueItem_ExecutionQueueItemId",
                        column: x => x.ExecutionQueueItemId,
                        principalSchema: "sataxis",
                        principalTable: "ExecutionQueueItem",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "Person",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CreationPending = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    EmployeeNumber = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    FirstName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    LastName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    Email = table.Column<string>(type: "nvarchar(320)", maxLength: 320, nullable: false),
                    DocumentNumber = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    EmploymentType = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    EmploymentStatus = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    HireDate = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    TerminationDate = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CompanyId = table.Column<long>(type: "bigint", nullable: true),
                    CostCenterId = table.Column<long>(type: "bigint", nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(max)", nullable: false),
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
                    table.PrimaryKey("PK_Person", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Person_Company_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "sataxis",
                        principalTable: "Company",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Person_CostCenter_CostCenterId",
                        column: x => x.CostCenterId,
                        principalSchema: "sataxis",
                        principalTable: "CostCenter",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "Account",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    PersonId = table.Column<long>(type: "bigint", nullable: true),
                    IsMainAccount = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    IdentityRevision = table.Column<Guid>(type: "uniqueidentifier", nullable: false, defaultValueSql: "NEWID()"),
                    TechnicalPlatformId = table.Column<long>(type: "bigint", nullable: false),
                    Username = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false),
                    NormalizedUsername = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false),
                    Domain = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    AccountType = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    LastLoginAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedOnPlatformAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    IsPrivileged = table.Column<bool>(type: "bit", nullable: false),
                    Source = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Notes = table.Column<string>(type: "nvarchar(max)", nullable: false),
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
                    table.PrimaryKey("PK_Account", x => x.Id);
                    table.CheckConstraint("CK_Account_MainPerson", "[IsMainAccount] = 0 OR ([PersonId] IS NOT NULL AND [AccountType] = N'Named')");
                });

            migrationBuilder.CreateTable(
                name: "AgileChapter",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Code = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(180)", maxLength: 180, nullable: false),
                    ChapterLeadPersonId = table.Column<long>(type: "bigint", nullable: true),
                    ChapterLeadDisplayName = table.Column<string>(type: "nvarchar(220)", maxLength: 220, nullable: true),
                    Description = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false, defaultValue: "Activo"),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSDATETIMEOFFSET()"),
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
                    table.PrimaryKey("PK_AgileChapter", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AgileChapter_Lead",
                        column: x => x.ChapterLeadPersonId,
                        principalSchema: "sataxis",
                        principalTable: "Person",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "AgileGuild",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Code = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(180)", maxLength: 180, nullable: false),
                    CommunityLeadPersonId = table.Column<long>(type: "bigint", nullable: true),
                    CommunityLeadDisplayName = table.Column<string>(type: "nvarchar(220)", maxLength: 220, nullable: true),
                    Description = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false, defaultValue: "Activo"),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSDATETIMEOFFSET()"),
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
                    table.PrimaryKey("PK_AgileGuild", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AgileGuild_Lead",
                        column: x => x.CommunityLeadPersonId,
                        principalSchema: "sataxis",
                        principalTable: "Person",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "BusinessApplication",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CreationPending = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    Code = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(180)", maxLength: 180, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Criticality = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    FunctionalOwnerPersonId = table.Column<long>(type: "bigint", nullable: true),
                    TechnicalOwnerPersonId = table.Column<long>(type: "bigint", nullable: true),
                    Status = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    CertificationFrequency = table.Column<string>(type: "nvarchar(max)", nullable: false),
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
                    table.PrimaryKey("PK_BusinessApplication", x => x.Id);
                    table.ForeignKey(
                        name: "FK_BusinessApplication_FunctionalOwnerPerson",
                        column: x => x.FunctionalOwnerPersonId,
                        principalSchema: "sataxis",
                        principalTable: "Person",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_BusinessApplication_TechnicalOwnerPerson",
                        column: x => x.TechnicalOwnerPersonId,
                        principalSchema: "sataxis",
                        principalTable: "Person",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "CertificationCampaign",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Code = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    CreationRequestId = table.Column<Guid>(type: "uniqueidentifier", nullable: false, defaultValueSql: "NEWID()"),
                    Name = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Type = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    ScopeJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    StartDate = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    EndDate = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Schedule = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    RecurrenceFrequency = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    RecurrenceWeekDay = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    RecurrenceDayMode = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    RecurrenceDayOfMonth = table.Column<int>(type: "int", nullable: true),
                    RecurrenceWeekOrdinal = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    RecurrenceMonthInterval = table.Column<int>(type: "int", nullable: false, defaultValue: 1),
                    RecurrenceMonth = table.Column<int>(type: "int", nullable: true),
                    RecurrenceStartLocal = table.Column<DateTime>(type: "datetime2", nullable: true),
                    RecurrenceEndLocalDate = table.Column<DateTime>(type: "datetime2", nullable: true),
                    RecurrenceMaxOccurrences = table.Column<int>(type: "int", nullable: true),
                    RecurrenceRevision = table.Column<int>(type: "int", nullable: false),
                    RecurrenceGeneratedOccurrences = table.Column<int>(type: "int", nullable: false),
                    RecurrenceStatus = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    NextOccurrenceAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CompanyId = table.Column<long>(type: "bigint", nullable: true),
                    OwnerPersonId = table.Column<long>(type: "bigint", nullable: true),
                    SourceCertificationCampaignId = table.Column<long>(type: "bigint", nullable: true),
                    VersionNumber = table.Column<int>(type: "int", nullable: false, defaultValue: 1),
                    LastExecutedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    LastExecutionStatus = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    LastExecutionSummaryJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    EvaluationVersion = table.Column<string>(type: "nvarchar(max)", nullable: false),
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
                    table.PrimaryKey("PK_CertificationCampaign", x => x.Id);
                    table.CheckConstraint("CK_CertificationCampaign_Status", "[Status] COLLATE Latin1_General_100_BIN2 IN (N'Draft',N'Scheduled',N'Running',N'Paused',N'PendingVerification',N'Completed',N'Cancelled',N'Failed')");
                    table.ForeignKey(
                        name: "FK_CertificationCampaign_Company",
                        column: x => x.CompanyId,
                        principalSchema: "sataxis",
                        principalTable: "Company",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_CertificationCampaign_OwnerPerson",
                        column: x => x.OwnerPersonId,
                        principalSchema: "sataxis",
                        principalTable: "Person",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_CertificationCampaign_SourceCampaign",
                        column: x => x.SourceCertificationCampaignId,
                        principalSchema: "sataxis",
                        principalTable: "CertificationCampaign",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "LaborRole",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Code = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    Description = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Criticality = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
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
                    table.PrimaryKey("PK_LaborRole", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "OrganizationUnit",
                schema: "sataxis",
                columns: table => new
                {
                    CreationPending = table.Column<bool>(type: "bit", nullable: false),
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Code = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(220)", maxLength: 220, nullable: false),
                    OrganizationUnitTypeId = table.Column<long>(type: "bigint", nullable: false),
                    ParentOrganizationUnitId = table.Column<long>(type: "bigint", nullable: true),
                    CompanyId = table.Column<long>(type: "bigint", nullable: true),
                    ResponsiblePersonId = table.Column<long>(type: "bigint", nullable: true),
                    Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false, defaultValue: "Active"),
                    Description = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false, defaultValue: ""),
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
                    table.PrimaryKey("PK_OrganizationUnit", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OrganizationUnit_Company_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "sataxis",
                        principalTable: "Company",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_OrganizationUnit_OrganizationUnitType_OrganizationUnitTypeId",
                        column: x => x.OrganizationUnitTypeId,
                        principalSchema: "sataxis",
                        principalTable: "OrganizationUnitType",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_OrganizationUnit_OrganizationUnit_ParentOrganizationUnitId",
                        column: x => x.ParentOrganizationUnitId,
                        principalSchema: "sataxis",
                        principalTable: "OrganizationUnit",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_OrganizationUnit_Person_ResponsiblePersonId",
                        column: x => x.ResponsiblePersonId,
                        principalSchema: "sataxis",
                        principalTable: "Person",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "SecurityMatrix",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    MatrixGroupId = table.Column<long>(type: "bigint", nullable: false),
                    Code = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    MatrixType = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    TechnicalPlatformId = table.Column<long>(type: "bigint", nullable: true),
                    BusinessApplicationId = table.Column<long>(type: "bigint", nullable: true),
                    OrganizationUnitId = table.Column<long>(type: "bigint", nullable: true),
                    OwnerPersonId = table.Column<long>(type: "bigint", nullable: true),
                    CurrentVersionId = table.Column<long>(type: "bigint", nullable: true),
                    PublishedVersionId = table.Column<long>(type: "bigint", nullable: true),
                    EffectiveFrom = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    EffectiveTo = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    IsBaseline = table.Column<bool>(type: "bit", nullable: false),
                    Notes = table.Column<string>(type: "nvarchar(max)", nullable: false),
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
                    table.PrimaryKey("PK_SecurityMatrix", x => x.Id);
                    table.UniqueConstraint("AK_SecurityMatrix_Id_MatrixGroupId", x => new { x.Id, x.MatrixGroupId });
                    table.CheckConstraint("CK_SecurityMatrix_Status", "[Status] COLLATE Latin1_General_100_BIN2 IN (N'Draft',N'Loaded',N'PendingApproval',N'Approved',N'Published',N'Rejected',N'Obsolete')");
                    table.ForeignKey(
                        name: "FK_SecurityMatrix_MatrixGroup_MatrixGroupId",
                        column: x => x.MatrixGroupId,
                        principalSchema: "sataxis",
                        principalTable: "MatrixGroup",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.NoAction);
                    table.ForeignKey(
                        name: "FK_SecurityMatrix_OwnerPerson",
                        column: x => x.OwnerPersonId,
                        principalSchema: "sataxis",
                        principalTable: "Person",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "SysUser",
                schema: "sataxis",
                columns: table => new
                {
                    CreationPending = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Username = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    Email = table.Column<string>(type: "nvarchar(320)", maxLength: 320, nullable: false),
                    DisplayName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    PasswordHash = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    PasswordMetadata = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    UserType = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, defaultValue: "Internal"),
                    AuthenticationSource = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, defaultValue: "Internal"),
                    ExternalObjectId = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false, defaultValue: ""),
                    ExternalDistinguishedName = table.Column<string>(type: "nvarchar(1024)", maxLength: 1024, nullable: false, defaultValue: ""),
                    ExternalSecurityIdentifier = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false, defaultValue: ""),
                    AllowLocalPasswordFallback = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false, defaultValue: true),
                    LastLoginAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    LastDirectorySyncAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    MustChangePassword = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    FailedLoginAttempts = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    LockedUntil = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    PersonId = table.Column<long>(type: "bigint", nullable: true),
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
                    table.PrimaryKey("PK_SysUser", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SysUser_Person",
                        column: x => x.PersonId,
                        principalSchema: "sataxis",
                        principalTable: "Person",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "TechnicalPlatform",
                schema: "sataxis",
                columns: table => new
                {
                    CreationPending = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Code = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(180)", maxLength: 180, nullable: false),
                    Type = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Criticality = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    TechnicalOwnerPersonId = table.Column<long>(type: "bigint", nullable: true),
                    FunctionalOwnerPersonId = table.Column<long>(type: "bigint", nullable: true),
                    SecurityOwnerPersonId = table.Column<long>(type: "bigint", nullable: true),
                    Environment = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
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
                    table.PrimaryKey("PK_TechnicalPlatform", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TechnicalPlatform_FunctionalOwnerPerson",
                        column: x => x.FunctionalOwnerPersonId,
                        principalSchema: "sataxis",
                        principalTable: "Person",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_TechnicalPlatform_SecurityOwnerPerson",
                        column: x => x.SecurityOwnerPersonId,
                        principalSchema: "sataxis",
                        principalTable: "Person",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_TechnicalPlatform_TechnicalOwnerPerson",
                        column: x => x.TechnicalOwnerPersonId,
                        principalSchema: "sataxis",
                        principalTable: "Person",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "AccountTechnicalConnection",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    AccountId = table.Column<long>(type: "bigint", nullable: false),
                    ConnectorId = table.Column<long>(type: "bigint", nullable: false),
                    TechnicalConnectionId = table.Column<long>(type: "bigint", nullable: false),
                    ExternalAccountId = table.Column<string>(type: "nvarchar(512)", maxLength: 512, nullable: true, collation: "Latin1_General_100_BIN2"),
                    ExternalAccountIdType = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    ExternalScope = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    ObservedAccountName = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    ObservedStatus = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    ResolutionStatus = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Source = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    DiscoveredAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    LastReconciledAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    LastOperationStatus = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    ResolutionEvidenceJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    DeletedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AccountTechnicalConnection", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AccountTechnicalConnection_Connector",
                        columns: x => new { x.ConnectorId, x.TechnicalConnectionId },
                        principalSchema: "sataxis",
                        principalTable: "Connector",
                        principalColumns: new[] { "Id", "TechnicalConnectionId" });
                    table.ForeignKey(
                        name: "FK_AccountTechnicalConnection_Account",
                        column: x => x.AccountId,
                        principalSchema: "sataxis",
                        principalTable: "Account",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_AccountTechnicalConnection_TechnicalConnection",
                        column: x => x.TechnicalConnectionId,
                        principalSchema: "sataxis",
                        principalTable: "TechnicalConnection",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "BusinessApplicationConnector",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    BusinessApplicationId = table.Column<long>(type: "bigint", nullable: false),
                    ConnectorId = table.Column<long>(type: "bigint", nullable: false),
                    ExternalApplicationIdentifier = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false, collation: "Latin1_General_100_BIN2"),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    DeletedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BusinessApplicationConnector", x => x.Id);
                    table.ForeignKey(
                        name: "FK_BusinessApplicationConnector_BusinessApplication",
                        column: x => x.BusinessApplicationId,
                        principalSchema: "sataxis",
                        principalTable: "BusinessApplication",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_BusinessApplicationConnector_Connector",
                        column: x => x.ConnectorId,
                        principalSchema: "sataxis",
                        principalTable: "Connector",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "TechnicalPermission",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    AccessMechanismId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Code = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(180)", maxLength: 180, nullable: false),
                    BusinessApplicationId = table.Column<long>(type: "bigint", nullable: false),
                    ConnectorId = table.Column<long>(type: "bigint", nullable: false),
                    TechnicalAccessResourceId = table.Column<long>(type: "bigint", nullable: false),
                    AccessRight = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    Action = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Description = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Criticality = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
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
                    table.PrimaryKey("PK_TechnicalPermission", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TechnicalPermission_BusinessApplication_BusinessApplicationId",
                        column: x => x.BusinessApplicationId,
                        principalSchema: "sataxis",
                        principalTable: "BusinessApplication",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_TechnicalPermission_Connector_ConnectorId",
                        column: x => x.ConnectorId,
                        principalSchema: "sataxis",
                        principalTable: "Connector",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_TechnicalPermission_TechnicalAccessResource_TechnicalAccessResourceId",
                        column: x => x.TechnicalAccessResourceId,
                        principalSchema: "sataxis",
                        principalTable: "TechnicalAccessResource",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "AgileTribe",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Code = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    TribeOwnerPersonId = table.Column<long>(type: "bigint", nullable: true),
                    TribeOwnerDisplayName = table.Column<string>(type: "nvarchar(220)", maxLength: 220, nullable: true),
                    SponsorOrganizationUnitId = table.Column<long>(type: "bigint", nullable: true),
                    SponsorOrganizationUnitName = table.Column<string>(type: "nvarchar(220)", maxLength: 220, nullable: true),
                    Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false, defaultValue: "Activo"),
                    StartDate = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    EndDate = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSDATETIMEOFFSET()"),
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
                    table.PrimaryKey("PK_AgileTribe", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AgileTribe_Owner",
                        column: x => x.TribeOwnerPersonId,
                        principalSchema: "sataxis",
                        principalTable: "Person",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_AgileTribe_SponsorOrganizationUnit",
                        column: x => x.SponsorOrganizationUnitId,
                        principalSchema: "sataxis",
                        principalTable: "OrganizationUnit",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "OrganizationUnitPosition",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrganizationUnitId = table.Column<long>(type: "bigint", nullable: false),
                    PositionId = table.Column<long>(type: "bigint", nullable: false),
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
                    table.PrimaryKey("PK_OrganizationUnitPosition", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OrganizationUnitPosition_OrganizationUnit_OrganizationUnitId",
                        column: x => x.OrganizationUnitId,
                        principalSchema: "sataxis",
                        principalTable: "OrganizationUnit",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_OrganizationUnitPosition_Position_PositionId",
                        column: x => x.PositionId,
                        principalSchema: "sataxis",
                        principalTable: "Position",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "AccessPolicyException",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CertificationCampaignId = table.Column<long>(type: "bigint", nullable: true),
                    CertificationItemId = table.Column<long>(type: "bigint", nullable: true),
                    AccessDeviationId = table.Column<long>(type: "bigint", nullable: true),
                    Justification = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ApprovedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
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
                    table.PrimaryKey("PK_AccessPolicyException", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AccessPolicyException_ApprovedBySysUser",
                        column: x => x.ApprovedBySysUserId,
                        principalSchema: "sataxis",
                        principalTable: "SysUser",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_AccessPolicyException_CertificationCampaign",
                        column: x => x.CertificationCampaignId,
                        principalSchema: "sataxis",
                        principalTable: "CertificationCampaign",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.NoAction);
                    table.ForeignKey(
                        name: "FK_AccessPolicyException_CertificationItem",
                        column: x => x.CertificationItemId,
                        principalSchema: "sataxis",
                        principalTable: "CertificationItem",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.NoAction);
                });

            migrationBuilder.CreateTable(
                name: "CertificationCampaignRun",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CertificationCampaignId = table.Column<long>(type: "bigint", nullable: false),
                    ScheduledOccurrenceAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    RecurrenceRevision = table.Column<int>(type: "int", nullable: true),
                    CompanyIdSnapshot = table.Column<long>(type: "bigint", nullable: true),
                    OwnerPersonIdSnapshot = table.Column<long>(type: "bigint", nullable: true),
                    RecurrenceCronExpressionSnapshot = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    SystemTimeZoneIdSnapshot = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    RunNumber = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    TriggerSource = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    StartedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    FinishedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    VerifiedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    VerifiedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    VerificationComment = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                    TotalItems = table.Column<int>(type: "int", nullable: false),
                    EvaluatedCount = table.Column<int>(type: "int", nullable: false),
                    NotEvaluableCount = table.Column<int>(type: "int", nullable: false),
                    CompliantCount = table.Column<int>(type: "int", nullable: false),
                    MissingCount = table.Column<int>(type: "int", nullable: false),
                    ExcessCount = table.Column<int>(type: "int", nullable: false),
                    OrphanCount = table.Column<int>(type: "int", nullable: false),
                    ForbiddenCount = table.Column<int>(type: "int", nullable: false),
                    RemediationCount = table.Column<int>(type: "int", nullable: false),
                    EvidenceStatus = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    AvailableEvidenceSourceCount = table.Column<int>(type: "int", nullable: false),
                    UnavailableEvidenceSourceCount = table.Column<int>(type: "int", nullable: false),
                    EvidenceSourcesJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    RetryOfCertificationCampaignRunId = table.Column<long>(type: "bigint", nullable: true),
                    EvaluationVersion = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ScopeSnapshotJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    SummaryJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ErrorMessage = table.Column<string>(type: "nvarchar(max)", nullable: false),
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
                    table.PrimaryKey("PK_CertificationCampaignRun", x => x.Id);
                    table.UniqueConstraint("AK_CertificationCampaignRun_Id_CertificationCampaignId", x => new { x.Id, x.CertificationCampaignId });
                    table.ForeignKey(
                        name: "FK_CertificationCampaignRun_CertificationCampaign",
                        column: x => x.CertificationCampaignId,
                        principalSchema: "sataxis",
                        principalTable: "CertificationCampaign",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_CertificationCampaignRun_CertificationCampaignRun_RetryOfCertificationCampaignRunId",
                        column: x => x.RetryOfCertificationCampaignRunId,
                        principalSchema: "sataxis",
                        principalTable: "CertificationCampaignRun",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_CertificationCampaignRun_VerifiedBySysUser",
                        column: x => x.VerifiedBySysUserId,
                        principalSchema: "sataxis",
                        principalTable: "SysUser",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "SecurityMatrixVersion",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SecurityMatrixId = table.Column<long>(type: "bigint", nullable: false),
                    VersionNumber = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    CreatedFromVersionId = table.Column<long>(type: "bigint", nullable: true),
                    ChangeSummary = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    DefinitionJson = table.Column<string>(type: "nvarchar(max)", nullable: false, defaultValue: ""),
                    RowCount = table.Column<int>(type: "int", nullable: false),
                    Hash = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    SubmittedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    SubmittedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    ApprovedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ApprovedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    PublishedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    PublishedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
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
                    table.PrimaryKey("PK_SecurityMatrixVersion", x => x.Id);
                    table.UniqueConstraint("AK_SecurityMatrixVersion_Id_SecurityMatrixId", x => new { x.Id, x.SecurityMatrixId });
                    table.CheckConstraint("CK_SecurityMatrixVersion_Status", "[Status] COLLATE Latin1_General_100_BIN2 IN (N'Draft',N'Loaded',N'PendingApproval',N'Approved',N'Published',N'Rejected',N'Archived')");
                    table.ForeignKey(
                        name: "FK_SecurityMatrixVersion_ApprovedBySysUser",
                        column: x => x.ApprovedBySysUserId,
                        principalSchema: "sataxis",
                        principalTable: "SysUser",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_SecurityMatrixVersion_PublishedBySysUser",
                        column: x => x.PublishedBySysUserId,
                        principalSchema: "sataxis",
                        principalTable: "SysUser",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_SecurityMatrixVersion_SubmittedBySysUser",
                        column: x => x.SubmittedBySysUserId,
                        principalSchema: "sataxis",
                        principalTable: "SysUser",
                        principalColumn: "Id");
                });


            migrationBuilder.CreateTable(
                name: "TechnicalRole",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Action = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    AccessRight = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    AccessMechanismId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Code = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(180)", maxLength: 180, nullable: false),
                    MaterializationMode = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false, defaultValue: "LogicalContainer"),
                    DefaultTargetScope = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false, defaultValue: "ContentsOnly"),
                    BusinessApplicationId = table.Column<long>(type: "bigint", nullable: true),
                    ConnectorId = table.Column<long>(type: "bigint", nullable: true),
                    TechnicalAccessResourceId = table.Column<long>(type: "bigint", nullable: true),
                    Description = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Criticality = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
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
                    table.PrimaryKey("PK_TechnicalRole", x => x.Id);
                    table.CheckConstraint("CK_TechnicalRole_PhysicalDestination", "([MaterializationMode] = N'LogicalContainer' AND [BusinessApplicationId] IS NULL AND [ConnectorId] IS NULL) OR ([MaterializationMode] = N'PlatformEntitlement' AND [BusinessApplicationId] IS NOT NULL AND [ConnectorId] IS NOT NULL)");
                    table.CheckConstraint("CK_TechnicalRole_DefaultTargetScope", "[DefaultTargetScope] IN (N'RoleOnly', N'ContentsOnly', N'RoleAndContents')");
                    table.CheckConstraint("CK_TechnicalRole_LogicalContainerScope", "[MaterializationMode] <> N'LogicalContainer' OR [DefaultTargetScope] = N'ContentsOnly'");
                    table.CheckConstraint("CK_TechnicalRole_MaterializationMode", "[MaterializationMode] IN (N'LogicalContainer', N'PlatformEntitlement')");
                    table.ForeignKey(
                        name: "FK_TechnicalRole_BusinessApplication_BusinessApplicationId",
                        column: x => x.BusinessApplicationId,
                        principalSchema: "sataxis",
                        principalTable: "BusinessApplication",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_TechnicalRole_Connector_ConnectorId",
                        column: x => x.ConnectorId,
                        principalSchema: "sataxis",
                        principalTable: "Connector",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_TechnicalRole_TechnicalAccessResource_TechnicalAccessResourceId",
                        column: x => x.TechnicalAccessResourceId,
                        principalSchema: "sataxis",
                        principalTable: "TechnicalAccessResource",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "AccessDeviation",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    DeviationNumber = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    AccessReconciliationRunId = table.Column<long>(type: "bigint", nullable: true),
                    CertificationCampaignId = table.Column<long>(type: "bigint", nullable: true),
                    CertificationItemId = table.Column<long>(type: "bigint", nullable: true),
                    DeviationType = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    Severity = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    PersonId = table.Column<long>(type: "bigint", nullable: true),
                    AccountId = table.Column<long>(type: "bigint", nullable: true),
                    TechnicalPlatformId = table.Column<long>(type: "bigint", nullable: true),
                    BusinessApplicationId = table.Column<long>(type: "bigint", nullable: true),
                    BusinessApplicationConnectorId = table.Column<long>(type: "bigint", nullable: true),
                    TechnicalRoleId = table.Column<long>(type: "bigint", nullable: true),
                    TechnicalPermissionId = table.Column<long>(type: "bigint", nullable: true),
                    AssignedSysUserId = table.Column<long>(type: "bigint", nullable: true),
                    DueDate = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Description = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    RecommendedAction = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ResolutionNotes = table.Column<string>(type: "nvarchar(max)", nullable: false),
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
                    table.PrimaryKey("PK_AccessDeviation", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AccessDeviation_AccessReconciliationRun",
                        column: x => x.AccessReconciliationRunId,
                        principalSchema: "sataxis",
                        principalTable: "AccessReconciliationRun",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.NoAction);
                    table.ForeignKey(
                        name: "FK_AccessDeviation_Account",
                        column: x => x.AccountId,
                        principalSchema: "sataxis",
                        principalTable: "Account",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.NoAction);
                    table.ForeignKey(
                        name: "FK_AccessDeviation_AssignedSysUser",
                        column: x => x.AssignedSysUserId,
                        principalSchema: "sataxis",
                        principalTable: "SysUser",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_AccessDeviation_BusinessApplicationConnector",
                        column: x => x.BusinessApplicationConnectorId,
                        principalSchema: "sataxis",
                        principalTable: "BusinessApplicationConnector",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_AccessDeviation_BusinessApplication",
                        column: x => x.BusinessApplicationId,
                        principalSchema: "sataxis",
                        principalTable: "BusinessApplication",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.NoAction);
                    table.ForeignKey(
                        name: "FK_AccessDeviation_CertificationCampaign",
                        column: x => x.CertificationCampaignId,
                        principalSchema: "sataxis",
                        principalTable: "CertificationCampaign",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.NoAction);
                    table.ForeignKey(
                        name: "FK_AccessDeviation_CertificationItem",
                        column: x => x.CertificationItemId,
                        principalSchema: "sataxis",
                        principalTable: "CertificationItem",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.NoAction);
                    table.ForeignKey(
                        name: "FK_AccessDeviation_Person",
                        column: x => x.PersonId,
                        principalSchema: "sataxis",
                        principalTable: "Person",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.NoAction);
                    table.ForeignKey(
                        name: "FK_AccessDeviation_TechnicalPermission",
                        column: x => x.TechnicalPermissionId,
                        principalSchema: "sataxis",
                        principalTable: "TechnicalPermission",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.NoAction);
                    table.ForeignKey(
                        name: "FK_AccessDeviation_TechnicalPlatform",
                        column: x => x.TechnicalPlatformId,
                        principalSchema: "sataxis",
                        principalTable: "TechnicalPlatform",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.NoAction);
                    table.ForeignKey(
                        name: "FK_AccessDeviation_TechnicalRole",
                        column: x => x.TechnicalRoleId,
                        principalSchema: "sataxis",
                        principalTable: "TechnicalRole",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.NoAction);
                });

            migrationBuilder.CreateTable(
                name: "ApplicationConnectorAccountRecipient",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    PersonId = table.Column<long>(type: "bigint", nullable: false),
                    BusinessApplicationConnectorId = table.Column<long>(type: "bigint", nullable: false),
                    AccountTechnicalConnectionId = table.Column<long>(type: "bigint", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    SelectionSource = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    RetirementSnapshotJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    DeletedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApplicationConnectorAccountRecipient", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ApplicationConnectorAccountRecipient_AccountTechnicalConnection",
                        column: x => x.AccountTechnicalConnectionId,
                        principalSchema: "sataxis",
                        principalTable: "AccountTechnicalConnection",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ApplicationConnectorAccountRecipient_BusinessApplicationConnector",
                        column: x => x.BusinessApplicationConnectorId,
                        principalSchema: "sataxis",
                        principalTable: "BusinessApplicationConnector",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ApplicationConnectorAccountRecipient_Person",
                        column: x => x.PersonId,
                        principalSchema: "sataxis",
                        principalTable: "Person",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "TechnicalPermissionOperation",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TechnicalPermissionId = table.Column<long>(type: "bigint", nullable: false),
                    OperationType = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    ExecutionMode = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    CommandTemplate = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    TimeoutSeconds = table.Column<int>(type: "int", nullable: true),
                    MaxRetries = table.Column<int>(type: "int", nullable: true),
                    IdempotencyMode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    Status = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    DeletedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TechnicalPermissionOperation", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TechnicalPermissionOperation_TechnicalPermission_TechnicalPermissionId",
                        column: x => x.TechnicalPermissionId,
                        principalSchema: "sataxis",
                        principalTable: "TechnicalPermission",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "AgileSquad",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Code = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(180)", maxLength: 180, nullable: false),
                    TribeId = table.Column<long>(type: "bigint", nullable: false),
                    TribeCode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    TribeName = table.Column<string>(type: "nvarchar(180)", maxLength: 180, nullable: true),
                    ProductOwnerPersonId = table.Column<long>(type: "bigint", nullable: true),
                    ProductOwnerDisplayName = table.Column<string>(type: "nvarchar(220)", maxLength: 220, nullable: true),
                    TechnicalLeadPersonId = table.Column<long>(type: "bigint", nullable: true),
                    TechnicalLeadDisplayName = table.Column<string>(type: "nvarchar(220)", maxLength: 220, nullable: true),
                    FunctionalOwnerPersonId = table.Column<long>(type: "bigint", nullable: true),
                    FunctionalOwnerDisplayName = table.Column<string>(type: "nvarchar(220)", maxLength: 220, nullable: true),
                    Objective = table.Column<string>(type: "nvarchar(1200)", maxLength: 1200, nullable: true),
                    Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false, defaultValue: "Activo"),
                    StartDate = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    EndDate = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSDATETIMEOFFSET()"),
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
                    table.PrimaryKey("PK_AgileSquad", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AgileSquad_FunctionalOwner",
                        column: x => x.FunctionalOwnerPersonId,
                        principalSchema: "sataxis",
                        principalTable: "Person",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_AgileSquad_ProductOwner",
                        column: x => x.ProductOwnerPersonId,
                        principalSchema: "sataxis",
                        principalTable: "Person",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_AgileSquad_TechnicalLead",
                        column: x => x.TechnicalLeadPersonId,
                        principalSchema: "sataxis",
                        principalTable: "Person",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_AgileSquad_Tribe",
                        column: x => x.TribeId,
                        principalSchema: "sataxis",
                        principalTable: "AgileTribe",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "OrganizationUnitPositionLaborRole",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrganizationUnitPositionId = table.Column<long>(type: "bigint", nullable: false),
                    LaborRoleId = table.Column<long>(type: "bigint", nullable: false),
                    ValidFrom = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ValidTo = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false, defaultValue: "Active"),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    DeletedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrganizationUnitPositionLaborRole", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OrganizationUnitPositionLaborRole_LaborRole_LaborRoleId",
                        column: x => x.LaborRoleId,
                        principalSchema: "sataxis",
                        principalTable: "LaborRole",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_OrganizationUnitPositionLaborRole_OrganizationUnitPosition_OrganizationUnitPositionId",
                        column: x => x.OrganizationUnitPositionId,
                        principalSchema: "sataxis",
                        principalTable: "OrganizationUnitPosition",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "PersonOrganizationalAssignment",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ContinuationOfAssignmentId = table.Column<long>(type: "bigint", nullable: true),
                    PersonId = table.Column<long>(type: "bigint", nullable: false),
                    OrganizationUnitPositionId = table.Column<long>(type: "bigint", nullable: false),
                    IsPrimary = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    ValidFrom = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ValidTo = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    AssignmentSource = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    SourceMatrixVersionId = table.Column<long>(type: "bigint", nullable: true),
                    ClosureReason = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: true),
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
                    table.PrimaryKey("PK_PersonOrganizationalAssignment", x => x.Id);
                    table.CheckConstraint("CK_PersonOrganizationalAssignment_ClosureReason", "[ClosureReason] IS NULL OR ([ValidTo] IS NOT NULL AND [ClosureReason] IN (N'Movement', N'ManualClosure', N'PrimaryChange'))");
                    table.CheckConstraint("CK_PersonOrganizationalAssignment_ValidPeriod", "[ValidTo] IS NULL OR [ValidTo] > [ValidFrom]");
                    table.ForeignKey(
                        name: "FK_PersonOrganizationalAssignment_OrganizationUnitPosition_OrganizationUnitPositionId",
                        column: x => x.OrganizationUnitPositionId,
                        principalSchema: "sataxis",
                        principalTable: "OrganizationUnitPosition",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_PersonOrganizationalAssignment_Person_PersonId",
                        column: x => x.PersonId,
                        principalSchema: "sataxis",
                        principalTable: "Person",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "CertificationCampaignEvent",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CertificationCampaignId = table.Column<long>(type: "bigint", nullable: false),
                    CertificationCampaignRunId = table.Column<long>(type: "bigint", nullable: true),
                    OccurredAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Stage = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Level = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Message = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    DetailsJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    DeletedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CertificationCampaignEvent", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CertificationCampaignEvent_CertificationCampaign",
                        column: x => x.CertificationCampaignId,
                        principalSchema: "sataxis",
                        principalTable: "CertificationCampaign",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_CertificationCampaignEvent_CertificationCampaignRun",
                        columns: x => new { x.CertificationCampaignRunId, x.CertificationCampaignId },
                        principalSchema: "sataxis",
                        principalTable: "CertificationCampaignRun",
                        principalColumns: new[] { "Id", "CertificationCampaignId" });
                });

            migrationBuilder.CreateTable(
                name: "CertificationEvidencePackage",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    PackageNumber = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    CertificationCampaignRunId = table.Column<long>(type: "bigint", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(320)", maxLength: 320, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    GeneratedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ScopeSummaryJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    IntegrityHash = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    StorageReference = table.Column<string>(type: "nvarchar(max)", nullable: false),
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
                    table.PrimaryKey("PK_CertificationEvidencePackage", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CertificationEvidencePackage_CertificationCampaignRun",
                        column: x => x.CertificationCampaignRunId,
                        principalSchema: "sataxis",
                        principalTable: "CertificationCampaignRun",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "AccessGovernancePolicy",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Code = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    RequiredApprovalCount = table.Column<int>(type: "int", nullable: false),
                    RequiresEvidence = table.Column<bool>(type: "bit", nullable: false),
                    AppliesToGrant = table.Column<bool>(type: "bit", nullable: false),
                    AppliesToRevoke = table.Column<bool>(type: "bit", nullable: false),
                    MinimumCriticality = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    TechnicalPlatformId = table.Column<long>(type: "bigint", nullable: true),
                    BusinessApplicationId = table.Column<long>(type: "bigint", nullable: true),
                    ConnectorType = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    ConnectorId = table.Column<long>(type: "bigint", nullable: true),
                    TechnicalAction = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    TechnicalRoleId = table.Column<long>(type: "bigint", nullable: true),
                    TechnicalPermissionId = table.Column<long>(type: "bigint", nullable: true),
                    Status = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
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
                    table.PrimaryKey("PK_AccessGovernancePolicy", x => x.Id);
                    table.CheckConstraint("CK_AccessGovernancePolicy_RequiredApprovalCount", "[RequiredApprovalCount] >= 0 AND [RequiredApprovalCount] <= 10");
                    table.CheckConstraint("CK_AccessGovernancePolicy_SingleTechnicalTarget", "[TechnicalRoleId] IS NULL OR [TechnicalPermissionId] IS NULL");
                    table.ForeignKey(
                        name: "FK_AccessGovernancePolicy_BusinessApplication_BusinessApplicationId",
                        column: x => x.BusinessApplicationId,
                        principalSchema: "sataxis",
                        principalTable: "BusinessApplication",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_AccessGovernancePolicy_Connector_ConnectorId",
                        column: x => x.ConnectorId,
                        principalSchema: "sataxis",
                        principalTable: "Connector",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_AccessGovernancePolicy_TechnicalPermission_TechnicalPermissionId",
                        column: x => x.TechnicalPermissionId,
                        principalSchema: "sataxis",
                        principalTable: "TechnicalPermission",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_AccessGovernancePolicy_TechnicalPlatform_TechnicalPlatformId",
                        column: x => x.TechnicalPlatformId,
                        principalSchema: "sataxis",
                        principalTable: "TechnicalPlatform",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_AccessGovernancePolicy_TechnicalRole_TechnicalRoleId",
                        column: x => x.TechnicalRoleId,
                        principalSchema: "sataxis",
                        principalTable: "TechnicalRole",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "ActionGovernancePolicy",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Code = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    EntityType = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    OperationType = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    ExecutionMode = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    OperationReasonMode = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    RequiredApprovalCount = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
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
                    table.PrimaryKey("PK_ActionGovernancePolicy", x => x.Id);
                    table.CheckConstraint("CK_ActionGovernancePolicy_ExecutionMode", "[ExecutionMode] IN ('Immediate', 'Governed')");
                    table.CheckConstraint("CK_ActionGovernancePolicy_OperationReasonMode", "[OperationReasonMode] IN ('Inherit', 'Hidden', 'Optional', 'Required')");
                    table.CheckConstraint("CK_ActionGovernancePolicy_ImmediateApprovalCount", "[ExecutionMode] = 'Governed' OR [RequiredApprovalCount] = 0");
                    table.CheckConstraint("CK_ActionGovernancePolicy_RequiredApprovalCount", "[RequiredApprovalCount] >= 0 AND [RequiredApprovalCount] <= 10");
                    table.CheckConstraint("CK_ActionGovernancePolicy_Status", "[Status] IN ('Active', 'Inactive')");
                });

            migrationBuilder.CreateTable(
                name: "ActionGovernancePolicyOperation",
                schema: "sataxis",
                columns: table => new
                {
                    PolicyId = table.Column<long>(type: "bigint", nullable: false),
                    OperationType = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    ActiveEntityType = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ActionGovernancePolicyOperation", x => new { x.PolicyId, x.OperationType });
                    table.ForeignKey(
                        name: "FK_ActionGovernancePolicyOperation_ActionGovernancePolicy_PolicyId",
                        column: x => x.PolicyId,
                        principalSchema: "sataxis",
                        principalTable: "ActionGovernancePolicy",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "TechnicalRoleComposition",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ReceivingTechnicalRoleId = table.Column<long>(type: "bigint", nullable: false),
                    ContributingTechnicalRoleId = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TechnicalRoleComposition", x => x.Id);
                    table.CheckConstraint("CK_TechnicalRoleComposition_DifferentRoles", "[ReceivingTechnicalRoleId] <> [ContributingTechnicalRoleId]");
                    table.ForeignKey(
                        name: "FK_TechnicalRoleComposition_TechnicalRole_ContributingTechnicalRoleId",
                        column: x => x.ContributingTechnicalRoleId,
                        principalSchema: "sataxis",
                        principalTable: "TechnicalRole",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_TechnicalRoleComposition_TechnicalRole_ReceivingTechnicalRoleId",
                        column: x => x.ReceivingTechnicalRoleId,
                        principalSchema: "sataxis",
                        principalTable: "TechnicalRole",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "TechnicalRoleOperation",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TechnicalRoleId = table.Column<long>(type: "bigint", nullable: false),
                    OperationType = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    ConfigurationSource = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false, defaultValue: "Inherited"),
                    ExecutionMode = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: true),
                    TargetScope = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: true),
                    CommandTemplate = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    TimeoutSeconds = table.Column<int>(type: "int", nullable: true),
                    MaxRetries = table.Column<int>(type: "int", nullable: true),
                    IdempotencyMode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    Status = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    DeletedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TechnicalRoleOperation", x => x.Id);
                    table.CheckConstraint("CK_TechnicalRoleOperation_ConfigurationSource", "[ConfigurationSource] IN (N'Inherited', N'Override', N'Disabled')");
                    table.CheckConstraint("CK_TechnicalRoleOperation_ExecutionMode", "[ExecutionMode] IS NULL OR [ExecutionMode] = N'Automatic'");
                    table.CheckConstraint("CK_TechnicalRoleOperation_OperationType", "[OperationType] IN (N'Query', N'Grant', N'Revoke', N'Verify', N'Rollback')");
                    table.CheckConstraint("CK_TechnicalRoleOperation_SourceMode", "([ConfigurationSource] = N'Override' AND [ExecutionMode] IS NOT NULL) OR ([ConfigurationSource] <> N'Override' AND [ExecutionMode] IS NULL)");
                    table.CheckConstraint("CK_TechnicalRoleOperation_TargetScope", "[TargetScope] IS NULL OR [TargetScope] IN (N'RoleOnly', N'ContentsOnly', N'RoleAndContents')");
                    table.ForeignKey(
                        name: "FK_TechnicalRoleOperation_TechnicalRole_TechnicalRoleId",
                        column: x => x.TechnicalRoleId,
                        principalSchema: "sataxis",
                        principalTable: "TechnicalRole",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "TechnicalRolePermission",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TechnicalRoleId = table.Column<long>(type: "bigint", nullable: false),
                    TechnicalPermissionId = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TechnicalRolePermission", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TechnicalRolePermission_TechnicalPermission_TechnicalPermissionId",
                        column: x => x.TechnicalPermissionId,
                        principalSchema: "sataxis",
                        principalTable: "TechnicalPermission",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_TechnicalRolePermission_TechnicalRole_TechnicalRoleId",
                        column: x => x.TechnicalRoleId,
                        principalSchema: "sataxis",
                        principalTable: "TechnicalRole",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "AccessRemediationTask",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TaskNumber = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    AccessDeviationId = table.Column<long>(type: "bigint", nullable: true),
                    CertificationCampaignId = table.Column<long>(type: "bigint", nullable: true),
                    CertificationItemId = table.Column<long>(type: "bigint", nullable: true),
                    RemediationType = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    RecommendedAction = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    TechnicalPlatformId = table.Column<long>(type: "bigint", nullable: true),
                    BusinessApplicationId = table.Column<long>(type: "bigint", nullable: true),
                    PersonId = table.Column<long>(type: "bigint", nullable: true),
                    AccountId = table.Column<long>(type: "bigint", nullable: true),
                    ApplicationConnectorAccountRecipientId = table.Column<long>(type: "bigint", nullable: true),
                    ConnectorId = table.Column<long>(type: "bigint", nullable: true),
                    AccountTechnicalConnectionId = table.Column<long>(type: "bigint", nullable: true),
                    TechnicalRoleId = table.Column<long>(type: "bigint", nullable: true),
                    TechnicalPermissionId = table.Column<long>(type: "bigint", nullable: true),
                    EffectiveOperationHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    EffectiveOperationSnapshotJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ChangeReferenceNamesJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    AssignmentSourcesSnapshotJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    EffectiveGovernancePolicyName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    GovernancePolicyIds = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                    RequiresJustification = table.Column<bool>(type: "bit", nullable: false),
                    Justification = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    OperationReasonContextJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    RequiredApprovalCount = table.Column<int>(type: "int", nullable: false),
                    ApprovalCount = table.Column<int>(type: "int", nullable: false),
                    AllowRequesterSelfApproval = table.Column<bool>(type: "bit", nullable: false),
                    RequiresEvidence = table.Column<bool>(type: "bit", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    ResponsibleSysUserId = table.Column<long>(type: "bigint", nullable: true),
                    VerifierSysUserId = table.Column<long>(type: "bigint", nullable: true),
                    DueDate = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ExecutedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    VerifiedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ResultSummary = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    EvidenceReference = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Comment = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ErrorMessage = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    IsAutomatic = table.Column<bool>(type: "bit", nullable: false),
                    IsDryRunOnly = table.Column<bool>(type: "bit", nullable: false),
                    WorkerDispatchMetadataJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ActivePermissionOperationKey = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true, computedColumnSql: "CAST(CASE WHEN [IsDeleted] = 0 AND [AccountId] IS NOT NULL AND [ConnectorId] IS NOT NULL AND [TechnicalPermissionId] IS NOT NULL AND [Status] IN ('Created', 'PendingApproval', 'Approved', 'PendingExecution', 'Running', 'VerificationPending') THEN CONCAT(CONVERT(varchar(20), [AccountId]), ':', COALESCE(CONVERT(varchar(20), [ApplicationConnectorAccountRecipientId]), '0'), ':', CONVERT(varchar(20), [ConnectorId]), ':', CONVERT(varchar(20), [TechnicalPermissionId]), ':', [RemediationType]) ELSE NULL END AS nvarchar(256))", stored: true),
                    ActiveRoleOperationKey = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true, computedColumnSql: "CAST(CASE WHEN [IsDeleted] = 0 AND [AccountId] IS NOT NULL AND [ConnectorId] IS NOT NULL AND [TechnicalRoleId] IS NOT NULL AND [Status] IN ('Created', 'PendingApproval', 'Approved', 'PendingExecution', 'Running', 'VerificationPending') THEN CONCAT(CONVERT(varchar(20), [AccountId]), ':', COALESCE(CONVERT(varchar(20), [ApplicationConnectorAccountRecipientId]), '0'), ':', CONVERT(varchar(20), [ConnectorId]), ':', CONVERT(varchar(20), [TechnicalRoleId]), ':', [RemediationType]) ELSE NULL END AS nvarchar(256))", stored: true),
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
                    table.PrimaryKey("PK_AccessRemediationTask", x => x.Id);
                    table.CheckConstraint("CK_AccessRemediationTask_ApprovalCount", "[ApprovalCount] >= 0");
                    table.CheckConstraint("CK_AccessRemediationTask_RequiredApprovalCount", "[RequiredApprovalCount] >= 0");
                    table.CheckConstraint("CK_AccessRemediationTask_SingleTechnicalTarget", "[TechnicalRoleId] IS NULL OR [TechnicalPermissionId] IS NULL");
                    table.ForeignKey(
                        name: "FK_AccessRemediationTask_AccountTechnicalConnection",
                        column: x => x.AccountTechnicalConnectionId,
                        principalSchema: "sataxis",
                        principalTable: "AccountTechnicalConnection",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_AccessRemediationTask_ApplicationConnectorAccountRecipient",
                        column: x => x.ApplicationConnectorAccountRecipientId,
                        principalSchema: "sataxis",
                        principalTable: "ApplicationConnectorAccountRecipient",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_AccessRemediationTask_Connector",
                        column: x => x.ConnectorId,
                        principalSchema: "sataxis",
                        principalTable: "Connector",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_AccessRemediationTask_ResponsibleSysUser",
                        column: x => x.ResponsibleSysUserId,
                        principalSchema: "sataxis",
                        principalTable: "SysUser",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_AccessRemediationTask_VerifierSysUser",
                        column: x => x.VerifierSysUserId,
                        principalSchema: "sataxis",
                        principalTable: "SysUser",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "AccountTechnicalPermissionAssignment",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    AccountId = table.Column<long>(type: "bigint", nullable: false),
                    ApplicationConnectorAccountRecipientId = table.Column<long>(type: "bigint", nullable: true),
                    TechnicalPermissionId = table.Column<long>(type: "bigint", nullable: false),
                    SourceSummary = table.Column<string>(type: "nvarchar(1024)", maxLength: 1024, nullable: false),
                    GrantedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DesiredState = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    ObservedState = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    LastObservedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    LastVerifiedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    EvidenceReference = table.Column<string>(type: "nvarchar(512)", maxLength: 512, nullable: false),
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
                    table.PrimaryKey("PK_AccountTechnicalPermissionAssignment", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AccountTechnicalPermissionAssignment_ApplicationConnectorAccountRecipient",
                        column: x => x.ApplicationConnectorAccountRecipientId,
                        principalSchema: "sataxis",
                        principalTable: "ApplicationConnectorAccountRecipient",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "AccountTechnicalRoleAssignment",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    AccountId = table.Column<long>(type: "bigint", nullable: false),
                    ApplicationConnectorAccountRecipientId = table.Column<long>(type: "bigint", nullable: true),
                    TechnicalRoleId = table.Column<long>(type: "bigint", nullable: false),
                    SourceSummary = table.Column<string>(type: "nvarchar(1024)", maxLength: 1024, nullable: false),
                    AssignedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DesiredState = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    ObservedState = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    LastObservedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    LastVerifiedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    EvidenceReference = table.Column<string>(type: "nvarchar(512)", maxLength: 512, nullable: false),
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
                    table.PrimaryKey("PK_AccountTechnicalRoleAssignment", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AccountTechnicalRoleAssignment_ApplicationConnectorAccountRecipient",
                        column: x => x.ApplicationConnectorAccountRecipientId,
                        principalSchema: "sataxis",
                        principalTable: "ApplicationConnectorAccountRecipient",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "AgileStructureRoleConfiguration",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    StructureType = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    TribeId = table.Column<long>(type: "bigint", nullable: true),
                    SquadId = table.Column<long>(type: "bigint", nullable: true),
                    ChapterId = table.Column<long>(type: "bigint", nullable: true),
                    GuildId = table.Column<long>(type: "bigint", nullable: true),
                    StructureId = table.Column<long>(type: "bigint", nullable: false, computedColumnSql: "COALESCE([TribeId], [SquadId], [ChapterId], [GuildId])", stored: true),
                    AgileRoleId = table.Column<long>(type: "bigint", nullable: false),
                    ValidFrom = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ValidTo = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false, defaultValue: "Activo"),
                    ExecutionQueueItemId = table.Column<long>(type: "bigint", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSDATETIMEOFFSET()"),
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
                    table.PrimaryKey("PK_AgileStructureRoleConfiguration", x => x.Id);
                    table.CheckConstraint("CK_AgileStructureRoleConfiguration_Structure", "([StructureType] = N'Tribe' AND [TribeId] IS NOT NULL AND [SquadId] IS NULL AND [ChapterId] IS NULL AND [GuildId] IS NULL) OR ([StructureType] = N'Squad' AND [TribeId] IS NULL AND [SquadId] IS NOT NULL AND [ChapterId] IS NULL AND [GuildId] IS NULL) OR ([StructureType] = N'Chapter' AND [TribeId] IS NULL AND [SquadId] IS NULL AND [ChapterId] IS NOT NULL AND [GuildId] IS NULL) OR ([StructureType] = N'Guild' AND [TribeId] IS NULL AND [SquadId] IS NULL AND [ChapterId] IS NULL AND [GuildId] IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_AgileStructureRoleConfiguration_AgileRole",
                        column: x => x.AgileRoleId,
                        principalSchema: "sataxis",
                        principalTable: "AgileRole",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_AgileStructureRoleConfiguration_Chapter",
                        column: x => x.ChapterId,
                        principalSchema: "sataxis",
                        principalTable: "AgileChapter",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_AgileStructureRoleConfiguration_Guild",
                        column: x => x.GuildId,
                        principalSchema: "sataxis",
                        principalTable: "AgileGuild",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_AgileStructureRoleConfiguration_Squad",
                        column: x => x.SquadId,
                        principalSchema: "sataxis",
                        principalTable: "AgileSquad",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_AgileStructureRoleConfiguration_Tribe",
                        column: x => x.TribeId,
                        principalSchema: "sataxis",
                        principalTable: "AgileTribe",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "PersonAgileRoleAssignment",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    PersonId = table.Column<long>(type: "bigint", nullable: false),
                    EmployeeNumber = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                    PersonDisplayName = table.Column<string>(type: "nvarchar(220)", maxLength: 220, nullable: true),
                    TribeId = table.Column<long>(type: "bigint", nullable: true),
                    TribeCode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    TribeName = table.Column<string>(type: "nvarchar(180)", maxLength: 180, nullable: true),
                    SquadId = table.Column<long>(type: "bigint", nullable: true),
                    SquadCode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    SquadName = table.Column<string>(type: "nvarchar(180)", maxLength: 180, nullable: true),
                    ChapterId = table.Column<long>(type: "bigint", nullable: true),
                    ChapterCode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    ChapterName = table.Column<string>(type: "nvarchar(180)", maxLength: 180, nullable: true),
                    GuildId = table.Column<long>(type: "bigint", nullable: true),
                    GuildCode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    GuildName = table.Column<string>(type: "nvarchar(180)", maxLength: 180, nullable: true),
                    AgileRoleId = table.Column<long>(type: "bigint", nullable: false),
                    AgileRoleCode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    AgileRoleName = table.Column<string>(type: "nvarchar(180)", maxLength: 180, nullable: true),
                    StartDate = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    EndDate = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    RemovalRequestedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    RemovalCompletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    RemovalFailedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    RemovalReason = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: true),
                    RemovalFailure = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false, defaultValue: "Activo"),
                    StructureType = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    AssignmentMode = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false, defaultValue: "Permanente"),
                    RequestedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    ExecutionQueueItemId = table.Column<long>(type: "bigint", nullable: true),
                    DerivedTechnicalPermissionCount = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    ExpectedTechnicalPermissionCount = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    UnexpectedTechnicalPermissionCount = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    SoDConflictCount = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSDATETIMEOFFSET()"),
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
                    table.PrimaryKey("PK_PersonAgileRoleAssignment", x => x.Id);
                    table.CheckConstraint("CK_PersonAgileRoleAssignment_RemovalLifecycle", "([RemovalCompletedAt] IS NULL OR ([RemovalRequestedAt] IS NOT NULL AND [RemovalFailedAt] IS NULL)) AND ([RemovalFailedAt] IS NULL OR ([RemovalRequestedAt] IS NOT NULL AND [RemovalCompletedAt] IS NULL))");
                    table.CheckConstraint("CK_PersonAgileRoleAssignment_Structure", "([StructureType] = N'Tribe' AND [TribeId] IS NOT NULL AND [SquadId] IS NULL AND [ChapterId] IS NULL AND [GuildId] IS NULL) OR ([StructureType] = N'Squad' AND [TribeId] IS NULL AND [SquadId] IS NOT NULL AND [ChapterId] IS NULL AND [GuildId] IS NULL) OR ([StructureType] = N'Chapter' AND [TribeId] IS NULL AND [SquadId] IS NULL AND [ChapterId] IS NOT NULL AND [GuildId] IS NULL) OR ([StructureType] = N'Guild' AND [TribeId] IS NULL AND [SquadId] IS NULL AND [ChapterId] IS NULL AND [GuildId] IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_PersonAgileRoleAssignment_AgileRole",
                        column: x => x.AgileRoleId,
                        principalSchema: "sataxis",
                        principalTable: "AgileRole",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_PersonAgileRoleAssignment_Chapter",
                        column: x => x.ChapterId,
                        principalSchema: "sataxis",
                        principalTable: "AgileChapter",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_PersonAgileRoleAssignment_ExecutionQueueItem",
                        column: x => x.ExecutionQueueItemId,
                        principalSchema: "sataxis",
                        principalTable: "ExecutionQueueItem",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_PersonAgileRoleAssignment_Guild",
                        column: x => x.GuildId,
                        principalSchema: "sataxis",
                        principalTable: "AgileGuild",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_PersonAgileRoleAssignment_Person",
                        column: x => x.PersonId,
                        principalSchema: "sataxis",
                        principalTable: "Person",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_PersonAgileRoleAssignment_Squad",
                        column: x => x.SquadId,
                        principalSchema: "sataxis",
                        principalTable: "AgileSquad",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_PersonAgileRoleAssignment_Tribe",
                        column: x => x.TribeId,
                        principalSchema: "sataxis",
                        principalTable: "AgileTribe",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "PersonAdditionalLaborRoleAssignment",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    PersonId = table.Column<long>(type: "bigint", nullable: false),
                    LaborRoleId = table.Column<long>(type: "bigint", nullable: false),
                    PersonOrganizationalAssignmentId = table.Column<long>(type: "bigint", nullable: true),
                    ValidFrom = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ValidTo = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    AssignmentSource = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    SourceMatrixVersionId = table.Column<long>(type: "bigint", nullable: true),
                    AssignmentReason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false, defaultValue: ""),
                    Status = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Notes = table.Column<string>(type: "nvarchar(max)", nullable: false),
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
                    table.PrimaryKey("PK_PersonAdditionalLaborRoleAssignment", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PersonAdditionalLaborRoleAssignment_PersonOrganizationalAssignment_PersonOrganizationalAssignmentId",
                        column: x => x.PersonOrganizationalAssignmentId,
                        principalSchema: "sataxis",
                        principalTable: "PersonOrganizationalAssignment",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "AccessRemediationApproval",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    AccessRemediationTaskId = table.Column<long>(type: "bigint", nullable: false),
                    ApproverSysUserId = table.Column<long>(type: "bigint", nullable: false),
                    ObligationId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CycleId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Comment = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                    ApprovedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    DeletedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AccessRemediationApproval", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AccessRemediationApproval_AccessRemediationTask_AccessRemediationTaskId",
                        column: x => x.AccessRemediationTaskId,
                        principalSchema: "sataxis",
                        principalTable: "AccessRemediationTask",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_AccessRemediationApproval_SysUser_ApproverSysUserId",
                        column: x => x.ApproverSysUserId,
                        principalSchema: "sataxis",
                        principalTable: "SysUser",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "AccountTechnicalPermissionAssignmentSource",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    AccountTechnicalPermissionAssignmentId = table.Column<long>(type: "bigint", nullable: false),
                    SourceCategory = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    SourceType = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    SourceReference = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    SourceRouteKey = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    SourceName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    RequestedTechnicalRoleId = table.Column<long>(type: "bigint", nullable: true),
                    ResolutionFingerprint = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    ResolutionPathsJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ValidFrom = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ValidUntil = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ClosedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ClosureReason = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    CorrelationId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    EvidenceReference = table.Column<string>(type: "nvarchar(512)", maxLength: 512, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    DeletedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AccountTechnicalPermissionAssignmentSource", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AccountTechnicalPermissionAssignmentSource_AccountTechnicalPermissionAssignment_AccountTechnicalPermissionAssignmentId",
                        column: x => x.AccountTechnicalPermissionAssignmentId,
                        principalSchema: "sataxis",
                        principalTable: "AccountTechnicalPermissionAssignment",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.NoAction);
                });

            migrationBuilder.CreateTable(
                name: "AccountTechnicalRoleAssignmentSource",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    AccountTechnicalRoleAssignmentId = table.Column<long>(type: "bigint", nullable: false),
                    SourceCategory = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    SourceType = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    SourceReference = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    SourceRouteKey = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    SourceName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    RequestedTechnicalRoleId = table.Column<long>(type: "bigint", nullable: true),
                    ResolutionFingerprint = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    ResolutionPathsJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ValidFrom = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ValidUntil = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ClosedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ClosureReason = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    CorrelationId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    EvidenceReference = table.Column<string>(type: "nvarchar(512)", maxLength: 512, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    DeletedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AccountTechnicalRoleAssignmentSource", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AccountTechnicalRoleAssignmentSource_AccountTechnicalRoleAssignment_AccountTechnicalRoleAssignmentId",
                        column: x => x.AccountTechnicalRoleAssignmentId,
                        principalSchema: "sataxis",
                        principalTable: "AccountTechnicalRoleAssignment",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.NoAction);
                });

            migrationBuilder.CreateTable(
                name: "AgileStructureRoleTechnicalPermission",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    AgileStructureRoleConfigurationId = table.Column<long>(type: "bigint", nullable: false),
                    TechnicalPermissionId = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AgileStructureRoleTechnicalPermission", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AgileStructureRoleTechnicalPermission_AgileStructureRoleConfiguration",
                        column: x => x.AgileStructureRoleConfigurationId,
                        principalSchema: "sataxis",
                        principalTable: "AgileStructureRoleConfiguration",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_AgileStructureRoleTechnicalPermission_TechnicalPermission",
                        column: x => x.TechnicalPermissionId,
                        principalSchema: "sataxis",
                        principalTable: "TechnicalPermission",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "AgileStructureRoleTechnicalRole",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    AgileStructureRoleConfigurationId = table.Column<long>(type: "bigint", nullable: false),
                    TechnicalRoleId = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AgileStructureRoleTechnicalRole", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AgileStructureRoleTechnicalRole_AgileStructureRoleConfiguration",
                        column: x => x.AgileStructureRoleConfigurationId,
                        principalSchema: "sataxis",
                        principalTable: "AgileStructureRoleConfiguration",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_AgileStructureRoleTechnicalRole_TechnicalRole",
                        column: x => x.TechnicalRoleId,
                        principalSchema: "sataxis",
                        principalTable: "TechnicalRole",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_AccessChangeEntitySnapshot_RebasedFromExecutionQueueItemId",
                schema: "sataxis",
                table: "AccessChangeEntitySnapshot",
                column: "RebasedFromExecutionQueueItemId");

            migrationBuilder.CreateIndex(
                name: "UX_AccessChangeEntitySnapshot_ExecutionQueueItem",
                schema: "sataxis",
                table: "AccessChangeEntitySnapshot",
                column: "ExecutionQueueItemId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AccessDeviation_AccessReconciliationRunId",
                schema: "sataxis",
                table: "AccessDeviation",
                column: "AccessReconciliationRunId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessDeviation_AccountId",
                schema: "sataxis",
                table: "AccessDeviation",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessDeviation_AssignedSysUserId",
                schema: "sataxis",
                table: "AccessDeviation",
                column: "AssignedSysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessDeviation_BusinessApplicationConnectorId",
                schema: "sataxis",
                table: "AccessDeviation",
                column: "BusinessApplicationConnectorId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessDeviation_BusinessApplicationId",
                schema: "sataxis",
                table: "AccessDeviation",
                column: "BusinessApplicationId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessDeviation_CertificationCampaignId",
                schema: "sataxis",
                table: "AccessDeviation",
                column: "CertificationCampaignId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessDeviation_CertificationItemId",
                schema: "sataxis",
                table: "AccessDeviation",
                column: "CertificationItemId",
                unique: true,
                filter: "[CertificationItemId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AccessDeviation_DeviationNumber",
                schema: "sataxis",
                table: "AccessDeviation",
                column: "DeviationNumber",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AccessDeviation_PersonId",
                schema: "sataxis",
                table: "AccessDeviation",
                column: "PersonId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessDeviation_PersonId_BusinessApplicationConnectorId_DeviationType_Status",
                schema: "sataxis",
                table: "AccessDeviation",
                columns: new[] { "PersonId", "BusinessApplicationConnectorId", "DeviationType", "Status" },
                filter: "[IsDeleted] = 0 AND [BusinessApplicationConnectorId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AccessDeviation_PublicId",
                schema: "sataxis",
                table: "AccessDeviation",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AccessDeviation_Status_DeviationType_Severity",
                schema: "sataxis",
                table: "AccessDeviation",
                columns: new[] { "Status", "DeviationType", "Severity" });

            migrationBuilder.CreateIndex(
                name: "IX_AccessDeviation_TechnicalPermissionId",
                schema: "sataxis",
                table: "AccessDeviation",
                column: "TechnicalPermissionId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessDeviation_TechnicalPlatformId",
                schema: "sataxis",
                table: "AccessDeviation",
                column: "TechnicalPlatformId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessDeviation_TechnicalRoleId",
                schema: "sataxis",
                table: "AccessDeviation",
                column: "TechnicalRoleId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessGovernancePolicy_BusinessApplicationId",
                schema: "sataxis",
                table: "AccessGovernancePolicy",
                column: "BusinessApplicationId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessGovernancePolicy_Code",
                schema: "sataxis",
                table: "AccessGovernancePolicy",
                column: "Code",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_AccessGovernancePolicy_ConnectorId",
                schema: "sataxis",
                table: "AccessGovernancePolicy",
                column: "ConnectorId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessGovernancePolicy_PublicId",
                schema: "sataxis",
                table: "AccessGovernancePolicy",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AccessGovernancePolicy_TechnicalPermissionId",
                schema: "sataxis",
                table: "AccessGovernancePolicy",
                column: "TechnicalPermissionId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessGovernancePolicy_TechnicalPlatformId",
                schema: "sataxis",
                table: "AccessGovernancePolicy",
                column: "TechnicalPlatformId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessGovernancePolicy_TechnicalRoleId",
                schema: "sataxis",
                table: "AccessGovernancePolicy",
                column: "TechnicalRoleId");

            migrationBuilder.CreateIndex(
                name: "IX_ActionGovernancePolicy_Code",
                schema: "sataxis",
                table: "ActionGovernancePolicy",
                column: "Code",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_ActionGovernancePolicyOperation_ActiveEntityType_OperationType",
                schema: "sataxis",
                table: "ActionGovernancePolicyOperation",
                columns: new[] { "ActiveEntityType", "OperationType" },
                unique: true,
                filter: "[ActiveEntityType] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ActionGovernancePolicy_PublicId",
                schema: "sataxis",
                table: "ActionGovernancePolicy",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AccessPolicyException_AccessDeviationId",
                schema: "sataxis",
                table: "AccessPolicyException",
                column: "AccessDeviationId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessPolicyException_ApprovedBySysUserId",
                schema: "sataxis",
                table: "AccessPolicyException",
                column: "ApprovedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessPolicyException_CertificationCampaignId",
                schema: "sataxis",
                table: "AccessPolicyException",
                column: "CertificationCampaignId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessPolicyException_CertificationItemId",
                schema: "sataxis",
                table: "AccessPolicyException",
                column: "CertificationItemId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessPolicyException_PublicId",
                schema: "sataxis",
                table: "AccessPolicyException",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AccessReconciliationResult_AccessReconciliationRunId",
                schema: "sataxis",
                table: "AccessReconciliationResult",
                column: "AccessReconciliationRunId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessReconciliationResult_AccountId",
                schema: "sataxis",
                table: "AccessReconciliationResult",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessReconciliationResult_BusinessApplicationId",
                schema: "sataxis",
                table: "AccessReconciliationResult",
                column: "BusinessApplicationId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessReconciliationResult_DetectedTechnicalAccessId",
                schema: "sataxis",
                table: "AccessReconciliationResult",
                column: "DetectedTechnicalAccessId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessReconciliationResult_PersonId",
                schema: "sataxis",
                table: "AccessReconciliationResult",
                column: "PersonId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessReconciliationResult_TechnicalPermissionId",
                schema: "sataxis",
                table: "AccessReconciliationResult",
                column: "TechnicalPermissionId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessReconciliationResult_TechnicalPlatformId",
                schema: "sataxis",
                table: "AccessReconciliationResult",
                column: "TechnicalPlatformId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessReconciliationResult_TechnicalRoleId",
                schema: "sataxis",
                table: "AccessReconciliationResult",
                column: "TechnicalRoleId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessReconciliationRun_ConnectorRunId",
                schema: "sataxis",
                table: "AccessReconciliationRun",
                column: "ConnectorRunId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessReconciliationRun_SecurityMatrixId",
                schema: "sataxis",
                table: "AccessReconciliationRun",
                column: "SecurityMatrixId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessReconciliationRun_SecurityMatrixVersionId_SecurityMatrixId",
                schema: "sataxis",
                table: "AccessReconciliationRun",
                columns: new[] { "SecurityMatrixVersionId", "SecurityMatrixId" });

            migrationBuilder.CreateIndex(
                name: "IX_AccessReconciliationRun_PublicId",
                schema: "sataxis",
                table: "AccessReconciliationRun",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AccessReconciliationRun_RunNumber",
                schema: "sataxis",
                table: "AccessReconciliationRun",
                column: "RunNumber",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AccessRemediationApproval_AccessRemediationTaskId_ApproverSysUserId",
                schema: "sataxis",
                table: "AccessRemediationApproval",
                columns: new[] { "AccessRemediationTaskId", "ApproverSysUserId" },
                unique: true,
                filter: "[IsDeleted] = 0 AND [ObligationId] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AccessRemediationApproval_AccessRemediationTaskId_ObligationId",
                schema: "sataxis",
                table: "AccessRemediationApproval",
                columns: new[] { "AccessRemediationTaskId", "ObligationId" },
                unique: true,
                filter: "[IsDeleted] = 0 AND [ObligationId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AccessRemediationApproval_ApproverSysUserId",
                schema: "sataxis",
                table: "AccessRemediationApproval",
                column: "ApproverSysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessRemediationTask_AccountTechnicalConnectionId",
                schema: "sataxis",
                table: "AccessRemediationTask",
                column: "AccountTechnicalConnectionId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessRemediationTask_ApplicationConnectorAccountRecipientId_TechnicalPermissionId_Status",
                schema: "sataxis",
                table: "AccessRemediationTask",
                columns: new[] { "ApplicationConnectorAccountRecipientId", "TechnicalPermissionId", "Status" },
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_AccessRemediationTask_ApplicationConnectorAccountRecipientId_TechnicalRoleId_Status",
                schema: "sataxis",
                table: "AccessRemediationTask",
                columns: new[] { "ApplicationConnectorAccountRecipientId", "TechnicalRoleId", "Status" },
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_AccessRemediationTask_ConnectorId",
                schema: "sataxis",
                table: "AccessRemediationTask",
                column: "ConnectorId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessRemediationTask_PublicId",
                schema: "sataxis",
                table: "AccessRemediationTask",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AccessRemediationTask_ResponsibleSysUserId",
                schema: "sataxis",
                table: "AccessRemediationTask",
                column: "ResponsibleSysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessRemediationTask_TaskNumber",
                schema: "sataxis",
                table: "AccessRemediationTask",
                column: "TaskNumber",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AccessRemediationTask_VerifierSysUserId",
                schema: "sataxis",
                table: "AccessRemediationTask",
                column: "VerifierSysUserId");

            migrationBuilder.CreateIndex(
                name: "UX_AccessRemediationTask_ActivePermissionOperation",
                schema: "sataxis",
                table: "AccessRemediationTask",
                column: "ActivePermissionOperationKey",
                unique: true,
                filter: "[IsDeleted] = 0 AND [AccountId] IS NOT NULL AND [ConnectorId] IS NOT NULL AND [TechnicalPermissionId] IS NOT NULL AND [Status] IN ('Created', 'PendingApproval', 'Approved', 'PendingExecution', 'Running', 'VerificationPending')");

            migrationBuilder.CreateIndex(
                name: "UX_AccessRemediationTask_ActiveRoleOperation",
                schema: "sataxis",
                table: "AccessRemediationTask",
                column: "ActiveRoleOperationKey",
                unique: true,
                filter: "[IsDeleted] = 0 AND [AccountId] IS NOT NULL AND [ConnectorId] IS NOT NULL AND [TechnicalRoleId] IS NOT NULL AND [Status] IN ('Created', 'PendingApproval', 'Approved', 'PendingExecution', 'Running', 'VerificationPending')");

            migrationBuilder.CreateIndex(
                name: "IX_Account_Person_Search",
                schema: "sataxis",
                table: "Account",
                columns: new[] { "PersonId", "IsDeleted", "Status" })
                .Annotation("SqlServer:Include", new[] { "Id", "TechnicalPlatformId", "IsPrivileged" });

            migrationBuilder.CreateIndex(
                name: "UX_Account_MainPerson", schema: "sataxis", table: "Account", column: "PersonId",
                unique: true, filter: "[IsDeleted] = 0 AND [IsMainAccount] = 1 AND [PersonId] IS NOT NULL");
            migrationBuilder.CreateIndex(
                name: "IX_Account_PersonId",
                schema: "sataxis",
                table: "Account",
                column: "PersonId");

            migrationBuilder.CreateIndex(
                name: "IX_Account_PossibleDuplicate",
                schema: "sataxis",
                table: "Account",
                columns: new[] { "PersonId", "TechnicalPlatformId", "NormalizedUsername" },
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_Account_PublicId",
                schema: "sataxis",
                table: "Account",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Account_TechnicalPlatformId",
                schema: "sataxis",
                table: "Account",
                column: "TechnicalPlatformId");

            migrationBuilder.CreateIndex(
                name: "IX_AccountTechnicalConnection_AccountId_ConnectorId",
                schema: "sataxis",
                table: "AccountTechnicalConnection",
                columns: new[] { "AccountId", "ConnectorId" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_AccountTechnicalConnection_ExternalIdentity",
                schema: "sataxis",
                table: "AccountTechnicalConnection",
                columns: new[] { "ConnectorId", "ExternalScope", "ExternalAccountIdType", "ExternalAccountId" },
                unique: true,
                filter: "[IsDeleted] = 0 AND [ExternalAccountId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AccountTechnicalConnection_ConnectorId_TechnicalConnectionId",
                schema: "sataxis",
                table: "AccountTechnicalConnection",
                columns: new[] { "ConnectorId", "TechnicalConnectionId" });

            migrationBuilder.CreateIndex(
                name: "IX_AccountTechnicalConnection_TechnicalConnectionId",
                schema: "sataxis",
                table: "AccountTechnicalConnection",
                column: "TechnicalConnectionId");

            migrationBuilder.CreateIndex(
                name: "IX_AccountTechnicalPermissionAssignment_AccountId_TechnicalPermissionId",
                schema: "sataxis",
                table: "AccountTechnicalPermissionAssignment",
                columns: new[] { "AccountId", "TechnicalPermissionId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AccountTechnicalPermissionAssignment_ApplicationConnectorAccountRecipientId",
                schema: "sataxis",
                table: "AccountTechnicalPermissionAssignment",
                column: "ApplicationConnectorAccountRecipientId");

            migrationBuilder.CreateIndex(
                name: "IX_AccountTechnicalPermissionAssignment_PublicId",
                schema: "sataxis",
                table: "AccountTechnicalPermissionAssignment",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AccountTechnicalPermissionAssignment_TechnicalPermission_Search",
                schema: "sataxis",
                table: "AccountTechnicalPermissionAssignment",
                columns: new[] { "TechnicalPermissionId", "IsDeleted", "ObservedState", "AccountId" });

            migrationBuilder.CreateIndex(
                name: "IX_AccountTechnicalPermissionAssignmentSource_AccountTechnicalPermissionAssignmentId_SourceCategory_Status_ValidUntil",
                schema: "sataxis",
                table: "AccountTechnicalPermissionAssignmentSource",
                columns: new[] { "AccountTechnicalPermissionAssignmentId", "SourceCategory", "Status", "ValidUntil" });

            migrationBuilder.CreateIndex(
                name: "IX_ATPAS_OpenSourceRoute",
                schema: "sataxis",
                table: "AccountTechnicalPermissionAssignmentSource",
                columns: new[] { "AccountTechnicalPermissionAssignmentId", "SourceCategory", "SourceType", "SourceReference", "SourceRouteKey" },
                unique: true,
                filter: "[IsDeleted] = 0 AND [ClosedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AccountTechnicalRoleAssignment_AccountId_TechnicalRoleId",
                schema: "sataxis",
                table: "AccountTechnicalRoleAssignment",
                columns: new[] { "AccountId", "TechnicalRoleId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AccountTechnicalRoleAssignment_ApplicationConnectorAccountRecipientId",
                schema: "sataxis",
                table: "AccountTechnicalRoleAssignment",
                column: "ApplicationConnectorAccountRecipientId");

            migrationBuilder.CreateIndex(
                name: "IX_AccountTechnicalRoleAssignment_PublicId",
                schema: "sataxis",
                table: "AccountTechnicalRoleAssignment",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AccountTechnicalRoleAssignment_TechnicalRole_Search",
                schema: "sataxis",
                table: "AccountTechnicalRoleAssignment",
                columns: new[] { "TechnicalRoleId", "IsDeleted", "ObservedState", "AccountId" });

            migrationBuilder.CreateIndex(
                name: "IX_AccountTechnicalRoleAssignmentSource_AccountTechnicalRoleAssignmentId_SourceCategory_Status_ValidUntil",
                schema: "sataxis",
                table: "AccountTechnicalRoleAssignmentSource",
                columns: new[] { "AccountTechnicalRoleAssignmentId", "SourceCategory", "Status", "ValidUntil" });

            migrationBuilder.CreateIndex(
                name: "IX_ATRAS_OpenSourceRoute",
                schema: "sataxis",
                table: "AccountTechnicalRoleAssignmentSource",
                columns: new[] { "AccountTechnicalRoleAssignmentId", "SourceCategory", "SourceType", "SourceReference", "SourceRouteKey" },
                unique: true,
                filter: "[IsDeleted] = 0 AND [ClosedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AgileChapter_ChapterLeadPersonId",
                schema: "sataxis",
                table: "AgileChapter",
                column: "ChapterLeadPersonId");

            migrationBuilder.CreateIndex(
                name: "IX_AgileChapter_PublicId",
                schema: "sataxis",
                table: "AgileChapter",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_AgileChapter_Code",
                schema: "sataxis",
                table: "AgileChapter",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AgileGuild_CommunityLeadPersonId",
                schema: "sataxis",
                table: "AgileGuild",
                column: "CommunityLeadPersonId");

            migrationBuilder.CreateIndex(
                name: "IX_AgileGuild_PublicId",
                schema: "sataxis",
                table: "AgileGuild",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_AgileGuild_Code",
                schema: "sataxis",
                table: "AgileGuild",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AgileRole_PublicId",
                schema: "sataxis",
                table: "AgileRole",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_AgileRole_Code",
                schema: "sataxis",
                table: "AgileRole",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AgileSquad_FunctionalOwnerPersonId",
                schema: "sataxis",
                table: "AgileSquad",
                column: "FunctionalOwnerPersonId");

            migrationBuilder.CreateIndex(
                name: "IX_AgileSquad_ProductOwnerPersonId",
                schema: "sataxis",
                table: "AgileSquad",
                column: "ProductOwnerPersonId");

            migrationBuilder.CreateIndex(
                name: "IX_AgileSquad_PublicId",
                schema: "sataxis",
                table: "AgileSquad",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AgileSquad_TechnicalLeadPersonId",
                schema: "sataxis",
                table: "AgileSquad",
                column: "TechnicalLeadPersonId");

            migrationBuilder.CreateIndex(
                name: "IX_AgileSquad_TribeId",
                schema: "sataxis",
                table: "AgileSquad",
                column: "TribeId");

            migrationBuilder.CreateIndex(
                name: "UX_AgileSquad_Code",
                schema: "sataxis",
                table: "AgileSquad",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AgileStructureRoleConfiguration_ChapterId",
                schema: "sataxis",
                table: "AgileStructureRoleConfiguration",
                column: "ChapterId");

            migrationBuilder.CreateIndex(
                name: "IX_AgileStructureRoleConfiguration_GuildId",
                schema: "sataxis",
                table: "AgileStructureRoleConfiguration",
                column: "GuildId");

            migrationBuilder.CreateIndex(
                name: "IX_AgileStructureRoleConfiguration_ExecutionQueueItemId",
                schema: "sataxis",
                table: "AgileStructureRoleConfiguration",
                column: "ExecutionQueueItemId");

            migrationBuilder.CreateIndex(
                name: "IX_AgileStructureRoleConfiguration_PublicId",
                schema: "sataxis",
                table: "AgileStructureRoleConfiguration",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AgileStructureRoleConfiguration_Role",
                schema: "sataxis",
                table: "AgileStructureRoleConfiguration",
                columns: new[] { "AgileRoleId", "IsDeleted", "Status" })
                .Annotation("SqlServer:Include", new[] { "StructureType", "StructureId", "ValidFrom", "ValidTo", "ExecutionQueueItemId" });

            migrationBuilder.CreateIndex(
                name: "IX_AgileStructureRoleConfiguration_SquadId",
                schema: "sataxis",
                table: "AgileStructureRoleConfiguration",
                column: "SquadId");

            migrationBuilder.CreateIndex(
                name: "IX_AgileStructureRoleConfiguration_TribeId",
                schema: "sataxis",
                table: "AgileStructureRoleConfiguration",
                column: "TribeId");

            migrationBuilder.CreateIndex(
                name: "UX_AgileStructureRoleConfiguration_Active",
                schema: "sataxis",
                table: "AgileStructureRoleConfiguration",
                columns: new[] { "StructureType", "StructureId", "AgileRoleId" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_AgileStructureRoleTechnicalPermission_TechnicalPermissionId",
                schema: "sataxis",
                table: "AgileStructureRoleTechnicalPermission",
                column: "TechnicalPermissionId");

            migrationBuilder.CreateIndex(
                name: "UX_AgileStructureRoleTechnicalPermission",
                schema: "sataxis",
                table: "AgileStructureRoleTechnicalPermission",
                columns: new[] { "AgileStructureRoleConfigurationId", "TechnicalPermissionId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AgileStructureRoleTechnicalRole_TechnicalRoleId",
                schema: "sataxis",
                table: "AgileStructureRoleTechnicalRole",
                column: "TechnicalRoleId");

            migrationBuilder.CreateIndex(
                name: "UX_AgileStructureRoleTechnicalRole",
                schema: "sataxis",
                table: "AgileStructureRoleTechnicalRole",
                columns: new[] { "AgileStructureRoleConfigurationId", "TechnicalRoleId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AgileTribe_PublicId",
                schema: "sataxis",
                table: "AgileTribe",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AgileTribe_SponsorOrganizationUnitId",
                schema: "sataxis",
                table: "AgileTribe",
                column: "SponsorOrganizationUnitId");

            migrationBuilder.CreateIndex(
                name: "IX_AgileTribe_TribeOwnerPersonId",
                schema: "sataxis",
                table: "AgileTribe",
                column: "TribeOwnerPersonId");

            migrationBuilder.CreateIndex(
                name: "UX_AgileTribe_Code",
                schema: "sataxis",
                table: "AgileTribe",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationConnectorAccountRecipient_AccountTechnicalConnectionId_IsDeleted",
                schema: "sataxis",
                table: "ApplicationConnectorAccountRecipient",
                columns: new[] { "AccountTechnicalConnectionId", "IsDeleted" });

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationConnectorAccountRecipient_BusinessApplicationConnectorId_IsDeleted_Status",
                schema: "sataxis",
                table: "ApplicationConnectorAccountRecipient",
                columns: new[] { "BusinessApplicationConnectorId", "IsDeleted", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationConnectorAccountRecipient_PersonId_BusinessApplicationConnectorId",
                schema: "sataxis",
                table: "ApplicationConnectorAccountRecipient",
                columns: new[] { "PersonId", "BusinessApplicationConnectorId" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_AuditLog_Category_Timestamp",
                schema: "sataxis",
                table: "AuditLog",
                columns: new[] { "Category", "Timestamp" });

            migrationBuilder.CreateIndex(
                name: "IX_AuditLog_CorrelationId",
                schema: "sataxis",
                table: "AuditLog",
                column: "CorrelationId");

            migrationBuilder.CreateIndex(
                name: "IX_AuditLog_EventCode",
                schema: "sataxis",
                table: "AuditLog",
                column: "EventCode");

            migrationBuilder.CreateIndex(
                name: "IX_AuditLog_Module_Severity_Timestamp",
                schema: "sataxis",
                table: "AuditLog",
                columns: new[] { "Module", "Severity", "Timestamp" });

            migrationBuilder.CreateIndex(
                name: "IX_AuditLog_Result_Timestamp",
                schema: "sataxis",
                table: "AuditLog",
                columns: new[] { "Result", "Timestamp" });

            migrationBuilder.CreateIndex(
                name: "IX_AuditLog_Severity_Timestamp",
                schema: "sataxis",
                table: "AuditLog",
                columns: new[] { "Severity", "Timestamp" });

            migrationBuilder.CreateIndex(
                name: "IX_AuditLog_Timestamp",
                schema: "sataxis",
                table: "AuditLog",
                column: "Timestamp");

            migrationBuilder.CreateIndex(
                name: "IX_AuditLog_Username_Timestamp",
                schema: "sataxis",
                table: "AuditLog",
                columns: new[] { "Username", "Timestamp" });

            migrationBuilder.CreateIndex(
                name: "IX_AutomatedRemediationRun_PublicId",
                schema: "sataxis",
                table: "AutomatedRemediationRun",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BusinessApplication_Code",
                schema: "sataxis",
                table: "BusinessApplication",
                column: "Code",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_BusinessApplication_FunctionalOwnerPersonId",
                schema: "sataxis",
                table: "BusinessApplication",
                column: "FunctionalOwnerPersonId");

            migrationBuilder.CreateIndex(
                name: "IX_BusinessApplication_PublicId",
                schema: "sataxis",
                table: "BusinessApplication",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BusinessApplication_TechnicalOwnerPersonId",
                schema: "sataxis",
                table: "BusinessApplication",
                column: "TechnicalOwnerPersonId");

            migrationBuilder.CreateIndex(
                name: "IX_BusinessApplicationConnector_BusinessApplicationId_ConnectorId",
                schema: "sataxis",
                table: "BusinessApplicationConnector",
                columns: new[] { "BusinessApplicationId", "ConnectorId" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_BusinessApplicationConnector_Connector",
                schema: "sataxis",
                table: "BusinessApplicationConnector",
                columns: new[] { "ConnectorId", "IsDeleted" })
                .Annotation("SqlServer:Include", new[] { "BusinessApplicationId" });

            migrationBuilder.CreateIndex(
                name: "IX_BusinessApplicationConnector_ConnectorId_ExternalApplicationIdentifier",
                schema: "sataxis",
                table: "BusinessApplicationConnector",
                columns: new[] { "ConnectorId", "ExternalApplicationIdentifier" },
                unique: true,
                filter: "[IsDeleted] = 0 AND [ExternalApplicationIdentifier] <> N''");




            migrationBuilder.CreateIndex(
                name: "IX_CertificationCampaign_Code",
                schema: "sataxis",
                table: "CertificationCampaign",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CertificationCampaign_CompanyId",
                schema: "sataxis",
                table: "CertificationCampaign",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_CertificationCampaign_CreationRequestId",
                schema: "sataxis",
                table: "CertificationCampaign",
                column: "CreationRequestId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CertificationCampaign_OwnerPersonId",
                schema: "sataxis",
                table: "CertificationCampaign",
                column: "OwnerPersonId");

            migrationBuilder.CreateIndex(
                name: "IX_CertificationCampaign_PublicId",
                schema: "sataxis",
                table: "CertificationCampaign",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CertificationCampaign_RecurrenceStatus_NextOccurrenceAt",
                schema: "sataxis",
                table: "CertificationCampaign",
                columns: new[] { "RecurrenceStatus", "NextOccurrenceAt" },
                filter: "[IsDeleted] = 0 AND [RecurrenceStatus] = 'Active' AND [NextOccurrenceAt] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CertificationCampaign_SourceCertificationCampaignId",
                schema: "sataxis",
                table: "CertificationCampaign",
                column: "SourceCertificationCampaignId");

            migrationBuilder.CreateIndex(
                name: "IX_CertificationCampaignEvent_CertificationCampaignId_CertificationCampaignRunId_OccurredAt",
                schema: "sataxis",
                table: "CertificationCampaignEvent",
                columns: new[] { "CertificationCampaignId", "CertificationCampaignRunId", "OccurredAt" });

            migrationBuilder.CreateIndex(
                name: "IX_CertificationCampaignEvent_CertificationCampaignRunId_CertificationCampaignId",
                schema: "sataxis",
                table: "CertificationCampaignEvent",
                columns: new[] { "CertificationCampaignRunId", "CertificationCampaignId" });

            migrationBuilder.CreateIndex(
                name: "IX_CertificationCampaignRun_CertificationCampaignId_RecurrenceRevision_ScheduledOccurrenceAt",
                schema: "sataxis",
                table: "CertificationCampaignRun",
                columns: new[] { "CertificationCampaignId", "RecurrenceRevision", "ScheduledOccurrenceAt" },
                unique: true,
                filter: "[RecurrenceRevision] IS NOT NULL AND [ScheduledOccurrenceAt] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CertificationCampaignRun_CertificationCampaignId_StartedAt",
                schema: "sataxis",
                table: "CertificationCampaignRun",
                columns: new[] { "CertificationCampaignId", "StartedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_CertificationCampaignRun_PublicId",
                schema: "sataxis",
                table: "CertificationCampaignRun",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CertificationCampaignRun_RetryOfCertificationCampaignRunId",
                schema: "sataxis",
                table: "CertificationCampaignRun",
                column: "RetryOfCertificationCampaignRunId");

            migrationBuilder.CreateIndex(
                name: "IX_CertificationCampaignRun_RunNumber",
                schema: "sataxis",
                table: "CertificationCampaignRun",
                column: "RunNumber",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CertificationCampaignRun_VerifiedBySysUserId",
                schema: "sataxis",
                table: "CertificationCampaignRun",
                column: "VerifiedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_CertificationEvidencePackage_CertificationCampaignRunId",
                schema: "sataxis",
                table: "CertificationEvidencePackage",
                column: "CertificationCampaignRunId");

            migrationBuilder.CreateIndex(
                name: "IX_CertificationEvidencePackage_PackageNumber",
                schema: "sataxis",
                table: "CertificationEvidencePackage",
                column: "PackageNumber",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CertificationEvidencePackage_PublicId",
                schema: "sataxis",
                table: "CertificationEvidencePackage",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AccessPolicyException_Status_ExpiresAt",
                schema: "sataxis",
                table: "AccessPolicyException",
                columns: new[] { "Status", "ExpiresAt" },
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_CertificationEvidencePackageItem_CertificationEvidencePackageId",
                schema: "sataxis",
                table: "CertificationEvidencePackageItem",
                column: "CertificationEvidencePackageId");

            migrationBuilder.CreateIndex(
                name: "IX_CertificationItem_AccountId",
                schema: "sataxis",
                table: "CertificationItem",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_CertificationItem_BusinessApplicationId",
                schema: "sataxis",
                table: "CertificationItem",
                column: "BusinessApplicationId");

            migrationBuilder.CreateIndex(
                name: "IX_CertificationItem_CertificationCampaignId",
                schema: "sataxis",
                table: "CertificationItem",
                column: "CertificationCampaignId");

            migrationBuilder.CreateIndex(
                name: "IX_CertificationItem_CertificationCampaignRunId_CanonicalAccessKey",
                schema: "sataxis",
                table: "CertificationItem",
                columns: new[] { "CertificationCampaignRunId", "CanonicalAccessKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CertificationItem_CertificationCampaignRunId_CertificationCampaignId",
                schema: "sataxis",
                table: "CertificationItem",
                columns: new[] { "CertificationCampaignRunId", "CertificationCampaignId" });

            migrationBuilder.CreateIndex(
                name: "IX_CertificationItem_CertificationCampaignRunId_SequenceNumber",
                schema: "sataxis",
                table: "CertificationItem",
                columns: new[] { "CertificationCampaignRunId", "SequenceNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CertificationItem_Person_Search",
                schema: "sataxis",
                table: "CertificationItem",
                columns: new[] { "PersonId", "CertificationCampaignId" })
                .Annotation("SqlServer:Include", new[] { "IsDeleted", "AccountId", "TechnicalPlatformId", "BusinessApplicationId", "TechnicalRoleId", "TechnicalPermissionId" });

            migrationBuilder.CreateIndex(
                name: "IX_CertificationItem_TechnicalPermissionId",
                schema: "sataxis",
                table: "CertificationItem",
                column: "TechnicalPermissionId");

            migrationBuilder.CreateIndex(
                name: "IX_CertificationItem_TechnicalPlatformId",
                schema: "sataxis",
                table: "CertificationItem",
                column: "TechnicalPlatformId");

            migrationBuilder.CreateIndex(
                name: "IX_CertificationItem_TechnicalRoleId",
                schema: "sataxis",
                table: "CertificationItem",
                column: "TechnicalRoleId");

            migrationBuilder.CreateIndex(
                name: "IX_CertificationItem_PublicId",
                schema: "sataxis",
                table: "CertificationItem",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CertificationItemAnnotation_CertificationItemId_AnnotationNumber",
                schema: "sataxis",
                table: "CertificationItemAnnotation",
                columns: new[] { "CertificationItemId", "AnnotationNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CertificationItemAnnotation_CertificationItemId_CreatedAt",
                schema: "sataxis",
                table: "CertificationItemAnnotation",
                columns: new[] { "CertificationItemId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_Company_Code",
                schema: "sataxis",
                table: "Company",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Company_PublicId",
                schema: "sataxis",
                table: "Company",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TechnicalConnection_Code",
                schema: "sataxis",
                table: "TechnicalConnection",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TechnicalConnection_PublicId",
                schema: "sataxis",
                table: "TechnicalConnection",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TechnicalConnection_TechnicalPlatformId",
                schema: "sataxis",
                table: "TechnicalConnection",
                column: "TechnicalPlatformId");

            migrationBuilder.CreateIndex(
                name: "IX_Connector_Code",
                schema: "sataxis",
                table: "Connector",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Connector_PublicId",
                schema: "sataxis",
                table: "Connector",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Connector_TechnicalConnectionId",
                schema: "sataxis",
                table: "Connector",
                column: "TechnicalConnectionId");

            migrationBuilder.CreateIndex(
                name: "IX_TechnicalConnectionParameter_TechnicalConnectionId_Key",
                schema: "sataxis",
                table: "TechnicalConnectionParameter",
                columns: new[] { "TechnicalConnectionId", "Key" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_ConnectorOperationConfiguration_ConnectorId_OperationType",
                schema: "sataxis",
                table: "ConnectorOperationConfiguration",
                columns: new[] { "ConnectorId", "OperationType" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_ConnectorRawSnapshot_ConnectorRunId",
                schema: "sataxis",
                table: "ConnectorRawSnapshot",
                column: "ConnectorRunId");

            migrationBuilder.CreateIndex(
                name: "IX_ConnectorRun_ConnectorId",
                schema: "sataxis",
                table: "ConnectorRun",
                column: "ConnectorId");

            migrationBuilder.CreateIndex(
                name: "IX_ConnectorRun_TechnicalConnectionId",
                schema: "sataxis",
                table: "ConnectorRun",
                column: "TechnicalConnectionId");

            migrationBuilder.CreateIndex(
                name: "IX_ConnectorRun_TechnicalPlatformId",
                schema: "sataxis",
                table: "ConnectorRun",
                column: "TechnicalPlatformId");

            migrationBuilder.CreateIndex(
                name: "IX_ConnectorRun_PublicId",
                schema: "sataxis",
                table: "ConnectorRun",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ConnectorRun_RunNumber",
                schema: "sataxis",
                table: "ConnectorRun",
                column: "RunNumber",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ConnectorRunLog_ConnectorRunId_IsDeleted_Timestamp",
                schema: "sataxis",
                table: "ConnectorRunLog",
                columns: new[] { "ConnectorRunId", "IsDeleted", "Timestamp" })
                .Annotation("SqlServer:Include", new[] { "Level" });

            migrationBuilder.CreateIndex(
                name: "IX_ConnectorSyncError_ConnectorRunId",
                schema: "sataxis",
                table: "ConnectorSyncError",
                column: "ConnectorRunId");

            migrationBuilder.CreateIndex(
                name: "IX_ConnectorSyncWarning_ConnectorRunId",
                schema: "sataxis",
                table: "ConnectorSyncWarning",
                column: "ConnectorRunId");

            migrationBuilder.CreateIndex(
                name: "IX_CostCenter_CompanyId",
                schema: "sataxis",
                table: "CostCenter",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_CostCenter_CompanyId_Code",
                schema: "sataxis",
                table: "CostCenter",
                columns: new[] { "CompanyId", "Code" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_CostCenter_PublicId",
                schema: "sataxis",
                table: "CostCenter",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DetectedAccount_AccountId",
                schema: "sataxis",
                table: "DetectedAccount",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_DetectedAccount_ConnectorRunId_Username",
                schema: "sataxis",
                table: "DetectedAccount",
                columns: new[] { "ConnectorRunId", "Username" });

            migrationBuilder.CreateIndex(
                name: "IX_DetectedAccount_PersonId",
                schema: "sataxis",
                table: "DetectedAccount",
                column: "PersonId");

            migrationBuilder.CreateIndex(
                name: "IX_DetectedIdentity_ConnectorRunId",
                schema: "sataxis",
                table: "DetectedIdentity",
                column: "ConnectorRunId");

            migrationBuilder.CreateIndex(
                name: "IX_DetectedIdentity_PersonId",
                schema: "sataxis",
                table: "DetectedIdentity",
                column: "PersonId");

            migrationBuilder.CreateIndex(
                name: "IX_DetectedTechnicalAccess_AccountId",
                schema: "sataxis",
                table: "DetectedTechnicalAccess",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_DetectedTechnicalAccess_BusinessApplicationId",
                schema: "sataxis",
                table: "DetectedTechnicalAccess",
                column: "BusinessApplicationId");

            migrationBuilder.CreateIndex(
                name: "IX_DetectedTechnicalAccess_ConnectorRunId_TechnicalAccessCode",
                schema: "sataxis",
                table: "DetectedTechnicalAccess",
                columns: new[] { "ConnectorRunId", "TechnicalAccessCode" });

            migrationBuilder.CreateIndex(
                name: "IX_DetectedTechnicalAccess_PersonId",
                schema: "sataxis",
                table: "DetectedTechnicalAccess",
                column: "PersonId");

            migrationBuilder.CreateIndex(
                name: "IX_DetectedTechnicalAccess_TechnicalPermissionId",
                schema: "sataxis",
                table: "DetectedTechnicalAccess",
                column: "TechnicalPermissionId");

            migrationBuilder.CreateIndex(
                name: "IX_DetectedTechnicalAccess_TechnicalPlatformId",
                schema: "sataxis",
                table: "DetectedTechnicalAccess",
                column: "TechnicalPlatformId");

            migrationBuilder.CreateIndex(
                name: "IX_DetectedTechnicalAccess_TechnicalRoleId",
                schema: "sataxis",
                table: "DetectedTechnicalAccess",
                column: "TechnicalRoleId");

            migrationBuilder.CreateIndex(
                name: "IX_ExecutionQueueItem_EntityType_EntityId_EntitySequence",
                schema: "sataxis",
                table: "ExecutionQueueItem",
                columns: new[] { "EntityType", "EntityId", "EntitySequence" },
                unique: true,
                filter: "[IsDeleted] = 0 AND [EntityId] IS NOT NULL AND [EntitySequence] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ExecutionQueueItem_EntityIdentity",
                schema: "sataxis",
                table: "ExecutionQueueItem",
                columns: new[] { "EntityType", "EntityId", "Status" })
                .Annotation("SqlServer:Include", new[] { "JobType", "IsDeleted" });

            migrationBuilder.CreateIndex(
                name: "IX_ExecutionQueueItem_EntityType_EntityId_OperationType_Status_EntitySequence",
                schema: "sataxis",
                table: "ExecutionQueueItem",
                columns: new[] { "EntityType", "EntityId", "OperationType", "Status", "EntitySequence" },
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_ExecutionQueueItem_LockedByWorkerName_LastHeartbeatAt",
                schema: "sataxis",
                table: "ExecutionQueueItem",
                columns: new[] { "LockedByWorkerName", "LastHeartbeatAt" },
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_ExecutionQueueItem_ParentExecutionQueueItemId",
                schema: "sataxis",
                table: "ExecutionQueueItem",
                column: "ParentExecutionQueueItemId");

            migrationBuilder.CreateIndex(
                name: "IX_ExecutionQueueItem_ParentExecutionQueueItemId_Status",
                schema: "sataxis",
                table: "ExecutionQueueItem",
                columns: new[] { "ParentExecutionQueueItemId", "Status" },
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_ExecutionQueueItem_PredecessorExecutionQueueItemId",
                schema: "sataxis",
                table: "ExecutionQueueItem",
                column: "PredecessorExecutionQueueItemId");

            migrationBuilder.CreateIndex(
                name: "IX_ExecutionQueueItem_PredecessorExecutionQueueItemId_Status",
                schema: "sataxis",
                table: "ExecutionQueueItem",
                columns: new[] { "PredecessorExecutionQueueItemId", "Status" },
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_ExecutionQueueItem_PublicId",
                schema: "sataxis",
                table: "ExecutionQueueItem",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ExecutionQueueItem_RequestedBySysUserId",
                schema: "sataxis",
                table: "ExecutionQueueItem",
                column: "RequestedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ExecutionQueueItem_QueueName_Status_AvailableAt",
                schema: "sataxis",
                table: "ExecutionQueueItem",
                columns: new[] { "QueueName", "Status", "AvailableAt" },
                filter: "[IsDeleted] = 0")
                .Annotation("SqlServer:Include", new[] { "LockedUntil", "CancelRequested", "PauseRequested", "PriorityWeight", "JobType" });

            migrationBuilder.CreateIndex(
                name: "IX_ExecutionQueueItem_JobType_Status",
                schema: "sataxis",
                table: "ExecutionQueueItem",
                columns: new[] { "JobType", "Status" },
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_ExecutionQueueItem_RequestSource_EntityType_EntityId",
                schema: "sataxis",
                table: "ExecutionQueueItem",
                columns: new[] { "RequestSource", "EntityType", "EntityId" },
                filter: "[IsDeleted] = 0")
                .Annotation("SqlServer:Include", new[] { "Status", "Attempts" });

            migrationBuilder.CreateIndex(
                name: "IX_ExecutionQueueItem_Status_AvailableAt_PriorityWeight",
                schema: "sataxis",
                table: "ExecutionQueueItem",
                columns: new[] { "Status", "AvailableAt", "PriorityWeight" },
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_ExecutionQueueItem_WaitingForExecutionQueueItemId",
                schema: "sataxis",
                table: "ExecutionQueueItem",
                column: "WaitingForExecutionQueueItemId");

            migrationBuilder.CreateIndex(
                name: "IX_ExecutionQueueItem_WaitingForExecutionQueueItemId_Status",
                schema: "sataxis",
                table: "ExecutionQueueItem",
                columns: new[] { "WaitingForExecutionQueueItemId", "Status" },
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_ExecutionQueueItem_Work",
                schema: "sataxis",
                table: "ExecutionQueueItem",
                columns: new[] { "AvailableAt", "PriorityWeight", "Id" },
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_ExecutionQueueItemLog_ExecutionQueueItemId",
                schema: "sataxis",
                table: "ExecutionQueueItemLog",
                column: "ExecutionQueueItemId");

            migrationBuilder.CreateIndex(
                name: "IX_ExecutionQueueItemLog_ExecutionQueueItemId_Timestamp",
                schema: "sataxis",
                table: "ExecutionQueueItemLog",
                columns: new[] { "ExecutionQueueItemId", "Timestamp" },
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_ExecutionQueueItemResource_ExecutionQueueItemId",
                schema: "sataxis",
                table: "ExecutionQueueItemResource",
                column: "ExecutionQueueItemId");

            migrationBuilder.CreateIndex(
                name: "IX_ExecutionQueueItemResource_ExecutionQueueItemId_ResourceKey",
                schema: "sataxis",
                table: "ExecutionQueueItemResource",
                columns: new[] { "ExecutionQueueItemId", "ResourceKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ExecutionQueueItemResource_ResourceKey_ResourceSequence",
                schema: "sataxis",
                table: "ExecutionQueueItemResource",
                columns: new[] { "ResourceKey", "ResourceSequence" },
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_LaborRole_Code",
                schema: "sataxis",
                table: "LaborRole",
                column: "Code",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_LaborRole_Name",
                schema: "sataxis",
                table: "LaborRole",
                column: "Name",
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_LaborRole_PublicId",
                schema: "sataxis",
                table: "LaborRole",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LaborRoleTechnicalPermissionRequirement_LaborRoleId_TechnicalPermissionId",
                schema: "sataxis",
                table: "LaborRoleTechnicalPermissionRequirement",
                columns: new[] { "LaborRoleId", "TechnicalPermissionId" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_LaborRoleTechnicalPermissionRequirement_TechnicalPermissionId",
                schema: "sataxis",
                table: "LaborRoleTechnicalPermissionRequirement",
                column: "TechnicalPermissionId");

            migrationBuilder.CreateIndex(
                name: "IX_LaborRoleTechnicalRoleRequirement_LaborRoleId_TechnicalRoleId",
                schema: "sataxis",
                table: "LaborRoleTechnicalRoleRequirement",
                columns: new[] { "LaborRoleId", "TechnicalRoleId" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_LaborRoleTechnicalRoleRequirement_TechnicalRoleId",
                schema: "sataxis",
                table: "LaborRoleTechnicalRoleRequirement",
                column: "TechnicalRoleId");

            migrationBuilder.CreateIndex(
                name: "IX_MatrixGroup_Code",
                schema: "sataxis",
                table: "MatrixGroup",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MatrixGroup_Name",
                schema: "sataxis",
                table: "MatrixGroup",
                column: "Name");

            migrationBuilder.CreateIndex(
                name: "IX_MatrixGroup_PublicId",
                schema: "sataxis",
                table: "MatrixGroup",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MatrixImportBatch_CreatedVersionId",
                schema: "sataxis",
                table: "MatrixImportBatch",
                column: "CreatedVersionId");

            migrationBuilder.CreateIndex(
                name: "IX_MatrixImportBatch_ImportNumber",
                schema: "sataxis",
                table: "MatrixImportBatch",
                column: "ImportNumber",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MatrixImportBatch_MatrixGroupId",
                schema: "sataxis",
                table: "MatrixImportBatch",
                column: "MatrixGroupId");

            migrationBuilder.CreateIndex(
                name: "IX_MatrixImportBatch_MatrixId_MatrixGroupId",
                schema: "sataxis",
                table: "MatrixImportBatch",
                columns: new[] { "MatrixId", "MatrixGroupId" });

            migrationBuilder.CreateIndex(
                name: "IX_MatrixImportBatch_PublicId",
                schema: "sataxis",
                table: "MatrixImportBatch",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MatrixImportBatch_TemplateId",
                schema: "sataxis",
                table: "MatrixImportBatch",
                column: "TemplateId");

            migrationBuilder.CreateIndex(
                name: "IX_MatrixImportChange_BatchId",
                schema: "sataxis",
                table: "MatrixImportChange",
                column: "BatchId");

            migrationBuilder.CreateIndex(
                name: "IX_MatrixImportChange_NewVersionId",
                schema: "sataxis",
                table: "MatrixImportChange",
                column: "NewVersionId");

            migrationBuilder.CreateIndex(
                name: "IX_MatrixImportChange_PreviousVersionId",
                schema: "sataxis",
                table: "MatrixImportChange",
                column: "PreviousVersionId");

            migrationBuilder.CreateIndex(
                name: "IX_MatrixImportChange_SecurityMatrixId_NewVersionId",
                schema: "sataxis",
                table: "MatrixImportChange",
                columns: new[] { "SecurityMatrixId", "NewVersionId" });

            migrationBuilder.CreateIndex(
                name: "IX_MatrixImportCommit_BatchId",
                schema: "sataxis",
                table: "MatrixImportCommit",
                column: "BatchId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MatrixImportCommit_SecurityMatrixId",
                schema: "sataxis",
                table: "MatrixImportCommit",
                column: "SecurityMatrixId");

            migrationBuilder.CreateIndex(
                name: "IX_MatrixImportCommit_SecurityMatrixVersionId",
                schema: "sataxis",
                table: "MatrixImportCommit",
                column: "SecurityMatrixVersionId");

            migrationBuilder.CreateIndex(
                name: "IX_MatrixImportFile_BatchId",
                schema: "sataxis",
                table: "MatrixImportFile",
                column: "BatchId");

            migrationBuilder.CreateIndex(
                name: "IX_MatrixImportRow_BatchId_RowNumber",
                schema: "sataxis",
                table: "MatrixImportRow",
                columns: new[] { "BatchId", "RowNumber" });

            migrationBuilder.CreateIndex(
                name: "IX_MatrixImportWarning_BatchId",
                schema: "sataxis",
                table: "MatrixImportWarning",
                column: "BatchId");

            migrationBuilder.CreateIndex(
                name: "IX_MatrixTemplate_BusinessApplicationId",
                schema: "sataxis",
                table: "MatrixTemplate",
                column: "BusinessApplicationId");

            migrationBuilder.CreateIndex(
                name: "IX_MatrixTemplate_Code",
                schema: "sataxis",
                table: "MatrixTemplate",
                column: "Code",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_MatrixTemplate_PublicId",
                schema: "sataxis",
                table: "MatrixTemplate",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MatrixTemplate_TechnicalPlatformId",
                schema: "sataxis",
                table: "MatrixTemplate",
                column: "TechnicalPlatformId");

            migrationBuilder.CreateIndex(
                name: "IX_MatrixTemplateField_MatrixTemplateId_InternalName",
                schema: "sataxis",
                table: "MatrixTemplateField",
                columns: new[] { "MatrixTemplateId", "InternalName" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_Notification_PublicId",
                schema: "sataxis",
                table: "Notification",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Notification_RecipientSysUserId",
                schema: "sataxis",
                table: "Notification",
                column: "RecipientSysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_OrganizationUnit_CompanyId",
                schema: "sataxis",
                table: "OrganizationUnit",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_OrganizationUnit_CompanyId_Code",
                schema: "sataxis",
                table: "OrganizationUnit",
                columns: new[] { "CompanyId", "Code" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_OrganizationUnit_OrganizationUnitTypeId",
                schema: "sataxis",
                table: "OrganizationUnit",
                column: "OrganizationUnitTypeId");

            migrationBuilder.CreateIndex(
                name: "IX_OrganizationUnit_ParentOrganizationUnitId",
                schema: "sataxis",
                table: "OrganizationUnit",
                column: "ParentOrganizationUnitId");

            migrationBuilder.CreateIndex(
                name: "IX_OrganizationUnit_PublicId",
                schema: "sataxis",
                table: "OrganizationUnit",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OrganizationUnit_ResponsiblePersonId",
                schema: "sataxis",
                table: "OrganizationUnit",
                column: "ResponsiblePersonId");

            migrationBuilder.CreateIndex(
                name: "IX_OrganizationUnitPosition_OrganizationUnitId",
                schema: "sataxis",
                table: "OrganizationUnitPosition",
                column: "OrganizationUnitId");

            migrationBuilder.CreateIndex(
                name: "IX_OrganizationUnitPosition_OrganizationUnitId_PositionId",
                schema: "sataxis",
                table: "OrganizationUnitPosition",
                columns: new[] { "OrganizationUnitId", "PositionId" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_OrganizationUnitPosition_PositionId",
                schema: "sataxis",
                table: "OrganizationUnitPosition",
                column: "PositionId");

            migrationBuilder.CreateIndex(
                name: "IX_OrganizationUnitPosition_PublicId",
                schema: "sataxis",
                table: "OrganizationUnitPosition",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OrganizationUnitPositionLaborRole_LaborRoleId",
                schema: "sataxis",
                table: "OrganizationUnitPositionLaborRole",
                column: "LaborRoleId");

            migrationBuilder.CreateIndex(
                name: "IX_OrganizationUnitPositionLaborRole_OrganizationUnitPositionId_LaborRoleId",
                schema: "sataxis",
                table: "OrganizationUnitPositionLaborRole",
                columns: new[] { "OrganizationUnitPositionId", "LaborRoleId" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_OrganizationUnitType_CompanyId",
                schema: "sataxis",
                table: "OrganizationUnitType",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_OrganizationUnitType_CompanyId_Code",
                schema: "sataxis",
                table: "OrganizationUnitType",
                columns: new[] { "CompanyId", "Code" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_OrganizationUnitType_PublicId",
                schema: "sataxis",
                table: "OrganizationUnitType",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Person_CompanyId",
                schema: "sataxis",
                table: "Person",
                column: "CompanyId");

            migrationBuilder.CreateIndex(
                name: "IX_Person_CostCenterId",
                schema: "sataxis",
                table: "Person",
                column: "CostCenterId");

            migrationBuilder.CreateIndex(
                name: "IX_Person_EmployeeNumber",
                schema: "sataxis",
                table: "Person",
                column: "EmployeeNumber",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Person_PublicId",
                schema: "sataxis",
                table: "Person",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Person_Search",
                schema: "sataxis",
                table: "Person",
                columns: new[] { "IsDeleted", "EmploymentStatus", "LastName", "FirstName" });

            migrationBuilder.CreateIndex(
                name: "IX_PersonAdditionalLaborRoleAssignment_LaborRole_Search",
                schema: "sataxis",
                table: "PersonAdditionalLaborRoleAssignment",
                columns: new[] { "LaborRoleId", "IsDeleted", "Status", "PersonId" })
                .Annotation("SqlServer:Include", new[] { "ValidFrom", "ValidTo" });

            migrationBuilder.CreateIndex(
                name: "IX_PersonAdditionalLaborRoleAssignment_LaborRoleId",
                schema: "sataxis",
                table: "PersonAdditionalLaborRoleAssignment",
                column: "LaborRoleId");

            migrationBuilder.CreateIndex(
                name: "IX_PersonAdditionalLaborRoleAssignment_PersonId",
                schema: "sataxis",
                table: "PersonAdditionalLaborRoleAssignment",
                column: "PersonId");

            migrationBuilder.CreateIndex(
                name: "IX_PersonAdditionalLaborRoleAssignment_PersonId_LaborRoleId",
                schema: "sataxis",
                table: "PersonAdditionalLaborRoleAssignment",
                columns: new[] { "PersonId", "LaborRoleId" },
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_PersonAdditionalLaborRoleAssignment_PersonOrganizationalAssignmentId",
                schema: "sataxis",
                table: "PersonAdditionalLaborRoleAssignment",
                column: "PersonOrganizationalAssignmentId");

            migrationBuilder.CreateIndex(
                name: "IX_PersonAdditionalLaborRoleAssignment_PublicId",
                schema: "sataxis",
                table: "PersonAdditionalLaborRoleAssignment",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PersonAdditionalLaborRoleAssignment_SourceMatrixVersionId",
                schema: "sataxis",
                table: "PersonAdditionalLaborRoleAssignment",
                column: "SourceMatrixVersionId");

            migrationBuilder.CreateIndex(
                name: "IX_PersonAgileRoleAssignment_ChapterId",
                schema: "sataxis",
                table: "PersonAgileRoleAssignment",
                column: "ChapterId");

            migrationBuilder.CreateIndex(
                name: "IX_PersonAgileRoleAssignment_ExecutionQueueItemId",
                schema: "sataxis",
                table: "PersonAgileRoleAssignment",
                column: "ExecutionQueueItemId");

            migrationBuilder.CreateIndex(
                name: "IX_PersonAgileRoleAssignment_GuildId",
                schema: "sataxis",
                table: "PersonAgileRoleAssignment",
                column: "GuildId");

            migrationBuilder.CreateIndex(
                name: "IX_PersonAgileRoleAssignment_Person",
                schema: "sataxis",
                table: "PersonAgileRoleAssignment",
                columns: new[] { "PersonId", "IsDeleted", "Status" })
                .Annotation("SqlServer:Include", new[] { "TribeId", "SquadId", "ChapterId", "GuildId", "AgileRoleId", "StartDate", "EndDate" });

            migrationBuilder.CreateIndex(
                name: "IX_PersonAgileRoleAssignment_PublicId",
                schema: "sataxis",
                table: "PersonAgileRoleAssignment",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PersonAgileRoleAssignment_RequestedBySysUserId",
                schema: "sataxis",
                table: "PersonAgileRoleAssignment",
                column: "RequestedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_PersonAgileRoleAssignment_Role",
                schema: "sataxis",
                table: "PersonAgileRoleAssignment",
                columns: new[] { "AgileRoleId", "IsDeleted", "Status" })
                .Annotation("SqlServer:Include", new[] { "PersonId", "TribeId", "SquadId", "ChapterId", "GuildId" });

            migrationBuilder.CreateIndex(
                name: "IX_PersonAgileRoleAssignment_SquadId",
                schema: "sataxis",
                table: "PersonAgileRoleAssignment",
                column: "SquadId");

            migrationBuilder.CreateIndex(
                name: "IX_PersonAgileRoleAssignment_TribeId",
                schema: "sataxis",
                table: "PersonAgileRoleAssignment",
                column: "TribeId");

            migrationBuilder.CreateIndex(
                name: "IX_PersonAgileRoleAssignment_PersonChapterRole",
                schema: "sataxis",
                table: "PersonAgileRoleAssignment",
                columns: new[] { "PersonId", "ChapterId", "AgileRoleId", "StartDate", "EndDate" },
                filter: "[IsDeleted] = 0 AND [Status] <> N'Removido' AND [Status] <> N'Removed' AND [ChapterId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PersonAgileRoleAssignment_PersonGuildRole",
                schema: "sataxis",
                table: "PersonAgileRoleAssignment",
                columns: new[] { "PersonId", "GuildId", "AgileRoleId", "StartDate", "EndDate" },
                filter: "[IsDeleted] = 0 AND [Status] <> N'Removido' AND [Status] <> N'Removed' AND [GuildId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PersonAgileRoleAssignment_PersonSquadRole",
                schema: "sataxis",
                table: "PersonAgileRoleAssignment",
                columns: new[] { "PersonId", "SquadId", "AgileRoleId", "StartDate", "EndDate" },
                filter: "[IsDeleted] = 0 AND [Status] <> N'Removido' AND [Status] <> N'Removed' AND [SquadId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PersonAgileRoleAssignment_PersonTribeRole",
                schema: "sataxis",
                table: "PersonAgileRoleAssignment",
                columns: new[] { "PersonId", "TribeId", "AgileRoleId", "StartDate", "EndDate" },
                filter: "[IsDeleted] = 0 AND [Status] <> N'Removido' AND [Status] <> N'Removed' AND [TribeId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PersonOrganizationalAssignment_OrganizationUnitPositionId_ValidFrom_ValidTo_IsDeleted",
                schema: "sataxis",
                table: "PersonOrganizationalAssignment",
                columns: new[] { "OrganizationUnitPositionId", "ValidFrom", "ValidTo", "IsDeleted" });

            migrationBuilder.CreateIndex(
                name: "IX_PersonOrganizationalAssignment_PersonId_OrganizationUnitPositionId",
                schema: "sataxis",
                table: "PersonOrganizationalAssignment",
                columns: new[] { "PersonId", "OrganizationUnitPositionId" },
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_PersonOrganizationalAssignment_PersonId_ValidFrom_ValidTo_IsPrimary_IsDeleted",
                schema: "sataxis",
                table: "PersonOrganizationalAssignment",
                columns: new[] { "PersonId", "ValidFrom", "ValidTo", "IsPrimary", "IsDeleted" });

            migrationBuilder.CreateIndex(
                name: "IX_PersonOrganizationalAssignment_PublicId",
                schema: "sataxis",
                table: "PersonOrganizationalAssignment",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PersonOrganizationalAssignment_SourceMatrixVersionId",
                schema: "sataxis",
                table: "PersonOrganizationalAssignment",
                column: "SourceMatrixVersionId");

            migrationBuilder.CreateIndex(
                name: "UX_PersonOrganizationalAssignment_OneActivePrimary",
                schema: "sataxis",
                table: "PersonOrganizationalAssignment",
                column: "PersonId",
                unique: true,
                filter: "[IsDeleted] = 0 AND [IsPrimary] = 1 AND [ValidTo] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PlatformAccessChangeEvidence_AccessRemediationTaskId",
                schema: "sataxis",
                table: "PlatformAccessChangeEvidence",
                column: "AccessRemediationTaskId");

            migrationBuilder.CreateIndex(
                name: "IX_PlatformAccessChangeEvidence_AccountId",
                schema: "sataxis",
                table: "PlatformAccessChangeEvidence",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_PlatformAccessChangeEvidence_ConnectorId",
                schema: "sataxis",
                table: "PlatformAccessChangeEvidence",
                column: "ConnectorId");

            migrationBuilder.CreateIndex(
                name: "IX_PlatformAccessChangeEvidence_ExecutionQueueItem",
                schema: "sataxis",
                table: "PlatformAccessChangeEvidence",
                columns: new[] { "ExecutionQueueItemId", "StartedAt" },
                descending: new[] { false, true })
                .Annotation("SqlServer:Include", new[] { "Status", "ConnectorId", "PersonId", "AccountId", "Operation", "PlatformType" });

            migrationBuilder.CreateIndex(
                name: "IX_PlatformAccessChangeEvidence_PersonId",
                schema: "sataxis",
                table: "PlatformAccessChangeEvidence",
                column: "PersonId");

            migrationBuilder.CreateIndex(
                name: "IX_PlatformAccessChangeEvidence_TechnicalPermissionId",
                schema: "sataxis",
                table: "PlatformAccessChangeEvidence",
                column: "TechnicalPermissionId");

            migrationBuilder.CreateIndex(
                name: "IX_PlatformAccessChangeEvidence_TechnicalRoleId",
                schema: "sataxis",
                table: "PlatformAccessChangeEvidence",
                column: "TechnicalRoleId");

            migrationBuilder.CreateIndex(
                name: "IX_Position_PublicId",
                schema: "sataxis",
                table: "Position",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PositionLaborRole_LaborRole_Search",
                schema: "sataxis",
                table: "PositionLaborRole",
                columns: new[] { "LaborRoleId", "IsDeleted", "Status", "PositionId" });

            migrationBuilder.CreateIndex(
                name: "IX_PositionLaborRole_PositionId_LaborRoleId",
                schema: "sataxis",
                table: "PositionLaborRole",
                columns: new[] { "PositionId", "LaborRoleId" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_PositionLaborRole_PublicId",
                schema: "sataxis",
                table: "PositionLaborRole",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ReportDefinition_Code",
                schema: "sataxis",
                table: "ReportDefinition",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ReportDefinition_PublicId",
                schema: "sataxis",
                table: "ReportDefinition",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ReportRun_CertificationRunPublicId", schema: "sataxis", table: "ReportRun", column: "CertificationRunPublicId");
            migrationBuilder.CreateIndex(
                name: "IX_ReportRun_ExportRequestId", schema: "sataxis", table: "ReportRun", column: "ExportRequestId", unique: true,
                filter: "[ExportRequestId] IS NOT NULL");
            migrationBuilder.CreateIndex(
                name: "IX_ReportRun_PublicId",
                schema: "sataxis",
                table: "ReportRun",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ReportRun_ReportDefinitionId",
                schema: "sataxis",
                table: "ReportRun",
                column: "ReportDefinitionId");

            migrationBuilder.CreateIndex(
                name: "IX_ReportRun_RunNumber",
                schema: "sataxis",
                table: "ReportRun",
                column: "RunNumber",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ScheduledJob_Code",
                schema: "sataxis",
                table: "ScheduledJob",
                column: "Code",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_ScheduledJob_PublicId",
                schema: "sataxis",
                table: "ScheduledJob",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ScheduledJobRun_ScheduledJobId",
                schema: "sataxis",
                table: "ScheduledJobRun",
                column: "ScheduledJobId");

            migrationBuilder.CreateIndex(
                name: "IX_ScheduledJobRun_PublicId",
                schema: "sataxis",
                table: "ScheduledJobRun",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SecurityMatrix_Code",
                schema: "sataxis",
                table: "SecurityMatrix",
                column: "Code",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_SecurityMatrix_BusinessApplicationId",
                schema: "sataxis",
                table: "SecurityMatrix",
                column: "BusinessApplicationId");

            migrationBuilder.CreateIndex(
                name: "IX_SecurityMatrix_CurrentVersionId_Id",
                schema: "sataxis",
                table: "SecurityMatrix",
                columns: new[] { "CurrentVersionId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_SecurityMatrix_MatrixGroupId",
                schema: "sataxis",
                table: "SecurityMatrix",
                column: "MatrixGroupId");

            migrationBuilder.CreateIndex(
                name: "IX_SecurityMatrix_OrganizationUnitId",
                schema: "sataxis",
                table: "SecurityMatrix",
                column: "OrganizationUnitId");

            migrationBuilder.CreateIndex(
                name: "IX_SecurityMatrix_OwnerPersonId",
                schema: "sataxis",
                table: "SecurityMatrix",
                column: "OwnerPersonId");

            migrationBuilder.CreateIndex(
                name: "IX_SecurityMatrix_PublishedVersionId_Id",
                schema: "sataxis",
                table: "SecurityMatrix",
                columns: new[] { "PublishedVersionId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_SecurityMatrix_PublicId",
                schema: "sataxis",
                table: "SecurityMatrix",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SecurityMatrix_TechnicalPlatformId",
                schema: "sataxis",
                table: "SecurityMatrix",
                column: "TechnicalPlatformId");

            migrationBuilder.CreateIndex(
                name: "IX_SecurityMatrixApproval_ApproverSysUserId",
                schema: "sataxis",
                table: "SecurityMatrixApproval",
                column: "ApproverSysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SecurityMatrixApproval_SecurityMatrixId",
                schema: "sataxis",
                table: "SecurityMatrixApproval",
                column: "SecurityMatrixId");

            migrationBuilder.CreateIndex(
                name: "IX_SecurityMatrixApproval_SecurityMatrixVersionId_SecurityMatrixId",
                schema: "sataxis",
                table: "SecurityMatrixApproval",
                columns: new[] { "SecurityMatrixVersionId", "SecurityMatrixId" });

            migrationBuilder.CreateIndex(
                name: "IX_SecurityMatrixRow_OrganizationUnitId",
                schema: "sataxis",
                table: "SecurityMatrixRow",
                column: "OrganizationUnitId");

            migrationBuilder.CreateIndex(
                name: "IX_SecurityMatrixRow_PositionId",
                schema: "sataxis",
                table: "SecurityMatrixRow",
                column: "PositionId");

            migrationBuilder.CreateIndex(
                name: "IX_SecurityMatrixRow_TechnicalAccessResourceId",
                schema: "sataxis",
                table: "SecurityMatrixRow",
                column: "TechnicalAccessResourceId");

            migrationBuilder.CreateIndex(
                name: "IX_SecurityMatrixVersion_ApprovedBySysUserId",
                schema: "sataxis",
                table: "SecurityMatrixVersion",
                column: "ApprovedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SecurityMatrixVersion_CreatedFromVersionId_SecurityMatrixId",
                schema: "sataxis",
                table: "SecurityMatrixVersion",
                columns: new[] { "CreatedFromVersionId", "SecurityMatrixId" });

            migrationBuilder.CreateIndex(
                name: "IX_SecurityMatrixVersion_PublicId",
                schema: "sataxis",
                table: "SecurityMatrixVersion",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SecurityMatrixVersion_PublishedBySysUserId",
                schema: "sataxis",
                table: "SecurityMatrixVersion",
                column: "PublishedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SecurityMatrixVersion_SecurityMatrixId_VersionNumber",
                schema: "sataxis",
                table: "SecurityMatrixVersion",
                columns: new[] { "SecurityMatrixId", "VersionNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SecurityMatrixVersion_SubmittedBySysUserId",
                schema: "sataxis",
                table: "SecurityMatrixVersion",
                column: "SubmittedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SoDRule_Code",
                schema: "sataxis",
                table: "SoDRule",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SoDRule_BusinessApplicationId",
                schema: "sataxis",
                table: "SoDRule",
                column: "BusinessApplicationId");

            migrationBuilder.CreateIndex(
                name: "IX_SoDRule_FirstTechnicalPermissionId",
                schema: "sataxis",
                table: "SoDRule",
                column: "FirstTechnicalPermissionId");

            migrationBuilder.CreateIndex(
                name: "IX_SoDRule_FirstTechnicalRoleId",
                schema: "sataxis",
                table: "SoDRule",
                column: "FirstTechnicalRoleId");

            migrationBuilder.CreateIndex(
                name: "IX_SoDRule_PublicId",
                schema: "sataxis",
                table: "SoDRule",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SoDRule_SecondTechnicalPermissionId",
                schema: "sataxis",
                table: "SoDRule",
                column: "SecondTechnicalPermissionId");

            migrationBuilder.CreateIndex(
                name: "IX_SoDRule_SecondTechnicalRoleId",
                schema: "sataxis",
                table: "SoDRule",
                column: "SecondTechnicalRoleId");

            migrationBuilder.CreateIndex(
                name: "IX_SoDRule_SuggestedBySecurityMatrixVersionId",
                schema: "sataxis",
                table: "SoDRule",
                column: "SuggestedBySecurityMatrixVersionId");

            migrationBuilder.CreateIndex(
                name: "IX_SoDRule_TechnicalPlatformId",
                schema: "sataxis",
                table: "SoDRule",
                column: "TechnicalPlatformId");

            migrationBuilder.CreateIndex(
                name: "IX_SoDViolation_AccessDeviationId",
                schema: "sataxis",
                table: "SoDViolation",
                column: "AccessDeviationId");

            migrationBuilder.CreateIndex(
                name: "IX_SoDViolation_AccountId",
                schema: "sataxis",
                table: "SoDViolation",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_SoDViolation_BusinessApplicationId",
                schema: "sataxis",
                table: "SoDViolation",
                column: "BusinessApplicationId");

            migrationBuilder.CreateIndex(
                name: "IX_SoDViolation_PersonId",
                schema: "sataxis",
                table: "SoDViolation",
                column: "PersonId");

            migrationBuilder.CreateIndex(
                name: "IX_SoDViolation_PublicId",
                schema: "sataxis",
                table: "SoDViolation",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SoDViolation_SoDRuleId",
                schema: "sataxis",
                table: "SoDViolation",
                column: "SoDRuleId");

            migrationBuilder.CreateIndex(
                name: "IX_SoDViolation_TechnicalPlatformId",
                schema: "sataxis",
                table: "SoDViolation",
                column: "TechnicalPlatformId");

            migrationBuilder.CreateIndex(
                name: "IX_SysGroup_Code",
                schema: "sataxis",
                table: "SysGroup",
                column: "Code",
                unique: true,
                filter: "[IsDeleted] = 0 AND [Code] IS NOT NULL AND [Code] <> N''");

            migrationBuilder.CreateIndex(
                name: "IX_SysGroup_ExternalAccountName",
                schema: "sataxis",
                table: "SysGroup",
                column: "ExternalAccountName",
                unique: true,
                filter: "[IsDeleted] = 0 AND [ExternalAccountName] IS NOT NULL AND [ExternalAccountName] <> N''");

            migrationBuilder.CreateIndex(
                name: "IX_SysGroup_PublicId",
                schema: "sataxis",
                table: "SysGroup",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SysGroupRole_SysGroupId_SysRoleId",
                schema: "sataxis",
                table: "SysGroupRole",
                columns: new[] { "SysGroupId", "SysRoleId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SysGroupRole_SysRoleId",
                schema: "sataxis",
                table: "SysGroupRole",
                column: "SysRoleId");

            migrationBuilder.CreateIndex(
                name: "IX_SysRole_Code",
                schema: "sataxis",
                table: "SysRole",
                column: "Code",
                unique: true,
                filter: "[IsDeleted] = 0 AND [Code] IS NOT NULL AND [Code] <> N''");

            migrationBuilder.CreateIndex(
                name: "IX_SysRole_PublicId",
                schema: "sataxis",
                table: "SysRole",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SystemParameter_Key",
                schema: "sataxis",
                table: "SystemParameter",
                column: "Key",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_SysUser_Email",
                schema: "sataxis",
                table: "SysUser",
                column: "Email",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SysUser_ExternalObjectId",
                schema: "sataxis",
                table: "SysUser",
                column: "ExternalObjectId");

            migrationBuilder.CreateIndex(
                name: "IX_SysUser_PersonId",
                schema: "sataxis",
                table: "SysUser",
                column: "PersonId",
                unique: true,
                filter: "[PersonId] IS NOT NULL AND [IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_SysUser_PublicId",
                schema: "sataxis",
                table: "SysUser",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SysUser_Username",
                schema: "sataxis",
                table: "SysUser",
                column: "Username",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SysUserGroup_SysGroupId",
                schema: "sataxis",
                table: "SysUserGroup",
                column: "SysGroupId");

            migrationBuilder.CreateIndex(
                name: "IX_SysUserGroup_SysUserId_SysGroupId",
                schema: "sataxis",
                table: "SysUserGroup",
                columns: new[] { "SysUserId", "SysGroupId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SysUserRole_SysRoleId",
                schema: "sataxis",
                table: "SysUserRole",
                column: "SysRoleId");

            migrationBuilder.CreateIndex(
                name: "IX_SysUserRole_SysUserId_SysRoleId",
                schema: "sataxis",
                table: "SysUserRole",
                columns: new[] { "SysUserId", "SysRoleId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TechnicalAccessResource_BusinessApplicationId",
                schema: "sataxis",
                table: "TechnicalAccessResource",
                column: "BusinessApplicationId");

            migrationBuilder.CreateIndex(
                name: "IX_TechnicalAccessResource_ParentTechnicalAccessResourceId",
                schema: "sataxis",
                table: "TechnicalAccessResource",
                column: "ParentTechnicalAccessResourceId");

            migrationBuilder.CreateIndex(
                name: "IX_TechnicalAccessResource_PublicId",
                schema: "sataxis",
                table: "TechnicalAccessResource",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TechnicalAccessResource_TechnicalConnectionId_BusinessApplicationId_Code",
                schema: "sataxis",
                table: "TechnicalAccessResource",
                columns: new[] { "TechnicalConnectionId", "BusinessApplicationId", "Code" },
                unique: true,
                filter: "[BusinessApplicationId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_TechnicalAccessResource_TechnicalConnectionId_ExternalScope_ExternalReferenceType_ExternalReference",
                schema: "sataxis",
                table: "TechnicalAccessResource",
                columns: new[] { "TechnicalConnectionId", "ExternalScope", "ExternalReferenceType", "ExternalReference" },
                unique: true,
                filter: "[IsDeleted] = 0 AND [ExternalReference] <> N''");

            migrationBuilder.CreateIndex(
                name: "IX_TechnicalAccessResource_TechnicalConnectionId_ResolvedExternalReferenceType_ResolvedExternalReference",
                schema: "sataxis",
                table: "TechnicalAccessResource",
                columns: new[] { "TechnicalConnectionId", "ResolvedExternalReferenceType", "ResolvedExternalReference" },
                unique: true,
                filter: "[IsDeleted] = 0 AND [ResolvedExternalReference] <> N''");

            migrationBuilder.CreateIndex(
                name: "IX_TechnicalPermission_BusinessApplicationId_ConnectorId_Code",
                schema: "sataxis",
                table: "TechnicalPermission",
                columns: new[] { "BusinessApplicationId", "ConnectorId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TechnicalPermission_ConnectorId",
                schema: "sataxis",
                table: "TechnicalPermission",
                column: "ConnectorId",
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_TechnicalPermission_PublicId",
                schema: "sataxis",
                table: "TechnicalPermission",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TechnicalPermission_TechnicalAccessResourceId",
                schema: "sataxis",
                table: "TechnicalPermission",
                column: "TechnicalAccessResourceId",
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_TechnicalPermissionOperation_TechnicalPermissionId_OperationType",
                schema: "sataxis",
                table: "TechnicalPermissionOperation",
                columns: new[] { "TechnicalPermissionId", "OperationType" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_TechnicalPlatform_Code",
                schema: "sataxis",
                table: "TechnicalPlatform",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TechnicalPlatform_FunctionalOwnerPersonId",
                schema: "sataxis",
                table: "TechnicalPlatform",
                column: "FunctionalOwnerPersonId");

            migrationBuilder.CreateIndex(
                name: "IX_TechnicalPlatform_PublicId",
                schema: "sataxis",
                table: "TechnicalPlatform",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TechnicalPlatform_SecurityOwnerPersonId",
                schema: "sataxis",
                table: "TechnicalPlatform",
                column: "SecurityOwnerPersonId");

            migrationBuilder.CreateIndex(
                name: "IX_TechnicalPlatform_TechnicalOwnerPersonId",
                schema: "sataxis",
                table: "TechnicalPlatform",
                column: "TechnicalOwnerPersonId");

            migrationBuilder.CreateIndex(
                name: "IX_TechnicalRole_ConnectorId",
                schema: "sataxis",
                table: "TechnicalRole",
                column: "ConnectorId",
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_TechnicalRole_PublicId",
                schema: "sataxis",
                table: "TechnicalRole",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TechnicalRole_TechnicalAccessResourceId",
                schema: "sataxis",
                table: "TechnicalRole",
                column: "TechnicalAccessResourceId",
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_TechnicalRole_BusinessApplicationId_ConnectorId_Code",
                schema: "sataxis",
                table: "TechnicalRole",
                columns: new[] { "BusinessApplicationId", "ConnectorId", "Code" },
                unique: true, filter: "[MaterializationMode] = N'PlatformEntitlement'");

                        migrationBuilder.CreateIndex(
                name: "IX_TechnicalRole_Code",
                schema: "sataxis",
                table: "TechnicalRole",
                column: "Code",
                unique: true, filter: "[MaterializationMode] = N'LogicalContainer'");

            migrationBuilder.CreateIndex(
                name: "IX_TechnicalRoleComposition_ContributingTechnicalRoleId",
                schema: "sataxis",
                table: "TechnicalRoleComposition",
                column: "ContributingTechnicalRoleId").Annotation("SqlServer:Include", new[] { "ReceivingTechnicalRoleId" });

            migrationBuilder.CreateIndex(
                name: "IX_TechnicalRoleComposition_ReceivingTechnicalRoleId_ContributingTechnicalRoleId",
                schema: "sataxis",
                table: "TechnicalRoleComposition",
                columns: new[] { "ReceivingTechnicalRoleId", "ContributingTechnicalRoleId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TechnicalRoleOperation_TechnicalRoleId_OperationType",
                schema: "sataxis",
                table: "TechnicalRoleOperation",
                columns: new[] { "TechnicalRoleId", "OperationType" },
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_TechnicalRolePermission_TechnicalPermissionId",
                schema: "sataxis",
                table: "TechnicalRolePermission",
                column: "TechnicalPermissionId");

            migrationBuilder.CreateIndex(
                name: "IX_TechnicalRolePermission_TechnicalRoleId_TechnicalPermissionId",
                schema: "sataxis",
                table: "TechnicalRolePermission",
                columns: new[] { "TechnicalRoleId", "TechnicalPermissionId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_WorkerControlCommand_CommandType_Status",
                schema: "sataxis",
                table: "WorkerControlCommand",
                columns: new[] { "CommandType", "Status" },
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_WorkerControlCommand_RequestedBySysUserId",
                schema: "sataxis",
                table: "WorkerControlCommand",
                column: "RequestedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_WorkerControlCommand_Status_RequestedAt",
                schema: "sataxis",
                table: "WorkerControlCommand",
                columns: new[] { "Status", "RequestedAt" },
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_WorkerNode_Status_LastHeartbeatAt",
                schema: "sataxis",
                table: "WorkerNode",
                columns: new[] { "Status", "LastHeartbeatAt" },
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_WorkerNode_WorkerName",
                schema: "sataxis",
                table: "WorkerNode",
                column: "WorkerName",
                unique: true,
                filter: "[IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_AccessRemediationApproval_AccessRemediationTaskId",
                schema: "sataxis",
                table: "AccessRemediationApproval",
                column: "AccessRemediationTaskId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessRemediationEvidence_AccessRemediationTaskId",
                schema: "sataxis",
                table: "AccessRemediationEvidence",
                column: "AccessRemediationTaskId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessRemediationTask_AccessDeviationId",
                schema: "sataxis",
                table: "AccessRemediationTask",
                column: "AccessDeviationId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessRemediationTask_AccountId",
                schema: "sataxis",
                table: "AccessRemediationTask",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessRemediationTask_ApplicationConnectorAccountRecipientId",
                schema: "sataxis",
                table: "AccessRemediationTask",
                column: "ApplicationConnectorAccountRecipientId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessRemediationTask_BusinessApplicationId",
                schema: "sataxis",
                table: "AccessRemediationTask",
                column: "BusinessApplicationId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessRemediationTask_CertificationCampaignId",
                schema: "sataxis",
                table: "AccessRemediationTask",
                column: "CertificationCampaignId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessRemediationTask_CertificationItemId",
                schema: "sataxis",
                table: "AccessRemediationTask",
                column: "CertificationItemId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessRemediationTask_PersonId",
                schema: "sataxis",
                table: "AccessRemediationTask",
                column: "PersonId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessRemediationTask_TechnicalPermissionId",
                schema: "sataxis",
                table: "AccessRemediationTask",
                column: "TechnicalPermissionId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessRemediationTask_TechnicalPlatformId",
                schema: "sataxis",
                table: "AccessRemediationTask",
                column: "TechnicalPlatformId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessRemediationTask_TechnicalRoleId",
                schema: "sataxis",
                table: "AccessRemediationTask",
                column: "TechnicalRoleId");

            migrationBuilder.CreateIndex(
                name: "IX_AutomatedRemediationRun_AccessRemediationTaskId",
                schema: "sataxis",
                table: "AutomatedRemediationRun",
                column: "AccessRemediationTaskId");

            migrationBuilder.CreateIndex(
                name: "IX_AutomatedRemediationRun_ConnectorId",
                schema: "sataxis",
                table: "AutomatedRemediationRun",
                column: "ConnectorId");

            migrationBuilder.AddForeignKey(
                name: "FK_LaborRoleTechnicalPermissionRequirement_LaborRole_LaborRoleId",
                schema: "sataxis",
                table: "LaborRoleTechnicalPermissionRequirement",
                column: "LaborRoleId",
                principalSchema: "sataxis",
                principalTable: "LaborRole",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_LaborRoleTechnicalPermissionRequirement_TechnicalPermission_TechnicalPermissionId",
                schema: "sataxis",
                table: "LaborRoleTechnicalPermissionRequirement",
                column: "TechnicalPermissionId",
                principalSchema: "sataxis",
                principalTable: "TechnicalPermission",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_LaborRoleTechnicalRoleRequirement_LaborRole_LaborRoleId",
                schema: "sataxis",
                table: "LaborRoleTechnicalRoleRequirement",
                column: "LaborRoleId",
                principalSchema: "sataxis",
                principalTable: "LaborRole",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_LaborRoleTechnicalRoleRequirement_TechnicalRole_TechnicalRoleId",
                schema: "sataxis",
                table: "LaborRoleTechnicalRoleRequirement",
                column: "TechnicalRoleId",
                principalSchema: "sataxis",
                principalTable: "TechnicalRole",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_PersonAdditionalLaborRoleAssignment_LaborRole_LaborRoleId",
                schema: "sataxis",
                table: "PersonAdditionalLaborRoleAssignment",
                column: "LaborRoleId",
                principalSchema: "sataxis",
                principalTable: "LaborRole",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_PersonAdditionalLaborRoleAssignment_Person_PersonId",
                schema: "sataxis",
                table: "PersonAdditionalLaborRoleAssignment",
                column: "PersonId",
                principalSchema: "sataxis",
                principalTable: "Person",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_PositionLaborRole_LaborRole_LaborRoleId",
                schema: "sataxis",
                table: "PositionLaborRole",
                column: "LaborRoleId",
                principalSchema: "sataxis",
                principalTable: "LaborRole",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_PositionLaborRole_Position_PositionId",
                schema: "sataxis",
                table: "PositionLaborRole",
                column: "PositionId",
                principalSchema: "sataxis",
                principalTable: "Position",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_Notification_SysUser_RecipientSysUserId",
                schema: "sataxis",
                table: "Notification",
                column: "RecipientSysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_ReportRun_ReportDefinition_ReportDefinitionId",
                schema: "sataxis",
                table: "ReportRun",
                column: "ReportDefinitionId",
                principalSchema: "sataxis",
                principalTable: "ReportDefinition",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SysGroupRole_SysGroup_SysGroupId",
                schema: "sataxis",
                table: "SysGroupRole",
                column: "SysGroupId",
                principalSchema: "sataxis",
                principalTable: "SysGroup",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SysGroupRole_SysRole_SysRoleId",
                schema: "sataxis",
                table: "SysGroupRole",
                column: "SysRoleId",
                principalSchema: "sataxis",
                principalTable: "SysRole",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SysUserGroup_SysGroup_SysGroupId",
                schema: "sataxis",
                table: "SysUserGroup",
                column: "SysGroupId",
                principalSchema: "sataxis",
                principalTable: "SysGroup",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SysUserGroup_SysUser_SysUserId",
                schema: "sataxis",
                table: "SysUserGroup",
                column: "SysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SysUserRole_SysRole_SysRoleId",
                schema: "sataxis",
                table: "SysUserRole",
                column: "SysRoleId",
                principalSchema: "sataxis",
                principalTable: "SysRole",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SysUserRole_SysUser_SysUserId",
                schema: "sataxis",
                table: "SysUserRole",
                column: "SysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AgileStructureRoleConfiguration_ExecutionQueueItem",
                schema: "sataxis",
                table: "AgileStructureRoleConfiguration",
                column: "ExecutionQueueItemId",
                principalSchema: "sataxis",
                principalTable: "ExecutionQueueItem",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_PersonAgileRoleAssignment_RequestedBySysUser",
                schema: "sataxis",
                table: "PersonAgileRoleAssignment",
                column: "RequestedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_WorkerControlCommand_RequestedBySysUser",
                schema: "sataxis",
                table: "WorkerControlCommand",
                column: "RequestedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_ExecutionQueueItem_RequestedBySysUser",
                schema: "sataxis",
                table: "ExecutionQueueItem",
                column: "RequestedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_ExecutionQueueItem_Predecessor",
                schema: "sataxis",
                table: "ExecutionQueueItem",
                column: "PredecessorExecutionQueueItemId",
                principalSchema: "sataxis",
                principalTable: "ExecutionQueueItem",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_ExecutionQueueItem_Parent",
                schema: "sataxis",
                table: "ExecutionQueueItem",
                column: "ParentExecutionQueueItemId",
                principalSchema: "sataxis",
                principalTable: "ExecutionQueueItem",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_ExecutionQueueItem_WaitingFor",
                schema: "sataxis",
                table: "ExecutionQueueItem",
                column: "WaitingForExecutionQueueItemId",
                principalSchema: "sataxis",
                principalTable: "ExecutionQueueItem",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_ExecutionQueueItemLog_ExecutionQueueItem",
                schema: "sataxis",
                table: "ExecutionQueueItemLog",
                column: "ExecutionQueueItemId",
                principalSchema: "sataxis",
                principalTable: "ExecutionQueueItem",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_Account_Person",
                schema: "sataxis",
                table: "Account",
                column: "PersonId",
                principalSchema: "sataxis",
                principalTable: "Person",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_Account_TechnicalPlatform",
                schema: "sataxis",
                table: "Account",
                column: "TechnicalPlatformId",
                principalSchema: "sataxis",
                principalTable: "TechnicalPlatform",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_TechnicalAccessResource_BusinessApplication",
                schema: "sataxis",
                table: "TechnicalAccessResource",
                column: "BusinessApplicationId",
                principalSchema: "sataxis",
                principalTable: "BusinessApplication",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_TechnicalAccessResource_ParentTechnicalAccessResource",
                schema: "sataxis",
                table: "TechnicalAccessResource",
                column: "ParentTechnicalAccessResourceId",
                principalSchema: "sataxis",
                principalTable: "TechnicalAccessResource",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_TechnicalAccessResource_TechnicalConnection",
                schema: "sataxis",
                table: "TechnicalAccessResource",
                column: "TechnicalConnectionId",
                principalSchema: "sataxis",
                principalTable: "TechnicalConnection",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_PersonAdditionalLaborRoleAssignment_SecurityMatrixVersion_SourceMatrixVersionId",
                schema: "sataxis",
                table: "PersonAdditionalLaborRoleAssignment",
                column: "SourceMatrixVersionId",
                principalSchema: "sataxis",
                principalTable: "SecurityMatrixVersion",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_PersonOrganizationalAssignment_SecurityMatrixVersion_SourceMatrixVersionId",
                schema: "sataxis",
                table: "PersonOrganizationalAssignment",
                column: "SourceMatrixVersionId",
                principalSchema: "sataxis",
                principalTable: "SecurityMatrixVersion",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SecurityMatrix_OrganizationUnit_OrganizationUnitId",
                schema: "sataxis",
                table: "SecurityMatrix",
                column: "OrganizationUnitId",
                principalSchema: "sataxis",
                principalTable: "OrganizationUnit",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SecurityMatrixRow_OrganizationUnit_OrganizationUnitId",
                schema: "sataxis",
                table: "SecurityMatrixRow",
                column: "OrganizationUnitId",
                principalSchema: "sataxis",
                principalTable: "OrganizationUnit",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SecurityMatrixRow_Position_PositionId",
                schema: "sataxis",
                table: "SecurityMatrixRow",
                column: "PositionId",
                principalSchema: "sataxis",
                principalTable: "Position",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SecurityMatrixRow_TechnicalAccessResource_TechnicalAccessResourceId",
                schema: "sataxis",
                table: "SecurityMatrixRow",
                column: "TechnicalAccessResourceId",
                principalSchema: "sataxis",
                principalTable: "TechnicalAccessResource",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.CreateIndex(
                name: "IX_AccountTechnicalRoleAssignmentSource_RequestedTechnicalRoleId",
                schema: "sataxis",
                table: "AccountTechnicalRoleAssignmentSource",
                column: "RequestedTechnicalRoleId");

            migrationBuilder.CreateIndex(
                name: "IX_AccountTechnicalPermissionAssignmentSource_RequestedTechnicalRoleId",
                schema: "sataxis",
                table: "AccountTechnicalPermissionAssignmentSource",
                column: "RequestedTechnicalRoleId");

            migrationBuilder.AddForeignKey(
                name: "FK_AccountTechnicalPermissionAssignment_Account",
                schema: "sataxis",
                table: "AccountTechnicalPermissionAssignment",
                column: "AccountId",
                principalSchema: "sataxis",
                principalTable: "Account",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AccountTechnicalPermissionAssignment_TechnicalPermission",
                schema: "sataxis",
                table: "AccountTechnicalPermissionAssignment",
                column: "TechnicalPermissionId",
                principalSchema: "sataxis",
                principalTable: "TechnicalPermission",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AccountTechnicalPermissionAssignmentSource_RequestedTechnicalRole",
                schema: "sataxis",
                table: "AccountTechnicalPermissionAssignmentSource",
                column: "RequestedTechnicalRoleId",
                principalSchema: "sataxis",
                principalTable: "TechnicalRole",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AccountTechnicalRoleAssignment_Account",
                schema: "sataxis",
                table: "AccountTechnicalRoleAssignment",
                column: "AccountId",
                principalSchema: "sataxis",
                principalTable: "Account",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AccountTechnicalRoleAssignment_TechnicalRole",
                schema: "sataxis",
                table: "AccountTechnicalRoleAssignment",
                column: "TechnicalRoleId",
                principalSchema: "sataxis",
                principalTable: "TechnicalRole",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AccountTechnicalRoleAssignmentSource_RequestedTechnicalRole",
                schema: "sataxis",
                table: "AccountTechnicalRoleAssignmentSource",
                column: "RequestedTechnicalRoleId",
                principalSchema: "sataxis",
                principalTable: "TechnicalRole",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_TechnicalConnection_TechnicalPlatform",
                schema: "sataxis",
                table: "TechnicalConnection",
                column: "TechnicalPlatformId",
                principalSchema: "sataxis",
                principalTable: "TechnicalPlatform",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_TechnicalConnectionParameter_TechnicalConnection",
                schema: "sataxis",
                table: "TechnicalConnectionParameter",
                column: "TechnicalConnectionId",
                principalSchema: "sataxis",
                principalTable: "TechnicalConnection",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_Connector_TechnicalConnection",
                schema: "sataxis",
                table: "Connector",
                column: "TechnicalConnectionId",
                principalSchema: "sataxis",
                principalTable: "TechnicalConnection",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_ConnectorRun_Connector",
                schema: "sataxis",
                table: "ConnectorRun",
                column: "ConnectorId",
                principalSchema: "sataxis",
                principalTable: "Connector",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_ConnectorRun_TechnicalConnection",
                schema: "sataxis",
                table: "ConnectorRun",
                column: "TechnicalConnectionId",
                principalSchema: "sataxis",
                principalTable: "TechnicalConnection",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_ConnectorRun_TechnicalPlatform",
                schema: "sataxis",
                table: "ConnectorRun",
                column: "TechnicalPlatformId",
                principalSchema: "sataxis",
                principalTable: "TechnicalPlatform",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_ConnectorRunLog_ConnectorRun",
                schema: "sataxis",
                table: "ConnectorRunLog",
                column: "ConnectorRunId",
                principalSchema: "sataxis",
                principalTable: "ConnectorRun",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_ConnectorRawSnapshot_ConnectorRun",
                schema: "sataxis",
                table: "ConnectorRawSnapshot",
                column: "ConnectorRunId",
                principalSchema: "sataxis",
                principalTable: "ConnectorRun",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_ConnectorSyncError_ConnectorRun",
                schema: "sataxis",
                table: "ConnectorSyncError",
                column: "ConnectorRunId",
                principalSchema: "sataxis",
                principalTable: "ConnectorRun",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_ConnectorSyncWarning_ConnectorRun",
                schema: "sataxis",
                table: "ConnectorSyncWarning",
                column: "ConnectorRunId",
                principalSchema: "sataxis",
                principalTable: "ConnectorRun",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_DetectedIdentity_ConnectorRun",
                schema: "sataxis",
                table: "DetectedIdentity",
                column: "ConnectorRunId",
                principalSchema: "sataxis",
                principalTable: "ConnectorRun",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_DetectedAccount_ConnectorRun",
                schema: "sataxis",
                table: "DetectedAccount",
                column: "ConnectorRunId",
                principalSchema: "sataxis",
                principalTable: "ConnectorRun",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_DetectedTechnicalAccess_ConnectorRun",
                schema: "sataxis",
                table: "DetectedTechnicalAccess",
                column: "ConnectorRunId",
                principalSchema: "sataxis",
                principalTable: "ConnectorRun",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AccessReconciliationRun_ConnectorRun",
                schema: "sataxis",
                table: "AccessReconciliationRun",
                column: "ConnectorRunId",
                principalSchema: "sataxis",
                principalTable: "ConnectorRun",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AccessReconciliationResult_AccessReconciliationRun",
                schema: "sataxis",
                table: "AccessReconciliationResult",
                column: "AccessReconciliationRunId",
                principalSchema: "sataxis",
                principalTable: "AccessReconciliationRun",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AccessReconciliationResult_DetectedTechnicalAccess",
                schema: "sataxis",
                table: "AccessReconciliationResult",
                column: "DetectedTechnicalAccessId",
                principalSchema: "sataxis",
                principalTable: "DetectedTechnicalAccess",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AccessReconciliationResult_Account",
                schema: "sataxis",
                table: "AccessReconciliationResult",
                column: "AccountId",
                principalSchema: "sataxis",
                principalTable: "Account",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AccessReconciliationResult_BusinessApplication",
                schema: "sataxis",
                table: "AccessReconciliationResult",
                column: "BusinessApplicationId",
                principalSchema: "sataxis",
                principalTable: "BusinessApplication",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AccessReconciliationResult_Person",
                schema: "sataxis",
                table: "AccessReconciliationResult",
                column: "PersonId",
                principalSchema: "sataxis",
                principalTable: "Person",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AccessReconciliationResult_TechnicalPermission",
                schema: "sataxis",
                table: "AccessReconciliationResult",
                column: "TechnicalPermissionId",
                principalSchema: "sataxis",
                principalTable: "TechnicalPermission",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AccessReconciliationResult_TechnicalPlatform",
                schema: "sataxis",
                table: "AccessReconciliationResult",
                column: "TechnicalPlatformId",
                principalSchema: "sataxis",
                principalTable: "TechnicalPlatform",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AccessReconciliationResult_TechnicalRole",
                schema: "sataxis",
                table: "AccessReconciliationResult",
                column: "TechnicalRoleId",
                principalSchema: "sataxis",
                principalTable: "TechnicalRole",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_DetectedAccount_Account",
                schema: "sataxis",
                table: "DetectedAccount",
                column: "AccountId",
                principalSchema: "sataxis",
                principalTable: "Account",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_DetectedAccount_Person",
                schema: "sataxis",
                table: "DetectedAccount",
                column: "PersonId",
                principalSchema: "sataxis",
                principalTable: "Person",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_DetectedIdentity_Person",
                schema: "sataxis",
                table: "DetectedIdentity",
                column: "PersonId",
                principalSchema: "sataxis",
                principalTable: "Person",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_DetectedTechnicalAccess_Account",
                schema: "sataxis",
                table: "DetectedTechnicalAccess",
                column: "AccountId",
                principalSchema: "sataxis",
                principalTable: "Account",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_DetectedTechnicalAccess_BusinessApplication",
                schema: "sataxis",
                table: "DetectedTechnicalAccess",
                column: "BusinessApplicationId",
                principalSchema: "sataxis",
                principalTable: "BusinessApplication",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_DetectedTechnicalAccess_TechnicalRole",
                schema: "sataxis",
                table: "DetectedTechnicalAccess",
                column: "TechnicalRoleId",
                principalSchema: "sataxis",
                principalTable: "TechnicalRole",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_DetectedTechnicalAccess_TechnicalPermission",
                schema: "sataxis",
                table: "DetectedTechnicalAccess",
                column: "TechnicalPermissionId",
                principalSchema: "sataxis",
                principalTable: "TechnicalPermission",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_DetectedTechnicalAccess_Person",
                schema: "sataxis",
                table: "DetectedTechnicalAccess",
                column: "PersonId",
                principalSchema: "sataxis",
                principalTable: "Person",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_DetectedTechnicalAccess_TechnicalPlatform",
                schema: "sataxis",
                table: "DetectedTechnicalAccess",
                column: "TechnicalPlatformId",
                principalSchema: "sataxis",
                principalTable: "TechnicalPlatform",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AccessPolicyException_AccessDeviation",
                schema: "sataxis",
                table: "AccessPolicyException",
                column: "AccessDeviationId",
                principalSchema: "sataxis",
                principalTable: "AccessDeviation",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SoDRule_BusinessApplication",
                schema: "sataxis",
                table: "SoDRule",
                column: "BusinessApplicationId",
                principalSchema: "sataxis",
                principalTable: "BusinessApplication",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SoDRule_FirstTechnicalPermission",
                schema: "sataxis",
                table: "SoDRule",
                column: "FirstTechnicalPermissionId",
                principalSchema: "sataxis",
                principalTable: "TechnicalPermission",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SoDRule_FirstTechnicalRole",
                schema: "sataxis",
                table: "SoDRule",
                column: "FirstTechnicalRoleId",
                principalSchema: "sataxis",
                principalTable: "TechnicalRole",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SoDRule_SecondTechnicalPermission",
                schema: "sataxis",
                table: "SoDRule",
                column: "SecondTechnicalPermissionId",
                principalSchema: "sataxis",
                principalTable: "TechnicalPermission",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SoDRule_SecondTechnicalRole",
                schema: "sataxis",
                table: "SoDRule",
                column: "SecondTechnicalRoleId",
                principalSchema: "sataxis",
                principalTable: "TechnicalRole",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SoDRule_SuggestedBySecurityMatrixVersion",
                schema: "sataxis",
                table: "SoDRule",
                column: "SuggestedBySecurityMatrixVersionId",
                principalSchema: "sataxis",
                principalTable: "SecurityMatrixVersion",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SoDRule_TechnicalPlatform",
                schema: "sataxis",
                table: "SoDRule",
                column: "TechnicalPlatformId",
                principalSchema: "sataxis",
                principalTable: "TechnicalPlatform",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SoDViolation_AccessDeviation",
                schema: "sataxis",
                table: "SoDViolation",
                column: "AccessDeviationId",
                principalSchema: "sataxis",
                principalTable: "AccessDeviation",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SoDViolation_Account",
                schema: "sataxis",
                table: "SoDViolation",
                column: "AccountId",
                principalSchema: "sataxis",
                principalTable: "Account",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SoDViolation_BusinessApplication",
                schema: "sataxis",
                table: "SoDViolation",
                column: "BusinessApplicationId",
                principalSchema: "sataxis",
                principalTable: "BusinessApplication",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SoDViolation_Person",
                schema: "sataxis",
                table: "SoDViolation",
                column: "PersonId",
                principalSchema: "sataxis",
                principalTable: "Person",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SoDViolation_SoDRule",
                schema: "sataxis",
                table: "SoDViolation",
                column: "SoDRuleId",
                principalSchema: "sataxis",
                principalTable: "SoDRule",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SoDViolation_TechnicalPlatform",
                schema: "sataxis",
                table: "SoDViolation",
                column: "TechnicalPlatformId",
                principalSchema: "sataxis",
                principalTable: "TechnicalPlatform",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AccessRemediationEvidence_AccessRemediationTask",
                schema: "sataxis",
                table: "AccessRemediationEvidence",
                column: "AccessRemediationTaskId",
                principalSchema: "sataxis",
                principalTable: "AccessRemediationTask",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AccessRemediationTask_AccessDeviation",
                schema: "sataxis",
                table: "AccessRemediationTask",
                column: "AccessDeviationId",
                principalSchema: "sataxis",
                principalTable: "AccessDeviation",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AccessRemediationTask_CertificationCampaign",
                schema: "sataxis",
                table: "AccessRemediationTask",
                column: "CertificationCampaignId",
                principalSchema: "sataxis",
                principalTable: "CertificationCampaign",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AccessRemediationTask_CertificationItem",
                schema: "sataxis",
                table: "AccessRemediationTask",
                column: "CertificationItemId",
                principalSchema: "sataxis",
                principalTable: "CertificationItem",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AccessRemediationTask_TechnicalPlatform",
                schema: "sataxis",
                table: "AccessRemediationTask",
                column: "TechnicalPlatformId",
                principalSchema: "sataxis",
                principalTable: "TechnicalPlatform",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AccessRemediationTask_BusinessApplication",
                schema: "sataxis",
                table: "AccessRemediationTask",
                column: "BusinessApplicationId",
                principalSchema: "sataxis",
                principalTable: "BusinessApplication",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AccessRemediationTask_Person",
                schema: "sataxis",
                table: "AccessRemediationTask",
                column: "PersonId",
                principalSchema: "sataxis",
                principalTable: "Person",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AccessRemediationTask_Account",
                schema: "sataxis",
                table: "AccessRemediationTask",
                column: "AccountId",
                principalSchema: "sataxis",
                principalTable: "Account",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AccessRemediationTask_TechnicalRole",
                schema: "sataxis",
                table: "AccessRemediationTask",
                column: "TechnicalRoleId",
                principalSchema: "sataxis",
                principalTable: "TechnicalRole",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AccessRemediationTask_TechnicalPermission",
                schema: "sataxis",
                table: "AccessRemediationTask",
                column: "TechnicalPermissionId",
                principalSchema: "sataxis",
                principalTable: "TechnicalPermission",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AutomatedRemediationRun_AccessRemediationTask",
                schema: "sataxis",
                table: "AutomatedRemediationRun",
                column: "AccessRemediationTaskId",
                principalSchema: "sataxis",
                principalTable: "AccessRemediationTask",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AutomatedRemediationRun_Connector",
                schema: "sataxis",
                table: "AutomatedRemediationRun",
                column: "ConnectorId",
                principalSchema: "sataxis",
                principalTable: "Connector",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_PlatformAccessChangeEvidence_ExecutionQueueItem",
                schema: "sataxis",
                table: "PlatformAccessChangeEvidence",
                column: "ExecutionQueueItemId",
                principalSchema: "sataxis",
                principalTable: "ExecutionQueueItem",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_PlatformAccessChangeEvidence_AccessRemediationTask",
                schema: "sataxis",
                table: "PlatformAccessChangeEvidence",
                column: "AccessRemediationTaskId",
                principalSchema: "sataxis",
                principalTable: "AccessRemediationTask",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_PlatformAccessChangeEvidence_Connector",
                schema: "sataxis",
                table: "PlatformAccessChangeEvidence",
                column: "ConnectorId",
                principalSchema: "sataxis",
                principalTable: "Connector",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_PlatformAccessChangeEvidence_Person",
                schema: "sataxis",
                table: "PlatformAccessChangeEvidence",
                column: "PersonId",
                principalSchema: "sataxis",
                principalTable: "Person",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_PlatformAccessChangeEvidence_Account",
                schema: "sataxis",
                table: "PlatformAccessChangeEvidence",
                column: "AccountId",
                principalSchema: "sataxis",
                principalTable: "Account",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_PlatformAccessChangeEvidence_TechnicalRole",
                schema: "sataxis",
                table: "PlatformAccessChangeEvidence",
                column: "TechnicalRoleId",
                principalSchema: "sataxis",
                principalTable: "TechnicalRole",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_PlatformAccessChangeEvidence_TechnicalPermission",
                schema: "sataxis",
                table: "PlatformAccessChangeEvidence",
                column: "TechnicalPermissionId",
                principalSchema: "sataxis",
                principalTable: "TechnicalPermission",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_MatrixTemplate_BusinessApplication_BusinessApplicationId",
                schema: "sataxis",
                table: "MatrixTemplate",
                column: "BusinessApplicationId",
                principalSchema: "sataxis",
                principalTable: "BusinessApplication",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_MatrixTemplate_TechnicalPlatform_TechnicalPlatformId",
                schema: "sataxis",
                table: "MatrixTemplate",
                column: "TechnicalPlatformId",
                principalSchema: "sataxis",
                principalTable: "TechnicalPlatform",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_MatrixTemplateField_MatrixTemplate_MatrixTemplateId",
                schema: "sataxis",
                table: "MatrixTemplateField",
                column: "MatrixTemplateId",
                principalSchema: "sataxis",
                principalTable: "MatrixTemplate",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_MatrixImportBatch_MatrixTemplate_TemplateId",
                schema: "sataxis",
                table: "MatrixImportBatch",
                column: "TemplateId",
                principalSchema: "sataxis",
                principalTable: "MatrixTemplate",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_MatrixImportBatch_SecurityMatrix_MatrixId_MatrixGroupId",
                schema: "sataxis",
                table: "MatrixImportBatch",
                columns: new[] { "MatrixId", "MatrixGroupId" },
                principalSchema: "sataxis",
                principalTable: "SecurityMatrix",
                principalColumns: new[] { "Id", "MatrixGroupId" },
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_MatrixImportBatch_SecurityMatrixVersion_CreatedVersionId",
                schema: "sataxis",
                table: "MatrixImportBatch",
                column: "CreatedVersionId",
                principalSchema: "sataxis",
                principalTable: "SecurityMatrixVersion",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_MatrixImportCommit_MatrixImportBatch_BatchId",
                schema: "sataxis",
                table: "MatrixImportCommit",
                column: "BatchId",
                principalSchema: "sataxis",
                principalTable: "MatrixImportBatch",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_MatrixImportCommit_SecurityMatrix_SecurityMatrixId",
                schema: "sataxis",
                table: "MatrixImportCommit",
                column: "SecurityMatrixId",
                principalSchema: "sataxis",
                principalTable: "SecurityMatrix",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_MatrixImportCommit_SecurityMatrixVersion_SecurityMatrixVersionId",
                schema: "sataxis",
                table: "MatrixImportCommit",
                column: "SecurityMatrixVersionId",
                principalSchema: "sataxis",
                principalTable: "SecurityMatrixVersion",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_MatrixImportChange_MatrixImportBatch_BatchId",
                schema: "sataxis",
                table: "MatrixImportChange",
                column: "BatchId",
                principalSchema: "sataxis",
                principalTable: "MatrixImportBatch",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_MatrixImportChange_SecurityMatrix_SecurityMatrixId",
                schema: "sataxis",
                table: "MatrixImportChange",
                column: "SecurityMatrixId",
                principalSchema: "sataxis",
                principalTable: "SecurityMatrix",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_MatrixImportChange_SecurityMatrixVersion_PreviousVersionId",
                schema: "sataxis",
                table: "MatrixImportChange",
                column: "PreviousVersionId",
                principalSchema: "sataxis",
                principalTable: "SecurityMatrixVersion",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_MatrixImportChange_SecurityMatrixVersion_NewVersionId",
                schema: "sataxis",
                table: "MatrixImportChange",
                column: "NewVersionId",
                principalSchema: "sataxis",
                principalTable: "SecurityMatrixVersion",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_MatrixImportRow_MatrixImportBatch_BatchId",
                schema: "sataxis",
                table: "MatrixImportRow",
                column: "BatchId",
                principalSchema: "sataxis",
                principalTable: "MatrixImportBatch",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_MatrixImportWarning_MatrixImportBatch_BatchId",
                schema: "sataxis",
                table: "MatrixImportWarning",
                column: "BatchId",
                principalSchema: "sataxis",
                principalTable: "MatrixImportBatch",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SecurityMatrixVersion_SecurityMatrix_SecurityMatrixId",
                schema: "sataxis",
                table: "SecurityMatrixVersion",
                column: "SecurityMatrixId",
                principalSchema: "sataxis",
                principalTable: "SecurityMatrix",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SecurityMatrixVersion_SecurityMatrixVersion_CreatedFromVersionId_SecurityMatrixId",
                schema: "sataxis",
                table: "SecurityMatrixVersion",
                columns: new[] { "CreatedFromVersionId", "SecurityMatrixId" },
                principalSchema: "sataxis",
                principalTable: "SecurityMatrixVersion",
                principalColumns: new[] { "Id", "SecurityMatrixId" },
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SecurityMatrixApproval_SecurityMatrix_SecurityMatrixId",
                schema: "sataxis",
                table: "SecurityMatrixApproval",
                column: "SecurityMatrixId",
                principalSchema: "sataxis",
                principalTable: "SecurityMatrix",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SecurityMatrixApproval_SecurityMatrixVersion_SecurityMatrixVersionId_SecurityMatrixId",
                schema: "sataxis",
                table: "SecurityMatrixApproval",
                columns: new[] { "SecurityMatrixVersionId", "SecurityMatrixId" },
                principalSchema: "sataxis",
                principalTable: "SecurityMatrixVersion",
                principalColumns: new[] { "Id", "SecurityMatrixId" },
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SecurityMatrixApproval_SysUser_ApproverSysUserId",
                schema: "sataxis",
                table: "SecurityMatrixApproval",
                column: "ApproverSysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AccessReconciliationRun_SecurityMatrix_SecurityMatrixId",
                schema: "sataxis",
                table: "AccessReconciliationRun",
                column: "SecurityMatrixId",
                principalSchema: "sataxis",
                principalTable: "SecurityMatrix",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AccessReconciliationRun_SecurityMatrixVersion_SecurityMatrixVersionId_SecurityMatrixId",
                schema: "sataxis",
                table: "AccessReconciliationRun",
                columns: new[] { "SecurityMatrixVersionId", "SecurityMatrixId" },
                principalSchema: "sataxis",
                principalTable: "SecurityMatrixVersion",
                principalColumns: new[] { "Id", "SecurityMatrixId" },
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SecurityMatrix_BusinessApplication_BusinessApplicationId",
                schema: "sataxis",
                table: "SecurityMatrix",
                column: "BusinessApplicationId",
                principalSchema: "sataxis",
                principalTable: "BusinessApplication",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SecurityMatrix_SecurityMatrixVersion_CurrentVersionId_Id",
                schema: "sataxis",
                table: "SecurityMatrix",
                columns: new[] { "CurrentVersionId", "Id" },
                principalSchema: "sataxis",
                principalTable: "SecurityMatrixVersion",
                principalColumns: new[] { "Id", "SecurityMatrixId" },
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SecurityMatrix_SecurityMatrixVersion_PublishedVersionId_Id",
                schema: "sataxis",
                table: "SecurityMatrix",
                columns: new[] { "PublishedVersionId", "Id" },
                principalSchema: "sataxis",
                principalTable: "SecurityMatrixVersion",
                principalColumns: new[] { "Id", "SecurityMatrixId" },
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SecurityMatrix_TechnicalPlatform_TechnicalPlatformId",
                schema: "sataxis",
                table: "SecurityMatrix",
                column: "TechnicalPlatformId",
                principalSchema: "sataxis",
                principalTable: "TechnicalPlatform",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.CreateIndex(
                name: "IX_SecurityMatrixRow_AccountId",
                schema: "sataxis",
                table: "SecurityMatrixRow",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_SecurityMatrixRow_BusinessApplicationId",
                schema: "sataxis",
                table: "SecurityMatrixRow",
                column: "BusinessApplicationId");

            migrationBuilder.CreateIndex(
                name: "IX_SecurityMatrixRow_PersonId",
                schema: "sataxis",
                table: "SecurityMatrixRow",
                column: "PersonId");

            migrationBuilder.CreateIndex(
                name: "IX_SecurityMatrixRow_SecurityMatrixVersionId_RowNumber",
                schema: "sataxis",
                table: "SecurityMatrixRow",
                columns: new[] { "SecurityMatrixVersionId", "RowNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SecurityMatrixRow_TechnicalPermissionId",
                schema: "sataxis",
                table: "SecurityMatrixRow",
                column: "TechnicalPermissionId");

            migrationBuilder.CreateIndex(
                name: "IX_SecurityMatrixRow_TechnicalPlatformId",
                schema: "sataxis",
                table: "SecurityMatrixRow",
                column: "TechnicalPlatformId");

            migrationBuilder.CreateIndex(
                name: "IX_SecurityMatrixRow_TechnicalRoleId",
                schema: "sataxis",
                table: "SecurityMatrixRow",
                column: "TechnicalRoleId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessReconciliationResult_SecurityMatrixRowId",
                schema: "sataxis",
                table: "AccessReconciliationResult",
                column: "SecurityMatrixRowId");

            migrationBuilder.AddForeignKey(
                name: "FK_AccessReconciliationResult_SecurityMatrixRow",
                schema: "sataxis",
                table: "AccessReconciliationResult",
                column: "SecurityMatrixRowId",
                principalSchema: "sataxis",
                principalTable: "SecurityMatrixRow",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_SecurityMatrixRow_Account_AccountId",
                schema: "sataxis",
                table: "SecurityMatrixRow",
                column: "AccountId",
                principalSchema: "sataxis",
                principalTable: "Account",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_SecurityMatrixRow_BusinessApplication_BusinessApplicationId",
                schema: "sataxis",
                table: "SecurityMatrixRow",
                column: "BusinessApplicationId",
                principalSchema: "sataxis",
                principalTable: "BusinessApplication",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_SecurityMatrixRow_Person_PersonId",
                schema: "sataxis",
                table: "SecurityMatrixRow",
                column: "PersonId",
                principalSchema: "sataxis",
                principalTable: "Person",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_SecurityMatrixRow_SecurityMatrixVersion_SecurityMatrixVersionId",
                schema: "sataxis",
                table: "SecurityMatrixRow",
                column: "SecurityMatrixVersionId",
                principalSchema: "sataxis",
                principalTable: "SecurityMatrixVersion",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_SecurityMatrixRow_TechnicalPermission_TechnicalPermissionId",
                schema: "sataxis",
                table: "SecurityMatrixRow",
                column: "TechnicalPermissionId",
                principalSchema: "sataxis",
                principalTable: "TechnicalPermission",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_SecurityMatrixRow_TechnicalPlatform_TechnicalPlatformId",
                schema: "sataxis",
                table: "SecurityMatrixRow",
                column: "TechnicalPlatformId",
                principalSchema: "sataxis",
                principalTable: "TechnicalPlatform",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_SecurityMatrixRow_TechnicalRole_TechnicalRoleId",
                schema: "sataxis",
                table: "SecurityMatrixRow",
                column: "TechnicalRoleId",
                principalSchema: "sataxis",
                principalTable: "TechnicalRole",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_CertificationEvidencePackageItem_CertificationEvidencePackage",
                schema: "sataxis",
                table: "CertificationEvidencePackageItem",
                column: "CertificationEvidencePackageId",
                principalSchema: "sataxis",
                principalTable: "CertificationEvidencePackage",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_CertificationItem_Account",
                schema: "sataxis",
                table: "CertificationItem",
                column: "AccountId",
                principalSchema: "sataxis",
                principalTable: "Account",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_CertificationItem_BusinessApplication",
                schema: "sataxis",
                table: "CertificationItem",
                column: "BusinessApplicationId",
                principalSchema: "sataxis",
                principalTable: "BusinessApplication",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_CertificationItem_CertificationCampaign",
                schema: "sataxis",
                table: "CertificationItem",
                column: "CertificationCampaignId",
                principalSchema: "sataxis",
                principalTable: "CertificationCampaign",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_CertificationItem_CertificationCampaignRun",
                schema: "sataxis",
                table: "CertificationItem",
                columns: new[] { "CertificationCampaignRunId", "CertificationCampaignId" },
                principalSchema: "sataxis",
                principalTable: "CertificationCampaignRun",
                principalColumns: new[] { "Id", "CertificationCampaignId" });

            migrationBuilder.AddForeignKey(
                name: "FK_CertificationItem_Person",
                schema: "sataxis",
                table: "CertificationItem",
                column: "PersonId",
                principalSchema: "sataxis",
                principalTable: "Person",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_CertificationItem_TechnicalPermission",
                schema: "sataxis",
                table: "CertificationItem",
                column: "TechnicalPermissionId",
                principalSchema: "sataxis",
                principalTable: "TechnicalPermission",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_CertificationItem_TechnicalPlatform",
                schema: "sataxis",
                table: "CertificationItem",
                column: "TechnicalPlatformId",
                principalSchema: "sataxis",
                principalTable: "TechnicalPlatform",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_CertificationItem_TechnicalRole",
                schema: "sataxis",
                table: "CertificationItem",
                column: "TechnicalRoleId",
                principalSchema: "sataxis",
                principalTable: "TechnicalRole",
                principalColumn: "Id");
            migrationBuilder.CreateIndex(
                name: "IX_AccessDeviation_CreatedBySysUserId",
                schema: "sataxis",
                table: "AccessDeviation",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessDeviation_UpdatedBySysUserId",
                schema: "sataxis",
                table: "AccessDeviation",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessDeviation_DeletedBySysUserId",
                schema: "sataxis",
                table: "AccessDeviation",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessGovernancePolicy_CreatedBySysUserId",
                schema: "sataxis",
                table: "AccessGovernancePolicy",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessGovernancePolicy_UpdatedBySysUserId",
                schema: "sataxis",
                table: "AccessGovernancePolicy",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessGovernancePolicy_DeletedBySysUserId",
                schema: "sataxis",
                table: "AccessGovernancePolicy",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessPolicyException_CreatedBySysUserId",
                schema: "sataxis",
                table: "AccessPolicyException",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessPolicyException_UpdatedBySysUserId",
                schema: "sataxis",
                table: "AccessPolicyException",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessPolicyException_DeletedBySysUserId",
                schema: "sataxis",
                table: "AccessPolicyException",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessReconciliationResult_CreatedBySysUserId",
                schema: "sataxis",
                table: "AccessReconciliationResult",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessReconciliationResult_UpdatedBySysUserId",
                schema: "sataxis",
                table: "AccessReconciliationResult",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessReconciliationResult_DeletedBySysUserId",
                schema: "sataxis",
                table: "AccessReconciliationResult",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessReconciliationRun_CreatedBySysUserId",
                schema: "sataxis",
                table: "AccessReconciliationRun",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessReconciliationRun_UpdatedBySysUserId",
                schema: "sataxis",
                table: "AccessReconciliationRun",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessReconciliationRun_DeletedBySysUserId",
                schema: "sataxis",
                table: "AccessReconciliationRun",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessRemediationApproval_CreatedBySysUserId",
                schema: "sataxis",
                table: "AccessRemediationApproval",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessRemediationApproval_UpdatedBySysUserId",
                schema: "sataxis",
                table: "AccessRemediationApproval",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessRemediationApproval_DeletedBySysUserId",
                schema: "sataxis",
                table: "AccessRemediationApproval",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessRemediationEvidence_CreatedBySysUserId",
                schema: "sataxis",
                table: "AccessRemediationEvidence",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessRemediationEvidence_UpdatedBySysUserId",
                schema: "sataxis",
                table: "AccessRemediationEvidence",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessRemediationEvidence_DeletedBySysUserId",
                schema: "sataxis",
                table: "AccessRemediationEvidence",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessRemediationTask_CreatedBySysUserId",
                schema: "sataxis",
                table: "AccessRemediationTask",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessRemediationTask_UpdatedBySysUserId",
                schema: "sataxis",
                table: "AccessRemediationTask",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AccessRemediationTask_DeletedBySysUserId",
                schema: "sataxis",
                table: "AccessRemediationTask",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Account_CreatedBySysUserId",
                schema: "sataxis",
                table: "Account",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Account_UpdatedBySysUserId",
                schema: "sataxis",
                table: "Account",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Account_DeletedBySysUserId",
                schema: "sataxis",
                table: "Account",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AccountTechnicalConnection_CreatedBySysUserId",
                schema: "sataxis",
                table: "AccountTechnicalConnection",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AccountTechnicalConnection_UpdatedBySysUserId",
                schema: "sataxis",
                table: "AccountTechnicalConnection",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AccountTechnicalConnection_DeletedBySysUserId",
                schema: "sataxis",
                table: "AccountTechnicalConnection",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AccountTechnicalPermissionAssignment_CreatedBySysUserId",
                schema: "sataxis",
                table: "AccountTechnicalPermissionAssignment",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AccountTechnicalPermissionAssignment_UpdatedBySysUserId",
                schema: "sataxis",
                table: "AccountTechnicalPermissionAssignment",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AccountTechnicalPermissionAssignment_DeletedBySysUserId",
                schema: "sataxis",
                table: "AccountTechnicalPermissionAssignment",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AccountTechnicalPermissionAssignmentSource_CreatedBySysUserId",
                schema: "sataxis",
                table: "AccountTechnicalPermissionAssignmentSource",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AccountTechnicalPermissionAssignmentSource_UpdatedBySysUserId",
                schema: "sataxis",
                table: "AccountTechnicalPermissionAssignmentSource",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AccountTechnicalPermissionAssignmentSource_DeletedBySysUserId",
                schema: "sataxis",
                table: "AccountTechnicalPermissionAssignmentSource",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AccountTechnicalRoleAssignment_CreatedBySysUserId",
                schema: "sataxis",
                table: "AccountTechnicalRoleAssignment",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AccountTechnicalRoleAssignment_UpdatedBySysUserId",
                schema: "sataxis",
                table: "AccountTechnicalRoleAssignment",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AccountTechnicalRoleAssignment_DeletedBySysUserId",
                schema: "sataxis",
                table: "AccountTechnicalRoleAssignment",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AccountTechnicalRoleAssignmentSource_CreatedBySysUserId",
                schema: "sataxis",
                table: "AccountTechnicalRoleAssignmentSource",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AccountTechnicalRoleAssignmentSource_UpdatedBySysUserId",
                schema: "sataxis",
                table: "AccountTechnicalRoleAssignmentSource",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AccountTechnicalRoleAssignmentSource_DeletedBySysUserId",
                schema: "sataxis",
                table: "AccountTechnicalRoleAssignmentSource",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ActionGovernancePolicy_CreatedBySysUserId",
                schema: "sataxis",
                table: "ActionGovernancePolicy",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ActionGovernancePolicy_UpdatedBySysUserId",
                schema: "sataxis",
                table: "ActionGovernancePolicy",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ActionGovernancePolicy_DeletedBySysUserId",
                schema: "sataxis",
                table: "ActionGovernancePolicy",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AgileChapter_CreatedBySysUserId",
                schema: "sataxis",
                table: "AgileChapter",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AgileChapter_UpdatedBySysUserId",
                schema: "sataxis",
                table: "AgileChapter",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AgileChapter_DeletedBySysUserId",
                schema: "sataxis",
                table: "AgileChapter",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AgileGuild_CreatedBySysUserId",
                schema: "sataxis",
                table: "AgileGuild",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AgileGuild_UpdatedBySysUserId",
                schema: "sataxis",
                table: "AgileGuild",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AgileGuild_DeletedBySysUserId",
                schema: "sataxis",
                table: "AgileGuild",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AgileRole_CreatedBySysUserId",
                schema: "sataxis",
                table: "AgileRole",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AgileRole_UpdatedBySysUserId",
                schema: "sataxis",
                table: "AgileRole",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AgileRole_DeletedBySysUserId",
                schema: "sataxis",
                table: "AgileRole",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AgileSquad_CreatedBySysUserId",
                schema: "sataxis",
                table: "AgileSquad",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AgileSquad_UpdatedBySysUserId",
                schema: "sataxis",
                table: "AgileSquad",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AgileSquad_DeletedBySysUserId",
                schema: "sataxis",
                table: "AgileSquad",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AgileStructureRoleConfiguration_CreatedBySysUserId",
                schema: "sataxis",
                table: "AgileStructureRoleConfiguration",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AgileStructureRoleConfiguration_UpdatedBySysUserId",
                schema: "sataxis",
                table: "AgileStructureRoleConfiguration",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AgileStructureRoleConfiguration_DeletedBySysUserId",
                schema: "sataxis",
                table: "AgileStructureRoleConfiguration",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AgileTribe_CreatedBySysUserId",
                schema: "sataxis",
                table: "AgileTribe",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AgileTribe_UpdatedBySysUserId",
                schema: "sataxis",
                table: "AgileTribe",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AgileTribe_DeletedBySysUserId",
                schema: "sataxis",
                table: "AgileTribe",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationConnectorAccountRecipient_CreatedBySysUserId",
                schema: "sataxis",
                table: "ApplicationConnectorAccountRecipient",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationConnectorAccountRecipient_UpdatedBySysUserId",
                schema: "sataxis",
                table: "ApplicationConnectorAccountRecipient",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationConnectorAccountRecipient_DeletedBySysUserId",
                schema: "sataxis",
                table: "ApplicationConnectorAccountRecipient",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AuditLog_CreatedBySysUserId",
                schema: "sataxis",
                table: "AuditLog",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AuditLog_UpdatedBySysUserId",
                schema: "sataxis",
                table: "AuditLog",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AuditLog_DeletedBySysUserId",
                schema: "sataxis",
                table: "AuditLog",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AutomatedRemediationRun_CreatedBySysUserId",
                schema: "sataxis",
                table: "AutomatedRemediationRun",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AutomatedRemediationRun_UpdatedBySysUserId",
                schema: "sataxis",
                table: "AutomatedRemediationRun",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AutomatedRemediationRun_DeletedBySysUserId",
                schema: "sataxis",
                table: "AutomatedRemediationRun",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_BusinessApplication_CreatedBySysUserId",
                schema: "sataxis",
                table: "BusinessApplication",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_BusinessApplication_UpdatedBySysUserId",
                schema: "sataxis",
                table: "BusinessApplication",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_BusinessApplication_DeletedBySysUserId",
                schema: "sataxis",
                table: "BusinessApplication",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_BusinessApplicationConnector_CreatedBySysUserId",
                schema: "sataxis",
                table: "BusinessApplicationConnector",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_BusinessApplicationConnector_UpdatedBySysUserId",
                schema: "sataxis",
                table: "BusinessApplicationConnector",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_BusinessApplicationConnector_DeletedBySysUserId",
                schema: "sataxis",
                table: "BusinessApplicationConnector",
                column: "DeletedBySysUserId");




            migrationBuilder.CreateIndex(
                name: "IX_CertificationCampaign_CreatedBySysUserId",
                schema: "sataxis",
                table: "CertificationCampaign",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_CertificationCampaign_UpdatedBySysUserId",
                schema: "sataxis",
                table: "CertificationCampaign",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_CertificationCampaign_DeletedBySysUserId",
                schema: "sataxis",
                table: "CertificationCampaign",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_CertificationCampaignEvent_CreatedBySysUserId",
                schema: "sataxis",
                table: "CertificationCampaignEvent",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_CertificationCampaignEvent_UpdatedBySysUserId",
                schema: "sataxis",
                table: "CertificationCampaignEvent",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_CertificationCampaignEvent_DeletedBySysUserId",
                schema: "sataxis",
                table: "CertificationCampaignEvent",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_CertificationCampaignRun_CreatedBySysUserId",
                schema: "sataxis",
                table: "CertificationCampaignRun",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_CertificationCampaignRun_UpdatedBySysUserId",
                schema: "sataxis",
                table: "CertificationCampaignRun",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_CertificationCampaignRun_DeletedBySysUserId",
                schema: "sataxis",
                table: "CertificationCampaignRun",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_CertificationEvidencePackage_CreatedBySysUserId",
                schema: "sataxis",
                table: "CertificationEvidencePackage",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_CertificationEvidencePackage_UpdatedBySysUserId",
                schema: "sataxis",
                table: "CertificationEvidencePackage",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_CertificationEvidencePackage_DeletedBySysUserId",
                schema: "sataxis",
                table: "CertificationEvidencePackage",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_CertificationEvidencePackageItem_CreatedBySysUserId",
                schema: "sataxis",
                table: "CertificationEvidencePackageItem",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_CertificationEvidencePackageItem_UpdatedBySysUserId",
                schema: "sataxis",
                table: "CertificationEvidencePackageItem",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_CertificationEvidencePackageItem_DeletedBySysUserId",
                schema: "sataxis",
                table: "CertificationEvidencePackageItem",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_CertificationItem_CreatedBySysUserId",
                schema: "sataxis",
                table: "CertificationItem",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_CertificationItem_UpdatedBySysUserId",
                schema: "sataxis",
                table: "CertificationItem",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_CertificationItem_DeletedBySysUserId",
                schema: "sataxis",
                table: "CertificationItem",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_CertificationItemAnnotation_CreatedBySysUserId",
                schema: "sataxis",
                table: "CertificationItemAnnotation",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_CertificationItemAnnotation_UpdatedBySysUserId",
                schema: "sataxis",
                table: "CertificationItemAnnotation",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_CertificationItemAnnotation_DeletedBySysUserId",
                schema: "sataxis",
                table: "CertificationItemAnnotation",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Company_CreatedBySysUserId",
                schema: "sataxis",
                table: "Company",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Company_UpdatedBySysUserId",
                schema: "sataxis",
                table: "Company",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Company_DeletedBySysUserId",
                schema: "sataxis",
                table: "Company",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_TechnicalConnection_CreatedBySysUserId",
                schema: "sataxis",
                table: "TechnicalConnection",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_TechnicalConnection_UpdatedBySysUserId",
                schema: "sataxis",
                table: "TechnicalConnection",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_TechnicalConnection_DeletedBySysUserId",
                schema: "sataxis",
                table: "TechnicalConnection",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Connector_CreatedBySysUserId",
                schema: "sataxis",
                table: "Connector",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Connector_UpdatedBySysUserId",
                schema: "sataxis",
                table: "Connector",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Connector_DeletedBySysUserId",
                schema: "sataxis",
                table: "Connector",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_TechnicalConnectionParameter_CreatedBySysUserId",
                schema: "sataxis",
                table: "TechnicalConnectionParameter",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_TechnicalConnectionParameter_UpdatedBySysUserId",
                schema: "sataxis",
                table: "TechnicalConnectionParameter",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_TechnicalConnectionParameter_DeletedBySysUserId",
                schema: "sataxis",
                table: "TechnicalConnectionParameter",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ConnectorOperationConfiguration_CreatedBySysUserId",
                schema: "sataxis",
                table: "ConnectorOperationConfiguration",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ConnectorOperationConfiguration_UpdatedBySysUserId",
                schema: "sataxis",
                table: "ConnectorOperationConfiguration",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ConnectorOperationConfiguration_DeletedBySysUserId",
                schema: "sataxis",
                table: "ConnectorOperationConfiguration",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ConnectorRawSnapshot_CreatedBySysUserId",
                schema: "sataxis",
                table: "ConnectorRawSnapshot",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ConnectorRawSnapshot_UpdatedBySysUserId",
                schema: "sataxis",
                table: "ConnectorRawSnapshot",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ConnectorRawSnapshot_DeletedBySysUserId",
                schema: "sataxis",
                table: "ConnectorRawSnapshot",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ConnectorRun_CreatedBySysUserId",
                schema: "sataxis",
                table: "ConnectorRun",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ConnectorRun_UpdatedBySysUserId",
                schema: "sataxis",
                table: "ConnectorRun",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ConnectorRun_DeletedBySysUserId",
                schema: "sataxis",
                table: "ConnectorRun",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ConnectorRunLog_CreatedBySysUserId",
                schema: "sataxis",
                table: "ConnectorRunLog",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ConnectorRunLog_UpdatedBySysUserId",
                schema: "sataxis",
                table: "ConnectorRunLog",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ConnectorRunLog_DeletedBySysUserId",
                schema: "sataxis",
                table: "ConnectorRunLog",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ConnectorSyncError_CreatedBySysUserId",
                schema: "sataxis",
                table: "ConnectorSyncError",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ConnectorSyncError_UpdatedBySysUserId",
                schema: "sataxis",
                table: "ConnectorSyncError",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ConnectorSyncError_DeletedBySysUserId",
                schema: "sataxis",
                table: "ConnectorSyncError",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ConnectorSyncWarning_CreatedBySysUserId",
                schema: "sataxis",
                table: "ConnectorSyncWarning",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ConnectorSyncWarning_UpdatedBySysUserId",
                schema: "sataxis",
                table: "ConnectorSyncWarning",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ConnectorSyncWarning_DeletedBySysUserId",
                schema: "sataxis",
                table: "ConnectorSyncWarning",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_CostCenter_CreatedBySysUserId",
                schema: "sataxis",
                table: "CostCenter",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_CostCenter_UpdatedBySysUserId",
                schema: "sataxis",
                table: "CostCenter",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_CostCenter_DeletedBySysUserId",
                schema: "sataxis",
                table: "CostCenter",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_DetectedAccount_CreatedBySysUserId",
                schema: "sataxis",
                table: "DetectedAccount",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_DetectedAccount_UpdatedBySysUserId",
                schema: "sataxis",
                table: "DetectedAccount",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_DetectedAccount_DeletedBySysUserId",
                schema: "sataxis",
                table: "DetectedAccount",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_DetectedIdentity_CreatedBySysUserId",
                schema: "sataxis",
                table: "DetectedIdentity",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_DetectedIdentity_UpdatedBySysUserId",
                schema: "sataxis",
                table: "DetectedIdentity",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_DetectedIdentity_DeletedBySysUserId",
                schema: "sataxis",
                table: "DetectedIdentity",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_DetectedTechnicalAccess_CreatedBySysUserId",
                schema: "sataxis",
                table: "DetectedTechnicalAccess",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_DetectedTechnicalAccess_UpdatedBySysUserId",
                schema: "sataxis",
                table: "DetectedTechnicalAccess",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_DetectedTechnicalAccess_DeletedBySysUserId",
                schema: "sataxis",
                table: "DetectedTechnicalAccess",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ExecutionQueueItem_CreatedBySysUserId",
                schema: "sataxis",
                table: "ExecutionQueueItem",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ExecutionQueueItem_UpdatedBySysUserId",
                schema: "sataxis",
                table: "ExecutionQueueItem",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ExecutionQueueItem_DeletedBySysUserId",
                schema: "sataxis",
                table: "ExecutionQueueItem",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ExecutionQueueItemLog_CreatedBySysUserId",
                schema: "sataxis",
                table: "ExecutionQueueItemLog",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ExecutionQueueItemLog_UpdatedBySysUserId",
                schema: "sataxis",
                table: "ExecutionQueueItemLog",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ExecutionQueueItemLog_DeletedBySysUserId",
                schema: "sataxis",
                table: "ExecutionQueueItemLog",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ExecutionQueueItemResource_CreatedBySysUserId",
                schema: "sataxis",
                table: "ExecutionQueueItemResource",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ExecutionQueueItemResource_UpdatedBySysUserId",
                schema: "sataxis",
                table: "ExecutionQueueItemResource",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ExecutionQueueItemResource_DeletedBySysUserId",
                schema: "sataxis",
                table: "ExecutionQueueItemResource",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_LaborRole_CreatedBySysUserId",
                schema: "sataxis",
                table: "LaborRole",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_LaborRole_UpdatedBySysUserId",
                schema: "sataxis",
                table: "LaborRole",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_LaborRole_DeletedBySysUserId",
                schema: "sataxis",
                table: "LaborRole",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_LaborRoleTechnicalPermissionRequirement_CreatedBySysUserId",
                schema: "sataxis",
                table: "LaborRoleTechnicalPermissionRequirement",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_LaborRoleTechnicalPermissionRequirement_UpdatedBySysUserId",
                schema: "sataxis",
                table: "LaborRoleTechnicalPermissionRequirement",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_LaborRoleTechnicalPermissionRequirement_DeletedBySysUserId",
                schema: "sataxis",
                table: "LaborRoleTechnicalPermissionRequirement",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_LaborRoleTechnicalRoleRequirement_CreatedBySysUserId",
                schema: "sataxis",
                table: "LaborRoleTechnicalRoleRequirement",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_LaborRoleTechnicalRoleRequirement_UpdatedBySysUserId",
                schema: "sataxis",
                table: "LaborRoleTechnicalRoleRequirement",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_LaborRoleTechnicalRoleRequirement_DeletedBySysUserId",
                schema: "sataxis",
                table: "LaborRoleTechnicalRoleRequirement",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_MatrixGroup_CreatedBySysUserId",
                schema: "sataxis",
                table: "MatrixGroup",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_MatrixGroup_UpdatedBySysUserId",
                schema: "sataxis",
                table: "MatrixGroup",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_MatrixGroup_DeletedBySysUserId",
                schema: "sataxis",
                table: "MatrixGroup",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_MatrixImportBatch_CreatedBySysUserId",
                schema: "sataxis",
                table: "MatrixImportBatch",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_MatrixImportBatch_UpdatedBySysUserId",
                schema: "sataxis",
                table: "MatrixImportBatch",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_MatrixImportBatch_DeletedBySysUserId",
                schema: "sataxis",
                table: "MatrixImportBatch",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_MatrixImportChange_CreatedBySysUserId",
                schema: "sataxis",
                table: "MatrixImportChange",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_MatrixImportChange_UpdatedBySysUserId",
                schema: "sataxis",
                table: "MatrixImportChange",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_MatrixImportChange_DeletedBySysUserId",
                schema: "sataxis",
                table: "MatrixImportChange",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_MatrixImportCommit_CreatedBySysUserId",
                schema: "sataxis",
                table: "MatrixImportCommit",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_MatrixImportCommit_UpdatedBySysUserId",
                schema: "sataxis",
                table: "MatrixImportCommit",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_MatrixImportCommit_DeletedBySysUserId",
                schema: "sataxis",
                table: "MatrixImportCommit",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_MatrixImportFile_CreatedBySysUserId",
                schema: "sataxis",
                table: "MatrixImportFile",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_MatrixImportFile_UpdatedBySysUserId",
                schema: "sataxis",
                table: "MatrixImportFile",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_MatrixImportFile_DeletedBySysUserId",
                schema: "sataxis",
                table: "MatrixImportFile",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_MatrixImportRow_CreatedBySysUserId",
                schema: "sataxis",
                table: "MatrixImportRow",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_MatrixImportRow_UpdatedBySysUserId",
                schema: "sataxis",
                table: "MatrixImportRow",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_MatrixImportRow_DeletedBySysUserId",
                schema: "sataxis",
                table: "MatrixImportRow",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_MatrixImportWarning_CreatedBySysUserId",
                schema: "sataxis",
                table: "MatrixImportWarning",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_MatrixImportWarning_UpdatedBySysUserId",
                schema: "sataxis",
                table: "MatrixImportWarning",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_MatrixImportWarning_DeletedBySysUserId",
                schema: "sataxis",
                table: "MatrixImportWarning",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_MatrixTemplate_CreatedBySysUserId",
                schema: "sataxis",
                table: "MatrixTemplate",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_MatrixTemplate_UpdatedBySysUserId",
                schema: "sataxis",
                table: "MatrixTemplate",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_MatrixTemplate_DeletedBySysUserId",
                schema: "sataxis",
                table: "MatrixTemplate",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_MatrixTemplateField_CreatedBySysUserId",
                schema: "sataxis",
                table: "MatrixTemplateField",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_MatrixTemplateField_UpdatedBySysUserId",
                schema: "sataxis",
                table: "MatrixTemplateField",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_MatrixTemplateField_DeletedBySysUserId",
                schema: "sataxis",
                table: "MatrixTemplateField",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Notification_CreatedBySysUserId",
                schema: "sataxis",
                table: "Notification",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Notification_UpdatedBySysUserId",
                schema: "sataxis",
                table: "Notification",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Notification_DeletedBySysUserId",
                schema: "sataxis",
                table: "Notification",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_OrganizationUnit_CreatedBySysUserId",
                schema: "sataxis",
                table: "OrganizationUnit",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_OrganizationUnit_UpdatedBySysUserId",
                schema: "sataxis",
                table: "OrganizationUnit",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_OrganizationUnit_DeletedBySysUserId",
                schema: "sataxis",
                table: "OrganizationUnit",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_OrganizationUnitPosition_CreatedBySysUserId",
                schema: "sataxis",
                table: "OrganizationUnitPosition",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_OrganizationUnitPosition_UpdatedBySysUserId",
                schema: "sataxis",
                table: "OrganizationUnitPosition",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_OrganizationUnitPosition_DeletedBySysUserId",
                schema: "sataxis",
                table: "OrganizationUnitPosition",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_OrganizationUnitPositionLaborRole_CreatedBySysUserId",
                schema: "sataxis",
                table: "OrganizationUnitPositionLaborRole",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_OrganizationUnitPositionLaborRole_UpdatedBySysUserId",
                schema: "sataxis",
                table: "OrganizationUnitPositionLaborRole",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_OrganizationUnitPositionLaborRole_DeletedBySysUserId",
                schema: "sataxis",
                table: "OrganizationUnitPositionLaborRole",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_OrganizationUnitType_CreatedBySysUserId",
                schema: "sataxis",
                table: "OrganizationUnitType",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_OrganizationUnitType_UpdatedBySysUserId",
                schema: "sataxis",
                table: "OrganizationUnitType",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_OrganizationUnitType_DeletedBySysUserId",
                schema: "sataxis",
                table: "OrganizationUnitType",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Person_CreatedBySysUserId",
                schema: "sataxis",
                table: "Person",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Person_UpdatedBySysUserId",
                schema: "sataxis",
                table: "Person",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Person_DeletedBySysUserId",
                schema: "sataxis",
                table: "Person",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_PersonAdditionalLaborRoleAssignment_CreatedBySysUserId",
                schema: "sataxis",
                table: "PersonAdditionalLaborRoleAssignment",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_PersonAdditionalLaborRoleAssignment_UpdatedBySysUserId",
                schema: "sataxis",
                table: "PersonAdditionalLaborRoleAssignment",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_PersonAdditionalLaborRoleAssignment_DeletedBySysUserId",
                schema: "sataxis",
                table: "PersonAdditionalLaborRoleAssignment",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_PersonAgileRoleAssignment_CreatedBySysUserId",
                schema: "sataxis",
                table: "PersonAgileRoleAssignment",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_PersonAgileRoleAssignment_UpdatedBySysUserId",
                schema: "sataxis",
                table: "PersonAgileRoleAssignment",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_PersonAgileRoleAssignment_DeletedBySysUserId",
                schema: "sataxis",
                table: "PersonAgileRoleAssignment",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_PersonOrganizationalAssignment_CreatedBySysUserId",
                schema: "sataxis",
                table: "PersonOrganizationalAssignment",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_PersonOrganizationalAssignment_UpdatedBySysUserId",
                schema: "sataxis",
                table: "PersonOrganizationalAssignment",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_PersonOrganizationalAssignment_DeletedBySysUserId",
                schema: "sataxis",
                table: "PersonOrganizationalAssignment",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_PlatformAccessChangeEvidence_CreatedBySysUserId",
                schema: "sataxis",
                table: "PlatformAccessChangeEvidence",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_PlatformAccessChangeEvidence_UpdatedBySysUserId",
                schema: "sataxis",
                table: "PlatformAccessChangeEvidence",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_PlatformAccessChangeEvidence_DeletedBySysUserId",
                schema: "sataxis",
                table: "PlatformAccessChangeEvidence",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Position_ResponsiblePersonId",
                schema: "sataxis",
                table: "Position",
                column: "ResponsiblePersonId");

            migrationBuilder.CreateIndex(
                name: "IX_Position_CreatedBySysUserId",
                schema: "sataxis",
                table: "Position",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Position_UpdatedBySysUserId",
                schema: "sataxis",
                table: "Position",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Position_DeletedBySysUserId",
                schema: "sataxis",
                table: "Position",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_PositionLaborRole_CreatedBySysUserId",
                schema: "sataxis",
                table: "PositionLaborRole",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_PositionLaborRole_UpdatedBySysUserId",
                schema: "sataxis",
                table: "PositionLaborRole",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_PositionLaborRole_DeletedBySysUserId",
                schema: "sataxis",
                table: "PositionLaborRole",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ReportDefinition_CreatedBySysUserId",
                schema: "sataxis",
                table: "ReportDefinition",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ReportDefinition_UpdatedBySysUserId",
                schema: "sataxis",
                table: "ReportDefinition",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ReportDefinition_DeletedBySysUserId",
                schema: "sataxis",
                table: "ReportDefinition",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ReportRun_CreatedBySysUserId",
                schema: "sataxis",
                table: "ReportRun",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ReportRun_UpdatedBySysUserId",
                schema: "sataxis",
                table: "ReportRun",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ReportRun_DeletedBySysUserId",
                schema: "sataxis",
                table: "ReportRun",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ScheduledJob_CreatedBySysUserId",
                schema: "sataxis",
                table: "ScheduledJob",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ScheduledJob_UpdatedBySysUserId",
                schema: "sataxis",
                table: "ScheduledJob",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ScheduledJob_DeletedBySysUserId",
                schema: "sataxis",
                table: "ScheduledJob",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ScheduledJobRun_CreatedBySysUserId",
                schema: "sataxis",
                table: "ScheduledJobRun",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ScheduledJobRun_UpdatedBySysUserId",
                schema: "sataxis",
                table: "ScheduledJobRun",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ScheduledJobRun_DeletedBySysUserId",
                schema: "sataxis",
                table: "ScheduledJobRun",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SecurityMatrix_CreatedBySysUserId",
                schema: "sataxis",
                table: "SecurityMatrix",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SecurityMatrix_UpdatedBySysUserId",
                schema: "sataxis",
                table: "SecurityMatrix",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SecurityMatrix_DeletedBySysUserId",
                schema: "sataxis",
                table: "SecurityMatrix",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SecurityMatrixApproval_CreatedBySysUserId",
                schema: "sataxis",
                table: "SecurityMatrixApproval",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SecurityMatrixApproval_UpdatedBySysUserId",
                schema: "sataxis",
                table: "SecurityMatrixApproval",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SecurityMatrixApproval_DeletedBySysUserId",
                schema: "sataxis",
                table: "SecurityMatrixApproval",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SecurityMatrixRow_CreatedBySysUserId",
                schema: "sataxis",
                table: "SecurityMatrixRow",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SecurityMatrixRow_UpdatedBySysUserId",
                schema: "sataxis",
                table: "SecurityMatrixRow",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SecurityMatrixRow_DeletedBySysUserId",
                schema: "sataxis",
                table: "SecurityMatrixRow",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SecurityMatrixVersion_CreatedBySysUserId",
                schema: "sataxis",
                table: "SecurityMatrixVersion",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SecurityMatrixVersion_UpdatedBySysUserId",
                schema: "sataxis",
                table: "SecurityMatrixVersion",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SecurityMatrixVersion_DeletedBySysUserId",
                schema: "sataxis",
                table: "SecurityMatrixVersion",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SoDRule_CreatedBySysUserId",
                schema: "sataxis",
                table: "SoDRule",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SoDRule_UpdatedBySysUserId",
                schema: "sataxis",
                table: "SoDRule",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SoDRule_DeletedBySysUserId",
                schema: "sataxis",
                table: "SoDRule",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SoDViolation_CreatedBySysUserId",
                schema: "sataxis",
                table: "SoDViolation",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SoDViolation_UpdatedBySysUserId",
                schema: "sataxis",
                table: "SoDViolation",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SoDViolation_DeletedBySysUserId",
                schema: "sataxis",
                table: "SoDViolation",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SysGroup_CreatedBySysUserId",
                schema: "sataxis",
                table: "SysGroup",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SysGroup_UpdatedBySysUserId",
                schema: "sataxis",
                table: "SysGroup",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SysGroup_DeletedBySysUserId",
                schema: "sataxis",
                table: "SysGroup",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SysGroupRole_CreatedBySysUserId",
                schema: "sataxis",
                table: "SysGroupRole",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SysGroupRole_UpdatedBySysUserId",
                schema: "sataxis",
                table: "SysGroupRole",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SysGroupRole_DeletedBySysUserId",
                schema: "sataxis",
                table: "SysGroupRole",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SysRole_CreatedBySysUserId",
                schema: "sataxis",
                table: "SysRole",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SysRole_UpdatedBySysUserId",
                schema: "sataxis",
                table: "SysRole",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SysRole_DeletedBySysUserId",
                schema: "sataxis",
                table: "SysRole",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SystemParameter_CreatedBySysUserId",
                schema: "sataxis",
                table: "SystemParameter",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SystemParameter_UpdatedBySysUserId",
                schema: "sataxis",
                table: "SystemParameter",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SystemParameter_DeletedBySysUserId",
                schema: "sataxis",
                table: "SystemParameter",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "SysUser",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "SysUser",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "SysUser",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SysUserGroup_CreatedBySysUserId",
                schema: "sataxis",
                table: "SysUserGroup",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SysUserGroup_UpdatedBySysUserId",
                schema: "sataxis",
                table: "SysUserGroup",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SysUserGroup_DeletedBySysUserId",
                schema: "sataxis",
                table: "SysUserGroup",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SysUserRole_CreatedBySysUserId",
                schema: "sataxis",
                table: "SysUserRole",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SysUserRole_UpdatedBySysUserId",
                schema: "sataxis",
                table: "SysUserRole",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SysUserRole_DeletedBySysUserId",
                schema: "sataxis",
                table: "SysUserRole",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_TechnicalAccessResource_CreatedBySysUserId",
                schema: "sataxis",
                table: "TechnicalAccessResource",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_TechnicalAccessResource_UpdatedBySysUserId",
                schema: "sataxis",
                table: "TechnicalAccessResource",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_TechnicalAccessResource_DeletedBySysUserId",
                schema: "sataxis",
                table: "TechnicalAccessResource",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_TechnicalPermission_CreatedBySysUserId",
                schema: "sataxis",
                table: "TechnicalPermission",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_TechnicalPermission_UpdatedBySysUserId",
                schema: "sataxis",
                table: "TechnicalPermission",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_TechnicalPermission_DeletedBySysUserId",
                schema: "sataxis",
                table: "TechnicalPermission",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_TechnicalPermissionOperation_CreatedBySysUserId",
                schema: "sataxis",
                table: "TechnicalPermissionOperation",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_TechnicalPermissionOperation_UpdatedBySysUserId",
                schema: "sataxis",
                table: "TechnicalPermissionOperation",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_TechnicalPermissionOperation_DeletedBySysUserId",
                schema: "sataxis",
                table: "TechnicalPermissionOperation",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_TechnicalPlatform_CreatedBySysUserId",
                schema: "sataxis",
                table: "TechnicalPlatform",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_TechnicalPlatform_UpdatedBySysUserId",
                schema: "sataxis",
                table: "TechnicalPlatform",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_TechnicalPlatform_DeletedBySysUserId",
                schema: "sataxis",
                table: "TechnicalPlatform",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_TechnicalRole_CreatedBySysUserId",
                schema: "sataxis",
                table: "TechnicalRole",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_TechnicalRole_UpdatedBySysUserId",
                schema: "sataxis",
                table: "TechnicalRole",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_TechnicalRole_DeletedBySysUserId",
                schema: "sataxis",
                table: "TechnicalRole",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_TechnicalRoleOperation_CreatedBySysUserId",
                schema: "sataxis",
                table: "TechnicalRoleOperation",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_TechnicalRoleOperation_UpdatedBySysUserId",
                schema: "sataxis",
                table: "TechnicalRoleOperation",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_TechnicalRoleOperation_DeletedBySysUserId",
                schema: "sataxis",
                table: "TechnicalRoleOperation",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_WorkerControlCommand_CreatedBySysUserId",
                schema: "sataxis",
                table: "WorkerControlCommand",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_WorkerControlCommand_UpdatedBySysUserId",
                schema: "sataxis",
                table: "WorkerControlCommand",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_WorkerControlCommand_DeletedBySysUserId",
                schema: "sataxis",
                table: "WorkerControlCommand",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_WorkerNode_CreatedBySysUserId",
                schema: "sataxis",
                table: "WorkerNode",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_WorkerNode_UpdatedBySysUserId",
                schema: "sataxis",
                table: "WorkerNode",
                column: "UpdatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_WorkerNode_DeletedBySysUserId",
                schema: "sataxis",
                table: "WorkerNode",
                column: "DeletedBySysUserId");

            migrationBuilder.AddForeignKey(
                name: "FK_AccessDeviation_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "AccessDeviation",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AccessDeviation_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "AccessDeviation",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AccessDeviation_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "AccessDeviation",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AccessGovernancePolicy_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "AccessGovernancePolicy",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AccessGovernancePolicy_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "AccessGovernancePolicy",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AccessGovernancePolicy_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "AccessGovernancePolicy",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AccessPolicyException_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "AccessPolicyException",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AccessPolicyException_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "AccessPolicyException",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AccessPolicyException_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "AccessPolicyException",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AccessReconciliationResult_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "AccessReconciliationResult",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AccessReconciliationResult_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "AccessReconciliationResult",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AccessReconciliationResult_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "AccessReconciliationResult",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AccessReconciliationRun_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "AccessReconciliationRun",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AccessReconciliationRun_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "AccessReconciliationRun",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AccessReconciliationRun_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "AccessReconciliationRun",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AccessRemediationApproval_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "AccessRemediationApproval",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AccessRemediationApproval_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "AccessRemediationApproval",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AccessRemediationApproval_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "AccessRemediationApproval",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AccessRemediationEvidence_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "AccessRemediationEvidence",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AccessRemediationEvidence_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "AccessRemediationEvidence",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AccessRemediationEvidence_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "AccessRemediationEvidence",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AccessRemediationTask_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "AccessRemediationTask",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AccessRemediationTask_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "AccessRemediationTask",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AccessRemediationTask_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "AccessRemediationTask",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_Account_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "Account",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_Account_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "Account",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_Account_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "Account",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AccountTechnicalConnection_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "AccountTechnicalConnection",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AccountTechnicalConnection_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "AccountTechnicalConnection",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AccountTechnicalConnection_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "AccountTechnicalConnection",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AccountTechnicalPermissionAssignment_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "AccountTechnicalPermissionAssignment",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AccountTechnicalPermissionAssignment_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "AccountTechnicalPermissionAssignment",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AccountTechnicalPermissionAssignment_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "AccountTechnicalPermissionAssignment",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AccountTechnicalPermissionAssignmentSource_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "AccountTechnicalPermissionAssignmentSource",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AccountTechnicalPermissionAssignmentSource_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "AccountTechnicalPermissionAssignmentSource",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AccountTechnicalPermissionAssignmentSource_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "AccountTechnicalPermissionAssignmentSource",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AccountTechnicalRoleAssignment_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "AccountTechnicalRoleAssignment",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AccountTechnicalRoleAssignment_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "AccountTechnicalRoleAssignment",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AccountTechnicalRoleAssignment_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "AccountTechnicalRoleAssignment",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AccountTechnicalRoleAssignmentSource_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "AccountTechnicalRoleAssignmentSource",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AccountTechnicalRoleAssignmentSource_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "AccountTechnicalRoleAssignmentSource",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AccountTechnicalRoleAssignmentSource_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "AccountTechnicalRoleAssignmentSource",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_ActionGovernancePolicy_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "ActionGovernancePolicy",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_ActionGovernancePolicy_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "ActionGovernancePolicy",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_ActionGovernancePolicy_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "ActionGovernancePolicy",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AgileChapter_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "AgileChapter",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AgileChapter_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "AgileChapter",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AgileChapter_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "AgileChapter",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AgileGuild_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "AgileGuild",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AgileGuild_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "AgileGuild",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AgileGuild_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "AgileGuild",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AgileRole_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "AgileRole",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AgileRole_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "AgileRole",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AgileRole_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "AgileRole",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AgileSquad_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "AgileSquad",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AgileSquad_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "AgileSquad",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AgileSquad_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "AgileSquad",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AgileStructureRoleConfiguration_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "AgileStructureRoleConfiguration",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AgileStructureRoleConfiguration_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "AgileStructureRoleConfiguration",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AgileStructureRoleConfiguration_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "AgileStructureRoleConfiguration",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AgileTribe_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "AgileTribe",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AgileTribe_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "AgileTribe",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AgileTribe_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "AgileTribe",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_ApplicationConnectorAccountRecipient_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "ApplicationConnectorAccountRecipient",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_ApplicationConnectorAccountRecipient_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "ApplicationConnectorAccountRecipient",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_ApplicationConnectorAccountRecipient_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "ApplicationConnectorAccountRecipient",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AuditLog_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "AuditLog",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AuditLog_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "AuditLog",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AuditLog_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "AuditLog",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AutomatedRemediationRun_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "AutomatedRemediationRun",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AutomatedRemediationRun_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "AutomatedRemediationRun",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_AutomatedRemediationRun_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "AutomatedRemediationRun",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_BusinessApplication_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "BusinessApplication",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_BusinessApplication_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "BusinessApplication",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_BusinessApplication_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "BusinessApplication",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_BusinessApplicationConnector_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "BusinessApplicationConnector",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_BusinessApplicationConnector_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "BusinessApplicationConnector",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_BusinessApplicationConnector_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "BusinessApplicationConnector",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);




            migrationBuilder.AddForeignKey(
                name: "FK_CertificationCampaign_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "CertificationCampaign",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_CertificationCampaign_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "CertificationCampaign",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_CertificationCampaign_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "CertificationCampaign",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_CertificationCampaignEvent_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "CertificationCampaignEvent",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_CertificationCampaignEvent_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "CertificationCampaignEvent",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_CertificationCampaignEvent_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "CertificationCampaignEvent",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_CertificationCampaignRun_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "CertificationCampaignRun",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_CertificationCampaignRun_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "CertificationCampaignRun",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_CertificationCampaignRun_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "CertificationCampaignRun",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_CertificationEvidencePackage_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "CertificationEvidencePackage",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_CertificationEvidencePackage_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "CertificationEvidencePackage",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_CertificationEvidencePackage_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "CertificationEvidencePackage",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_CertificationEvidencePackageItem_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "CertificationEvidencePackageItem",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_CertificationEvidencePackageItem_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "CertificationEvidencePackageItem",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_CertificationEvidencePackageItem_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "CertificationEvidencePackageItem",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_CertificationItem_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "CertificationItem",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_CertificationItem_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "CertificationItem",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_CertificationItem_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "CertificationItem",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_CertificationItemAnnotation_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "CertificationItemAnnotation",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_CertificationItemAnnotation_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "CertificationItemAnnotation",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_CertificationItemAnnotation_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "CertificationItemAnnotation",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_Company_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "Company",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_Company_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "Company",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_Company_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "Company",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_TechnicalConnection_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "TechnicalConnection",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_TechnicalConnection_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "TechnicalConnection",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_TechnicalConnection_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "TechnicalConnection",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_Connector_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "Connector",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_Connector_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "Connector",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_Connector_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "Connector",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_TechnicalConnectionParameter_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "TechnicalConnectionParameter",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_TechnicalConnectionParameter_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "TechnicalConnectionParameter",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_TechnicalConnectionParameter_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "TechnicalConnectionParameter",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_ConnectorOperationConfiguration_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "ConnectorOperationConfiguration",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_ConnectorOperationConfiguration_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "ConnectorOperationConfiguration",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_ConnectorOperationConfiguration_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "ConnectorOperationConfiguration",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_ConnectorRawSnapshot_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "ConnectorRawSnapshot",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_ConnectorRawSnapshot_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "ConnectorRawSnapshot",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_ConnectorRawSnapshot_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "ConnectorRawSnapshot",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_ConnectorRun_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "ConnectorRun",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_ConnectorRun_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "ConnectorRun",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_ConnectorRun_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "ConnectorRun",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_ConnectorRunLog_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "ConnectorRunLog",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_ConnectorRunLog_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "ConnectorRunLog",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_ConnectorRunLog_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "ConnectorRunLog",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_ConnectorSyncError_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "ConnectorSyncError",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_ConnectorSyncError_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "ConnectorSyncError",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_ConnectorSyncError_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "ConnectorSyncError",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_ConnectorSyncWarning_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "ConnectorSyncWarning",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_ConnectorSyncWarning_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "ConnectorSyncWarning",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_ConnectorSyncWarning_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "ConnectorSyncWarning",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_CostCenter_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "CostCenter",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_CostCenter_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "CostCenter",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_CostCenter_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "CostCenter",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_DetectedAccount_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "DetectedAccount",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_DetectedAccount_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "DetectedAccount",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_DetectedAccount_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "DetectedAccount",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_DetectedIdentity_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "DetectedIdentity",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_DetectedIdentity_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "DetectedIdentity",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_DetectedIdentity_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "DetectedIdentity",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_DetectedTechnicalAccess_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "DetectedTechnicalAccess",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_DetectedTechnicalAccess_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "DetectedTechnicalAccess",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_DetectedTechnicalAccess_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "DetectedTechnicalAccess",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_ExecutionQueueItem_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "ExecutionQueueItem",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_ExecutionQueueItem_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "ExecutionQueueItem",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_ExecutionQueueItem_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "ExecutionQueueItem",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_ExecutionQueueItemLog_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "ExecutionQueueItemLog",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_ExecutionQueueItemLog_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "ExecutionQueueItemLog",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_ExecutionQueueItemLog_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "ExecutionQueueItemLog",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_ExecutionQueueItemResource_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "ExecutionQueueItemResource",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_ExecutionQueueItemResource_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "ExecutionQueueItemResource",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_ExecutionQueueItemResource_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "ExecutionQueueItemResource",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_LaborRole_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "LaborRole",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_LaborRole_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "LaborRole",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_LaborRole_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "LaborRole",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_LaborRoleTechnicalPermissionRequirement_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "LaborRoleTechnicalPermissionRequirement",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_LaborRoleTechnicalPermissionRequirement_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "LaborRoleTechnicalPermissionRequirement",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_LaborRoleTechnicalPermissionRequirement_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "LaborRoleTechnicalPermissionRequirement",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_LaborRoleTechnicalRoleRequirement_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "LaborRoleTechnicalRoleRequirement",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_LaborRoleTechnicalRoleRequirement_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "LaborRoleTechnicalRoleRequirement",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_LaborRoleTechnicalRoleRequirement_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "LaborRoleTechnicalRoleRequirement",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_MatrixGroup_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "MatrixGroup",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_MatrixGroup_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "MatrixGroup",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_MatrixGroup_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "MatrixGroup",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_MatrixImportBatch_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "MatrixImportBatch",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_MatrixImportBatch_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "MatrixImportBatch",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_MatrixImportBatch_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "MatrixImportBatch",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_MatrixImportChange_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "MatrixImportChange",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_MatrixImportChange_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "MatrixImportChange",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_MatrixImportChange_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "MatrixImportChange",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_MatrixImportCommit_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "MatrixImportCommit",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_MatrixImportCommit_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "MatrixImportCommit",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_MatrixImportCommit_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "MatrixImportCommit",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_MatrixImportFile_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "MatrixImportFile",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_MatrixImportFile_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "MatrixImportFile",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_MatrixImportFile_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "MatrixImportFile",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_MatrixImportRow_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "MatrixImportRow",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_MatrixImportRow_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "MatrixImportRow",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_MatrixImportRow_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "MatrixImportRow",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_MatrixImportWarning_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "MatrixImportWarning",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_MatrixImportWarning_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "MatrixImportWarning",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_MatrixImportWarning_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "MatrixImportWarning",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_MatrixTemplate_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "MatrixTemplate",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_MatrixTemplate_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "MatrixTemplate",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_MatrixTemplate_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "MatrixTemplate",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_MatrixTemplateField_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "MatrixTemplateField",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_MatrixTemplateField_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "MatrixTemplateField",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_MatrixTemplateField_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "MatrixTemplateField",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_Notification_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "Notification",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_Notification_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "Notification",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_Notification_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "Notification",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_OrganizationUnit_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "OrganizationUnit",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_OrganizationUnit_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "OrganizationUnit",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_OrganizationUnit_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "OrganizationUnit",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_OrganizationUnitPosition_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "OrganizationUnitPosition",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_OrganizationUnitPosition_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "OrganizationUnitPosition",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_OrganizationUnitPosition_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "OrganizationUnitPosition",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_OrganizationUnitPositionLaborRole_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "OrganizationUnitPositionLaborRole",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_OrganizationUnitPositionLaborRole_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "OrganizationUnitPositionLaborRole",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_OrganizationUnitPositionLaborRole_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "OrganizationUnitPositionLaborRole",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_OrganizationUnitType_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "OrganizationUnitType",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_OrganizationUnitType_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "OrganizationUnitType",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_OrganizationUnitType_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "OrganizationUnitType",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_Person_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "Person",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_Person_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "Person",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_Person_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "Person",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_PersonAdditionalLaborRoleAssignment_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "PersonAdditionalLaborRoleAssignment",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_PersonAdditionalLaborRoleAssignment_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "PersonAdditionalLaborRoleAssignment",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_PersonAdditionalLaborRoleAssignment_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "PersonAdditionalLaborRoleAssignment",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_PersonAgileRoleAssignment_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "PersonAgileRoleAssignment",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_PersonAgileRoleAssignment_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "PersonAgileRoleAssignment",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_PersonAgileRoleAssignment_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "PersonAgileRoleAssignment",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_PersonOrganizationalAssignment_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "PersonOrganizationalAssignment",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_PersonOrganizationalAssignment_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "PersonOrganizationalAssignment",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_PersonOrganizationalAssignment_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "PersonOrganizationalAssignment",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_PlatformAccessChangeEvidence_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "PlatformAccessChangeEvidence",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_PlatformAccessChangeEvidence_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "PlatformAccessChangeEvidence",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_PlatformAccessChangeEvidence_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "PlatformAccessChangeEvidence",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_Position_Person_ResponsiblePersonId",
                schema: "sataxis",
                table: "Position",
                column: "ResponsiblePersonId",
                principalSchema: "sataxis",
                principalTable: "Person",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_Position_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "Position",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_Position_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "Position",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_Position_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "Position",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_PositionLaborRole_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "PositionLaborRole",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_PositionLaborRole_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "PositionLaborRole",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_PositionLaborRole_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "PositionLaborRole",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_ReportDefinition_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "ReportDefinition",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_ReportDefinition_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "ReportDefinition",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_ReportDefinition_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "ReportDefinition",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_ReportRun_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "ReportRun",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_ReportRun_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "ReportRun",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_ReportRun_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "ReportRun",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_ScheduledJob_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "ScheduledJob",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_ScheduledJob_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "ScheduledJob",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_ScheduledJob_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "ScheduledJob",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_ScheduledJobRun_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "ScheduledJobRun",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_ScheduledJobRun_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "ScheduledJobRun",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_ScheduledJobRun_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "ScheduledJobRun",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SecurityMatrix_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "SecurityMatrix",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SecurityMatrix_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "SecurityMatrix",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SecurityMatrix_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "SecurityMatrix",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SecurityMatrixApproval_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "SecurityMatrixApproval",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SecurityMatrixApproval_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "SecurityMatrixApproval",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SecurityMatrixApproval_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "SecurityMatrixApproval",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SecurityMatrixRow_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "SecurityMatrixRow",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SecurityMatrixRow_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "SecurityMatrixRow",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SecurityMatrixRow_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "SecurityMatrixRow",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SecurityMatrixVersion_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "SecurityMatrixVersion",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SecurityMatrixVersion_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "SecurityMatrixVersion",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SecurityMatrixVersion_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "SecurityMatrixVersion",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SoDRule_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "SoDRule",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SoDRule_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "SoDRule",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SoDRule_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "SoDRule",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SoDViolation_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "SoDViolation",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SoDViolation_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "SoDViolation",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SoDViolation_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "SoDViolation",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SysGroup_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "SysGroup",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SysGroup_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "SysGroup",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SysGroup_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "SysGroup",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SysGroupRole_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "SysGroupRole",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SysGroupRole_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "SysGroupRole",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SysGroupRole_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "SysGroupRole",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SysRole_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "SysRole",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SysRole_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "SysRole",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SysRole_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "SysRole",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SystemParameter_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "SystemParameter",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SystemParameter_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "SystemParameter",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SystemParameter_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "SystemParameter",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SysUser_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "SysUser",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SysUser_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "SysUser",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SysUser_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "SysUser",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SysUserGroup_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "SysUserGroup",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SysUserGroup_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "SysUserGroup",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SysUserGroup_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "SysUserGroup",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SysUserRole_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "SysUserRole",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SysUserRole_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "SysUserRole",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_SysUserRole_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "SysUserRole",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_TechnicalAccessResource_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "TechnicalAccessResource",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_TechnicalAccessResource_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "TechnicalAccessResource",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_TechnicalAccessResource_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "TechnicalAccessResource",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_TechnicalPermission_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "TechnicalPermission",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_TechnicalPermission_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "TechnicalPermission",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_TechnicalPermission_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "TechnicalPermission",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_TechnicalPermissionOperation_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "TechnicalPermissionOperation",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_TechnicalPermissionOperation_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "TechnicalPermissionOperation",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_TechnicalPermissionOperation_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "TechnicalPermissionOperation",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_TechnicalPlatform_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "TechnicalPlatform",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_TechnicalPlatform_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "TechnicalPlatform",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_TechnicalPlatform_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "TechnicalPlatform",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_TechnicalRole_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "TechnicalRole",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_TechnicalRole_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "TechnicalRole",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_TechnicalRole_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "TechnicalRole",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_TechnicalRoleOperation_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "TechnicalRoleOperation",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_TechnicalRoleOperation_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "TechnicalRoleOperation",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_TechnicalRoleOperation_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "TechnicalRoleOperation",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_WorkerControlCommand_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "WorkerControlCommand",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_WorkerControlCommand_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "WorkerControlCommand",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_WorkerControlCommand_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "WorkerControlCommand",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_WorkerNode_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "WorkerNode",
                column: "CreatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_WorkerNode_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "WorkerNode",
                column: "UpdatedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.AddForeignKey(
                name: "FK_WorkerNode_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "WorkerNode",
                column: "DeletedBySysUserId",
                principalSchema: "sataxis",
                principalTable: "SysUser",
                principalColumn: "Id",
                onDelete: ReferentialAction.NoAction);

            migrationBuilder.CreateTable(
                name: "AccessRemediationTaskOrigin",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ExecutionQueueItemId = table.Column<long>(type: "bigint", nullable: false),
                    AccessRemediationTaskId = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    DeletedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AccessRemediationTaskOrigin", x => x.Id);
                    table.ForeignKey("FK_AccessRemediationTaskOrigin_ExecutionQueueItem_ExecutionQueueItemId",
                        column: x => x.ExecutionQueueItemId, principalSchema: "sataxis", principalTable: "ExecutionQueueItem", principalColumn: "Id", onDelete: ReferentialAction.NoAction);
                    table.ForeignKey("FK_AccessRemediationTaskOrigin_AccessRemediationTask_AccessRemediationTaskId",
                        column: x => x.AccessRemediationTaskId, principalSchema: "sataxis", principalTable: "AccessRemediationTask", principalColumn: "Id", onDelete: ReferentialAction.NoAction);
                    table.ForeignKey("FK_AccessRemediationTaskOrigin_SysUser_CreatedBySysUserId",
                        column: x => x.CreatedBySysUserId, principalSchema: "sataxis", principalTable: "SysUser", principalColumn: "Id", onDelete: ReferentialAction.NoAction);
                    table.ForeignKey("FK_AccessRemediationTaskOrigin_SysUser_UpdatedBySysUserId",
                        column: x => x.UpdatedBySysUserId, principalSchema: "sataxis", principalTable: "SysUser", principalColumn: "Id", onDelete: ReferentialAction.NoAction);
                    table.ForeignKey("FK_AccessRemediationTaskOrigin_SysUser_DeletedBySysUserId",
                        column: x => x.DeletedBySysUserId, principalSchema: "sataxis", principalTable: "SysUser", principalColumn: "Id", onDelete: ReferentialAction.NoAction);
                });
            migrationBuilder.CreateIndex(
                name: "IX_AccessRemediationTaskOrigin_ExecutionQueueItemId_AccessRemediationTaskId",
                schema: "sataxis", table: "AccessRemediationTaskOrigin",
                columns: new[] { "ExecutionQueueItemId", "AccessRemediationTaskId" },
                unique: true, filter: "[IsDeleted] = 0");
            migrationBuilder.CreateIndex(
                name: "IX_AccessRemediationTaskOrigin_ExecutionQueueItemId",
                schema: "sataxis", table: "AccessRemediationTaskOrigin", column: "ExecutionQueueItemId");
            migrationBuilder.CreateIndex(
                name: "IX_AccessRemediationTaskOrigin_AccessRemediationTaskId",
                schema: "sataxis", table: "AccessRemediationTaskOrigin", column: "AccessRemediationTaskId");
            migrationBuilder.CreateIndex(
                name: "IX_AccessRemediationTaskOrigin_CreatedBySysUserId",
                schema: "sataxis", table: "AccessRemediationTaskOrigin", column: "CreatedBySysUserId");
            migrationBuilder.CreateIndex(
                name: "IX_AccessRemediationTaskOrigin_UpdatedBySysUserId",
                schema: "sataxis", table: "AccessRemediationTaskOrigin", column: "UpdatedBySysUserId");
            migrationBuilder.CreateIndex(
                name: "IX_AccessRemediationTaskOrigin_DeletedBySysUserId",
                schema: "sataxis", table: "AccessRemediationTaskOrigin", column: "DeletedBySysUserId");

            migrationBuilder.CreateTable(
                name: "BusinessProcess",
                schema: "sataxis",
                columns: table => new
                {
                    CreationPending = table.Column<bool>(type: "bit", nullable: false),
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CompanyId = table.Column<long>(type: "bigint", nullable: true),
                    Code = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false, defaultValue: ""),
                    Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false, defaultValue: "Active"),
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
                    table.PrimaryKey("PK_BusinessProcess", x => x.Id);
                    table.ForeignKey(
                        name: "FK_BusinessProcess_Company_CompanyId",
                        column: x => x.CompanyId,
                        principalSchema: "sataxis",
                        principalTable: "Company",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.NoAction);
                    table.ForeignKey(
                        name: "FK_BusinessProcess_SysUser_CreatedBySysUserId",
                        column: x => x.CreatedBySysUserId,
                        principalSchema: "sataxis",
                        principalTable: "SysUser",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.NoAction);
                    table.ForeignKey(
                        name: "FK_BusinessProcess_SysUser_DeletedBySysUserId",
                        column: x => x.DeletedBySysUserId,
                        principalSchema: "sataxis",
                        principalTable: "SysUser",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.NoAction);
                    table.ForeignKey(
                        name: "FK_BusinessProcess_SysUser_UpdatedBySysUserId",
                        column: x => x.UpdatedBySysUserId,
                        principalSchema: "sataxis",
                        principalTable: "SysUser",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.NoAction);
                });

            migrationBuilder.CreateTable(
                name: "AgileTribeBusinessProcess",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    AgileTribeId = table.Column<long>(type: "bigint", nullable: false),
                    BusinessProcessId = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    DeletedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AgileTribeBusinessProcess", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AgileTribeBusinessProcess_AgileTribe_AgileTribeId",
                        column: x => x.AgileTribeId,
                        principalSchema: "sataxis",
                        principalTable: "AgileTribe",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.NoAction);
                    table.ForeignKey(
                        name: "FK_AgileTribeBusinessProcess_BusinessProcess_BusinessProcessId",
                        column: x => x.BusinessProcessId,
                        principalSchema: "sataxis",
                        principalTable: "BusinessProcess",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.NoAction);
                    table.ForeignKey(
                        name: "FK_AgileTribeBusinessProcess_SysUser_CreatedBySysUserId",
                        column: x => x.CreatedBySysUserId,
                        principalSchema: "sataxis",
                        principalTable: "SysUser",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.NoAction);
                    table.ForeignKey(
                        name: "FK_AgileTribeBusinessProcess_SysUser_DeletedBySysUserId",
                        column: x => x.DeletedBySysUserId,
                        principalSchema: "sataxis",
                        principalTable: "SysUser",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.NoAction);
                    table.ForeignKey(
                        name: "FK_AgileTribeBusinessProcess_SysUser_UpdatedBySysUserId",
                        column: x => x.UpdatedBySysUserId,
                        principalSchema: "sataxis",
                        principalTable: "SysUser",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.NoAction);
                });

            migrationBuilder.CreateTable(
                name: "BusinessApplicationBusinessProcess",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    BusinessApplicationId = table.Column<long>(type: "bigint", nullable: false),
                    BusinessProcessId = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DeletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    UpdatedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    DeletedBySysUserId = table.Column<long>(type: "bigint", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BusinessApplicationBusinessProcess", x => x.Id);
                    table.ForeignKey(
                        name: "FK_BusinessApplicationBusinessProcess_BusinessApplication_BusinessApplicationId",
                        column: x => x.BusinessApplicationId,
                        principalSchema: "sataxis",
                        principalTable: "BusinessApplication",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.NoAction);
                    table.ForeignKey(
                        name: "FK_BusinessApplicationBusinessProcess_BusinessProcess_BusinessProcessId",
                        column: x => x.BusinessProcessId,
                        principalSchema: "sataxis",
                        principalTable: "BusinessProcess",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.NoAction);
                    table.ForeignKey(
                        name: "FK_BusinessApplicationBusinessProcess_SysUser_CreatedBySysUserId",
                        column: x => x.CreatedBySysUserId,
                        principalSchema: "sataxis",
                        principalTable: "SysUser",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.NoAction);
                    table.ForeignKey(
                        name: "FK_BusinessApplicationBusinessProcess_SysUser_DeletedBySysUserId",
                        column: x => x.DeletedBySysUserId,
                        principalSchema: "sataxis",
                        principalTable: "SysUser",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.NoAction);
                    table.ForeignKey(
                        name: "FK_BusinessApplicationBusinessProcess_SysUser_UpdatedBySysUserId",
                        column: x => x.UpdatedBySysUserId,
                        principalSchema: "sataxis",
                        principalTable: "SysUser",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.NoAction);
                });

            migrationBuilder.CreateIndex(name: "IX_BusinessProcess_CompanyId", schema: "sataxis", table: "BusinessProcess", column: "CompanyId");
            migrationBuilder.CreateIndex(name: "IX_BusinessProcess_CompanyId_Code", schema: "sataxis", table: "BusinessProcess", columns: new[] { "CompanyId", "Code" }, unique: true, filter: "[IsDeleted] = 0");
            migrationBuilder.CreateIndex(name: "IX_BusinessProcess_CreatedBySysUserId", schema: "sataxis", table: "BusinessProcess", column: "CreatedBySysUserId");
            migrationBuilder.CreateIndex(name: "IX_BusinessProcess_DeletedBySysUserId", schema: "sataxis", table: "BusinessProcess", column: "DeletedBySysUserId");
            migrationBuilder.CreateIndex(name: "IX_BusinessProcess_PublicId", schema: "sataxis", table: "BusinessProcess", column: "PublicId", unique: true);
            migrationBuilder.CreateIndex(name: "IX_BusinessProcess_UpdatedBySysUserId", schema: "sataxis", table: "BusinessProcess", column: "UpdatedBySysUserId");
            migrationBuilder.CreateIndex(name: "IX_AgileTribeBusinessProcess_AgileTribeId_BusinessProcessId", schema: "sataxis", table: "AgileTribeBusinessProcess", columns: new[] { "AgileTribeId", "BusinessProcessId" }, unique: true, filter: "[IsDeleted] = 0");
            migrationBuilder.CreateIndex(name: "IX_AgileTribeBusinessProcess_BusinessProcessId", schema: "sataxis", table: "AgileTribeBusinessProcess", column: "BusinessProcessId");
            migrationBuilder.CreateIndex(name: "IX_AgileTribeBusinessProcess_CreatedBySysUserId", schema: "sataxis", table: "AgileTribeBusinessProcess", column: "CreatedBySysUserId");
            migrationBuilder.CreateIndex(name: "IX_AgileTribeBusinessProcess_DeletedBySysUserId", schema: "sataxis", table: "AgileTribeBusinessProcess", column: "DeletedBySysUserId");
            migrationBuilder.CreateIndex(name: "IX_AgileTribeBusinessProcess_UpdatedBySysUserId", schema: "sataxis", table: "AgileTribeBusinessProcess", column: "UpdatedBySysUserId");
            migrationBuilder.CreateIndex(name: "IX_BusinessApplicationBusinessProcess_BusinessApplicationId_BusinessProcessId", schema: "sataxis", table: "BusinessApplicationBusinessProcess", columns: new[] { "BusinessApplicationId", "BusinessProcessId" }, unique: true, filter: "[IsDeleted] = 0");
            migrationBuilder.CreateIndex(name: "IX_BusinessApplicationBusinessProcess_BusinessProcessId", schema: "sataxis", table: "BusinessApplicationBusinessProcess", column: "BusinessProcessId");
            migrationBuilder.CreateIndex(name: "IX_BusinessApplicationBusinessProcess_CreatedBySysUserId", schema: "sataxis", table: "BusinessApplicationBusinessProcess", column: "CreatedBySysUserId");
            migrationBuilder.CreateIndex(name: "IX_BusinessApplicationBusinessProcess_DeletedBySysUserId", schema: "sataxis", table: "BusinessApplicationBusinessProcess", column: "DeletedBySysUserId");
            migrationBuilder.CreateIndex(name: "IX_BusinessApplicationBusinessProcess_UpdatedBySysUserId", schema: "sataxis", table: "BusinessApplicationBusinessProcess", column: "UpdatedBySysUserId");
            CreateAccountDiscoverySchema(migrationBuilder);
            migrationBuilder.CreateTable(
                name: "PersonOrganizationalMovement",
                schema: "sataxis",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    PersonId = table.Column<long>(type: "bigint", nullable: false),
                    SourceAssignmentId = table.Column<long>(type: "bigint", nullable: false),
                    TargetAssignmentId = table.Column<long>(type: "bigint", nullable: false),
                    ReturnAssignmentId = table.Column<long>(type: "bigint", nullable: true),
                    PreparationQueueItemId = table.Column<long>(type: "bigint", nullable: false),
                    RequestedStartAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RequestedReturnAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    OriginalValidTo = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    OriginalClosureReason = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: true),
                    CancelledAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CompensatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Reason = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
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
                    table.PrimaryKey("PK_PersonOrganizationalMovement", x => x.Id);
                    table.CheckConstraint("CK_PersonOrganizationalMovement_Period", "[RequestedReturnAt] IS NULL OR [RequestedReturnAt] > [RequestedStartAt]");
                    table.ForeignKey(
                        name: "FK_PersonOrganizationalMovement_ExecutionQueueItem_PreparationQueueItemId",
                        column: x => x.PreparationQueueItemId,
                        principalSchema: "sataxis",
                        principalTable: "ExecutionQueueItem",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_PersonOrganizationalMovement_PersonOrganizationalAssignment_ReturnAssignmentId",
                        column: x => x.ReturnAssignmentId,
                        principalSchema: "sataxis",
                        principalTable: "PersonOrganizationalAssignment",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_PersonOrganizationalMovement_PersonOrganizationalAssignment_SourceAssignmentId",
                        column: x => x.SourceAssignmentId,
                        principalSchema: "sataxis",
                        principalTable: "PersonOrganizationalAssignment",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_PersonOrganizationalMovement_PersonOrganizationalAssignment_TargetAssignmentId",
                        column: x => x.TargetAssignmentId,
                        principalSchema: "sataxis",
                        principalTable: "PersonOrganizationalAssignment",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_PersonOrganizationalMovement_Person_PersonId",
                        column: x => x.PersonId,
                        principalSchema: "sataxis",
                        principalTable: "Person",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_PersonOrganizationalMovement_SysUser_CreatedBySysUserId",
                        column: x => x.CreatedBySysUserId,
                        principalSchema: "sataxis",
                        principalTable: "SysUser",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_PersonOrganizationalMovement_SysUser_DeletedBySysUserId",
                        column: x => x.DeletedBySysUserId,
                        principalSchema: "sataxis",
                        principalTable: "SysUser",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_PersonOrganizationalMovement_SysUser_UpdatedBySysUserId",
                        column: x => x.UpdatedBySysUserId,
                        principalSchema: "sataxis",
                        principalTable: "SysUser",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_PersonOrganizationalAssignment_ContinuationOfAssignmentId",
                schema: "sataxis",
                table: "PersonOrganizationalAssignment",
                column: "ContinuationOfAssignmentId");

            migrationBuilder.CreateIndex(
                name: "IX_PersonOrganizationalMovement_CreatedBySysUserId",
                schema: "sataxis",
                table: "PersonOrganizationalMovement",
                column: "CreatedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_PersonOrganizationalMovement_DeletedBySysUserId",
                schema: "sataxis",
                table: "PersonOrganizationalMovement",
                column: "DeletedBySysUserId");

            migrationBuilder.CreateIndex(
                name: "IX_PersonOrganizationalMovement_PersonId_RequestedStartAt",
                schema: "sataxis",
                table: "PersonOrganizationalMovement",
                columns: new[] { "PersonId", "RequestedStartAt" });

            migrationBuilder.CreateIndex(
                name: "IX_PersonOrganizationalMovement_PreparationQueueItemId",
                schema: "sataxis",
                table: "PersonOrganizationalMovement",
                column: "PreparationQueueItemId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PersonOrganizationalMovement_PublicId",
                schema: "sataxis",
                table: "PersonOrganizationalMovement",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PersonOrganizationalMovement_ReturnAssignmentId",
                schema: "sataxis",
                table: "PersonOrganizationalMovement",
                column: "ReturnAssignmentId");

            migrationBuilder.CreateIndex(
                name: "IX_PersonOrganizationalMovement_SourceAssignmentId",
                schema: "sataxis",
                table: "PersonOrganizationalMovement",
                column: "SourceAssignmentId");

            migrationBuilder.CreateIndex(
                name: "IX_PersonOrganizationalMovement_TargetAssignmentId",
                schema: "sataxis",
                table: "PersonOrganizationalMovement",
                column: "TargetAssignmentId");

            migrationBuilder.CreateIndex(
                name: "IX_PersonOrganizationalMovement_UpdatedBySysUserId",
                schema: "sataxis",
                table: "PersonOrganizationalMovement",
                column: "UpdatedBySysUserId");

            migrationBuilder.AddForeignKey(
                name: "FK_PersonOrganizationalAssignment_PersonOrganizationalAssignment_ContinuationOfAssignmentId",
                schema: "sataxis",
                table: "PersonOrganizationalAssignment",
                column: "ContinuationOfAssignmentId",
                principalSchema: "sataxis",
                principalTable: "PersonOrganizationalAssignment",
                principalColumn: "Id");
            AddInitialAccessDeviationTracking(migrationBuilder);
            AddInitialSapRoleWriteAttempt(migrationBuilder);
            AddInitialNotificationCenter(migrationBuilder);
            AddInitialEmailDelivery(migrationBuilder);
            migrationBuilder.CreateIndex(name: "IX_TechnicalPermission_VisibleName", schema: "sataxis", table: "TechnicalPermission", columns: new[] { "Name", "Id" }, filter: "[IsDeleted] = 0").Annotation("SqlServer:Include", new[] { "Code", "PublicId", "BusinessApplicationId", "ConnectorId", "TechnicalAccessResourceId", "Status", "Criticality" });
            migrationBuilder.CreateIndex(name: "IX_TechnicalRole_VisibleName", schema: "sataxis", table: "TechnicalRole", columns: new[] { "Name", "Id" }, filter: "[IsDeleted] = 0").Annotation("SqlServer:Include", new[] { "Code", "PublicId", "BusinessApplicationId", "ConnectorId", "MaterializationMode", "Status", "Criticality" });
            migrationBuilder.Sql(SATAxis.Infrastructure.Operations.TechnicalRoleDestinationSql.CreateFunctionSql);
            migrationBuilder.Sql(SATAxis.Infrastructure.Data.OrganizationUnitDescendantSql.CreateFunctionSql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS [sataxis].[TechnicalRolesByDestination];");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS [sataxis].[OrganizationUnitDescendants];");
            RemoveInitialEmailDelivery(migrationBuilder);
            RemoveInitialNotificationCenter(migrationBuilder);
            migrationBuilder.DropTable(name: "SapRoleWriteAttempt", schema: "sataxis");
            RemoveInitialAccessDeviationTracking(migrationBuilder);
            migrationBuilder.DropTable(name: "PersonOrganizationalMovement", schema: "sataxis");
            migrationBuilder.DropForeignKey(name: "FK_PersonOrganizationalAssignment_PersonOrganizationalAssignment_ContinuationOfAssignmentId",
                schema: "sataxis", table: "PersonOrganizationalAssignment");
            DropAccountDiscoverySchema(migrationBuilder);
            migrationBuilder.DropTable(name: "AgileTribeBusinessProcess", schema: "sataxis");
            migrationBuilder.DropTable(name: "BusinessApplicationBusinessProcess", schema: "sataxis");
            migrationBuilder.DropTable(name: "BusinessProcess", schema: "sataxis");

            migrationBuilder.DropTable(name: "AccessRemediationTaskOrigin", schema: "sataxis");

            migrationBuilder.DropForeignKey(
                name: "FK_MatrixImportBatch_MatrixGroup_MatrixGroupId",
                schema: "sataxis",
                table: "MatrixImportBatch");

            migrationBuilder.DropForeignKey(
                name: "FK_SecurityMatrix_MatrixGroup_MatrixGroupId",
                schema: "sataxis",
                table: "SecurityMatrix");

            migrationBuilder.DropForeignKey(
                name: "FK_AccessDeviation_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "AccessDeviation");

            migrationBuilder.DropForeignKey(
                name: "FK_AccessDeviation_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "AccessDeviation");

            migrationBuilder.DropForeignKey(
                name: "FK_AccessDeviation_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "AccessDeviation");

            migrationBuilder.DropForeignKey(
                name: "FK_AccessGovernancePolicy_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "AccessGovernancePolicy");

            migrationBuilder.DropForeignKey(
                name: "FK_AccessGovernancePolicy_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "AccessGovernancePolicy");

            migrationBuilder.DropForeignKey(
                name: "FK_AccessGovernancePolicy_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "AccessGovernancePolicy");

            migrationBuilder.DropForeignKey(
                name: "FK_AccessPolicyException_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "AccessPolicyException");

            migrationBuilder.DropForeignKey(
                name: "FK_AccessPolicyException_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "AccessPolicyException");

            migrationBuilder.DropForeignKey(
                name: "FK_AccessPolicyException_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "AccessPolicyException");

            migrationBuilder.DropForeignKey(
                name: "FK_AccessReconciliationResult_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "AccessReconciliationResult");

            migrationBuilder.DropForeignKey(
                name: "FK_AccessReconciliationResult_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "AccessReconciliationResult");

            migrationBuilder.DropForeignKey(
                name: "FK_AccessReconciliationResult_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "AccessReconciliationResult");

            migrationBuilder.DropForeignKey(
                name: "FK_AccessReconciliationRun_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "AccessReconciliationRun");

            migrationBuilder.DropForeignKey(
                name: "FK_AccessReconciliationRun_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "AccessReconciliationRun");

            migrationBuilder.DropForeignKey(
                name: "FK_AccessReconciliationRun_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "AccessReconciliationRun");

            migrationBuilder.DropForeignKey(
                name: "FK_AccessRemediationApproval_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "AccessRemediationApproval");

            migrationBuilder.DropForeignKey(
                name: "FK_AccessRemediationApproval_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "AccessRemediationApproval");

            migrationBuilder.DropForeignKey(
                name: "FK_AccessRemediationApproval_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "AccessRemediationApproval");

            migrationBuilder.DropForeignKey(
                name: "FK_AccessRemediationEvidence_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "AccessRemediationEvidence");

            migrationBuilder.DropForeignKey(
                name: "FK_AccessRemediationEvidence_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "AccessRemediationEvidence");

            migrationBuilder.DropForeignKey(
                name: "FK_AccessRemediationEvidence_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "AccessRemediationEvidence");

            migrationBuilder.DropForeignKey(
                name: "FK_AccessRemediationTask_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "AccessRemediationTask");

            migrationBuilder.DropForeignKey(
                name: "FK_AccessRemediationTask_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "AccessRemediationTask");

            migrationBuilder.DropForeignKey(
                name: "FK_AccessRemediationTask_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "AccessRemediationTask");

            migrationBuilder.DropForeignKey(
                name: "FK_Account_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "Account");

            migrationBuilder.DropForeignKey(
                name: "FK_Account_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "Account");

            migrationBuilder.DropForeignKey(
                name: "FK_Account_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "Account");

            migrationBuilder.DropForeignKey(
                name: "FK_AccountTechnicalConnection_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "AccountTechnicalConnection");

            migrationBuilder.DropForeignKey(
                name: "FK_AccountTechnicalConnection_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "AccountTechnicalConnection");

            migrationBuilder.DropForeignKey(
                name: "FK_AccountTechnicalConnection_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "AccountTechnicalConnection");

            migrationBuilder.DropForeignKey(
                name: "FK_AccountTechnicalPermissionAssignment_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "AccountTechnicalPermissionAssignment");

            migrationBuilder.DropForeignKey(
                name: "FK_AccountTechnicalPermissionAssignment_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "AccountTechnicalPermissionAssignment");

            migrationBuilder.DropForeignKey(
                name: "FK_AccountTechnicalPermissionAssignment_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "AccountTechnicalPermissionAssignment");

            migrationBuilder.DropForeignKey(
                name: "FK_AccountTechnicalPermissionAssignmentSource_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "AccountTechnicalPermissionAssignmentSource");

            migrationBuilder.DropForeignKey(
                name: "FK_AccountTechnicalPermissionAssignmentSource_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "AccountTechnicalPermissionAssignmentSource");

            migrationBuilder.DropForeignKey(
                name: "FK_AccountTechnicalPermissionAssignmentSource_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "AccountTechnicalPermissionAssignmentSource");

            migrationBuilder.DropForeignKey(
                name: "FK_AccountTechnicalRoleAssignment_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "AccountTechnicalRoleAssignment");

            migrationBuilder.DropForeignKey(
                name: "FK_AccountTechnicalRoleAssignment_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "AccountTechnicalRoleAssignment");

            migrationBuilder.DropForeignKey(
                name: "FK_AccountTechnicalRoleAssignment_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "AccountTechnicalRoleAssignment");

            migrationBuilder.DropForeignKey(
                name: "FK_AccountTechnicalRoleAssignmentSource_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "AccountTechnicalRoleAssignmentSource");

            migrationBuilder.DropForeignKey(
                name: "FK_AccountTechnicalRoleAssignmentSource_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "AccountTechnicalRoleAssignmentSource");

            migrationBuilder.DropForeignKey(
                name: "FK_AccountTechnicalRoleAssignmentSource_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "AccountTechnicalRoleAssignmentSource");

            migrationBuilder.DropForeignKey(
                name: "FK_ActionGovernancePolicy_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "ActionGovernancePolicy");

            migrationBuilder.DropForeignKey(
                name: "FK_ActionGovernancePolicy_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "ActionGovernancePolicy");

            migrationBuilder.DropForeignKey(
                name: "FK_ActionGovernancePolicy_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "ActionGovernancePolicy");

            migrationBuilder.DropForeignKey(
                name: "FK_AgileChapter_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "AgileChapter");

            migrationBuilder.DropForeignKey(
                name: "FK_AgileChapter_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "AgileChapter");

            migrationBuilder.DropForeignKey(
                name: "FK_AgileChapter_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "AgileChapter");

            migrationBuilder.DropForeignKey(
                name: "FK_AgileGuild_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "AgileGuild");

            migrationBuilder.DropForeignKey(
                name: "FK_AgileGuild_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "AgileGuild");

            migrationBuilder.DropForeignKey(
                name: "FK_AgileGuild_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "AgileGuild");

            migrationBuilder.DropForeignKey(
                name: "FK_AgileRole_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "AgileRole");

            migrationBuilder.DropForeignKey(
                name: "FK_AgileRole_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "AgileRole");

            migrationBuilder.DropForeignKey(
                name: "FK_AgileRole_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "AgileRole");

            migrationBuilder.DropForeignKey(
                name: "FK_AgileSquad_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "AgileSquad");

            migrationBuilder.DropForeignKey(
                name: "FK_AgileSquad_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "AgileSquad");

            migrationBuilder.DropForeignKey(
                name: "FK_AgileSquad_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "AgileSquad");

            migrationBuilder.DropForeignKey(
                name: "FK_AgileStructureRoleConfiguration_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "AgileStructureRoleConfiguration");

            migrationBuilder.DropForeignKey(
                name: "FK_AgileStructureRoleConfiguration_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "AgileStructureRoleConfiguration");

            migrationBuilder.DropForeignKey(
                name: "FK_AgileStructureRoleConfiguration_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "AgileStructureRoleConfiguration");

            migrationBuilder.DropForeignKey(
                name: "FK_AgileTribe_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "AgileTribe");

            migrationBuilder.DropForeignKey(
                name: "FK_AgileTribe_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "AgileTribe");

            migrationBuilder.DropForeignKey(
                name: "FK_AgileTribe_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "AgileTribe");

            migrationBuilder.DropForeignKey(
                name: "FK_ApplicationConnectorAccountRecipient_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "ApplicationConnectorAccountRecipient");

            migrationBuilder.DropForeignKey(
                name: "FK_ApplicationConnectorAccountRecipient_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "ApplicationConnectorAccountRecipient");

            migrationBuilder.DropForeignKey(
                name: "FK_ApplicationConnectorAccountRecipient_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "ApplicationConnectorAccountRecipient");

            migrationBuilder.DropForeignKey(
                name: "FK_AuditLog_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "AuditLog");

            migrationBuilder.DropForeignKey(
                name: "FK_AuditLog_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "AuditLog");

            migrationBuilder.DropForeignKey(
                name: "FK_AuditLog_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "AuditLog");

            migrationBuilder.DropForeignKey(
                name: "FK_AutomatedRemediationRun_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "AutomatedRemediationRun");

            migrationBuilder.DropForeignKey(
                name: "FK_AutomatedRemediationRun_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "AutomatedRemediationRun");

            migrationBuilder.DropForeignKey(
                name: "FK_AutomatedRemediationRun_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "AutomatedRemediationRun");

            migrationBuilder.DropForeignKey(
                name: "FK_BusinessApplication_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "BusinessApplication");

            migrationBuilder.DropForeignKey(
                name: "FK_BusinessApplication_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "BusinessApplication");

            migrationBuilder.DropForeignKey(
                name: "FK_BusinessApplication_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "BusinessApplication");

            migrationBuilder.DropForeignKey(
                name: "FK_BusinessApplicationConnector_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "BusinessApplicationConnector");

            migrationBuilder.DropForeignKey(
                name: "FK_BusinessApplicationConnector_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "BusinessApplicationConnector");

            migrationBuilder.DropForeignKey(
                name: "FK_BusinessApplicationConnector_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "BusinessApplicationConnector");




            migrationBuilder.DropForeignKey(
                name: "FK_CertificationCampaign_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "CertificationCampaign");

            migrationBuilder.DropForeignKey(
                name: "FK_CertificationCampaign_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "CertificationCampaign");

            migrationBuilder.DropForeignKey(
                name: "FK_CertificationCampaign_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "CertificationCampaign");

            migrationBuilder.DropForeignKey(
                name: "FK_CertificationCampaignEvent_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "CertificationCampaignEvent");

            migrationBuilder.DropForeignKey(
                name: "FK_CertificationCampaignEvent_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "CertificationCampaignEvent");

            migrationBuilder.DropForeignKey(
                name: "FK_CertificationCampaignEvent_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "CertificationCampaignEvent");

            migrationBuilder.DropForeignKey(
                name: "FK_CertificationCampaignRun_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "CertificationCampaignRun");

            migrationBuilder.DropForeignKey(
                name: "FK_CertificationCampaignRun_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "CertificationCampaignRun");

            migrationBuilder.DropForeignKey(
                name: "FK_CertificationCampaignRun_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "CertificationCampaignRun");

            migrationBuilder.DropForeignKey(
                name: "FK_CertificationEvidencePackage_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "CertificationEvidencePackage");

            migrationBuilder.DropForeignKey(
                name: "FK_CertificationEvidencePackage_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "CertificationEvidencePackage");

            migrationBuilder.DropForeignKey(
                name: "FK_CertificationEvidencePackage_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "CertificationEvidencePackage");

            migrationBuilder.DropForeignKey(
                name: "FK_CertificationEvidencePackageItem_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "CertificationEvidencePackageItem");

            migrationBuilder.DropForeignKey(
                name: "FK_CertificationEvidencePackageItem_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "CertificationEvidencePackageItem");

            migrationBuilder.DropForeignKey(
                name: "FK_CertificationEvidencePackageItem_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "CertificationEvidencePackageItem");

            migrationBuilder.DropForeignKey(
                name: "FK_CertificationItem_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "CertificationItem");

            migrationBuilder.DropForeignKey(
                name: "FK_CertificationItem_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "CertificationItem");

            migrationBuilder.DropForeignKey(
                name: "FK_CertificationItem_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "CertificationItem");

            migrationBuilder.DropForeignKey(
                name: "FK_CertificationItemAnnotation_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "CertificationItemAnnotation");

            migrationBuilder.DropForeignKey(
                name: "FK_CertificationItemAnnotation_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "CertificationItemAnnotation");

            migrationBuilder.DropForeignKey(
                name: "FK_CertificationItemAnnotation_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "CertificationItemAnnotation");

            migrationBuilder.DropForeignKey(
                name: "FK_Company_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "Company");

            migrationBuilder.DropForeignKey(
                name: "FK_Company_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "Company");

            migrationBuilder.DropForeignKey(
                name: "FK_Company_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "Company");

            migrationBuilder.DropForeignKey(
                name: "FK_TechnicalConnection_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "TechnicalConnection");

            migrationBuilder.DropForeignKey(
                name: "FK_TechnicalConnection_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "TechnicalConnection");

            migrationBuilder.DropForeignKey(
                name: "FK_TechnicalConnection_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "TechnicalConnection");

            migrationBuilder.DropForeignKey(
                name: "FK_TechnicalConnection_TechnicalPlatform",
                schema: "sataxis",
                table: "TechnicalConnection");

            migrationBuilder.DropForeignKey(
                name: "FK_Connector_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "Connector");

            migrationBuilder.DropForeignKey(
                name: "FK_Connector_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "Connector");

            migrationBuilder.DropForeignKey(
                name: "FK_Connector_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "Connector");

            migrationBuilder.DropForeignKey(
                name: "FK_TechnicalConnectionParameter_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "TechnicalConnectionParameter");

            migrationBuilder.DropForeignKey(
                name: "FK_TechnicalConnectionParameter_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "TechnicalConnectionParameter");

            migrationBuilder.DropForeignKey(
                name: "FK_TechnicalConnectionParameter_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "TechnicalConnectionParameter");

            migrationBuilder.DropForeignKey(
                name: "FK_ConnectorOperationConfiguration_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "ConnectorOperationConfiguration");

            migrationBuilder.DropForeignKey(
                name: "FK_ConnectorOperationConfiguration_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "ConnectorOperationConfiguration");

            migrationBuilder.DropForeignKey(
                name: "FK_ConnectorOperationConfiguration_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "ConnectorOperationConfiguration");

            migrationBuilder.DropForeignKey(
                name: "FK_ConnectorRawSnapshot_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "ConnectorRawSnapshot");

            migrationBuilder.DropForeignKey(
                name: "FK_ConnectorRawSnapshot_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "ConnectorRawSnapshot");

            migrationBuilder.DropForeignKey(
                name: "FK_ConnectorRawSnapshot_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "ConnectorRawSnapshot");

            migrationBuilder.DropForeignKey(
                name: "FK_ConnectorRun_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "ConnectorRun");

            migrationBuilder.DropForeignKey(
                name: "FK_ConnectorRun_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "ConnectorRun");

            migrationBuilder.DropForeignKey(
                name: "FK_ConnectorRun_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "ConnectorRun");

            migrationBuilder.DropForeignKey(
                name: "FK_ConnectorRunLog_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "ConnectorRunLog");

            migrationBuilder.DropForeignKey(
                name: "FK_ConnectorRunLog_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "ConnectorRunLog");

            migrationBuilder.DropForeignKey(
                name: "FK_ConnectorRunLog_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "ConnectorRunLog");

            migrationBuilder.DropForeignKey(
                name: "FK_ConnectorSyncError_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "ConnectorSyncError");

            migrationBuilder.DropForeignKey(
                name: "FK_ConnectorSyncError_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "ConnectorSyncError");

            migrationBuilder.DropForeignKey(
                name: "FK_ConnectorSyncError_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "ConnectorSyncError");

            migrationBuilder.DropForeignKey(
                name: "FK_ConnectorSyncWarning_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "ConnectorSyncWarning");

            migrationBuilder.DropForeignKey(
                name: "FK_ConnectorSyncWarning_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "ConnectorSyncWarning");

            migrationBuilder.DropForeignKey(
                name: "FK_ConnectorSyncWarning_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "ConnectorSyncWarning");

            migrationBuilder.DropForeignKey(
                name: "FK_CostCenter_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "CostCenter");

            migrationBuilder.DropForeignKey(
                name: "FK_CostCenter_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "CostCenter");

            migrationBuilder.DropForeignKey(
                name: "FK_CostCenter_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "CostCenter");

            migrationBuilder.DropForeignKey(
                name: "FK_DetectedAccount_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "DetectedAccount");

            migrationBuilder.DropForeignKey(
                name: "FK_DetectedAccount_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "DetectedAccount");

            migrationBuilder.DropForeignKey(
                name: "FK_DetectedAccount_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "DetectedAccount");

            migrationBuilder.DropForeignKey(
                name: "FK_DetectedIdentity_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "DetectedIdentity");

            migrationBuilder.DropForeignKey(
                name: "FK_DetectedIdentity_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "DetectedIdentity");

            migrationBuilder.DropForeignKey(
                name: "FK_DetectedIdentity_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "DetectedIdentity");

            migrationBuilder.DropForeignKey(
                name: "FK_DetectedTechnicalAccess_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "DetectedTechnicalAccess");

            migrationBuilder.DropForeignKey(
                name: "FK_DetectedTechnicalAccess_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "DetectedTechnicalAccess");

            migrationBuilder.DropForeignKey(
                name: "FK_DetectedTechnicalAccess_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "DetectedTechnicalAccess");

            migrationBuilder.DropForeignKey(
                name: "FK_ExecutionQueueItem_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "ExecutionQueueItem");

            migrationBuilder.DropForeignKey(
                name: "FK_ExecutionQueueItem_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "ExecutionQueueItem");

            migrationBuilder.DropForeignKey(
                name: "FK_ExecutionQueueItem_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "ExecutionQueueItem");

            migrationBuilder.DropForeignKey(
                name: "FK_ExecutionQueueItemLog_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "ExecutionQueueItemLog");

            migrationBuilder.DropForeignKey(
                name: "FK_ExecutionQueueItemLog_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "ExecutionQueueItemLog");

            migrationBuilder.DropForeignKey(
                name: "FK_ExecutionQueueItemLog_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "ExecutionQueueItemLog");

            migrationBuilder.DropForeignKey(
                name: "FK_ExecutionQueueItemResource_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "ExecutionQueueItemResource");

            migrationBuilder.DropForeignKey(
                name: "FK_ExecutionQueueItemResource_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "ExecutionQueueItemResource");

            migrationBuilder.DropForeignKey(
                name: "FK_ExecutionQueueItemResource_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "ExecutionQueueItemResource");

            migrationBuilder.DropForeignKey(
                name: "FK_LaborRole_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "LaborRole");

            migrationBuilder.DropForeignKey(
                name: "FK_LaborRole_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "LaborRole");

            migrationBuilder.DropForeignKey(
                name: "FK_LaborRole_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "LaborRole");

            migrationBuilder.DropForeignKey(
                name: "FK_LaborRoleTechnicalPermissionRequirement_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "LaborRoleTechnicalPermissionRequirement");

            migrationBuilder.DropForeignKey(
                name: "FK_LaborRoleTechnicalPermissionRequirement_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "LaborRoleTechnicalPermissionRequirement");

            migrationBuilder.DropForeignKey(
                name: "FK_LaborRoleTechnicalPermissionRequirement_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "LaborRoleTechnicalPermissionRequirement");

            migrationBuilder.DropForeignKey(
                name: "FK_LaborRoleTechnicalRoleRequirement_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "LaborRoleTechnicalRoleRequirement");

            migrationBuilder.DropForeignKey(
                name: "FK_LaborRoleTechnicalRoleRequirement_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "LaborRoleTechnicalRoleRequirement");

            migrationBuilder.DropForeignKey(
                name: "FK_LaborRoleTechnicalRoleRequirement_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "LaborRoleTechnicalRoleRequirement");

            migrationBuilder.DropForeignKey(
                name: "FK_MatrixGroup_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "MatrixGroup");

            migrationBuilder.DropForeignKey(
                name: "FK_MatrixGroup_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "MatrixGroup");

            migrationBuilder.DropForeignKey(
                name: "FK_MatrixGroup_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "MatrixGroup");

            migrationBuilder.DropForeignKey(
                name: "FK_MatrixImportBatch_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "MatrixImportBatch");

            migrationBuilder.DropForeignKey(
                name: "FK_MatrixImportBatch_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "MatrixImportBatch");

            migrationBuilder.DropForeignKey(
                name: "FK_MatrixImportBatch_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "MatrixImportBatch");

            migrationBuilder.DropForeignKey(
                name: "FK_MatrixImportChange_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "MatrixImportChange");

            migrationBuilder.DropForeignKey(
                name: "FK_MatrixImportChange_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "MatrixImportChange");

            migrationBuilder.DropForeignKey(
                name: "FK_MatrixImportChange_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "MatrixImportChange");

            migrationBuilder.DropForeignKey(
                name: "FK_MatrixImportCommit_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "MatrixImportCommit");

            migrationBuilder.DropForeignKey(
                name: "FK_MatrixImportCommit_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "MatrixImportCommit");

            migrationBuilder.DropForeignKey(
                name: "FK_MatrixImportCommit_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "MatrixImportCommit");

            migrationBuilder.DropForeignKey(
                name: "FK_MatrixImportFile_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "MatrixImportFile");

            migrationBuilder.DropForeignKey(
                name: "FK_MatrixImportFile_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "MatrixImportFile");

            migrationBuilder.DropForeignKey(
                name: "FK_MatrixImportFile_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "MatrixImportFile");

            migrationBuilder.DropForeignKey(
                name: "FK_MatrixImportRow_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "MatrixImportRow");

            migrationBuilder.DropForeignKey(
                name: "FK_MatrixImportRow_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "MatrixImportRow");

            migrationBuilder.DropForeignKey(
                name: "FK_MatrixImportRow_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "MatrixImportRow");

            migrationBuilder.DropForeignKey(
                name: "FK_MatrixImportWarning_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "MatrixImportWarning");

            migrationBuilder.DropForeignKey(
                name: "FK_MatrixImportWarning_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "MatrixImportWarning");

            migrationBuilder.DropForeignKey(
                name: "FK_MatrixImportWarning_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "MatrixImportWarning");

            migrationBuilder.DropForeignKey(
                name: "FK_MatrixTemplate_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "MatrixTemplate");

            migrationBuilder.DropForeignKey(
                name: "FK_MatrixTemplate_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "MatrixTemplate");

            migrationBuilder.DropForeignKey(
                name: "FK_MatrixTemplate_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "MatrixTemplate");

            migrationBuilder.DropForeignKey(
                name: "FK_MatrixTemplateField_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "MatrixTemplateField");

            migrationBuilder.DropForeignKey(
                name: "FK_MatrixTemplateField_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "MatrixTemplateField");

            migrationBuilder.DropForeignKey(
                name: "FK_MatrixTemplateField_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "MatrixTemplateField");

            migrationBuilder.DropForeignKey(
                name: "FK_Notification_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "Notification");

            migrationBuilder.DropForeignKey(
                name: "FK_Notification_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "Notification");

            migrationBuilder.DropForeignKey(
                name: "FK_Notification_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "Notification");

            migrationBuilder.DropForeignKey(
                name: "FK_OrganizationUnit_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "OrganizationUnit");

            migrationBuilder.DropForeignKey(
                name: "FK_OrganizationUnit_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "OrganizationUnit");

            migrationBuilder.DropForeignKey(
                name: "FK_OrganizationUnit_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "OrganizationUnit");

            migrationBuilder.DropForeignKey(
                name: "FK_OrganizationUnitPosition_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "OrganizationUnitPosition");

            migrationBuilder.DropForeignKey(
                name: "FK_OrganizationUnitPosition_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "OrganizationUnitPosition");

            migrationBuilder.DropForeignKey(
                name: "FK_OrganizationUnitPosition_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "OrganizationUnitPosition");

            migrationBuilder.DropForeignKey(
                name: "FK_OrganizationUnitPositionLaborRole_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "OrganizationUnitPositionLaborRole");

            migrationBuilder.DropForeignKey(
                name: "FK_OrganizationUnitPositionLaborRole_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "OrganizationUnitPositionLaborRole");

            migrationBuilder.DropForeignKey(
                name: "FK_OrganizationUnitPositionLaborRole_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "OrganizationUnitPositionLaborRole");

            migrationBuilder.DropForeignKey(
                name: "FK_OrganizationUnitType_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "OrganizationUnitType");

            migrationBuilder.DropForeignKey(
                name: "FK_OrganizationUnitType_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "OrganizationUnitType");

            migrationBuilder.DropForeignKey(
                name: "FK_OrganizationUnitType_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "OrganizationUnitType");

            migrationBuilder.DropForeignKey(
                name: "FK_Person_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "Person");

            migrationBuilder.DropForeignKey(
                name: "FK_Person_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "Person");

            migrationBuilder.DropForeignKey(
                name: "FK_Person_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "Person");

            migrationBuilder.DropForeignKey(
                name: "FK_PersonAdditionalLaborRoleAssignment_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "PersonAdditionalLaborRoleAssignment");

            migrationBuilder.DropForeignKey(
                name: "FK_PersonAdditionalLaborRoleAssignment_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "PersonAdditionalLaborRoleAssignment");

            migrationBuilder.DropForeignKey(
                name: "FK_PersonAdditionalLaborRoleAssignment_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "PersonAdditionalLaborRoleAssignment");

            migrationBuilder.DropForeignKey(
                name: "FK_PersonAgileRoleAssignment_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "PersonAgileRoleAssignment");

            migrationBuilder.DropForeignKey(
                name: "FK_PersonAgileRoleAssignment_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "PersonAgileRoleAssignment");

            migrationBuilder.DropForeignKey(
                name: "FK_PersonAgileRoleAssignment_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "PersonAgileRoleAssignment");

            migrationBuilder.DropForeignKey(
                name: "FK_PersonOrganizationalAssignment_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "PersonOrganizationalAssignment");

            migrationBuilder.DropForeignKey(
                name: "FK_PersonOrganizationalAssignment_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "PersonOrganizationalAssignment");

            migrationBuilder.DropForeignKey(
                name: "FK_PersonOrganizationalAssignment_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "PersonOrganizationalAssignment");

            migrationBuilder.DropForeignKey(
                name: "FK_PlatformAccessChangeEvidence_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "PlatformAccessChangeEvidence");

            migrationBuilder.DropForeignKey(
                name: "FK_PlatformAccessChangeEvidence_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "PlatformAccessChangeEvidence");

            migrationBuilder.DropForeignKey(
                name: "FK_PlatformAccessChangeEvidence_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "PlatformAccessChangeEvidence");

            migrationBuilder.DropForeignKey(
                name: "FK_Position_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "Position");

            migrationBuilder.DropForeignKey(
                name: "FK_Position_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "Position");

            migrationBuilder.DropForeignKey(
                name: "FK_Position_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "Position");

            migrationBuilder.DropForeignKey(
                name: "FK_PositionLaborRole_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "PositionLaborRole");

            migrationBuilder.DropForeignKey(
                name: "FK_PositionLaborRole_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "PositionLaborRole");

            migrationBuilder.DropForeignKey(
                name: "FK_PositionLaborRole_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "PositionLaborRole");

            migrationBuilder.DropForeignKey(
                name: "FK_ReportDefinition_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "ReportDefinition");

            migrationBuilder.DropForeignKey(
                name: "FK_ReportDefinition_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "ReportDefinition");

            migrationBuilder.DropForeignKey(
                name: "FK_ReportDefinition_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "ReportDefinition");

            migrationBuilder.DropForeignKey(
                name: "FK_ReportRun_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "ReportRun");

            migrationBuilder.DropForeignKey(
                name: "FK_ReportRun_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "ReportRun");

            migrationBuilder.DropForeignKey(
                name: "FK_ReportRun_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "ReportRun");

            migrationBuilder.DropForeignKey(
                name: "FK_ScheduledJob_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "ScheduledJob");

            migrationBuilder.DropForeignKey(
                name: "FK_ScheduledJob_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "ScheduledJob");

            migrationBuilder.DropForeignKey(
                name: "FK_ScheduledJob_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "ScheduledJob");

            migrationBuilder.DropForeignKey(
                name: "FK_ScheduledJobRun_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "ScheduledJobRun");

            migrationBuilder.DropForeignKey(
                name: "FK_ScheduledJobRun_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "ScheduledJobRun");

            migrationBuilder.DropForeignKey(
                name: "FK_ScheduledJobRun_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "ScheduledJobRun");

            migrationBuilder.DropForeignKey(
                name: "FK_SecurityMatrix_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "SecurityMatrix");

            migrationBuilder.DropForeignKey(
                name: "FK_SecurityMatrix_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "SecurityMatrix");

            migrationBuilder.DropForeignKey(
                name: "FK_SecurityMatrix_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "SecurityMatrix");

            migrationBuilder.DropForeignKey(
                name: "FK_SecurityMatrixApproval_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "SecurityMatrixApproval");

            migrationBuilder.DropForeignKey(
                name: "FK_SecurityMatrixApproval_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "SecurityMatrixApproval");

            migrationBuilder.DropForeignKey(
                name: "FK_SecurityMatrixApproval_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "SecurityMatrixApproval");

            migrationBuilder.DropForeignKey(
                name: "FK_SecurityMatrixRow_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "SecurityMatrixRow");

            migrationBuilder.DropForeignKey(
                name: "FK_SecurityMatrixRow_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "SecurityMatrixRow");

            migrationBuilder.DropForeignKey(
                name: "FK_SecurityMatrixRow_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "SecurityMatrixRow");

            migrationBuilder.DropForeignKey(
                name: "FK_SecurityMatrixVersion_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "SecurityMatrixVersion");

            migrationBuilder.DropForeignKey(
                name: "FK_SecurityMatrixVersion_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "SecurityMatrixVersion");

            migrationBuilder.DropForeignKey(
                name: "FK_SecurityMatrixVersion_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "SecurityMatrixVersion");

            migrationBuilder.DropForeignKey(
                name: "FK_SoDRule_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "SoDRule");

            migrationBuilder.DropForeignKey(
                name: "FK_SoDRule_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "SoDRule");

            migrationBuilder.DropForeignKey(
                name: "FK_SoDRule_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "SoDRule");

            migrationBuilder.DropForeignKey(
                name: "FK_SoDViolation_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "SoDViolation");

            migrationBuilder.DropForeignKey(
                name: "FK_SoDViolation_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "SoDViolation");

            migrationBuilder.DropForeignKey(
                name: "FK_SoDViolation_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "SoDViolation");

            migrationBuilder.DropForeignKey(
                name: "FK_SysGroup_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "SysGroup");

            migrationBuilder.DropForeignKey(
                name: "FK_SysGroup_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "SysGroup");

            migrationBuilder.DropForeignKey(
                name: "FK_SysGroup_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "SysGroup");

            migrationBuilder.DropForeignKey(
                name: "FK_SysGroupRole_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "SysGroupRole");

            migrationBuilder.DropForeignKey(
                name: "FK_SysGroupRole_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "SysGroupRole");

            migrationBuilder.DropForeignKey(
                name: "FK_SysGroupRole_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "SysGroupRole");

            migrationBuilder.DropForeignKey(
                name: "FK_SysRole_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "SysRole");

            migrationBuilder.DropForeignKey(
                name: "FK_SysRole_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "SysRole");

            migrationBuilder.DropForeignKey(
                name: "FK_SysRole_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "SysRole");

            migrationBuilder.DropForeignKey(
                name: "FK_SystemParameter_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "SystemParameter");

            migrationBuilder.DropForeignKey(
                name: "FK_SystemParameter_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "SystemParameter");

            migrationBuilder.DropForeignKey(
                name: "FK_SystemParameter_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "SystemParameter");

            migrationBuilder.DropForeignKey(
                name: "FK_SysUser_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "SysUser");

            migrationBuilder.DropForeignKey(
                name: "FK_SysUser_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "SysUser");

            migrationBuilder.DropForeignKey(
                name: "FK_SysUser_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "SysUser");

            migrationBuilder.DropForeignKey(
                name: "FK_SysUserGroup_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "SysUserGroup");

            migrationBuilder.DropForeignKey(
                name: "FK_SysUserGroup_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "SysUserGroup");

            migrationBuilder.DropForeignKey(
                name: "FK_SysUserGroup_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "SysUserGroup");

            migrationBuilder.DropForeignKey(
                name: "FK_SysUserRole_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "SysUserRole");

            migrationBuilder.DropForeignKey(
                name: "FK_SysUserRole_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "SysUserRole");

            migrationBuilder.DropForeignKey(
                name: "FK_SysUserRole_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "SysUserRole");

            migrationBuilder.DropForeignKey(
                name: "FK_TechnicalAccessResource_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "TechnicalAccessResource");

            migrationBuilder.DropForeignKey(
                name: "FK_TechnicalAccessResource_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "TechnicalAccessResource");

            migrationBuilder.DropForeignKey(
                name: "FK_TechnicalAccessResource_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "TechnicalAccessResource");

            migrationBuilder.DropForeignKey(
                name: "FK_TechnicalPermission_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "TechnicalPermission");

            migrationBuilder.DropForeignKey(
                name: "FK_TechnicalPermission_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "TechnicalPermission");

            migrationBuilder.DropForeignKey(
                name: "FK_TechnicalPermission_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "TechnicalPermission");

            migrationBuilder.DropForeignKey(
                name: "FK_TechnicalPermissionOperation_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "TechnicalPermissionOperation");

            migrationBuilder.DropForeignKey(
                name: "FK_TechnicalPermissionOperation_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "TechnicalPermissionOperation");

            migrationBuilder.DropForeignKey(
                name: "FK_TechnicalPermissionOperation_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "TechnicalPermissionOperation");

            migrationBuilder.DropForeignKey(
                name: "FK_TechnicalPlatform_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "TechnicalPlatform");

            migrationBuilder.DropForeignKey(
                name: "FK_TechnicalPlatform_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "TechnicalPlatform");

            migrationBuilder.DropForeignKey(
                name: "FK_TechnicalPlatform_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "TechnicalPlatform");

            migrationBuilder.DropForeignKey(
                name: "FK_TechnicalRole_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "TechnicalRole");

            migrationBuilder.DropForeignKey(
                name: "FK_TechnicalRole_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "TechnicalRole");

            migrationBuilder.DropForeignKey(
                name: "FK_TechnicalRole_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "TechnicalRole");

            migrationBuilder.DropForeignKey(
                name: "FK_TechnicalRoleOperation_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "TechnicalRoleOperation");

            migrationBuilder.DropForeignKey(
                name: "FK_TechnicalRoleOperation_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "TechnicalRoleOperation");

            migrationBuilder.DropForeignKey(
                name: "FK_TechnicalRoleOperation_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "TechnicalRoleOperation");

            migrationBuilder.DropForeignKey(
                name: "FK_WorkerControlCommand_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "WorkerControlCommand");

            migrationBuilder.DropForeignKey(
                name: "FK_WorkerControlCommand_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "WorkerControlCommand");

            migrationBuilder.DropForeignKey(
                name: "FK_WorkerControlCommand_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "WorkerControlCommand");

            migrationBuilder.DropForeignKey(
                name: "FK_WorkerNode_SysUser_CreatedBySysUserId",
                schema: "sataxis",
                table: "WorkerNode");

            migrationBuilder.DropForeignKey(
                name: "FK_WorkerNode_SysUser_UpdatedBySysUserId",
                schema: "sataxis",
                table: "WorkerNode");

            migrationBuilder.DropForeignKey(
                name: "FK_WorkerNode_SysUser_DeletedBySysUserId",
                schema: "sataxis",
                table: "WorkerNode");

            migrationBuilder.DropForeignKey(
                name: "FK_SoDRule_BusinessApplication",
                schema: "sataxis",
                table: "SoDRule");

            migrationBuilder.DropForeignKey(
                name: "FK_SoDRule_FirstTechnicalPermission",
                schema: "sataxis",
                table: "SoDRule");

            migrationBuilder.DropForeignKey(
                name: "FK_SoDRule_FirstTechnicalRole",
                schema: "sataxis",
                table: "SoDRule");

            migrationBuilder.DropForeignKey(
                name: "FK_SoDRule_SecondTechnicalPermission",
                schema: "sataxis",
                table: "SoDRule");

            migrationBuilder.DropForeignKey(
                name: "FK_SoDRule_SecondTechnicalRole",
                schema: "sataxis",
                table: "SoDRule");

            migrationBuilder.DropForeignKey(
                name: "FK_SoDRule_SuggestedBySecurityMatrixVersion",
                schema: "sataxis",
                table: "SoDRule");

            migrationBuilder.DropForeignKey(
                name: "FK_SoDRule_TechnicalPlatform",
                schema: "sataxis",
                table: "SoDRule");

            migrationBuilder.DropForeignKey(
                name: "FK_SoDViolation_AccessDeviation",
                schema: "sataxis",
                table: "SoDViolation");

            migrationBuilder.DropForeignKey(
                name: "FK_SoDViolation_Account",
                schema: "sataxis",
                table: "SoDViolation");

            migrationBuilder.DropForeignKey(
                name: "FK_SoDViolation_BusinessApplication",
                schema: "sataxis",
                table: "SoDViolation");

            migrationBuilder.DropForeignKey(
                name: "FK_SoDViolation_Person",
                schema: "sataxis",
                table: "SoDViolation");

            migrationBuilder.DropForeignKey(
                name: "FK_SoDViolation_SoDRule",
                schema: "sataxis",
                table: "SoDViolation");

            migrationBuilder.DropForeignKey(
                name: "FK_SoDViolation_TechnicalPlatform",
                schema: "sataxis",
                table: "SoDViolation");

            migrationBuilder.DropForeignKey(
                name: "FK_AccessPolicyException_AccessDeviation",
                schema: "sataxis",
                table: "AccessPolicyException");

            migrationBuilder.DropForeignKey(
                name: "FK_CertificationCampaignRun_CertificationCampaign",
                schema: "sataxis",
                table: "CertificationCampaignRun");

            migrationBuilder.DropForeignKey(
                name: "FK_CertificationItem_Account",
                schema: "sataxis",
                table: "CertificationItem");

            migrationBuilder.DropForeignKey(
                name: "FK_CertificationItem_BusinessApplication",
                schema: "sataxis",
                table: "CertificationItem");

            migrationBuilder.DropForeignKey(
                name: "FK_CertificationItem_CertificationCampaign",
                schema: "sataxis",
                table: "CertificationItem");

            migrationBuilder.DropForeignKey(
                name: "FK_CertificationItem_CertificationCampaignRun",
                schema: "sataxis",
                table: "CertificationItem");

            migrationBuilder.DropForeignKey(
                name: "FK_CertificationItem_Person",
                schema: "sataxis",
                table: "CertificationItem");

            migrationBuilder.DropForeignKey(
                name: "FK_CertificationItem_TechnicalPermission",
                schema: "sataxis",
                table: "CertificationItem");

            migrationBuilder.DropForeignKey(
                name: "FK_CertificationItem_TechnicalPlatform",
                schema: "sataxis",
                table: "CertificationItem");

            migrationBuilder.DropForeignKey(
                name: "FK_CertificationItem_TechnicalRole",
                schema: "sataxis",
                table: "CertificationItem");

            migrationBuilder.DropForeignKey(
                name: "FK_SecurityMatrixApproval_SecurityMatrix_SecurityMatrixId",
                schema: "sataxis",
                table: "SecurityMatrixApproval");

            migrationBuilder.DropForeignKey(
                name: "FK_SecurityMatrixApproval_SecurityMatrixVersion_SecurityMatrixVersionId_SecurityMatrixId",
                schema: "sataxis",
                table: "SecurityMatrixApproval");

            migrationBuilder.DropForeignKey(
                name: "FK_SecurityMatrixApproval_SysUser_ApproverSysUserId",
                schema: "sataxis",
                table: "SecurityMatrixApproval");

            migrationBuilder.DropForeignKey(
                name: "FK_SecurityMatrixVersion_SecurityMatrix_SecurityMatrixId",
                schema: "sataxis",
                table: "SecurityMatrixVersion");

            migrationBuilder.DropForeignKey(
                name: "FK_SecurityMatrixVersion_SecurityMatrixVersion_CreatedFromVersionId_SecurityMatrixId",
                schema: "sataxis",
                table: "SecurityMatrixVersion");

            migrationBuilder.DropForeignKey(
                name: "FK_PlatformAccessChangeEvidence_ExecutionQueueItem",
                schema: "sataxis",
                table: "PlatformAccessChangeEvidence");

            migrationBuilder.DropForeignKey(
                name: "FK_PlatformAccessChangeEvidence_AccessRemediationTask",
                schema: "sataxis",
                table: "PlatformAccessChangeEvidence");

            migrationBuilder.DropForeignKey(
                name: "FK_PlatformAccessChangeEvidence_Connector",
                schema: "sataxis",
                table: "PlatformAccessChangeEvidence");

            migrationBuilder.DropForeignKey(
                name: "FK_PlatformAccessChangeEvidence_Person",
                schema: "sataxis",
                table: "PlatformAccessChangeEvidence");

            migrationBuilder.DropForeignKey(
                name: "FK_PlatformAccessChangeEvidence_Account",
                schema: "sataxis",
                table: "PlatformAccessChangeEvidence");

            migrationBuilder.DropForeignKey(
                name: "FK_PlatformAccessChangeEvidence_TechnicalRole",
                schema: "sataxis",
                table: "PlatformAccessChangeEvidence");

            migrationBuilder.DropForeignKey(
                name: "FK_PlatformAccessChangeEvidence_TechnicalPermission",
                schema: "sataxis",
                table: "PlatformAccessChangeEvidence");

            migrationBuilder.DropForeignKey(
                name: "FK_AccessRemediationEvidence_AccessRemediationTask",
                schema: "sataxis",
                table: "AccessRemediationEvidence");

            migrationBuilder.DropForeignKey(
                name: "FK_AccessRemediationTask_AccessDeviation",
                schema: "sataxis",
                table: "AccessRemediationTask");

            migrationBuilder.DropForeignKey(
                name: "FK_AccessRemediationTask_CertificationCampaign",
                schema: "sataxis",
                table: "AccessRemediationTask");

            migrationBuilder.DropForeignKey(
                name: "FK_AccessRemediationTask_CertificationItem",
                schema: "sataxis",
                table: "AccessRemediationTask");

            migrationBuilder.DropForeignKey(
                name: "FK_AccessRemediationTask_TechnicalPlatform",
                schema: "sataxis",
                table: "AccessRemediationTask");

            migrationBuilder.DropForeignKey(
                name: "FK_AccessRemediationTask_BusinessApplication",
                schema: "sataxis",
                table: "AccessRemediationTask");

            migrationBuilder.DropForeignKey(
                name: "FK_AccessRemediationTask_Person",
                schema: "sataxis",
                table: "AccessRemediationTask");

            migrationBuilder.DropForeignKey(
                name: "FK_AccessRemediationTask_Account",
                schema: "sataxis",
                table: "AccessRemediationTask");

            migrationBuilder.DropForeignKey(
                name: "FK_AccessRemediationTask_TechnicalRole",
                schema: "sataxis",
                table: "AccessRemediationTask");

            migrationBuilder.DropForeignKey(
                name: "FK_AccessRemediationTask_TechnicalPermission",
                schema: "sataxis",
                table: "AccessRemediationTask");

            migrationBuilder.DropForeignKey(
                name: "FK_AutomatedRemediationRun_AccessRemediationTask",
                schema: "sataxis",
                table: "AutomatedRemediationRun");

            migrationBuilder.DropForeignKey(
                name: "FK_AutomatedRemediationRun_Connector",
                schema: "sataxis",
                table: "AutomatedRemediationRun");

            migrationBuilder.DropForeignKey(
                name: "FK_TechnicalAccessResource_BusinessApplication",
                schema: "sataxis",
                table: "TechnicalAccessResource");

            migrationBuilder.DropForeignKey(
                name: "FK_TechnicalAccessResource_ParentTechnicalAccessResource",
                schema: "sataxis",
                table: "TechnicalAccessResource");

            migrationBuilder.DropForeignKey(
                name: "FK_TechnicalAccessResource_TechnicalConnection",
                schema: "sataxis",
                table: "TechnicalAccessResource");

            migrationBuilder.DropForeignKey(
                name: "FK_Account_Person",
                schema: "sataxis",
                table: "Account");

            migrationBuilder.DropForeignKey(
                name: "FK_Account_TechnicalPlatform",
                schema: "sataxis",
                table: "Account");

            migrationBuilder.DropForeignKey(
                name: "FK_AgileStructureRoleConfiguration_ExecutionQueueItem",
                schema: "sataxis",
                table: "AgileStructureRoleConfiguration");

            migrationBuilder.DropForeignKey(
                name: "FK_PersonAgileRoleAssignment_RequestedBySysUser",
                schema: "sataxis",
                table: "PersonAgileRoleAssignment");

            migrationBuilder.DropForeignKey(
                name: "FK_SysGroupRole_SysGroup_SysGroupId",
                schema: "sataxis",
                table: "SysGroupRole");

            migrationBuilder.DropForeignKey(
                name: "FK_SysGroupRole_SysRole_SysRoleId",
                schema: "sataxis",
                table: "SysGroupRole");

            migrationBuilder.DropForeignKey(
                name: "FK_SysUserGroup_SysGroup_SysGroupId",
                schema: "sataxis",
                table: "SysUserGroup");

            migrationBuilder.DropForeignKey(
                name: "FK_SysUserGroup_SysUser_SysUserId",
                schema: "sataxis",
                table: "SysUserGroup");

            migrationBuilder.DropForeignKey(
                name: "FK_SysUserRole_SysRole_SysRoleId",
                schema: "sataxis",
                table: "SysUserRole");

            migrationBuilder.DropForeignKey(
                name: "FK_SysUserRole_SysUser_SysUserId",
                schema: "sataxis",
                table: "SysUserRole");

            migrationBuilder.DropForeignKey(
                name: "FK_Notification_SysUser_RecipientSysUserId",
                schema: "sataxis",
                table: "Notification");

            migrationBuilder.DropForeignKey(
                name: "FK_ReportRun_ReportDefinition_ReportDefinitionId",
                schema: "sataxis",
                table: "ReportRun");

            migrationBuilder.DropTable(
                name: "AccessChangeEntitySnapshot",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "AccessDeviation",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "AccessGovernancePolicy",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "ActionGovernancePolicyOperation",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "ActionGovernancePolicy",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "AccessPolicyException",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "AccessReconciliationResult",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "AccessReconciliationRun",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "AccessRemediationApproval",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "AccessRemediationEvidence",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "AccountTechnicalPermissionAssignmentSource",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "AccountTechnicalRoleAssignmentSource",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "AgileStructureRoleTechnicalPermission",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "AgileStructureRoleTechnicalRole",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "AuditLog",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "AutomatedRemediationRun",
                schema: "sataxis");


            migrationBuilder.DropTable(
                name: "CertificationCampaignEvent",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "CertificationEvidencePackageItem",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "CertificationEvidencePackage",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "CertificationItemAnnotation",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "TechnicalConnectionParameter",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "ConnectorOperationConfiguration",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "ConnectorRawSnapshot",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "ConnectorRun",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "ConnectorRunLog",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "ConnectorSyncError",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "ConnectorSyncWarning",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "DetectedAccount",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "DetectedIdentity",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "DetectedTechnicalAccess",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "ExecutionQueueItemLog",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "ExecutionQueueItemResource",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "LaborRoleTechnicalPermissionRequirement",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "LaborRoleTechnicalRoleRequirement",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "MatrixGroup",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "MatrixImportFile",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "MatrixImportChange",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "MatrixImportCommit",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "MatrixImportWarning",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "MatrixImportRow",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "MatrixImportBatch",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "MatrixTemplateField",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "MatrixTemplate",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "Notification",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "OrganizationUnitPositionLaborRole",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "PersonAdditionalLaborRoleAssignment",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "PersonAgileRoleAssignment",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "PlatformAccessChangeEvidence",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "PositionLaborRole",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "ReportDefinition",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "ReportRun",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "ScheduledJobRun",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "ScheduledJob",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "SecurityMatrix",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "SecurityMatrixApproval",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "SecurityMatrixRow",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "SecurityMatrixVersion",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "SoDRule",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "SoDViolation",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "SysGroup",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "SysGroupRole",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "SysRole",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "SystemParameter",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "SysUserGroup",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "SysUserRole",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "TechnicalPermissionOperation",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "TechnicalRoleComposition",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "TechnicalRoleOperation",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "TechnicalRolePermission",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "WorkerControlCommand",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "WorkerNode",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "AccessRemediationTask",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "AccountTechnicalPermissionAssignment",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "AccountTechnicalRoleAssignment",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "AgileStructureRoleConfiguration",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "CertificationCampaign",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "CertificationCampaignRun",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "CertificationItem",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "LaborRole",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "PersonOrganizationalAssignment",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "ExecutionQueueItem",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "TechnicalPermission",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "TechnicalRole",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "ApplicationConnectorAccountRecipient",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "AgileRole",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "AgileChapter",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "AgileGuild",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "AgileSquad",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "SysUser",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "OrganizationUnitPosition",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "TechnicalAccessResource",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "TechnicalPlatform",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "AccountTechnicalConnection",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "BusinessApplicationConnector",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "AgileTribe",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "Position",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "Account",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "BusinessApplication",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "Connector",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "TechnicalConnection",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "OrganizationUnit",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "OrganizationUnitType",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "Person",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "CostCenter",
                schema: "sataxis");

            migrationBuilder.DropTable(
                name: "Company",
                schema: "sataxis");
        }
    }
}
