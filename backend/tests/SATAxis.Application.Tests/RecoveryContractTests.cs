using Xunit;
using System.Text;

namespace SATAxis.Application.Tests;

public sealed class RecoveryContractTests
{
    private static readonly string Root = ResolveRepositoryRoot();

    [Fact]
    [Trait("Category", "LegacyFrontendSourceInspection")]
    public void Certification_scope_is_ordered_paged_and_backend_driven()
    {
        var controller = Read("backend", "src", "SATAxis.Api", "Controllers", "CertificationWorkbenchController.cs");
        var resolver = Read("backend", "src", "SATAxis.Infrastructure", "Operations", "CertificationScopeResolver.cs");
        var dimensions = Read("frontend", "src", "features", "certification-process", "components", "form", "steps", "DimensionsStep.tsx");
        var chain = Read("frontend", "src", "features", "certification-process", "components", "form", "dimensions", "DimensionChainSection.tsx");
        var picker = Read("frontend", "src", "features", "catalog", "EnterpriseLookupPicker.tsx");

        Assert.Contains("[HttpPost(\"scopeoptions\")]", controller, StringComparison.Ordinal);
        Assert.Contains("CertificationScopeDimension", resolver, StringComparison.Ordinal);
        Assert.Contains("current.IntersectWith(candidate)", resolver, StringComparison.Ordinal);
        Assert.Contains("OPENJSON(@PersonIdsJson)", resolver, StringComparison.Ordinal);
        Assert.Contains("@Offset ROWS FETCH NEXT @PageSize ROWS ONLY", resolver, StringComparison.Ordinal);
        Assert.Contains("scopeoptions", picker, StringComparison.Ordinal);
        Assert.Contains("previousDimensions", picker, StringComparison.Ordinal);
        Assert.Contains("certificationScopeOrientations.organizationalToTechnical", dimensions, StringComparison.Ordinal);
        Assert.Contains("certificationScopeOrientations.technicalToOrganizational", dimensions, StringComparison.Ordinal);
        Assert.Contains("onMoveDimension", dimensions, StringComparison.Ordinal);
        Assert.Contains("previousDimensions={previousDimensions}", chain, StringComparison.Ordinal);
    }



