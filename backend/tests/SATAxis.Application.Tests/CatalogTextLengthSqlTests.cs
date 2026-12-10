using System.ComponentModel.DataAnnotations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Certification;
using SATAxis.Application.Matrices;
using SATAxis.Application.Operations;
using SATAxis.Application.Positions;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class CatalogTextLengthSqlTests
{
    public static TheoryData<Type, string, int> InputLimits => new()
    {
        { typeof(PutTechnicalPermissionRequest), "Name", 180 },
        { typeof(PutTechnicalRoleRequest), "Name", 180 },
        { typeof(PutTechnicalConnectionRequest), "Name", 180 },
        { typeof(PutConnectorRequest), "Name", 180 },
        { typeof(PutTechnicalPlatformRequest), "Name", 180 },
        { typeof(PutBusinessApplicationRequest), "Name", 180 },
        { typeof(PutPositionRequest), "Code", 64 },
        { typeof(PutPositionRequest), "Name", 180 },
        { typeof(PutPersonProfileRequest), "FirstName", 256 },
        { typeof(PutPersonProfileRequest), "LastName", 256 },
        { typeof(PutPersonProfileRequest), "Email", 320 },
        { typeof(PutPersonProfileRequest), "EmploymentType", 64 },
        { typeof(CreateScheduledJobRequest), "JobType", 128 },
        { typeof(CreateScheduledJobRequest), "ScheduleType", 64 },
        { typeof(CreateCompanyRequest), "Name", 150 },
        { typeof(PutCompanyRequest), "LegalName", 200 },
        { typeof(PutMatrixTemplateRequest), "Name", 200 },
        { typeof(PutSecurityMatrixRequest), "Name", 200 },
        { typeof(PutSoDRuleRequest), "Name", 200 },
        { typeof(CreateReportDefinitionRequest), "Name", 256 },
        { typeof(PutReportDefinitionRequest), "Name", 256 },
        { typeof(CreateScheduledJobRequest), "Name", 256 },
        { typeof(PutScheduledJobRequest), "Name", 256 },
        { typeof(PutCertificationCampaignDraftRequest), "CampaignName", 256 }
    };

    [Theory]
    [MemberData(nameof(InputLimits))]
    public void InputAcceptsBoundaryAndRejectsOneMoreCharacter(Type type, string member, int limit)
    {
        var context = new ValidationContext(Activator.CreateInstance(type)!) { MemberName = member };
        Assert.True(Validator.TryValidateProperty(new string('á', limit), context, []));
        Assert.False(Validator.TryValidateProperty(new string('á', limit + 1), context, []));
    }

    [Theory]
    [InlineData("Status", "Active", 64)]
    [InlineData("Criticality", "High", 32)]
    public void ClosedCatalogTokensKeepTheirWhitelistAndRejectOversizedInput(string member, string valid, int limit)
    {
        var context = new ValidationContext(new PutTechnicalPermissionRequest()) { MemberName = member };
        Assert.True(Validator.TryValidateProperty(valid, context, []));
        Assert.False(Validator.TryValidateProperty(new string('x', limit + 1), context, []));
    }

    [LiveSqlServerFact]
    [Trait("Category", "LiveSqlServer")]
    public async Task InitialSchemaBoundsCatalogLabelsAndDoesNotTruncatePermissionNames()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        Assert.False(db.Database.HasPendingModelChanges());
        Assert.Single(await db.Database.GetAppliedMigrationsAsync());
        var expected = new (Type Entity, string Property, int Length)[]
        {
            (typeof(TechnicalPermission), "Name", 180), (typeof(TechnicalRole), "Name", 180),
            (typeof(TechnicalConnection), "Name", 180), (typeof(Connector), "Name", 180),
            (typeof(BusinessApplication), "Name", 180), (typeof(TechnicalPlatform), "Name", 180),
            (typeof(Company), "Name", 150), (typeof(Company), "LegalName", 200),
            (typeof(Position), "Name", 180), (typeof(Position), "Code", 64),
            (typeof(MatrixTemplate), "Name", 200), (typeof(MatrixTemplateField), "DisplayName", 200),
            (typeof(SecurityMatrix), "Name", 200), (typeof(SoDRule), "Name", 200),
            (typeof(ReportDefinition), "Name", 256), (typeof(ScheduledJob), "Name", 256),
            (typeof(CertificationCampaign), "Name", 256), (typeof(CertificationEvidencePackage), "Name", 320),
            (typeof(ConnectorSyncError), "Code", 128), (typeof(ConnectorSyncWarning), "Code", 128),
            (typeof(MatrixImportWarning), "Code", 128),
            (typeof(Account), "AccountType", 64),
            (typeof(AccessReconciliationResult), "ResultType", 64), (typeof(AccessReconciliationResult), "Severity", 32),
            (typeof(AccessReconciliationRun), "Status", 64), (typeof(AutomatedRemediationRun), "Status", 64),
            (typeof(BusinessApplication), "Status", 64), (typeof(BusinessApplication), "Criticality", 32),
            (typeof(CertificationCampaign), "Type", 64), (typeof(CertificationCampaign), "LastExecutionStatus", 64),
            (typeof(CertificationEvidencePackage), "Status", 64), (typeof(Connector), "Status", 64), (typeof(ConnectorRun), "Status", 64),
            (typeof(LaborRole), "Status", 64), (typeof(LaborRole), "Criticality", 32),
            (typeof(MatrixTemplate), "MatrixType", 80), (typeof(MatrixTemplateField), "FieldType", 80),
            (typeof(Person), "Email", 320), (typeof(Person), "EmploymentType", 64),
            (typeof(Position), "Status", 64), (typeof(Position), "Criticality", 32),
            (typeof(ReportDefinition), "QueryType", 128), (typeof(ReportRun), "ReportCode", 450),
            (typeof(ReportRun), "Status", 64), (typeof(ReportRun), "ContentType", 256),
            (typeof(ScheduledJob), "JobType", 128), (typeof(ScheduledJob), "ScheduleType", 64), (typeof(ScheduledJob), "Status", 64),
            (typeof(ScheduledJobRun), "Status", 64), (typeof(SecurityMatrix), "MatrixType", 80),
            (typeof(SecurityMatrixRow), "ExpectedAccessType", 64), (typeof(SecurityMatrixRow), "Status", 64),
            (typeof(SoDRule), "IncompatibilityType", 64), (typeof(SoDRule), "Severity", 32), (typeof(SoDRule), "Status", 64),
            (typeof(SoDViolation), "Severity", 32), (typeof(SoDViolation), "Status", 64),
            (typeof(TechnicalConnection), "Type", 64), (typeof(TechnicalConnection), "Status", 64),
            (typeof(TechnicalPermission), "Criticality", 32), (typeof(TechnicalPermission), "Status", 64),
            (typeof(TechnicalPlatform), "Criticality", 32), (typeof(TechnicalPlatform), "Status", 64), (typeof(TechnicalPlatform), "Type", 64),
            (typeof(TechnicalRole), "Criticality", 32), (typeof(TechnicalRole), "Status", 64),
            (typeof(ApprovalWorkflow), "ResourceType", 128), (typeof(AuditLog), "TargetEntityType", 128),
            (typeof(CertificationEvidencePackageItem), "EvidenceType", 128), (typeof(ConnectorRawSnapshot), "SourceType", 128),
            (typeof(MatrixImportBatch), "Status", 64), (typeof(Notification), "SourceEntityType", 128), (typeof(Notification), "Status", 64)
        };
        await db.Database.OpenConnectionAsync();
        await using (var command = db.Database.GetDbConnection().CreateCommand())
        {
            command.CommandText = """
                SELECT t.name,c.name,c.max_length,TYPE_NAME(c.user_type_id)
                FROM sys.tables t JOIN sys.columns c ON c.object_id=t.object_id
                WHERE SCHEMA_NAME(t.schema_id)=N'sataxis';
                """;
            await using var reader = await command.ExecuteReaderAsync();
            var columns = new Dictionary<(string, string), (int Length, string Type)>();
            while (await reader.ReadAsync())
                columns[(reader.GetString(0), reader.GetString(1))] = (reader.GetInt16(2), reader.GetString(3));
            foreach (var (entity, property, length) in expected)
            {
                var metadata = db.Model.FindEntityType(entity)!;
                Assert.Equal(length, metadata.FindProperty(property)!.GetMaxLength());
                Assert.Equal((length * 2, "nvarchar"), columns[(metadata.GetTableName()!, property)]);
            }
        }

        var platform = new TechnicalPlatform { Code = "LIMITE", Name = "Plataforma de prueba" };
        var application = new BusinessApplication { Code = "LIMITE", Name = "Aplicación de prueba" };
        db.AddRange(platform, application);
        await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = "LIMITE", Name = "Conexión de prueba", TechnicalPlatformId = platform.Id };
        db.Add(connection);
        await db.SaveChangesAsync();
        var connector = new Connector { Code = "LIMITE", Name = "Conector de prueba", TechnicalConnectionId = connection.Id };
        var resource = new TechnicalAccessResource { Code = "LIMITE", TechnicalConnectionId = connection.Id, BusinessApplicationId = application.Id };
        db.AddRange(connector, resource);
        await db.SaveChangesAsync();
        var permission = new TechnicalPermission
        {
            Code = "LIMITE", Name = new string('á', 180), BusinessApplicationId = application.Id,
            ConnectorId = connector.Id, TechnicalAccessResourceId = resource.Id, Action = "Read"
        };
        db.Add(permission);
        await db.SaveChangesAsync();
        var id = permission.Id;
        permission.Name += "x";
        var rejected = await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        var update = Assert.IsType<DbUpdateException>(rejected.InnerException);
        var sql = Assert.IsType<SqlException>(update.InnerException);
        Assert.Contains(sql.Number, new[] { 2628, 8152 });
        db.ChangeTracker.Clear();
        Assert.Equal(new string('á', 180), await db.TechnicalPermissions.Where(x => x.Id == id).Select(x => x.Name).SingleAsync());

        // Comprobación funcional de elegibilidad. No mide el rendimiento del índice.
        await using var index = db.Database.GetDbConnection().CreateCommand();
        index.CommandText = "CREATE INDEX IX_PruebaNombreAcotado ON sataxis.TechnicalPermission(Name,Id)";
        await index.ExecuteNonQueryAsync();
    }
}
