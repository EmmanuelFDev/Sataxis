using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Certification;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;
using System.Security.Cryptography;
using System.Text;

namespace SATAxis.Application.Tests;

public sealed class CertificationItemLifecycleTests
{
    [Fact]
    public void MigrationSnapshotMatchesRuntimeModel()
    {
        using var db = CreateSqlServerDbContext();
        var snapshotType = typeof(SataxisDbContext).Assembly.GetType(
            "SATAxis.Infrastructure.Migrations.SataxisDbContextModelSnapshot",
            throwOnError: true)!;
        var snapshot = (ModelSnapshot)Activator.CreateInstance(snapshotType, nonPublic: true)!;
        var snapshotModel = db.GetService<IModelRuntimeInitializer>().Initialize(snapshot.Model, designTime: true);
        var runtimeModel = db.GetService<Microsoft.EntityFrameworkCore.Metadata.IDesignTimeModel>().Model;
        var differences = db.GetService<IMigrationsModelDiffer>().GetDifferences(
            snapshotModel.GetRelationalModel(),
            runtimeModel.GetRelationalModel());

        Assert.True(
            differences.Count == 0,
            string.Join(Environment.NewLine, differences.Select(DescribeMigrationOperation)));
    }

    [Theory]
    [InlineData(typeof(AccessGovernancePolicy))]
    [InlineData(typeof(ActionGovernancePolicy))]
    public void InitialMigrationApprovalConstraintsMatchRuntimeModel(Type policyType)
    {
        using var db = CreateSqlServerDbContext();
        var runtimeModel = db.GetService<Microsoft.EntityFrameworkCore.Metadata.IDesignTimeModel>().Model;
        var entity = runtimeModel.FindEntityType(policyType)!;
        var tableName = entity.GetTableName()!;
        var constraintName = $"CK_{tableName}_RequiredApprovalCount";
        var expected = Assert.Single(entity.GetCheckConstraints(), constraint => constraint.Name == constraintName);

        var migration = new SATAxis.Infrastructure.Migrations.SchemaChange001();
        var targetModel = db.GetService<IModelRuntimeInitializer>().Initialize(migration.TargetModel, designTime: true);
        var targetEntity = targetModel.FindEntityType(policyType)!;
        Assert.Equal(expected.Sql, Assert.Single(targetEntity.GetCheckConstraints(), constraint => constraint.Name == constraintName).Sql);

        var createTable = Assert.Single(migration.UpOperations.OfType<CreateTableOperation>(), table => table.Name == tableName);
        Assert.Equal(expected.Sql, Assert.Single(createTable.CheckConstraints, constraint => constraint.Name == constraintName).Sql);
    }

