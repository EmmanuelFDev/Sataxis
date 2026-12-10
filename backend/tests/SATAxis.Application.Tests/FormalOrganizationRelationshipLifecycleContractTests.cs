namespace SATAxis.Application.Tests;

public sealed class FormalOrganizationRelationshipLifecycleContractTests
{
    [Fact]
    public void OnlyPublicRelationshipRootsExposeDirectDeletes()
    {
        var service = Read(
            "backend", "src", "SATAxis.Infrastructure", "Operations",
            "FormalOrganizationRelationshipLifecycleService.cs");
        var controllers = BackendSourceGroupReader.ReadCrudControllerSources();

        Assert.Contains("HardDeleteAsync<TEntity>", service, StringComparison.Ordinal);
        Assert.Contains("\"Delete\"", service, StringComparison.Ordinal);
        Assert.Contains("physical = true", service, StringComparison.Ordinal);
        Assert.Contains("DeletePositionLaborRoleByInternalIdAsync", controllers, StringComparison.Ordinal);
        Assert.DoesNotContain("OrganizationUnitPositionLaborRolesController", controllers, StringComparison.Ordinal);
        Assert.DoesNotContain("LaborRoleTechnicalRoleRequirementsController", controllers, StringComparison.Ordinal);
        Assert.DoesNotContain("LaborRoleTechnicalPermissionRequirementsController", controllers, StringComparison.Ordinal);
    }

    [Fact]
    public void ModelSynchronizationsUseTheirApprovedParentProposalAndNeverResurrectRows()
    {
        var position = Read(
            "backend", "src", "SATAxis.Infrastructure", "Services",
            "PositionLaborRoleModelService.cs");
        var laborRole = Read(
            "backend", "src", "SATAxis.Infrastructure", "Services",
            "LaborRoleModelService.cs");
        var lifecycle = Read(
            "backend", "src", "SATAxis.Infrastructure", "Operations",
            "FormalOrganizationRelationshipLifecycleService.cs");

        Assert.Contains("OperationVariant: FormalOrganizationModelProposalVariants.Position", position, StringComparison.Ordinal);
        Assert.Contains("ApplyProposedModelByInternalTaskIdAsync", position, StringComparison.Ordinal);
        Assert.Contains("SyncPositionLaborRolesAsync", position, StringComparison.Ordinal);
        Assert.Contains("ExecutionOperationTypes.ChangeTechnicalComposition", laborRole, StringComparison.Ordinal);
        Assert.DoesNotContain("_relationships.DeleteLaborRoleTechnicalRoleRequirementByInternalIdAsync", laborRole, StringComparison.Ordinal);
        Assert.DoesNotContain("_relationships.DeleteLaborRoleTechnicalPermissionRequirementByInternalIdAsync", laborRole, StringComparison.Ordinal);
        Assert.Contains("_db.PositionLaborRoles.RemoveRange", position, StringComparison.Ordinal);
        Assert.DoesNotContain("HardDeleteAsync<PositionLaborRole>", position, StringComparison.Ordinal);
        Assert.DoesNotContain("HardDeleteAsync<LaborRoleTechnicalRoleRequirement>", laborRole, StringComparison.Ordinal);
        Assert.DoesNotContain("HardDeleteAsync<LaborRoleTechnicalPermissionRequirement>", laborRole, StringComparison.Ordinal);
        Assert.Contains("ApplyGovernedHardDeleteAsync<PositionLaborRole>", lifecycle, StringComparison.Ordinal);
        Assert.DoesNotContain("deleted.IsDeleted = false", position, StringComparison.Ordinal);
        Assert.DoesNotContain("deleted.IsDeleted = false", laborRole, StringComparison.Ordinal);
        Assert.DoesNotContain("Restore(link)", position, StringComparison.Ordinal);
        Assert.DoesNotContain("Restore(link)", laborRole, StringComparison.Ordinal);
    }

