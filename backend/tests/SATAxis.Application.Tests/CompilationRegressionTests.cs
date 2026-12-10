using System.Text;
using SATAxis.Application.Abstractions;
using Xunit;

namespace SATAxis.Application.Tests;

/// <summary>
/// Contratos de regresión de compilación, esquema e instalación.
/// </summary>
public sealed class CompilationRegressionTests
{
    private static readonly string Root = ResolveRepositoryRoot();

    [Fact]
    public void AccessImpactTestDoubleImplementsTheCurrentInterfaceContract()
    {
        var interfaceMethods = typeof(IAccessImpactService)
            .GetMethods()
            .Select(method => method.Name)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

        Assert.Contains(nameof(IAccessImpactService.ReconcilePersonAccessByInternalIdAsync), interfaceMethods);

        var integrationTests = Read(
            "backend", "tests", "SATAxis.Application.Tests", "TestDataScenarioIntegrationTests.cs");

        var classStart = integrationTests.IndexOf(
            "private sealed class RejectingAccessImpactService : IAccessImpactService",
            StringComparison.Ordinal);
        Assert.True(classStart >= 0, "No se encontró RejectingAccessImpactService.");

        var classEnd = integrationTests.IndexOf(
            "private sealed class RecordingAgileGovernanceStore",
            classStart,
            StringComparison.Ordinal);
        Assert.True(classEnd > classStart, "No se pudo delimitar RejectingAccessImpactService.");

        var implementation = integrationTests[classStart..classEnd];
        foreach (var methodName in interfaceMethods)
            Assert.Contains(methodName + "(", implementation, StringComparison.Ordinal);
    }

    [Fact]
    public void DemoDataCheckpointTransactionsMatchTheCurrentExecutionStrategyContract()
    {
        var demo = Read("backend", "src", "SATAxis.Infrastructure", "TestData", "Sets", "Default", "DefaultTestDataSet.cs");
        var contract = Read("backend", "tests", "SATAxis.Application.Tests", "SqlServerExecutionStrategyContractTests.cs");

        Assert.Contains("private async Task AddAndTrackAsync", demo, StringComparison.Ordinal);
        Assert.Contains("SataxisEfTransaction.ExecuteAsync(_db, async ct =>", demo, StringComparison.Ordinal);
        Assert.DoesNotContain("_db.Database.BeginTransactionAsync", demo, StringComparison.Ordinal);
        Assert.Contains(
            "Assert.Contains(\"SataxisEfTransaction.ExecuteAsync(_db, async ct =>\", demo",
            contract,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "Assert.DoesNotContain(\"SataxisEfTransaction.ExecuteAsync\", demo",
            contract,
            StringComparison.Ordinal);
    }

    [Fact]
    public void BackendCompilationAndTestDecisionRunBeforePublishingOrPackaging()
    {
        var compiler = Read("build.ps1");

        var buildIndex = compiler.IndexOf("'build', $solution", StringComparison.Ordinal);
        var testDecisionIndex = compiler.IndexOf("if ($SkipBackendTests)", StringComparison.Ordinal);
        var testIndex = compiler.IndexOf("Invoke-Native -Description 'Pruebas del backend'", StringComparison.Ordinal);
        var apiPublishIndex = compiler.IndexOf("Label = 'API'", StringComparison.Ordinal);
        var packageIndex = compiler.IndexOf("$packageInternalOutput", StringComparison.Ordinal);

        Assert.True(buildIndex >= 0, "Falta la compilación del backend.");
        Assert.True(testDecisionIndex > buildIndex, "La decisión de ejecutar pruebas backend debe tomarse después de compilar.");
        Assert.True(testIndex > testDecisionIndex, "Falta la fase de pruebas backend.");
        Assert.True(apiPublishIndex > testIndex, "La API no puede publicarse antes de decidir sobre las pruebas backend.");
        Assert.True(packageIndex > apiPublishIndex, "El paquete instalable no puede armarse antes de publicar el backend.");
    }

