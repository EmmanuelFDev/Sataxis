using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class PersonAgileRoleAssignmentClrMappingTests
{
    [Fact]
    public void PersonAgileRoleAssignmentOwnsItsNormalizedStructureRelationships()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer("Server=(localdb)\\mssqllocaldb;Database=SATAxisPersonAgileRoleAssignmentClrMapping;Trusted_Connection=True;TrustServerCertificate=True")
            .Options;

        using var db = new SataxisDbContext(options);
        var entity = db.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(PersonAgileRoleAssignment));

        Assert.NotNull(entity);
        Assert.Equal("PersonAgileRoleAssignment", entity!.GetTableName());
        Assert.False(entity.IsTableExcludedFromMigrations());
        Assert.True(typeof(BaseEntity).IsAssignableFrom(typeof(PersonAgileRoleAssignment)));
        Assert.Equal(ValueGenerated.OnAdd, entity.FindProperty(nameof(BaseEntity.Id))!.ValueGenerated);
        Assert.Equal("NEWID()", entity.FindProperty(nameof(PublicEntity.PublicId))!.GetDefaultValueSql());
        Assert.Equal("SYSDATETIMEOFFSET()", entity.FindProperty(nameof(BaseEntity.CreatedAt))!.GetDefaultValueSql());
        Assert.Equal(false, entity.FindProperty(nameof(BaseEntity.IsDeleted))!.GetDefaultValue());
        Assert.Equal("Activo", entity.FindProperty(nameof(PersonAgileRoleAssignment.Status))!.GetDefaultValue());
        Assert.Equal("Permanente", entity.FindProperty(nameof(PersonAgileRoleAssignment.AssignmentMode))!.GetDefaultValue());
        Assert.Equal("datetimeoffset", entity.FindProperty(nameof(PersonAgileRoleAssignment.StartDate))!.GetColumnType());
        Assert.Equal("datetimeoffset", entity.FindProperty(nameof(PersonAgileRoleAssignment.EndDate))!.GetColumnType());
        Assert.Equal("datetimeoffset", entity.FindProperty(nameof(PersonAgileRoleAssignment.RemovalRequestedAt))!.GetColumnType());
        Assert.Equal("datetimeoffset", entity.FindProperty(nameof(PersonAgileRoleAssignment.RemovalCompletedAt))!.GetColumnType());
        Assert.Equal("datetimeoffset", entity.FindProperty(nameof(PersonAgileRoleAssignment.RemovalFailedAt))!.GetColumnType());
        Assert.False(entity.FindProperty(nameof(PersonAgileRoleAssignment.PersonId))!.IsNullable);
        Assert.False(entity.FindProperty(nameof(PersonAgileRoleAssignment.AgileRoleId))!.IsNullable);
        Assert.Equal(ValueGenerated.OnAddOrUpdate, entity.FindProperty(nameof(BaseEntity.RowVersion))!.ValueGenerated);
        Assert.True(entity.FindProperty(nameof(BaseEntity.RowVersion))!.IsConcurrencyToken);
        Assert.Equal(11, entity.GetForeignKeys().Count());
        foreach (var principalType in new[] { typeof(Person), typeof(AgileRole), typeof(AgileTribe), typeof(AgileSquad), typeof(AgileChapter), typeof(AgileGuild), typeof(ExecutionQueueItem), typeof(SysUser) })
            Assert.Contains(entity.GetForeignKeys(), foreignKey => foreignKey.PrincipalEntityType.ClrType == principalType);
        var changeTaskForeignKey = Assert.Single(entity.GetForeignKeys(), foreignKey => foreignKey.PrincipalEntityType.ClrType == typeof(ExecutionQueueItem));
        Assert.Equal(DeleteBehavior.NoAction, changeTaskForeignKey.DeleteBehavior);
        Assert.True(entity.FindProperty(nameof(PersonAgileRoleAssignment.ExecutionQueueItemId))!.IsNullable);
        var requestedByForeignKey = Assert.Single(entity.GetForeignKeys(), foreignKey =>
            foreignKey.PrincipalEntityType.ClrType == typeof(SysUser)
            && Assert.Single(foreignKey.Properties).Name == nameof(PersonAgileRoleAssignment.RequestedBySysUserId));
        Assert.False(requestedByForeignKey.IsRequired);
        Assert.Equal(DeleteBehavior.NoAction, requestedByForeignKey.DeleteBehavior);
        Assert.Equal(
            nameof(PersonAgileRoleAssignment.RequestedBySysUserId),
            Assert.Single(requestedByForeignKey.Properties).Name);
        Assert.DoesNotContain(entity.GetForeignKeys(), foreignKey =>
            foreignKey.PrincipalEntityType.ClrType == typeof(PersonAgileRoleAssignment));
        Assert.Null(entity.FindProperty("RestoredFromPersonAgileRoleAssignmentId"));
        foreach (var removedProperty in new[] { "TribeRole", "SquadRole", "ResponsiblePersonId", "ResponsiblePersonDisplayName", "LastCertificationAt" })
            Assert.Null(entity.FindProperty(removedProperty));

        Assert.Equal(80, entity.FindProperty(nameof(PersonAgileRoleAssignment.EmployeeNumber))!.GetMaxLength());
        Assert.Equal(220, entity.FindProperty(nameof(PersonAgileRoleAssignment.PersonDisplayName))!.GetMaxLength());
        Assert.Equal(64, entity.FindProperty(nameof(PersonAgileRoleAssignment.TribeCode))!.GetMaxLength());
        Assert.Equal(180, entity.FindProperty(nameof(PersonAgileRoleAssignment.TribeName))!.GetMaxLength());
        Assert.Equal(20, entity.FindProperty(nameof(PersonAgileRoleAssignment.StructureType))!.GetMaxLength());
        Assert.False(entity.FindProperty(nameof(PersonAgileRoleAssignment.StructureType))!.IsNullable);
        Assert.Equal(4000, entity.FindProperty(nameof(PersonAgileRoleAssignment.RemovalReason))!.GetMaxLength());
        Assert.Equal(2000, entity.FindProperty(nameof(PersonAgileRoleAssignment.RemovalFailure))!.GetMaxLength());

        var checkConstraints = entity.GetCheckConstraints().ToDictionary(constraint => constraint.Name!);
        Assert.Equal(2, checkConstraints.Count);
        Assert.Contains("[StructureType] = N'Tribe'", checkConstraints["CK_PersonAgileRoleAssignment_Structure"].Sql, StringComparison.Ordinal);
        Assert.Contains("[StructureType] = N'Guild'", checkConstraints["CK_PersonAgileRoleAssignment_Structure"].Sql, StringComparison.Ordinal);
        Assert.Contains("[RemovalCompletedAt] IS NULL", checkConstraints["CK_PersonAgileRoleAssignment_RemovalLifecycle"].Sql, StringComparison.Ordinal);
        Assert.Contains("[RemovalFailedAt] IS NULL", checkConstraints["CK_PersonAgileRoleAssignment_RemovalLifecycle"].Sql, StringComparison.Ordinal);

        var personIndex = Assert.Single(entity.GetIndexes(), index =>
            index.Properties.Select(property => property.Name)
                .SequenceEqual(new[]
                {
                    nameof(PersonAgileRoleAssignment.PersonId),
                    nameof(BaseEntity.IsDeleted),
                    nameof(PersonAgileRoleAssignment.Status)
                }));
        Assert.Equal("IX_PersonAgileRoleAssignment_Person", personIndex.GetDatabaseName());
        Assert.Equal(
            new[]
            {
                nameof(PersonAgileRoleAssignment.TribeId),
                nameof(PersonAgileRoleAssignment.SquadId),
                nameof(PersonAgileRoleAssignment.ChapterId),
                nameof(PersonAgileRoleAssignment.GuildId),
                nameof(PersonAgileRoleAssignment.AgileRoleId),
                nameof(PersonAgileRoleAssignment.StartDate),
                nameof(PersonAgileRoleAssignment.EndDate)
            },
            personIndex.FindAnnotation("SqlServer:Include")?.Value as string[]);

        var roleIndex = Assert.Single(entity.GetIndexes(), index =>
            index.Properties.Select(property => property.Name)
                .SequenceEqual(new[]
                {
                    nameof(PersonAgileRoleAssignment.AgileRoleId),
                    nameof(BaseEntity.IsDeleted),
                    nameof(PersonAgileRoleAssignment.Status)
                }));
        Assert.Equal("IX_PersonAgileRoleAssignment_Role", roleIndex.GetDatabaseName());
        Assert.Equal(
            new[]
            {
                nameof(PersonAgileRoleAssignment.PersonId),
                nameof(PersonAgileRoleAssignment.TribeId),
                nameof(PersonAgileRoleAssignment.SquadId),
                nameof(PersonAgileRoleAssignment.ChapterId),
                nameof(PersonAgileRoleAssignment.GuildId)
            },
            roleIndex.FindAnnotation("SqlServer:Include")?.Value as string[]);
        Assert.Contains(entity.GetIndexes(), index =>
            index.IsUnique
            && index.Properties.Select(property => property.Name)
                .SequenceEqual(new[] { nameof(PublicEntity.PublicId) }));
        Assert.Contains(entity.GetIndexes(), index => !index.IsUnique && index.GetDatabaseName() == "IX_PersonAgileRoleAssignment_PersonTribeRole");
        var activeSquad = Assert.Single(entity.GetIndexes().Where(index => index.GetDatabaseName() == "IX_PersonAgileRoleAssignment_PersonSquadRole"));
        Assert.False(activeSquad.IsUnique);
        Assert.Equal(
            new[] { nameof(PersonAgileRoleAssignment.PersonId), nameof(PersonAgileRoleAssignment.SquadId), nameof(PersonAgileRoleAssignment.AgileRoleId), nameof(PersonAgileRoleAssignment.StartDate), nameof(PersonAgileRoleAssignment.EndDate) },
            activeSquad.Properties.Select(property => property.Name));
        Assert.Contains(entity.GetIndexes(), index => !index.IsUnique && index.GetDatabaseName() == "IX_PersonAgileRoleAssignment_PersonChapterRole");
        Assert.Contains(entity.GetIndexes(), index => !index.IsUnique && index.GetDatabaseName() == "IX_PersonAgileRoleAssignment_PersonGuildRole");
        Assert.Contains(entity.GetIndexes(), index => index.GetDatabaseName() == "IX_PersonAgileRoleAssignment_ExecutionQueueItemId");
        var requestedByIndex = Assert.Single(entity.GetIndexes().Where(index =>
            index.GetDatabaseName() == "IX_PersonAgileRoleAssignment_RequestedBySysUserId"));
        Assert.False(requestedByIndex.IsUnique);
        Assert.Null(requestedByIndex.GetFilter());
        Assert.DoesNotContain(entity.GetIndexes(), index =>
            index.GetDatabaseName() == "UX_PersonAgileRoleAssignment_RestoredFromPersonAgileRoleAssignmentId");
    }

    [Fact]
    public void PersonAgileRoleAssignmentDdlIsOwnedByTheEfMigration()
    {
        var root = FindRepositoryRoot();
        var rawSql = File.ReadAllText(Path.Combine(root, "backend", "src", "SATAxis.Infrastructure", "Migrations", "20260731003703_SchemaChange001.RawSql.cs"));
        var migration = File.ReadAllText(Path.Combine(root, "backend", "src", "SATAxis.Infrastructure", "Migrations", "20260731003703_SchemaChange001.cs"));

        Assert.DoesNotContain("CREATE TABLE sataxis.PersonAgileRoleAssignment", rawSql, StringComparison.Ordinal);
        Assert.DoesNotContain("DROP TABLE sataxis.PersonAgileRoleAssignment", rawSql, StringComparison.Ordinal);
        Assert.DoesNotContain("CREATE INDEX IX_PersonAgileRoleAssignment_", rawSql, StringComparison.Ordinal);
        Assert.Contains("name: \"PersonAgileRoleAssignment\"", migration, StringComparison.Ordinal);
        Assert.Contains("name: \"IX_PersonAgileRoleAssignment_Person\"", migration, StringComparison.Ordinal);
        Assert.Contains("name: \"IX_PersonAgileRoleAssignment_Role\"", migration, StringComparison.Ordinal);
        Assert.Contains("name: \"IX_PersonAgileRoleAssignment_PersonSquadRole\"", migration, StringComparison.Ordinal);
        Assert.Contains("columns: new[] { \"PersonId\", \"SquadId\", \"AgileRoleId\", \"StartDate\", \"EndDate\" }", migration, StringComparison.Ordinal);
        Assert.Contains("CK_PersonAgileRoleAssignment_Structure", migration, StringComparison.Ordinal);
        Assert.Contains("CK_PersonAgileRoleAssignment_RemovalLifecycle", migration, StringComparison.Ordinal);
        Assert.Contains("RemovalRequestedAt = table.Column<DateTimeOffset>", migration, StringComparison.Ordinal);
        Assert.Contains("RemovalCompletedAt = table.Column<DateTimeOffset>", migration, StringComparison.Ordinal);
        Assert.Contains("RemovalFailedAt = table.Column<DateTimeOffset>", migration, StringComparison.Ordinal);
        Assert.Contains("FK_PersonAgileRoleAssignment_AgileRole", migration, StringComparison.Ordinal);
        Assert.Contains("FK_PersonAgileRoleAssignment_ExecutionQueueItem", migration, StringComparison.Ordinal);
        Assert.Contains("name: \"IX_PersonAgileRoleAssignment_ExecutionQueueItemId\"", migration, StringComparison.Ordinal);
        Assert.Contains("FK_PersonAgileRoleAssignment_RequestedBySysUser", migration, StringComparison.Ordinal);
        Assert.Contains("name: \"IX_PersonAgileRoleAssignment_RequestedBySysUserId\"", migration, StringComparison.Ordinal);
        Assert.DoesNotContain("LastCertificationAt", migration, StringComparison.Ordinal);
        Assert.DoesNotContain("RestoredFromPersonAgileRoleAssignmentId", migration, StringComparison.Ordinal);
        Assert.DoesNotContain("FK_PersonAgileRoleAssignment_RestoredFromPersonAgileRoleAssignment", migration, StringComparison.Ordinal);
        Assert.DoesNotContain("UX_PersonAgileRoleAssignment_RestoredFromPersonAgileRoleAssignmentId", migration, StringComparison.Ordinal);
    }

    [Fact]
    public void PersonAgileRoleAssignmentSqlDoesNotReferenceRemovedLegacyRoleAndResponsibleColumns()
    {
        var root = FindRepositoryRoot();
        var governanceStore = File.ReadAllText(Path.Combine(root, "backend", "src", "SATAxis.Infrastructure", "Services", "AgileGovernanceStore.cs"));
        var operationalStore = File.ReadAllText(Path.Combine(root, "backend", "src", "SATAxis.Infrastructure", "Services", "PlatformOperationalReadStore.cs"));
        var accessImpact = File.ReadAllText(Path.Combine(root, "backend", "src", "SATAxis.Infrastructure", "Services", "AccessImpactService.cs"));

        Assert.DoesNotContain("a.FunctionalOwnerDisplayName", governanceStore, StringComparison.Ordinal);
        Assert.DoesNotContain("a.TribeRole", governanceStore, StringComparison.Ordinal);
        Assert.DoesNotContain("a.SquadRole", governanceStore, StringComparison.Ordinal);
        Assert.DoesNotContain("ResponsiblePersonDisplayName", governanceStore, StringComparison.Ordinal);
        Assert.DoesNotContain("PersonAgileRoleAssignment(PersonId,EmployeeNumber,PersonDisplayName,TribeId,TribeCode,TribeName,SquadId,SquadCode,SquadName,ChapterId,ChapterCode,ChapterName,GuildId,GuildCode,GuildName,AgileRoleId,AgileRoleCode,AgileRoleName,ResponsiblePersonDisplayName,FunctionalOwnerDisplayName", governanceStore, StringComparison.Ordinal);
        Assert.DoesNotContain("ResponsiblePersonDisplayName, FunctionalOwnerDisplayName", operationalStore, StringComparison.Ordinal);
        Assert.DoesNotContain("TribeRole", operationalStore, StringComparison.Ordinal);
        Assert.DoesNotContain("SquadRole", operationalStore, StringComparison.Ordinal);
        Assert.DoesNotContain("FunctionalOwnerDisplayName=COALESCE", accessImpact, StringComparison.Ordinal);
        Assert.DoesNotContain("a.LastCertificationAt", governanceStore, StringComparison.Ordinal);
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
