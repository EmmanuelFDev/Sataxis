using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class ConnectorRelationalIntegrityTests
{
    [Fact]
    public void ObservedConnectorDataKeepsOptionalNoActionForeignKeysAndUnfilteredIndexes()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer("Server=(localdb)\\mssqllocaldb;Database=SATAxisConnectorRelationalIntegrity;Trusted_Connection=True;TrustServerCertificate=True")
            .Options;

        using var db = new SataxisDbContext(options);
        var model = db.GetService<IDesignTimeModel>().Model;

        AssertRequiredNoActionForeignKeyAndIndex<TechnicalConnection, TechnicalPlatform>(
            model, nameof(TechnicalConnection.TechnicalPlatformId), "FK_TechnicalConnection_TechnicalPlatform");
        AssertRequiredNoActionForeignKeyAndIndex<Connector, TechnicalConnection>(
            model, nameof(Connector.TechnicalConnectionId), "FK_Connector_TechnicalConnection");
        AssertRequiredNoActionForeignKeyAndIndex<ConnectorRun, TechnicalPlatform>(
            model, nameof(ConnectorRun.TechnicalPlatformId), "FK_ConnectorRun_TechnicalPlatform");
        AssertRequiredNoActionForeignKeyAndIndex<ConnectorRawSnapshot, ConnectorRun>(
            model, nameof(ConnectorRawSnapshot.ConnectorRunId), "FK_ConnectorRawSnapshot_ConnectorRun");
        Assert.Null(model.FindEntityType(typeof(ConnectorRawSnapshot))!.FindProperty("TechnicalPlatformId"));
        AssertOptionalNoActionForeignKeyAndIndex<DetectedAccount, Person>(
            model, nameof(DetectedAccount.PersonId), "FK_DetectedAccount_Person");
        var detectedAccount = model.FindEntityType(typeof(DetectedAccount))!;
        Assert.Null(detectedAccount.FindProperty("TechnicalPlatformId"));
        var runForeignKey = Assert.Single(detectedAccount.GetForeignKeys(), x => x.PrincipalEntityType.ClrType == typeof(ConnectorRun));
        Assert.True(runForeignKey.IsRequired);
        Assert.Equal(DeleteBehavior.NoAction, runForeignKey.DeleteBehavior);
        Assert.Equal("FK_DetectedAccount_ConnectorRun", runForeignKey.GetConstraintName());
        Assert.Contains(detectedAccount.GetIndexes(), x => x.Properties.Select(p => p.Name)
            .SequenceEqual(new[] { nameof(DetectedAccount.ConnectorRunId), nameof(DetectedAccount.Username) }));
        AssertOptionalNoActionForeignKeyAndIndex<DetectedTechnicalAccess, Person>(
            model, nameof(DetectedTechnicalAccess.PersonId), "FK_DetectedTechnicalAccess_Person");
        AssertOptionalNoActionForeignKeyAndIndex<DetectedTechnicalAccess, TechnicalPlatform>(
            model, nameof(DetectedTechnicalAccess.TechnicalPlatformId), "FK_DetectedTechnicalAccess_TechnicalPlatform");
        AssertOptionalNoActionForeignKeyAndIndex<DetectedTechnicalAccess, BusinessApplication>(
            model, nameof(DetectedTechnicalAccess.BusinessApplicationId), "FK_DetectedTechnicalAccess_BusinessApplication");
        AssertOptionalNoActionForeignKeyAndIndex<AccessReconciliationResult, Person>(
            model, nameof(AccessReconciliationResult.PersonId), "FK_AccessReconciliationResult_Person");
        AssertOptionalNoActionForeignKeyAndIndex<AccessReconciliationResult, Account>(
            model, nameof(AccessReconciliationResult.AccountId), "FK_AccessReconciliationResult_Account");
        AssertOptionalNoActionForeignKeyAndIndex<AccessReconciliationResult, TechnicalPlatform>(
            model, nameof(AccessReconciliationResult.TechnicalPlatformId), "FK_AccessReconciliationResult_TechnicalPlatform");
        AssertOptionalNoActionForeignKeyAndIndex<AccessReconciliationResult, BusinessApplication>(
            model, nameof(AccessReconciliationResult.BusinessApplicationId), "FK_AccessReconciliationResult_BusinessApplication");
        AssertOptionalNoActionForeignKeyAndIndex<AccessReconciliationResult, TechnicalRole>(
            model, nameof(AccessReconciliationResult.TechnicalRoleId), "FK_AccessReconciliationResult_TechnicalRole");
        AssertOptionalNoActionForeignKeyAndIndex<AccessReconciliationResult, TechnicalPermission>(
            model, nameof(AccessReconciliationResult.TechnicalPermissionId), "FK_AccessReconciliationResult_TechnicalPermission");
    }

    [Fact]
    public void InitialSchemaArtifactsContainTheConfirmedForeignKeys()
    {
        var root = FindRepositoryRoot();
        var migration = File.ReadAllText(Path.Combine(root, "backend", "src", "SATAxis.Infrastructure", "Migrations", "20260731003703_SchemaChange001.cs"));
        var designer = File.ReadAllText(Path.Combine(root, "backend", "src", "SATAxis.Infrastructure", "Migrations", "20260731003703_SchemaChange001.Designer.cs"));
        var snapshot = File.ReadAllText(Path.Combine(root, "backend", "src", "SATAxis.Infrastructure", "Migrations", "SataxisDbContextModelSnapshot.cs"));

        var constraints = new[]
        {
            "FK_TechnicalConnection_TechnicalPlatform",
            "FK_Connector_TechnicalConnection",
            "FK_ConnectorRun_TechnicalPlatform",
            "FK_ConnectorRawSnapshot_ConnectorRun",
            "FK_DetectedAccount_Person",
            "FK_DetectedTechnicalAccess_Person",
            "FK_DetectedTechnicalAccess_TechnicalPlatform",
            "FK_DetectedTechnicalAccess_BusinessApplication",
            "FK_AccessReconciliationResult_Person",
            "FK_AccessReconciliationResult_Account",
            "FK_AccessReconciliationResult_TechnicalPlatform",
            "FK_AccessReconciliationResult_BusinessApplication",
            "FK_AccessReconciliationResult_TechnicalRole",
            "FK_AccessReconciliationResult_TechnicalPermission"
        };

        Assert.All(constraints, constraint =>
        {
            Assert.Contains($"name: \"{constraint}\"", migration, StringComparison.Ordinal);
            Assert.Contains($".HasConstraintName(\"{constraint}\")", designer, StringComparison.Ordinal);
            Assert.Contains($".HasConstraintName(\"{constraint}\")", snapshot, StringComparison.Ordinal);
        });
    }

    private static void AssertOptionalNoActionForeignKeyAndIndex<TDependent, TPrincipal>(
        IModel model,
        string propertyName,
        string constraintName
    )
        where TDependent : class
        where TPrincipal : class
    {
        var entity = model.FindEntityType(typeof(TDependent))!;
        var foreignKey = Assert.Single(entity.GetForeignKeys(), candidate =>
            candidate.PrincipalEntityType.ClrType == typeof(TPrincipal)
            && candidate.Properties.Count == 1
            && candidate.Properties[0].Name == propertyName);
        Assert.False(foreignKey.IsRequired);
        Assert.Equal(DeleteBehavior.NoAction, foreignKey.DeleteBehavior);
        Assert.Equal(constraintName, foreignKey.GetConstraintName());

        var index = Assert.Single(entity.GetIndexes(), candidate =>
            candidate.Properties.Count == 1
            && candidate.Properties[0].Name == propertyName);
        Assert.False(index.IsUnique);
        Assert.Null(index.GetFilter());
    }

    private static void AssertRequiredNoActionForeignKeyAndIndex<TDependent, TPrincipal>(
        IModel model,
        string propertyName,
        string constraintName
    )
        where TDependent : class
        where TPrincipal : class
    {
        var entity = model.FindEntityType(typeof(TDependent))!;
        var foreignKey = Assert.Single(entity.GetForeignKeys(), candidate =>
            candidate.PrincipalEntityType.ClrType == typeof(TPrincipal)
            && candidate.Properties.Count == 1
            && candidate.Properties[0].Name == propertyName);
        Assert.True(foreignKey.IsRequired);
        Assert.Equal(DeleteBehavior.NoAction, foreignKey.DeleteBehavior);
        Assert.Equal(constraintName, foreignKey.GetConstraintName());
        Assert.Contains(entity.GetIndexes(), candidate =>
            candidate.Properties.Count == 1 && candidate.Properties[0].Name == propertyName);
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
