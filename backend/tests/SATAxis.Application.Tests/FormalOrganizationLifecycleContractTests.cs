namespace SATAxis.Application.Tests;

public sealed class FormalOrganizationLifecycleContractTests
{
    [Fact]
    public void CostCenterListForwardsSimpleFiltersToCrudService()
    {
        var controller = Read(
            "backend", "src", "SATAxis.Api", "Controllers",
            "CostCentersController.cs");

        Assert.Contains("StartsWith(\"filter.\"", controller, StringComparison.Ordinal);
        Assert.Contains(
            "new PagedRequest(page, pageSize, search, sortBy, sortDir, filters)",
            controller,
            StringComparison.Ordinal);
    }

    [Fact]
    public void OrganizationUnitDeleteUsesDirectBlockersGovernedExecutionAndPreservesRelatedRows()
    {
        var source = Read(
            "backend", "src", "SATAxis.Infrastructure", "Operations",
            "FormalOrganizationLifecycleService.cs");
        var organizationUnitConfiguration = Read(
            "backend", "src", "SATAxis.Infrastructure", "Configuration", "Organization",
            "OrganizationUnitConfiguration.cs");
        var organizationUnitTypeConfiguration = Read(
            "backend", "src", "SATAxis.Infrastructure", "Configuration", "Organization",
            "OrganizationUnitTypeConfiguration.cs");
        var costCenterConfiguration = Read(
            "backend", "src", "SATAxis.Infrastructure", "Configuration", "Organization",
            "CostCenterConfiguration.cs");
        var personConfiguration = Read(
            "backend", "src", "SATAxis.Infrastructure", "Configuration", "Organization",
            "PersonConfiguration.cs");
        Assert.Contains("nameof(OrganizationUnit.ParentOrganizationUnitId)", source, StringComparison.Ordinal);
        Assert.Contains("nameof(OrganizationUnitPosition.OrganizationUnitId)", source, StringComparison.Ordinal);
        var contracts = Read(
            "backend", "src", "SATAxis.Application", "Operations",
            "IFormalOrganizationLifecycleService.cs");
        var actionPolicies = Read(
            "backend", "src", "SATAxis.Application", "Operations",
            "ModelActionExecutionPolicies.cs");
        var worker = Read(
            "backend", "src", "SATAxis.Worker", "QueueProcessing",
            "AccessImpactQueueJobHandler.cs");
        var organizationTree = Read(
            "backend", "src", "SATAxis.Infrastructure", "Operations",
            "OrganizationTreeAdministrationService.cs");
        Assert.Contains("nameof(SecurityMatrix), nameof(SecurityMatrix.OrganizationUnitId)", source, StringComparison.Ordinal);
        Assert.Contains("nameof(SecurityMatrixRow), nameof(SecurityMatrixRow.OrganizationUnitId)", source, StringComparison.Ordinal);
        Assert.Contains("nameof(AgileTribe), nameof(AgileTribe.SponsorOrganizationUnitId)", source, StringComparison.Ordinal);
        Assert.Contains("ValidateOrganizationUnitDeleteBlockersAsync", source, StringComparison.Ordinal);
        Assert.Contains("PrepareGovernedOrganizationUnitDeleteAsync", source, StringComparison.Ordinal);
        Assert.Contains("ModelActionExecutionPolicies.OrganizationUnitEntityType", source, StringComparison.Ordinal);
        Assert.Contains("ApplyDeleteOrganizationUnitByInternalIdAsync", contracts + worker, StringComparison.Ordinal);
        Assert.Contains("OrganizationUnitEntityType", actionPolicies, StringComparison.Ordinal);
        Assert.Contains("pendingDeletionTasks.ContainsKey(unit.InternalId)", organizationTree, StringComparison.Ordinal);
        Assert.Contains("pendingDeletionTasks.TryGetValue(unit.InternalId, out var deletionTaskId)", organizationTree, StringComparison.Ordinal);
        var unitModel = Read("backend", "src", "SATAxis.Infrastructure", "Operations", "OrganizationTreeAdministrationService.Model.cs");
        Assert.Contains("RequireNoUnitModelPendingAsync", unitModel, StringComparison.Ordinal);
        Assert.Contains("organization-unit-model-change-pending", unitModel, StringComparison.Ordinal);
        Assert.Contains("_db.OrganizationUnits.Remove(unit)", source, StringComparison.Ordinal);
        Assert.DoesNotContain("_db.OrganizationUnitPositions.Remove", source, StringComparison.Ordinal);
        Assert.DoesNotContain("_db.AgileTribes.Remove", source, StringComparison.Ordinal);
        Assert.DoesNotContain("_db.SecurityMatrices.Remove", source, StringComparison.Ordinal);
        Assert.DoesNotContain("_db.SecurityMatrixRows.Remove", source, StringComparison.Ordinal);
    }

    [Fact]
    public void PositionDeleteBlocksDirectUsesAndLogicallyDeletesPositionLaborRole()
    {
        var source = Read(
            "backend", "src", "SATAxis.Infrastructure", "Operations",
            "FormalOrganizationLifecycleService.cs");

        Assert.Contains("nameof(OrganizationUnitPosition.PositionId)", source, StringComparison.Ordinal);
        Assert.Contains("nameof(SecurityMatrixRow.PositionId)", source, StringComparison.Ordinal);
        Assert.Contains("_db.Positions.Remove(position)", source, StringComparison.Ordinal);
        Assert.Contains("_db.PositionLaborRoles.RemoveRange(positionLaborRoles)", source, StringComparison.Ordinal);
        Assert.Contains("PositionLaborRoleDeleteSnapshot", source, StringComparison.Ordinal);
        Assert.Contains("relaciones PositionLaborRole para conservar su historia", source, StringComparison.Ordinal);
        Assert.DoesNotContain("position.Status =", source, StringComparison.Ordinal);
    }

