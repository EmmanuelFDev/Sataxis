using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class AccessChangeEntitySnapshotClrMappingTests
{
    [Fact]
    public void AccessChangeEntitySnapshotOwnsItsTableWithOneHistoricalSnapshotPerTask()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer("Server=(localdb)\\mssqllocaldb;Database=SATAxisAccessChangeSnapshotClrMapping;Trusted_Connection=True;TrustServerCertificate=True")
            .Options;

        using var db = new SataxisDbContext(options);
        var entity = db.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(AccessChangeEntitySnapshot));

        Assert.NotNull(entity);
        Assert.Equal("AccessChangeEntitySnapshot", entity!.GetTableName());
        Assert.False(entity.IsTableExcludedFromMigrations());
        Assert.False(typeof(BaseEntity).IsAssignableFrom(typeof(AccessChangeEntitySnapshot)));
        Assert.Equal(ValueGenerated.OnAdd, entity.FindProperty(nameof(AccessChangeEntitySnapshot.Id))!.ValueGenerated);
        Assert.Null(entity.FindProperty(nameof(PublicEntity.PublicId)));
        Assert.Equal(64, entity.FindProperty(nameof(AccessChangeEntitySnapshot.EntityType))!.GetMaxLength());
        Assert.Equal("{}", entity.FindProperty(nameof(AccessChangeEntitySnapshot.BeforeJson))!.GetDefaultValue());
        Assert.Equal("{}", entity.FindProperty(nameof(AccessChangeEntitySnapshot.AfterJson))!.GetDefaultValue());
        Assert.Equal("{}", entity.FindProperty(nameof(AccessChangeEntitySnapshot.ReversalJson))!.GetDefaultValue());
        Assert.Equal(32, entity.FindProperty(nameof(AccessChangeEntitySnapshot.Status))!.GetMaxLength());
        Assert.Equal(AccessChangeSnapshotStatuses.PendingApproval, entity.FindProperty(nameof(AccessChangeEntitySnapshot.Status))!.GetDefaultValue());
        Assert.Equal("SYSUTCDATETIME()", entity.FindProperty(nameof(AccessChangeEntitySnapshot.CreatedAt))!.GetDefaultValueSql());
        Assert.Equal(false, entity.FindProperty(nameof(AccessChangeEntitySnapshot.IsDeleted))!.GetDefaultValue());
        Assert.Equal(ValueGenerated.OnAddOrUpdate, entity.FindProperty(nameof(AccessChangeEntitySnapshot.RowVersion))!.ValueGenerated);
        Assert.True(entity.FindProperty(nameof(AccessChangeEntitySnapshot.RowVersion))!.IsConcurrencyToken);
        var foreignKeys = entity.GetForeignKeys().ToArray();
        Assert.Equal(2, foreignKeys.Length);
        var taskForeignKey = Assert.Single(foreignKeys, x =>
            Assert.Single(x.Properties).Name == nameof(AccessChangeEntitySnapshot.ExecutionQueueItemId));
        Assert.Equal(typeof(ExecutionQueueItem), taskForeignKey.PrincipalEntityType.ClrType);
        Assert.True(taskForeignKey.IsRequired);
        Assert.Equal(DeleteBehavior.NoAction, taskForeignKey.DeleteBehavior);
        var rebasedForeignKey = Assert.Single(foreignKeys, x =>
            Assert.Single(x.Properties).Name == nameof(AccessChangeEntitySnapshot.RebasedFromExecutionQueueItemId));
        Assert.Equal(typeof(ExecutionQueueItem), rebasedForeignKey.PrincipalEntityType.ClrType);
        Assert.False(rebasedForeignKey.IsRequired);
        Assert.Equal(DeleteBehavior.NoAction, rebasedForeignKey.DeleteBehavior);

        var indexes = entity.GetIndexes().ToArray();
        Assert.Equal(2, indexes.Length);
        var taskIndex = Assert.Single(indexes, x =>
            Assert.Single(x.Properties).Name == nameof(AccessChangeEntitySnapshot.ExecutionQueueItemId));
        Assert.True(taskIndex.IsUnique);
        Assert.Null(taskIndex.GetFilter());
        var rebasedIndex = Assert.Single(indexes, x =>
            Assert.Single(x.Properties).Name == nameof(AccessChangeEntitySnapshot.RebasedFromExecutionQueueItemId));
        Assert.False(rebasedIndex.IsUnique);
        Assert.Null(rebasedIndex.GetFilter());
    }

    [Fact]
    public void AccessChangeEntitySnapshotDdlIsOwnedByTheEfMigration()
    {
        var root = FindRepositoryRoot();
        var rawSql = File.ReadAllText(Path.Combine(root, "backend", "src", "SATAxis.Infrastructure", "Migrations", "20260731003703_SchemaChange001.RawSql.cs"));
        var migration = File.ReadAllText(Path.Combine(root, "backend", "src", "SATAxis.Infrastructure", "Migrations", "20260731003703_SchemaChange001.cs"));
        var service = File.ReadAllText(Path.Combine(root, "backend", "src", "SATAxis.Infrastructure", "Operations", "AccessChangeTaskApplicationService.cs"));

        Assert.DoesNotContain("CREATE TABLE sataxis.AccessChangeEntitySnapshot", rawSql, StringComparison.Ordinal);
        Assert.DoesNotContain("DROP TABLE sataxis.AccessChangeEntitySnapshot", rawSql, StringComparison.Ordinal);
        Assert.Contains("name: \"AccessChangeEntitySnapshot\"", migration, StringComparison.Ordinal);
        Assert.Contains("FK_AccessChangeEntitySnapshot_ExecutionQueueItem", migration, StringComparison.Ordinal);
        Assert.Contains("FK_AccessChangeEntitySnapshot_RebasedFromExecutionQueueItem", migration, StringComparison.Ordinal);
        Assert.Contains("UX_AccessChangeEntitySnapshot_ExecutionQueueItem", migration, StringComparison.Ordinal);
        Assert.DoesNotContain("UX_AccessChangeEntitySnapshot_ExecutionQueueItem_Active", migration, StringComparison.Ordinal);
        Assert.Contains("FirstOrDefaultAsync(x => x.ExecutionQueueItemId == taskId, cancellationToken)", service, StringComparison.Ordinal);
        Assert.Contains("La fotografía histórica eliminada no puede reutilizarse.", service, StringComparison.Ordinal);
    }

    [Fact]
    public void AccessChangeEntitySnapshotDefinesTheGovernedLifecycle()
    {
        Assert.Equal("PendingApproval", AccessChangeSnapshotStatuses.PendingApproval);
        Assert.Equal("PendingExecution", AccessChangeSnapshotStatuses.PendingExecution);
        Assert.Equal("Scheduled", AccessChangeSnapshotStatuses.Scheduled);
        Assert.Equal("Running", AccessChangeSnapshotStatuses.Running);
        Assert.Equal("Applied", AccessChangeSnapshotStatuses.Applied);
        Assert.Equal("Failed", AccessChangeSnapshotStatuses.Failed);
        Assert.Equal("Cancelled", AccessChangeSnapshotStatuses.Cancelled);
        Assert.Equal("Reverted", AccessChangeSnapshotStatuses.Reverted);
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
