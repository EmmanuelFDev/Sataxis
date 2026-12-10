using Xunit;

namespace SATAxis.Application.Tests;

public sealed class RecoveryGovernanceTests
{
    [Fact]
    public void RepositoryBuildHasHardGatesAndProductOnlyArtifacts()
    {
        var root = FindRepositoryRoot();
        var compiler = Read(root, "build.ps1");
        var validator = Read(root, "installer", "internal", "Test-SATAxisInstallPackage.ps1");

        Assert.Contains("dotnet", compiler, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("'test'", compiler, StringComparison.Ordinal);
        Assert.Contains("'publish'", compiler, StringComparison.Ordinal);
        Assert.Contains("'ci'", compiler, StringComparison.Ordinal);
        Assert.Contains("'run', 'build'", compiler, StringComparison.Ordinal);
        Assert.Contains("Test-SATAxisInstallPackage.ps1", compiler, StringComparison.Ordinal);
        Assert.Contains("MANIFEST-SHA256.txt", validator, StringComparison.Ordinal);
        Assert.Contains("Test-PowerShellSyntax", validator, StringComparison.Ordinal);
        Assert.Contains("$forbiddenSources", validator, StringComparison.Ordinal);
        Assert.DoesNotContain("Compress-Archive", compiler, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Expand-Archive", compiler, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Demo-Plataformas", compiler, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("BancoFederalGestionComercial", compiler, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void InstallPackageValidationAndInstallerHaveOneCanonicalSource()
    {
        var root = FindRepositoryRoot();
        var validator = Read(root, "installer", "internal", "Test-SATAxisInstallPackage.ps1");
        var installer = Read(root, "installer", "internal", "Invoke-SATAxisEnterpriseInstall.ps1");
        var packageInfo = Read(root, "installer", "package-info.json");

        Assert.Contains("ConvertFrom-Json", validator, StringComparison.Ordinal);
        Assert.Contains("build-result.json", validator, StringComparison.Ordinal);
        Assert.Contains("MANIFEST-SHA256.txt", validator, StringComparison.Ordinal);
        Assert.Contains("Test-Manifest", validator, StringComparison.Ordinal);
        Assert.Contains("Backup-SATAxisNamedDatabase", installer, StringComparison.Ordinal);
        Assert.Contains("Restore-SATAxisNamedDatabaseFromVerifiedBackup", installer, StringComparison.Ordinal);
        Assert.Contains("\"packageEntryPoint\": \"install.ps1\"", packageInfo, StringComparison.Ordinal);
        Assert.DoesNotContain("BancoFederalGestionComercial", installer, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void EnterpriseLookupProjectionDoesNotUseOptionalArgumentsInsideExpressionTrees()
    {
        var root = FindRepositoryRoot();
        var contracts = Read(root, "backend", "src", "SATAxis.Application", "Lookups", "EnterpriseLookupItem.cs");
        var certificationContracts = Read(root, "backend", "src", "SATAxis.Application", "Certification", "CertificationScope.cs");
        var service = Read(root, "backend", "src", "SATAxis.Infrastructure", "Services", "EnterpriseLookupService.cs");
        var resolver = Read(root, "backend", "src", "SATAxis.Infrastructure", "Operations", "CertificationScopeResolver.cs");
        var whitespaceIndependentCertificationContracts = string.Concat(
            certificationContracts.Where(character => !char.IsWhiteSpace(character)));
        var whitespaceIndependentService = string.Concat(
            service.Where(character => !char.IsWhiteSpace(character)));

        Assert.DoesNotContain("long? ParentId = null", contracts, StringComparison.Ordinal);
        Assert.DoesNotContain("long? TechnicalPlatformId = null", contracts, StringComparison.Ordinal);
        Assert.DoesNotContain("long? BusinessApplicationId = null", contracts, StringComparison.Ordinal);
        Assert.DoesNotContain("long? PersonId = null", contracts, StringComparison.Ordinal);
        Assert.Contains("[property: JsonIgnore] long InternalId", contracts, StringComparison.Ordinal);
        Assert.Contains("Guid Id", contracts, StringComparison.Ordinal);
        Assert.Contains("x.role.BusinessApplicationId,null)", whitespaceIndependentService, StringComparison.Ordinal);
        Assert.Contains("x.permission.BusinessApplicationId,null)", whitespaceIndependentService, StringComparison.Ordinal);
        Assert.Contains("ReadNullableLong(row, \"ParentId\"),", service, StringComparison.Ordinal);
        Assert.Matches(
            @"(?:=>|return)\s+CertificationScope\.NormalizeDimensionType\s*\(\s*value\s*\)\s*;",
            resolver);
        Assert.Contains(
            "publicstaticstringNormalizeDimensionType(stringvalue)",
            whitespaceIndependentCertificationContracts,
            StringComparison.Ordinal);
        Assert.Contains("var raw = (value ?? string.Empty).Trim();", certificationContracts, StringComparison.Ordinal);
        Assert.Contains("_ => raw", certificationContracts, StringComparison.Ordinal);
    }

    [Fact]
    public void GovernedModelSnapshotsUseTheSharedStableSerializationContract()
    {
        var root = FindRepositoryRoot();
        var controllers = BackendSourceGroupReader.ReadCrudControllerSources(root);
        const string obsoleteCompactSnapshot = "new { entity.Id, entity.Code, entity.Name, deleted = true }";

        var proposals = Read(root, "backend", "src", "SATAxis.Infrastructure", "Services", "TechnicalAccessModelService.Proposals.cs");
        Assert.Contains("AccessChangeSnapshotJson.Serialize(", proposals, StringComparison.Ordinal);
        foreach (var kind in new[] { "Role", "Permission" })
        {
            var controller = Read(root, "backend", "src", "SATAxis.Api", "Controllers", $"Technical{kind}sController.cs");
            Assert.Contains($"_technicalModel.SaveTechnical{kind}Async", controller, StringComparison.Ordinal);
            Assert.DoesNotContain("Crud.UpdateByInternalIdAsync", controller, StringComparison.Ordinal);
            Assert.DoesNotContain("Crud.CreateAsync", controller, StringComparison.Ordinal);
        }
        Assert.DoesNotContain(obsoleteCompactSnapshot, controllers, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Category", "LegacyFrontendSourceInspection")]
    public void CertificationScopeIsOrderedPagedAndRelational()
    {
        var root = FindRepositoryRoot();
        var page = string.Concat(
            Read(root, "frontend", "src", "features", "certification-process", "pages", "CertificationProcessPage.tsx"),
            Read(root, "frontend", "src", "features", "certification-process", "components", "form", "steps", "DimensionsStep.tsx"),
            Read(root, "frontend", "src", "features", "certification-process", "components", "form", "dimensions", "DimensionChainSection.tsx"),
            Read(root, "frontend", "src", "features", "certification-process", "certificationProcessModel.ts"),
            Read(root, "frontend", "src", "features", "certification-process", "hooks", "useCertificationProcessForm.ts"));
        var picker = Read(root, "frontend", "src", "features", "catalog", "EnterpriseLookupPicker.tsx");
        var resolver = Read(root, "backend", "src", "SATAxis.Infrastructure", "Operations", "CertificationScopeResolver.cs");

        Assert.Contains("onMoveDimension", page, StringComparison.Ordinal);
        Assert.Contains("previousDimensions={previousDimensions}", page, StringComparison.Ordinal);
        Assert.Contains("scopeoptions", picker, StringComparison.Ordinal);
        Assert.Contains("const PAGE_SIZE = 30", picker, StringComparison.Ordinal);
        Assert.Contains("previousDimensions", picker, StringComparison.Ordinal);
        Assert.Contains("current.IntersectWith(candidate)", resolver, StringComparison.Ordinal);
        Assert.Contains("OPENJSON(@PersonIdsJson)", resolver, StringComparison.Ordinal);
        Assert.Contains("@Offset ROWS FETCH NEXT @PageSize ROWS ONLY", resolver, StringComparison.Ordinal);
    }



    [Fact]
    public void AccessModelChangesCreateGovernedWorkerTasks()
    {
        var root = FindRepositoryRoot();
        var technical = Read(root, "backend", "src", "SATAxis.Infrastructure", "Services", "TechnicalAccessModelService.cs")
            + Read(root, "backend", "src", "SATAxis.Infrastructure", "Services", "TechnicalAccessModelService.Proposals.cs");
        var labor = Read(root, "backend", "src", "SATAxis.Infrastructure", "Services", "LaborRoleModelService.cs");
        var position = Read(root, "backend", "src", "SATAxis.Infrastructure", "Services", "PositionLaborRoleModelService.cs");
        var worker = Read(root, "backend", "src", "SATAxis.Worker", "QueueProcessing", "AccessImpactQueueJobHandler.cs");
        var impact = Read(root, "backend", "src", "SATAxis.Infrastructure", "Services", "AccessImpactService.cs");

        Assert.Contains("SataxisEfTransaction.ExecuteAsync", technical, StringComparison.Ordinal);
        Assert.Contains("PermissionModelApplication", technical, StringComparison.Ordinal);
        Assert.Contains("RoleModelApplication", technical, StringComparison.Ordinal);
        Assert.Contains("LaborRoleModelApplication", labor, StringComparison.Ordinal);
        Assert.Contains("ApplyLaborRoleModelChangeByInternalIdAsync", worker, StringComparison.Ordinal);
        Assert.Contains("ChangeTechnicalComposition", labor, StringComparison.Ordinal);
        Assert.Contains("PositionModelApplication", position, StringComparison.Ordinal);
        Assert.Contains("AgileRoleModelApplication", worker, StringComparison.Ordinal);
        Assert.Contains("PlatformAccessChangeEvidence", impact, StringComparison.Ordinal);
    }

    [Fact]
    public void PermissionModelRequiresFiveTypedOperationsAndExecutionModes()
    {
        var root = FindRepositoryRoot();
        var contracts = Read(
            root,
            "backend",
            "src",
            "SATAxis.Application",
            "TechnicalAccess",
            "TechnicalPermissionOperationModel.cs"
        );
        var operationTypes = Read(root, "backend", "src", "SATAxis.Domain", "Entities", "Access", "TechnicalPermissionOperationTypes.cs");
        var executionModes = Read(root, "backend", "src", "SATAxis.Domain", "Entities", "Access", "TechnicalPermissionExecutionModes.cs");
        var service = Read(root, "backend", "src", "SATAxis.Infrastructure", "Services", "TechnicalAccessModelService.cs");
        var scenario = Read(root, "backend", "src", "SATAxis.Infrastructure", "TestData", "Sets", "Default", "DefaultTestDataSet.EnterpriseScenario.cs");

        Assert.Contains("TechnicalPermissionOperationModel", contracts, StringComparison.Ordinal);
        foreach (var operation in new[] { "Query", "Grant", "Revoke", "Verify", "Rollback" })
            Assert.Contains($"= \"{operation}\"", operationTypes, StringComparison.Ordinal);
        foreach (var mode in new[] { "InheritConnector", "Automatic", "Unavailable" })
            Assert.Contains($"= \"{mode}\"", executionModes, StringComparison.Ordinal);
        Assert.Contains("Faltan operaciones técnicas obligatorias", service, StringComparison.Ordinal);
        Assert.Contains("MERGE seguridad.AccesosUsuarios WITH (HOLDLOCK)", scenario, StringComparison.Ordinal);
        Assert.Contains("UPDATE seguridad.AccesosUsuarios", scenario, StringComparison.Ordinal);
        Assert.DoesNotContain("EXEC seguridad.", scenario, StringComparison.Ordinal);
        Assert.Contains("SELECT CAST(CASE WHEN EXISTS", scenario, StringComparison.Ordinal);
        Assert.Contains("ExecutionMode = operation == \"Rollback\" ? \"Unavailable\" : mode", scenario, StringComparison.Ordinal);
        Assert.DoesNotContain("RestaurarAccesoUsuario", scenario, StringComparison.Ordinal);
        Assert.DoesNotContain("INSERT INTO dbo.SataxisCommercialApplicationPermissions", scenario, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void PreserveDatabaseInstallerRestoresSataxisAndRuntime()
    {
        var root = FindRepositoryRoot();
        var core = Read(root, "installer", "internal", "Invoke-SATAxisEnterpriseInstall.ps1");
        var entryPoint = Read(root, "install.ps1");

        Assert.Contains("Backup-SATAxisInstalledRuntime", core, StringComparison.Ordinal);
        Assert.Contains("Restore-SATAxisInstalledRuntime", core, StringComparison.Ordinal);
        Assert.Contains("Backup-SATAxisNamedDatabase", core, StringComparison.Ordinal);
        Assert.Contains("Restore-SATAxisNamedDatabaseFromVerifiedBackup", core, StringComparison.Ordinal);
        Assert.Contains("Remove-SATAxisDatabaseCreatedByInstaller", core, StringComparison.Ordinal);
        Assert.Contains("COPY_ONLY", core, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("RESTORE VERIFYONLY", core, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("$verifiedBackupFile = Backup-SATAxisDatabase -cfg $cfg", core, StringComparison.Ordinal);
        Assert.DoesNotContain("BancoFederalGestionComercial", core, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("$verifiedExternalBackupFile", core, StringComparison.Ordinal);
        Assert.Contains("Test-SATAxisInstallPackage.ps1", entryPoint, StringComparison.Ordinal);
        Assert.Contains("Initialize-SATAxisPrerequisites.ps1", entryPoint, StringComparison.Ordinal);
        Assert.Contains("Invoke-SATAxisEnterpriseInstall.ps1", entryPoint, StringComparison.Ordinal);
        Assert.Contains("-PassThru", entryPoint, StringComparison.Ordinal);
        Assert.Contains("-Wait", entryPoint, StringComparison.Ordinal);
    }

    [Fact]
    public void ConsolidatedSchemaCreatesBoundedColumnsAndDirectIndexes()
    {
        var root = FindRepositoryRoot();
        var migration = Read(
            root,
            "backend",
            "src",
            "SATAxis.Infrastructure",
            "Migrations",
            "20260731003703_SchemaChange001.cs");
        var queueConfiguration = Read(root, "backend", "src", "SATAxis.Infrastructure", "Configuration", "Execution", "ExecutionQueueItemConfiguration.cs");

        Assert.Contains("builder.Property(x => x.Priority).HasMaxLength(64)", queueConfiguration, StringComparison.Ordinal);
        Assert.Contains("builder.Property(x => x.QueueName).HasMaxLength(128)", queueConfiguration, StringComparison.Ordinal);
        Assert.Contains("PriorityWeight", migration, StringComparison.Ordinal);
        Assert.Contains(
            "columns: new[] { \"AvailableAt\", \"PriorityWeight\", \"Id\" }",
            migration,
            StringComparison.Ordinal);
        Assert.DoesNotContain("system_type_id IN(167,175,231,239)", migration, StringComparison.Ordinal);
        Assert.DoesNotContain("COL_LENGTH", migration, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(
            "columns: new[] { \"AvailableAt\", \"IsDeleted\", \"Priority\", \"Id\" }",
            migration,
            StringComparison.Ordinal);
    }

    [Fact]
    public void InstallerUsesPremiumProductWordingAndCleanBackupPaths()
    {
        var root = FindRepositoryRoot();
        var installer = Read(root, "installer", "internal", "Invoke-SATAxisEnterpriseInstall.ps1");
        var setup = Read(root, "installer", "setup", "SATAxisSetup.cs");

        Assert.Contains("[Console]::Out.WriteLine($line)", installer, StringComparison.Ordinal);
        Assert.Contains("$line -is [System.Management.Automation.ErrorRecord]", installer, StringComparison.Ordinal);
        Assert.Contains("[string]$line.Exception.Message", installer, StringComparison.Ordinal);
        Assert.DoesNotContain("Write-Output $line", installer, StringComparison.Ordinal);
        Assert.DoesNotContain("STATS=10", installer, StringComparison.Ordinal);
        Assert.DoesNotContain("'-r','1'", installer, StringComparison.Ordinal);
        Assert.Contains("RecreateDatabase afecta únicamente a la base SATAxis configurada", installer, StringComparison.Ordinal);
        Assert.Contains("Remove-SATAxisDatabaseCreatedByInstaller -cfg $cfg -DatabaseName ([string]$cfg.DatabaseName)", installer, StringComparison.Ordinal);
        Assert.Contains("$verifiedBackupFile = Backup-SATAxisDatabase", installer, StringComparison.Ordinal);
        Assert.Contains("Restore-SATAxisDatabaseFromVerifiedBackup", installer, StringComparison.Ordinal);
        Assert.DoesNotContain("BancoFederalGestionComercial", installer, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("$externalApplicationDatabase", installer, StringComparison.Ordinal);
        Assert.DoesNotContain("No se modificará Active Directory", setup, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ninguna base externa", setup, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("datos de prueba", setup, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void BuildProducesAnInstallableDirectoryWithoutZipDependency()
    {
        var root = FindRepositoryRoot();
        var compiler = Read(root, "build.ps1");
        var readme = Read(root, "README.md");

        Assert.Contains("artifacts\\build", compiler, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("install.ps1", compiler, StringComparison.Ordinal);
        Assert.Contains("SATAxisSetup.exe", compiler, StringComparison.Ordinal);
        Assert.Contains("MANIFEST-SHA256.txt", compiler, StringComparison.Ordinal);
        Assert.DoesNotContain("Compress-Archive", compiler, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Expand-Archive", compiler, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(".\\build.ps1", readme, StringComparison.Ordinal);
        Assert.Contains(".\\install.ps1", readme, StringComparison.Ordinal);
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