    [Fact]
    public void LaborRoleDeleteBlocksExternalUsesAndPreservesTechnicalComposition()
    {
        var source = Read(
            "backend", "src", "SATAxis.Infrastructure", "Operations",
            "FormalOrganizationLifecycleService.cs");
        var contracts = Read(
            "backend", "src", "SATAxis.Application", "Operations",
            "IFormalOrganizationLifecycleService.cs");
        var actionPolicies = Read(
            "backend", "src", "SATAxis.Application", "Operations",
            "ModelActionExecutionPolicies.cs");
        var worker = Read(
            "backend", "src", "SATAxis.Worker", "QueueProcessing",
            "AccessImpactQueueJobHandler.cs");

        Assert.Contains("nameof(PositionLaborRole.LaborRoleId)", source, StringComparison.Ordinal);
        Assert.Contains("nameof(OrganizationUnitPositionLaborRole.LaborRoleId)", source, StringComparison.Ordinal);
        Assert.Contains("nameof(PersonAdditionalLaborRoleAssignment.LaborRoleId)", source, StringComparison.Ordinal);
        Assert.Contains("!x.IsDeleted && x.LaborRoleId == laborRole.Id", source, StringComparison.Ordinal);
        Assert.Contains("nameof(ExecutionQueueItem), nameof(ExecutionQueueItem.EntityId)", source, StringComparison.Ordinal);
        Assert.Contains("x.JobType == ExecutionQueueTypes.LaborRoleModelApplication", source, StringComparison.Ordinal);
        Assert.Contains("PrepareGovernedLaborRoleDeleteAsync", source, StringComparison.Ordinal);
        Assert.Contains("ValidateLaborRoleDeleteBlockersAsync", source, StringComparison.Ordinal);
        Assert.Contains("CreateLaborRoleDeleteSnapshotAsync", source, StringComparison.Ordinal);
        Assert.Contains("ApplyDeleteLaborRoleByInternalIdAsync", contracts + worker, StringComparison.Ordinal);
        Assert.Contains("LaborRoleEntityType", actionPolicies, StringComparison.Ordinal);
        Assert.Contains("laborRole.IsDeleted = true", source, StringComparison.Ordinal);
        Assert.DoesNotContain("_db.LaborRoles.Remove(laborRole)", source, StringComparison.Ordinal);
        Assert.DoesNotContain("_db.LaborRoleTechnicalRoleRequirements.Remove", source, StringComparison.Ordinal);
        Assert.DoesNotContain("_db.LaborRoleTechnicalPermissionRequirements.Remove", source, StringComparison.Ordinal);
        Assert.DoesNotContain("laborRole.Status =", source, StringComparison.Ordinal);
        Assert.DoesNotContain("ClearDeletion(laborRole)", source, StringComparison.Ordinal);
    }

    [Fact]
    public void OrganizationUnitAndPositionDoNotExposeAdministrativeRestore()
    {
        var source = Read(
            "backend", "src", "SATAxis.Infrastructure", "Operations",
            "FormalOrganizationLifecycleService.cs");
        var contracts = Read(
            "backend", "src", "SATAxis.Application", "Operations",
            "IFormalOrganizationLifecycleService.cs");

        Assert.DoesNotContain("RestoreOrganizationUnitAsync", source + contracts, StringComparison.Ordinal);
        Assert.DoesNotContain("RestorePositionAsync", source + contracts, StringComparison.Ordinal);
        Assert.DoesNotContain("ListDeletedOrganizationUnitsAsync", source + contracts, StringComparison.Ordinal);
        Assert.DoesNotContain("ListDeletedPositionsAsync", source + contracts, StringComparison.Ordinal);
        Assert.DoesNotContain("ClearDeletion(unit)", source, StringComparison.Ordinal);
        Assert.DoesNotContain("ClearDeletion(position)", source, StringComparison.Ordinal);
    }

