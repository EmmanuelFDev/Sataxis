using Xunit;

namespace SATAxis.Application.Tests;

public sealed class OrganizationUnitPositionLifecycleContractTests
{
    [Fact]
    public void ControllerUsesSemanticLifecycleAndKeepsPairImmutable()
    {
        var source = BackendSourceGroupReader.ReadCrudControllerSources();
        var start = source.IndexOf("public sealed class OrganizationUnitPositionsController", StringComparison.Ordinal);
        var end = source.IndexOf("[Route(\"api/positions\")]", start, StringComparison.Ordinal);
        var controller = source[start..end];

        Assert.Contains("IOrganizationUnitPositionLifecycleService", controller, StringComparison.Ordinal);
        Assert.Contains("[HttpPost(\"bulk\")]", controller, StringComparison.Ordinal);
        Assert.Contains("_lifecycle.CreateBulkAsync", controller, StringComparison.Ordinal);
        Assert.DoesNotContain("[HttpGet(\"deleted\")]", controller, StringComparison.Ordinal);
        Assert.DoesNotContain("[HttpPost(\"{id}/restore\")]", controller, StringComparison.Ordinal);
        Assert.Contains("La relación entre Unidad Organizativa y Posición es inmutable", controller, StringComparison.Ordinal);
        Assert.Contains("_lifecycle.DeleteAsync", controller, StringComparison.Ordinal);
        Assert.DoesNotContain("Crud.DeleteAsync", controller, StringComparison.Ordinal);
    }

    [Fact]
    public void DeleteUsesTheExecutionPolicyAndWorkerRevalidatesBlockers()
    {
        var source = Read(
            "backend", "src", "SATAxis.Infrastructure", "Operations",
            "OrganizationUnitPositionLifecycleService.cs");
        var start = source.IndexOf("public Task<UseCaseResponse> DeleteAsync", StringComparison.Ordinal);
        Assert.True(start >= 0, "No se encontró el contrato de eliminación de la relación.");
        var end = source.IndexOf("private async Task<UseCaseResponse> PrepareGovernedDeleteAsync", start, StringComparison.Ordinal);
        var deleteMethod = source[start..end];

        Assert.Contains("ResolveActionExecutionModeAsync", deleteMethod, StringComparison.Ordinal);
        Assert.DoesNotContain("Disabled", deleteMethod, StringComparison.Ordinal);
        Assert.Contains("ActionExecutionModes.Immediate", deleteMethod, StringComparison.Ordinal);
        Assert.Contains("PrepareGovernedDeleteAsync", deleteMethod, StringComparison.Ordinal);

        Assert.Contains("ExecutionQueueTypes.OrganizationUnitPositionLifecycle", source, StringComparison.Ordinal);
        Assert.Contains("ValidateDeleteBlockersAsync", source, StringComparison.Ordinal);
        Assert.Contains("!x.ValidTo.HasValue || x.ValidTo > now", source, StringComparison.Ordinal);
        Assert.Contains("organization-unit-position-has-effective-assignments", source, StringComparison.Ordinal);
        Assert.Contains("nameof(PersonOrganizationalAssignment.OrganizationUnitPositionId)", source, StringComparison.Ordinal);
        Assert.Contains("ApplyDeleteByInternalIdAsync", source, StringComparison.Ordinal);
        Assert.DoesNotContain("ExecuteDeleteAsync", source, StringComparison.Ordinal);
        Assert.Contains("x.OrganizationUnitPositionId == pair.Id && !x.IsDeleted", source, StringComparison.Ordinal);
        Assert.Contains("_db.OrganizationUnitPositionLaborRoles.RemoveRange(contextualLaborRoles)", source, StringComparison.Ordinal);
        Assert.Contains("_db.OrganizationUnitPositions.Remove(pair)", source, StringComparison.Ordinal);
        Assert.Contains("OrganizationUnitPositionLaborRoleDeleteSnapshot", source, StringComparison.Ordinal);
        Assert.Contains("long LaborRoleId", source, StringComparison.Ordinal);
        Assert.Contains("deletedContextualLaborRoleCount", source, StringComparison.Ordinal);
    }

