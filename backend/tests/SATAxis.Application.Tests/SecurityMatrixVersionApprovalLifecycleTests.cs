using System.Reflection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Api.Controllers;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Application.Tests;

public sealed class SecurityMatrixVersionApprovalLifecycleTests
{
    [Fact]
    public void VersionAndApprovalUseTheExpectedHistoricalForeignKeysAndIndexes()
    {
        using var db = CreateDbContext();
        var version = db.Model.FindEntityType(typeof(SecurityMatrixVersion))!;
        var approval = db.Model.FindEntityType(typeof(SecurityMatrixApproval))!;

        AssertForeignKey<SecurityMatrix>(
            version,
            nameof(SecurityMatrixVersion.SecurityMatrixId),
            isRequired: true,
            "FK_SecurityMatrixVersion_SecurityMatrix_SecurityMatrixId");
        AssertCompositeForeignKey<SecurityMatrixVersion>(
            version,
            new[]
            {
                nameof(SecurityMatrixVersion.CreatedFromVersionId),
                nameof(SecurityMatrixVersion.SecurityMatrixId)
            },
            new[]
            {
                nameof(SecurityMatrixVersion.Id),
                nameof(SecurityMatrixVersion.SecurityMatrixId)
            },
            isRequired: false,
            "FK_SecurityMatrixVersion_SecurityMatrixVersion_CreatedFromVersionId_SecurityMatrixId");
        AssertForeignKey<SysUser>(
            version,
            nameof(SecurityMatrixVersion.SubmittedBySysUserId),
            isRequired: false,
            "FK_SecurityMatrixVersion_SubmittedBySysUser");
        AssertForeignKey<SysUser>(
            version,
            nameof(SecurityMatrixVersion.ApprovedBySysUserId),
            isRequired: false,
            "FK_SecurityMatrixVersion_ApprovedBySysUser");
        AssertForeignKey<SysUser>(
            version,
            nameof(SecurityMatrixVersion.PublishedBySysUserId),
            isRequired: false,
            "FK_SecurityMatrixVersion_PublishedBySysUser");
        AssertForeignKey<SecurityMatrix>(
            approval,
            nameof(SecurityMatrixApproval.SecurityMatrixId),
            isRequired: true,
            "FK_SecurityMatrixApproval_SecurityMatrix_SecurityMatrixId");
        AssertCompositeForeignKey<SecurityMatrixVersion>(
            approval,
            new[]
            {
                nameof(SecurityMatrixApproval.SecurityMatrixVersionId),
                nameof(SecurityMatrixApproval.SecurityMatrixId)
            },
            new[]
            {
                nameof(SecurityMatrixVersion.Id),
                nameof(SecurityMatrixVersion.SecurityMatrixId)
            },
            isRequired: true,
            "FK_SecurityMatrixApproval_SecurityMatrixVersion_SecurityMatrixVersionId_SecurityMatrixId");
        AssertForeignKey<SysUser>(
            approval,
            nameof(SecurityMatrixApproval.ApproverSysUserId),
            isRequired: true,
            "FK_SecurityMatrixApproval_SysUser_ApproverSysUserId");

        AssertIndex(
            version,
            isUnique: true,
            nameof(SecurityMatrixVersion.SecurityMatrixId),
            nameof(SecurityMatrixVersion.VersionNumber));
        AssertIndex(
            version,
            isUnique: false,
            nameof(SecurityMatrixVersion.CreatedFromVersionId),
            nameof(SecurityMatrixVersion.SecurityMatrixId));
        AssertIndex(version, isUnique: false, nameof(SecurityMatrixVersion.SubmittedBySysUserId));
        AssertIndex(version, isUnique: false, nameof(SecurityMatrixVersion.ApprovedBySysUserId));
        AssertIndex(version, isUnique: false, nameof(SecurityMatrixVersion.PublishedBySysUserId));
        AssertIndex(approval, isUnique: false, nameof(SecurityMatrixApproval.SecurityMatrixId));
        AssertIndex(
            approval,
            isUnique: false,
            nameof(SecurityMatrixApproval.SecurityMatrixVersionId),
            nameof(SecurityMatrixApproval.SecurityMatrixId));
        AssertIndex(approval, isUnique: false, nameof(SecurityMatrixApproval.ApproverSysUserId));
    }

