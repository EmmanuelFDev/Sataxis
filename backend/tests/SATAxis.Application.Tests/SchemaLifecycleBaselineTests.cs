using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure;
using SATAxis.Infrastructure.Data;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class SchemaLifecycleBaselineTests
{
    internal static readonly string[] ExpectedMigrationIds =
    [
        "20260731003703_SchemaChange001",
        "20261205051925_SchemaChange002",
        "20261205154853_SchemaChange003",
        "20261205175036_SchemaChange004",
        "20261205182718_SchemaChange005",
        "20261208064151_SchemaChange006",
        "20261208094832_SchemaChange007",
        "20261208123600_SchemaChange008",
        "20261208130711_SchemaChange009",
        "20261208132604_SchemaChange010",
        "20261208141137_SchemaChange011",
        "20261209173000_SchemaChange012",
        "20261209174000_SchemaChange013",
        "20261209175000_SchemaChange014"
    ];

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PositionRoleRetirementKeepsHistoryAndAllowsOnlyOneCurrentPair()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var position = new Position { Code = "POSICION", Name = "Posición de prueba", Status = "Active" };
        var role = new LaborRole { Code = "ROL", Name = "Rol de prueba", Status = "Active" };
        db.AddRange(position, role); await db.SaveChangesAsync();
        var historical = new PositionLaborRole { PositionId = position.Id, LaborRoleId = role.Id, Status = "Active" };
        db.Add(historical); await db.SaveChangesAsync();
        historical.IsDeleted = true; historical.DeletedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
        var current = new PositionLaborRole { PositionId = position.Id, LaborRoleId = role.Id, Status = "Active" };
        db.Add(current); await db.SaveChangesAsync();
        Assert.NotEqual(historical.Id, current.Id);
        db.Add(new PositionLaborRole { PositionId = position.Id, LaborRoleId = role.Id, Status = "Active" });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        await using var verify = fixture.CreateContext();
        var rows = await verify.PositionLaborRoles.IgnoreQueryFilters().OrderBy(x => x.Id).ToListAsync();
        Assert.Equal(2, rows.Count); Assert.True(rows[0].IsDeleted); Assert.False(rows[1].IsDeleted);
        Assert.Equal(historical.Id, rows[0].Id); Assert.Equal(current.Id, rows[1].Id);
    }

    [Fact]
    public void EfTablesUseSingularClrEntityNames()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer("Server=localhost;Database=SATAxisSingularTableNames;Trusted_Connection=True;TrustServerCertificate=True")
            .Options;
        using var db = new SataxisDbContext(options);

        var mismatches = db.Model.GetEntityTypes()
            .Where(x => x.BaseType is null && !x.IsOwned() && x.GetTableName() is not null)
            .Select(x => new { Entity = x.ClrType.Name, Table = x.GetTableName()! })
            .Where(x => !string.Equals(x.Entity, x.Table, StringComparison.Ordinal))
            .Select(x => $"{x.Entity} -> {x.Table}")
            .OrderBy(x => x, StringComparer.Ordinal)
            .ToArray();

        Assert.Empty(mismatches);
    }

    [Fact]
    public void RetiredEntitiesDoNotRemainAsUnusedPartialFeatures()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer("Server=localhost;Database=SATAxisRetiredEntities;Trusted_Connection=True;TrustServerCertificate=True")
            .Options;
        using var db = new SataxisDbContext(options);
        var root = FindRepositoryRoot();
        var migration = File.ReadAllText(Path.Combine(
            root,
            "backend",
            "src",
            "SATAxis.Infrastructure",
            "Migrations",
            "20260731003703_SchemaChange001.cs"));

        foreach (var (entityName, dbSetName) in new[]
                 {
                     ("OperationalMetric", "OperationalMetrics"),
                     ("MatrixFieldMapping", "MatrixFieldMappings"),
                     ("MatrixImportValidationResult", "MatrixImportValidationResults"),
                     ("MatrixImportLog", "MatrixImportLogs"),
                     ("MatrixImportCell", "MatrixImportCells"),
                     ("MatrixImportError", "MatrixImportErrors"),
                     ("BusinessApplicationTechnicalPlatform", "BusinessApplicationTechnicalPlatforms")
                 })
        {
            var qualifiedEntityName = $"SATAxis.Domain.Entities.{entityName}";
            Assert.Null(typeof(SysUser).Assembly.GetType(qualifiedEntityName));
            Assert.Null(typeof(SataxisDbContext).GetProperty(dbSetName));
            Assert.Null(db.Model.FindEntityType(qualifiedEntityName));
            Assert.DoesNotContain(
                db.Model.GetEntityTypes(),
                entityType => string.Equals(entityType.GetTableName(), entityName, StringComparison.Ordinal));
            Assert.DoesNotContain($"name: \"{entityName}\"", migration, StringComparison.Ordinal);
        }

        Assert.NotNull(db.Model.FindEntityType(typeof(ModelChangeRequest)));
        Assert.NotNull(db.Model.FindEntityType(typeof(ModelChangeSnapshot)));
        Assert.NotNull(db.Model.FindEntityType(typeof(ModelChangeAttempt)));
        Assert.Equal(
            128,
            typeof(SataxisDbContext).GetProperties()
                .Count(property => property.PropertyType.IsGenericType
                    && property.PropertyType.GetGenericTypeDefinition() == typeof(DbSet<>)));
    }

    [Fact]
    public void MatrixImportFileUsesRequiredNoActionBatchForeignKeyAndUnfilteredIndex()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer("Server=localhost;Database=SATAxisMatrixImportFileForeignKey;Trusted_Connection=True;TrustServerCertificate=True")
            .Options;
        using var db = new SataxisDbContext(options);

        var file = Assert.IsAssignableFrom<Microsoft.EntityFrameworkCore.Metadata.IEntityType>(
            db.Model.FindEntityType(typeof(MatrixImportFile)));
        Assert.Null(file.FindProperty("StorageReference"));
        Assert.NotNull(file.FindProperty(nameof(MatrixImportFile.UploadedAt)));
        var foreignKey = Assert.Single(
            file.GetForeignKeys(),
            key => key.PrincipalEntityType.ClrType == typeof(MatrixImportBatch));
        Assert.True(foreignKey.IsRequired);
        Assert.Equal(DeleteBehavior.NoAction, foreignKey.DeleteBehavior);
        Assert.Equal(nameof(MatrixImportFile.BatchId), Assert.Single(foreignKey.Properties).Name);
        Assert.Equal("FK_MatrixImportFile_MatrixImportBatch_BatchId", foreignKey.GetConstraintName());

        var index = Assert.Single(
            file.GetIndexes(),
            candidate => candidate.Properties.Select(property => property.Name)
                .SequenceEqual(new[] { nameof(MatrixImportFile.BatchId) }));
        Assert.False(index.IsUnique);
        Assert.Null(index.GetFilter());

        var root = FindRepositoryRoot();
        var migration = File.ReadAllText(Path.Combine(
            root,
            "backend",
            "src",
            "SATAxis.Infrastructure",
            "Migrations",
            "20260731003703_SchemaChange001.cs"));
        Assert.Contains("name: \"FK_MatrixImportFile_MatrixImportBatch_BatchId\"", migration, StringComparison.Ordinal);
        Assert.Contains("name: \"IX_MatrixImportFile_BatchId\"", migration, StringComparison.Ordinal);
        Assert.Contains("onDelete: ReferentialAction.NoAction", migration, StringComparison.Ordinal);
        var fileTable = DefinitionBetween(migration, "name: \"MatrixImportFile\"", "migrationBuilder.CreateTable(");
        Assert.DoesNotContain("StorageReference = table.Column", fileTable, StringComparison.Ordinal);
        Assert.Contains("UploadedAt = table.Column", fileTable, StringComparison.Ordinal);
        foreach (var modelArtifactPath in new[]
                 {
                     Path.Combine(root, "backend", "src", "SATAxis.Infrastructure", "Migrations", "20260731003703_SchemaChange001.Designer.cs"),
                     Path.Combine(root, "backend", "src", "SATAxis.Infrastructure", "Migrations", "SataxisDbContextModelSnapshot.cs")
                 })
        {
            var fileEntity = DefinitionBetween(
                File.ReadAllText(modelArtifactPath),
                "modelBuilder.Entity(\"SATAxis.Domain.Entities.MatrixImportFile\"",
                "modelBuilder.Entity(");
            Assert.DoesNotContain("\"StorageReference\"", fileEntity, StringComparison.Ordinal);
            Assert.Contains("\"UploadedAt\"", fileEntity, StringComparison.Ordinal);
        }
        Assert.True(
            migration.LastIndexOf("name: \"MatrixImportFile\"", StringComparison.Ordinal)
            < migration.LastIndexOf("name: \"MatrixImportBatch\"", StringComparison.Ordinal),
            "El Down debe retirar el archivo dependiente antes que su lote principal.");
    }

    [Fact]
    public void MatrixImportCommitAndChangeUseNoActionEvidenceForeignKeysAndSupportingIndexes()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer("Server=localhost;Database=SATAxisMatrixImportEvidenceForeignKeys;Trusted_Connection=True;TrustServerCertificate=True")
            .Options;
        using var db = new SataxisDbContext(options);

        AssertMatrixImportEvidenceForeignKey<MatrixImportCommit, MatrixImportBatch>(
            db,
            nameof(MatrixImportCommit.BatchId),
            isRequired: true,
            "FK_MatrixImportCommit_MatrixImportBatch_BatchId",
            isUnique: true);
        AssertMatrixImportEvidenceForeignKey<MatrixImportCommit, SecurityMatrix>(
            db,
            nameof(MatrixImportCommit.SecurityMatrixId),
            isRequired: true,
            "FK_MatrixImportCommit_SecurityMatrix_SecurityMatrixId");
        AssertMatrixImportEvidenceForeignKey<MatrixImportCommit, SecurityMatrixVersion>(
            db,
            nameof(MatrixImportCommit.SecurityMatrixVersionId),
            isRequired: true,
            "FK_MatrixImportCommit_SecurityMatrixVersion_SecurityMatrixVersionId");

        AssertMatrixImportEvidenceForeignKey<MatrixImportChange, MatrixImportBatch>(
            db,
            nameof(MatrixImportChange.BatchId),
            isRequired: true,
            "FK_MatrixImportChange_MatrixImportBatch_BatchId");
        AssertMatrixImportEvidenceForeignKey<MatrixImportChange, SecurityMatrix>(
            db,
            nameof(MatrixImportChange.SecurityMatrixId),
            isRequired: true,
            "FK_MatrixImportChange_SecurityMatrix_SecurityMatrixId");
        AssertMatrixImportEvidenceForeignKey<MatrixImportChange, SecurityMatrixVersion>(
            db,
            nameof(MatrixImportChange.PreviousVersionId),
            isRequired: false,
            "FK_MatrixImportChange_SecurityMatrixVersion_PreviousVersionId");
        AssertMatrixImportEvidenceForeignKey<MatrixImportChange, SecurityMatrixVersion>(
            db,
            nameof(MatrixImportChange.NewVersionId),
            isRequired: true,
            "FK_MatrixImportChange_SecurityMatrixVersion_NewVersionId");

        var change = Assert.IsAssignableFrom<Microsoft.EntityFrameworkCore.Metadata.IEntityType>(
            db.Model.FindEntityType(typeof(MatrixImportChange)));
        Assert.Equal(
            new[]
            {
                nameof(MatrixImportChange.BatchId),
                nameof(MatrixImportChange.NewVersionId),
                nameof(MatrixImportChange.PreviousVersionId),
                nameof(MatrixImportChange.SecurityMatrixId)
            },
            change.GetForeignKeys()
                .Where(foreignKey => foreignKey.PrincipalEntityType.ClrType != typeof(SysUser))
                .SelectMany(foreignKey => foreignKey.Properties)
                .Select(property => property.Name)
                .OrderBy(name => name)
                .ToArray());

        var commit = Assert.IsAssignableFrom<Microsoft.EntityFrameworkCore.Metadata.IEntityType>(
            db.Model.FindEntityType(typeof(MatrixImportCommit)));
        var batchIndex = Assert.Single(
            commit.GetIndexes(),
            index => index.Properties.Select(property => property.Name).SequenceEqual(new[] { nameof(MatrixImportCommit.BatchId) }));
        Assert.True(batchIndex.IsUnique);
        Assert.DoesNotContain("Result", commit.GetProperties().Select(property => property.Name));
        foreach (var retiredProperty in new[]
                 {
                     "RowNumber",
                     "EntityType",
                     "EntityId",
                     "ChangeType",
                     "OldValuesJson",
                     "EvidenceReference"
                 })
        {
            Assert.DoesNotContain(retiredProperty, change.GetProperties().Select(property => property.Name));
        }

        var root = FindRepositoryRoot();
        var migration = File.ReadAllText(Path.Combine(
            root,
            "backend",
            "src",
            "SATAxis.Infrastructure",
            "Migrations",
            "20260731003703_SchemaChange001.cs"));
        var changeTable = DefinitionBetween(migration, "name: \"MatrixImportChange\"", "name: \"MatrixImportCommit\"");
        var commitTable = DefinitionBetween(migration, "name: \"MatrixImportCommit\"", "name: \"MatrixImportFile\"");
        Assert.Contains("NewVersionId = table.Column<long>(type: \"bigint\", nullable: false)", changeTable, StringComparison.Ordinal);
        foreach (var retiredColumn in new[] { "RowNumber", "EntityType", "EntityId", "ChangeType", "OldValuesJson", "EvidenceReference" })
        {
            Assert.DoesNotContain($"{retiredColumn} = table.Column", changeTable, StringComparison.Ordinal);
        }
        Assert.DoesNotContain("Result = table.Column", commitTable, StringComparison.Ordinal);
        var commitBatchIndex = DefinitionBetween(
            migration,
            "name: \"IX_MatrixImportCommit_BatchId\"",
            "name: \"IX_MatrixImportCommit_SecurityMatrixId\"");
        Assert.Contains("unique: true", commitBatchIndex, StringComparison.Ordinal);
        foreach (var constraintName in new[]
                 {
                     "FK_MatrixImportCommit_MatrixImportBatch_BatchId",
                     "FK_MatrixImportCommit_SecurityMatrix_SecurityMatrixId",
                     "FK_MatrixImportCommit_SecurityMatrixVersion_SecurityMatrixVersionId",
                     "FK_MatrixImportChange_MatrixImportBatch_BatchId",
                     "FK_MatrixImportChange_SecurityMatrix_SecurityMatrixId",
                     "FK_MatrixImportChange_SecurityMatrixVersion_PreviousVersionId",
                     "FK_MatrixImportChange_SecurityMatrixVersion_NewVersionId"
                 })
        {
            Assert.Contains($"name: \"{constraintName}\"", migration, StringComparison.Ordinal);
        }

        Assert.True(
            migration.LastIndexOf("name: \"MatrixImportChange\"", StringComparison.Ordinal)
            < migration.LastIndexOf("name: \"MatrixImportBatch\"", StringComparison.Ordinal),
            "El Down debe retirar los cambios antes que su lote principal.");
        Assert.True(
            migration.LastIndexOf("name: \"MatrixImportCommit\"", StringComparison.Ordinal)
            < migration.LastIndexOf("name: \"MatrixImportBatch\"", StringComparison.Ordinal),
            "El Down debe retirar el commit antes que su lote principal.");
    }

    [Fact]
    public void MatrixImportBatchAndRowUseNoActionForeignKeysAndSupportingIndexes()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer("Server=localhost;Database=SATAxisMatrixImportBatchForeignKeys;Trusted_Connection=True;TrustServerCertificate=True")
            .Options;
        using var db = new SataxisDbContext(options);

        var batch = db.Model.FindEntityType(typeof(MatrixImportBatch))!;
        Assert.Null(batch.FindProperty("FileType"));
        Assert.Null(batch.FindProperty("CommittedBy"));
        var matrixForeignKey = Assert.Single(batch.GetForeignKeys(), foreignKey =>
            foreignKey.PrincipalEntityType.ClrType == typeof(SecurityMatrix));
        Assert.Equal(
            new[] { nameof(MatrixImportBatch.MatrixId), nameof(MatrixImportBatch.MatrixGroupId) },
            matrixForeignKey.Properties.Select(property => property.Name));
        Assert.Equal(
            new[] { nameof(SecurityMatrix.Id), nameof(SecurityMatrix.MatrixGroupId) },
            matrixForeignKey.PrincipalKey.Properties.Select(property => property.Name));
        Assert.True(matrixForeignKey.IsRequired);
        Assert.Equal(DeleteBehavior.NoAction, matrixForeignKey.DeleteBehavior);
        Assert.Equal("FK_MatrixImportBatch_SecurityMatrix_MatrixId_MatrixGroupId", matrixForeignKey.GetConstraintName());
        Assert.Contains(batch.GetIndexes(), index =>
            index.Properties.Select(property => property.Name).SequenceEqual(new[]
            {
                nameof(MatrixImportBatch.MatrixId),
                nameof(MatrixImportBatch.MatrixGroupId)
            })
            && !index.IsUnique
            && string.IsNullOrWhiteSpace(index.GetFilter()));
        AssertMatrixImportEvidenceForeignKey<MatrixImportBatch, MatrixTemplate>(
            db,
            nameof(MatrixImportBatch.TemplateId),
            isRequired: false,
            "FK_MatrixImportBatch_MatrixTemplate_TemplateId");
        AssertMatrixImportEvidenceForeignKey<MatrixImportBatch, SecurityMatrixVersion>(
            db,
            nameof(MatrixImportBatch.CreatedVersionId),
            isRequired: false,
            "FK_MatrixImportBatch_SecurityMatrixVersion_CreatedVersionId");
        AssertMatrixImportEvidenceForeignKey<MatrixImportRow, MatrixImportBatch>(
            db,
            nameof(MatrixImportRow.BatchId),
            isRequired: true,
            "FK_MatrixImportRow_MatrixImportBatch_BatchId");
        var importRow = Assert.IsAssignableFrom<Microsoft.EntityFrameworkCore.Metadata.IEntityType>(
            db.Model.FindEntityType(typeof(MatrixImportRow)));
        foreach (var removedProperty in new[] { "NormalizedJson", "Status", "ErrorSummary", "WarningSummary" })
        {
            Assert.Null(importRow.FindProperty(removedProperty));
        }

        var root = FindRepositoryRoot();
        var migration = File.ReadAllText(Path.Combine(
            root,
            "backend",
            "src",
            "SATAxis.Infrastructure",
            "Migrations",
            "20260731003703_SchemaChange001.cs"));
        foreach (var expectedName in new[]
                 {
                     "FK_MatrixImportBatch_SecurityMatrix_MatrixId_MatrixGroupId",
                     "FK_MatrixImportBatch_MatrixTemplate_TemplateId",
                     "FK_MatrixImportBatch_SecurityMatrixVersion_CreatedVersionId",
                     "FK_MatrixImportRow_MatrixImportBatch_BatchId",
                     "IX_MatrixImportBatch_MatrixId_MatrixGroupId",
                     "IX_MatrixImportBatch_TemplateId",
                     "IX_MatrixImportBatch_CreatedVersionId",
                     "IX_MatrixImportRow_BatchId_RowNumber"
                 })
        {
            Assert.Contains($"name: \"{expectedName}\"", migration, StringComparison.Ordinal);
        }
        var batchTable = DefinitionBetween(migration, "name: \"MatrixImportBatch\"", "migrationBuilder.CreateTable(");
        Assert.DoesNotContain("FileType = table.Column", batchTable, StringComparison.Ordinal);
        Assert.DoesNotContain("CommittedBy = table.Column", batchTable, StringComparison.Ordinal);
        var rowTable = DefinitionBetween(migration, "name: \"MatrixImportRow\"", "migrationBuilder.CreateTable(");
        foreach (var removedColumn in new[] { "NormalizedJson", "Status", "ErrorSummary", "WarningSummary" })
        {
            Assert.DoesNotContain($"{removedColumn} = table.Column", rowTable, StringComparison.Ordinal);
        }
        foreach (var modelArtifactPath in new[]
                 {
                     Path.Combine(root, "backend", "src", "SATAxis.Infrastructure", "Migrations", "20260731003703_SchemaChange001.Designer.cs"),
                     Path.Combine(root, "backend", "src", "SATAxis.Infrastructure", "Migrations", "SataxisDbContextModelSnapshot.cs")
                 })
        {
            var batchEntity = DefinitionBetween(
                File.ReadAllText(modelArtifactPath),
                "modelBuilder.Entity(\"SATAxis.Domain.Entities.MatrixImportBatch\"",
                "modelBuilder.Entity(");
            Assert.DoesNotContain("\"FileType\"", batchEntity, StringComparison.Ordinal);
            Assert.DoesNotContain("\"CommittedBy\"", batchEntity, StringComparison.Ordinal);
            var rowEntity = DefinitionBetween(
                File.ReadAllText(modelArtifactPath),
                "modelBuilder.Entity(\"SATAxis.Domain.Entities.MatrixImportRow\"",
                "modelBuilder.Entity(");
            foreach (var removedProperty in new[] { "NormalizedJson", "Status", "ErrorSummary", "WarningSummary" })
            {
                Assert.DoesNotContain($"\"{removedProperty}\"", rowEntity, StringComparison.Ordinal);
            }
        }

        Assert.True(
            migration.LastIndexOf("name: \"MatrixImportRow\"", StringComparison.Ordinal)
            < migration.LastIndexOf("name: \"MatrixImportBatch\"", StringComparison.Ordinal),
            "El Down debe retirar las filas antes que su lote principal.");
        Assert.True(
            migration.LastIndexOf("name: \"MatrixImportBatch\"", StringComparison.Ordinal)
            < migration.LastIndexOf("name: \"MatrixTemplate\"", StringComparison.Ordinal),
            "El Down debe retirar el lote antes que su plantilla principal.");
        Assert.True(
            migration.LastIndexOf("name: \"MatrixImportBatch\"", StringComparison.Ordinal)
            < migration.LastIndexOf("name: \"SecurityMatrix\"", StringComparison.Ordinal),
            "El Down debe retirar el lote antes que su matriz principal.");
        Assert.True(
            migration.LastIndexOf("name: \"MatrixImportBatch\"", StringComparison.Ordinal)
            < migration.LastIndexOf("name: \"SecurityMatrixVersion\"", StringComparison.Ordinal),
            "El Down debe retirar el lote antes que la versión creada.");
    }

    [Fact]
    public void MatrixImportWarningUsesOnlyItsRealBatchContext()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer("Server=localhost;Database=SATAxisMatrixImportDependentForeignKeys;Trusted_Connection=True;TrustServerCertificate=True")
            .Options;
        using var db = new SataxisDbContext(options);

        var row = Assert.IsAssignableFrom<Microsoft.EntityFrameworkCore.Metadata.IEntityType>(
            db.Model.FindEntityType(typeof(MatrixImportRow)));
        Assert.DoesNotContain(
            row.GetKeys(),
            key => key.Properties.Select(property => property.Name).SequenceEqual(new[] { "BatchId", "Id" }));

        AssertMatrixImportBatchForeignKey<MatrixImportWarning>(db);
        var warning = Assert.IsAssignableFrom<Microsoft.EntityFrameworkCore.Metadata.IEntityType>(
            db.Model.FindEntityType(typeof(MatrixImportWarning)));
        Assert.Null(warning.FindProperty("RowId"));
        Assert.Null(warning.FindProperty("RowNumber"));
        Assert.Null(warning.FindProperty("FieldName"));
        Assert.DoesNotContain(warning.GetForeignKeys(), key => key.PrincipalEntityType.ClrType == typeof(MatrixImportRow));
        var warningBatchIndex = Assert.Single(
            warning.GetIndexes(),
            index => index.Properties.Select(property => property.Name).SequenceEqual(new[] { "BatchId" }));
        Assert.False(warningBatchIndex.IsUnique);
        Assert.Null(warningBatchIndex.GetFilter());

        var root = FindRepositoryRoot();
        var migration = File.ReadAllText(Path.Combine(
            root,
            "backend",
            "src",
            "SATAxis.Infrastructure",
            "Migrations",
            "20260731003703_SchemaChange001.cs"));
        Assert.DoesNotContain("AK_MatrixImportRow_BatchId_Id", migration, StringComparison.Ordinal);
        Assert.DoesNotContain("name: \"MatrixImportError\"", migration, StringComparison.Ordinal);
        Assert.DoesNotContain("FK_MatrixImportWarning_MatrixImportRow_BatchId_RowId", migration, StringComparison.Ordinal);
        Assert.Contains("name: \"FK_MatrixImportWarning_MatrixImportBatch_BatchId\"", migration, StringComparison.Ordinal);
        Assert.Contains("name: \"IX_MatrixImportWarning_BatchId\"", migration, StringComparison.Ordinal);
        Assert.True(
            migration.LastIndexOf("name: \"MatrixImportWarning\"", StringComparison.Ordinal)
            < migration.LastIndexOf("name: \"MatrixImportBatch\"", StringComparison.Ordinal),
            "El Down debe retirar la advertencia antes que su lote principal.");
    }

    [Fact]
    public void CertificationSchemaUsesApprovedNamesAndEvidencePackageReferencesRun()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer("Server=localhost;Database=SATAxisCertificationNames;Trusted_Connection=True;TrustServerCertificate=True")
            .Options;
        using var db = new SataxisDbContext(options);

        Assert.Equal("CertificationCampaignEvent", db.Model.FindEntityType(typeof(CertificationCampaignEvent))?.GetTableName());
        Assert.DoesNotContain(db.Model.GetEntityTypes(), x => x.ClrType.Name == "CertificationCampaignProgressSnapshot");
        Assert.DoesNotContain(db.Model.GetEntityTypes(), x => x.ClrType.Name is "CertificationWorkflowInstance" or "CertificationWorkflowTask");

        var package = Assert.IsAssignableFrom<Microsoft.EntityFrameworkCore.Metadata.IEntityType>(
            db.Model.FindEntityType(typeof(CertificationEvidencePackage)));
        var runForeignKey = Assert.Single(package.GetForeignKeys(), x => x.PrincipalEntityType.ClrType == typeof(CertificationCampaignRun));
        Assert.Equal("CertificationCampaignRunId", Assert.Single(runForeignKey.Properties).Name);
        Assert.True(runForeignKey.IsRequired);
        Assert.Null(package.FindProperty("CertificationCampaignId"));

        var item = Assert.IsAssignableFrom<Microsoft.EntityFrameworkCore.Metadata.IEntityType>(
            db.Model.FindEntityType(typeof(CertificationItem)));
        foreach (var propertyName in new[] { "SequenceNumber", "TechnicalPlatformId", "BusinessApplicationId", "AccessKind", "AccessDisplayName", "AccessComparisonResult", "EvaluationExplanation", "EvidencePackageItemReference" })
            Assert.NotNull(item.FindProperty(propertyName));
        foreach (var removedPropertyName in new[] { "ItemNumber", "ManagedSystemId", "ApplicationId", "AccessType", "AccessName", "ComparisonResult", "Explanation", "EvidenceReference" })
            Assert.Null(item.FindProperty(removedPropertyName));

        Assert.DoesNotContain(db.Model.GetEntityTypes(), x => x.ClrType.Name is "CertificationItemDecision" or "CertificationItemDelegation");
        foreach (var removedPropertyName in new[] { "AssignedReviewerSysUserId", "Status", "DueDate", "AutomatedDecisionRecommendation" })
            Assert.Null(item.FindProperty(removedPropertyName));

        var campaignEvent = Assert.IsAssignableFrom<Microsoft.EntityFrameworkCore.Metadata.IEntityType>(
            db.Model.FindEntityType(typeof(CertificationCampaignEvent)));
        var eventRunForeignKey = Assert.Single(campaignEvent.GetForeignKeys(), x => x.PrincipalEntityType.ClrType == typeof(CertificationCampaignRun));
        Assert.False(eventRunForeignKey.IsRequired);
        Assert.Equal(
            new[] { nameof(CertificationCampaignEvent.CertificationCampaignRunId), nameof(CertificationCampaignEvent.CertificationCampaignId) },
            eventRunForeignKey.Properties.Select(property => property.Name));
        Assert.Equal(
            new[] { nameof(CertificationCampaignRun.Id), nameof(CertificationCampaignRun.CertificationCampaignId) },
            eventRunForeignKey.PrincipalKey.Properties.Select(property => property.Name));
        Assert.Equal(nameof(CertificationCampaignEvent.CertificationCampaignRun), eventRunForeignKey.DependentToPrincipal?.Name);
    }

    [Fact]
    public void TechnicalAccessAssignmentsUseDurableStateAndSeparateSourcePeriods()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer("Server=localhost;Database=SATAxisTechnicalAccessSources;Trusted_Connection=True;TrustServerCertificate=True")
            .Options;
        using var db = new SataxisDbContext(options);

        var permissionAssignment = Assert.IsAssignableFrom<Microsoft.EntityFrameworkCore.Metadata.IEntityType>(
            db.Model.FindEntityType(typeof(AccountTechnicalPermissionAssignment)));
        Assert.Null(permissionAssignment.FindProperty("Source"));
        Assert.Null(permissionAssignment.FindProperty("ExpiresAt"));
        Assert.Null(permissionAssignment.FindProperty(nameof(AccountTechnicalPermissionAssignment.Status)));
        foreach (var propertyName in new[] { "SourceSummary", "DesiredState", "ObservedState", "LastObservedAt", "LastVerifiedAt", "EvidenceReference" })
            Assert.NotNull(permissionAssignment.FindProperty(propertyName));
        Assert.Single(permissionAssignment.GetIndexes(), index =>
            index.IsUnique
            && index.Properties.Select(property => property.Name).SequenceEqual(new[] { "AccountId", "TechnicalPermissionId" }));

        var roleAssignment = Assert.IsAssignableFrom<Microsoft.EntityFrameworkCore.Metadata.IEntityType>(
            db.Model.FindEntityType(typeof(AccountTechnicalRoleAssignment)));
        Assert.Null(roleAssignment.FindProperty("Source"));
        Assert.Null(roleAssignment.FindProperty("ExpiresAt"));
        Assert.Null(roleAssignment.FindProperty(nameof(AccountTechnicalRoleAssignment.Status)));
        Assert.Single(roleAssignment.GetIndexes(), index =>
            index.IsUnique
            && index.Properties.Select(property => property.Name).SequenceEqual(new[] { "AccountId", "TechnicalRoleId" }));

        AssertSourceModel<AccountTechnicalPermissionAssignmentSource, AccountTechnicalPermissionAssignment>(
            db,
            "AccountTechnicalPermissionAssignmentId");
        AssertSourceModel<AccountTechnicalRoleAssignmentSource, AccountTechnicalRoleAssignment>(
            db,
            "AccountTechnicalRoleAssignmentId");

        var remediationTask = Assert.IsAssignableFrom<Microsoft.EntityFrameworkCore.Metadata.IEntityType>(
            db.Model.FindEntityType(typeof(AccessRemediationTask)));
        Assert.NotNull(remediationTask.FindProperty(nameof(AccessRemediationTask.AssignmentSourcesSnapshotJson)));
    }

    [Fact]
    public void OperationsReferencesUseOptionalNoActionForeignKeys()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer("Server=localhost;Database=SATAxisOperationsForeignKeys;Trusted_Connection=True;TrustServerCertificate=True")
            .Options;
        using var db = new SataxisDbContext(options);

        AssertOptionalNoActionForeignKey<Notification, SysUser>(
            db,
            nameof(Notification.RecipientSysUserId));
        AssertOptionalNoActionForeignKey<ReportRun, ReportDefinition>(
            db,
            nameof(ReportRun.ReportDefinitionId));
    }

    [Fact]
    public void AccountReferencesUseNoActionForeignKeysAndUnfilteredIndexes()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer("Server=localhost;Database=SATAxisAccountForeignKeys;Trusted_Connection=True;TrustServerCertificate=True")
            .Options;
        using var db = new SataxisDbContext(options);

        var account = Assert.IsAssignableFrom<Microsoft.EntityFrameworkCore.Metadata.IEntityType>(
            db.Model.FindEntityType(typeof(Account)));
        Assert.Equal(5, account.GetForeignKeys().Count());
        Assert.Null(account.FindProperty("OwnerPersonId"));
        var accountSource = account.FindProperty(nameof(Account.Source))!;
        Assert.Null(accountSource.GetMaxLength());
        Assert.Null(accountSource.GetDefaultValue());

        foreach (var (property, principal, required) in new[]
                 {
                     (nameof(Account.PersonId), typeof(Person), false),
                     (nameof(Account.TechnicalPlatformId), typeof(TechnicalPlatform), true)
                 })
        {
            var foreignKey = Assert.Single(
                account.GetForeignKeys(),
                key => key.PrincipalEntityType.ClrType == principal
                    && Assert.Single(key.Properties).Name == property);
            Assert.Equal(required, foreignKey.IsRequired);
            Assert.Equal(DeleteBehavior.NoAction, foreignKey.DeleteBehavior);

            var index = Assert.Single(
                account.GetIndexes(),
                candidate => candidate.Properties.Select(item => item.Name).SequenceEqual(new[] { property })
                    && candidate.GetFilter() is null);
            Assert.False(index.IsUnique);
            Assert.Null(index.GetFilter());
        }
        var mainAccountIndex = Assert.Single(account.GetIndexes(),
            candidate => candidate.GetDatabaseName() == "UX_Account_MainPerson");
        Assert.Equal(new[] { nameof(Account.PersonId) }, mainAccountIndex.Properties.Select(property => property.Name));
        Assert.True(mainAccountIndex.IsUnique);
        Assert.Equal("[IsDeleted] = 0 AND [IsMainAccount] = 1 AND [PersonId] IS NOT NULL", mainAccountIndex.GetFilter());
    }

    [Fact]
    public void FormalOrganizationReferencesUseNoActionForeignKeysAndLifecycleIndexes()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer("Server=localhost;Database=SATAxisFormalOrganizationForeignKeys;Trusted_Connection=True;TrustServerCertificate=True")
            .Options;
        using var db = new SataxisDbContext(options);

        AssertOptionalNoActionForeignKey<OrganizationUnitType, Company>(
            db,
            nameof(OrganizationUnitType.CompanyId));

        var costCenter = Assert.IsAssignableFrom<Microsoft.EntityFrameworkCore.Metadata.IEntityType>(
            db.Model.FindEntityType(typeof(CostCenter)));
        var costCenterCompanyForeignKey = Assert.Single(
            costCenter.GetForeignKeys(),
            key => key.PrincipalEntityType.ClrType == typeof(Company)
                && Assert.Single(key.Properties).Name == nameof(CostCenter.CompanyId));
        Assert.False(costCenterCompanyForeignKey.IsRequired);
        Assert.Equal(DeleteBehavior.NoAction, costCenterCompanyForeignKey.DeleteBehavior);

        var costCenterCompanyIndex = Assert.Single(
            costCenter.GetIndexes(),
            candidate => candidate.Properties.Select(property => property.Name)
                .SequenceEqual(new[] { nameof(CostCenter.CompanyId) }));
        Assert.False(costCenterCompanyIndex.IsUnique);
        Assert.Null(costCenterCompanyIndex.GetFilter());

        var organizationUnit = Assert.IsAssignableFrom<Microsoft.EntityFrameworkCore.Metadata.IEntityType>(
            db.Model.FindEntityType(typeof(OrganizationUnit)));
        var organizationUnitTypeForeignKey = Assert.Single(
            organizationUnit.GetForeignKeys(),
            key => key.PrincipalEntityType.ClrType == typeof(OrganizationUnitType)
                && Assert.Single(key.Properties).Name == nameof(OrganizationUnit.OrganizationUnitTypeId));
        Assert.True(organizationUnitTypeForeignKey.IsRequired);
        Assert.Equal(DeleteBehavior.NoAction, organizationUnitTypeForeignKey.DeleteBehavior);

        var organizationUnitTypeIndex = Assert.Single(
            organizationUnit.GetIndexes(),
            candidate => candidate.Properties.Select(property => property.Name)
                .SequenceEqual(new[] { nameof(OrganizationUnit.OrganizationUnitTypeId) }));
        Assert.False(organizationUnitTypeIndex.IsUnique);
        Assert.Null(organizationUnitTypeIndex.GetFilter());

        AssertOptionalNoActionForeignKey<OrganizationUnit, Company>(
            db,
            nameof(OrganizationUnit.CompanyId));
        AssertOptionalNoActionForeignKey<OrganizationUnit, OrganizationUnit>(
            db,
            nameof(OrganizationUnit.ParentOrganizationUnitId));
        AssertOptionalNoActionForeignKey<OrganizationUnit, Person>(
            db,
            nameof(OrganizationUnit.ResponsiblePersonId));

        AssertRequiredNoActionForeignKeyPair<OrganizationUnitPosition>(
            db,
            nameof(OrganizationUnitPosition.OrganizationUnitId),
            typeof(OrganizationUnit),
            nameof(OrganizationUnitPosition.PositionId),
            typeof(Position),
            "[IsDeleted] = 0");
        var positionLaborRole = Assert.IsAssignableFrom<Microsoft.EntityFrameworkCore.Metadata.IEntityType>(
            db.Model.FindEntityType(typeof(PositionLaborRole)));
        foreach (var (property, principal) in new[]
                 {
                     (nameof(PositionLaborRole.PositionId), typeof(Position)),
                     (nameof(PositionLaborRole.LaborRoleId), typeof(LaborRole))
                 })
        {
            var foreignKey = Assert.Single(
                positionLaborRole.GetForeignKeys(),
                key => key.PrincipalEntityType.ClrType == principal
                    && Assert.Single(key.Properties).Name == property);
            Assert.True(foreignKey.IsRequired);
            Assert.Equal(DeleteBehavior.NoAction, foreignKey.DeleteBehavior);
        }
        var positionLaborRolePairIndex = Assert.Single(
            positionLaborRole.GetIndexes(),
            index => index.Properties.Select(property => property.Name).SequenceEqual(new[]
            {
                nameof(PositionLaborRole.PositionId),
                nameof(PositionLaborRole.LaborRoleId)
            }));
        Assert.True(positionLaborRolePairIndex.IsUnique);
        Assert.Equal("[IsDeleted] = 0", positionLaborRolePairIndex.GetFilter());
        Assert.Contains(
            positionLaborRole.GetIndexes(),
            index => index.Properties.First().Name == nameof(PositionLaborRole.LaborRoleId));

        AssertOptionalNoActionForeignKey<Person, CostCenter>(db, nameof(Person.CostCenterId));
        AssertOptionalNoActionForeignKey<Person, Company>(db, nameof(Person.CompanyId));
        AssertOptionalNoActionForeignKey<PersonAdditionalLaborRoleAssignment, SecurityMatrixVersion>(
            db,
            nameof(PersonAdditionalLaborRoleAssignment.SourceMatrixVersionId));
        AssertOptionalNoActionForeignKey<PersonOrganizationalAssignment, SecurityMatrixVersion>(
            db,
            nameof(PersonOrganizationalAssignment.SourceMatrixVersionId));
        AssertOptionalNoActionForeignKey<SecurityMatrix, OrganizationUnit>(
            db,
            nameof(SecurityMatrix.OrganizationUnitId));
        AssertOptionalNoActionForeignKey<SecurityMatrixRow, OrganizationUnit>(
            db,
            nameof(SecurityMatrixRow.OrganizationUnitId));
        AssertOptionalNoActionForeignKey<SecurityMatrixRow, Position>(
            db,
            nameof(SecurityMatrixRow.PositionId));

        var migration = File.ReadAllText(Path.Combine(
            FindRepositoryRoot(),
            "backend",
            "src",
            "SATAxis.Infrastructure",
            "Migrations",
            "20260731003703_SchemaChange001.cs"));
        foreach (var constraint in new[]
                 {
                     "FK_PersonAdditionalLaborRoleAssignment_SecurityMatrixVersion_SourceMatrixVersionId",
                     "FK_PersonOrganizationalAssignment_SecurityMatrixVersion_SourceMatrixVersionId",
                     "FK_SecurityMatrix_OrganizationUnit_OrganizationUnitId",
                     "FK_SecurityMatrixRow_OrganizationUnit_OrganizationUnitId",
                     "FK_SecurityMatrixRow_Position_PositionId"
                 })
        {
            Assert.Contains($"name: \"{constraint}\"", migration, StringComparison.Ordinal);
        }

        foreach (var index in new[]
                 {
                     "IX_PersonAdditionalLaborRoleAssignment_SourceMatrixVersionId",
                     "IX_PersonOrganizationalAssignment_SourceMatrixVersionId",
                     "IX_SecurityMatrix_OrganizationUnitId",
                     "IX_SecurityMatrixRow_OrganizationUnitId",
                     "IX_SecurityMatrixRow_PositionId"
                 })
        {
            Assert.Contains($"name: \"{index}\"", migration, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void TechnicalAccessResourceReferencesUseNoActionForeignKeysAndSupportingIndexes()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer("Server=localhost;Database=SATAxisTechnicalAccessResourceForeignKeys;Trusted_Connection=True;TrustServerCertificate=True")
            .Options;
        using var db = new SataxisDbContext(options);

        var resource = Assert.IsAssignableFrom<Microsoft.EntityFrameworkCore.Metadata.IEntityType>(
            db.Model.FindEntityType(typeof(TechnicalAccessResource)));
        Assert.Equal(6, resource.GetForeignKeys().Count());

        foreach (var (property, principal, required) in new[]
                 {
                      (nameof(TechnicalAccessResource.TechnicalConnectionId), typeof(TechnicalConnection), true),
                     (nameof(TechnicalAccessResource.BusinessApplicationId), typeof(BusinessApplication), false),
                     (nameof(TechnicalAccessResource.ParentTechnicalAccessResourceId), typeof(TechnicalAccessResource), false)
                 })
        {
            var foreignKey = Assert.Single(
                resource.GetForeignKeys(),
                key => key.PrincipalEntityType.ClrType == principal
                    && Assert.Single(key.Properties).Name == property);
            Assert.Equal(required, foreignKey.IsRequired);
            Assert.Equal(DeleteBehavior.NoAction, foreignKey.DeleteBehavior);

            Assert.Contains(
                resource.GetIndexes(),
                index => index.Properties.First().Name == property);
        }
    }

    [Fact]
    public void SysSecurityRelationsUseRequiredNoActionForeignKeysAndUniquePairs()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer("Server=localhost;Database=SATAxisSysSecurityForeignKeys;Trusted_Connection=True;TrustServerCertificate=True")
            .Options;
        using var db = new SataxisDbContext(options);

        AssertRequiredNoActionForeignKeyPair<SysUserRole>(
            db,
            nameof(SysUserRole.SysUserId),
            typeof(SysUser),
            nameof(SysUserRole.SysRoleId),
            typeof(SysRole));
        AssertRequiredNoActionForeignKeyPair<SysUserGroup>(
            db,
            nameof(SysUserGroup.SysUserId),
            typeof(SysUser),
            nameof(SysUserGroup.SysGroupId),
            typeof(SysGroup));
        AssertRequiredNoActionForeignKeyPair<SysGroupRole>(
            db,
            nameof(SysGroupRole.SysGroupId),
            typeof(SysGroup),
            nameof(SysGroupRole.SysRoleId),
            typeof(SysRole));

        var role = db.Model.FindEntityType(typeof(SysRole))!;
        Assert.Equal(false, role.FindProperty(nameof(SysRole.IsSystemRole))!.GetDefaultValue());

        var userRole = db.Model.FindEntityType(typeof(SysUserRole))!;
        Assert.Null(userRole.FindProperty("AssignedAt"));
        Assert.Null(userRole.FindProperty("AssignedBySysUserId"));
        Assert.Null(userRole.FindProperty("IsActive"));
        Assert.NotNull(userRole.FindProperty(nameof(SysUserRole.IsSystemAssignment)));

        var userGroup = db.Model.FindEntityType(typeof(SysUserGroup))!;
        Assert.Null(userGroup.FindProperty("AssignedAt"));
        Assert.Null(userGroup.FindProperty("AssignedBySysUserId"));
        Assert.Null(userGroup.FindProperty("IsActive"));
        var userGroupSource = userGroup.FindProperty(nameof(SysUserGroup.Source))!;
        Assert.Equal(64, userGroupSource.GetMaxLength());
        Assert.Equal("Internal", userGroupSource.GetDefaultValue());

        var groupRole = db.Model.FindEntityType(typeof(SysGroupRole))!;
        Assert.Null(groupRole.FindProperty("IsActive"));
        Assert.NotNull(groupRole.FindProperty(nameof(SysGroupRole.IsSystemAssignment)));
    }

    [Fact]
    public void DatabaseInstallerCompositionDiscoversTheDeclaredMigrationChain()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] =
                    "Server=localhost;Database=SATAxisMigrationDiscovery;Trusted_Connection=True;TrustServerCertificate=True"
            })
            .Build();
        var services = new ServiceCollection();
        services.AddSataxisDatabaseLifecycle(configuration);

        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SataxisDbContext>();
        var migrations = db.Database.GetMigrations().ToArray();

        Assert.Equal(ExpectedMigrationIds, migrations);
        var script = db.GetService<IMigrator>().GenerateScript(toMigration: ExpectedMigrationIds[^1]);
        foreach (var migration in ExpectedMigrationIds)
            Assert.Contains(migration, script, StringComparison.Ordinal);
        Assert.Contains("NotificationOccurrence", script, StringComparison.Ordinal);
        Assert.Contains("NotificationFollowUp", script, StringComparison.Ordinal);
        var next = db.GetService<IMigrator>().GenerateScript(fromMigration: ExpectedMigrationIds[^3], toMigration: ExpectedMigrationIds[^2],
            options: MigrationsSqlGenerationOptions.Idempotent);
        var latest = db.GetService<IMigrator>().GenerateScript(fromMigration: ExpectedMigrationIds[^2], toMigration: ExpectedMigrationIds[^1],
            options: MigrationsSqlGenerationOptions.Idempotent);
        Assert.Contains("AgileRole.ChangeTechnicalComposition", script, StringComparison.Ordinal);
        Assert.Contains("Person.AssignAgileRoleInSquad", script, StringComparison.Ordinal);
        Assert.Contains("BusinessApplication.UpdateConnectors", script, StringComparison.Ordinal);
        Assert.Contains("Account.ManageRecipients", script, StringComparison.Ordinal);
        Assert.Contains("TechnicalConnection.RotateCredentials", script, StringComparison.Ordinal);
        Assert.Contains("CertificationCampaign.ReadAcrossCompanies", script, StringComparison.Ordinal);
        Assert.Contains("TechnicalConnection.UpdateAuthenticationConnection", script, StringComparison.Ordinal);
        Assert.Contains("Configuration.VerifyInstallerConnectivity", script, StringComparison.Ordinal);
        Assert.Contains("NOT EXISTS", next, StringComparison.Ordinal);
        Assert.Contains("SecurityAdministration.ManagePrivilegedAccess", next, StringComparison.Ordinal);
        Assert.Contains("DELETE grants", next, StringComparison.Ordinal);
        Assert.Contains("THROW 51013", next, StringComparison.Ordinal);
        Assert.DoesNotContain("CREATE TABLE", next, StringComparison.Ordinal);
        Assert.Contains("AgileTribe.UpdateValidity", latest, StringComparison.Ordinal);
        Assert.Contains("AgileSquad.UpdateValidity", latest, StringComparison.Ordinal);
        Assert.Contains("Approval.DecideModel", latest, StringComparison.Ordinal);
        Assert.Contains("DELETE FROM [sataxis].[SysRoleResourcePermission]", latest, StringComparison.Ordinal);
        Assert.DoesNotContain("CREATE TABLE", latest, StringComparison.Ordinal);
    }

    [Fact]
    public void ConsolidatedMigrationCanGenerateInstallerScript()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] =
                    "Server=localhost;Database=SATAxisMigrationScript;Trusted_Connection=True;TrustServerCertificate=True"
            })
            .Build();
        var services = new ServiceCollection();
        services.AddSataxisDatabaseLifecycle(configuration);

        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SataxisDbContext>();
        var migrator = db.GetService<IMigrator>();
        Assert.Equal(ExpectedMigrationIds, db.Database.GetMigrations().ToArray());
        Assert.False(db.Database.HasPendingModelChanges());

        var script = migrator.GenerateScript(
            toMigration: "20260731003703_SchemaChange001",
            options: MigrationsSqlGenerationOptions.Default);

        Assert.Contains("CREATE TABLE [sataxis].[AccessRemediationTask]", script, StringComparison.Ordinal);
        Assert.Contains("CREATE UNIQUE INDEX [IX_ActionGovernancePolicyOperation_ActiveEntityType_OperationType]", script, StringComparison.Ordinal);
        Assert.Contains("[AccountTechnicalConnectionId] bigint NULL", script, StringComparison.Ordinal);
        Assert.Contains("[ConnectorId] bigint NULL", script, StringComparison.Ordinal);
        Assert.Contains("FK_OrganizationUnitType_Company_CompanyId", script, StringComparison.Ordinal);
        Assert.Contains("FK_OrganizationUnit_Company_CompanyId", script, StringComparison.Ordinal);
        Assert.Contains("FK_OrganizationUnit_Person_ResponsiblePersonId", script, StringComparison.Ordinal);
        Assert.Contains("IX_OrganizationUnit_ResponsiblePersonId", script, StringComparison.Ordinal);
        Assert.DoesNotContain("CREATE TABLE [sataxis].[OperationalMetric]", script, StringComparison.Ordinal);
    }

    [Fact]
    public void NonEmptyDatabaseWithoutEfHistoryFailsClosed()
    {
        var root = FindRepositoryRoot();
        var source = File.ReadAllText(Path.Combine(
            root,
            "backend",
            "src",
            "SATAxis.Infrastructure",
            "Persistence",
            "DatabaseLifecycleService.cs"));

        Assert.Contains("CountUserTablesAsync(cancellationToken) > 0", source, StringComparison.Ordinal);
        Assert.Contains("TableExistsAsync(\"__EFMigrationsHistory\"", source, StringComparison.Ordinal);
        Assert.Contains("Se detectó una base no vacía sin historial EF", source, StringComparison.Ordinal);
    }

    [Fact]
    public void ExistingDatabaseMustContainSchemaChange001()
    {
        var root = FindRepositoryRoot();
        var source = File.ReadAllText(Path.Combine(
            root,
            "backend",
            "src",
            "SATAxis.Infrastructure",
            "Persistence",
            "DatabaseLifecycleService.cs"));

        Assert.Contains("ConsolidatedMigrationSuffix = \"_SchemaChange001\"", source, StringComparison.Ordinal);
        Assert.Contains("GetAppliedMigrationsAsync", source, StringComparison.Ordinal);
        Assert.Contains("no soporta actualizar instalaciones legacy", source, StringComparison.Ordinal);
    }

    [Fact]
    public void MigrationSourcesMatchTheDeclaredChainWithoutUnexpectedMigrations()
    {
        var root = FindRepositoryRoot();
        var migrationDirectory = Path.Combine(root, "backend", "src", "SATAxis.Infrastructure", "Migrations");
        const string migrationPrefix = "[Migration(\"";
        const string migrationSuffix = "\")]";
        var migrationIds = Directory.GetFiles(migrationDirectory, "*.cs")
            .SelectMany(path => File.ReadLines(path)
                .Select(line => line.Trim())
                .Where(line => line.StartsWith(migrationPrefix, StringComparison.Ordinal)
                    && line.EndsWith(migrationSuffix, StringComparison.Ordinal))
                .Select(line => line.Substring(
                    migrationPrefix.Length,
                    line.Length - migrationPrefix.Length - migrationSuffix.Length)))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(x => x, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(ExpectedMigrationIds, migrationIds);
    }

    [Fact]
    public void ConsolidatedSchemaUsesSataxisExplicitly()
    {
        var root = FindRepositoryRoot();
        var infrastructureRoot = Path.Combine(root, "backend", "src", "SATAxis.Infrastructure");
        var dbContext = File.ReadAllText(Path.Combine(infrastructureRoot, "Data", "SataxisDbContext.cs"));
        var sysUserConfiguration = File.ReadAllText(Path.Combine(
            infrastructureRoot,
            "Configuration",
            "Sys",
            "SysUserConfiguration.cs"));
        var migration = File.ReadAllText(Path.Combine(
            infrastructureRoot,
            "Migrations",
            "20260731003703_SchemaChange001.cs"));
        var designer = File.ReadAllText(Path.Combine(
            infrastructureRoot,
            "Migrations",
            "20260731003703_SchemaChange001.Designer.cs"));
        var snapshot = File.ReadAllText(Path.Combine(
            infrastructureRoot,
            "Migrations",
            "SataxisDbContextModelSnapshot.cs"));
        var dependencyInjection = File.ReadAllText(Path.Combine(
            infrastructureRoot,
            "DatabaseLifecycleDependencyInjection.cs"));

        Assert.Contains("modelBuilder.HasDefaultSchema(DefaultSchema)", dbContext, StringComparison.Ordinal);
        Assert.Contains("internal const string DefaultSchema = \"sataxis\"", dbContext, StringComparison.Ordinal);
        Assert.Contains("migrationBuilder.EnsureSchema(", migration, StringComparison.Ordinal);
        Assert.Contains("name: \"sataxis\"", migration, StringComparison.Ordinal);
        Assert.Contains("MigrationsHistoryTable(\"__EFMigrationsHistory\", SataxisDbContext.DefaultSchema)", dependencyInjection, StringComparison.Ordinal);
        Assert.Contains("builder.ToTable(\"SysUser\")", sysUserConfiguration, StringComparison.Ordinal);
        Assert.DoesNotContain("ToTable(\"SysUsers\")", dbContext, StringComparison.Ordinal);
        Assert.Matches("name: \\\"SysUser\\\",\\s+schema: \\\"sataxis\\\"", migration);
        Assert.DoesNotContain("name: \\\"SysUsers\\\"", migration, StringComparison.Ordinal);
        Assert.DoesNotContain("principalTable: \\\"SysUsers\\\"", migration, StringComparison.Ordinal);
        Assert.DoesNotContain("table: \\\"SysUsers\\\"", migration, StringComparison.Ordinal);
        Assert.Matches("name: \\\"SystemParameter\\\",\\s+schema: \\\"sataxis\\\"", migration);
        Assert.Contains(".HasDefaultSchema(\"sataxis\")", designer, StringComparison.Ordinal);
        Assert.Contains(".ToTable(\"SysUser\", \"sataxis\")", designer, StringComparison.Ordinal);
        Assert.Contains(".HasDefaultSchema(\"sataxis\")", snapshot, StringComparison.Ordinal);
        Assert.Contains(".ToTable(\"SysUser\", \"sataxis\")", snapshot, StringComparison.Ordinal);
    }

    [Fact]
    public void ConsolidatedLifecycleDoesNotUseLegacyBaselineInspection()
    {
        var root = FindRepositoryRoot();
        var source = File.ReadAllText(Path.Combine(
            root,
            "backend",
            "src",
            "SATAxis.Infrastructure",
            "Persistence",
            "DatabaseLifecycleService.cs"));

        Assert.DoesNotContain("SchemaBaselineRepair", source, StringComparison.Ordinal);
        Assert.DoesNotContain("CompatibilityReport", source, StringComparison.Ordinal);
        Assert.DoesNotContain("StampCurrentModelAsync", source, StringComparison.Ordinal);
        Assert.Contains("_db.Database.MigrateAsync", source, StringComparison.Ordinal);
    }

    [Fact]
    public void DatabaseLifecycleUsesMigrateWithoutBaselineOrEnsureCreated()
    {
        var root = FindRepositoryRoot();
        var source = File.ReadAllText(Path.Combine(
            root,
            "backend",
            "src",
            "SATAxis.Infrastructure",
            "Persistence",
            "DatabaseLifecycleService.cs"));

        Assert.Contains("_db.Database.MigrateAsync", source, StringComparison.Ordinal);
        Assert.DoesNotContain("EnsureCreatedAsync", source, StringComparison.Ordinal);
        Assert.DoesNotContain("StampCurrentModelAsync", source, StringComparison.Ordinal);
        Assert.DoesNotContain("RunRepairsAsync", source, StringComparison.Ordinal);
    }

    [Fact]
    public void ClientInstallerConsolidatesDatabaseLifecycleAndStopsRuntimeBeforeChanges()
    {
        var root = FindRepositoryRoot();
        var installerPath = Path.Combine(
            root,
            "installer",
            "internal",
            "Invoke-SATAxisEnterpriseInstall.ps1");

        Assert.True(
            File.Exists(installerPath),
            $"Falta el instalador cliente en la copia corta de compilación: {installerPath}");

        var source = File.ReadAllText(installerPath);
        var maintenanceStart = source.LastIndexOf(
            "Deteniendo temporalmente SATAxisApi, proxy IIS, Web y SATAxisWorker antes de validar el login SQL runtime",
            StringComparison.Ordinal);
        Assert.True(maintenanceStart >= 0,
            "Falta el inicio explícito del aislamiento del runtime.");

        var stopApiServiceIndex = source.IndexOf("Stop-SATAxisApiService", maintenanceStart, StringComparison.Ordinal);
        Assert.True(stopApiServiceIndex > maintenanceStart,
            "El servicio API debe detenerse después de iniciar el aislamiento del runtime.");

        var stopPoolsIndex = source.IndexOf("Stop-SataxisPools", stopApiServiceIndex, StringComparison.Ordinal);
        Assert.True(stopPoolsIndex > stopApiServiceIndex,
            "Los AppPools proxy/Web deben detenerse después del servicio API.");

        var stopWorkerIndex = source.IndexOf("Stop-SATAxisWorkerService", stopPoolsIndex, StringComparison.Ordinal);
        Assert.True(stopWorkerIndex > stopPoolsIndex,
            "SATAxisWorker debe detenerse junto con los consumidores IIS.");

        var waitStoppedIndex = source.IndexOf(
            "Wait-SATAxisRuntimeConsumersStopped -MaximumWaitSeconds 1800",
            stopWorkerIndex,
            StringComparison.Ordinal);
        Assert.True(waitStoppedIndex > stopWorkerIndex,
            "Debe confirmarse la detención completa antes del preflight SQL runtime.");

        var runtimePreflightIndex = source.IndexOf(
            "Initialize-SATAxisRuntimeSqlIdentityBeforeMaintenance -cfg $cfg",
            waitStoppedIndex,
            StringComparison.Ordinal);
        Assert.True(runtimePreflightIndex > waitStoppedIndex,
            "El login SQL runtime sólo puede validarse con todos los consumidores detenidos.");

        var lifecycleStart = source.IndexOf(
            "Preparando ciclo de vida de la base SQL Server",
            runtimePreflightIndex,
            StringComparison.Ordinal);
        Assert.True(lifecycleStart > runtimePreflightIndex,
            "El ciclo de vida SQL debe comenzar después del preflight runtime.");

        var backupIndex = source.IndexOf("Backup-SATAxisDatabase -cfg $cfg", lifecycleStart, StringComparison.Ordinal);
        Assert.True(backupIndex > lifecycleStart,
            "El backup debe ejecutarse dentro del ciclo de vida SQL y con el runtime detenido.");

        var dbIndex = source.IndexOf("Invoke-ApiDbInit -cfg $cfg", lifecycleStart, StringComparison.Ordinal);
        Assert.True(backupIndex < dbIndex,
            "El backup verificado debe finalizar antes de actualizar o recrear la base.");

        Assert.Contains("SET MULTI_USER WITH ROLLBACK IMMEDIATE", source, StringComparison.Ordinal);
        Assert.Contains("databaseLifecycleStarted", source, StringComparison.Ordinal);
        Assert.Contains("COPY_ONLY", source, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("RESTORE VERIFYONLY", source, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Se exige backup verificado antes de preservar o recrear una base SATAxis existente.", source, StringComparison.Ordinal);
        Assert.DoesNotContain("Aislamiento confirmado:", source, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Remove-SATAxisDatabaseCreatedByInstaller", source, StringComparison.Ordinal);
        Assert.DoesNotContain("BancoFederalGestionComercial", source, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("$externalApplicationDatabase", source, StringComparison.Ordinal);
        Assert.DoesNotContain("$manageReferenceDemoPlatform", source, StringComparison.Ordinal);
        Assert.DoesNotContain("Test-SATAxisQueueSmokeTest", source, StringComparison.Ordinal);
    }

    [Fact]
    public void DatabaseInstallerOwnsCreateUpdateAndRecreateWithoutPreexistingTargetDatabase()
    {
        var root = FindRepositoryRoot();
        var program = File.ReadAllText(Path.Combine(
            root,
            "backend",
            "src",
            "SATAxis.DbInstaller",
            "Program.cs"));
        var lifecycle = File.ReadAllText(Path.Combine(
            root,
            "backend",
            "src",
            "SATAxis.Infrastructure",
            "Persistence",
            "DatabaseLifecycleService.cs"));
        var installer = File.ReadAllText(Path.Combine(
            root,
            "installer",
            "internal",
            "Invoke-SATAxisEnterpriseInstall.ps1"));

        var recreateIndex = program.IndexOf("await lifecycle.RecreateSchemaAsync", StringComparison.Ordinal);
        var ensureIndex = program.IndexOf("await lifecycle.EnsureSchemaAsync", StringComparison.Ordinal);
        var postConnectIndex = program.LastIndexOf("await lifecycle.CanConnectAsync", StringComparison.Ordinal);

        Assert.True(recreateIndex >= 0 && ensureIndex >= 0 && postConnectIndex > recreateIndex && postConnectIndex > ensureIndex,
            "El DB Installer debe ejecutar el ciclo de vida antes de exigir conexión a la base objetivo.");

        Assert.Contains("var canConnect = await _db.Database.CanConnectAsync", lifecycle, StringComparison.Ordinal);
        Assert.Contains("_db.Database.MigrateAsync", lifecycle, StringComparison.Ordinal);
        Assert.Contains("FROM sys.tables t", lifecycle, StringComparison.Ordinal);
        Assert.Contains("INNER JOIN sys.schemas s", lifecycle, StringComparison.Ordinal);
        Assert.Contains("s.name IN (N'sataxis', N'demo')", lifecycle, StringComparison.Ordinal);
        Assert.Contains("ValidateRequiredSchemaAsync(cancellationToken)", lifecycle, StringComparison.Ordinal);
        Assert.Contains("_db.Model.GetEntityTypes()", lifecycle, StringComparison.Ordinal);
        Assert.Contains("OBJECT_ID(@TableName, N'U')", lifecycle, StringComparison.Ordinal);
        Assert.Contains("SataxisDbContext.DefaultSchema + \".\" + tableName", lifecycle, StringComparison.Ordinal);
        Assert.DoesNotContain("EnsureCreatedAsync", lifecycle, StringComparison.Ordinal);
        Assert.DoesNotContain("SataxisSchemaBaselineRepair.InspectAsync", lifecycle, StringComparison.Ordinal);
        Assert.Contains("$modeArg = if ([string]$cfg.DatabaseMode -eq 'RecreateDatabase') { 'clean' } else { 'preserve' }", installer, StringComparison.Ordinal);
        Assert.Contains("@('--mode', $modeArg, '--seed-catalog')", installer, StringComparison.Ordinal);
        Assert.DoesNotContain("$databaseExistsForLifecycle", installer, StringComparison.Ordinal);
        Assert.Contains("'clean'", installer, StringComparison.Ordinal);
        Assert.Contains("t.name = N'SysUser'", installer, StringComparison.Ordinal);
        Assert.DoesNotContain("sataxis.SysUsers", installer, StringComparison.OrdinalIgnoreCase);
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, "frontend", "src"))
                && Directory.Exists(Path.Combine(directory.FullName, "backend", "src"))
                && File.Exists(Path.Combine(
                    directory.FullName,
                    "installer",
                    "internal",
                    "Invoke-SATAxisEnterpriseInstall.ps1")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("No se pudo localizar una raíz SATAxis completa con backend, frontend e instalador de fábrica.");
    }

    private static string DefinitionBetween(
        string content,
        string startMarker,
        string nextMarker
    )
    {
        var start = content.IndexOf(startMarker, StringComparison.Ordinal);
        Assert.True(start >= 0, $"No se encontró {startMarker}.");
        var end = content.IndexOf(nextMarker, start + startMarker.Length, StringComparison.Ordinal);
        Assert.True(end > start, $"No se encontró el final de {startMarker}.");
        return content[start..end];
    }

    private static void AssertSourceModel<TSource, TAssignment>(
        SataxisDbContext db,
        string assignmentIdProperty
    )
        where TSource : class
        where TAssignment : class
    {
        var source = Assert.IsAssignableFrom<Microsoft.EntityFrameworkCore.Metadata.IEntityType>(
            db.Model.FindEntityType(typeof(TSource)));
        var foreignKey = Assert.Single(source.GetForeignKeys(), key => key.PrincipalEntityType.ClrType == typeof(TAssignment));
        Assert.Equal(DeleteBehavior.NoAction, foreignKey.DeleteBehavior);
        Assert.Equal(assignmentIdProperty, Assert.Single(foreignKey.Properties).Name);
        var openPeriodIndex = Assert.Single(source.GetIndexes(), index =>
            index.IsUnique
            && index.Properties.Select(property => property.Name).SequenceEqual(new[]
            {
                assignmentIdProperty,
                "SourceCategory",
                "SourceType",
                "SourceReference",
                "SourceRouteKey"
            }));
        Assert.Equal("[IsDeleted] = 0 AND [ClosedAt] IS NULL", openPeriodIndex.GetFilter());
    }

    private static void AssertOptionalNoActionForeignKey<TDependent, TPrincipal>(
        SataxisDbContext db,
        string foreignKeyProperty
    )
        where TDependent : class
        where TPrincipal : class
    {
        var dependent = Assert.IsAssignableFrom<Microsoft.EntityFrameworkCore.Metadata.IEntityType>(
            db.Model.FindEntityType(typeof(TDependent)));
        var foreignKey = Assert.Single(
            dependent.GetForeignKeys(),
            key => key.PrincipalEntityType.ClrType == typeof(TPrincipal)
                && key.Properties.Select(property => property.Name)
                    .SequenceEqual(new[] { foreignKeyProperty }));
        Assert.False(foreignKey.IsRequired);
        Assert.Equal(DeleteBehavior.NoAction, foreignKey.DeleteBehavior);
        Assert.Equal(foreignKeyProperty, Assert.Single(foreignKey.Properties).Name);

        var index = Assert.Single(
            dependent.GetIndexes(),
            candidate => candidate.Properties.Select(property => property.Name).SequenceEqual(new[] { foreignKeyProperty }));
        Assert.False(index.IsUnique);
        Assert.Null(index.GetFilter());
    }

    private static void AssertMatrixImportEvidenceForeignKey<TDependent, TPrincipal>(
        SataxisDbContext db,
        string foreignKeyProperty,
        bool isRequired,
        string constraintName,
        bool isUnique = false
    )
        where TDependent : class
        where TPrincipal : class
    {
        var dependent = Assert.IsAssignableFrom<Microsoft.EntityFrameworkCore.Metadata.IEntityType>(
            db.Model.FindEntityType(typeof(TDependent)));
        var foreignKey = Assert.Single(
            dependent.GetForeignKeys(),
            key => key.PrincipalEntityType.ClrType == typeof(TPrincipal)
                && Assert.Single(key.Properties).Name == foreignKeyProperty);
        Assert.Equal(isRequired, foreignKey.IsRequired);
        Assert.Equal(isUnique, foreignKey.IsUnique);
        Assert.Equal(DeleteBehavior.NoAction, foreignKey.DeleteBehavior);
        Assert.Equal(constraintName, foreignKey.GetConstraintName());

        var index = Assert.Single(
            dependent.GetIndexes(),
            candidate => candidate.Properties.First().Name == foreignKeyProperty);
        Assert.Equal(isUnique, index.IsUnique);
        Assert.Null(index.GetFilter());
    }

    private static void AssertMatrixImportBatchForeignKey<TDependent>(SataxisDbContext db)
        where TDependent : class
    {
        var dependent = Assert.IsAssignableFrom<Microsoft.EntityFrameworkCore.Metadata.IEntityType>(
            db.Model.FindEntityType(typeof(TDependent)));
        var foreignKey = Assert.Single(
            dependent.GetForeignKeys(),
            key => key.PrincipalEntityType.ClrType == typeof(MatrixImportBatch)
                && key.Properties.Select(property => property.Name).SequenceEqual(new[] { "BatchId" }));
        Assert.True(foreignKey.IsRequired);
        Assert.False(foreignKey.IsUnique);
        Assert.Equal(DeleteBehavior.NoAction, foreignKey.DeleteBehavior);
        Assert.Equal($"FK_{typeof(TDependent).Name}_MatrixImportBatch_BatchId", foreignKey.GetConstraintName());
    }

    private static void AssertRequiredNoActionForeignKeyPair<TDependent>(
        SataxisDbContext db,
        string firstProperty,
        Type firstPrincipal,
        string secondProperty,
        Type secondPrincipal,
        string? pairFilter = null
    )
        where TDependent : class
    {
        var dependent = Assert.IsAssignableFrom<Microsoft.EntityFrameworkCore.Metadata.IEntityType>(
            db.Model.FindEntityType(typeof(TDependent)));

        foreach (var (property, principal) in new[]
                 {
                     (firstProperty, firstPrincipal),
                     (secondProperty, secondPrincipal)
                 })
        {
            var foreignKey = Assert.Single(
                dependent.GetForeignKeys(),
                key => key.PrincipalEntityType.ClrType == principal
                    && Assert.Single(key.Properties).Name == property);
            Assert.True(foreignKey.IsRequired);
            Assert.Equal(DeleteBehavior.NoAction, foreignKey.DeleteBehavior);
        }

        var pairIndex = Assert.Single(
            dependent.GetIndexes(),
            index => index.Properties.Select(property => property.Name).SequenceEqual(new[] { firstProperty, secondProperty }));
        Assert.True(pairIndex.IsUnique);
        Assert.Equal(pairFilter, pairIndex.GetFilter());

        if (pairFilter is not null)
        {
            var firstIndex = Assert.Single(
                dependent.GetIndexes(),
                index => index.Properties.Select(property => property.Name).SequenceEqual(new[] { firstProperty }));
            Assert.False(firstIndex.IsUnique);
            Assert.Null(firstIndex.GetFilter());
        }

        var secondIndex = Assert.Single(
            dependent.GetIndexes(),
            index => index.Properties.Select(property => property.Name).SequenceEqual(new[] { secondProperty }));
        Assert.False(secondIndex.IsUnique);
        Assert.Null(secondIndex.GetFilter());
    }
}