    [Fact]
    public void RelationshipPairIndexesAreUniqueForCurrentRowsAndPreserveDeletedHistory()
    {
        AssertPairIndexPreservesHistory(
            "backend/src/SATAxis.Infrastructure/Configuration/Organization/PositionLaborRoleConfiguration.cs",
            "x.PositionId, x.LaborRoleId");
        AssertPairIndexPreservesHistory(
            "backend/src/SATAxis.Infrastructure/Configuration/Organization/OrganizationUnitPositionLaborRoleConfiguration.cs",
            "x.OrganizationUnitPositionId, x.LaborRoleId");
        AssertPairIndexPreservesHistory(
            "backend/src/SATAxis.Infrastructure/Configuration/Access/LaborRoleTechnicalRoleRequirementConfiguration.cs",
            "x.LaborRoleId, x.TechnicalRoleId");
        AssertPairIndexPreservesHistory(
            "backend/src/SATAxis.Infrastructure/Configuration/Access/LaborRoleTechnicalPermissionRequirementConfiguration.cs",
            "x.LaborRoleId, x.TechnicalPermissionId");
    }

    [Fact]
    public void LaborRoleTechnicalRequirementsUseRequiredNoActionForeignKeys()
    {
        var roleRequirement = Read(
            "backend", "src", "SATAxis.Infrastructure", "Configuration", "Access",
            "LaborRoleTechnicalRoleRequirementConfiguration.cs");
        var permissionRequirement = Read(
            "backend", "src", "SATAxis.Infrastructure", "Configuration", "Access",
            "LaborRoleTechnicalPermissionRequirementConfiguration.cs");

        Assert.Contains("builder.HasOne(x => x.LaborRole)", roleRequirement, StringComparison.Ordinal);
        Assert.Contains(".HasForeignKey(x => x.LaborRoleId)", roleRequirement, StringComparison.Ordinal);
        Assert.Contains("builder.HasOne(x => x.TechnicalRole)", roleRequirement, StringComparison.Ordinal);
        Assert.Contains(".HasForeignKey(x => x.TechnicalRoleId)", roleRequirement, StringComparison.Ordinal);
        Assert.Equal(2, Count(roleRequirement, ".OnDelete(DeleteBehavior.NoAction)"));

        Assert.Contains("builder.HasOne(x => x.LaborRole)", permissionRequirement, StringComparison.Ordinal);
        Assert.Contains(".HasForeignKey(x => x.LaborRoleId)", permissionRequirement, StringComparison.Ordinal);
        Assert.Contains("builder.HasOne(x => x.TechnicalPermission)", permissionRequirement, StringComparison.Ordinal);
        Assert.Contains(".HasForeignKey(x => x.TechnicalPermissionId)", permissionRequirement, StringComparison.Ordinal);
        Assert.Equal(2, Count(permissionRequirement, ".OnDelete(DeleteBehavior.NoAction)"));
    }

