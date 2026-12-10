using System.Reflection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Api.Controllers;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Matrices;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed class MatrixTemplateLifecycleTests
{
    [Fact]
    [Trait("Category", "LegacyFrontendSourceInspection")]
    public void TemplateAndFieldsUseTheExpectedNoActionForeignKeysAndFilteredNaturalKeys()
    {
        using var db = CreateDbContext();
        var template = db.Model.FindEntityType(typeof(MatrixTemplate))!;
        var field = db.Model.FindEntityType(typeof(MatrixTemplateField))!;

        foreach (var removedProperty in new[] { "IsDefault", "Status" })
        {
            Assert.Null(template.FindProperty(removedProperty));
            Assert.Null(typeof(MatrixTemplateResponse).GetProperty(removedProperty));
            Assert.Null(typeof(SaveMatrixTemplateRequest).GetProperty(removedProperty));
        }
        foreach (var removedProperty in RemovedFieldProperties)
        {
            Assert.Null(field.FindProperty(removedProperty));
            Assert.Null(typeof(MatrixTemplateFieldResponse).GetProperty(removedProperty));
            Assert.Null(typeof(SaveMatrixTemplateFieldRequest).GetProperty(removedProperty));
        }

        AssertForeignKey<BusinessApplication>(
            template,
            nameof(MatrixTemplate.BusinessApplicationId),
            isRequired: false,
            "FK_MatrixTemplate_BusinessApplication_BusinessApplicationId");
        AssertForeignKey<TechnicalPlatform>(
            template,
            nameof(MatrixTemplate.TechnicalPlatformId),
            isRequired: false,
            "FK_MatrixTemplate_TechnicalPlatform_TechnicalPlatformId");
        AssertForeignKey<MatrixTemplate>(
            field,
            nameof(MatrixTemplateField.MatrixTemplateId),
            isRequired: true,
            "FK_MatrixTemplateField_MatrixTemplate_MatrixTemplateId");

        Assert.Contains(template.GetIndexes(), index =>
            index.Properties.Select(property => property.Name)
                .SequenceEqual(new[] { nameof(MatrixTemplate.BusinessApplicationId) })
            && !index.IsUnique
            && string.IsNullOrWhiteSpace(index.GetFilter()));
        Assert.Contains(template.GetIndexes(), index =>
            index.Properties.Select(property => property.Name)
                .SequenceEqual(new[] { nameof(MatrixTemplate.TechnicalPlatformId) })
            && !index.IsUnique
            && string.IsNullOrWhiteSpace(index.GetFilter()));

        var codeIndex = Assert.Single(template.GetIndexes(), index =>
            index.Properties.Select(property => property.Name)
                .SequenceEqual(new[] { nameof(MatrixTemplate.Code) }));
        Assert.True(codeIndex.IsUnique);
        Assert.Equal("[IsDeleted] = 0", codeIndex.GetFilter());

        var fieldNaturalKey = Assert.Single(field.GetIndexes(), index =>
            index.Properties.Select(property => property.Name)
                .SequenceEqual(new[] { nameof(MatrixTemplateField.MatrixTemplateId), nameof(MatrixTemplateField.InternalName) }));
        Assert.True(fieldNaturalKey.IsUnique);
        Assert.Equal("[IsDeleted] = 0", fieldNaturalKey.GetFilter());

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
                     "FK_MatrixTemplate_BusinessApplication_BusinessApplicationId",
                     "FK_MatrixTemplate_TechnicalPlatform_TechnicalPlatformId",
                     "FK_MatrixTemplateField_MatrixTemplate_MatrixTemplateId",
                     "IX_MatrixTemplate_BusinessApplicationId",
                     "IX_MatrixTemplate_TechnicalPlatformId",
                     "IX_MatrixTemplateField_MatrixTemplateId_InternalName"
                 })
        {
            Assert.Contains($"name: \"{expectedName}\"", migration, StringComparison.Ordinal);
        }
        Assert.DoesNotContain("RequiresApprovalOnChange", migration, StringComparison.Ordinal);

        var templateTable = DefinitionBetween(migration, "name: \"MatrixTemplate\"", "migrationBuilder.CreateTable(");
        Assert.DoesNotContain("IsDefault = table.Column", templateTable, StringComparison.Ordinal);
        Assert.DoesNotContain("Status = table.Column", templateTable, StringComparison.Ordinal);
        var fieldTable = DefinitionBetween(migration, "name: \"MatrixTemplateField\"", "migrationBuilder.CreateTable(");
        foreach (var removedProperty in RemovedFieldProperties)
            Assert.DoesNotContain($"{removedProperty} = table.Column", fieldTable, StringComparison.Ordinal);

        foreach (var modelArtifactPath in new[]
                 {
                     Path.Combine(root, "backend", "src", "SATAxis.Infrastructure", "Migrations", "20260731003703_SchemaChange001.Designer.cs"),
                     Path.Combine(root, "backend", "src", "SATAxis.Infrastructure", "Migrations", "SataxisDbContextModelSnapshot.cs")
                 })
        {
            var modelArtifact = File.ReadAllText(modelArtifactPath);
            var templateEntity = DefinitionBetween(
                modelArtifact,
                "modelBuilder.Entity(\"SATAxis.Domain.Entities.MatrixTemplate\"",
                "modelBuilder.Entity(");
            Assert.DoesNotContain("b.Property<bool>(\"IsDefault\")", templateEntity, StringComparison.Ordinal);
            Assert.DoesNotContain("b.Property<string>(\"Status\")", templateEntity, StringComparison.Ordinal);
            var fieldEntity = DefinitionBetween(
                modelArtifact,
                "modelBuilder.Entity(\"SATAxis.Domain.Entities.MatrixTemplateField\"",
                "modelBuilder.Entity(");
            foreach (var removedProperty in RemovedFieldProperties)
                Assert.DoesNotContain($"\"{removedProperty}\"", fieldEntity, StringComparison.Ordinal);
        }

        var resourceConfigs = File.ReadAllText(Path.Combine(root, "frontend", "src", "features", "admin", "resourceConfigs.ts"));
        var templateResource = DefinitionBetween(resourceConfigs, "resource: 'matrixtemplates'", "resource: 'technicalconnections'");
        Assert.DoesNotContain("isDefault", templateResource, StringComparison.Ordinal);
        Assert.DoesNotContain("status", templateResource, StringComparison.Ordinal);
        Assert.DoesNotContain("technicalPlatformLookup, required: true", templateResource, StringComparison.Ordinal);
        Assert.True(
            migration.LastIndexOf("name: \"MatrixTemplateField\"", StringComparison.Ordinal)
            < migration.LastIndexOf("name: \"MatrixTemplate\"", StringComparison.Ordinal),
            "El Down debe retirar los campos antes que su Plantilla principal.");
    }

    [Fact]
    public void FieldHasNoIndependentDeleteGovernanceAndNoLocalApprovalFlag()
    {
        Assert.Null(typeof(MatrixTemplateField).GetProperty("RequiresApprovalOnChange"));
        Assert.Null(typeof(MatrixTemplateFieldResponse).GetProperty("RequiresApprovalOnChange"));
        Assert.Null(typeof(SaveMatrixTemplateFieldRequest).GetProperty("RequiresApprovalOnChange"));
        Assert.Null(ModelActionExecutionPolicies.Find(nameof(MatrixTemplateField), ExecutionOperationTypes.Delete));

        var controllerMethods = typeof(MatrixTemplatesController)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
        Assert.DoesNotContain(controllerMethods, method => method.GetCustomAttributes<HttpDeleteAttribute>()
            .Any(attribute => (attribute.Template ?? string.Empty).Contains("fields", StringComparison.OrdinalIgnoreCase)));
        Assert.DoesNotContain(controllerMethods, method => method.GetCustomAttributes<HttpPutAttribute>()
            .Any(attribute => (attribute.Template ?? string.Empty).Contains("fields", StringComparison.OrdinalIgnoreCase)));

        var policy = ModelActionExecutionPolicies.Find(
            ModelActionExecutionPolicies.MatrixTemplateEntityType,
            ExecutionOperationTypes.Delete);
        Assert.NotNull(policy);
        Assert.Equal(ActionExecutionModes.Governed, policy!.Mode);
        Assert.Equal(0, policy.RequiredApprovalCount);
        Assert.Equal(ActionExecutionModes.All, policy.AllowedModes);
    }

    [Fact]
    public async Task GovernedDeleteKeepsTemplateEffectiveUntilExecutionAndSoftDeletesItsFields()
    {
        await using var db = CreateDbContext();
        var template = CreateTemplate("TEMPLATE_GOVERNED");
        db.MatrixTemplates.Add(template);
        await db.SaveChangesAsync();
        db.MatrixTemplateFields.AddRange(
            CreateField(template.Id, "username", 1),
            CreateField(template.Id, "role", 2));
        await db.SaveChangesAsync();

        var service = CreateService(db);
        const string reason = "Retirar plantilla obsoleta";
        var requested = await service.DeleteTemplateAsync(template.PublicId, operationReason: reason);

        Assert.Equal(UseCaseHttpStatus.Created, requested.Status);
        Assert.False((await db.MatrixTemplates.IgnoreQueryFilters().SingleAsync(x => x.Id == template.Id)).IsDeleted);
        Assert.All(await db.MatrixTemplateFields.IgnoreQueryFilters().Where(x => x.MatrixTemplateId == template.Id).ToListAsync(), x => Assert.False(x.IsDeleted));

        await service.DecorateTemplateDeletionStateAsync(new[] { template });
        Assert.True(template.DeletionPending);
        Assert.NotNull(template.DeletionTaskId);
        Assert.Equal(UseCaseHttpStatus.Conflict, (await service.ValidateTemplateMutationAsync(template.PublicId))!.Status);

        var task = await db.ExecutionQueueItems.IgnoreQueryFilters()
            .SingleAsync(x => x.EntityType == ModelActionExecutionPolicies.MatrixTemplateEntityType);
        using (var payload = System.Text.Json.JsonDocument.Parse(task.PayloadJson))
            Assert.Equal(reason, payload.RootElement.GetProperty("reason").GetString());
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        var applied = await service.ApplyDeleteTemplateByInternalIdAsync(template.Id, task.Id);
        Assert.Equal(UseCaseHttpStatus.Ok, applied.Status);
        db.ChangeTracker.Clear();

        var deletedTemplate = await db.MatrixTemplates.IgnoreQueryFilters().SingleAsync(x => x.Id == template.Id);
        var deletedFields = await db.MatrixTemplateFields.IgnoreQueryFilters()
            .Where(x => x.MatrixTemplateId == template.Id)
            .OrderBy(x => x.SortOrder)
            .ToListAsync();
        Assert.True(deletedTemplate.IsDeleted);
        Assert.Equal(2, deletedFields.Count);
        Assert.All(deletedFields, field =>
        {
            Assert.True(field.IsDeleted);
            Assert.Equal(template.Id, field.MatrixTemplateId);
        });
        Assert.Equal(reason, (await db.AuditLogs.Where(x => x.Action == "Delete").OrderByDescending(x => x.Id).FirstAsync()).Justification);
    }

    [Fact]
    public async Task OpenImportBlocksDeleteButTerminalHistoryRemainsAfterDeletion()
    {
        await using var db = CreateDbContext();
        var matrixGroup = new MatrixGroup
        {
            Code = "PRUEBAS",
            Name = "Pruebas",
            Description = "Grupo de prueba"
        };
        db.MatrixGroups.Add(matrixGroup);
        await db.SaveChangesAsync();
        var matrix = new SecurityMatrix
        {
            MatrixGroupId = matrixGroup.Id,
            Code = "MATRIX_TEMPLATE_HISTORY",
            Name = "Matriz histórica",
            Status = "Active"
        };
        var template = CreateTemplate("TEMPLATE_HISTORY");
        db.AddRange(matrix, template);
        await db.SaveChangesAsync();
        var batch = new MatrixImportBatch
        {
            ImportNumber = "IMP-TEMPLATE-001",
            MatrixGroupId = matrixGroup.Id,
            MatrixId = matrix.Id,
            TemplateId = template.Id,
            FileName = "matrix.csv",
            Status = MatrixImportStatuses.Uploaded
        };
        db.MatrixImportBatches.Add(batch);
        await db.SaveChangesAsync();

        var service = CreateService(db);
        var blocked = await service.DeleteTemplateAsync(template.PublicId);
        Assert.Equal(UseCaseHttpStatus.Conflict, blocked.Status);
        Assert.Empty(await db.ExecutionQueueItems.IgnoreQueryFilters()
            .Where(x => x.EntityType == ModelActionExecutionPolicies.MatrixTemplateEntityType)
            .ToListAsync());

        batch.Status = MatrixImportStatuses.Committed;
        batch.CommittedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        var requested = await service.DeleteTemplateAsync(template.PublicId);
        Assert.Equal(UseCaseHttpStatus.Created, requested.Status);
        var task = await db.ExecutionQueueItems.IgnoreQueryFilters()
            .SingleAsync(x => x.EntityType == ModelActionExecutionPolicies.MatrixTemplateEntityType);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await service.ApplyDeleteTemplateByInternalIdAsync(template.Id, task.Id)).Status);
        db.ChangeTracker.Clear();

        var preservedBatch = await db.MatrixImportBatches.IgnoreQueryFilters().SingleAsync(x => x.Id == batch.Id);
        Assert.False(preservedBatch.IsDeleted);
        Assert.Equal(MatrixImportStatuses.Committed, preservedBatch.Status);
        Assert.Equal(template.Id, preservedBatch.TemplateId);
    }

    private static MatrixTemplateApplicationService CreateService(SataxisDbContext db)
    {
        return new(
            db,
            new MatrixPublicBoundaryService(db),
            new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService()),
            new SATAxis.Infrastructure.Services.AuditWriter(db, new TestCurrentSysUserService(), Microsoft.Extensions.Logging.Abstractions.NullLogger<SATAxis.Infrastructure.Services.AuditWriter>.Instance));
    }

    private static MatrixTemplate CreateTemplate(string code)
    {
        return new()
        {
            Code = code, RowVersion = new byte[8],
            Name = code,
            Description = "Plantilla de prueba",
            MatrixType = "ByUser"
        };
    }

    private static MatrixTemplateField CreateField(
        long templateId,
        string internalName,
        int sortOrder
    )
    {
        return new()
        {
            MatrixTemplateId = templateId,
            InternalName = internalName,
            DisplayName = internalName,
            FieldType = "Text",
            SortOrder = sortOrder
        };
    }

    private static void AssertForeignKey<TPrincipal>(
        Microsoft.EntityFrameworkCore.Metadata.IEntityType dependent,
        string propertyName,
        bool isRequired,
        string constraintName
    )
    {
        var foreignKey = Assert.Single(dependent.GetForeignKeys(), key =>
            key.PrincipalEntityType.ClrType == typeof(TPrincipal)
            && key.Properties.Single().Name == propertyName);
        Assert.Equal(isRequired, foreignKey.IsRequired);
        Assert.Equal(DeleteBehavior.NoAction, foreignKey.DeleteBehavior);
        Assert.Equal(constraintName, foreignKey.GetConstraintName());
    }

    private static SataxisDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase($"matrix-template-lifecycle-{Guid.NewGuid():N}")
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new SataxisDbContext(options, new TestCurrentSysUserService());
    }

    private static string FindRepositoryRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (Directory.Exists(Path.Combine(current.FullName, "backend"))
                && Directory.Exists(Path.Combine(current.FullName, "frontend"))) return current.FullName;
            current = current.Parent;
        }
        throw new DirectoryNotFoundException("No se encontró la raíz del repositorio.");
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

    private static readonly string[] RemovedFieldProperties =
    {
        "MaxLength",
        "DefaultValue",
        "ValidationRule",
        "CatalogReference",
        "AllowsNull",
        "ParticipatesInComparison",
        "ParticipatesInReconciliation",
        "ParticipatesInReports",
        "IsEditable",
        "IsVisible",
        "IsSensitive"
    };

    private sealed class TestCurrentSysUserService : ICurrentSysUserService
    {
        public Guid? SysUserPublicId { get; } = Guid.NewGuid();
        public string Username => "prueba-plantillas-matrix";
        public IReadOnlyList<string> Roles => new[] { "SUPER_ADMIN" };
        public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba automatizada";
        public string CorrelationId => "matrix-template-lifecycle-test";
        public string RequestPath => "/tests/matrix-template-lifecycle";
        public string HttpMethod => "DELETE";
    }
}