    [Fact]
    public void ItemAndAnnotationAreImmutableHistoryWithNoActionForeignKeys()
    {
        using var db = CreateDbContext();
        var item = db.Model.FindEntityType(typeof(CertificationItem))!;
        var annotation = db.Model.FindEntityType(typeof(CertificationItemAnnotation))!;
        var deviation = db.Model.FindEntityType(typeof(AccessDeviation))!;

        Assert.Null(item.FindProperty("AccessDeviationId"));
        Assert.False(item.FindProperty(nameof(CertificationItem.CertificationCampaignRunId))!.IsNullable);
        AssertForeignKey(
            item,
            typeof(CertificationCampaign),
            new[] { nameof(CertificationItem.CertificationCampaignId) },
            required: true);
        var runForeignKey = AssertForeignKey(
            item,
            typeof(CertificationCampaignRun),
            new[]
            {
                nameof(CertificationItem.CertificationCampaignRunId),
                nameof(CertificationItem.CertificationCampaignId)
            },
            required: true);
        Assert.Equal(
            new[]
            {
                nameof(CertificationCampaignRun.Id),
                nameof(CertificationCampaignRun.CertificationCampaignId)
            },
            runForeignKey.PrincipalKey.Properties.Select(property => property.Name));

        AssertForeignKey(item, typeof(Person), new[] { nameof(CertificationItem.PersonId) }, required: false);
        AssertForeignKey(item, typeof(Account), new[] { nameof(CertificationItem.AccountId) }, required: false);
        AssertForeignKey(item, typeof(TechnicalPlatform), new[] { nameof(CertificationItem.TechnicalPlatformId) }, required: false);
        AssertForeignKey(item, typeof(BusinessApplication), new[] { nameof(CertificationItem.BusinessApplicationId) }, required: false);
        AssertForeignKey(item, typeof(TechnicalRole), new[] { nameof(CertificationItem.TechnicalRoleId) }, required: false);
        AssertForeignKey(item, typeof(TechnicalPermission), new[] { nameof(CertificationItem.TechnicalPermissionId) }, required: false);

        AssertIndex(item, new[] { nameof(CertificationItem.CertificationCampaignId) });
        AssertIndex(item, new[] { nameof(CertificationItem.AccountId) });
        AssertIndex(item, new[] { nameof(CertificationItem.TechnicalPlatformId) });
        AssertIndex(item, new[] { nameof(CertificationItem.BusinessApplicationId) });
        AssertIndex(item, new[] { nameof(CertificationItem.TechnicalRoleId) });
        AssertIndex(item, new[] { nameof(CertificationItem.TechnicalPermissionId) });
        AssertIndex(
            item,
            new[] { nameof(CertificationItem.CertificationCampaignRunId), nameof(CertificationItem.CertificationCampaignId) });
        AssertIndex(
            item,
            new[] { nameof(CertificationItem.CertificationCampaignRunId), nameof(CertificationItem.SequenceNumber) },
            unique: true);
        AssertIndex(
            item,
            new[] { nameof(CertificationItem.CertificationCampaignRunId), nameof(CertificationItem.CanonicalAccessKey) },
            unique: true);

        AssertForeignKey(
            annotation,
            typeof(CertificationItem),
            new[] { nameof(CertificationItemAnnotation.CertificationItemId) },
            required: true);
        AssertIndex(
            annotation,
            new[] { nameof(CertificationItemAnnotation.CertificationItemId), nameof(CertificationItemAnnotation.AnnotationNumber) },
            unique: true);
        AssertIndex(
            annotation,
            new[] { nameof(CertificationItemAnnotation.CertificationItemId), nameof(CertificationItemAnnotation.CreatedAt) });

        var deviationForeignKey = AssertForeignKey(
            deviation,
            typeof(CertificationItem),
            new[] { nameof(AccessDeviation.CertificationItemId) },
            required: false);
        Assert.True(deviationForeignKey.IsUnique);
        Assert.Equal("FK_AccessDeviation_CertificationItem", deviationForeignKey.GetConstraintName());
        var deviationIndex = Assert.Single(deviation.GetIndexes(), candidate =>
            candidate.Properties.Select(property => property.Name)
                .SequenceEqual(new[] { nameof(AccessDeviation.CertificationItemId) }));
        Assert.True(deviationIndex.IsUnique);
        Assert.Equal("[CertificationItemId] IS NOT NULL", deviationIndex.GetFilter());

        Assert.Null(ModelActionExecutionPolicies.Find(nameof(CertificationItem), ExecutionOperationTypes.Delete));
        Assert.Null(ModelActionExecutionPolicies.Find(nameof(CertificationItemAnnotation), ExecutionOperationTypes.Delete));
    }

