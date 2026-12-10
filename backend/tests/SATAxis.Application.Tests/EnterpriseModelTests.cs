using Xunit;

namespace SATAxis.Application.Tests;

public sealed class EnterpriseModelTests
{




    [Fact]
    public void EmptyContextualTechnicalAccessDoesNotInsertZeroIdentifiers()
    {
        var root = FindRepositoryRoot();
        var service = Read(root, "backend", "src", "SATAxis.Infrastructure", "Services", "AgileEnterpriseService.cs")
            .Replace("\r\n", "\n", StringComparison.Ordinal);

        Assert.Contains("""
INSERT INTO sataxis.AgileStructureRoleTechnicalRole(AgileStructureRoleConfigurationId,TechnicalRoleId)
SELECT @id,TRY_CONVERT(bigint,LTRIM(RTRIM(value)))
FROM STRING_SPLIT(@ids,N',')
WHERE TRY_CONVERT(bigint,LTRIM(RTRIM(value))) > 0;
""".Replace("\r\n", "\n", StringComparison.Ordinal), service, StringComparison.Ordinal);
        Assert.Contains("""
INSERT INTO sataxis.AgileStructureRoleTechnicalPermission(AgileStructureRoleConfigurationId,TechnicalPermissionId)
SELECT @id,TRY_CONVERT(bigint,LTRIM(RTRIM(value)))
FROM STRING_SPLIT(@ids,N',')
WHERE TRY_CONVERT(bigint,LTRIM(RTRIM(value))) > 0;
""".Replace("\r\n", "\n", StringComparison.Ordinal), service, StringComparison.Ordinal);
    }