    [Fact]
    public void Formal_and_technical_models_generate_governed_tasks()
    {
        var positions = Read("backend", "src", "SATAxis.Infrastructure", "Services", "PositionLaborRoleModelService.cs");
        var laborRoles = Read("backend", "src", "SATAxis.Infrastructure", "Services", "LaborRoleModelService.cs");
        var technical = Read("backend", "src", "SATAxis.Infrastructure", "Services", "TechnicalAccessModelService.cs")
            + Read("backend", "src", "SATAxis.Infrastructure", "Services", "TechnicalAccessModelService.Proposals.cs");

        Assert.Contains("ExecutionQueueTypes.PositionModelApplication", positions, StringComparison.Ordinal);
        Assert.Contains("ExecutionQueueTypes.LaborRoleModelApplication", laborRoles, StringComparison.Ordinal);
        Assert.Contains("ExecutionOperationTypes.ChangeTechnicalComposition", laborRoles, StringComparison.Ordinal);
        Assert.Contains("ExecutionQueueTypes.RoleModelApplication", technical, StringComparison.Ordinal);
        Assert.Contains("ExecutionQueueTypes.PermissionModelApplication", technical, StringComparison.Ordinal);
        Assert.Contains("TechnicalPermissionOperationTypes.Query", technical, StringComparison.Ordinal);
        Assert.Contains("TechnicalPermissionOperationTypes.Rollback", technical, StringComparison.Ordinal);
        Assert.Contains("operation.ExecutionMode", technical, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Category", "LegacyFrontendSourceInspection")]
    public void Governed_change_snapshots_follow_the_queue_and_are_visible_in_the_frontend()
    {
        var taskContract = Read("backend", "src", "SATAxis.Application", "Operations", "AccessChangeTaskDto.cs");
        var tasks = Read("backend", "src", "SATAxis.Infrastructure", "Operations", "AccessChangeTaskApplicationService.cs");
        var queue = Read("backend", "src", "SATAxis.Infrastructure", "Services", "ExecutionQueueService.cs");
        var frontend = Read("frontend", "src", "features", "access-change-tasks", "components", "detail", "model", "AccessChangeTaskResultTab.tsx");

        Assert.Contains("AccessChangeSnapshotDto? Snapshot", taskContract, StringComparison.Ordinal);
        Assert.Contains("AccessChangeSnapshotStatuses.PendingApproval", tasks, StringComparison.Ordinal);
        Assert.Contains("AccessChangeSnapshotStatuses.Scheduled", tasks, StringComparison.Ordinal);
        Assert.Contains("AccessChangeSnapshotStatuses.Running", queue, StringComparison.Ordinal);
        Assert.Contains("AccessChangeSnapshotStatuses.Applied", queue, StringComparison.Ordinal);
        Assert.Contains("snapshot.AppliedAt", queue, StringComparison.Ordinal);
        Assert.Contains("code={snapshot.beforeJson}", frontend, StringComparison.Ordinal);
        Assert.Contains("code={snapshot.afterJson}", frontend, StringComparison.Ordinal);
        Assert.Contains("code={snapshot.reversalJson}", frontend, StringComparison.Ordinal);
    }

    [Fact]
    public void Governed_task_approval_is_bound_to_the_current_payload()
    {
        var tasks = Read("backend", "src", "SATAxis.Infrastructure", "Operations", "AccessChangeTaskApplicationService.cs");
        var approvalState = Read("backend", "src", "SATAxis.Application", "Operations", "AccessChangeTaskApprovalState.cs");

        Assert.Contains("PayloadsEquivalent(existing.PayloadJson, payloadJson)", tasks, StringComparison.Ordinal);
        Assert.Contains("IsTaskApproved(existing, requiredApprovalCount)", tasks, StringComparison.Ordinal);
        Assert.Contains("ComputeApprovalHash", tasks, StringComparison.Ordinal);
        Assert.Contains("task.EntitySequence", tasks, StringComparison.Ordinal);
        Assert.Contains("task.OperationType", tasks, StringComparison.Ordinal);
        Assert.Contains("task.BaseSnapshotHash", tasks, StringComparison.Ordinal);
        Assert.Contains("task.ResourceKeysJson", tasks, StringComparison.Ordinal);
        Assert.Contains("ReadValidApprovals", tasks, StringComparison.Ordinal);
        Assert.Contains("requiredApprovalCount", tasks, StringComparison.Ordinal);
        Assert.Contains("approvalCount", tasks, StringComparison.Ordinal);
        Assert.Contains("approvalPayloadHash", tasks, StringComparison.Ordinal);
        Assert.Contains("IsTaskApproved(taskApproval, requiredApprovalCount)", tasks, StringComparison.Ordinal);
        Assert.Contains("JsonNode.DeepEquals", approvalState, StringComparison.Ordinal);
        // El refresco y la conservación del borrador se ejecutan con React Query real
        // en approvalMutationRefresh.test.tsx; no dependen de la forma textual del hook.
    }

    [Fact]
    [Trait("Category", "LegacyFrontendSourceInspection")]
    public void Governed_access_operations_are_visible_in_the_pending_task_workflow()
    {
        var controller = BackendSourceGroupReader.ReadOperationalControllerSources();
        var service = BackendSourceGroupReader.ReadInfrastructureServiceSources();
        var page = Read("frontend", "src", "features", "access-change-tasks", "pages", "AccessChangeTasksPage.tsx");
        var accessApi = Read("frontend", "src", "features", "access-change-tasks", "api", "accessRemediationTasksApi.ts");
        var actions = Read("frontend", "src", "features", "access-change-tasks", "components", "remediation", "accessRemediationActionItems.ts");
        var accessHook = Read("frontend", "src", "features", "access-change-tasks", "hooks", "useAccessRemediationTaskActions.ts");

        Assert.Contains("[HttpGet(\"operational\")]", controller, StringComparison.Ordinal);
        Assert.Contains("[FromQuery] string? search", controller, StringComparison.Ordinal);
        Assert.Contains("[FromQuery] string? status", controller, StringComparison.Ordinal);
        Assert.Contains("requestedBusinessStatuses.Contains(task.Status)", service, StringComparison.Ordinal);
        Assert.Contains("EF.Functions.Collate(person.FirstName, SqlServerTextSearch.SpanishAccentInsensitiveCollation)", service, StringComparison.Ordinal);
        Assert.Contains("EF.Functions.Collate(account.Username, SqlServerTextSearch.SpanishAccentInsensitiveCollation)", service, StringComparison.Ordinal);
        Assert.Contains("AccessRemediationTasksCatalog", page, StringComparison.Ordinal);
        Assert.Contains("/api/accessremediationtasks/operationalpaged", accessApi, StringComparison.Ordinal);
        Assert.Contains("/queue`, data", accessApi, StringComparison.Ordinal);
        Assert.Contains("'approve', 'Aprobar'", actions, StringComparison.Ordinal);
        Assert.Contains("'manual', 'Registrar ejecución manual'", actions, StringComparison.Ordinal);
        Assert.Contains("'verify-success', 'Verificación correcta'", actions, StringComparison.Ordinal);
        Assert.Contains("useUnsavedChangesGuard", accessHook, StringComparison.Ordinal);
        Assert.Contains("ExecutionQueueTypes.AccessRemediationExecution", service, StringComparison.Ordinal);
        Assert.DoesNotContain("executeautomated", controller, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    [Trait("Category", "LegacyFrontendSourceInspection")]
    public void Worker_and_certification_require_real_platform_evidence()
    {
        var handler = Read("backend", "src", "SATAxis.Worker", "QueueProcessing", "AccessImpactQueueJobHandler.cs");
        var access = Read("backend", "src", "SATAxis.Infrastructure", "Services", "AccessImpactService.cs");
        var reports = BackendSourceGroupReader.ReadInfrastructureServiceSources();
        var reportDefinitions = Read("frontend", "src", "features", "reports-catalog", "report-columns", "platformChangeEvidenceColumns.ts");
        var campaign = Read("backend", "src", "SATAxis.Infrastructure", "Services", "CertificationCampaignApplicationService.cs");
        var schema = Read(
            "backend",
            "src",
            "SATAxis.Infrastructure",
            "Migrations",
            "20260731003703_SchemaChange001.cs");

        Assert.Contains("PersonAgileRoleAssignmentApplication", handler, StringComparison.Ordinal);
        Assert.Contains("PlatformAccessChangeEvidence", access, StringComparison.Ordinal);
        Assert.Contains("resolvedResourceExternalReference", access, StringComparison.Ordinal);
        Assert.Contains("operationObsolete", access, StringComparison.Ordinal);
        Assert.Contains("Status: AccessRemediationStatuses.Cancelled", access, StringComparison.Ordinal);
        Assert.DoesNotContain("El Permiso Técnico ya no es deseado para esta relación", access, StringComparison.Ordinal);
        Assert.Contains("accessRemediationTaskId,", access, StringComparison.Ordinal);
        Assert.Contains("correlationId,", access, StringComparison.Ordinal);
        Assert.Contains("technicalAccessResource = new", access, StringComparison.Ordinal);
        Assert.Contains("operationFingerprint", access, StringComparison.Ordinal);
        Assert.Contains("effectiveOperationCode = command?.Code", access, StringComparison.Ordinal);
        Assert.DoesNotContain("commandCode = command?.Code", access, StringComparison.Ordinal);
        Assert.Contains("BeginTransactionAsync(IsolationLevel.Serializable", access, StringComparison.Ordinal);
        Assert.Contains("correlationId = evidenceCorrelationId", access, StringComparison.Ordinal);
        Assert.Contains("x.Id > platformEvidenceFloorId", access, StringComparison.Ordinal);
        Assert.Contains("operationFingerprint = platformEvidence.CommandHash", access, StringComparison.Ordinal);
        Assert.Contains("id = technicalAccessResourceId", access, StringComparison.Ordinal);
        Assert.Contains("Se registró la ejecución gobernada del acceso técnico con evidencia de plataforma.", access, StringComparison.Ordinal);
        Assert.DoesNotContain("x.RenderedCommand", access, StringComparison.Ordinal);
        Assert.Contains("PrepareCertificationEvidenceAsync", campaign, StringComparison.Ordinal);
        Assert.Contains("PlatformAccessChangeEvidence", schema, StringComparison.Ordinal);
        Assert.Contains("JSON_VALUE(e.RequestJson,N'$.technicalAccessResource.resolvedExternalReference')", reports, StringComparison.Ordinal);
        Assert.Contains("LEFT JOIN sataxis.AccessRemediationTask t ON t.Id=e.AccessRemediationTaskId", reports, StringComparison.Ordinal);
        Assert.Contains("[\"huella_operacion\"]", reports, StringComparison.Ordinal);
        Assert.DoesNotContain("[\"hash_comando\"]", reports, StringComparison.Ordinal);
        Assert.Contains("{ key: 'identidad_recurso', label: 'Identidad resuelta del Recurso' }", reportDefinitions, StringComparison.Ordinal);
    }

    [Fact]
    public void RepositoryBuildIsGatedAndInstallPackageContainsOnlyProductArtifacts()
    {
        var compiler = Read("build.ps1");
        var validator = Read("installer", "internal", "Test-SATAxisInstallPackage.ps1");
        var installer = Read("installer", "internal", "Invoke-SATAxisEnterpriseInstall.ps1");
        var entryPoint = Read("install.ps1");

        Assert.Contains("dotnet.exe", compiler, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("npm.cmd", compiler, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("'test'", compiler, StringComparison.Ordinal);
        Assert.Contains("'publish'", compiler, StringComparison.Ordinal);
        Assert.Contains("'ci'", compiler, StringComparison.Ordinal);
        Assert.Contains("'run', 'build'", compiler, StringComparison.Ordinal);
        Assert.Contains("Test-SATAxisInstallPackage.ps1", compiler, StringComparison.Ordinal);
        Assert.Contains("Test-Manifest", validator, StringComparison.Ordinal);
        Assert.Contains("MANIFEST-SHA256.txt", validator, StringComparison.Ordinal);
        Assert.Contains("$forbiddenSources", validator, StringComparison.Ordinal);
        Assert.Contains("Backup-SATAxisNamedDatabase", installer, StringComparison.Ordinal);
        Assert.Contains("Restore-SATAxisNamedDatabaseFromVerifiedBackup", installer, StringComparison.Ordinal);
        Assert.DoesNotContain("BancoFederalGestionComercial", installer, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Expand-Archive", compiler, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Compress-Archive", compiler, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Test-SATAxisInstallPackage.ps1", entryPoint, StringComparison.Ordinal);
        Assert.Contains("Initialize-SATAxisPrerequisites.ps1", entryPoint, StringComparison.Ordinal);
        Assert.Contains("Invoke-SATAxisEnterpriseInstall.ps1", entryPoint, StringComparison.Ordinal);
        Assert.Contains("-PassThru", entryPoint, StringComparison.Ordinal);
        Assert.Contains("-Wait", entryPoint, StringComparison.Ordinal);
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