    [Fact]
    public void EventAndEvidencePackageAreImmutableHistoryWithConsistentNoActionForeignKeys()
    {
        using var db = CreateDbContext();
        var campaignEvent = db.Model.FindEntityType(typeof(CertificationCampaignEvent))!;
        var package = db.Model.FindEntityType(typeof(CertificationEvidencePackage))!;
        var packageItem = db.Model.FindEntityType(typeof(CertificationEvidencePackageItem))!;

        AssertForeignKey(
            campaignEvent,
            typeof(CertificationCampaign),
            new[] { nameof(CertificationCampaignEvent.CertificationCampaignId) },
            required: true);
        var eventRunForeignKey = AssertForeignKey(
            campaignEvent,
            typeof(CertificationCampaignRun),
            new[]
            {
                nameof(CertificationCampaignEvent.CertificationCampaignRunId),
                nameof(CertificationCampaignEvent.CertificationCampaignId)
            },
            required: false);
        Assert.Equal(
            new[]
            {
                nameof(CertificationCampaignRun.Id),
                nameof(CertificationCampaignRun.CertificationCampaignId)
            },
            eventRunForeignKey.PrincipalKey.Properties.Select(property => property.Name));
        AssertIndex(
            campaignEvent,
            new[]
            {
                nameof(CertificationCampaignEvent.CertificationCampaignRunId),
                nameof(CertificationCampaignEvent.CertificationCampaignId)
            });

        AssertForeignKey(
            package,
            typeof(CertificationCampaignRun),
            new[] { nameof(CertificationEvidencePackage.CertificationCampaignRunId) },
            required: true);
        AssertIndex(package, new[] { nameof(CertificationEvidencePackage.CertificationCampaignRunId) });

        AssertForeignKey(
            packageItem,
            typeof(CertificationEvidencePackage),
            new[] { nameof(CertificationEvidencePackageItem.CertificationEvidencePackageId) },
            required: true);
        AssertIndex(packageItem, new[] { nameof(CertificationEvidencePackageItem.CertificationEvidencePackageId) });

        Assert.Null(ModelActionExecutionPolicies.Find(nameof(CertificationCampaignEvent), ExecutionOperationTypes.Delete));
        Assert.Null(ModelActionExecutionPolicies.Find(nameof(CertificationEvidencePackage), ExecutionOperationTypes.Delete));
        Assert.Null(ModelActionExecutionPolicies.Find(nameof(CertificationEvidencePackageItem), ExecutionOperationTypes.Delete));
    }

