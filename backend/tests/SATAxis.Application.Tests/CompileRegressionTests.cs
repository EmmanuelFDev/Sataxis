using SATAxis.Application.TestData.Sets.Default;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class CompileRegressionTests
{
    [Fact]
    public void OrganizationScopeUsesTheOrganizationalAssignmentPair()
    {
        var source = Read(
            "backend", "src", "SATAxis.Infrastructure", "Operations",
            "CertificationScopeResolver.cs");

        Assert.Contains(
            "join pair in _db.OrganizationUnitPositions",
            source,
            StringComparison.Ordinal);
        Assert.Contains(
            "select pair.OrganizationUnitId",
            source,
            StringComparison.Ordinal);
        Assert.DoesNotContain("AreaId", source, StringComparison.Ordinal);
        Assert.DoesNotContain("DepartmentId", source, StringComparison.Ordinal);
    }

    [Fact]
    public void DemoAvoidsGroupSpecificMapsAndKeepsTestCaptureDeterministic()
    {
        var source = Read(
            "backend", "src", "SATAxis.Infrastructure", "TestData", "Sets", "Default", "DefaultTestDataSet.EnterpriseScenario.cs");

        Assert.Contains("mode = \"TestData\"", source, StringComparison.Ordinal);
        Assert.Contains("allowEmpty = false", source, StringComparison.Ordinal);
        Assert.DoesNotContain("groupRoleMap", source, StringComparison.Ordinal);
        Assert.DoesNotContain("roleGroupMap", source, StringComparison.Ordinal);
        Assert.DoesNotContain("technicalRoleMap", source, StringComparison.Ordinal);

        var capture = Read(
            "backend", "src", "SATAxis.Infrastructure", "Services",
            "ConnectorCaptureService.cs");
        Assert.DoesNotContain(
            "ReadStringMap(configuration, \"technicalRoleMap\")",
            capture,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "ReadStringMap(configuration, \"groupRoleMap\")",
            capture,
            StringComparison.Ordinal);
    }

    [Fact]
    public void CurrentConnectorsCaptureAccountAccessWithoutStructuralInventoryCommands()
    {
        var capture = Read(
            "backend", "src", "SATAxis.Infrastructure", "Services",
            "ConnectorCaptureService.cs");
        var sqlContract = Read(
            "backend", "src", "SATAxis.Application", "Connectors",
            "IExternalSqlReadService.cs");

        Assert.Contains("ReadActiveDirectoryAsync", capture, StringComparison.Ordinal);
        Assert.Contains("row.Groups", capture, StringComparison.Ordinal);
        Assert.Contains("ReadAccessesAsync", capture, StringComparison.Ordinal);
        Assert.DoesNotContain("ReadStringMap(configuration, \"technicalRoleMap\")", capture, StringComparison.Ordinal);
        Assert.DoesNotContain("ReadActiveDirectoryGroupsAsync", capture, StringComparison.Ordinal);
        Assert.DoesNotContain("ReadRoleStructureAsync", capture, StringComparison.Ordinal);
        Assert.DoesNotContain("TechnicalRoleCatalog", capture, StringComparison.Ordinal);
        Assert.DoesNotContain("TechnicalRoleRelations", capture, StringComparison.Ordinal);
        Assert.DoesNotContain("ReadRoleStructureAsync", sqlContract, StringComparison.Ordinal);
    }

    [Fact]
    public void ObservedAccessAndAccountClassificationKeepOnlyAuthoritativeState()
    {
        var account = Read("backend", "src", "SATAxis.Domain", "Entities", "Access", "Account.cs");
        var detectedAccount = Read("backend", "src", "SATAxis.Domain", "Entities", "Connectors", "DetectedAccount.cs");
        var detectedIdentity = Read("backend", "src", "SATAxis.Domain", "Entities", "Connectors", "DetectedIdentity.cs");
        var detectedAccess = Read("backend", "src", "SATAxis.Domain", "Entities", "Connectors", "DetectedTechnicalAccess.cs");
        var reconciliation = Read("backend", "src", "SATAxis.Infrastructure", "Services", "AccessReconciliationEngine.cs");
        var impact = Read("backend", "src", "SATAxis.Infrastructure", "Services", "AccessImpactService.cs");
        var reports = BackendSourceGroupReader.ReadInfrastructureServiceSources();
        var controllers = BackendSourceGroupReader.ReadCrudControllerSources();

        Assert.Contains("public bool IsPrivileged", account, StringComparison.Ordinal);
        Assert.DoesNotContain("public bool IsTechnical", account, StringComparison.Ordinal);
        Assert.DoesNotContain("public bool IsOrphan", account, StringComparison.Ordinal);
        Assert.DoesNotContain("RecalculateOrphanFlag", account, StringComparison.Ordinal);
        Assert.Contains("public bool IsPrivileged", detectedAccount, StringComparison.Ordinal);
        Assert.DoesNotContain("public bool IsOrphan", detectedAccount, StringComparison.Ordinal);
        Assert.DoesNotContain("public bool IsMapped", detectedAccount, StringComparison.Ordinal);
        Assert.DoesNotContain("public bool IsMapped", detectedIdentity, StringComparison.Ordinal);
        Assert.DoesNotContain("public bool IsMapped", detectedAccess, StringComparison.Ordinal);
        Assert.DoesNotContain("public bool IsPrivileged", detectedAccess, StringComparison.Ordinal);
        Assert.DoesNotContain("public bool IsCritical", detectedAccess, StringComparison.Ordinal);
        Assert.Contains("!x.TechnicalRoleId.HasValue", reconciliation, StringComparison.Ordinal);
        Assert.Contains("!x.TechnicalPermissionId.HasValue", reconciliation, StringComparison.Ordinal);
        Assert.DoesNotContain("access.IsCritical", reconciliation, StringComparison.Ordinal);
        Assert.DoesNotContain("access.IsPrivileged", reconciliation, StringComparison.Ordinal);
        Assert.DoesNotContain("OrderByDescending(x => x.IsPrivileged)", impact, StringComparison.Ordinal);
        Assert.Contains("account.AccountType is \"Technical\" or \"Service\"", reports, StringComparison.Ordinal);
        Assert.Contains("[\"tipo\"] = account is null ? \"—\" : AccountTypeLabel(account.AccountType)", reports, StringComparison.Ordinal);
        Assert.Contains("\"Named\" => \"Personal\"", reports, StringComparison.Ordinal);
        Assert.DoesNotContain("[\"riesgo\"] = account", reports, StringComparison.Ordinal);
        Assert.Contains("class MatrixGroupsController", controllers, StringComparison.Ordinal);
        Assert.Contains("class SysGroupsController", controllers, StringComparison.Ordinal);
        Assert.Contains("[HttpPost(\"{id}/sysgroups/sync\")]", controllers, StringComparison.Ordinal);
        Assert.Contains("[HttpPost(\"{id}/sysroles/sync\")]", controllers, StringComparison.Ordinal);
        Assert.DoesNotContain("class SysUserGroupsController", controllers, StringComparison.Ordinal);
        Assert.DoesNotContain("ExternalAccessGroupsController", controllers, StringComparison.Ordinal);
    }

    [Fact]
    public void DatabaseLifecycleAppliesTheMigrationChainWithoutRepairSql()
    {
        var lifecycle = Read(
            "backend", "src", "SATAxis.Infrastructure", "Persistence",
            "DatabaseLifecycleService.cs");

        Assert.Contains("_db.Database.MigrateAsync", lifecycle, StringComparison.Ordinal);
        Assert.DoesNotContain("RunRepairsAsync", lifecycle, StringComparison.Ordinal);
        Assert.DoesNotContain("SchemaRepair.EnsureAsync", lifecycle, StringComparison.Ordinal);

        var migrationDirectory = Path.Combine(
            FindRepositoryRoot(), "backend", "src", "SATAxis.Infrastructure", "Migrations");
        Assert.Single(Directory.GetFiles(migrationDirectory, "*_SchemaChange001.cs"));
        Assert.Single(Directory.GetFiles(migrationDirectory, "*_SchemaChange001.RawSql.cs"));
        Assert.Single(Directory.GetFiles(migrationDirectory, "*_SchemaChange002.cs"));
        Assert.Contains("GetAppliedMigrationsAsync", lifecycle, StringComparison.Ordinal);
    }


    [Fact]
    public void AgileDemoSupportsTwoApplicationsAcrossFourTribesWithoutIndexingPastTheCatalog()
    {
        var source = Read(
            "backend", "src", "SATAxis.Infrastructure", "TestData", "Sets", "Default", "DefaultTestDataSet.cs");

        Assert.Matches(
            @"AppModel\s+AppAt\s*\(\s*int\s+index\s*\)\s*(?:(?:=>)\s*|\{\s*return\s+)apps\s*\[\s*index\s*%\s*apps\.Count\s*\]\s*;",
            source);
        Assert.Contains("var app = AppAt(index);", source, StringComparison.Ordinal);
        Assert.DoesNotContain("apps[index].Definition.Name", source, StringComparison.Ordinal);
        Assert.Contains("if (apps.Count == 0)", source, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Default")]
    [InlineData("Demo")]
    public void AgileDemoUsesContextualTechnicalCompositionPerContainerAssignment(string set)
    {
        var source = Read(
            "backend", "src", "SATAxis.Infrastructure", "TestData", "Sets", set, $"{set}TestDataSet.cs");

        Assert.Contains("foreach (var access in AgileTestDataCatalog.Accesses)", source, StringComparison.Ordinal);
        Assert.Contains("AgileCommand.UpsertStructureRoleConfiguration", source, StringComparison.Ordinal);
        Assert.Contains("(\"@technicalPermissionIds\", permissionIds[access.PermissionCode]", source, StringComparison.Ordinal);
        Assert.Contains("(\"@structureType\", access.Structure.Type)", source, StringComparison.Ordinal);
        Assert.Contains("(\"@structureType\", structureType)", source, StringComparison.Ordinal);
        Assert.Contains("(\"@structureCode\", structureCode)", source, StringComparison.Ordinal);
    }

    [Fact]
    public void AgileDemoChaptersDoNotDeclareAParentTribe()
    {
        var source = Read(
            "backend", "src", "SATAxis.Infrastructure", "TestData", "Sets", "Default", "DefaultTestDataSet.cs");

        Assert.DoesNotContain("(\"@tribeCode\", TestDataPrefix + \"TRIBE-01\")", source, StringComparison.Ordinal);
        Assert.DoesNotContain("(\"@tribeCode\", TestDataPrefix + \"TRIBE-02\")", source, StringComparison.Ordinal);
    }


    [Fact]
    public void CommercialDemoUsesADIdentityPlusSqlAccountSuffix()
    {
        Assert.Equal("jgarciasql_pr1", SATAxis.Application.TestData.Sets.Default.TestDataScenarioPolicy.PlatformUsername("jgarcia", "COMM"));
    }

    [Fact]
    public void AgileRawSqlStoreDoesNotRequireRelationalConnectionForInMemoryTests()
    {
        var source = Read(
            "backend", "src", "SATAxis.Infrastructure", "Services",
            "AgileRawSqlStore.cs");

        Assert.Matches(
            @"if\s*\(\s*!db\.Database\.IsRelational\s*\(\s*\)\s*\)\s*\{?\s*return\s+new\s+List<Dictionary<string,\s*object\?>>\s*\(\s*\)\s*;",
            source);
        Assert.Matches(
            @"if\s*\(\s*!db\.Database\.IsRelational\s*\(\s*\)\s*\)\s*\{?\s*return\s*;",
            source);
        Assert.Matches(
            @"if\s*\(\s*!db\.Database\.IsRelational\s*\(\s*\)\s*\)\s*\{?\s*return\s+0\s*;",
            source);
    }

    [Fact]
    public void AgileExpectedAccessTableWasRemovedFromBackendSource()
    {
        var migration = Read(
            "backend", "src", "SATAxis.Infrastructure", "Migrations",
            "20260731003703_SchemaChange001.RawSql.cs");
        var contracts = Read(
            "backend", "src", "SATAxis.Application", "Agile",
            "IAgileGovernanceStore.cs");
        var governanceStore = Read(
            "backend", "src", "SATAxis.Infrastructure", "Services",
            "AgileGovernanceStore.cs");
        var impactService = Read(
            "backend", "src", "SATAxis.Infrastructure", "Services",
            "AccessImpactService.cs");
        var rawSqlStore = Read(
            "backend", "src", "SATAxis.Infrastructure", "Services",
            "AgileRawSqlStore.cs");
        var operationalStore = Read(
            "backend", "src", "SATAxis.Infrastructure", "Services",
            "PlatformOperationalReadStore.cs");
        var demo = Read(
            "backend", "src", "SATAxis.Infrastructure", "TestData", "Sets", "Default", "DefaultTestDataSet.cs");

        Assert.DoesNotContain("AgileExpectedAccesses", migration, StringComparison.Ordinal);
        Assert.DoesNotContain("UpsertExpectedAccess", contracts, StringComparison.Ordinal);
        Assert.DoesNotContain("ExpectedAccess,", contracts, StringComparison.Ordinal);
        Assert.DoesNotContain("AgileExpectedAccesses", governanceStore, StringComparison.Ordinal);
        Assert.DoesNotContain("AgileExpectedAccesses", impactService, StringComparison.Ordinal);
        Assert.DoesNotContain("AgileExpectedAccesses", rawSqlStore, StringComparison.Ordinal);
        Assert.DoesNotContain("AgileExpectedAccesses", operationalStore, StringComparison.Ordinal);
        Assert.Contains("AgileCommand.UpsertStructureRoleConfiguration", demo, StringComparison.Ordinal);
    }

    [Fact]
    public void AgileRoleApplicationTablesWereRemovedFromBackendSource()
    {
        var migration = Read(
            "backend", "src", "SATAxis.Infrastructure", "Migrations",
            "20260731003703_SchemaChange001.RawSql.cs");
        var governanceStore = Read(
            "backend", "src", "SATAxis.Infrastructure", "Services",
            "AgileGovernanceStore.cs");

        Assert.DoesNotContain("AgileRoleApplications", migration, StringComparison.Ordinal);
        Assert.DoesNotContain("AgileRoleApplicationTechnicalRoles", migration, StringComparison.Ordinal);
        Assert.DoesNotContain("AgileRoleApplicationTechnicalPermissions", migration, StringComparison.Ordinal);
        Assert.DoesNotContain("AgileRoleApplications", governanceStore, StringComparison.Ordinal);
        Assert.DoesNotContain("AgileRoleApplicationTechnicalRoles", governanceStore, StringComparison.Ordinal);
        Assert.DoesNotContain("AgileRoleApplicationTechnicalPermissions", governanceStore, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Category", "LegacyFrontendSourceInspection")]
    public void AgileStructureTechnicalScopeTablesAndContractsWereRemovedFromProductSource()
    {
        var root = FindRepositoryRoot();
        var backendSource = string.Join(Environment.NewLine, Directory
            .EnumerateFiles(Path.Combine(root, "backend", "src"), "*.cs", SearchOption.AllDirectories)
            .Select(File.ReadAllText));
        var agileFrontendSource = string.Join(Environment.NewLine, Directory
            .EnumerateFiles(Path.Combine(root, "frontend", "src", "features", "agile-governance"), "*.*", SearchOption.AllDirectories)
            .Where(path => path.EndsWith(".ts", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".tsx", StringComparison.OrdinalIgnoreCase))
            .Select(File.ReadAllText));

        Assert.DoesNotContain("AgileStructureSystems", backendSource, StringComparison.Ordinal);
        Assert.DoesNotContain("AgileStructureApplications", backendSource, StringComparison.Ordinal);
        Assert.DoesNotContain("AgileStructureSystems", agileFrontendSource, StringComparison.Ordinal);
        Assert.DoesNotContain("AgileStructureApplications", agileFrontendSource, StringComparison.Ordinal);
        Assert.DoesNotContain("technicalPlatformIds", agileFrontendSource, StringComparison.Ordinal);
        Assert.DoesNotContain("businessApplicationIds", agileFrontendSource, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Category", "LegacyFrontendSourceInspection")]
    public void OrganizationUnitTypesHaveAVisibleCrudScreenAndTheUnitSelectorUsesTheRealEntityId()
    {
        var root = FindRepositoryRoot();
        var frontendSource = string.Join(Environment.NewLine, Directory
            .EnumerateFiles(Path.Combine(root, "frontend", "src"), "*.*", SearchOption.AllDirectories)
            .Where(path => path.EndsWith(".ts", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".tsx", StringComparison.OrdinalIgnoreCase))
            .Select(File.ReadAllText));
        var app = Read("frontend", "src", "app", "App.tsx");
        var menu = Read("frontend", "src", "config", "navigationMenu.ts");
        var page = Read("frontend", "src", "features", "organization-unit-types", "pages", "OrganizationUnitTypesPage.tsx");
        var createHook = Read("frontend", "src", "features", "organization-unit-types", "hooks", "useOrganizationUnitTypeCreateForm.ts");
        var updateHook = Read("frontend", "src", "features", "organization-unit-types", "hooks", "useOrganizationUnitTypeUpdateForm.ts");
        var unitForm = Read("frontend", "src", "features", "organization-units", "components", "OrganizationUnitForm.tsx");
        var typeSelector = Read("frontend", "src", "features", "organization-units", "components", "selectors", "OrganizationUnitTypeSelect.tsx");
        var optionSelector = Read("frontend", "src", "features", "organization-units", "components", "selectors", "OrganizationUnitOptionSelect.tsx");
        var updateRepository = Read("frontend", "src", "features", "organization-unit-types", "api", "organizationUnitTypeUpdate.ts");
        var companySelect = Read("frontend", "src", "features", "companies", "components", "CompanySelect.tsx");
        var companyLabels = Read("frontend", "src", "shared", "constants", "companyLabels.ts");

        Assert.Contains("path=\"organizationunittypes\"", app, StringComparison.Ordinal);
        Assert.Contains("/organizationunittypes", menu, StringComparison.Ordinal);
        Assert.Contains("api.create<OrganizationUnitTypeItem>", createHook, StringComparison.Ordinal);
        Assert.Contains("'organizationunittypes'", createHook, StringComparison.Ordinal);
        Assert.Contains("updateOrganizationUnitType", updateHook, StringComparison.Ordinal);
        Assert.Contains("/api/organizationunittypes/${original.id}", updateRepository, StringComparison.Ordinal);
        Assert.Contains("method: 'PATCH'", updateRepository, StringComparison.Ordinal);
        Assert.DoesNotContain("sortOrder", page + createHook + updateHook, StringComparison.Ordinal);
        Assert.Contains("emptyLabel = NO_COMPANY_LABEL", companySelect, StringComparison.Ordinal);
        Assert.Contains("Sin empresa específica", companyLabels, StringComparison.Ordinal);
        Assert.DoesNotContain("Seleccionar Empresa", frontendSource, StringComparison.Ordinal);
        Assert.Contains("<OrganizationUnitTypeSelect", unitForm, StringComparison.Ordinal);
        Assert.Contains("value: EntityId | null", typeSelector, StringComparison.Ordinal);
        Assert.Contains("value:item.id", optionSelector, StringComparison.Ordinal);
        Assert.DoesNotContain("numericId", unitForm + typeSelector + optionSelector, StringComparison.Ordinal);
    }

    [Fact]
    public void IntegralPersonCreationUsesOneTransactionAndGovernedAssignmentsWithoutAccounts()
    {
        var service = Read("backend", "src", "SATAxis.Infrastructure", "Operations", "PersonIntegralCreationService.cs");
        var controller = Read("backend", "src", "SATAxis.Api", "Controllers", "PersonsController.cs");
        var profile = Read("backend", "src", "SATAxis.Infrastructure", "Operations", "PersonProfileApplicationService.cs");
        Assert.Contains("[HttpPost(\"integral\")]", controller, StringComparison.Ordinal);
        Assert.Contains("IPersonIntegralCreationService", controller, StringComparison.Ordinal);
        Assert.Contains("SataxisEfTransaction.ExecuteAsync", service, StringComparison.Ordinal);
        Assert.Contains("_organizationalAssignments.CreateAsync", service, StringComparison.Ordinal);
        Assert.Contains("_accessImpact.AssignLaborRoleAsync", service, StringComparison.Ordinal);
        Assert.Contains("_agile.CreatePersonAgileRoleAssignmentAsync", service, StringComparison.Ordinal);
        Assert.DoesNotContain("CreateAccounts", service, StringComparison.Ordinal);
        Assert.Contains("var companyPublicId = GuidOrNull(values, \"companyId\")", profile, StringComparison.Ordinal);
        Assert.DoesNotContain("LongOrNull(values, \"companyId\")", profile, StringComparison.Ordinal);
        Assert.Contains("_accessTasks.UpdatePersonByInternalIdAsync(editable.Id, updatedPerson, cancellationToken,", profile, StringComparison.Ordinal);
        Assert.Contains("requestedProperties, Text(values, \"operationReason\")", profile, StringComparison.Ordinal);
    }

    [Fact]
    public void AgileAssignmentReadUsesTheTemporalOrganizationalAssignmentContract()
    {
        var service = Read("backend", "src", "SATAxis.Infrastructure", "Services", "AgileEnterpriseService.cs");
        var queries = Read("backend", "src", "SATAxis.Infrastructure", "Data", "PersonOrganizationalAssignmentQueries.cs");

        Assert.DoesNotContain("poa.Status", service, StringComparison.Ordinal);
        Assert.Contains("PersonOrganizationalAssignmentQueries.CurrentOperationalSqlPredicate", service, StringComparison.Ordinal);
        Assert.Contains("poa.ValidFrom<=SYSDATETIMEOFFSET()", queries, StringComparison.Ordinal);
        Assert.Contains("poa.ValidTo IS NULL OR poa.ValidTo>SYSDATETIMEOFFSET()", queries, StringComparison.Ordinal);
    }

    [Fact]
    public void FormalOrganizationLinksAndLaborRolesUseTheApprovedInitialModel()
    {
        var company = Read("backend", "src", "SATAxis.Domain", "Entities", "Organization", "Company.cs");
        var unitType = Read("backend", "src", "SATAxis.Domain", "Entities", "Organization", "OrganizationUnitType.cs");
        var unit = Read("backend", "src", "SATAxis.Domain", "Entities", "Organization", "OrganizationUnit.cs");
        var unitPosition = Read("backend", "src", "SATAxis.Domain", "Entities", "Organization", "OrganizationUnitPosition.cs");
        var laborRole = Read("backend", "src", "SATAxis.Domain", "Entities", "Organization", "LaborRole.cs");
        var person = Read("backend", "src", "SATAxis.Domain", "Entities", "Organization", "Person.cs");
        var organizationalAssignment = Read("backend", "src", "SATAxis.Domain", "Entities", "Organization", "PersonOrganizationalAssignment.cs");
        var additionalLaborRoleAssignment = Read("backend", "src", "SATAxis.Domain", "Entities", "Organization", "PersonAdditionalLaborRoleAssignment.cs");
        Assert.DoesNotContain("public string Status", company, StringComparison.Ordinal);
        Assert.DoesNotContain("SortOrder", unitType, StringComparison.Ordinal);
        Assert.Contains("ParentOrganizationUnitId", unit, StringComparison.Ordinal);
        Assert.DoesNotContain("ValidFrom", unitPosition, StringComparison.Ordinal);
        Assert.DoesNotContain("ValidTo", unitPosition, StringComparison.Ordinal);
        Assert.DoesNotContain("Status", unitPosition, StringComparison.Ordinal);
        Assert.DoesNotContain("RequiresCertification", laborRole, StringComparison.Ordinal);
        Assert.DoesNotContain("DefinitionSource", laborRole, StringComparison.Ordinal);
        Assert.Contains("EmploymentType", person, StringComparison.Ordinal);
        Assert.DoesNotContain("ManagerPersonId", person, StringComparison.Ordinal);
        Assert.Contains("AssignmentSource", organizationalAssignment, StringComparison.Ordinal);
        Assert.Contains("ClosureReason", organizationalAssignment, StringComparison.Ordinal);
        Assert.DoesNotContain("public string Status", organizationalAssignment, StringComparison.Ordinal);
        Assert.Contains("class PersonAdditionalLaborRoleAssignment", additionalLaborRoleAssignment, StringComparison.Ordinal);
        Assert.Contains("AssignmentSource", additionalLaborRoleAssignment, StringComparison.Ordinal);
        Assert.Contains("AssignmentReason", additionalLaborRoleAssignment, StringComparison.Ordinal);
        Assert.DoesNotContain("ApprovedByPersonId", additionalLaborRoleAssignment, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Category", "LegacyFrontendSourceInspection")]
    public void ResponsibleGroupsAreNotPartOfTheInitialModelOrFrontend()
    {
        var repositoryRoot = FindRepositoryRoot();
        Assert.False(File.Exists(Path.Combine(repositoryRoot, "backend", "src", "SATAxis.Domain", "Entities", "Organization", "ResponsibleGroup.cs")));
        Assert.False(File.Exists(Path.Combine(repositoryRoot, "backend", "src", "SATAxis.Domain", "Entities", "Organization", "ResponsibleGroupMember.cs")));

        var remainingContracts = string.Join('\n',
            Read("backend", "src", "SATAxis.Infrastructure", "Data", "SataxisDbContext.cs"),
            Read("backend", "src", "SATAxis.Infrastructure", "Migrations", "20260731003703_SchemaChange001.cs"),
            Read("backend", "src", "SATAxis.Infrastructure", "Migrations", "SataxisDbContextModelSnapshot.cs"),
            BackendSourceGroupReader.ReadCrudControllerSources(),
            Read("frontend", "src", "app", "App.tsx"),
            Read("frontend", "src", "features", "admin", "resourceConfigs.ts"));

        Assert.DoesNotContain("ResponsibleGroup", remainingContracts, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("responsible-group", remainingContracts, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ExplicitAuditModulesFitThePersistedContract()
    {
        var root = FindRepositoryRoot();
        var sourceRoot = Path.Combine(root, "backend", "src");
        var auditConfiguration = Read("backend", "src", "SATAxis.Infrastructure", "Configuration", "Operations", "AuditLogConfiguration.cs");
        var migration = Read("backend", "src", "SATAxis.Infrastructure", "Migrations", "20260731003703_SchemaChange001.cs");
        var designer = Read("backend", "src", "SATAxis.Infrastructure", "Migrations", "20260731003703_SchemaChange001.Designer.cs");
        var snapshot = Read("backend", "src", "SATAxis.Infrastructure", "Migrations", "SataxisDbContextModelSnapshot.cs");
        var pattern = new System.Text.RegularExpressions.Regex(
            @"module\s*:\s*""([^""]+)""",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        const string metadataPattern = @"b\.Property<string>\(""Module""\)[\s\S]{0,180}\.HasMaxLength\(64\)[\s\S]{0,100}\.HasColumnType\(""nvarchar\(64\)""\)";
        var violations = new List<string>();

        Assert.Contains("builder.Property(x => x.Module).HasMaxLength(64)", auditConfiguration, StringComparison.Ordinal);
        Assert.Contains("Module = table.Column<string>(type: \"nvarchar(64)\", maxLength: 64", migration, StringComparison.Ordinal);
        Assert.Matches(metadataPattern, designer);
        Assert.Matches(metadataPattern, snapshot);

        foreach (var path in Directory.EnumerateFiles(sourceRoot, "*.cs", SearchOption.AllDirectories))
        {
            foreach (System.Text.RegularExpressions.Match match in pattern.Matches(File.ReadAllText(path)))
            {
                var module = match.Groups[1].Value;
                if (module.Length > 64)
                    violations.Add($"{Path.GetRelativePath(root, path)}: {module}");
            }
        }

        Assert.Empty(violations);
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
