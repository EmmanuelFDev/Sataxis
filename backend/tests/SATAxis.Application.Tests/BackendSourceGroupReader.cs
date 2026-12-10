namespace SATAxis.Application.Tests;

internal static class BackendSourceGroupReader
{
    private static readonly IReadOnlyList<string> CrudControllerSourceFiles =
    [
        "CompaniesController.cs",
        "OrganizationUnitTypesController.cs",
        "OrganizationUnitPositionsController.cs",
        "PositionsController.cs",
        "LaborRolesController.cs",
        "CostCentersController.cs",
        "TechnicalPlatformsController.cs",
        "BusinessApplicationsController.cs",
        "TechnicalAccessResourcesController.cs",
        "TechnicalRolesController.cs",
        "TechnicalPermissionsController.cs",
        "AccountTechnicalPermissionAssignmentsController.cs",
        "AccountTechnicalRoleAssignmentsController.cs",
        "PersonOrganizationalAssignmentsController.cs",
        "PersonAdditionalLaborRoleAssignmentsController.cs",
        "MatrixGroupsController.cs",
        "SysUsersController.cs",
        "SyncSysUserGroupsRequest.cs",
        "SyncSysUserRolesRequest.cs",
        "SysGroupsController.cs",
        "SyncSysGroupRolesRequest.cs",
        "SysRolesController.cs",
        "PositionLaborRolesController.cs"
    ];

    private static readonly IReadOnlyList<string> OperationalControllerSourceFiles =
    [
        "MatrixImportsController.cs",
        "ConnectorsController.cs",
        "ConnectorRunsController.cs",
        "EnterpriseConnectorsController.cs",
        "AccessReconciliationController.cs",
        "AccessDeviationsController.cs",
        "CertificationCampaignsController.cs",
        "CertificationItemsController.cs",
        "AccessRemediationTasksController.cs",
        "ReportsController.cs",
        "ScheduledJobsController.cs",
        "SoDRulesController.cs",
        "SoDController.cs",
        "AdvancedDashboardsController.cs",
        "AccessPolicyExceptionsController.cs",
        "SoDViolationsController.cs",
        "SimpleCommentRequest.cs"
    ];

    private static readonly IReadOnlyList<string> InfrastructureServiceSourceFiles =
    [
        "CompactJsonSerializer.cs",
        "OperationalNumberGenerator.cs",
        "Sha256Hasher.cs",
        "PublicEntityIdResolver.cs",
        "MatrixImportService.cs",
        "ConnectorService.cs",
        "EnterpriseConnectorService.cs",
        "AccessReconciliationService.cs",
        "CertificationService.cs",
        "AccessRemediationTaskService.cs",
        "ReportService.cs",
        "ReportService.Access.cs",
        "ScheduledJobService.cs",
        "SoDService.cs",
        "CertificationEvidencePackageService.cs",
        "AdvancedDashboardService.cs"
    ];

    private static readonly IReadOnlyList<string> SysSecurityAdministrationServiceFiles =
    [
        "MatrixGroupManagementService.cs",
        "SysUserSecurityAssignmentService.cs",
        "SysSecurityCatalogService.cs",
        "SysSecurityLifecycleRules.cs"
    ];

    public static string ReadCrudControllerSources(string? repositoryRoot = null)
    {
        return Read(
            repositoryRoot,
            "SATAxis.Api",
            "Controllers",
            CrudControllerSourceFiles
        );
    }

    public static string ReadOperationalControllerSources(string? repositoryRoot = null)
    {
        return Read(
            repositoryRoot,
            "SATAxis.Api",
            "Controllers",
            OperationalControllerSourceFiles
        );
    }

    public static string ReadInfrastructureServiceSources(string? repositoryRoot = null)
    {
        return Read(
            repositoryRoot,
            "SATAxis.Infrastructure",
            "Services",
            InfrastructureServiceSourceFiles
        );
    }

    public static string ReadSysSecurityAdministrationServices(string? repositoryRoot = null)
    {
        return Read(
            repositoryRoot,
            "SATAxis.Infrastructure",
            "Operations",
            SysSecurityAdministrationServiceFiles
        );
    }

    private static string Read(
        string? repositoryRoot,
        string projectName,
        string directoryName,
        IReadOnlyList<string> fileNames
    )
    {
        repositoryRoot ??= FindRepositoryRoot();
        var directory = Path.Combine(
            repositoryRoot,
            "backend",
            "src",
            projectName,
            directoryName
        );

        return string.Join(
            Environment.NewLine,
            fileNames.Select(fileName => File.ReadAllText(Path.Combine(directory, fileName)))
        );
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);

        while (directory is not null)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, "backend")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("No se pudo localizar la raíz del repositorio.");
    }
}