    [Fact]
    public void ControllersExposeSemanticDeleteWithoutDeletedListOrRestore()
    {
        var organizationUnits = Read(
            "backend", "src", "SATAxis.Api", "Controllers", "OrganizationUnitsController.cs");
        var controllers = BackendSourceGroupReader.ReadCrudControllerSources();
        var start = controllers.IndexOf("public sealed class PositionsController", StringComparison.Ordinal);
        var end = controllers.IndexOf("[Route(\"api/laborroles\")]", start, StringComparison.Ordinal);
        var positions = controllers[start..end];
        var deleteStart = positions.IndexOf("public override async Task<IActionResult> Delete", StringComparison.Ordinal);
        var deleteEnd = positions.IndexOf("public override Task<ActionResult<Position>> UpdateViaPost", deleteStart, StringComparison.Ordinal);
        var positionDelete = positions[deleteStart..deleteEnd];

        Assert.Contains("_lifecycle.DeleteOrganizationUnitAsync", organizationUnits, StringComparison.Ordinal);
        Assert.Contains("_lifecycle.DeletePositionAsync", positions, StringComparison.Ordinal);
        Assert.DoesNotContain("[HttpGet(\"deleted\")]", organizationUnits + positions, StringComparison.Ordinal);
        Assert.DoesNotContain("/restore", organizationUnits + positions, StringComparison.Ordinal);
        Assert.DoesNotContain("RestoreOrganizationUnitAsync", organizationUnits, StringComparison.Ordinal);
        Assert.DoesNotContain("RestorePositionAsync", positions, StringComparison.Ordinal);
        Assert.DoesNotContain("QueuePositionChangeAsync", positionDelete, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Category", "LegacyFrontendSourceInspection")]
    public void FrontendHidesDeletedRowsAndDoesNotExposeRestore()
    {
        var organizationUnits = Read(
            "frontend", "src", "features", "organization-units", "hooks", "useOrganizationUnitDelete.ts");
        var organizationUnitTable = Read(
            "frontend", "src", "features", "organization-units", "pages", "OrgUnitsPage.tsx");
        var organizationUnitDetail = Read(
            "frontend", "src", "features", "organization-units", "components", "OrganizationUnitEdit.tsx");
        var organizationUnitAlerts = Read(
            "frontend", "src", "features", "organization-units", "components", "OrganizationUnitOperationalAlerts.tsx");
        var approvalPolicy = Read(
            "frontend", "src", "features", "access-approval-policy", "components", "ApprovalPolicyForm.tsx");
        var positions = Read(
            "frontend", "src", "features", "positions", "hooks", "usePositionLaborRolePage.ts");
        var positionForm = Read(
            "frontend", "src", "features", "positions", "components", "PositionLaborRoleForm.tsx");
        var positionCatalog = Read(
            "frontend", "src", "features", "positions", "components", "PositionLaborRoleCatalog.tsx");
        var positionPage = Read(
            "frontend", "src", "features", "positions", "pages", "PositionsPage.tsx");

        Assert.Contains("deletePosition", positions, StringComparison.Ordinal);
        Assert.Contains("ModelActionReasonModal", positionPage, StringComparison.Ordinal);
        Assert.DoesNotContain("listDeletedOrganizationUnits", organizationUnits, StringComparison.Ordinal);
        Assert.DoesNotContain("restoreOrganizationUnit", organizationUnits, StringComparison.Ordinal);
        Assert.DoesNotContain("showDeleted", organizationUnits + positions, StringComparison.Ordinal);
        Assert.DoesNotContain("listDeletedPositions", positions, StringComparison.Ordinal);
        Assert.DoesNotContain("restorePosition", positions, StringComparison.Ordinal);
        Assert.DoesNotContain("window.confirm", organizationUnits, StringComparison.Ordinal);
        Assert.DoesNotContain("window.confirm", positions, StringComparison.Ordinal);
        Assert.DoesNotContain("Disabled", organizationUnits, StringComparison.Ordinal);
        Assert.Contains("useGovernedOperationToast", organizationUnits, StringComparison.Ordinal);
        Assert.Contains("runTrackedOperation", organizationUnits, StringComparison.Ordinal);
        Assert.Contains("hasPendingOrganizationUnitOperation", organizationUnits, StringComparison.Ordinal);
        Assert.Contains("deletionPending", organizationUnits + organizationUnitTable + organizationUnitDetail, StringComparison.Ordinal);
        Assert.Contains("Eliminación pendiente", organizationUnitAlerts, StringComparison.Ordinal);
        Assert.Contains("actionPolicies.filter", approvalPolicy, StringComparison.Ordinal);
        Assert.DoesNotContain("Restaurar", positionForm, StringComparison.Ordinal);
        Assert.Contains("se conservaron para historia", positions, StringComparison.Ordinal);
        Assert.Contains("Eliminación pendiente", positionForm, StringComparison.Ordinal);
        Assert.Contains("Eliminación pendiente", positionCatalog, StringComparison.Ordinal);
        Assert.DoesNotContain("\"Disabled\"", positions + positionForm, StringComparison.Ordinal);
        Assert.Contains("confirmLabel: \"Eliminar\"", positions, StringComparison.Ordinal);
    }

    [Fact]
    public void OrganizationUnitTypeAndCostCenterDeleteUseOnlyDirectLiveBlockers()
    {
        var source = Read(
            "backend", "src", "SATAxis.Infrastructure", "Operations",
            "FormalOrganizationLifecycleService.cs");
        var organizationUnitConfiguration = Read(
            "backend", "src", "SATAxis.Infrastructure", "Configuration", "Organization",
            "OrganizationUnitConfiguration.cs");
        var organizationUnitTypeConfiguration = Read(
            "backend", "src", "SATAxis.Infrastructure", "Configuration", "Organization",
            "OrganizationUnitTypeConfiguration.cs");
        var costCenterConfiguration = Read(
            "backend", "src", "SATAxis.Infrastructure", "Configuration", "Organization",
            "CostCenterConfiguration.cs");
        var personConfiguration = Read(
            "backend", "src", "SATAxis.Infrastructure", "Configuration", "Organization",
            "PersonConfiguration.cs");
        var actionPolicies = Read(
            "backend", "src", "SATAxis.Application", "Operations", "ModelActionExecutionPolicies.cs");
        var actionExecutionModes = Read(
            "backend", "src", "SATAxis.Application", "Operations", "ActionExecutionModes.cs");
        var queueTypes = Read(
            "backend", "src", "SATAxis.Domain", "Entities", "Execution", "ExecutionQueueTypes.cs");
        var worker = Read(
            "backend", "src", "SATAxis.Worker", "QueueProcessing", "AccessImpactQueueJobHandler.cs");

        Assert.Contains("nameof(OrganizationUnit.OrganizationUnitTypeId)", source, StringComparison.Ordinal);
        Assert.Contains("nameof(Person.CostCenterId)", source, StringComparison.Ordinal);
        Assert.Contains("_db.OrganizationUnitTypes.Remove(type)", source, StringComparison.Ordinal);
        Assert.Contains("_db.CostCenters.Remove(costCenter)", source, StringComparison.Ordinal);
        Assert.DoesNotContain("RestoreOrganizationUnitTypeAsync", source, StringComparison.Ordinal);
        Assert.DoesNotContain("RestoreCostCenterAsync", source, StringComparison.Ordinal);
        Assert.DoesNotContain("ListDeletedOrganizationUnitTypesAsync", source, StringComparison.Ordinal);
        Assert.DoesNotContain("ListDeletedCostCentersAsync", source, StringComparison.Ordinal);
        Assert.DoesNotContain("type.Status =", source, StringComparison.Ordinal);
        Assert.DoesNotContain("costCenter.Status =", source, StringComparison.Ordinal);
        Assert.Contains("sin cambiar su estado, sus datos ni sus relaciones", source, StringComparison.Ordinal);
        Assert.Contains("OrganizationUnitTypeEntityType", actionPolicies, StringComparison.Ordinal);
        Assert.Contains("OrganizationUnitEntityType", actionPolicies, StringComparison.Ordinal);
        Assert.Contains("CostCenterEntityType", actionPolicies, StringComparison.Ordinal);
        Assert.Contains("PositionEntityType", actionPolicies, StringComparison.Ordinal);
        Assert.Contains("public const string Governed", actionExecutionModes, StringComparison.Ordinal);
        Assert.Contains("ExecutionQueueTypes.FormalOrganizationLifecycle", source, StringComparison.Ordinal);
        Assert.Contains("FormalOrganizationLifecycle", queueTypes, StringComparison.Ordinal);
        Assert.Contains("ApplyDeleteOrganizationUnitTypeByInternalIdAsync", worker, StringComparison.Ordinal);
        Assert.Contains("ApplyDeleteOrganizationUnitByInternalIdAsync", worker, StringComparison.Ordinal);
        Assert.Contains("ApplyDeleteCostCenterByInternalIdAsync", worker, StringComparison.Ordinal);
        Assert.Contains("ApplyDeletePositionByInternalIdAsync", worker, StringComparison.Ordinal);
        Assert.Contains("ValidateOrganizationUnitTypeDeleteBlockersAsync", source, StringComparison.Ordinal);
        Assert.Contains("ValidateOrganizationUnitDeleteBlockersAsync", source, StringComparison.Ordinal);
        Assert.Contains("ValidateCostCenterDeleteBlockersAsync", source, StringComparison.Ordinal);
        Assert.Contains("ValidatePositionDeleteBlockersAsync", source, StringComparison.Ordinal);
        Assert.Contains("HasIndex(x => x.CompanyId);", organizationUnitTypeConfiguration, StringComparison.Ordinal);
        Assert.Contains("HasIndex(x => x.CompanyId);", costCenterConfiguration, StringComparison.Ordinal);
        Assert.Contains("HasIndex(x => x.OrganizationUnitTypeId);", organizationUnitConfiguration, StringComparison.Ordinal);
        Assert.Contains("HasIndex(x => x.CostCenterId);", personConfiguration, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Category", "LegacyFrontendSourceInspection")]
    public void OrganizationUnitTypeAndCostCenterExposeDeleteWithoutRestoreOrDeletedLists()
    {
        var controllers = BackendSourceGroupReader.ReadCrudControllerSources();
        var lifecycleContracts = Read(
            "backend", "src", "SATAxis.Application", "Operations", "IFormalOrganizationLifecycleService.cs");
        var boundaryContracts = string.Concat(
            Read(
                "backend", "src", "SATAxis.Application", "Operations", "OrganizationUnitTypeResponse.cs"),
            Read(
                "backend", "src", "SATAxis.Application", "Operations", "CostCenterResponse.cs")
        );
        var boundary = Read(
            "backend", "src", "SATAxis.Infrastructure", "Operations", "RelationshipPublicBoundaryService.cs");
        var organizationUnitTypes = Read(
            "frontend", "src", "features", "organization-unit-types", "pages", "OrganizationUnitTypesPage.tsx");
        var organizationUnitTypeQuery = Read(
            "frontend", "src", "features", "organization-unit-types", "hooks", "useOrganizationUnitTypesQuery.ts");
        var organizationUnitTypeDelete = Read(
            "frontend", "src", "features", "organization-unit-types", "hooks", "useOrganizationUnitTypeDelete.ts");
        var actionExecutionPolicyDecision = Read(
            "frontend", "src", "features", "access-approval-policy", "domain", "actionExecutionPolicyDecision.ts");
        var costCenters = Read(
            "frontend", "src", "features", "cost-centers", "pages", "CostCentersPage.tsx");
        var costCenterDelete = Read(
            "frontend", "src", "features", "cost-centers", "hooks", "useCostCenterDelete.ts");
        var costCenterAlerts = Read(
            "frontend", "src", "features", "cost-centers", "components", "CostCenterOperationalAlerts.tsx");
        var approvalPolicyForm = Read(
            "frontend", "src", "features", "access-approval-policy", "components", "ApprovalPolicyForm.tsx");
        var approvalPolicyHook = Read(
            "frontend", "src", "features", "access-approval-policy", "hooks", "useAccessApprovalPoliciesQuery.ts");
        var app = Read("frontend", "src", "app", "App.tsx");
        var layout = Read("frontend", "src", "config", "navigationMenu.ts");

        Assert.Contains("_lifecycle.DeleteOrganizationUnitTypeAsync", controllers, StringComparison.Ordinal);
        Assert.Contains("_lifecycle.DeleteCostCenterAsync", controllers, StringComparison.Ordinal);
        Assert.DoesNotContain("ListDeletedOrganizationUnitTypesAsync", controllers + lifecycleContracts, StringComparison.Ordinal);
        Assert.DoesNotContain("RestoreOrganizationUnitTypeAsync", controllers + lifecycleContracts, StringComparison.Ordinal);
        Assert.DoesNotContain("ListDeletedCostCentersAsync", controllers + lifecycleContracts, StringComparison.Ordinal);
        Assert.DoesNotContain("RestoreCostCenterAsync", controllers + lifecycleContracts, StringComparison.Ordinal);
        Assert.DoesNotContain("organizationunittypes/deleted", organizationUnitTypeQuery, StringComparison.Ordinal);
        Assert.DoesNotContain("costcenters/deleted", costCenters + costCenterDelete, StringComparison.Ordinal);
        Assert.Contains("ModelActionReasonModal", organizationUnitTypes, StringComparison.Ordinal);
        Assert.Contains("ModelActionReasonModal", costCenters, StringComparison.Ordinal);
        Assert.DoesNotContain("window.confirm", organizationUnitTypes + organizationUnitTypeDelete, StringComparison.Ordinal);
        Assert.DoesNotContain("window.confirm", costCenters + costCenterDelete, StringComparison.Ordinal);
        Assert.DoesNotContain("showDeleted", organizationUnitTypes + organizationUnitTypeQuery + costCenters + costCenterDelete, StringComparison.Ordinal);
        Assert.DoesNotContain("handleRestore", organizationUnitTypeDelete, StringComparison.Ordinal);
        Assert.DoesNotContain("Restaurar", organizationUnitTypes + organizationUnitTypeDelete + costCenters, StringComparison.Ordinal);
        Assert.Contains("DeletionPending", boundaryContracts, StringComparison.Ordinal);
        Assert.Contains("OrganizationUnitTypeEntityType", boundary, StringComparison.Ordinal);
        Assert.Contains("CostCenterEntityType", boundary, StringComparison.Ordinal);
        Assert.Contains("PositionEntityType", boundary, StringComparison.Ordinal);
        Assert.Contains("getDeletionPending", organizationUnitTypes, StringComparison.Ordinal);
        Assert.Contains("Eliminación pendiente", costCenterAlerts, StringComparison.Ordinal);
        Assert.Contains("action=\"Delete\"", organizationUnitTypes, StringComparison.Ordinal);
        Assert.Contains("useGovernedOperationToast", organizationUnitTypeDelete, StringComparison.Ordinal);
        Assert.Contains("runTrackedOperation", organizationUnitTypeDelete, StringComparison.Ordinal);
        Assert.Contains("useGovernedOperationToast", costCenterDelete, StringComparison.Ordinal);
        Assert.Contains("runTrackedOperation", costCenterDelete, StringComparison.Ordinal);
        Assert.Contains("confirmLabel: 'Eliminar'", actionExecutionPolicyDecision, StringComparison.Ordinal);
        Assert.Contains("getDeletionPending", organizationUnitTypes, StringComparison.Ordinal);
        Assert.Contains("ModelActionReasonModal", costCenters, StringComparison.Ordinal);
        Assert.DoesNotContain("\"Disabled\"", organizationUnitTypes, StringComparison.Ordinal);
        Assert.DoesNotContain("\"Disabled\"", costCenters, StringComparison.Ordinal);
        Assert.Contains("actionPolicies.filter", approvalPolicyForm, StringComparison.Ordinal);
        Assert.Contains("mapAccessApprovalPolicy", approvalPolicyHook, StringComparison.Ordinal);
        Assert.Contains("path=\"costcenters\"", app, StringComparison.Ordinal);
        Assert.Contains("to: '/costcenters'", layout, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Category", "LegacyFrontendSourceInspection")]
    public void CostCenterAllowsNoCompanyAndIsAvailableAcrossPersonAndReportsButNotCertificationScope()
    {
        var entity = Read("backend", "src", "SATAxis.Domain", "Entities", "Organization", "CostCenter.cs");
        var costCenterConfiguration = Read("backend", "src", "SATAxis.Infrastructure", "Configuration", "Organization", "CostCenterConfiguration.cs");
        var personConfiguration = Read("backend", "src", "SATAxis.Infrastructure", "Configuration", "Organization", "PersonConfiguration.cs");
        var lifecycle = Read("backend", "src", "SATAxis.Infrastructure", "Operations", "FormalOrganizationLifecycleService.cs");
        var validation = Read(
            "backend",
            "src",
            "SATAxis.Infrastructure",
            "Operations",
            "FormalOrganizationValidation.cs"
        );
        var controllers = BackendSourceGroupReader.ReadCrudControllerSources();
        var costCenterService = Read("backend", "src", "SATAxis.Infrastructure", "Operations", "CostCenterApplicationService.cs");
        var personsController = Read("backend", "src", "SATAxis.Api", "Controllers", "PersonsController.cs");
        var migration = Read("backend", "src", "SATAxis.Infrastructure", "Migrations", "20260731003703_SchemaChange001.cs");
        var personPanel = Read("frontend", "src", "features", "persons", "form", "components", "PersonDataTab.tsx");
        var personEditor = Read("frontend", "src", "features", "persons", "form", "components", "PersonEdit.tsx");
        var personDirectory = Read("frontend", "src", "features", "persons", "hooks", "usePeopleQuery.ts");
        var certificationModel = Read("frontend", "src", "features", "certification-process", "certificationProcessModel.ts");
        var certificationContracts = Read("backend", "src", "SATAxis.Application", "Certification", "CertificationOrganizationalDimensionTypes.cs");
        var reports = Read("frontend", "src", "features", "reports-catalog", "report-columns", "organizationPersonnelColumns.ts");
        var costCentersPage = Read("frontend", "src", "features", "cost-centers", "pages", "CostCentersPage.tsx");
        var costCenterForm = Read("frontend", "src", "features", "cost-centers", "components", "CostCenterForm.tsx");

        Assert.Contains("public long? CompanyId", entity, StringComparison.Ordinal);
        Assert.Contains("HasOne(x => x.Company)", costCenterConfiguration, StringComparison.Ordinal);
        Assert.Contains("WithMany(x => x.CostCenters)", costCenterConfiguration, StringComparison.Ordinal);
        Assert.Contains("HasOne(x => x.Company)", personConfiguration, StringComparison.Ordinal);
        Assert.Contains("HasOne(x => x.CostCenter)", personConfiguration, StringComparison.Ordinal);
        Assert.Contains("WithMany(x => x.Persons)", personConfiguration, StringComparison.Ordinal);
        Assert.Contains("ValidateCostCenterAsync", lifecycle, StringComparison.Ordinal);
        Assert.Contains("ValidatePersonCostCenterAsync", lifecycle, StringComparison.Ordinal);
        Assert.Contains("x.CompanyId == input.CompanyId", lifecycle, StringComparison.Ordinal);
        Assert.DoesNotContain("costCenter.CompanyId != companyId", validation, StringComparison.Ordinal);
        Assert.DoesNotContain("misma Empresa", validation, StringComparison.Ordinal);
        Assert.Contains("_lifecycle.ValidateCostCenterAsync", controllers + costCenterService, StringComparison.Ordinal);
        Assert.Contains("_lifecycle.ValidatePersonCostCenterAsync", Read(
            "backend", "src", "SATAxis.Infrastructure", "Operations", "PersonIntegralCreationService.cs"), StringComparison.Ordinal);
        Assert.Contains("CompanyId = table.Column<long>(type: \"bigint\", nullable: true)", migration, StringComparison.Ordinal);
        Assert.Contains("FK_CostCenter_Company_CompanyId", migration, StringComparison.Ordinal);
        Assert.Contains("FK_Person_CostCenter_CostCenterId", migration, StringComparison.Ordinal);
        Assert.Contains("costCenterId", personPanel, StringComparison.Ordinal);
        Assert.Contains("PersonForm", personEditor, StringComparison.Ordinal);
        Assert.Contains("costCenterFilter", personDirectory, StringComparison.Ordinal);
        Assert.DoesNotContain("CostCenter", certificationModel, StringComparison.Ordinal);
        Assert.DoesNotContain("public const string CostCenter", certificationContracts, StringComparison.Ordinal);
        Assert.DoesNotContain("CertificationOrganizationalDimensionTypes.CostCenter", certificationContracts, StringComparison.Ordinal);
        Assert.Contains("key: 'centro_costo'", reports, StringComparison.Ordinal);
        Assert.DoesNotContain("CompanyCell", costCentersPage, StringComparison.Ordinal);
        Assert.DoesNotContain("label=\"Empresa\"", costCenterForm, StringComparison.Ordinal);
        Assert.DoesNotContain("['cost-center-companies']", costCentersPage, StringComparison.Ordinal);
    }

    [Fact]
    public void VisibleLifecycleMessagesUseFunctionalSpanishNames()
    {
        var lifecycle = Read("backend", "src", "SATAxis.Infrastructure", "Operations", "FormalOrganizationLifecycleService.cs");
        var worker = Read("backend", "src", "SATAxis.Worker", "QueueProcessing", "AccessImpactQueueJobHandler.cs");

        Assert.Contains("Unidades Organizativas relacionadas", lifecycle, StringComparison.Ordinal);
        Assert.DoesNotContain("OrganizationUnit relacionadas", lifecycle, StringComparison.Ordinal);
        Assert.Contains("Revalidando la eliminación de la entidad formal", worker, StringComparison.Ordinal);
        Assert.DoesNotContain("Revalidando la eliminación del catálogo formal", worker, StringComparison.Ordinal);
    }

    [Fact]
    public void PersonManagerUsesOptionalNoActionSelfForeignKeyAcrossTheInitialModel()
    {
        var configuration = Read(
            "backend", "src", "SATAxis.Infrastructure", "Configuration", "Organization", "PersonConfiguration.cs");
        var migration = Read(
            "backend", "src", "SATAxis.Infrastructure", "Migrations", "20260731003703_SchemaChange001.cs");
        var designer = Read(
            "backend", "src", "SATAxis.Infrastructure", "Migrations", "20260731003703_SchemaChange001.Designer.cs");
        var snapshot = Read(
            "backend", "src", "SATAxis.Infrastructure", "Migrations", "SataxisDbContextModelSnapshot.cs");

        Assert.DoesNotContain("HasIndex(x => x.ManagerPersonId)", configuration, StringComparison.Ordinal);
        Assert.DoesNotContain("HasOne(x => x.ManagerPerson)", configuration, StringComparison.Ordinal);
        Assert.DoesNotContain("WithMany(x => x.DirectReports)", configuration, StringComparison.Ordinal);
        Assert.DoesNotContain("HasForeignKey(x => x.ManagerPersonId)", configuration, StringComparison.Ordinal);
        Assert.Contains("OnDelete(DeleteBehavior.NoAction)", configuration, StringComparison.Ordinal);
        Assert.DoesNotContain("FK_Person_Person_ManagerPersonId", migration, StringComparison.Ordinal);
        Assert.DoesNotContain("IX_Person_ManagerPersonId", migration, StringComparison.Ordinal);
        Assert.DoesNotContain("HasIndex(\"ManagerPersonId\")", designer, StringComparison.Ordinal);
        Assert.DoesNotContain("HasForeignKey(\"ManagerPersonId\")", designer, StringComparison.Ordinal);
        Assert.DoesNotContain("HasIndex(\"ManagerPersonId\")", snapshot, StringComparison.Ordinal);
        Assert.DoesNotContain("HasForeignKey(\"ManagerPersonId\")", snapshot, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Category", "LegacyFrontendSourceInspection")]
    public void PersonDirectoryPageSizeIsNotCappedAtNineVisibleRows()
    {
        var personsPage = Read(
            "frontend", "src", "features", "persons", "pages", "PersonsPage.tsx");
        var personsTable = Read(
            "frontend", "src", "features", "persons", "shared", "PersonsTable.tsx");

        Assert.Contains("pageSize = 10", personsPage, StringComparison.Ordinal);
        Assert.Contains("initialPageSize: pageSize", personsPage, StringComparison.Ordinal);
        Assert.Contains("listQuery={personsQuery}", personsPage, StringComparison.Ordinal);
        Assert.Contains("rows={listQuery.items}", personsTable, StringComparison.Ordinal);
        Assert.Contains("total={listQuery.total}", personsTable, StringComparison.Ordinal);
        Assert.Contains("page={listQuery.page}", personsTable, StringComparison.Ordinal);
        Assert.Contains("pageSize={listQuery.pageSize}", personsTable, StringComparison.Ordinal);
        Assert.Contains("onPageChange={listQuery.onPageChange}", personsTable, StringComparison.Ordinal);
        Assert.Contains("paginationMode=\"normal\"", personsTable, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Category", "LegacyFrontendSourceInspection")]
    public void LaborRoleFrontendHidesDeletedRowsAndDoesNotExposeRestore()
    {
        var controllers = BackendSourceGroupReader.ReadCrudControllerSources();
        var laborRoleStart = controllers.IndexOf("public sealed class LaborRolesController", StringComparison.Ordinal);
        var laborRoleEnd = controllers.IndexOf("[Route(\"api/costcenters\")]", laborRoleStart, StringComparison.Ordinal);
        var laborRoleController = controllers[laborRoleStart..laborRoleEnd];
        var lifecycleContracts = Read(
            "backend", "src", "SATAxis.Application", "Operations", "IFormalOrganizationLifecycleService.cs");
        var modelContracts = string.Concat(
            Read(
                "backend",
                "src",
                "SATAxis.Application",
                "LaborRoles",
                "TechnicalAccessCatalogItem.cs"
            ),
            Read(
                "backend",
                "src",
                "SATAxis.Application",
                "LaborRoles",
                "TechnicalAccessCatalogPage.cs"
            ),
            Read(
                "backend",
                "src",
                "SATAxis.Application",
                "LaborRoles",
                "TechnicalAccessScope.cs"
            ),
            Read(
                "backend",
                "src",
                "SATAxis.Application",
                "LaborRoles",
                "TechnicalAccessScopeOption.cs"
            ),
            Read(
                "backend",
                "src",
                "SATAxis.Application",
                "LaborRoles",
                "LaborRoleModelReadModel.cs"
            ),
            Read(
                "backend",
                "src",
                "SATAxis.Application",
                "LaborRoles",
                "SaveLaborRoleModelRequest.cs"
            ),
            Read(
                "backend",
                "src",
                "SATAxis.Application",
                "LaborRoles",
                "ILaborRoleModelService.cs"
            ),
            Read(
                "backend",
                "src",
                "SATAxis.Application",
                "LaborRoles",
                "ITechnicalAccessCatalogService.cs"
            )
        );
        var modelService = Read(
            "backend", "src", "SATAxis.Infrastructure", "Services", "LaborRoleModelService.cs");
        var boundary = Read(
            "backend", "src", "SATAxis.Infrastructure", "Operations", "RelationshipPublicBoundaryService.cs");
        var repository = Read(
            "frontend", "src", "features", "labor-roles", "api", "laborRolesRepository.ts");
        var hook = Read(
            "frontend", "src", "features", "labor-roles", "hooks", "useLaborRoleDelete.ts");
        var header = Read(
            "frontend", "src", "features", "labor-roles", "pages", "LaborRolesPage.tsx");
        var catalog = Read(
            "frontend", "src", "features", "labor-roles", "pages", "LaborRolesPage.tsx");
        var form = Read(
            "frontend", "src", "features", "labor-roles", "components", "LaborRoleForm.tsx");
        var laborRoleMetrics = Read(
            "frontend", "src", "features", "labor-roles", "components", "LaborRoleMetrics.tsx");
        var approvalPolicy = Read(
            "frontend", "src", "features", "access-approval-policy", "components", "ApprovalPolicyForm.tsx");

        Assert.Contains("_lifecycle.DeleteLaborRoleAsync", laborRoleController, StringComparison.Ordinal);
        Assert.DoesNotContain("ListDeletedLaborRolesAsync", laborRoleController + lifecycleContracts, StringComparison.Ordinal);
        Assert.DoesNotContain("[HttpGet(\"deleted\")]", laborRoleController, StringComparison.Ordinal);
        Assert.DoesNotContain("includeDeleted", laborRoleController + modelContracts + modelService, StringComparison.Ordinal);
        Assert.DoesNotContain("_lifecycle.RestoreLaborRoleAsync", laborRoleController, StringComparison.Ordinal);
        Assert.DoesNotContain("laborroles/deleted", repository, StringComparison.Ordinal);
        Assert.DoesNotContain("laborroles/${id}/restore", repository, StringComparison.Ordinal);
        Assert.DoesNotContain("includeDeleted=true", repository, StringComparison.Ordinal);
        Assert.Contains("ModelActionReasonModal", catalog, StringComparison.Ordinal);
        Assert.Contains("useGovernedOperationToast", hook, StringComparison.Ordinal);
        Assert.Contains("runTrackedOperation", hook, StringComparison.Ordinal);
        Assert.DoesNotContain("\"Disabled\"", hook + form, StringComparison.Ordinal);
        Assert.Contains("action=\"Delete\"", catalog, StringComparison.Ordinal);
        Assert.Contains("deletionPending", hook + catalog + form + modelContracts + modelService + boundary, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Eliminación pendiente", laborRoleMetrics, StringComparison.Ordinal);
        Assert.Contains("actionPolicies.filter", approvalPolicy, StringComparison.Ordinal);
        Assert.Contains("isDeleted: 'false'", repository, StringComparison.Ordinal);
        Assert.DoesNotContain("showDeleted", hook, StringComparison.Ordinal);
        Assert.DoesNotContain("listDeletedLaborRoles", hook, StringComparison.Ordinal);
        Assert.DoesNotContain("toggleDeleted", hook, StringComparison.Ordinal);
        Assert.DoesNotContain("restoreSelected", hook, StringComparison.Ordinal);
        Assert.DoesNotContain("window.confirm", hook, StringComparison.Ordinal);
        Assert.DoesNotContain("Ver eliminados", header, StringComparison.Ordinal);
        Assert.DoesNotContain("Roles eliminados", catalog, StringComparison.Ordinal);
        Assert.DoesNotContain("showDeleted", form, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Category", "LegacyFrontendSourceInspection")]
    public void FormalOrganizationFrontendUsesDeleteResultsAndRetiresTheDedicatedPositionLaborRoleView()
    {
        var api = Read("frontend", "src", "services", "api.ts");
        var organizationUnitType = Read(
            "frontend", "src", "features", "organization-unit-types", "hooks", "useOrganizationUnitTypeDelete.ts");
        var organizationUnit = Read(
            "frontend", "src", "features", "organization-units", "hooks", "useOrganizationUnitDelete.ts");
        var costCenter = Read(
            "frontend", "src", "features", "cost-centers", "hooks", "useCostCenterDelete.ts");
        var laborRole = Read(
            "frontend", "src", "features", "labor-roles", "hooks", "useLaborRoleDelete.ts");
        var app = Read("frontend", "src", "app", "App.tsx");
        var resourceConfigs = Read("frontend", "src", "features", "admin", "resourceConfigs.ts");

        Assert.Contains("remove: async <T = void>", api, StringComparison.Ordinal);
        Assert.Contains("request<T>(`/api/${resource}/${id}`", api, StringComparison.Ordinal);
        Assert.Contains("runTrackedOperation", organizationUnitType, StringComparison.Ordinal);
        Assert.Contains("runTrackedOperation", organizationUnit, StringComparison.Ordinal);
        Assert.Contains("runTrackedOperation", costCenter, StringComparison.Ordinal);
        Assert.Contains("runTrackedOperation", laborRole, StringComparison.Ordinal);
        Assert.Contains("<Route path=\"positionlaborroles\" element={<Navigate to=\"/positions\" replace />} />", app, StringComparison.Ordinal);
        Assert.DoesNotContain("position-labor-role-assignments", app, StringComparison.Ordinal);
        Assert.DoesNotContain("resource: 'positionlaborroles'", resourceConfigs, StringComparison.Ordinal);
    }

    [Fact]
    public void PersonDeleteWarnsAboutResponsibilitiesAndPreservesIdentityData()
    {
        var source = Read(
            "backend", "src", "SATAxis.Infrastructure", "Operations",
            "FormalOrganizationLifecycleService.cs");
        var impact = Read("backend", "src", "SATAxis.Infrastructure", "Operations", "PersonLifecycleImpact.cs");
        var deleteStart = source.IndexOf(
            "private async Task<UseCaseResponse> ApplyDeletePersonAsync(",
            StringComparison.Ordinal);
        var deleteEnd = source.IndexOf(
            "private async Task<UseCaseResponse?> ValidatePersonDeleteBlockersAsync(",
            deleteStart,
            StringComparison.Ordinal);
        Assert.True(deleteStart >= 0 && deleteEnd > deleteStart);
        var deleteSource = source[deleteStart..deleteEnd];

        Assert.DoesNotContain("nameof(Person.ManagerPersonId)", source, StringComparison.Ordinal);
        Assert.Contains("\"Account\", \"PersonId\"", source, StringComparison.Ordinal);
        Assert.DoesNotContain("\"Account\", \"OwnerPersonId\"", source, StringComparison.Ordinal);
        Assert.Contains("nameof(ApplicationConnectorAccountRecipient.PersonId)", source, StringComparison.Ordinal);
        Assert.Contains("\"SysUser\", \"PersonId\"", source, StringComparison.Ordinal);
        Assert.Contains("nameof(PersonOrganizationalAssignment.PersonId)", source, StringComparison.Ordinal);
        Assert.Contains("nameof(PersonAdditionalLaborRoleAssignment.PersonId)", source, StringComparison.Ordinal);
        Assert.Contains("\"PersonAgileRoleAssignment\", \"PersonId\"", source, StringComparison.Ordinal);
        Assert.Contains("\"TechnicalPlatform\", \"TechnicalOwnerPersonId\"", impact, StringComparison.Ordinal);
        Assert.Contains("\"BusinessApplication\", \"FunctionalOwnerPersonId\"", impact, StringComparison.Ordinal);
        Assert.Contains("nameof(OrganizationUnit.ResponsiblePersonId)", impact, StringComparison.Ordinal);
        Assert.DoesNotContain("nameof(LaborRole.OwnerPersonId)", source, StringComparison.Ordinal);
        Assert.Contains("\"CertificationCampaign\", \"OwnerPersonId\"", impact, StringComparison.Ordinal);
        Assert.Contains("\"SecurityMatrix\", \"OwnerPersonId\"", impact, StringComparison.Ordinal);
        Assert.Contains("PersonLifecycleImpact.ReadAssignmentsAsync", source, StringComparison.Ordinal);
        Assert.DoesNotContain("PersonLifecycleImpact", deleteSource, StringComparison.Ordinal);
        Assert.Contains("person.IsDeleted = true", source, StringComparison.Ordinal);
        Assert.DoesNotContain("_db.Persons.Remove(person)", source, StringComparison.Ordinal);
        Assert.Contains("ValidatePersonDeleteBlockersAsync", source, StringComparison.Ordinal);
        Assert.Contains("PrepareGovernedPersonDeleteAsync", source, StringComparison.Ordinal);
        Assert.Contains("ApplyDeletePersonByInternalIdAsync", source, StringComparison.Ordinal);
        Assert.Contains("ModelActionExecutionPolicies.PersonEntityType", source, StringComparison.Ordinal);
        Assert.DoesNotContain("person.EmploymentStatus =", deleteSource, StringComparison.Ordinal);
        Assert.DoesNotContain("person.TerminationDate =", deleteSource, StringComparison.Ordinal);
        Assert.DoesNotContain("ClearDeletion(person)", deleteSource, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Category", "LegacyFrontendSourceInspection")]
    public void PersonExposesSemanticDeleteWithoutAdministrativeRestore()
    {
        var controller = Read(
            "backend", "src", "SATAxis.Api", "Controllers", "PersonsController.cs");
        var contracts = Read(
            "backend", "src", "SATAxis.Application", "Operations", "IFormalOrganizationLifecycleService.cs");
        var repository = Read(
            "frontend", "src", "features", "persons", "api", "peopleRepository.ts");
        var hook = Read(
            "frontend", "src", "features", "persons", "form", "hooks", "usePersonDelete.ts");
        var workbench = Read(
            "frontend", "src", "features", "persons", "pages", "PersonsPage.tsx");
        var detail = Read(
            "frontend", "src", "features", "persons", "form", "components", "PersonEdit.tsx");
        var table = Read(
            "frontend", "src", "features", "persons", "shared", "PersonColumns.tsx");
        var boundary = Read(
            "backend", "src", "SATAxis.Infrastructure", "Operations", "PersonPublicBoundaryService.cs");
        var worker = Read(
            "backend", "src", "SATAxis.Worker", "QueueProcessing", "AccessImpactQueueJobHandler.cs");
        var policies = Read(
            "backend", "src", "SATAxis.Application", "Operations", "ModelActionExecutionPolicies.cs");

        Assert.Contains("_lifecycle.DeletePersonAsync", controller, StringComparison.Ordinal);
        Assert.Contains("`/api/persons/${id}`", repository, StringComparison.Ordinal);
        Assert.Contains("method: 'DELETE'", repository, StringComparison.Ordinal);
        Assert.Contains("confirmOperationReason", hook, StringComparison.Ordinal);
        Assert.Contains("deletionPending", hook + detail + boundary, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("ModelActionExecutionPolicies.PersonEntityType", policies + boundary + worker, StringComparison.Ordinal);
        Assert.Contains("ApplyDeletePersonByInternalIdAsync", worker + contracts, StringComparison.Ordinal);
        Assert.Contains("deletePerson", hook, StringComparison.Ordinal);
        Assert.Contains("getDeletionPending", table, StringComparison.Ordinal);
        Assert.DoesNotContain("ListDeletedPersonsAsync", controller + contracts, StringComparison.Ordinal);
        Assert.DoesNotContain("RestorePersonAsync", controller + contracts, StringComparison.Ordinal);
        Assert.DoesNotContain("[HttpGet(\"deleted\")]", controller, StringComparison.Ordinal);
        Assert.DoesNotContain("{id}/restore", controller, StringComparison.Ordinal);
        Assert.DoesNotContain("persons/deleted", repository, StringComparison.Ordinal);
        Assert.DoesNotContain("restorePerson", repository + hook, StringComparison.Ordinal);
        Assert.DoesNotContain("showDeleted", hook + workbench + detail, StringComparison.Ordinal);
        Assert.DoesNotContain("toggleDeletedPeople", hook + workbench, StringComparison.Ordinal);
        Assert.DoesNotContain("window.confirm", hook, StringComparison.Ordinal);
        Assert.DoesNotContain("Ver eliminadas", workbench, StringComparison.Ordinal);
        Assert.DoesNotContain("Persona eliminada", detail, StringComparison.Ordinal);
        Assert.DoesNotContain("Restaurar", detail, StringComparison.Ordinal);
        Assert.Contains("PersonForm", detail, StringComparison.Ordinal);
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
