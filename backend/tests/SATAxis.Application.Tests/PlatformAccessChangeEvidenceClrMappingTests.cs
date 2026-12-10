using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class PlatformAccessChangeEvidenceClrMappingTests
{
    [Fact]
    public void PlatformAccessChangeEvidenceOwnsItsTableAndHistoricalRelationships()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer("Server=(localdb)\\mssqllocaldb;Database=SATAxisPlatformAccessChangeEvidenceClrMapping;Trusted_Connection=True;TrustServerCertificate=True")
            .Options;

        using var db = new SataxisDbContext(options);
        var entity = db.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(PlatformAccessChangeEvidence));

        Assert.NotNull(entity);
        Assert.Equal("PlatformAccessChangeEvidence", entity!.GetTableName());
        Assert.False(entity.IsTableExcludedFromMigrations());
        Assert.True(typeof(BaseEntity).IsAssignableFrom(typeof(PlatformAccessChangeEvidence)));
        Assert.Equal(ValueGenerated.OnAdd, entity.FindProperty(nameof(BaseEntity.Id))!.ValueGenerated);
        Assert.Null(entity.FindProperty(nameof(PublicEntity.PublicId)));
        Assert.Equal("SYSUTCDATETIME()", entity.FindProperty(nameof(BaseEntity.CreatedAt))!.GetDefaultValueSql());
        Assert.Equal(false, entity.FindProperty(nameof(BaseEntity.IsDeleted))!.GetDefaultValue());
        Assert.Equal(32, entity.FindProperty(nameof(PlatformAccessChangeEvidence.Operation))!.GetMaxLength());
        Assert.Equal(64, entity.FindProperty(nameof(PlatformAccessChangeEvidence.PlatformType))!.GetMaxLength());
        Assert.Equal(1000, entity.FindProperty(nameof(PlatformAccessChangeEvidence.Target))!.GetMaxLength());
        Assert.Equal(128, entity.FindProperty(nameof(PlatformAccessChangeEvidence.CommandHash))!.GetMaxLength());
        Assert.Equal("{}", entity.FindProperty(nameof(PlatformAccessChangeEvidence.RequestJson))!.GetDefaultValue());
        Assert.Equal("{}", entity.FindProperty(nameof(PlatformAccessChangeEvidence.ResultJson))!.GetDefaultValue());
        Assert.Equal("{}", entity.FindProperty(nameof(PlatformAccessChangeEvidence.VerificationJson))!.GetDefaultValue());
        Assert.Equal("Pending", entity.FindProperty(nameof(PlatformAccessChangeEvidence.Status))!.GetDefaultValue());
        Assert.Equal("SYSUTCDATETIME()", entity.FindProperty(nameof(PlatformAccessChangeEvidence.StartedAt))!.GetDefaultValueSql());
        Assert.Equal(ValueGenerated.OnAddOrUpdate, entity.FindProperty(nameof(BaseEntity.RowVersion))!.ValueGenerated);
        Assert.True(entity.FindProperty(nameof(BaseEntity.RowVersion))!.IsConcurrencyToken);
        Assert.All(
            new[]
            {
                nameof(PlatformAccessChangeEvidence.ExecutionQueueItemId),
                nameof(PlatformAccessChangeEvidence.AccessRemediationTaskId),
                nameof(PlatformAccessChangeEvidence.ConnectorId),
                nameof(PlatformAccessChangeEvidence.PersonId),
                nameof(PlatformAccessChangeEvidence.AccountId),
                nameof(PlatformAccessChangeEvidence.TechnicalRoleId),
                nameof(PlatformAccessChangeEvidence.TechnicalPermissionId)
            },
            property => Assert.True(entity.FindProperty(property)!.IsNullable));
        Assert.Equal(10, entity.GetForeignKeys().Count());
        AssertOptionalForeignKey<ExecutionQueueItem>(entity, nameof(PlatformAccessChangeEvidence.ExecutionQueueItemId));
        AssertOptionalForeignKey<AccessRemediationTask>(entity, nameof(PlatformAccessChangeEvidence.AccessRemediationTaskId));
        AssertOptionalForeignKey<Connector>(entity, nameof(PlatformAccessChangeEvidence.ConnectorId));
        AssertOptionalForeignKey<Person>(entity, nameof(PlatformAccessChangeEvidence.PersonId));
        AssertOptionalForeignKey<Account>(entity, nameof(PlatformAccessChangeEvidence.AccountId));
        AssertOptionalForeignKey<TechnicalRole>(entity, nameof(PlatformAccessChangeEvidence.TechnicalRoleId));
        AssertOptionalForeignKey<TechnicalPermission>(entity, nameof(PlatformAccessChangeEvidence.TechnicalPermissionId));

        var queueIndex = Assert.Single(entity.GetIndexes(), index =>
            index.Properties.Select(property => property.Name)
                .SequenceEqual(new[]
                {
                    nameof(PlatformAccessChangeEvidence.ExecutionQueueItemId),
                    nameof(PlatformAccessChangeEvidence.StartedAt)
                }));
        Assert.NotNull(queueIndex.IsDescending);
        Assert.True(queueIndex.IsDescending!.SequenceEqual(new[] { false, true }));
        Assert.Null(queueIndex.GetFilter());
        Assert.Equal(
            new[]
            {
                nameof(PlatformAccessChangeEvidence.Status),
                nameof(PlatformAccessChangeEvidence.ConnectorId),
                nameof(PlatformAccessChangeEvidence.PersonId),
                nameof(PlatformAccessChangeEvidence.AccountId),
                nameof(PlatformAccessChangeEvidence.Operation),
                nameof(PlatformAccessChangeEvidence.PlatformType)
            },
            queueIndex.FindAnnotation("SqlServer:Include")?.Value as string[]);
        AssertUnfilteredSimpleIndex(entity, nameof(PlatformAccessChangeEvidence.AccessRemediationTaskId));
        AssertUnfilteredSimpleIndex(entity, nameof(PlatformAccessChangeEvidence.ConnectorId));
        AssertUnfilteredSimpleIndex(entity, nameof(PlatformAccessChangeEvidence.PersonId));
        AssertUnfilteredSimpleIndex(entity, nameof(PlatformAccessChangeEvidence.AccountId));
        AssertUnfilteredSimpleIndex(entity, nameof(PlatformAccessChangeEvidence.TechnicalRoleId));
        AssertUnfilteredSimpleIndex(entity, nameof(PlatformAccessChangeEvidence.TechnicalPermissionId));
        Assert.DoesNotContain(entity.GetIndexes(), index =>
            index.Properties.Any(property => property.Name == nameof(PublicEntity.PublicId)));
    }

    [Fact]
    public void PlatformAccessChangeEvidenceDdlIsOwnedByTheEfMigration()
    {
        var root = FindRepositoryRoot();
        var rawSql = File.ReadAllText(Path.Combine(root, "backend", "src", "SATAxis.Infrastructure", "Migrations", "20260731003703_SchemaChange001.RawSql.cs"));
        var migration = File.ReadAllText(Path.Combine(root, "backend", "src", "SATAxis.Infrastructure", "Migrations", "20260731003703_SchemaChange001.cs"));

        Assert.DoesNotContain("CREATE TABLE sataxis.PlatformAccessChangeEvidence", rawSql, StringComparison.Ordinal);
        Assert.DoesNotContain("DROP TABLE sataxis.PlatformAccessChangeEvidence", rawSql, StringComparison.Ordinal);
        Assert.DoesNotContain("CREATE INDEX IX_PlatformAccessChangeEvidence_ExecutionQueueItem", rawSql, StringComparison.Ordinal);
        Assert.Contains("name: \"PlatformAccessChangeEvidence\"", migration, StringComparison.Ordinal);
        Assert.Contains("name: \"IX_PlatformAccessChangeEvidence_ExecutionQueueItem\"", migration, StringComparison.Ordinal);
    }

    private static void AssertOptionalForeignKey<TPrincipal>(
        IEntityType entity,
        string propertyName
    )
    {
        var foreignKey = Assert.Single(entity.GetForeignKeys(), candidate =>
            candidate.PrincipalEntityType.ClrType == typeof(TPrincipal)
            && candidate.Properties.Count == 1
            && candidate.Properties[0].Name == propertyName);
        Assert.False(foreignKey.IsRequired);
        Assert.Equal(DeleteBehavior.NoAction, foreignKey.DeleteBehavior);
    }

    private static void AssertUnfilteredSimpleIndex(
        IEntityType entity,
        string propertyName
    )
    {
        var index = Assert.Single(entity.GetIndexes(), candidate =>
            candidate.Properties.Count == 1
            && candidate.Properties[0].Name == propertyName);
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