    [Fact]
    public async Task PublicEvidenceGenerationSealsPackageTogetherWithItsItem()
    {
        await using var db = CreateDbContext();
        var campaign = new CertificationCampaign
        {
            Code = "CRT-EVIDENCE",
            Name = "Campaña de evidencia",
            Type = "ByManager",
            ScopeJson = "{}",
            Status = CertificationCampaignStatuses.Completed,
            Schedule = "Completed"
        };
        db.CertificationCampaigns.Add(campaign);
        await db.SaveChangesAsync();

        var run = new CertificationCampaignRun
        {
            CertificationCampaignId = campaign.Id,
            RunNumber = "RUN-EVIDENCE",
            Status = CertificationCampaignRunStatuses.Verified,
            TriggerSource = "Test",
            StartedAt = DateTimeOffset.UtcNow,
            FinishedAt = DateTimeOffset.UtcNow
        };
        db.CertificationCampaignRuns.Add(run);
        await db.SaveChangesAsync();

        var service = new CertificationEvidencePackageService(db, new NullAuditWriter());
        var result = await service.GenerateAsync(new CertificationEvidencePackageRequest(campaign.PublicId));

        db.ChangeTracker.Clear();
        var package = await db.CertificationEvidencePackages.SingleAsync(x => x.PublicId == result.PackageId);
        var packageItem = await db.CertificationEvidencePackageItems.SingleAsync();
        Assert.Equal("Sealed", package.Status);
        Assert.Equal(package.Id, packageItem.CertificationEvidencePackageId);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(packageItem.EvidenceJson))).ToLowerInvariant(),
            packageItem.ContentHash);
        var manifest = $"{packageItem.EvidenceType}|{packageItem.SourceEntityId}|{packageItem.ContentHash}";
        Assert.Equal(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(manifest))).ToLowerInvariant(),
            package.IntegrityHash);
        Assert.Equal(1, result.ItemCount);
    }

    [Fact]
    public async Task PublicItemKeepsResolvingLogicallyDeletedHistoricalReferences()
    {
        await using var db = CreateDbContext();
        var campaign = new CertificationCampaign
        {
            Code = "CRT-ITEM-HISTORY",
            Name = "Campaña de ítem histórico",
            Type = "ByManager",
            ScopeJson = "{}",
            Status = CertificationCampaignStatuses.Completed,
            Schedule = "Completed"
        };
        var person = new Person
        {
            EmployeeNumber = "CERT-ITEM-001",
            FirstName = "Persona",
            LastName = "Histórica"
        };
        var platform = new TechnicalPlatform { Code = "PLAT-HIST", Name = "Plataforma histórica" };
        var application = new BusinessApplication { Code = "APP-HIST", Name = "Aplicación histórica" };
        db.AddRange(campaign, person, platform, application);
        await db.SaveChangesAsync();

        var account = new Account
        {
            PersonId = person.Id,
            TechnicalPlatformId = platform.Id,
            Username = "persona.historica",
            NormalizedUsername = "PERSONA.HISTORICA"
        };
        var role = new TechnicalRole
        {
            Code = "ROLE-HIST",
            Name = "Rol histórico",
            BusinessApplicationId = application.Id,
            ConnectorId = 1
        };
        var permission = new TechnicalPermission
        {
            Code = "PERM-HIST",
            Name = "Permiso histórico",
            BusinessApplicationId = application.Id,
            ConnectorId = 1,
            TechnicalAccessResourceId = 1,
            Action = "Read"
        };
        db.AddRange(account, role, permission);
        await db.SaveChangesAsync();

        var run = new CertificationCampaignRun
        {
            CertificationCampaignId = campaign.Id,
            RunNumber = "RUN-ITEM-HISTORY",
            Status = CertificationCampaignRunStatuses.Verified,
            TriggerSource = "Test",
            StartedAt = DateTimeOffset.UtcNow,
            FinishedAt = DateTimeOffset.UtcNow
        };
        db.CertificationCampaignRuns.Add(run);
        await db.SaveChangesAsync();

        var certificationItem = new CertificationItem
        {
            CertificationCampaignId = campaign.Id,
            CertificationCampaignRunId = run.Id,
            SequenceNumber = 1,
            PersonId = person.Id,
            AccountId = account.Id,
            TechnicalPlatformId = platform.Id,
            BusinessApplicationId = application.Id,
            TechnicalRoleId = role.Id,
            TechnicalPermissionId = permission.Id,
            AccessKind = CertificationAccessKinds.TechnicalPermission,
            CanonicalAccessKey = "HISTORY|PERMISSION|1",
            AccessCode = "PERM-HIST",
            AccessDisplayName = "Permiso histórico",
            AccessComparisonResult = CertificationAccessComparisonResults.Compliant
        };
        db.CertificationItems.Add(certificationItem);
        await db.SaveChangesAsync();

        var deviation = new AccessDeviation
        {
            DeviationNumber = "DEV-ITEM-HISTORY",
            CertificationCampaignId = campaign.Id,
            CertificationItemId = certificationItem.Id,
            DeviationType = AccessDeviationTypes.MatrixMismatch,
            Status = AccessDeviationStatuses.Open,
            Description = "Desvío histórico asociado al ítem."
        };
        db.AccessDeviations.Add(deviation);
        await db.SaveChangesAsync();

        person.IsDeleted = true;
        account.IsDeleted = true;
        platform.IsDeleted = true;
        application.IsDeleted = true;
        role.IsDeleted = true;
        permission.IsDeleted = true;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        Assert.Empty(await db.Persons.ToListAsync());
        Assert.Empty(await db.Accounts.ToListAsync());
        Assert.Empty(await db.TechnicalPlatforms.ToListAsync());
        Assert.Empty(await db.BusinessApplications.ToListAsync());
        Assert.Empty(await db.TechnicalRoles.ToListAsync());
        Assert.Empty(await db.TechnicalPermissions.ToListAsync());

        var service = new CertificationService(db, new NullAuditWriter(), await db.CreateAdministratorAsync());
        var projected = await service.GetPublicItemAsync(certificationItem.PublicId);

        Assert.NotNull(projected);
        Assert.Equal(campaign.PublicId, projected!.CertificationCampaignId);
        Assert.Equal(run.PublicId, projected.CertificationCampaignRunId);
        Assert.Equal(person.PublicId, projected.PersonId);
        Assert.Equal(account.PublicId, projected.AccountId);
        Assert.Equal(platform.PublicId, projected.TechnicalPlatformId);
        Assert.Equal(application.PublicId, projected.BusinessApplicationId);
        Assert.Equal(role.PublicId, projected.TechnicalRoleId);
        Assert.Equal(permission.PublicId, projected.TechnicalPermissionId);
        Assert.Equal(deviation.PublicId, projected.AccessDeviationId);
    }

    private static Microsoft.EntityFrameworkCore.Metadata.IForeignKey AssertForeignKey(
        Microsoft.EntityFrameworkCore.Metadata.IEntityType entity,
        Type principalType,
        IReadOnlyList<string> propertyNames,
        bool required
    )
    {
        var foreignKey = Assert.Single(entity.GetForeignKeys(), candidate =>
            candidate.PrincipalEntityType.ClrType == principalType
            && candidate.Properties.Select(property => property.Name).SequenceEqual(propertyNames));
        Assert.Equal(required, foreignKey.IsRequired);
        Assert.Equal(DeleteBehavior.NoAction, foreignKey.DeleteBehavior);
        return foreignKey;
    }

    private static string DescribeMigrationOperation(MigrationOperation operation)
    {
        return operation switch
        {
            AddForeignKeyOperation value => $"{operation.GetType().Name}: {value.Table} ({string.Join(", ", value.Columns)}) -> {value.PrincipalTable}",
            AddUniqueConstraintOperation value => $"{operation.GetType().Name}: {value.Table} ({string.Join(", ", value.Columns)})",
            CreateIndexOperation value => $"{operation.GetType().Name}: {value.Table} ({string.Join(", ", value.Columns)})",
            DropIndexOperation value => $"{operation.GetType().Name}: {value.Table}.{value.Name}",
            AddCheckConstraintOperation value => $"{operation.GetType().Name}: {value.Table}.{value.Name}, SQL={value.Sql}",
            DropCheckConstraintOperation value => $"{operation.GetType().Name}: {value.Table}.{value.Name}",
            AlterColumnOperation value => $"{operation.GetType().Name}: {value.Table}.{value.Name}, nullable={value.IsNullable}",
            _ => operation.GetType().Name
        };
    }

    private static void AssertIndex(
        Microsoft.EntityFrameworkCore.Metadata.IEntityType entity,
        IReadOnlyList<string> propertyNames,
        bool unique = false
    )
    {
        var index = Assert.Single(entity.GetIndexes(), candidate =>
            candidate.Properties.Select(property => property.Name).SequenceEqual(propertyNames));
        Assert.Equal(unique, index.IsUnique);
        Assert.True(string.IsNullOrWhiteSpace(index.GetFilter()));
    }

    private static SataxisDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase($"certification-item-lifecycle-{Guid.NewGuid():N}")
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new SataxisDbContext(options);
    }

    private static SataxisDbContext CreateSqlServerDbContext()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer("Server=localhost;Database=SATAxisSchemaModelTest;Integrated Security=true;TrustServerCertificate=true")
            .Options;
        return new SataxisDbContext(options);
    }

    private sealed class NullAuditWriter : IAuditWriter
    {
        public Task WriteAsync(
            string action,
            string targetEntityType,
            Guid? targetEntityPublicId,
            object? oldValues = null,
            object? newValues = null,
            string result = "Success",
            string justification = "",
            CancellationToken cancellationToken = default,
            string? module = null,
            string? category = null,
            string? severity = null,
            string? eventType = null,
            string? message = null,
            string? errorCode = null,
            string? source = null,
            Guid? sysUserPublicIdOverride = null,
            string? usernameOverride = null
        )
        {
            return Task.CompletedTask;
        }
    }
}
