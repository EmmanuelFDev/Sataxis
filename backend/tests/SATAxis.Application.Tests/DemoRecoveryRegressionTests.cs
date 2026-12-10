using SATAxis.Application.TestData.Sets.Default;
using System.Text;
using SATAxis.Application.TestData;
using Xunit;

namespace SATAxis.Application.Tests;

/// <summary>
/// Contratos específicos del incidente de falso fallo al 90 %, limpieza
/// con claves foráneas Agile y selectores empresariales no traducibles por EF.
/// </summary>
public sealed class DemoRecoveryRegressionTests
{
    private static readonly string Root = ResolveRepositoryRoot();

    [Fact]
    public void WorkerAndLoaderUseTheSameScenarioCompletenessPolicy()
    {
        var worker = Read("backend", "src", "SATAxis.Worker", "QueueProcessing", "TestDataQueueJobHandler.cs");
        var service = Read("backend", "src", "SATAxis.Infrastructure", "TestData", "Sets", "Default", "DefaultTestDataSet.cs");
        var policy = Read("backend", "src", "SATAxis.Application", "TestData", "Sets", "Default", "TestDataScenarioPolicy.cs");

        var whitespaceIndependentPolicy = string.Concat(policy.Where(character => !char.IsWhiteSpace(character)));
        Assert.Contains(
            "publicstaticboolIsComplete(intpeople,inttechnicalPlatforms,intapplications,intcampaigns)",
            whitespaceIndependentPolicy,
            StringComparison.Ordinal);
        Assert.Contains("definition.ExpectedCounts.IsComplete(result)", worker, StringComparison.Ordinal);
        Assert.Contains("TestDataScenarioPolicy.IsComplete(", service, StringComparison.Ordinal);
        Assert.DoesNotContain("result.BusinessApplications != 4", worker, StringComparison.Ordinal);
        Assert.DoesNotContain("result.Campaigns != 4", worker, StringComparison.Ordinal);
        Assert.True(TestDataScenarioPolicy.IsComplete(
            TestDataScenarioPolicy.PersonCount,
            TestDataScenarioPolicy.TechnicalPlatformCount,
            TestDataScenarioPolicy.ApplicationCount,
            TestDataScenarioPolicy.CampaignCount));
        Assert.False(TestDataScenarioPolicy.IsComplete(
            TestDataScenarioPolicy.PersonCount,
            TestDataScenarioPolicy.TechnicalPlatformCount,
            TestDataScenarioPolicy.ApplicationCount,
            TestDataScenarioPolicy.CampaignCount + 1));
    }

    [Fact]
    public void AgileForeignKeysArePurgedBeforeManifestEntities()
    {
        var service = Read("backend", "src", "SATAxis.Infrastructure", "TestData", "Sets", "Default", "DefaultTestDataSet.cs");
        var contracts = Read("backend", "src", "SATAxis.Application", "Agile", "IAgileGovernanceStore.cs");
        var commands = Read(
            "backend",
            "src",
            "SATAxis.Application",
            "Agile",
            "AgileCommand.cs"
        );
        var store = Read("backend", "src", "SATAxis.Infrastructure", "Services", "AgileGovernanceStore.cs");

        var previousManifestIndex = service.IndexOf("var previousManifest = await LoadManifestAsync", StringComparison.Ordinal);
        var agileRetireIndex = service.IndexOf("await RetireAgileTestDataAsync(cancellationToken);", previousManifestIndex, StringComparison.Ordinal);
        var agilePurgeIndex = service.IndexOf("await PurgeAgileTestDataAsync(cancellationToken);", previousManifestIndex, StringComparison.Ordinal);
        var manifestPurgeIndex = service.IndexOf("await PurgeTestDataAsync(previousManifest, cancellationToken);", previousManifestIndex, StringComparison.Ordinal);

        Assert.True(previousManifestIndex >= 0, "Falta la recuperación del manifiesto anterior.");
        Assert.True(agileRetireIndex > previousManifestIndex, "Falta retirar lógicamente las relaciones Agile.");
        Assert.True(agilePurgeIndex > agileRetireIndex, "La purga Agile debe ejecutarse después del retiro lógico.");
        Assert.True(manifestPurgeIndex > agilePurgeIndex, "Las entidades base no pueden eliminarse antes que sus FKs Agile.");
        Assert.Contains("ExecuteAsync", contracts, StringComparison.Ordinal);
        Assert.Contains("PurgeTestData", commands, StringComparison.Ordinal);
        Assert.Contains("AgileCommand.PurgeTestData =>", store, StringComparison.Ordinal);
        Assert.Contains("DELETE FROM sataxis.PersonAgileRoleAssignment", store, StringComparison.Ordinal);
        Assert.Contains("DELETE FROM sataxis.AgileStructureRoleTechnicalRole", store, StringComparison.Ordinal);
        Assert.Contains("DELETE FROM sataxis.AgileStructureRoleTechnicalPermission", store, StringComparison.Ordinal);
    }