    [Fact]
    [Trait("Category", "LegacyFrontendSourceInspection")]
    public void VersionAndApprovalHaveNoIndependentDeletionOrGovernanceSurface()
    {
        Assert.Null(ModelActionExecutionPolicies.Find(nameof(SecurityMatrixVersion), ExecutionOperationTypes.Delete));
        Assert.Null(ModelActionExecutionPolicies.Find(nameof(SecurityMatrixApproval), ExecutionOperationTypes.Delete));

        var methods = typeof(SecurityMatrixVersionsController)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
        Assert.Equal(new[] { "Get", "List" }, methods.Select(method => method.Name).OrderBy(name => name));
        Assert.DoesNotContain(methods, HasMutationAttribute);

        var root = FindRepositoryRoot();
        var controller = File.ReadAllText(Path.Combine(
            root, "backend", "src", "SATAxis.Api", "Controllers", "SecurityMatrixVersionsController.cs"));
        var contractsDirectory = Path.Combine(
            root,
            "backend",
            "src",
            "SATAxis.Application",
            "Matrices"
        );
        var contractFiles = new[]
        {
            "MatrixTemplateResponse.cs",
            "SaveMatrixTemplateRequest.cs",
            "MatrixTemplateFieldResponse.cs",
            "SaveMatrixTemplateFieldRequest.cs",
            "SecurityMatrixResponse.cs",
            "SaveSecurityMatrixRequest.cs",
            "SecurityMatrixVersionResponse.cs",
            "SecurityMatrixRowResponse.cs",
            "SecurityMatrixApprovalResponse.cs",
            "IMatrixPublicBoundaryService.cs",
        };
        var contracts = string.Concat(
            contractFiles.Select(fileName =>
                File.ReadAllText(
                    Path.Combine(
                        contractsDirectory,
                        fileName
                    )
                )
            )
        );
        var boundary = File.ReadAllText(Path.Combine(
            root, "backend", "src", "SATAxis.Infrastructure", "Operations", "MatrixPublicBoundaryService.cs"));
        var frontend = File.ReadAllText(Path.Combine(root, "frontend", "src", "pages", "MatrixPage.tsx"));

        Assert.DoesNotContain("SaveSecurityMatrixVersionRequest", controller, StringComparison.Ordinal);
        Assert.DoesNotContain("SaveSecurityMatrixVersionRequest", contracts, StringComparison.Ordinal);
        Assert.DoesNotContain("ResolveVersionWriteAsync", boundary, StringComparison.Ordinal);
        Assert.Contains("api.list<MatrixVersion>('securitymatrixversions'", frontend, StringComparison.Ordinal);
        Assert.DoesNotContain("api.delete('securitymatrixversions'", frontend, StringComparison.Ordinal);
        Assert.DoesNotContain("api.create('securitymatrixversions'", frontend, StringComparison.Ordinal);
        Assert.DoesNotContain("api.update('securitymatrixversions'", frontend, StringComparison.Ordinal);
    }

