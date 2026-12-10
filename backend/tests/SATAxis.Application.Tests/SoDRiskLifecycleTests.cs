using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Metadata;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class SoDRiskLifecycleTests
{
    [Fact]
    public async Task RuleRejectsAnEndDateBeforeItsStartDate()
    {
        await using var db = CreateDbContext();
        var result = await new AccessCatalogPublicBoundaryService(db).ResolveAsync(new SaveSoDRuleRequest(
            Code: "SOD-DATES",
            Name: "Regla con fechas inválidas",
            Description: string.Empty,
            TechnicalPlatformId: null,
            BusinessApplicationId: null,
            FirstTechnicalRoleId: null,
            SecondTechnicalRoleId: null,
            FirstTechnicalPermissionId: null,
            SecondTechnicalPermissionId: null,
            IncompatibilityType: "RoleRole",
            DefinitionSource: "Manual",
            SuggestedBySecurityMatrixVersionId: null,
            Severity: "High",
            RequiresAccessException: false,
            ValidFrom: new DateTimeOffset(2026, 9, 8, 0, 0, 0, TimeSpan.Zero),
            ValidTo: new DateTimeOffset(2026, 9, 7, 0, 0, 0, TimeSpan.Zero),
            Status: "Active"));

        Assert.Null(result.Value);
        Assert.Equal("La fecha de fin de vigencia no puede ser anterior a la fecha de inicio.", result.Error);
    }

    [Fact]
    public void SoDEntitiesUseTheConfirmedForeignKeysAndDeletionPolicy()
    {
        using var db = CreateDbContext();
        var rule = db.Model.FindEntityType(typeof(SoDRule))!;
        var violation = db.Model.FindEntityType(typeof(SoDViolation))!;

        AssertForeignKey<TechnicalPlatform>(rule, nameof(SoDRule.TechnicalPlatformId), nullable: true);
        AssertForeignKey<BusinessApplication>(rule, nameof(SoDRule.BusinessApplicationId), nullable: true);
        AssertForeignKey<TechnicalRole>(rule, nameof(SoDRule.FirstTechnicalRoleId), nullable: true);
        AssertForeignKey<TechnicalRole>(rule, nameof(SoDRule.SecondTechnicalRoleId), nullable: true);
        AssertForeignKey<TechnicalPermission>(rule, nameof(SoDRule.FirstTechnicalPermissionId), nullable: true);
        AssertForeignKey<TechnicalPermission>(rule, nameof(SoDRule.SecondTechnicalPermissionId), nullable: true);
        AssertForeignKey<SecurityMatrixVersion>(rule, nameof(SoDRule.SuggestedBySecurityMatrixVersionId), nullable: true);

        AssertForeignKey<SoDRule>(violation, nameof(SoDViolation.SoDRuleId), nullable: false);
        AssertForeignKey<Person>(violation, nameof(SoDViolation.PersonId), nullable: true);
        AssertForeignKey<Account>(violation, nameof(SoDViolation.AccountId), nullable: true);
        AssertForeignKey<TechnicalPlatform>(violation, nameof(SoDViolation.TechnicalPlatformId), nullable: true);
        AssertForeignKey<BusinessApplication>(violation, nameof(SoDViolation.BusinessApplicationId), nullable: true);
        AssertForeignKey<AccessDeviation>(violation, nameof(SoDViolation.AccessDeviationId), nullable: true);

        var policy = ModelActionExecutionPolicies.Find(
            ModelActionExecutionPolicies.SoDRuleEntityType,
            ExecutionOperationTypes.Delete);
        Assert.NotNull(policy);
        Assert.Equal(ActionExecutionModes.Governed, policy!.Mode);
        Assert.Equal(0, policy.RequiredApprovalCount);
        Assert.Equal(ActionExecutionModes.All, policy.AllowedModes);
        Assert.Null(ModelActionExecutionPolicies.Find(nameof(SoDViolation), ExecutionOperationTypes.Delete));
    }

    [Fact]
    public void ViolationDeleteEndpointsAreUnavailableAndWorkerAppliesOnlyRuleDeletion()
    {
        var root = FindRepositoryRoot();
        var controllers = BackendSourceGroupReader.ReadOperationalControllerSources(root);
        var worker = File.ReadAllText(Path.Combine(
            root,
            "backend",
            "src",
            "SATAxis.Worker",
            "QueueProcessing",
            "AccessImpactQueueJobHandler.cs"));

        var violationControllerStart = controllers.IndexOf("public sealed class SoDViolationsController", StringComparison.Ordinal);
        var violationControllerEnd = controllers.IndexOf("public sealed record SimpleCommentRequest", violationControllerStart, StringComparison.Ordinal);
        var violationController = controllers[violationControllerStart..violationControllerEnd];
        Assert.Equal(5, CountOccurrences(violationController, "[NonAction]"));
        Assert.DoesNotContain("[HttpDelete", violationController, StringComparison.Ordinal);

        Assert.Contains("ModelActionExecutionPolicies.SoDRuleEntityType", worker, StringComparison.Ordinal);
        Assert.Contains("ExecutionOperationTypes.Delete", worker, StringComparison.Ordinal);
        Assert.Contains("_soDRules.ApplyDeleteByInternalIdAsync", worker, StringComparison.Ordinal);
    }

    private static void AssertForeignKey<TPrincipal>(
        IEntityType entityType,
        string propertyName,
        bool nullable
    )
    {
        var foreignKey = Assert.Single(entityType.GetForeignKeys(), candidate =>
            candidate.Properties.Select(property => property.Name).SequenceEqual(new[] { propertyName }));
        Assert.Equal(typeof(TPrincipal), foreignKey.PrincipalEntityType.ClrType);
        Assert.Equal(DeleteBehavior.NoAction, foreignKey.DeleteBehavior);
        Assert.Equal(nullable, foreignKey.Properties.Single().IsNullable);
        Assert.Contains(entityType.GetIndexes(), index =>
            index.Properties.Select(property => property.Name).SequenceEqual(new[] { propertyName })
            && !index.IsUnique
            && index.GetFilter() is null);
    }

    private static SoDRuleLifecycleService CreateLifecycleService(SataxisDbContext db)
    {
        return new(db, new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService()));
    }

    private static SataxisDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase($"sod-risk-lifecycle-{Guid.NewGuid():N}")
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new SataxisDbContext(options, new TestCurrentSysUserService());
    }

    private static int CountOccurrences(
        string value,
        string match
    )
    {
        return value.Split(match, StringSplitOptions.None).Length - 1;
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
        public string Username => "prueba-ciclo-vida-sod";
        public IReadOnlyList<string> Roles => new[] { "SUPER_ADMIN" };
        public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba automatizada";
        public string CorrelationId => "sod-risk-lifecycle-test";
        public string RequestPath => "/tests/sod-risk-lifecycle";
        public string HttpMethod => "POST";
    }
}