    [Fact]
    [Trait("Category", "LegacyFrontendSourceInspection")]
    public void LaborRolesAndPositionsHaveDifferentResponsibilities()
    {
        var root = FindRepositoryRoot();
        var positionForm = Read(root, "frontend", "src", "features", "positions", "components", "PositionLaborRoleForm.tsx");
        var positionRepository = Read(root, "frontend", "src", "features", "positions", "api", "positionsRepository.ts");
        var laborRoleForm = Read(root, "frontend", "src", "features", "labor-roles", "components", "LaborRoleForm.tsx");
        var laborRolePicker = Read(root, "frontend", "src", "features", "labor-roles", "components", "LaborRoleCompositionTab.tsx");
        var laborRoleRepository = Read(root, "frontend", "src", "features", "labor-roles", "api", "laborRolesRepository.ts");

        Assert.Contains("Roles Laborales de la posición", positionForm, StringComparison.Ordinal);
        Assert.DoesNotContain("Permisos técnicos de la posición", positionForm, StringComparison.Ordinal);
        Assert.Contains("TechnicalRoleListSelector", laborRoleForm, StringComparison.Ordinal);
        Assert.Contains("TechnicalPermissionListSelector", laborRoleForm, StringComparison.Ordinal);
        Assert.Contains("/api/positions/${positionId}/laborrolemodel", positionRepository, StringComparison.Ordinal);
        Assert.Contains("/api/laborroles/${laborRoleId}/model", laborRoleRepository, StringComparison.Ordinal);
        Assert.Contains("TechnicalRoleListSelector", laborRolePicker, StringComparison.Ordinal);
        Assert.Contains("TechnicalPermissionListSelector", laborRolePicker, StringComparison.Ordinal);
        Assert.DoesNotContain("labor-role-role-requirements", laborRoleRepository, StringComparison.Ordinal);
        Assert.DoesNotContain("labor-role-permission-requirements", laborRoleRepository, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Category", "LegacyFrontendSourceInspection")]
    public void CertificationUsesBidirectionalOriginAndScopeWithMultidimensionalIntersection()
    {
        var root = FindRepositoryRoot();
        var page = string.Concat(
            Read(root, "frontend", "src", "features", "certification-process", "pages", "CertificationProcessPage.tsx"),
            Read(root, "frontend", "src", "features", "certification-process", "components", "form", "steps", "DimensionsStep.tsx"),
            Read(root, "frontend", "src", "features", "certification-process", "domain", "certificationDraftMapper.ts"),
            Read(root, "frontend", "src", "features", "certification-process", "certificationScopeDefinition.ts"));
        var controller = Read(root, "backend", "src", "SATAxis.Api", "Controllers", "CertificationWorkbenchController.cs");
        var picker = Read(root, "frontend", "src", "features", "catalog", "EnterpriseLookupPicker.tsx");
        var resolver = Read(root, "backend", "src", "SATAxis.Infrastructure", "Operations", "CertificationScopeResolver.cs");

        Assert.Contains("certificationScopeOrientations.organizationalToTechnical", page, StringComparison.Ordinal);
        Assert.Contains("certificationScopeOrientations.technicalToOrganizational", page, StringComparison.Ordinal);
        Assert.Contains("scopeoptions", picker, StringComparison.Ordinal);
        Assert.Contains("scopeDefinition: buildScopeDefinition(scopeState)", page, StringComparison.Ordinal);
        Assert.Contains("organizationalSelection", page, StringComparison.Ordinal);
        Assert.Contains("technicalSelection", page, StringComparison.Ordinal);
        Assert.DoesNotContain("Acotación opcional", page, StringComparison.Ordinal);
        Assert.Contains("[HttpPost(\"scopeoptions\")]", controller, StringComparison.Ordinal);
        Assert.Contains("ResolveDefinitionAsync", resolver, StringComparison.Ordinal);
        Assert.Contains("IntersectWith", resolver, StringComparison.Ordinal);
        Assert.Contains("Account", resolver, StringComparison.Ordinal);
        Assert.Contains("AgileRole", resolver, StringComparison.Ordinal);
    }

    [Fact]
    public void OptionalReferenceScenarioUsesAdAndExternalSqlWithoutInstallerOwnedPlatformScripts()
    {
        var root = FindRepositoryRoot();
        var demo = Read(root, "backend", "src", "SATAxis.Infrastructure", "TestData", "Sets", "Default", "DefaultTestDataSet.EnterpriseScenario.cs");
        var installer = Read(root, "installer", "internal", "Invoke-SATAxisEnterpriseInstall.ps1");

        Assert.Contains("Banca Operativa", demo, StringComparison.Ordinal);
        Assert.Contains("Gestión Comercial", demo, StringComparison.Ordinal);
        Assert.Contains("GG_SATAXIS_CORE_", demo, StringComparison.Ordinal);
        Assert.Contains("Windows AD Nova.com.ar", demo, StringComparison.Ordinal);
        Assert.Contains("SQL Server · Gestión Comercial", demo, StringComparison.Ordinal);
        Assert.Contains("BancoFederalGestionComercial", demo, StringComparison.Ordinal);
        Assert.Contains("seguridad.AccesosUsuarios", demo, StringComparison.Ordinal);
        Assert.DoesNotContain("@EmployeeNumber", demo, StringComparison.Ordinal);
        Assert.Contains("EnterpriseSqlAccessMechanism", demo, StringComparison.Ordinal);
        Assert.Contains("ExecutionMode = operation == \"Rollback\" ? \"Unavailable\" : mode", demo, StringComparison.Ordinal);
        // El indicador legado de captura no habilita Rollback; el mecanismo anterior conserva ese control.
        Assert.DoesNotContain("seguridad.RestaurarAccesoUsuario", demo, StringComparison.Ordinal);
        Assert.DoesNotContain("INSERT INTO dbo.SataxisCommercialApplicationPermissions", demo, StringComparison.OrdinalIgnoreCase);

        Assert.DoesNotContain("BancoFederalGestionComercial", installer, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    [Trait("Category", "LegacyFrontendSourceInspection")]
    public void RemovedPhaseFeaturesAreNotExposedAsOperationalRoutes()
    {
        var root = FindRepositoryRoot();
        var app = Read(root, "frontend", "src", "app", "App.tsx");
        var menu = Read(root, "frontend", "src", "layouts", "MainLayout.tsx");
        var campaigns = Read(root, "frontend", "src", "features", "campaigns", "pages", "CampaignsPage.tsx");

        Assert.Contains("path=\"matrix-import\" element={<Navigate to=\"/\"", app, StringComparison.Ordinal);
        Assert.DoesNotContain("Carga de matrices", menu, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Remediaciones", menu, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("RemediationCount", campaigns, StringComparison.Ordinal);
    }

    private static string Read(
        string root,
        params string[] parts
    )
    {
        return File.ReadAllText(Path.Combine(new[] { root }.Concat(parts).ToArray()));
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
