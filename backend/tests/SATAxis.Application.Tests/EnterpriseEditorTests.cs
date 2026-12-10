using Xunit;

namespace SATAxis.Application.Tests;

public sealed class EnterpriseEditorTests
{


    [Fact]
    [Trait("Category", "LegacyFrontendSourceInspection")]
    public void LaborRoleEditorLoadsOnlyCurrentCompositionAndSavesAtomically()
    {
        var repository = Read("frontend", "src", "features", "labor-roles", "api", "laborRolesRepository.ts");
        var picker = Read("frontend", "src", "features", "labor-roles", "components", "LaborRoleCompositionTab.tsx");
        var controller = BackendSourceGroupReader.ReadCrudControllerSources();
        var service = Read("backend", "src", "SATAxis.Infrastructure", "Services", "LaborRoleModelService.cs");
        var impact = Read("backend", "src", "SATAxis.Infrastructure", "Services", "AccessImpactService.cs");
        var worker = Read("backend", "src", "SATAxis.Worker", "QueueProcessing", "AccessImpactQueueJobHandler.cs");

        Assert.Contains("/api/laborroles/${laborRoleId}/model", repository, StringComparison.Ordinal);
        Assert.Contains("TechnicalRoleListSelector", picker, StringComparison.Ordinal);
        Assert.Contains("TechnicalPermissionListSelector", picker, StringComparison.Ordinal);
        Assert.DoesNotContain("pageSize: 1500", repository, StringComparison.Ordinal);
        Assert.Contains("[HttpPut(\"{id}/model\")]", controller, StringComparison.Ordinal);
        Assert.Contains("SataxisEfTransaction.ExecuteAsync", service, StringComparison.Ordinal);
        Assert.Contains("ExecutionOperationTypes.ChangeTechnicalComposition", service, StringComparison.Ordinal);
        Assert.Contains("AccessChangeSnapshotJson.Serialize(proposedModel)", service, StringComparison.Ordinal);
        Assert.Contains("ReadPublicIds(pendingModelTask.AfterJson, \"TechnicalRoleIds\")", service, StringComparison.Ordinal);
        Assert.Contains("ReadPublicIds(pendingModelTask.AfterJson, \"TechnicalPermissionIds\")", service, StringComparison.Ordinal);
        Assert.DoesNotContain("DeleteLaborRoleTechnicalRoleRequirementByInternalIdAsync", service, StringComparison.Ordinal);
        Assert.DoesNotContain("DeleteLaborRoleTechnicalPermissionRequirementByInternalIdAsync", service, StringComparison.Ordinal);
        Assert.Contains("HardDeleteAsync<LaborRoleTechnicalRoleRequirement>", impact, StringComparison.Ordinal);
        Assert.Contains("HardDeleteAsync<LaborRoleTechnicalPermissionRequirement>", impact, StringComparison.Ordinal);
        Assert.Contains("System.Data.IsolationLevel.Serializable", impact, StringComparison.Ordinal);
        Assert.DoesNotContain("foreach (var personId in affectedPersonIds)", impact, StringComparison.Ordinal);
        Assert.Contains("_population.GetForLaborRoleByInternalIdAsync", worker, StringComparison.Ordinal);
        Assert.Contains("ApplyToPersonsAsync", worker, StringComparison.Ordinal);
    }