    [Fact]
    public void RetriedLoadCollectsRuntimeDependenciesBeforePurgingThePreviousManifest()
    {
        var service = Read("backend", "src", "SATAxis.Infrastructure", "TestData", "Sets", "Default", "DefaultTestDataSet.cs");

        var previousManifestIndex = service.IndexOf(
            "var previousManifest = await LoadManifestAsync",
            StringComparison.Ordinal);
        var accountDependenciesIndex = service.IndexOf(
            "await CollectRuntimeAccountDependenciesAsync(previousManifest, cancellationToken);",
            previousManifestIndex,
            StringComparison.Ordinal);
        var organizationDependenciesIndex = service.IndexOf(
            "await CollectRuntimeOrganizationDependenciesAsync(previousManifest, cancellationToken);",
            previousManifestIndex,
            StringComparison.Ordinal);
        var manifestPurgeIndex = service.IndexOf(
            "await PurgeTestDataAsync(previousManifest, cancellationToken);",
            previousManifestIndex,
            StringComparison.Ordinal);

        Assert.True(accountDependenciesIndex > previousManifestIndex,
            "El reintento debe incorporar dependencias de cuentas creadas durante una carga parcial.");
        Assert.True(organizationDependenciesIndex > accountDependenciesIndex,
            "El reintento debe incorporar PositionLaborRole y las demás dependencias organizativas.");
        Assert.True(manifestPurgeIndex > organizationDependenciesIndex,
            "La purga no puede borrar entidades padre antes de recopilar sus dependencias runtime.");
    }

    [Fact]
    public void DemoAndExpirationLoadersDoNotReactivateLogicallyDeletedRows()
    {
        var service = Read("backend", "src", "SATAxis.Infrastructure", "TestData", "Sets", "Default", "DefaultTestDataSet.cs");
        var store = Read("backend", "src", "SATAxis.Infrastructure", "Services", "AgileGovernanceStore.cs");
        var expiration = Read("backend", "src", "SATAxis.Infrastructure", "Services", "AgileExpirationService.cs");

        Assert.DoesNotContain("persisted.IsDeleted = false;", service, StringComparison.Ordinal);
        Assert.DoesNotContain("persisted.DeletedAt = null;", service, StringComparison.Ordinal);
        Assert.DoesNotContain("row.IsDeleted = false;", service, StringComparison.Ordinal);
        Assert.DoesNotContain("row.DeletedAt = null;", service, StringComparison.Ordinal);
        Assert.DoesNotContain("parameter.IsDeleted = false;", expiration, StringComparison.Ordinal);
        Assert.DoesNotContain("parameter.DeletedAt = null;", expiration, StringComparison.Ordinal);
        Assert.DoesNotContain("SET IsDeleted=0", store, StringComparison.Ordinal);
        Assert.Contains("AgileTribe WHERE Code=@code AND IsDeleted=1", store, StringComparison.Ordinal);
        Assert.Contains("AgileSquad WHERE Code=@code AND IsDeleted=1", store, StringComparison.Ordinal);
        Assert.Contains("AgileChapter WHERE Code=@code AND IsDeleted=1", store, StringComparison.Ordinal);
        Assert.Contains("AgileGuild WHERE Code=@code AND IsDeleted=1", store, StringComparison.Ordinal);
        Assert.Contains("AgileRole WHERE Code=@code AND IsDeleted=1", store, StringComparison.Ordinal);
        Assert.Contains("AgileRoleId=@agileRoleId AND IsDeleted=0", store, StringComparison.Ordinal);
    }

    [Fact]
    public void PersonOwnerDependenciesArePurgedBeforePeople()
    {
        var service = Read("backend", "src", "SATAxis.Infrastructure", "TestData", "Sets", "Default", "DefaultTestDataSet.cs");
        var personDeleteIndex = service.IndexOf("await DeleteAsync<Person>(manifest, cancellationToken);", StringComparison.Ordinal);

        Assert.True(personDeleteIndex >= 0, "Falta la eliminación de las personas incluidas en el manifiesto.");
        foreach (var dependentEntity in new[]
                 {
                     "Account",
                     "TechnicalPlatform",
                     "SecurityMatrix",
                     "CertificationCampaign",
                     "LaborRole"
                 })
        {
            var dependentDeleteIndex = service.IndexOf(
                $"await DeleteAsync<{dependentEntity}>(manifest, cancellationToken);",
                StringComparison.Ordinal);
            Assert.True(
                dependentDeleteIndex >= 0 && dependentDeleteIndex < personDeleteIndex,
                $"{dependentEntity} debe eliminarse antes que Person porque puede referenciarla como responsable.");
        }
    }

    [Fact]
    public void EnterpriseLookupsOrderEntitiesBeforeRecordProjection()
    {
        var service = Read("backend", "src", "SATAxis.Infrastructure", "Services", "EnterpriseLookupService.cs");

        Assert.DoesNotContain("ThenBy(x => x.NumericId)", service, StringComparison.Ordinal);
        Assert.Contains("return query.OrderBy(x => x.Name).ThenBy(x => x.Code).ThenBy(x => x.Id).Select", service, StringComparison.Ordinal);
        Assert.Contains("return query.OrderBy(x => x.app.Name).ThenBy(x => x.app.Code).ThenBy(x => x.app.Id).Select", service, StringComparison.Ordinal);
        Assert.Contains("return query.OrderBy(x => x.unit.Name).ThenBy(x => x.unit.Code).ThenBy(x => x.unit.Id).Select", service, StringComparison.Ordinal);
        Assert.Contains("return query.OrderBy(x => x.person.LastName)", service, StringComparison.Ordinal);
    }

    private static string Read(params string[] parts)
    {
        return File.ReadAllText(Path.Combine(new[] { Root }.Concat(parts).ToArray()), Encoding.UTF8);
    }

    private static string ResolveRepositoryRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (File.Exists(Path.Combine(current.FullName, "backend", "SATAxis.sln")))
                return current.FullName;
            current = current.Parent;
        }

        throw new DirectoryNotFoundException("No se pudo resolver la raíz del repositorio SATAxis.");
    }
}