    [Fact]
    public void PositionAndAdditionalLaborRoleRelationsUseRequiredNoActionForeignKeys()
    {
        var positionLaborRole = Read(
            "backend", "src", "SATAxis.Infrastructure", "Configuration", "Organization",
            "PositionLaborRoleConfiguration.cs");
        var contextualLaborRole = Read(
            "backend", "src", "SATAxis.Infrastructure", "Configuration", "Organization",
            "OrganizationUnitPositionLaborRoleConfiguration.cs");
        var additionalAssignment = Read(
            "backend", "src", "SATAxis.Infrastructure", "Configuration", "Organization",
            "PersonAdditionalLaborRoleAssignmentConfiguration.cs");

        Assert.Contains("builder.HasOne(x => x.Position)", positionLaborRole, StringComparison.Ordinal);
        Assert.Contains(".WithMany(x => x.PositionLaborRoles)", positionLaborRole, StringComparison.Ordinal);
        Assert.Contains(".HasForeignKey(x => x.PositionId)", positionLaborRole, StringComparison.Ordinal);
        Assert.Contains("builder.HasOne(x => x.LaborRole)", positionLaborRole, StringComparison.Ordinal);
        Assert.Contains(".HasForeignKey(x => x.LaborRoleId)", positionLaborRole, StringComparison.Ordinal);
        Assert.Equal(2, Count(positionLaborRole, ".OnDelete(DeleteBehavior.NoAction)"));

        Assert.Contains("builder.HasOne(x => x.OrganizationUnitPosition)", contextualLaborRole, StringComparison.Ordinal);
        Assert.Contains(".WithMany(x => x.LaborRoleAssignments)", contextualLaborRole, StringComparison.Ordinal);
        Assert.Contains(".HasForeignKey(x => x.OrganizationUnitPositionId)", contextualLaborRole, StringComparison.Ordinal);
        Assert.Contains("builder.HasOne(x => x.LaborRole)", contextualLaborRole, StringComparison.Ordinal);
        Assert.Contains(".WithMany(x => x.OrganizationUnitPositionLaborRoles)", contextualLaborRole, StringComparison.Ordinal);
        Assert.Contains(".HasForeignKey(x => x.LaborRoleId)", contextualLaborRole, StringComparison.Ordinal);
        Assert.Equal(2, Count(contextualLaborRole, ".OnDelete(DeleteBehavior.NoAction)"));

        Assert.Contains("builder.HasIndex(x => x.PersonId);", additionalAssignment, StringComparison.Ordinal);
        Assert.Contains("builder.HasIndex(x => x.LaborRoleId);", additionalAssignment, StringComparison.Ordinal);
        Assert.Contains("builder.HasIndex(x => x.PersonOrganizationalAssignmentId);", additionalAssignment, StringComparison.Ordinal);
        Assert.Contains("builder.HasOne(x => x.Person)", additionalAssignment, StringComparison.Ordinal);
        Assert.Contains(".WithMany(x => x.AdditionalLaborRoleAssignments)", additionalAssignment, StringComparison.Ordinal);
        Assert.Contains(".HasForeignKey(x => x.PersonId)", additionalAssignment, StringComparison.Ordinal);
        Assert.Contains("builder.HasOne(x => x.LaborRole)", additionalAssignment, StringComparison.Ordinal);
        Assert.Contains(".HasForeignKey(x => x.LaborRoleId)", additionalAssignment, StringComparison.Ordinal);
        Assert.Contains("builder.HasOne(x => x.PersonOrganizationalAssignment)", additionalAssignment, StringComparison.Ordinal);
        Assert.Contains(".HasForeignKey(x => x.PersonOrganizationalAssignmentId)", additionalAssignment, StringComparison.Ordinal);
        Assert.Contains("builder.HasOne(x => x.SourceMatrixVersion)", additionalAssignment, StringComparison.Ordinal);
        Assert.Contains(".HasForeignKey(x => x.SourceMatrixVersionId)", additionalAssignment, StringComparison.Ordinal);
        Assert.Equal(4, Count(additionalAssignment, ".OnDelete(DeleteBehavior.NoAction)"));
    }