    [Fact]
    public void BackendSolutionsBuildExternalProcessTestAdapterInRequestedConfiguration()
    {
        const string adapterProjectGuid = "{4FD62FF8-09FB-4D61-AB5B-C6BF3BAE88C1}";
        var solutions = new[]
        {
            Read("backend", "SATAxis.sln"),
            Read("SATAxis.All.sln")
        };

        foreach (var solution in solutions)
        {
            Assert.Contains("SATAxis.ExternalProcessTestAdapter", solution, StringComparison.Ordinal);
            Assert.Contains($"{adapterProjectGuid}.Debug|Any CPU.Build.0 = Debug|Any CPU", solution, StringComparison.Ordinal);
            Assert.Contains($"{adapterProjectGuid}.Release|Any CPU.Build.0 = Release|Any CPU", solution, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void AgileTransactionsUseTheSharedExecutionStrategyRunner()
    {
        var enterprise = Read("backend", "src", "SATAxis.Infrastructure", "Services", "AgileEnterpriseService.cs");
        var rawStore = Read("backend", "src", "SATAxis.Infrastructure", "Services", "AgileRawSqlStore.cs");
        var runner = Read("backend", "src", "SATAxis.Infrastructure", "Persistence", "SataxisEfTransaction.cs");

        Assert.Contains("SataxisEfTransaction.ExecuteAsync(_db, async ct =>", enterprise, StringComparison.Ordinal);
        Assert.DoesNotContain("_db.Database.BeginTransactionAsync", enterprise, StringComparison.Ordinal);
        Assert.Contains("SataxisEfTransaction.ExecuteAsync(", rawStore, StringComparison.Ordinal);
        Assert.DoesNotContain("db.Database.BeginTransactionAsync", rawStore, StringComparison.Ordinal);
        Assert.Contains("if (db.Database.CurrentTransaction is not null)", runner, StringComparison.Ordinal);
        Assert.Contains("return await operation(cancellationToken);", runner, StringComparison.Ordinal);
    }

    [Fact]
    public void OptionalReferenceScenarioUsesAdSqlAndSapRoles()
    {
        var integration = Read("backend", "tests", "SATAxis.Application.Tests", "TestDataScenarioIntegrationTests.cs");
        var scenario = Read("backend", "src", "SATAxis.Infrastructure", "TestData", "Sets", "Default", "DefaultTestDataSet.EnterpriseScenario.cs");

        Assert.Contains("new[] { \"AdGroupMembership\", \"SapRoleProfile\", \"SqlEntitlementTable\" }", integration, StringComparison.Ordinal);
        Assert.Contains("MERGE seguridad.AccesosUsuarios WITH (HOLDLOCK)", integration, StringComparison.Ordinal);
        Assert.Contains("UPDATE seguridad.AccesosUsuarios", integration, StringComparison.Ordinal);
        Assert.Contains("SELECT CAST(CASE WHEN EXISTS", integration, StringComparison.Ordinal);
        Assert.Contains("EnterpriseSqlAccessMechanism(connectorExecutionMode)", scenario, StringComparison.Ordinal);
        // Capturar evidencia previa no habilita una compensación SQL no implementada.
        Assert.Contains("ExecutionMode = operation == \"Rollback\" ? \"Unavailable\" : mode", scenario, StringComparison.Ordinal);
        Assert.DoesNotContain("INSERT INTO dbo.SataxisCommercialApplicationPermissions", scenario, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("CREATE TABLE dbo.SataxisCommercialApplicationPermissions", scenario, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Assert.Contains(\"SqlDatabaseRole\", implementationTypes)", integration, StringComparison.Ordinal);
        Assert.DoesNotContain("Assert.Contains(\"SqlObjectGrant\", implementationTypes)", integration, StringComparison.Ordinal);
        Assert.DoesNotContain("Assert.Contains(\"SqlCustomCommand\", implementationTypes)", integration, StringComparison.Ordinal);
    }

    [Fact]
    public void InstallPackageRejectsSourcesAndScenarioKeepsNegativeAssertions()
    {
        var validator = Read("installer", "internal", "Test-SATAxisInstallPackage.ps1");
        var integration = Read(
            "backend", "tests", "SATAxis.Application.Tests", "TestDataScenarioIntegrationTests.cs");

        Assert.Contains("$forbiddenSources", validator, StringComparison.Ordinal);
        Assert.Contains("'.csproj'", validator, StringComparison.Ordinal);
        Assert.Contains("'.tsx'", validator, StringComparison.Ordinal);
        Assert.Contains("'package-lock.json'", validator, StringComparison.Ordinal);
        Assert.Contains("Assert.DoesNotContain(\"SataxisCommercialApplicationPermissions\"", integration, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "Assert.Contains(\"SataxisCommercialApplicationPermissions\"",
            integration,
            StringComparison.Ordinal);
    }

    [Fact]
    public void InstallPackageValidatorIsCompatibleWithWindowsPowerShell51()
    {
        var validator = Read("installer", "internal", "Test-SATAxisInstallPackage.ps1");

        Assert.Contains("#requires -version 5.1", validator, StringComparison.Ordinal);
        Assert.Contains("[System.Management.Automation.Language.Parser]::ParseFile", validator, StringComparison.Ordinal);
        Assert.Contains("ConvertFrom-Json", validator, StringComparison.Ordinal);
        Assert.Contains("SATAxisFileHash.ps1", validator, StringComparison.Ordinal);
        Assert.Contains("Get-SATAxisFileSha256", validator, StringComparison.Ordinal);
        Assert.DoesNotContain("??", validator, StringComparison.Ordinal);
    }

    [Fact]
    public void InstallerLoginValidationUsesSysUserResponseContract()
    {
        var core = Read("installer", "internal", "Invoke-SATAxisEnterpriseInstall.ps1");
        var loginResponse = Read("backend", "src", "SATAxis.Application", "Auth", "LoginResponse.cs");

        Assert.Contains("CurrentSysUserDto SysUser", loginResponse, StringComparison.Ordinal);
        Assert.Contains("$response.sysUser", core, StringComparison.Ordinal);
        Assert.DoesNotContain("$response.user", core, StringComparison.Ordinal);
    }

    [Fact]
    public void InstallerPersistsInternalSystemParametersWithoutPublicIdentifiers()
    {
        var core = Read("installer", "internal", "Invoke-SATAxisEnterpriseInstall.ps1");

        Assert.Contains(
            "INSERT INTO sataxis.SystemParameter (CreatedAt, UpdatedAt, IsDeleted",
            core,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "INSERT INTO sataxis.SystemParameter (PublicId",
            core,
            StringComparison.Ordinal);
    }

    [Fact]
    public void RuntimeManagerPersistsInternalSystemParametersWithoutPublicIdentifiers()
    {
        var runtimeManager = Read("scripts", "utilities", "administration", "Manage-SATAxisRuntime.ps1");

        Assert.Contains(
            "INSERT sataxis.SystemParameter(CreatedAt,UpdatedAt,IsDeleted",
            runtimeManager,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "INSERT sataxis.SystemParameter(PublicId",
            runtimeManager,
            StringComparison.Ordinal);
    }

    [Fact]
    public void InstallerRunsRuntimePreflightInOperationalOrder()
    {
        var core = Read("installer", "internal", "Invoke-SATAxisEnterpriseInstall.ps1");

        var stateIndex = core.IndexOf(
            "$runtimeStateBeforeMaintenance = Get-SATAxisRuntimeState",
            StringComparison.Ordinal);
        Assert.True(stateIndex >= 0, "Falta capturar el estado previo del runtime.");

        var stopApiServiceIndex = core.IndexOf("Stop-SATAxisApiService", stateIndex, StringComparison.Ordinal);
        Assert.True(stopApiServiceIndex > stateIndex, "El servicio API debe detenerse después de capturar el estado previo.");

        var stopPoolsIndex = core.IndexOf("Stop-SataxisPools", stopApiServiceIndex, StringComparison.Ordinal);
        Assert.True(stopPoolsIndex > stopApiServiceIndex, "Los AppPools proxy/Web deben detenerse después del servicio API.");

        var stopWorkerIndex = core.IndexOf("Stop-SATAxisWorkerService", stopPoolsIndex, StringComparison.Ordinal);
        Assert.True(stopWorkerIndex > stopPoolsIndex, "El Worker debe detenerse junto con los consumidores IIS.");

        var waitIndex = core.IndexOf(
            "Wait-SATAxisRuntimeConsumersStopped -MaximumWaitSeconds 1800",
            stopWorkerIndex,
            StringComparison.Ordinal);
        Assert.True(waitIndex > stopWorkerIndex, "Debe confirmarse la detención completa antes del preflight.");

        var preflightIndex = core.IndexOf(
            "Initialize-SATAxisRuntimeSqlIdentityBeforeMaintenance -cfg $cfg",
            waitIndex,
            StringComparison.Ordinal);
        Assert.True(preflightIndex > waitIndex, "El login runtime sólo puede consultarse después de detener consumidores.");

        var lifecycleIndex = core.IndexOf(
            "Write-Step \"Preparando ciclo de vida de la base SQL Server.\"",
            preflightIndex,
            StringComparison.Ordinal);
        Assert.True(lifecycleIndex > preflightIndex, "El ciclo de vida SQL sólo puede comenzar después del preflight runtime.");
    }

    [Fact]
    public void PackageInfoIsProductOnlyAndConnectorGeneric()
    {
        var packageInfo = Read("installer", "package-info.json");
        var validator = Read("installer", "internal", "Test-SATAxisInstallPackage.ps1");

        Assert.Contains("sataxis-enterprise-access-governance", packageInfo, StringComparison.Ordinal);
        Assert.Contains("\"buildMode\": \"direct repository build\"", packageInfo, StringComparison.Ordinal);
        Assert.Contains("\"packageEntryPoint\": \"install.ps1\"", packageInfo, StringComparison.Ordinal);
        Assert.Contains("\"graphicalEntryPoint\": \"SATAxisSetup.exe\"", packageInfo, StringComparison.Ordinal);
        Assert.Contains("\"requiresSourceCode\": false", packageInfo, StringComparison.Ordinal);
        Assert.Contains("\"supportsFolderInstallation\": true", packageInfo, StringComparison.Ordinal);
        Assert.DoesNotContain("BancoFederalGestionComercial", packageInfo, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("GG_SATAXIS", packageInfo, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("'package-info.json'", validator, StringComparison.Ordinal);
        Assert.Contains("build-result.json", validator, StringComparison.Ordinal);
        Assert.Contains("Test-Manifest", validator, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Category", "LegacyFrontendSourceInspection")]
    public void BuildUsesTheCurrentCheckoutWithoutZipExtraction()
    {
        var build = Read("build.ps1");

        Assert.Contains("$RepositoryRoot = $PSScriptRoot", build, StringComparison.Ordinal);
        Assert.Contains("backend\\SATAxis.sln", build, StringComparison.Ordinal);
        Assert.Contains("frontend", build, StringComparison.Ordinal);
        Assert.DoesNotContain("Expand-Archive", build, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Compress-Archive", build, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void BuildBacksUpPreviousOutputOnlyWhenExplicitlyRequested()
    {
        var build = Read("build.ps1");

        Assert.Contains("[switch]$BackupPreviousBuild", build, StringComparison.Ordinal);
        Assert.Contains("if ($BackupPreviousBuild)", build, StringComparison.Ordinal);
        Assert.Contains("elseif ($SkipRebuild)", build, StringComparison.Ordinal);
        Assert.Contains("Remove-Item -LiteralPath $OutputDirectory -Recurse -Force", build, StringComparison.Ordinal);
        Assert.Contains("Remove-Item -LiteralPath $reusableBackendOutput -Recurse -Force", build, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildNativeRunnerUsesExitCodeInsteadOfTreatingStderrAsFailure()
    {
        var build = Read("build.ps1");

        Assert.Contains("$previousErrorActionPreference = $ErrorActionPreference", build, StringComparison.Ordinal);
        Assert.Contains("$ErrorActionPreference = 'Continue'", build, StringComparison.Ordinal);
        Assert.Contains("& $FilePath @Arguments 2>&1", build, StringComparison.Ordinal);
        Assert.Contains("$exitCode = $LASTEXITCODE", build, StringComparison.Ordinal);
        Assert.Contains("$ErrorActionPreference = $previousErrorActionPreference", build, StringComparison.Ordinal);
        Assert.Contains("if ([int]$exitCode -ne 0)", build, StringComparison.Ordinal);
    }

    [Fact]
    public void LocalDevelopmentWorkflowIsPortableAndKeepsSecretsOutsideTheRepository()
    {
        var workflow = Read("scripts", "utilities", "development", "Invoke-SATAxisLocalWorkflow.ps1");
        var reset = Read("scripts", "utilities", "development", "Reset-LocalSATAxis.ps1");
        var installer = Read("scripts", "utilities", "development", "Install-LocalSATAxis.ps1");
        var profileInitializer = Read("scripts", "utilities", "development", "Initialize-LocalSATAxisInstallProfile.ps1");
        var skill = Read(".agents", "skills", "run-sataxis-local-workflow", "SKILL.md");
        var agentRules = Read("AGENTS.md");

        Assert.Contains("[ValidateSet('BuildCleanInstall', 'BuildClean', 'BuildInstall', 'Clean', 'Build')]", workflow, StringComparison.Ordinal);
        Assert.Contains("'Build' { @('Build') }", workflow, StringComparison.Ordinal);
        Assert.Contains("'BuildCleanInstall' { @('Build', 'Clean', 'Install') }", workflow, StringComparison.Ordinal);
        Assert.Contains("'Clean' { @('Clean') }", workflow, StringComparison.Ordinal);
        Assert.Contains("Join-Path $root 'artifacts\\build'", workflow, StringComparison.Ordinal);
        Assert.Contains("[switch]$SkipSlowBackendTests = $true", workflow, StringComparison.Ordinal);
        Assert.Contains("[switch]$SkipSlowBackendTests = $true", Read("build.ps1"), StringComparison.Ordinal);
        Assert.Contains("$buildArguments += '-SkipSlowBackendTests'", workflow, StringComparison.Ordinal);
        Assert.Contains("$buildArguments += '-IncludeSlowBackendTests'", workflow, StringComparison.Ordinal);
        Assert.Contains("[Environment]::MachineName", reset, StringComparison.Ordinal);
        Assert.DoesNotContain("NOVASYS-TP2", reset, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("$runtimeTransitionTimeoutSeconds = 1800", reset, StringComparison.Ordinal);
        Assert.Contains("function Wait-SATAxisResetIisAppPoolState", reset, StringComparison.Ordinal);
        Assert.Contains("function Wait-SATAxisResetWindowsServiceState", reset, StringComparison.Ordinal);
        Assert.Contains("function Wait-SATAxisResetWindowsServiceRemoved", reset, StringComparison.Ordinal);
        Assert.DoesNotContain("no se detuvo en 30 segundos", reset, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("WaitForStatus('Stopped', [TimeSpan]::FromSeconds(30))", reset, StringComparison.Ordinal);
        Assert.Contains("SATAXIS_LOCAL_INSTALL_PROFILE", installer, StringComparison.Ordinal);
        Assert.Contains("Assert-NoRestartCommands", installer, StringComparison.Ordinal);
        Assert.DoesNotContain("[System.Windows.Forms.MessageBox]::Show", installer, StringComparison.Ordinal);
        Assert.True(
            installer.IndexOf("Write-Host 'Instalacion local de SATAxis finalizada correctamente.'", StringComparison.Ordinal) >
            installer.IndexOf("if ([int]$installExitCode -ne 0)", StringComparison.Ordinal));
        Assert.Contains("ConvertFrom-SecureString -SecureString $RuntimeSqlPassword", profileInitializer, StringComparison.Ordinal);
        Assert.Contains("ConvertFrom-SecureString -SecureString $AdminPassword", profileInitializer, StringComparison.Ordinal);
        Assert.Contains("LOCALAPPDATA", profileInitializer, StringComparison.Ordinal);
        Assert.DoesNotContain("C:\\Users\\mauro", workflow + installer + profileInitializer, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("/build-clean-install", skill, StringComparison.Ordinal);
        Assert.Contains("/clean", skill, StringComparison.Ordinal);
        Assert.Contains("run-sataxis-local-workflow", agentRules, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Category", "LegacyFrontendSourceInspection")]
    public void TechnicalPermissionEditorUsesGenericCustomerConnectorTemplates()
    {
        var editor = string.Concat(
            Read("frontend", "src", "features", "functional-access", "pages", "FunctionalAccessCatalogPage.tsx"),
            Read("frontend", "src", "features", "functional-access", "components", "FunctionalAccessForms.tsx"),
            Read("frontend", "src", "features", "functional-access", "functionalAccessModel.ts"));

        Assert.DoesNotContain("Plantilla AD genérica", editor, StringComparison.Ordinal);
        Assert.Contains("Esta operación no admite comandos configurados por el usuario",
            System.Text.RegularExpressions.Regex.Replace(editor, @"\s+", " "), StringComparison.Ordinal);
        Assert.Contains("effectiveCommandTemplate", editor, StringComparison.Ordinal);
        Assert.DoesNotContain("ID interno", editor, StringComparison.Ordinal);
        Assert.Contains("Operaciones del Permiso Técnico", editor, StringComparison.Ordinal);
        Assert.Contains("Query: \"Consulta\"", editor, StringComparison.Ordinal);
        Assert.Contains("executionMode", editor, StringComparison.Ordinal);
        Assert.DoesNotContain("Banco Federal", editor, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("BancoFederalGestionComercial", editor, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("SataxisCommercialApplicationPermissions", editor, StringComparison.OrdinalIgnoreCase);
    }





    [Fact]
    public void InstallerIsProductOnlyWithoutLaboratoryMessages()
    {
        var core = Read("installer", "internal", "Invoke-SATAxisEnterpriseInstall.ps1");
        var setup = Read("installer", "setup", "SATAxisSetup.cs");

        Assert.Contains("Backup-SATAxisInstalledRuntime", core, StringComparison.Ordinal);
        Assert.Contains("Restore-SATAxisInstalledRuntime", core, StringComparison.Ordinal);
        Assert.Contains("Backup-SATAxisNamedDatabase", core, StringComparison.Ordinal);
        Assert.Contains("Restore-SATAxisNamedDatabaseFromVerifiedBackup", core, StringComparison.Ordinal);
        Assert.Contains("Remove-SATAxisDatabaseCreatedByInstaller", core, StringComparison.Ordinal);
        Assert.Contains("COPY_ONLY", core, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("RESTORE VERIFYONLY", core, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Confirmar recreación de SATAxis", setup, StringComparison.Ordinal);
        foreach (var forbidden in new[]
        {
            "BancoFederalGestionComercial",
            "Aislamiento confirmado:",
            "No se modificará Active Directory",
            "ninguna base externa",
            "datos de prueba quedan fuera",
            "$externalApplicationDatabase",
            "$manageReferenceDemoPlatform"
        })
        {
            Assert.DoesNotContain(forbidden, core, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(forbidden, setup, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void ExistingRuntimeSqlLoginIsRecoveredWithConsumersStoppedAndNeverRotatedImplicitly()
    {
        var core = Read("installer", "internal", "Invoke-SATAxisEnterpriseInstall.ps1");
        var setup = Read("installer", "setup", "SATAxisSetup.cs");
        var manager = Read("scripts", "utilities", "administration", "Manage-SATAxisRuntime.ps1");

        Assert.Contains("function Get-SATAxisInstalledRuntimeSqlCredential", core, StringComparison.Ordinal);
        Assert.Contains("function Initialize-SATAxisRuntimeSqlIdentityBeforeMaintenance", core, StringComparison.Ordinal);
        Assert.Contains("function Unlock-SATAxisRuntimeSqlLoginWithoutPasswordChange", core, StringComparison.Ordinal);
        Assert.Contains("function Wait-SATAxisRuntimeConsumersStopped", core, StringComparison.Ordinal);
        Assert.Contains("function Wait-SATAxisWindowsServiceState", core, StringComparison.Ordinal);
        Assert.Contains("checkpoint=", core, StringComparison.Ordinal);
        Assert.Contains("esperaWindows=", core, StringComparison.Ordinal);
        Assert.Contains("pendientes:", core, StringComparison.Ordinal);
        Assert.DoesNotContain("WaitForStatus('Stopped',[TimeSpan]::FromSeconds(45))", core, StringComparison.Ordinal);
        Assert.DoesNotContain("WaitForStatus('Running',[TimeSpan]::FromSeconds(30))", core, StringComparison.Ordinal);
        Assert.Contains("function Test-SATAxisRuntimeSqlCredential", core, StringComparison.Ordinal);
        Assert.Contains("function Remove-SATAxisRuntimeSqlLoginCreatedByInstaller", core, StringComparison.Ordinal);
        Assert.Contains("ALTER LOGIN $loginName DISABLE", core, StringComparison.Ordinal);
        Assert.Contains("FROM sys.dm_exec_sessions", core, StringComparison.Ordinal);
        Assert.Contains("SET @killCommand=N'KILL ' + CONVERT(nvarchar(12),@sessionId);", core, StringComparison.Ordinal);
        Assert.Contains("EXEC sys.sp_executesql @killCommand;", core, StringComparison.Ordinal);
        Assert.Contains("'-V','11'", core, StringComparison.Ordinal);
        Assert.DoesNotContain("'-V','16'", core, StringComparison.Ordinal);
        Assert.True(
            core.IndexOf("ALTER LOGIN $loginName DISABLE", StringComparison.Ordinal) <
            core.IndexOf("DROP LOGIN $loginName", StringComparison.Ordinal),
            "El rollback debe impedir nuevas conexiones y cerrar sesiones antes de eliminar el login.");
        Assert.Contains("Login SQL runtime desbloqueado sin modificar la contraseña", core, StringComparison.Ordinal);
        Assert.Contains("Credencial ingresada del login SQL runtime existente validada", core, StringComparison.Ordinal);
        Assert.Contains("Credencial protegida del login SQL runtime existente validada", core, StringComparison.Ordinal);
        Assert.Contains("la contraseña no fue modificada", core, StringComparison.Ordinal);
        Assert.Contains("'-I','-x','-l'", core, StringComparison.Ordinal);
        Assert.DoesNotContain("function Repair-SATAxisRuntimeSqlLoginFromInstalledCredential", core, StringComparison.Ordinal);
        Assert.DoesNotContain("ALTER LOGIN $loginName WITH PASSWORD", core, StringComparison.Ordinal);
        Assert.DoesNotContain("ALTER LOGIN $loginIdentifier WITH PASSWORD", core, StringComparison.Ordinal);
        Assert.DoesNotContain("ELSE IF $alterExisting = 1", core, StringComparison.Ordinal);
        Assert.DoesNotContain("Creando/actualizando login SQL runtime", core, StringComparison.Ordinal);

        var unlockStart = core.IndexOf(
            "function Unlock-SATAxisRuntimeSqlLoginWithoutPasswordChange",
            StringComparison.Ordinal);
        var unlockEnd = core.IndexOf(
            "function Test-SATAxisRuntimeSqlCredential",
            unlockStart,
            StringComparison.Ordinal);
        Assert.True(unlockStart >= 0 && unlockEnd > unlockStart, "Falta el bloque de recuperación de lockout.");
        var unlockBlock = core.Substring(unlockStart, unlockEnd - unlockStart);
        Assert.Contains("CHECK_POLICY = OFF", unlockBlock, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("CHECK_POLICY = ON", unlockBlock, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("WITH PASSWORD", unlockBlock, StringComparison.OrdinalIgnoreCase);

        var stopRuntimeIndex = core.IndexOf(
            "Deteniendo temporalmente SATAxisApi, proxy IIS, Web y SATAxisWorker antes de validar el login SQL runtime",
            StringComparison.Ordinal);
        var preflightIndex = core.IndexOf(
            "Initialize-SATAxisRuntimeSqlIdentityBeforeMaintenance -cfg $cfg",
            StringComparison.Ordinal);
        var lifecycleIndex = core.IndexOf(
            "Invoke-ApiDbInit -cfg $cfg -ApiDst $apiDst",
            StringComparison.Ordinal);

        Assert.True(stopRuntimeIndex >= 0, "Falta detener consumidores antes del preflight.");
        Assert.True(preflightIndex > stopRuntimeIndex, "Los consumidores deben detenerse antes de consultar, desbloquear o probar el login runtime.");
        Assert.Contains("Wait-SATAxisRuntimeConsumersStopped -MaximumWaitSeconds 1800", core, StringComparison.Ordinal);
        Assert.Contains("SATAxisApi, proxy IIS, Web y SATAxisWorker confirmados como detenidos", core, StringComparison.Ordinal);
        Assert.True(lifecycleIndex > preflightIndex, "El DbInstaller debe ejecutarse después del preflight de credenciales.");

        var candidateStart = core.IndexOf("$candidatePassword = ''", StringComparison.Ordinal);
        var providedCandidateIndex = core.IndexOf(
            "if (-not [string]::IsNullOrWhiteSpace([string]$cfg.RuntimeSqlPassword))",
            candidateStart,
            StringComparison.Ordinal);
        var installedCandidateIndex = core.IndexOf(
            "elseif ($null -ne $installedCredential)",
            candidateStart,
            StringComparison.Ordinal);
        Assert.True(candidateStart >= 0 && providedCandidateIndex > candidateStart, "Falta elegir la credencial candidata.");
        Assert.True(installedCandidateIndex > providedCandidateIndex, "La credencial ingresada debe tener prioridad sobre una credencial DPAPI anterior.");

        Assert.Contains("Crear el login únicamente si no existe", setup, StringComparison.Ordinal);
        Assert.Contains("Clave runtime SQL existente o nueva", setup, StringComparison.Ordinal);
        Assert.Contains("limpia el bloqueo sin cambiar la clave", setup, StringComparison.Ordinal);
        Assert.Contains("Generada para login nuevo", setup, StringComparison.Ordinal);
        Assert.Contains("Ingresada por cliente", setup, StringComparison.Ordinal);
        Assert.Contains("Los secretos se conservan hasta terminar cualquier rollback.", core, StringComparison.Ordinal);
        var outerCatchIndex = core.LastIndexOf("catch {", StringComparison.Ordinal);
        var outerFinallyIndex = core.LastIndexOf("finally {", StringComparison.Ordinal);
        var finalSecretCleanupIndex = core.LastIndexOf(
            "foreach ($secretProperty in @('AdminPassword','SqlPassword','RuntimeSqlPassword'",
            StringComparison.Ordinal);
        Assert.True(outerCatchIndex >= 0, "Falta el bloque catch exterior de instalación.");
        Assert.True(outerFinallyIndex > outerCatchIndex, "Los secretos deben limpiarse después del rollback.");
        Assert.True(finalSecretCleanupIndex > outerCatchIndex, "La limpieza final no puede ejecutarse antes del rollback.");
        Assert.Contains("DiagnoseSqlRuntime", manager, StringComparison.Ordinal);
        Assert.Contains("function Show-SqlRuntimeDiagnosis", manager, StringComparison.Ordinal);
        Assert.Contains("finalizado sin realizar cambios", manager, StringComparison.Ordinal);
    }

    [Fact]
    public void RuntimeSqlCredentialVerificationAvoidsPowerShellConstructorArgumentBinding()
    {
        var core = Read("installer", "internal", "Invoke-SATAxisEnterpriseInstall.ps1");

        Assert.DoesNotContain(
            "New-Object System.Data.SqlClient.SqlConnection $builder.ConnectionString",
            core,
            StringComparison.Ordinal);
        Assert.Contains(
            "New-Object -TypeName System.Data.SqlClient.SqlConnection",
            core,
            StringComparison.Ordinal);
        Assert.Contains(
            "$connection.ConnectionString =",
            core,
            StringComparison.Ordinal);
    }

    [Fact]
    public void RuntimeSqlConnectionBuildersUseCanonicalKeywordsOnWindowsPowerShell51()
    {
        var core = Read("installer", "internal", "Invoke-SATAxisEnterpriseInstall.ps1");
        var manager = Read("scripts", "utilities", "administration", "Manage-SATAxisRuntime.ps1");

        foreach (var script in new[] { core, manager })
        {
            Assert.Contains("$builder['Data Source']", script, StringComparison.Ordinal);
            Assert.Contains("$builder['Initial Catalog']", script, StringComparison.Ordinal);
            Assert.Contains("$builder['User ID']", script, StringComparison.Ordinal);
            Assert.Contains("$builder['Password']", script, StringComparison.Ordinal);
            Assert.DoesNotContain("$builder.DataSource =", script, StringComparison.Ordinal);
            Assert.DoesNotContain("$builder.InitialCatalog =", script, StringComparison.Ordinal);
            Assert.DoesNotContain("$builder.UserID =", script, StringComparison.Ordinal);
            Assert.DoesNotContain("New-Object System.Data.SqlClient.SqlConnection $builder.ConnectionString", script, StringComparison.Ordinal);
        }

        Assert.Contains("New-SqlRuntimeConnectionString", manager, StringComparison.Ordinal);
        Assert.Contains("New-Object -TypeName System.Data.SqlClient.SqlConnection", core, StringComparison.Ordinal);
        Assert.Contains("$builder.psbase.ConnectionString = $ConnectionString", core, StringComparison.Ordinal);
        Assert.Contains("function Get-SATAxisRuntimeConnectionString", core, StringComparison.Ordinal);
        Assert.Contains("$builder['MultipleActiveResultSets'] = $false", core, StringComparison.Ordinal);
        Assert.Contains("$builder['MultipleActiveResultSets'] = $false", manager, StringComparison.Ordinal);
        Assert.DoesNotContain("$builder['MultipleActiveResultSets'] = $true", core, StringComparison.Ordinal);
        Assert.DoesNotContain("$builder['MultipleActiveResultSets'] = $true", manager, StringComparison.Ordinal);
        Assert.DoesNotContain("return \"Server=$($cfg.SqlServer);Database=$($cfg.DatabaseName);User ID=", core, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Category", "LegacyFrontendSourceInspection")]
    public void InstallerSupportsExclusiveHttpOrEndToEndHttpsWithManagedLoopbackResolution()
    {
        var core = Read("installer", "internal", "Invoke-SATAxisEnterpriseInstall.ps1");
        var configuration = Read("installer", "internal", "SATAxisInstallerConfiguration.ps1");
        var setup = Read("installer", "setup", "SATAxisSetup.cs");
        var frontendApi = Read("frontend", "src", "services", "api.ts");
        var frontendWebConfig = Read("frontend", "public", "web.config");
        var frontendAssetsWebConfig = Read("frontend", "public", "assets", "web.config");
        var manager = Read("scripts", "utilities", "administration", "Manage-SATAxisRuntime.ps1");
        var prerequisites = Read("installer", "internal", "Initialize-SATAxisPrerequisites.ps1");
        var apiProgram = Read("backend", "src", "SATAxis.Api", "Program.cs");

        Assert.DoesNotContain("'ServerAccessHost'", configuration, StringComparison.Ordinal);
        Assert.Contains("'PublicDnsName'", configuration, StringComparison.Ordinal);
        Assert.Contains("'PublicScheme'", configuration, StringComparison.Ordinal);
        Assert.Contains("'CertificatePfxPath'", configuration, StringComparison.Ordinal);
        Assert.Contains("'CertificatePfxPassword'", configuration, StringComparison.Ordinal);
        Assert.Contains("ApiDnsName = $apiDnsName", configuration, StringComparison.Ordinal);
        Assert.Contains("$apiDnsName = ConvertTo-SATAxisHttpHost -Value ('api.' + $dnsName)", configuration, StringComparison.Ordinal);
        Assert.Contains("ApiPublicUrl = (Get-SATAxisHttpUrl -HostName $apiDnsName -Port $apiPort -Scheme $publicScheme)", configuration, StringComparison.Ordinal);
        Assert.Contains("PublicWebOrigin = (Get-SATAxisHttpUrl -HostName $dnsName -Port $webPort -Scheme $publicScheme)", configuration, StringComparison.Ordinal);
        Assert.Contains("InternalApiUrl = (Get-SATAxisHttpUrl", configuration, StringComparison.Ordinal);
        Assert.Contains("ApiServicePort debe ser distinto de los puertos publicos de API y Web", configuration, StringComparison.Ordinal);
        Assert.Contains("ApiPort = 80", configuration, StringComparison.Ordinal);
        Assert.Contains("WebPort = 80", configuration, StringComparison.Ordinal);
        Assert.Contains("$isDefaultPort = ($Scheme -eq 'http' -and $Port -eq 80) -or ($Scheme -eq 'https' -and $Port -eq 443)", configuration, StringComparison.Ordinal);
        Assert.Contains("HTTPS requiere CertificatePfxPath", configuration, StringComparison.Ordinal);
        Assert.Contains("HTTPS requiere CertificatePfxPassword", configuration, StringComparison.Ordinal);
        Assert.Contains("'ApiServicePort'", configuration, StringComparison.Ordinal);
        Assert.DoesNotContain("IP o nombre del servidor", setup, StringComparison.Ordinal);
        Assert.Contains("\"Protocolo publico\"", setup, StringComparison.Ordinal);
        Assert.Contains("new string[] { \"HTTPS\", \"HTTP\" }, \"HTTPS\"", setup, StringComparison.Ordinal);
        Assert.Contains("Nombre DNS Web de SATAxis", setup, StringComparison.Ordinal);
        Assert.Contains("Nombre DNS API (calculado)", setup, StringComparison.Ordinal);
        Assert.Contains("Certificado servidor PFX", setup, StringComparison.Ordinal);
        Assert.Contains("Clave del PFX", setup, StringComparison.Ordinal);
        Assert.Contains("GetSuggestedPublicDnsName()", setup, StringComparison.Ordinal);
        Assert.Contains("GetApiDnsName(txtPublicDnsName.Text)", setup, StringComparison.Ordinal);
        Assert.Contains("\"Puerto API publico\", \"443\"", setup, StringComparison.Ordinal);
        Assert.Contains("\"Puerto Web\", \"443\"", setup, StringComparison.Ordinal);
        Assert.Contains("WriteProtectedConfig(configPath", setup, StringComparison.Ordinal);
        Assert.Contains("SafeRedact(r, txtCertificatePfxPassword.Text)", setup, StringComparison.Ordinal);
        Assert.DoesNotContain("Web y API pueden compartir puerto porque usan hostnames distintos", setup, StringComparison.Ordinal);
        Assert.Contains("private void UpdateRequiredFieldState()", setup, StringComparison.Ordinal);
        Assert.Contains("label.Text = required ? baseText + \" *\" : baseText", setup, StringComparison.Ordinal);
        Assert.Contains("SetRequired(txtRuntimeSqlPassword, sqlRuntime && !runtimeProviderReference)", setup, StringComparison.Ordinal);
        Assert.Contains("SetRequired(txtApiServicePassword, apiCustomIdentity)", setup, StringComparison.Ordinal);
        Assert.Contains("SetRequired(txtWorkerPassword, workerCustomIdentity)", setup, StringComparison.Ordinal);
        Assert.Contains("SetRequired(txtPamEndpoint, endpointRequired)", setup, StringComparison.Ordinal);
        Assert.Contains("Ingrese el nombre visible del administrador local", setup, StringComparison.Ordinal);
        Assert.Contains("Ingrese la contraseña de la cuenta SQL runtime o seleccione una referencia PAM/PUM", setup, StringComparison.Ordinal);
        Assert.Contains("Ingrese una cuenta gMSA válida para el Worker; debe finalizar con $", setup, StringComparison.Ordinal);
        Assert.DoesNotContain("ServerAccessHost", setup, StringComparison.Ordinal);
        Assert.DoesNotContain("DefaultWebSiteApplications", setup, StringComparison.Ordinal);
        Assert.DoesNotContain("DedicatedSites", setup, StringComparison.Ordinal);
        Assert.Contains("function Test-SATAxisDedicatedSitePorts", core, StringComparison.Ordinal);
        Assert.Contains("function Test-SATAxisDnsConfiguration", core, StringComparison.Ordinal);
        Assert.Contains("New-Website -Name $site.Name", core, StringComparison.Ordinal);
        Assert.Contains("-HostHeader $site.HostName", core, StringComparison.Ordinal);
        Assert.Contains("-Ssl -SslFlags 1", core, StringComparison.Ordinal);
        Assert.Contains("$binding.AddSslCertificate([string]$cfg.CertificateThumbprint,'My')", core, StringComparison.Ordinal);
        Assert.Contains("$certificateHash -is [byte[]]", core, StringComparison.Ordinal);
        Assert.Contains("([string]$certificateHash -replace '[^0-9A-Fa-f]','').ToUpperInvariant()", core, StringComparison.Ordinal);
        Assert.DoesNotContain("[byte[]]$binding.certificateHash", core, StringComparison.Ordinal);
        Assert.DoesNotContain("-HostHeader ''", core, StringComparison.Ordinal);
        Assert.Contains("function Test-SATAxisIisHostHeadersOverlap", core, StringComparison.Ordinal);
        Assert.Contains("Test-SATAxisIisHostHeadersOverlap -ExistingHost ([string]$_.HostHeader)", core, StringComparison.Ordinal);
        Assert.Contains("El binding {0} {1}:{2}", core, StringComparison.Ordinal);
        Assert.Contains("Kestrel loopback exclusivo", core, StringComparison.Ordinal);
        Assert.Contains("function New-SATAxisIisRequestHeaders", core, StringComparison.Ordinal);
        Assert.Contains("$headers = @{ Host = $hostHeader }", core, StringComparison.Ordinal);
        Assert.Contains("New-SATAxisIisRequestHeaders -cfg $cfg -Site Api -Port ([int]$cfg.ApiPort)", core, StringComparison.Ordinal);
        Assert.Contains("New-SATAxisIisRequestHeaders -cfg $cfg -Site Web -Port ([int]$cfg.WebPort)", core, StringComparison.Ordinal);
        Assert.Contains("Get-SATAxisHttpUrl -HostName ([string]$cfg.ApiDnsName)", core, StringComparison.Ordinal);
        Assert.Contains("Get-SATAxisHttpUrl -HostName ([string]$cfg.PublicDnsName)", core, StringComparison.Ordinal);
        Assert.DoesNotContain("$cfg.ServerAccessHost", core, StringComparison.Ordinal);
        Assert.Contains("function Set-SATAxisFirewallRules", core, StringComparison.Ordinal);
        Assert.Contains("if ([int]$cfg.ApiPort -ne [int]$cfg.WebPort)", core, StringComparison.Ordinal);
        Assert.Contains("function Remove-SATAxisLegacyIisApplications", core, StringComparison.Ordinal);
        Assert.Contains("function Get-SATAxisAllowedApiOrigins", core, StringComparison.Ordinal);
        Assert.Contains("function Get-SATAxisAllowedApiConnectSources", core, StringComparison.Ordinal);
        Assert.Contains("Normalize-SATAxisFrontendWebConfig -WebPath $webDst -cfg $cfg", core, StringComparison.Ordinal);
        Assert.Contains("La politica CSP del frontend no permite conectar con la API", core, StringComparison.Ordinal);
        Assert.Contains("apiUseBrowserHost=$false", core, StringComparison.Ordinal);
        Assert.Contains("runtime.apiUseBrowserHost === true", frontendApi, StringComparison.Ordinal);
        Assert.Contains("Content-Security-Policy", frontendWebConfig, StringComparison.Ordinal);
        Assert.Contains("<staticContent>", frontendAssetsWebConfig, StringComparison.Ordinal);
        Assert.Contains("Set-SATAxisApiService.ps1", core, StringComparison.Ordinal);
        Assert.Contains("Set-SATAxisApiProxy.ps1", core, StringComparison.Ordinal);
        Assert.Contains("Get-SATAxisInternalApiBaseUrl", core, StringComparison.Ordinal);
        Assert.Contains("127.0.0.1", core, StringComparison.Ordinal);
        Assert.Contains("function Test-SATAxisTransportCertificate", core, StringComparison.Ordinal);
        Assert.Contains("function Test-SATAxisCertificateDnsName", core, StringComparison.Ordinal);
        Assert.Contains("$certificateLabels = @($certificateDnsName -split '\\.')", core, StringComparison.Ordinal);
        Assert.Contains("$certificateLabels[$index] -eq '*'", core, StringComparison.Ordinal);
        Assert.Contains("Test-SATAxisCertificateDnsName -CertificateDnsName $_ -RequiredDnsName $webDns", core, StringComparison.Ordinal);
        Assert.Contains("Test-SATAxisCertificateDnsName -CertificateDnsName $_ -RequiredDnsName $apiDns", core, StringComparison.Ordinal);
        Assert.DoesNotContain("$dnsNames -contains $webDns", core, StringComparison.Ordinal);
        Assert.DoesNotContain("$dnsNames -contains $apiDns", core, StringComparison.Ordinal);
        Assert.Contains("No se admiten certificados autofirmados", core, StringComparison.Ordinal);
        Assert.Contains("1.3.6.1.5.5.7.3.1", core, StringComparison.Ordinal);
        Assert.Contains("X509RevocationMode]::NoCheck", core, StringComparison.Ordinal);
        Assert.DoesNotContain("X509RevocationMode]::Online", core, StringComparison.Ordinal);
        Assert.Contains("Import-PfxCertificate", core, StringComparison.Ordinal);
        Assert.Contains("# BEGIN SATAXIS MANAGED", core, StringComparison.Ordinal);
        Assert.Contains("127.0.0.1 $([string]$cfg.ApiDnsName)", core, StringComparison.Ordinal);
        Assert.Contains("Restore-SATAxisHostsState -State $hostsState", core, StringComparison.Ordinal);
        Assert.Contains("CertificatePfxPassword", core, StringComparison.Ordinal);
        var proxy = Read("installer", "internal", "Set-SATAxisApiProxy.ps1");
        Assert.Contains("ARR agrega X-Forwarded-For", proxy, StringComparison.Ordinal);
        Assert.Contains("HTTP_X_FORWARDED_PROTO", proxy, StringComparison.Ordinal);
        Assert.Contains("HTTP_X_FORWARDED_HOST", proxy, StringComparison.Ordinal);
        Assert.Contains("$targetUrl = $PublicScheme + '://' + $normalizedInternalHost", proxy, StringComparison.Ordinal);
        Assert.DoesNotContain("<webSocket enabled=\"true\"", proxy, StringComparison.Ordinal);
        Assert.DoesNotContain("<serverRuntime", proxy, StringComparison.Ordinal);
        Assert.DoesNotContain("<proxy enabled=\"true\"", proxy, StringComparison.Ordinal);
        Assert.DoesNotContain("<handlers>", proxy, StringComparison.Ordinal);
        Assert.DoesNotContain("<remove name=\"OPTIONSVerbHandler\" />", proxy, StringComparison.Ordinal);
        Assert.DoesNotContain("'unlock','config'", proxy, StringComparison.Ordinal);
        Assert.Contains("'-section:system.webServer/proxy'", proxy, StringComparison.Ordinal);
        Assert.Contains("Set-SATAxisIisWebConfigDelegation", core, StringComparison.Ordinal);
        Assert.Contains("Delegacion de web.config validada y limitada al sitio", core, StringComparison.Ordinal);
        Assert.Contains("& $appcmd unlock config $siteName $sectionArgument", core, StringComparison.Ordinal);
        Assert.DoesNotContain("& $appcmd unlock config $configurationPath $sectionArgument", core, StringComparison.Ordinal);
        Assert.DoesNotContain("& $appcmd unlock config $sectionArgument", core, StringComparison.Ordinal);
        Assert.Contains("$apiHandlersSection = 'system.webServer/handlers'", core, StringComparison.Ordinal);
        Assert.DoesNotContain("'system.webServer/handlers',", core, StringComparison.Ordinal);
        Assert.Contains("$handlersListArguments = @(", core, StringComparison.Ordinal);
        Assert.Contains("'/config:*'", core, StringComparison.Ordinal);
        Assert.Contains("$removeOptionsHandlerArgument = \"/-[name='OPTIONSVerbHandler']\"", core, StringComparison.Ordinal);
        Assert.Contains("& $appcmd set config $apiConfigurationPath $handlersSectionArgument $removeOptionsHandlerArgument '/commit:apphost'", core, StringComparison.Ordinal);
        Assert.Contains("OPTIONSVerbHandler continua activo", core, StringComparison.Ordinal);
        Assert.Contains("handlers configurado en ApplicationHost.config solamente para el sitio", core, StringComparison.Ordinal);
        Assert.DoesNotContain("handlers validado desde web.config", core, StringComparison.Ordinal);
        Assert.Contains("'system.webServer/webSocket'", core, StringComparison.Ordinal);
        Assert.Contains("'system.webServer/httpErrors'", core, StringComparison.Ordinal);
        Assert.Contains("'system.webServer/security/requestFiltering'", core, StringComparison.Ordinal);
        Assert.Contains("'system.webServer/serverRuntime'", core, StringComparison.Ordinal);
        Assert.Contains("('/enabled:true')", core, StringComparison.Ordinal);
        Assert.Contains("$certificationEvidenceRequestBytes", core, StringComparison.Ordinal);
        Assert.Contains("('/uploadReadAheadSize:{0}' -f $certificationEvidenceRequestBytes)", core, StringComparison.Ordinal);
        Assert.Contains("@('/commit:apphost')", core, StringComparison.Ordinal);
        Assert.Contains("webSocket y serverRuntime configurados en ApplicationHost.config solamente para el sitio", core, StringComparison.Ordinal);
        Assert.Contains("list config -section:system.webServer/rewrite/rules", core, StringComparison.Ordinal);
        Assert.Contains("'system.webServer/rewrite/rules'", prerequisites, StringComparison.Ordinal);
        Assert.Contains("'system.webServer/rewrite/allowedServerVariables'", prerequisites, StringComparison.Ordinal);
        Assert.Contains("Get-IisConfigurationSectionState -Section 'system.webServer/proxy'", prerequisites, StringComparison.Ordinal);
        Assert.DoesNotContain("msiexec", prerequisites, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Register-IisRewriteSectionDefinition", prerequisites, StringComparison.Ordinal);
        Assert.Contains("'system.webServer/rewrite/rules'", core, StringComparison.Ordinal);
        Assert.Contains("'system.webServer/staticContent'", core, StringComparison.Ordinal);
        Assert.Contains("'system.webServer/httpProtocol'", core, StringComparison.Ordinal);

        var suspendWebConfigIndex = core.IndexOf(
            "Move-Item -LiteralPath $webConfigPath -Destination $suspendedPath -Force",
            StringComparison.Ordinal);
        var unlockSiteSectionIndex = core.IndexOf(
            "& $appcmd unlock config $siteName $sectionArgument",
            suspendWebConfigIndex,
            StringComparison.Ordinal);
        var configureApiHandlersIndex = core.IndexOf(
            "& $appcmd set config $apiConfigurationPath $handlersSectionArgument $removeOptionsHandlerArgument '/commit:apphost'",
            unlockSiteSectionIndex,
            StringComparison.Ordinal);
        var restoreWebConfigIndex = core.IndexOf(
            "-LiteralPath ([string]$suspendedWebConfig.SuspendedPath)",
            configureApiHandlersIndex,
            StringComparison.Ordinal);
        var validateEffectiveConfigIndex = core.IndexOf(
            "& $appcmd list config $configurationPath $sectionArgument",
            restoreWebConfigIndex,
            StringComparison.Ordinal);
        Assert.True(suspendWebConfigIndex >= 0, "Los web.config deben apartarse antes de delegar secciones bloqueadas.");
        Assert.True(unlockSiteSectionIndex > suspendWebConfigIndex, "La delegación por sitio debe ejecutarse sin cargar todavía el web.config.");
        Assert.True(configureApiHandlersIndex > unlockSiteSectionIndex, "La excepción de handlers debe escribirse por sitio mientras web.config permanece apartado.");
        Assert.True(restoreWebConfigIndex > configureApiHandlersIndex, "Los web.config deben restaurarse incluso si falla la configuración de handlers.");
        Assert.True(validateEffectiveConfigIndex > restoreWebConfigIndex, "La configuración efectiva debe validarse después de restaurar web.config.");

        var apiService = Read("installer", "internal", "Set-SATAxisApiService.ps1");
        var createServiceIndex = apiService.IndexOf(
            "'create',$ServiceName",
            StringComparison.Ordinal);
        var configureIdentityIndex = apiService.IndexOf(
            "@('config',$ServiceName,'obj=',$serviceAccount)",
            StringComparison.Ordinal);
        Assert.True(createServiceIndex >= 0, "La definición del servicio API debe crearse antes de asignar la cuenta virtual.");
        Assert.True(configureIdentityIndex > createServiceIndex, "La cuenta virtual debe configurarse después de crear el servicio.");
        Assert.DoesNotContain("serviceAccountPasswordArgument", apiService, StringComparison.Ordinal);
        Assert.Contains("if (-not [string]::IsNullOrEmpty($serviceAccountPassword))", apiService, StringComparison.Ordinal);
        Assert.Contains("[string]$serviceInfo.StartName", apiService, StringComparison.Ordinal);
        Assert.Contains("function Grant-CertificatePrivateKeyRead", apiService, StringComparison.Ordinal);
        Assert.Contains("Microsoft\\Crypto\\RSA\\MachineKeys", apiService, StringComparison.Ordinal);
        Assert.Contains("Microsoft\\Crypto\\Keys", apiService, StringComparison.Ordinal);
        Assert.Contains("('{0}:(R)' -f $aclIdentity)", apiService, StringComparison.Ordinal);
        Assert.Contains("$deadline = $startedAt.AddMinutes(30)", apiService, StringComparison.Ordinal);
        Assert.Contains("checkpoint=", apiService, StringComparison.Ordinal);
        Assert.Contains("esperaWindows=", apiService, StringComparison.Ordinal);
        Assert.DoesNotContain("FromSeconds(45)", apiService, StringComparison.Ordinal);
        Assert.DoesNotContain("password= ''", core, StringComparison.Ordinal);
        Assert.DoesNotContain("password= ''", manager, StringComparison.Ordinal);

        Assert.Contains("options.Listen(IPAddress.Loopback, internalPort", apiProgram, StringComparison.Ordinal);
        Assert.Contains("listenOptions.UseHttps(serverCertificate!)", apiProgram, StringComparison.Ordinal);
        Assert.Contains("LoadServerCertificate(configuration[\"SATAxis:Transport:CertificateThumbprint\"])", apiProgram, StringComparison.Ordinal);
        Assert.Contains("Strict-Transport-Security\"] = \"max-age=31536000\"", apiProgram, StringComparison.Ordinal);
        Assert.DoesNotContain("includeSubDomains", apiProgram, StringComparison.Ordinal);
        Assert.DoesNotContain("http://127.0.0.1:5001", core, StringComparison.Ordinal);
    }

    [Fact]
    public void ExecutionQueueIndexesUseNumericPriorityAndBoundedLabels()
    {
        var queueConfiguration = Read("backend", "src", "SATAxis.Infrastructure", "Configuration", "Execution", "ExecutionQueueItemConfiguration.cs");
        var migration = Read(
            "backend",
            "src",
            "SATAxis.Infrastructure",
            "Migrations",
            "20260731003703_SchemaChange001.cs");

        Assert.Contains("builder.Property(x => x.Priority).HasMaxLength(64)", queueConfiguration, StringComparison.Ordinal);
        Assert.Contains("builder.Property(x => x.QueueName).HasMaxLength(128)", queueConfiguration, StringComparison.Ordinal);
        Assert.Contains("builder.Property(x => x.Status).HasMaxLength(64)", queueConfiguration, StringComparison.Ordinal);
        Assert.Contains("PriorityWeight", migration, StringComparison.Ordinal);
        Assert.Contains(
            "columns: new[] { \"AvailableAt\", \"PriorityWeight\", \"Id\" }",
            migration,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "columns: new[] { \"AvailableAt\", \"IsDeleted\", \"Priority\", \"Id\" }",
            migration,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "columns: new[] { \"CorrelationId\", \"Priority\" }",
            migration,
            StringComparison.Ordinal);
    }







    private static string Read(params string[] parts)
        => File.ReadAllText(Path.Combine(new[] { Root }.Concat(parts).ToArray()), Encoding.UTF8);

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
