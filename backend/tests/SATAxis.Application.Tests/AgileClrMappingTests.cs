using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class AgileClrMappingTests
{
    [Fact]
    public void EveryAuditedEntityUsesOnlyInternalOptionalNoActionActorForeignKeys()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer("Server=(localdb)\\mssqllocaldb;Database=SATAxisAuditActorMapping;Trusted_Connection=True;TrustServerCertificate=True")
            .Options;

        using var db = new SataxisDbContext(options);
        var auditedEntities = db.GetService<IDesignTimeModel>().Model.GetEntityTypes()
            .Where(entity => typeof(BaseEntity).IsAssignableFrom(entity.ClrType))
            .OrderBy(entity => entity.ClrType.Name)
            .ToList();

        Assert.NotEmpty(auditedEntities);
        Assert.All(auditedEntities, AssertAuditActorForeignKeys);
    }

    [Fact]
    public void AgileTribeOwnsItsMigrationTableWithTheExpectedRelationalModel()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer("Server=(localdb)\\mssqllocaldb;Database=SATAxisAgileClrMapping;Trusted_Connection=True;TrustServerCertificate=True")
            .Options;

        using var db = new SataxisDbContext(options);
        var entity = db.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(AgileTribe));

        Assert.NotNull(entity);
        Assert.Equal("AgileTribe", entity!.GetTableName());
        Assert.False(entity.IsTableExcludedFromMigrations());
        Assert.Equal(64, entity.FindProperty(nameof(AgileTribe.Code))!.GetMaxLength());
        Assert.Equal(160, entity.FindProperty(nameof(AgileTribe.Name))!.GetMaxLength());
        Assert.Equal("datetimeoffset", entity.FindProperty(nameof(AgileTribe.StartDate))!.GetColumnType());
        Assert.Equal("datetimeoffset", entity.FindProperty(nameof(AgileTribe.EndDate))!.GetColumnType());
        Assert.Equal("NEWID()", entity.FindProperty(nameof(PublicEntity.PublicId))!.GetDefaultValueSql());
        Assert.Equal("SYSDATETIMEOFFSET()", entity.FindProperty(nameof(BaseEntity.CreatedAt))!.GetDefaultValueSql());

        var rowVersion = entity.FindProperty(nameof(BaseEntity.RowVersion));
        Assert.NotNull(rowVersion);
        Assert.True(rowVersion!.IsConcurrencyToken);
        Assert.Equal(ValueGenerated.OnAddOrUpdate, rowVersion.ValueGenerated);

        Assert.Contains(entity.GetIndexes(), index =>
            index.IsUnique
            && index.Properties.Select(property => property.Name)
                .SequenceEqual(new[] { nameof(AgileTribe.Code) }));
        Assert.Contains(entity.GetIndexes(), index =>
            index.IsUnique
            && index.Properties.Select(property => property.Name)
                .SequenceEqual(new[] { nameof(PublicEntity.PublicId) }));

        AssertAuditActorForeignKeys(entity);

        var foreignKeys = entity.GetForeignKeys().ToList();
        Assert.Contains(foreignKeys, foreignKey =>
            foreignKey.Properties.Select(property => property.Name)
                .SequenceEqual(new[] { nameof(AgileTribe.TribeOwnerPersonId) })
            && foreignKey.PrincipalEntityType.ClrType == typeof(Person));
        Assert.Contains(foreignKeys, foreignKey =>
            foreignKey.Properties.Select(property => property.Name)
                .SequenceEqual(new[] { nameof(AgileTribe.SponsorOrganizationUnitId) })
            && foreignKey.PrincipalEntityType.ClrType == typeof(OrganizationUnit));
        AssertOptionalNoActionForeignKeyAndIndex(
            entity,
            typeof(Person),
            nameof(AgileTribe.TribeOwnerPersonId),
            "IX_AgileTribe_TribeOwnerPersonId");
        AssertOptionalNoActionForeignKeyAndIndex(
            entity,
            typeof(OrganizationUnit),
            nameof(AgileTribe.SponsorOrganizationUnitId),
            "IX_AgileTribe_SponsorOrganizationUnitId");
    }

    [Fact]
    public void AgileGuildOwnsItsMigrationTableWithTheExpectedRelationalModel()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer("Server=(localdb)\\mssqllocaldb;Database=SATAxisAgileClrMapping;Trusted_Connection=True;TrustServerCertificate=True")
            .Options;

        using var db = new SataxisDbContext(options);
        var entity = db.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(AgileGuild));

        Assert.NotNull(entity);
        Assert.Equal("AgileGuild", entity!.GetTableName());
        Assert.False(entity.IsTableExcludedFromMigrations());
        Assert.Equal(64, entity.FindProperty(nameof(AgileGuild.Code))!.GetMaxLength());
        Assert.Equal(180, entity.FindProperty(nameof(AgileGuild.Name))!.GetMaxLength());
        Assert.Null(entity.FindProperty("StartDate"));
        Assert.Null(entity.FindProperty("EndDate"));
        Assert.Equal("NEWID()", entity.FindProperty(nameof(PublicEntity.PublicId))!.GetDefaultValueSql());
        Assert.Equal("SYSDATETIMEOFFSET()", entity.FindProperty(nameof(BaseEntity.CreatedAt))!.GetDefaultValueSql());

        var rowVersion = entity.FindProperty(nameof(BaseEntity.RowVersion));
        Assert.NotNull(rowVersion);
        Assert.True(rowVersion!.IsConcurrencyToken);
        Assert.Equal(ValueGenerated.OnAddOrUpdate, rowVersion.ValueGenerated);

        Assert.Contains(entity.GetIndexes(), index =>
            index.IsUnique
            && index.Properties.Select(property => property.Name)
                .SequenceEqual(new[] { nameof(AgileGuild.Code) }));
        Assert.Contains(entity.GetIndexes(), index =>
            index.IsUnique
            && index.Properties.Select(property => property.Name)
                .SequenceEqual(new[] { nameof(PublicEntity.PublicId) }));

        AssertAuditActorForeignKeys(entity);

        Assert.Contains(entity.GetForeignKeys(), foreignKey =>
            foreignKey.Properties.Select(property => property.Name)
                .SequenceEqual(new[] { nameof(AgileGuild.CommunityLeadPersonId) })
            && foreignKey.PrincipalEntityType.ClrType == typeof(Person));
        AssertOptionalNoActionForeignKeyAndIndex(
            entity,
            typeof(Person),
            nameof(AgileGuild.CommunityLeadPersonId),
            "IX_AgileGuild_CommunityLeadPersonId");
    }

    [Fact]
    public void AgileSquadOwnsItsMigrationTableAndRequiresATribe()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer("Server=(localdb)\\mssqllocaldb;Database=SATAxisAgileClrMapping;Trusted_Connection=True;TrustServerCertificate=True")
            .Options;

        using var db = new SataxisDbContext(options);
        var entity = db.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(AgileSquad));

        Assert.NotNull(entity);
        Assert.Equal("AgileSquad", entity!.GetTableName());
        Assert.False(entity.IsTableExcludedFromMigrations());
        Assert.Equal(64, entity.FindProperty(nameof(AgileSquad.Code))!.GetMaxLength());
        Assert.Equal(180, entity.FindProperty(nameof(AgileSquad.Name))!.GetMaxLength());
        Assert.False(entity.FindProperty(nameof(AgileSquad.TribeId))!.IsNullable);
        Assert.Equal("datetimeoffset", entity.FindProperty(nameof(AgileSquad.StartDate))!.GetColumnType());
        Assert.Equal("datetimeoffset", entity.FindProperty(nameof(AgileSquad.EndDate))!.GetColumnType());
        Assert.Equal("NEWID()", entity.FindProperty(nameof(PublicEntity.PublicId))!.GetDefaultValueSql());
        Assert.Equal("SYSDATETIMEOFFSET()", entity.FindProperty(nameof(BaseEntity.CreatedAt))!.GetDefaultValueSql());

        var rowVersion = entity.FindProperty(nameof(BaseEntity.RowVersion));
        Assert.NotNull(rowVersion);
        Assert.True(rowVersion!.IsConcurrencyToken);
        Assert.Equal(ValueGenerated.OnAddOrUpdate, rowVersion.ValueGenerated);

        Assert.Contains(entity.GetIndexes(), index =>
            index.IsUnique
            && index.Properties.Select(property => property.Name)
                .SequenceEqual(new[] { nameof(AgileSquad.Code) }));
        Assert.Contains(entity.GetIndexes(), index =>
            index.IsUnique
            && index.Properties.Select(property => property.Name)
                .SequenceEqual(new[] { nameof(PublicEntity.PublicId) }));

        AssertAuditActorForeignKeys(entity);

        var foreignKeys = entity.GetForeignKeys().ToList();
        Assert.Contains(foreignKeys, foreignKey =>
            foreignKey.Properties.Select(property => property.Name)
                .SequenceEqual(new[] { nameof(AgileSquad.TribeId) })
            && foreignKey.IsRequired
            && foreignKey.PrincipalEntityType.ClrType == typeof(AgileTribe));
        Assert.Contains(foreignKeys, foreignKey =>
            foreignKey.Properties.Select(property => property.Name)
                .SequenceEqual(new[] { nameof(AgileSquad.ProductOwnerPersonId) })
            && foreignKey.PrincipalEntityType.ClrType == typeof(Person));
        Assert.Contains(foreignKeys, foreignKey =>
            foreignKey.Properties.Select(property => property.Name)
                .SequenceEqual(new[] { nameof(AgileSquad.TechnicalLeadPersonId) })
            && foreignKey.PrincipalEntityType.ClrType == typeof(Person));
        Assert.Contains(foreignKeys, foreignKey =>
            foreignKey.Properties.Select(property => property.Name)
                .SequenceEqual(new[] { nameof(AgileSquad.FunctionalOwnerPersonId) })
            && foreignKey.PrincipalEntityType.ClrType == typeof(Person));
        AssertRequiredNoActionForeignKeyAndIndex(
            entity,
            typeof(AgileTribe),
            nameof(AgileSquad.TribeId),
            "IX_AgileSquad_TribeId");
        AssertOptionalNoActionForeignKeyAndIndex(
            entity,
            typeof(Person),
            nameof(AgileSquad.ProductOwnerPersonId),
            "IX_AgileSquad_ProductOwnerPersonId");
        AssertOptionalNoActionForeignKeyAndIndex(
            entity,
            typeof(Person),
            nameof(AgileSquad.TechnicalLeadPersonId),
            "IX_AgileSquad_TechnicalLeadPersonId");
        AssertOptionalNoActionForeignKeyAndIndex(
            entity,
            typeof(Person),
            nameof(AgileSquad.FunctionalOwnerPersonId),
            "IX_AgileSquad_FunctionalOwnerPersonId");
    }

    [Fact]
    public void AgileChapterOwnsItsMigrationTableWithoutDiscipline()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer("Server=(localdb)\\mssqllocaldb;Database=SATAxisAgileClrMapping;Trusted_Connection=True;TrustServerCertificate=True")
            .Options;

        using var db = new SataxisDbContext(options);
        var entity = db.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(AgileChapter));

        Assert.NotNull(entity);
        Assert.Equal("AgileChapter", entity!.GetTableName());
        Assert.False(entity.IsTableExcludedFromMigrations());
        Assert.Null(entity.FindProperty("TribeId"));
        Assert.Null(entity.FindProperty("TribeCode"));
        Assert.Null(entity.FindProperty("TribeName"));
        Assert.Null(entity.FindProperty("DisciplineId"));
        Assert.Null(entity.FindProperty("Discipline"));
        Assert.Equal(220, entity.FindProperty(nameof(AgileChapter.ChapterLeadDisplayName))!.GetMaxLength());
        Assert.Null(entity.FindProperty("StartDate"));
        Assert.Null(entity.FindProperty("EndDate"));
        Assert.Equal("NEWID()", entity.FindProperty(nameof(PublicEntity.PublicId))!.GetDefaultValueSql());
        Assert.Equal("SYSDATETIMEOFFSET()", entity.FindProperty(nameof(BaseEntity.CreatedAt))!.GetDefaultValueSql());

        var foreignKeys = entity.GetForeignKeys().ToList();
        Assert.DoesNotContain(foreignKeys, foreignKey => foreignKey.PrincipalEntityType.ClrType == typeof(AgileTribe));
        Assert.Contains(foreignKeys, foreignKey =>
            foreignKey.Properties.Select(property => property.Name)
                .SequenceEqual(new[] { nameof(AgileChapter.ChapterLeadPersonId) })
            && foreignKey.PrincipalEntityType.ClrType == typeof(Person));
        AssertOptionalNoActionForeignKeyAndIndex(
            entity,
            typeof(Person),
            nameof(AgileChapter.ChapterLeadPersonId),
            "IX_AgileChapter_ChapterLeadPersonId");
    }

    [Fact]
    public void PersonAgileRoleAssignmentRequiresOneConcreteStructureAndOneRole()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer("Server=(localdb)\\mssqllocaldb;Database=SATAxisAgileClrMapping;Trusted_Connection=True;TrustServerCertificate=True")
            .Options;

        using var db = new SataxisDbContext(options);
        var entity = db.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(PersonAgileRoleAssignment));

        Assert.NotNull(entity);
        Assert.Equal("PersonAgileRoleAssignment", entity!.GetTableName());
        Assert.False(entity.FindProperty(nameof(PersonAgileRoleAssignment.AgileRoleId))!.IsNullable);
        Assert.False(entity.FindProperty(nameof(PersonAgileRoleAssignment.StructureType))!.IsNullable);
        Assert.Equal(20, entity.FindProperty(nameof(PersonAgileRoleAssignment.StructureType))!.GetMaxLength());

        var checkConstraint = Assert.Single(entity.GetCheckConstraints().Where(constraint => constraint.Name == "CK_PersonAgileRoleAssignment_Structure"));
        Assert.Equal("CK_PersonAgileRoleAssignment_Structure", checkConstraint.Name);
        Assert.Contains("[StructureType] = N'Squad'", checkConstraint.Sql, StringComparison.Ordinal);
        Assert.Contains("[ChapterId] IS NOT NULL", checkConstraint.Sql, StringComparison.Ordinal);

        var indexes = entity.GetIndexes().ToList();
        var activeSquad = Assert.Single(indexes.Where(index => index.GetDatabaseName() == "IX_PersonAgileRoleAssignment_PersonSquadRole"));
        Assert.False(activeSquad.IsUnique);
        Assert.Equal(new[] { nameof(PersonAgileRoleAssignment.PersonId), nameof(PersonAgileRoleAssignment.SquadId), nameof(PersonAgileRoleAssignment.AgileRoleId), nameof(PersonAgileRoleAssignment.StartDate), nameof(PersonAgileRoleAssignment.EndDate) }, activeSquad.Properties.Select(property => property.Name));
        Assert.Contains("[SquadId] IS NOT NULL", activeSquad.GetFilter()!, StringComparison.Ordinal);

        foreach (var principalType in new[] { typeof(Person), typeof(AgileRole), typeof(AgileTribe), typeof(AgileSquad), typeof(AgileChapter), typeof(AgileGuild), typeof(ExecutionQueueItem) })
            Assert.Contains(entity.GetForeignKeys(), foreignKey => foreignKey.PrincipalEntityType.ClrType == principalType);
        Assert.DoesNotContain(entity.GetForeignKeys(), foreignKey =>
            foreignKey.PrincipalEntityType.ClrType == typeof(PersonAgileRoleAssignment));
        AssertOptionalNoActionForeignKeyAndIndex(
            entity,
            typeof(AgileChapter),
            nameof(PersonAgileRoleAssignment.ChapterId),
            "IX_PersonAgileRoleAssignment_ChapterId");
        AssertOptionalNoActionForeignKeyAndIndex(
            entity,
            typeof(AgileGuild),
            nameof(PersonAgileRoleAssignment.GuildId),
            "IX_PersonAgileRoleAssignment_GuildId");
    }

    [Fact]
    public void AgileRoleOwnsItsMigrationTableWithTheExistingOperationalContract()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer("Server=(localdb)\\mssqllocaldb;Database=SATAxisAgileClrMapping;Trusted_Connection=True;TrustServerCertificate=True")
            .Options;

        using var db = new SataxisDbContext(options);
        var entity = db.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(AgileRole));

        Assert.NotNull(entity);
        Assert.Equal("AgileRole", entity!.GetTableName());
        Assert.False(entity.IsTableExcludedFromMigrations());
        Assert.Equal(64, entity.FindProperty(nameof(AgileRole.Code))!.GetMaxLength());
        Assert.Equal(180, entity.FindProperty(nameof(AgileRole.Name))!.GetMaxLength());
        Assert.Null(entity.FindProperty("RiskLevel"));
        Assert.Equal("Activo", entity.FindProperty(nameof(AgileRole.Status))!.GetDefaultValue());
        foreach (var removedProperty in new[]
                 {
                     "RoleType", "PlatformType", "ConnectorName", "TargetObjectType", "TargetObjectName",
                     "IdentityAttribute", "AdGroupName", "SqlDatabaseName", "SqlTableName", "SqlKeyColumn",
                     "SqlRoleColumn", "SapRoleName", "As400ProfileName", "GrantCommand", "RevokeCommand",
                     "ValidateCommand", "DefaultValidityDays", "RequiresApproval", "RequiresAssignmentApproval", "RequiresExpiration",
                     "AutoRemoveOnExpiration", "ExecutionNotes"
                 })
            Assert.Null(entity.FindProperty(removedProperty));
        Assert.Equal("datetimeoffset", entity.FindProperty(nameof(AgileRole.ValidFrom))!.GetColumnType());
        Assert.Equal("datetimeoffset", entity.FindProperty(nameof(AgileRole.ValidTo))!.GetColumnType());
        Assert.Equal("NEWID()", entity.FindProperty(nameof(PublicEntity.PublicId))!.GetDefaultValueSql());
        Assert.Equal("SYSDATETIMEOFFSET()", entity.FindProperty(nameof(BaseEntity.CreatedAt))!.GetDefaultValueSql());

        var rowVersion = entity.FindProperty(nameof(BaseEntity.RowVersion));
        Assert.NotNull(rowVersion);
        Assert.True(rowVersion!.IsConcurrencyToken);
        Assert.Equal(ValueGenerated.OnAddOrUpdate, rowVersion.ValueGenerated);

        Assert.Contains(entity.GetIndexes(), index =>
            index.IsUnique
            && index.Properties.Select(property => property.Name)
                .SequenceEqual(new[] { nameof(AgileRole.Code) }));
        Assert.Contains(entity.GetIndexes(), index =>
            index.IsUnique
            && index.Properties.Select(property => property.Name)
                .SequenceEqual(new[] { nameof(PublicEntity.PublicId) }));
        AssertAuditActorForeignKeys(entity);
    }

    [Fact]
    public void AgileStructureRoleConfigurationOwnsItsExistingTableAndPreservesCompatibilitySemantics()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer("Server=(localdb)\\mssqllocaldb;Database=SATAxisAgileClrMapping;Trusted_Connection=True;TrustServerCertificate=True")
            .Options;

        using var db = new SataxisDbContext(options);
        var entity = db.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(AgileStructureRoleConfiguration));

        Assert.NotNull(entity);
        Assert.Equal("AgileStructureRoleConfiguration", entity!.GetTableName());
        Assert.False(entity.IsTableExcludedFromMigrations());
        Assert.True(typeof(BaseEntity).IsAssignableFrom(typeof(AgileStructureRoleConfiguration)));
        Assert.Equal(20, entity.FindProperty(nameof(AgileStructureRoleConfiguration.StructureType))!.GetMaxLength());
        Assert.False(entity.FindProperty(nameof(AgileStructureRoleConfiguration.StructureId))!.IsNullable);
        Assert.Equal(
            "COALESCE([TribeId], [SquadId], [ChapterId], [GuildId])",
            entity.FindProperty(nameof(AgileStructureRoleConfiguration.StructureId))!.GetComputedColumnSql());
        Assert.True(entity.FindProperty(nameof(AgileStructureRoleConfiguration.TribeId))!.IsNullable);
        Assert.True(entity.FindProperty(nameof(AgileStructureRoleConfiguration.SquadId))!.IsNullable);
        Assert.True(entity.FindProperty(nameof(AgileStructureRoleConfiguration.ChapterId))!.IsNullable);
        Assert.True(entity.FindProperty(nameof(AgileStructureRoleConfiguration.GuildId))!.IsNullable);
        Assert.False(entity.FindProperty(nameof(AgileStructureRoleConfiguration.AgileRoleId))!.IsNullable);
        Assert.Equal("datetimeoffset", entity.FindProperty(nameof(AgileStructureRoleConfiguration.ValidFrom))!.GetColumnType());
        Assert.Equal("datetimeoffset", entity.FindProperty(nameof(AgileStructureRoleConfiguration.ValidTo))!.GetColumnType());
        Assert.True(entity.FindProperty(nameof(AgileStructureRoleConfiguration.ExecutionQueueItemId))!.IsNullable);
        Assert.Equal("Activo", entity.FindProperty(nameof(AgileStructureRoleConfiguration.Status))!.GetDefaultValue());
        Assert.Equal("NEWID()", entity.FindProperty(nameof(PublicEntity.PublicId))!.GetDefaultValueSql());
        Assert.Equal("SYSDATETIMEOFFSET()", entity.FindProperty(nameof(BaseEntity.CreatedAt))!.GetDefaultValueSql());

        var activeIndex = Assert.Single(entity.GetIndexes(), index =>
            index.Properties.Select(property => property.Name)
                .SequenceEqual(new[]
                {
                    nameof(AgileStructureRoleConfiguration.StructureType),
                    nameof(AgileStructureRoleConfiguration.StructureId),
                    nameof(AgileStructureRoleConfiguration.AgileRoleId)
                }));
        Assert.True(activeIndex.IsUnique);
        Assert.Equal("[IsDeleted] = 0", activeIndex.GetFilter());

        var roleIndex = Assert.Single(entity.GetIndexes(), index =>
            index.Properties.Select(property => property.Name)
                .SequenceEqual(new[]
                {
                    nameof(AgileStructureRoleConfiguration.AgileRoleId),
                    nameof(BaseEntity.IsDeleted),
                    nameof(AgileStructureRoleConfiguration.Status)
                }));
        Assert.Equal(
            new[]
            {
                nameof(AgileStructureRoleConfiguration.StructureType),
                nameof(AgileStructureRoleConfiguration.StructureId),
                nameof(AgileStructureRoleConfiguration.ValidFrom),
                nameof(AgileStructureRoleConfiguration.ValidTo),
                nameof(AgileStructureRoleConfiguration.ExecutionQueueItemId)
            },
            roleIndex.FindAnnotation("SqlServer:Include")?.Value as string[]);

        var foreignKeys = entity.GetForeignKeys().ToArray();
        Assert.Equal(9, foreignKeys.Length);
        var foreignKey = Assert.Single(foreignKeys, item => item.PrincipalEntityType.ClrType == typeof(AgileRole));
        Assert.True(foreignKey.IsRequired);
        Assert.Equal(DeleteBehavior.NoAction, foreignKey.DeleteBehavior);
        Assert.Equal(
            new[] { nameof(AgileStructureRoleConfiguration.AgileRoleId) },
            foreignKey.Properties.Select(property => property.Name));
        Assert.Contains(foreignKeys, item => item.PrincipalEntityType.ClrType == typeof(AgileTribe) && item.DeleteBehavior == DeleteBehavior.NoAction);
        Assert.Contains(foreignKeys, item => item.PrincipalEntityType.ClrType == typeof(AgileSquad) && item.DeleteBehavior == DeleteBehavior.NoAction);
        Assert.Contains(foreignKeys, item => item.PrincipalEntityType.ClrType == typeof(AgileChapter) && item.DeleteBehavior == DeleteBehavior.NoAction);
        Assert.Contains(foreignKeys, item => item.PrincipalEntityType.ClrType == typeof(AgileGuild) && item.DeleteBehavior == DeleteBehavior.NoAction);
        AssertOptionalNoActionForeignKeyAndIndex(
            entity,
            typeof(AgileChapter),
            nameof(AgileStructureRoleConfiguration.ChapterId),
            "IX_AgileStructureRoleConfiguration_ChapterId");
        AssertOptionalNoActionForeignKeyAndIndex(
            entity,
            typeof(AgileGuild),
            nameof(AgileStructureRoleConfiguration.GuildId),
            "IX_AgileStructureRoleConfiguration_GuildId");
        var executionQueueItemForeignKey = Assert.Single(
            foreignKeys,
            item => item.PrincipalEntityType.ClrType == typeof(ExecutionQueueItem));
        Assert.False(executionQueueItemForeignKey.IsRequired);
        Assert.Equal(DeleteBehavior.NoAction, executionQueueItemForeignKey.DeleteBehavior);
        Assert.Equal(
            nameof(AgileStructureRoleConfiguration.ExecutionQueueItemId),
            Assert.Single(executionQueueItemForeignKey.Properties).Name);
        var executionQueueItemIndex = Assert.Single(
            entity.GetIndexes(),
            index => index.GetDatabaseName() == "IX_AgileStructureRoleConfiguration_ExecutionQueueItemId");
        Assert.False(executionQueueItemIndex.IsUnique);
        Assert.Null(executionQueueItemIndex.GetFilter());

        var checkConstraint = Assert.Single(entity.GetCheckConstraints());
        Assert.Equal("CK_AgileStructureRoleConfiguration_Structure", checkConstraint.Name);
        Assert.DoesNotContain("Transversal", checkConstraint.Sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("N'Tribe'", checkConstraint.Sql, StringComparison.Ordinal);
        Assert.Contains("N'Squad'", checkConstraint.Sql, StringComparison.Ordinal);
        Assert.Contains("N'Chapter'", checkConstraint.Sql, StringComparison.Ordinal);
        Assert.Contains("N'Guild'", checkConstraint.Sql, StringComparison.Ordinal);
        AssertAuditActorForeignKeys(entity);
    }

    [Fact]
    public void AgileStructureRoleConfigurationDdlIsOwnedByTheEfMigration()
    {
        var root = FindRepositoryRoot();
        var rawSql = File.ReadAllText(Path.Combine(root, "backend", "src", "SATAxis.Infrastructure", "Migrations", "20260731003703_SchemaChange001.RawSql.cs"));
        var migration = File.ReadAllText(Path.Combine(root, "backend", "src", "SATAxis.Infrastructure", "Migrations", "20260731003703_SchemaChange001.cs"));

        Assert.DoesNotContain("CREATE TABLE sataxis.AgileStructureRoleConfiguration", rawSql, StringComparison.Ordinal);
        Assert.DoesNotContain("DROP TABLE sataxis.AgileStructureRoleConfiguration", rawSql, StringComparison.Ordinal);
        Assert.DoesNotContain("CREATE UNIQUE INDEX UX_AgileStructureRoleConfiguration_Active", rawSql, StringComparison.Ordinal);
        Assert.DoesNotContain("CREATE INDEX IX_AgileStructureRoleConfiguration_Role", rawSql, StringComparison.Ordinal);
        Assert.Contains("name: \"AgileStructureRoleConfiguration\"", migration, StringComparison.Ordinal);
        Assert.Contains("name: \"UX_AgileStructureRoleConfiguration_Active\"", migration, StringComparison.Ordinal);
        Assert.Contains("name: \"IX_AgileStructureRoleConfiguration_Role\"", migration, StringComparison.Ordinal);
        Assert.Contains("computedColumnSql: \"COALESCE([TribeId], [SquadId], [ChapterId], [GuildId])\"", migration, StringComparison.Ordinal);
        Assert.Contains("name: \"FK_AgileStructureRoleConfiguration_Tribe\"", migration, StringComparison.Ordinal);
        Assert.Contains("name: \"FK_AgileStructureRoleConfiguration_Squad\"", migration, StringComparison.Ordinal);
        Assert.Contains("name: \"FK_AgileStructureRoleConfiguration_Chapter\"", migration, StringComparison.Ordinal);
        Assert.Contains("name: \"FK_AgileStructureRoleConfiguration_Guild\"", migration, StringComparison.Ordinal);
        Assert.Contains("name: \"FK_AgileStructureRoleConfiguration_ExecutionQueueItem\"", migration, StringComparison.Ordinal);
        Assert.Contains("name: \"IX_AgileStructureRoleConfiguration_ExecutionQueueItemId\"", migration, StringComparison.Ordinal);
    }

    [Fact]
    public void AgileChapterAndGuildForeignKeyIndexesRemainAlignedWithTheInitialSchema()
    {
        var root = FindRepositoryRoot();
        var migration = File.ReadAllText(Path.Combine(root, "backend", "src", "SATAxis.Infrastructure", "Migrations", "20260731003703_SchemaChange001.cs"));
        var designer = File.ReadAllText(Path.Combine(root, "backend", "src", "SATAxis.Infrastructure", "Migrations", "20260731003703_SchemaChange001.Designer.cs"));
        var snapshot = File.ReadAllText(Path.Combine(root, "backend", "src", "SATAxis.Infrastructure", "Migrations", "SataxisDbContextModelSnapshot.cs"));

        foreach (var indexName in new[]
                 {
                     "IX_AgileChapter_ChapterLeadPersonId",
                     "IX_AgileGuild_CommunityLeadPersonId",
                     "IX_AgileStructureRoleConfiguration_ChapterId",
                     "IX_AgileStructureRoleConfiguration_GuildId",
                     "IX_PersonAgileRoleAssignment_ChapterId",
                     "IX_PersonAgileRoleAssignment_GuildId"
                 })
        {
            Assert.Contains(indexName, migration, StringComparison.Ordinal);
            Assert.Contains(indexName, designer, StringComparison.Ordinal);
            Assert.Contains(indexName, snapshot, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void AgileStructureRoleTechnicalRoleOwnsItsJoinTableWithoutInventingBaseEntityColumns()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer("Server=(localdb)\\mssqllocaldb;Database=SATAxisAgileClrMapping;Trusted_Connection=True;TrustServerCertificate=True")
            .Options;

        using var db = new SataxisDbContext(options);
        var entity = db.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(AgileStructureRoleTechnicalRole));

        Assert.NotNull(entity);
        Assert.Equal("AgileStructureRoleTechnicalRole", entity!.GetTableName());
        Assert.False(entity.IsTableExcludedFromMigrations());
        Assert.False(typeof(BaseEntity).IsAssignableFrom(typeof(AgileStructureRoleTechnicalRole)));
        Assert.Null(entity.FindProperty(nameof(PublicEntity.PublicId)));
        Assert.Null(entity.FindProperty(nameof(BaseEntity.IsDeleted)));
        Assert.Null(entity.FindProperty(nameof(BaseEntity.RowVersion)));
        Assert.Null(entity.FindProperty("AgileRoleId"));
        Assert.Null(entity.FindProperty("CreatedAt"));
        Assert.Equal(ValueGenerated.OnAdd, entity.FindProperty(nameof(AgileStructureRoleTechnicalRole.Id))!.ValueGenerated);

        Assert.Contains(entity.GetIndexes(), index =>
            index.IsUnique
            && index.Properties.Select(property => property.Name)
                .SequenceEqual(new[]
                {
                    nameof(AgileStructureRoleTechnicalRole.AgileStructureRoleConfigurationId),
                    nameof(AgileStructureRoleTechnicalRole.TechnicalRoleId)
                }));

        var foreignKeys = entity.GetForeignKeys().ToList();
        Assert.Contains(foreignKeys, foreignKey =>
            foreignKey.IsRequired
            && foreignKey.DeleteBehavior == DeleteBehavior.NoAction
            && foreignKey.Properties.Select(property => property.Name)
                .SequenceEqual(new[] { nameof(AgileStructureRoleTechnicalRole.AgileStructureRoleConfigurationId) })
            && foreignKey.PrincipalEntityType.ClrType == typeof(AgileStructureRoleConfiguration));
        Assert.Contains(foreignKeys, foreignKey =>
            foreignKey.IsRequired
            && foreignKey.DeleteBehavior == DeleteBehavior.NoAction
            && foreignKey.Properties.Select(property => property.Name)
                .SequenceEqual(new[] { nameof(AgileStructureRoleTechnicalRole.TechnicalRoleId) })
            && foreignKey.PrincipalEntityType.ClrType == typeof(TechnicalRole));
    }

    [Fact]
    public void AgileStructureRoleTechnicalPermissionOwnsItsJoinTableWithoutInventingBaseEntityColumns()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer("Server=(localdb)\\mssqllocaldb;Database=SATAxisAgileClrMapping;Trusted_Connection=True;TrustServerCertificate=True")
            .Options;

        using var db = new SataxisDbContext(options);
        var entity = db.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(AgileStructureRoleTechnicalPermission));

        Assert.NotNull(entity);
        Assert.Equal("AgileStructureRoleTechnicalPermission", entity!.GetTableName());
        Assert.False(entity.IsTableExcludedFromMigrations());
        Assert.False(typeof(BaseEntity).IsAssignableFrom(typeof(AgileStructureRoleTechnicalPermission)));
        Assert.Null(entity.FindProperty(nameof(PublicEntity.PublicId)));
        Assert.Null(entity.FindProperty(nameof(BaseEntity.IsDeleted)));
        Assert.Null(entity.FindProperty(nameof(BaseEntity.RowVersion)));
        Assert.Null(entity.FindProperty("AgileRoleId"));
        Assert.Null(entity.FindProperty("CreatedAt"));
        Assert.Equal(ValueGenerated.OnAdd, entity.FindProperty(nameof(AgileStructureRoleTechnicalPermission.Id))!.ValueGenerated);

        Assert.Contains(entity.GetIndexes(), index =>
            index.IsUnique
            && index.Properties.Select(property => property.Name)
                .SequenceEqual(new[]
                {
                    nameof(AgileStructureRoleTechnicalPermission.AgileStructureRoleConfigurationId),
                    nameof(AgileStructureRoleTechnicalPermission.TechnicalPermissionId)
                }));

        var foreignKeys = entity.GetForeignKeys().ToList();
        Assert.Contains(foreignKeys, foreignKey =>
            foreignKey.IsRequired
            && foreignKey.DeleteBehavior == DeleteBehavior.NoAction
            && foreignKey.Properties.Select(property => property.Name)
                .SequenceEqual(new[] { nameof(AgileStructureRoleTechnicalPermission.AgileStructureRoleConfigurationId) })
            && foreignKey.PrincipalEntityType.ClrType == typeof(AgileStructureRoleConfiguration));
        Assert.Contains(foreignKeys, foreignKey =>
            foreignKey.IsRequired
            && foreignKey.DeleteBehavior == DeleteBehavior.NoAction
            && foreignKey.Properties.Select(property => property.Name)
                .SequenceEqual(new[] { nameof(AgileStructureRoleTechnicalPermission.TechnicalPermissionId) })
            && foreignKey.PrincipalEntityType.ClrType == typeof(TechnicalPermission));
    }

    private static void AssertOptionalNoActionForeignKeyAndIndex(
        IEntityType dependent,
        Type principalType,
        string foreignKeyProperty,
        string indexName
    )
    {
        var foreignKey = Assert.Single(
            dependent.GetForeignKeys(),
            candidate => candidate.PrincipalEntityType.ClrType == principalType
                && Assert.Single(candidate.Properties).Name == foreignKeyProperty);
        Assert.False(foreignKey.IsRequired);
        Assert.Equal(DeleteBehavior.NoAction, foreignKey.DeleteBehavior);
        if (principalType == typeof(SysUser))
        {
            Assert.Equal(
                $"FK_{dependent.ClrType.Name}_SysUser_{foreignKeyProperty}",
                foreignKey.GetConstraintName());
        }

        var index = Assert.Single(
            dependent.GetIndexes(),
            candidate => candidate.Properties.Select(property => property.Name)
                .SequenceEqual(new[] { foreignKeyProperty }));
        Assert.Equal(indexName, index.GetDatabaseName());
        Assert.False(index.IsUnique);
        Assert.Null(index.GetFilter());
    }

    private static void AssertAuditActorForeignKeys(IEntityType entity)
    {
        Assert.Null(entity.FindProperty("CreatedBySysUserPublicId"));
        Assert.Null(entity.FindProperty("UpdatedBySysUserPublicId"));
        Assert.Null(entity.FindProperty("DeletedBySysUserPublicId"));

        foreach (var propertyName in new[]
                 {
                     nameof(BaseEntity.CreatedBySysUserId),
                     nameof(BaseEntity.UpdatedBySysUserId),
                     nameof(BaseEntity.DeletedBySysUserId)
                 })
        {
            Assert.Equal("bigint", entity.FindProperty(propertyName)!.GetColumnType());
            AssertOptionalNoActionForeignKeyAndIndex(
                entity,
                typeof(SysUser),
                propertyName,
                $"IX_{entity.GetTableName()}_{propertyName}");
        }
    }

    private static void AssertRequiredNoActionForeignKeyAndIndex(
        IEntityType dependent,
        Type principalType,
        string foreignKeyProperty,
        string indexName
    )
    {
        var foreignKey = Assert.Single(
            dependent.GetForeignKeys(),
            candidate => candidate.PrincipalEntityType.ClrType == principalType
                && Assert.Single(candidate.Properties).Name == foreignKeyProperty);
        Assert.True(foreignKey.IsRequired);
        Assert.Equal(DeleteBehavior.NoAction, foreignKey.DeleteBehavior);

        var index = Assert.Single(
            dependent.GetIndexes(),
            candidate => candidate.Properties.Select(property => property.Name)
                .SequenceEqual(new[] { foreignKeyProperty }));
        Assert.Equal(indexName, index.GetDatabaseName());
        Assert.False(index.IsUnique);
        Assert.Null(index.GetFilter());
    }

    private static string FindRepositoryRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (File.Exists(Path.Combine(current.FullName, "build.ps1"))
                && Directory.Exists(Path.Combine(current.FullName, "backend")))
            {
                return current.FullName;
            }
            current = current.Parent;
        }

        throw new DirectoryNotFoundException("No se encontró la raíz del repositorio SATAxis.");
    }
}