    [Fact]
    public void InitialSchemaAndModelArtifactsContainTheEightHistoricalForeignKeys()
    {
        var root = FindRepositoryRoot();
        var migrationPath = Path.Combine(
            root,
            "backend",
            "src",
            "SATAxis.Infrastructure",
            "Migrations",
            "20260731003703_SchemaChange001.cs");
        var designerPath = Path.Combine(
            root,
            "backend",
            "src",
            "SATAxis.Infrastructure",
            "Migrations",
            "20260731003703_SchemaChange001.Designer.cs");
        var snapshotPath = Path.Combine(
            root,
            "backend",
            "src",
            "SATAxis.Infrastructure",
            "Migrations",
            "SataxisDbContextModelSnapshot.cs");
        var artifacts = new[]
        {
            File.ReadAllText(migrationPath),
            File.ReadAllText(designerPath),
            File.ReadAllText(snapshotPath)
        };
        var expectedForeignKeys = new[]
        {
            "FK_SecurityMatrixVersion_SecurityMatrix_SecurityMatrixId",
            "FK_SecurityMatrixVersion_SecurityMatrixVersion_CreatedFromVersionId_SecurityMatrixId",
            "FK_SecurityMatrixVersion_SubmittedBySysUser",
            "FK_SecurityMatrixVersion_ApprovedBySysUser",
            "FK_SecurityMatrixVersion_PublishedBySysUser",
            "FK_SecurityMatrixApproval_SecurityMatrix_SecurityMatrixId",
            "FK_SecurityMatrixApproval_SecurityMatrixVersion_SecurityMatrixVersionId_SecurityMatrixId",
            "FK_SecurityMatrixApproval_SysUser_ApproverSysUserId"
        };

        foreach (var artifact in artifacts)
        {
            foreach (var foreignKey in expectedForeignKeys)
            {
                Assert.Contains(foreignKey, artifact, StringComparison.Ordinal);
            }
        }

        var migration = artifacts[0];
        foreach (var index in new[]
                 {
                     "IX_SecurityMatrixVersion_CreatedFromVersionId_SecurityMatrixId",
                     "IX_SecurityMatrixVersion_SubmittedBySysUserId",
                     "IX_SecurityMatrixVersion_ApprovedBySysUserId",
                     "IX_SecurityMatrixVersion_PublishedBySysUserId",
                     "IX_SecurityMatrixVersion_SecurityMatrixId_VersionNumber",
                     "IX_SecurityMatrixApproval_SecurityMatrixId",
                     "IX_SecurityMatrixApproval_SecurityMatrixVersionId_SecurityMatrixId",
                     "IX_SecurityMatrixApproval_ApproverSysUserId"
                 })
        {
            Assert.Contains($"name: \"{index}\"", migration, StringComparison.Ordinal);
        }
    }

    private static bool HasMutationAttribute(MethodInfo method)
    {
        return method.GetCustomAttributes<HttpPostAttribute>().Any()
           || method.GetCustomAttributes<HttpPutAttribute>().Any()
           || method.GetCustomAttributes<HttpPatchAttribute>().Any()
           || method.GetCustomAttributes<HttpDeleteAttribute>().Any();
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

    private static void AssertCompositeForeignKey<TPrincipal>(
        Microsoft.EntityFrameworkCore.Metadata.IEntityType dependent,
        string[] propertyNames,
        string[] principalPropertyNames,
        bool isRequired,
        string constraintName
    )
    {
        var foreignKey = Assert.Single(dependent.GetForeignKeys(), key =>
            key.PrincipalEntityType.ClrType == typeof(TPrincipal)
            && key.Properties.Select(property => property.Name).SequenceEqual(propertyNames)
            && key.PrincipalKey.Properties.Select(property => property.Name).SequenceEqual(principalPropertyNames));
        Assert.Equal(isRequired, foreignKey.IsRequired);
        Assert.Equal(DeleteBehavior.NoAction, foreignKey.DeleteBehavior);
        Assert.Equal(constraintName, foreignKey.GetConstraintName());
    }

    private static void AssertIndex(
        Microsoft.EntityFrameworkCore.Metadata.IEntityType entity,
        bool isUnique,
        params string[] properties
    )
    {
        var index = Assert.Single(entity.GetIndexes(), candidate =>
            candidate.Properties.Select(property => property.Name).SequenceEqual(properties));
        Assert.Equal(isUnique, index.IsUnique);
        Assert.True(string.IsNullOrWhiteSpace(index.GetFilter()));
    }

    private static SataxisDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase($"security-matrix-version-lifecycle-{Guid.NewGuid():N}")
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

    private sealed class TestCurrentSysUserService : ICurrentSysUserService
    {
        public Guid? SysUserPublicId { get; } = Guid.NewGuid();
        public string Username => "prueba-versiones-matrix";
        public IReadOnlyList<string> Roles => new[] { "SUPER_ADMIN" };
        public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba automatizada";
        public string CorrelationId => "security-matrix-version-lifecycle-test";
        public string RequestPath => "/tests/security-matrix-version-lifecycle";
        public string HttpMethod => "GET";
    }
}