    [Fact]
    public void TechnicalCatalogSearchIsPagedAndResolvedByTheBackend()
    {
        var controller = Read("backend", "src", "SATAxis.Api", "Controllers", "TechnicalAccessCatalogController.cs");
        var service = Read("backend", "src", "SATAxis.Infrastructure", "Services", "TechnicalAccessCatalogService.cs");
        var tableService = Read("backend", "src", "SATAxis.Infrastructure", "Services", "TechnicalAccessCatalogService.Table.cs");

        Assert.Contains("[Route(\"api/technicalaccesscatalog\")]", controller, StringComparison.Ordinal);
        Assert.Contains("[HttpGet(\"technicalroles\")]", controller, StringComparison.Ordinal);
        Assert.Contains("[HttpGet(\"technicalpermissions\")]", controller, StringComparison.Ordinal);
        Assert.Contains("[HttpGet(\"technicalroles/table\")]", controller, StringComparison.Ordinal);
        Assert.Contains("[HttpGet(\"technicalpermissions/table\")]", controller, StringComparison.Ordinal);
        Assert.Contains("[HttpGet(\"scopes\")]", controller, StringComparison.Ordinal);
        Assert.Contains("[FromQuery] Guid? businessApplicationId", controller, StringComparison.Ordinal);
        Assert.Contains("[FromQuery] Guid? connectorId", controller, StringComparison.Ordinal);
        Assert.DoesNotContain("ParseIdentifier", controller, StringComparison.Ordinal);
        Assert.DoesNotContain("long.TryParse", controller, StringComparison.Ordinal);
        // Los selectores y las ordenaciones normales paginan en SQL. El seguimiento
        // ordena las proyecciones filtradas en el servidor antes de recortar la página.
        Assert.Contains("bool allForTracking = false", service, StringComparison.Ordinal);
        Assert.Contains("Skip(allForTracking ? 0 : (page - 1) * pageSize)", service, StringComparison.Ordinal);
        Assert.Contains("Take(allForTracking ? int.MaxValue : pageSize)", service, StringComparison.Ordinal);
        Assert.Contains("string.Equals(sortBy, \"governance\", StringComparison.OrdinalIgnoreCase)", tableService, StringComparison.Ordinal);
        Assert.Contains("ordered.Skip((page - 1) * pageSize).Take(pageSize)", tableService, StringComparison.Ordinal);
        Assert.Contains("AsNoTracking()", service, StringComparison.Ordinal);
        Assert.Contains("ValidateScopeByInternalIdsAsync", service, StringComparison.Ordinal);
        Assert.Contains("BusinessApplicationConnectors", service, StringComparison.Ordinal);
        Assert.Contains("item.BusinessApplicationPublicId == businessApplicationId", service, StringComparison.Ordinal);
        Assert.Contains("item.ConnectorPublicId == connectorId", service, StringComparison.Ordinal);
        Assert.Contains("item.TechnicalPlatformPublicId == platformId", service, StringComparison.Ordinal);
    }

    [Fact]
    public void ReferenceScenarioUsesBusinessLabelsInsteadOfFictitiousLabels()
    {
        var enterprise = Read("backend", "src", "SATAxis.Infrastructure", "TestData", "Sets", "Default", "DefaultTestDataSet.EnterpriseScenario.cs");
        var agile = Read("backend", "src", "SATAxis.Infrastructure", "TestData", "Sets", "Default", "DefaultTestDataSet.cs");

        Assert.Contains("DefaultCompanyDefinition.PublicId", enterprise, StringComparison.Ordinal);
        Assert.DoesNotContain("new Company", enterprise, StringComparison.Ordinal);
        Assert.DoesNotContain("Banco Federal Demo", enterprise, StringComparison.Ordinal);
        Assert.DoesNotContain("Rol ficticio", enterprise, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Posición ficticia", enterprise, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("\"PRODUCT_OWNER\" => \"Responsable de producto\"", agile, StringComparison.Ordinal);
        Assert.Contains("\"TECH_LEAD\" => \"Líder técnico\"", agile, StringComparison.Ordinal);
    }

    private static string Read(params string[] parts)
    {
        return File.ReadAllText(Path.Combine(new[] { FindRepositoryRoot() }.Concat(parts).ToArray()));
    }

    private static string FindRepositoryRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (Directory.Exists(Path.Combine(current.FullName, "backend"))
                && Directory.Exists(Path.Combine(current.FullName, "frontend")))
                return current.FullName;
            current = current.Parent;
        }

        throw new DirectoryNotFoundException("No se encontró la raíz del repositorio SATAxis.");
    }
}