    [Fact]
    public void GovernedRelationshipDeletionPersistsPopulationInAShortTransactionAndWorkerReconcilesIt()
    {
        var lifecycle = Read(
            "backend", "src", "SATAxis.Infrastructure", "Operations",
            "FormalOrganizationRelationshipLifecycleService.cs");
        var worker = Read(
            "backend", "src", "SATAxis.Worker", "QueueProcessing",
            "AccessImpactQueueJobHandler.cs");

        var lifecycleStart = lifecycle.IndexOf("private async Task<FormalOrganizationRelationshipDeletionResult> ApplyGovernedHardDeleteAsync", StringComparison.Ordinal);
        var lifecycleEnd = lifecycle.IndexOf("private async Task<UseCaseResponse> ApplyDeletePersonAdditionalLaborRoleAssignmentAsync", lifecycleStart, StringComparison.Ordinal);
        var governedDelete = lifecycle[lifecycleStart..lifecycleEnd];
        Assert.Contains("IsolationLevel.Serializable", governedDelete, StringComparison.Ordinal);
        Assert.Contains("HardDeleteAsync<TEntity>", governedDelete, StringComparison.Ordinal);
        Assert.Contains("application.ApplicationCheckpointJson = new PolicyAccessReconciliationCheckpoint", governedDelete, StringComparison.Ordinal);
        Assert.DoesNotContain("queueItem.ResultJson =", governedDelete, StringComparison.Ordinal);
        Assert.Contains("ExecutionQueueDependencyQuery.ReadCommitted", governedDelete, StringComparison.Ordinal);
        Assert.DoesNotContain("ReconcilePersonAccessByInternalIdAsync", governedDelete, StringComparison.Ordinal);
        Assert.Contains("affected != 1", governedDelete, StringComparison.Ordinal);

        var workerStart = worker.IndexOf("private async Task<object> ApplyFormalOrganizationLifecycleAsync", StringComparison.Ordinal);
        var workerEnd = worker.IndexOf("private async Task<UseCaseResponse> ApplyPersonOrganizationalAssignmentDeletionAsync", workerStart, StringComparison.Ordinal);
        var formalWorker = worker[workerStart..workerEnd];
        Assert.DoesNotContain("ApplyGenericModelForPopulationAsync", formalWorker, StringComparison.Ordinal);
        Assert.Contains("ApplyToPersonsAsync", formalWorker, StringComparison.Ordinal);
        Assert.Contains("new AccessModelPersonReconciliationRequest", formalWorker, StringComparison.Ordinal);
        Assert.DoesNotContain("ReconcilePersonAccessByInternalIdAsync", formalWorker, StringComparison.Ordinal);
        Assert.Contains("FORMAL_ORGANIZATION_RELATIONSHIP_RECONCILIATION_FAILED", formalWorker, StringComparison.Ordinal);

        var personChildStart = worker.IndexOf("private async Task<object> ExecuteAccessModelPersonReconciliationAsync", StringComparison.Ordinal);
        var personChildEnd = worker.IndexOf("private static object BuildPopulationConcurrencyDiagnostic", personChildStart, StringComparison.Ordinal);
        var personChildWorker = worker[personChildStart..personChildEnd];
        Assert.Contains("JobType: ExecutionQueueTypes.AccessModelPersonReconciliation", personChildWorker, StringComparison.Ordinal);
        Assert.Contains("InternalParentExecutionQueueItemId: context.Item.Id", personChildWorker, StringComparison.Ordinal);
        Assert.Contains("InternalOriginExecutionQueueItemId: originExecutionQueueItemId", personChildWorker, StringComparison.Ordinal);
        Assert.Contains("impact.ReconcilePersonAccessByInternalIdAsync", personChildWorker, StringComparison.Ordinal);
    }

    [Fact]
    public void HardDeleteKeepsUnrelatedTrackedChanges()
    {
        var source = Read(
            "backend", "src", "SATAxis.Infrastructure", "Data", "SataxisDbContext.cs");
        var start = source.IndexOf("internal Task<int> HardDeleteAsync", StringComparison.Ordinal);
        Assert.True(start >= 0, "Debe mantenerse la entrada controlada de eliminación física.");
        var end = source.IndexOf("public override Task<int> SaveChangesAsync", start, StringComparison.Ordinal);
        var hardDelete = source[start..end];

        Assert.Contains("base.SaveChangesAsync", hardDelete, StringComparison.Ordinal);
        Assert.DoesNotContain("ChangeTracker.Clear", hardDelete, StringComparison.Ordinal);
    }

    private static void AssertPairIndexPreservesHistory(
        string relativePath,
        string pair
    )
    {
        var source = Read(relativePath.Split('/'));
        var start = source.IndexOf(pair, StringComparison.Ordinal);
        Assert.True(start >= 0, $"No se encontró el índice para {pair}.");
        var end = source.IndexOf(";", start, StringComparison.Ordinal);
        Assert.True(end > start, $"No se encontró el final del índice para {pair}.");
        var index = source[start..(end + 1)];
        Assert.Contains("IsUnique()", index, StringComparison.Ordinal);
        Assert.Contains("HasFilter(\"[IsDeleted] = 0\")", index, StringComparison.Ordinal);
    }

    private static int Count(
        string source,
        string value
    )
    {
        return source.Split(value, StringSplitOptions.None).Length - 1;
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