    [Fact]
    public void CreateAndBulkCreateRejectOnlyActivePairsAndAllowNewRowsAfterSoftDelete()
    {
        var source = Read(
            "backend", "src", "SATAxis.Infrastructure", "Operations",
            "OrganizationUnitPositionLifecycleService.cs");
        var start = source.IndexOf("public Task<UseCaseResponse> CreateAsync", StringComparison.Ordinal);
        var end = source.IndexOf("public async Task<UseCaseResponse> GetLaborRolesAsync", start, StringComparison.Ordinal);
        var creation = source[start..end];
        Assert.Contains("CreateBulkAsync", creation, StringComparison.Ordinal);
        Assert.Equal(2, creation.Split(".AddPositionsAsync", StringSplitOptions.None).Length - 1);
        Assert.DoesNotContain(".AddRange(", creation, StringComparison.Ordinal);

        // Ambas entradas conservan el mismo comando completo, sin reactivar filas retiradas.
        var model = Read("backend", "src", "SATAxis.Infrastructure", "Operations",
            "OrganizationTreeAdministrationService.Model.cs");
        Assert.Contains("before.Positions.Any(x => additions.Any", model, StringComparison.Ordinal);
        Assert.Contains("await SaveModelAsync(unitId, command, ct)", model, StringComparison.Ordinal);
        Assert.Contains("var pairs = await _db.OrganizationUnitPositions.Where", model, StringComparison.Ordinal);
        Assert.Contains("pair = new OrganizationUnitPosition", model, StringComparison.Ordinal);
        Assert.Contains("_db.OrganizationUnitPositionLaborRoles.Add(new OrganizationUnitPositionLaborRole", model, StringComparison.Ordinal);
        Assert.DoesNotContain("pair.IsDeleted = false", model, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Category", "LegacyFrontendSourceInspection")]
    public void DeletedViewsAndAdministrativeRestoreAreNotExposed()
    {
        var service = Read(
            "backend", "src", "SATAxis.Infrastructure", "Operations",
            "OrganizationUnitPositionLifecycleService.cs");
        var contracts = Read(
            "backend", "src", "SATAxis.Application", "Operations",
            "IOrganizationUnitPositionLifecycleService.cs");
        var repository = Read(
            "frontend", "src", "features", "organization-unit-positions", "api",
            "organizationUnitPositionsRepository.ts");

        Assert.DoesNotContain("DeletedOrganizationUnitPositionReadModel", contracts, StringComparison.Ordinal);
        Assert.DoesNotContain("ListDeletedAsync", service + contracts, StringComparison.Ordinal);
        Assert.DoesNotContain("RestoreAsync", service + contracts, StringComparison.Ordinal);
        Assert.DoesNotContain("organizationunitpositions/deleted", repository, StringComparison.Ordinal);
        Assert.DoesNotContain("/restore", repository, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Category", "LegacyFrontendSourceInspection")]
    public void GovernedDeleteKeepsPendingReferencesAndUsesTheServerExecutionMode()
    {
        var actionExecutionModes = Read(
            "backend", "src", "SATAxis.Application", "Operations", "ActionExecutionModes.cs");
        var taskService = Read(
            "backend", "src", "SATAxis.Infrastructure", "Operations", "AccessChangeTaskApplicationService.cs");
        var boundary = Read(
            "backend", "src", "SATAxis.Infrastructure", "Operations", "RelationshipPublicBoundaryService.cs");
        var worker = Read(
            "backend", "src", "SATAxis.Worker", "QueueProcessing", "AccessImpactQueueJobHandler.cs");
        var policyForm = Read(
            "frontend", "src", "features", "access-approval-policy", "components", "ApprovalPolicyForm.tsx");

        Assert.DoesNotContain("public const string Disabled", actionExecutionModes, StringComparison.Ordinal);
        Assert.Contains("public const string Immediate", actionExecutionModes, StringComparison.Ordinal);
        Assert.Contains("public const string Governed", actionExecutionModes, StringComparison.Ordinal);
        Assert.Contains("ActionGovernancePolicies", taskService, StringComparison.Ordinal);
        Assert.Contains("requiredApprovalCount", taskService, StringComparison.Ordinal);
        Assert.Contains("references.HasPendingDeletion(x.Id)", boundary, StringComparison.Ordinal);
        Assert.Contains("ExecutionQueueTypes.OrganizationUnitPositionLifecycle", worker, StringComparison.Ordinal);
        Assert.Contains("ApplyDeleteByInternalIdAsync", worker, StringComparison.Ordinal);
        Assert.DoesNotContain("Gobernada mediante tarea", policyForm, StringComparison.Ordinal);
        Assert.DoesNotContain("No disponible", policyForm, StringComparison.Ordinal);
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
