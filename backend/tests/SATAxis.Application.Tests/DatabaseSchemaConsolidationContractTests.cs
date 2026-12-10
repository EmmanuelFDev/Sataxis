using Xunit;

namespace SATAxis.Application.Tests;

public sealed class DatabaseSchemaConsolidationContractTests
{
    [Fact]
    public void ConsolidationKeepsMatrixAndRemediationSurfaces()
    {
        var root = FindRepositoryRoot();
        var dbContextSource = File.ReadAllText(Path.Combine(
            root,
            "backend",
            "src",
            "SATAxis.Infrastructure",
            "Data",
            "SataxisDbContext.cs"));
        var matrixGroupConfiguration = File.ReadAllText(Path.Combine(
            root,
            "backend",
            "src",
            "SATAxis.Infrastructure",
            "Configuration",
            "Matrix",
            "MatrixGroupConfiguration.cs"));
        var technicalPermissionOperationConfiguration = File.ReadAllText(Path.Combine(
            root,
            "backend",
            "src",
            "SATAxis.Infrastructure",
            "Configuration",
            "Access",
            "TechnicalPermissionOperationConfiguration.cs"));

        var requiredDbSets = new[]
        {
            "DbSet<MatrixGroup> MatrixGroups",
            "DbSet<SecurityMatrix> SecurityMatrices",
            "DbSet<MatrixImportBatch> MatrixImportBatches",
            "DbSet<AccessRemediationTask> AccessRemediationTasks",
            "DbSet<AccessRemediationEvidence> AccessRemediationEvidences",
            "DbSet<AutomatedRemediationRun> AutomatedRemediationRuns",
            "DbSet<TechnicalPermissionOperation> TechnicalPermissionOperations"
        };

        foreach (var requiredDbSet in requiredDbSets)
        {
            Assert.Contains(requiredDbSet, dbContextSource, StringComparison.Ordinal);
        }

        Assert.Contains("IEntityTypeConfiguration<MatrixGroup>", matrixGroupConfiguration, StringComparison.Ordinal);
        Assert.Contains("IEntityTypeConfiguration<TechnicalPermissionOperation>", technicalPermissionOperationConfiguration, StringComparison.Ordinal);
    }

    [Fact]
    public void ConsolidatedSchemaUsesCanonicalAccessGovernanceNames()
    {
        var root = FindRepositoryRoot();
        var migration = File.ReadAllText(Path.Combine(
            root,
            "backend",
            "src",
            "SATAxis.Infrastructure",
            "Migrations",
            "20260731003703_SchemaChange001.cs"));

        foreach (var tableName in new[]
        {
            "AccessDeviation",
            "AccessPolicyException",
            "AccessRemediationTask",
            "AccessRemediationEvidence",
            "AutomatedRemediationRun",
            "TechnicalPermissionOperation"
        })
        {
            Assert.Contains($"name: \"{tableName}\"", migration, StringComparison.Ordinal);
        }

        foreach (var legacyTableName in new[]
        {
            "Deviation",
            "AccessException",
            "RemediationTask",
            "RemediationEvidence",
            "AutomaticRemediationExecution",
            "PlatformOperationCommandDefinition",
            "PlatformOperationCommandTestRun",
            "RemediationCommandDefinition",
            "RemediationCommandTestRun"
        })
        {
            Assert.DoesNotContain($"name: \"{legacyTableName}\"", migration, StringComparison.Ordinal);
        }

        Assert.Contains("FK_AccessDeviation_AssignedSysUser", migration, StringComparison.Ordinal);
        Assert.Contains("FK_AccessDeviation_AccessReconciliationRun", migration, StringComparison.Ordinal);
        Assert.Contains("FK_AccessDeviation_CertificationCampaign", migration, StringComparison.Ordinal);
        Assert.Contains("FK_AccessDeviation_Person", migration, StringComparison.Ordinal);
        Assert.Contains("FK_AccessDeviation_Account", migration, StringComparison.Ordinal);
        Assert.Contains("FK_AccessDeviation_TechnicalPlatform", migration, StringComparison.Ordinal);
        Assert.Contains("FK_AccessDeviation_BusinessApplication", migration, StringComparison.Ordinal);
        Assert.Contains("FK_AccessDeviation_TechnicalRole", migration, StringComparison.Ordinal);
        Assert.Contains("FK_AccessDeviation_TechnicalPermission", migration, StringComparison.Ordinal);
        Assert.Contains("FK_AccessPolicyException_ApprovedBySysUser", migration, StringComparison.Ordinal);
        Assert.Contains("FK_AccessPolicyException_CertificationCampaign", migration, StringComparison.Ordinal);
        Assert.Contains("FK_AccessPolicyException_CertificationItem", migration, StringComparison.Ordinal);
        Assert.Contains("FK_AccessPolicyException_AccessDeviation", migration, StringComparison.Ordinal);
        Assert.Contains("IX_AccessPolicyException_Status_ExpiresAt", migration, StringComparison.Ordinal);
        Assert.Contains("FK_AccessRemediationTask_ResponsibleSysUser", migration, StringComparison.Ordinal);
        Assert.Contains("FK_AccessRemediationTask_Connector", migration, StringComparison.Ordinal);
        Assert.Contains("FK_AccessRemediationTask_AccountTechnicalConnection", migration, StringComparison.Ordinal);
        Assert.Contains("IX_AccessRemediationTask_ConnectorId", migration, StringComparison.Ordinal);
        Assert.Contains("IX_AccessRemediationTask_AccountTechnicalConnectionId", migration, StringComparison.Ordinal);
    }

    [Fact]
    public void ObservedAccessSchemaUsesOneGenericTechnicalTarget()
    {
        var root = FindRepositoryRoot();
        var migration = File.ReadAllText(Path.Combine(
            root,
            "backend",
            "src",
            "SATAxis.Infrastructure",
            "Migrations",
            "20260731003703_SchemaChange001.cs"));

        var tableIndex = migration.IndexOf("name: \"DetectedTechnicalAccess\"", StringComparison.Ordinal);
        var nextTableIndex = migration.IndexOf("migrationBuilder.CreateTable(", tableIndex + 1, StringComparison.Ordinal);

        Assert.True(tableIndex >= 0, "Falta la tabla DetectedTechnicalAccess en la migración consolidada.");
        Assert.True(nextTableIndex > tableIndex, "No se pudo delimitar la definición de DetectedTechnicalAccess.");

        var tableDefinition = migration[tableIndex..nextTableIndex];
        Assert.Contains("TechnicalRoleId = table.Column<long>(type: \"bigint\", nullable: true)", tableDefinition, StringComparison.Ordinal);
        Assert.Contains("TechnicalPermissionId = table.Column<long>(type: \"bigint\", nullable: true)", tableDefinition, StringComparison.Ordinal);
        Assert.Contains("CK_DetectedTechnicalAccess_SingleTarget", tableDefinition, StringComparison.Ordinal);
        Assert.Contains("[TechnicalRoleId] IS NULL OR [TechnicalPermissionId] IS NULL", tableDefinition, StringComparison.Ordinal);
        Assert.DoesNotContain("IsMapped = table.Column", tableDefinition, StringComparison.Ordinal);
        Assert.DoesNotContain("IsPrivileged = table.Column", tableDefinition, StringComparison.Ordinal);
        Assert.DoesNotContain("IsCritical = table.Column", tableDefinition, StringComparison.Ordinal);
        Assert.DoesNotContain("ExternalAccessGroup", migration, StringComparison.Ordinal);
        Assert.DoesNotContain("DetectedAccessMembership", migration, StringComparison.Ordinal);
    }

    [Fact]
    public void TechnicalAccessResourceSchemaKeepsItsConnectionAndCatalogReferences()
    {
        var root = FindRepositoryRoot();
        var migration = File.ReadAllText(Path.Combine(
            root,
            "backend",
            "src",
            "SATAxis.Infrastructure",
            "Migrations",
            "20260731003703_SchemaChange001.cs"));

        foreach (var constraint in new[]
                 {
                     "FK_TechnicalAccessResource_TechnicalConnection",
                     "FK_TechnicalAccessResource_BusinessApplication",
                     "FK_TechnicalAccessResource_ParentTechnicalAccessResource"
                 })
        {
            Assert.Contains($"name: \"{constraint}\"", migration, StringComparison.Ordinal);
        }

        Assert.Contains("name: \"IX_TechnicalAccessResource_BusinessApplicationId\"", migration, StringComparison.Ordinal);
        Assert.Contains("name: \"IX_TechnicalAccessResource_ParentTechnicalAccessResourceId\"", migration, StringComparison.Ordinal);
    }

    [Fact]
    public void AccessReconciliationResultSchemaMatchesTechnicalTargetModel()
    {
        var root = FindRepositoryRoot();
        var migrationRoot = Path.Combine(
            root,
            "backend",
            "src",
            "SATAxis.Infrastructure",
            "Migrations");
        var migration = File.ReadAllText(Path.Combine(
            migrationRoot,
            "20260731003703_SchemaChange001.cs"));
        var migrationDesigner = File.ReadAllText(Path.Combine(
            migrationRoot,
            "20260731003703_SchemaChange001.Designer.cs"));
        var modelSnapshot = File.ReadAllText(Path.Combine(
            migrationRoot,
            "SataxisDbContextModelSnapshot.cs"));

        var tableStart = migration.IndexOf("name: \"AccessReconciliationResult\"", StringComparison.Ordinal);
        var tableEnd = migration.IndexOf("migrationBuilder.CreateTable(", tableStart + 1, StringComparison.Ordinal);
        Assert.True(tableStart >= 0 && tableEnd > tableStart, "No se pudo delimitar la tabla AccessReconciliationResult.");

        var tableDefinition = migration[tableStart..tableEnd];
        Assert.Contains("TechnicalRoleId = table.Column<long>(type: \"bigint\", nullable: true)", tableDefinition, StringComparison.Ordinal);
        Assert.Contains("TechnicalPermissionId = table.Column<long>(type: \"bigint\", nullable: true)", tableDefinition, StringComparison.Ordinal);
        Assert.Contains("CK_AccessReconciliationResult_SingleTarget", tableDefinition, StringComparison.Ordinal);
        Assert.Contains("[TechnicalRoleId] IS NULL OR [TechnicalPermissionId] IS NULL", tableDefinition, StringComparison.Ordinal);

        foreach (var modelArtifact in new[] { migrationDesigner, modelSnapshot })
        {
            var entityStart = modelArtifact.IndexOf(
                "modelBuilder.Entity(\"SATAxis.Domain.Entities.AccessReconciliationResult\"",
                StringComparison.Ordinal);
            var entityEnd = modelArtifact.IndexOf("modelBuilder.Entity(", entityStart + 1, StringComparison.Ordinal);
            Assert.True(entityStart >= 0 && entityEnd > entityStart, "No se pudo delimitar el modelo AccessReconciliationResult.");

            var entityDefinition = modelArtifact[entityStart..entityEnd];
            Assert.Equal(
                1,
                entityDefinition.Split("b.Property<long?>(\"TechnicalRoleId\")", StringSplitOptions.None).Length - 1);
            Assert.Equal(
                1,
                entityDefinition.Split("b.Property<long?>(\"TechnicalPermissionId\")", StringSplitOptions.None).Length - 1);
            Assert.Contains("CK_AccessReconciliationResult_SingleTarget", entityDefinition, StringComparison.Ordinal);
            Assert.Contains("[TechnicalRoleId] IS NULL OR [TechnicalPermissionId] IS NULL", entityDefinition, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void AccountSchemaPersistsOnlyAuthoritativeClassificationFields()
    {
        var root = FindRepositoryRoot();
        var migration = File.ReadAllText(Path.Combine(
            root,
            "backend",
            "src",
            "SATAxis.Infrastructure",
            "Migrations",
            "20260731003703_SchemaChange001.cs"));

        var accountIndex = migration.IndexOf("name: \"Account\"", StringComparison.Ordinal);
        var nextTableIndex = migration.IndexOf("migrationBuilder.CreateTable(", accountIndex + 1, StringComparison.Ordinal);
        Assert.True(accountIndex >= 0 && nextTableIndex > accountIndex, "No se pudo delimitar la tabla Account.");

        var accountDefinition = migration[accountIndex..nextTableIndex];
        Assert.Contains("PersonId = table.Column<long>(type: \"bigint\", nullable: true)", accountDefinition, StringComparison.Ordinal);
        Assert.Contains("AccountType = table.Column<string>", accountDefinition, StringComparison.Ordinal);
        Assert.Contains("IsPrivileged = table.Column<bool>", accountDefinition, StringComparison.Ordinal);
        Assert.DoesNotContain("IsTechnical = table.Column", accountDefinition, StringComparison.Ordinal);
        Assert.DoesNotContain("IsOrphan = table.Column", accountDefinition, StringComparison.Ordinal);
        Assert.Contains("name: \"FK_Account_Person\"", migration, StringComparison.Ordinal);
        Assert.Contains("name: \"FK_Account_TechnicalPlatform\"", migration, StringComparison.Ordinal);
        Assert.Contains("name: \"IX_Account_PersonId\"", migration, StringComparison.Ordinal);
        Assert.Contains("name: \"IX_Account_TechnicalPlatformId\"", migration, StringComparison.Ordinal);

        var detectedAccountIndex = migration.IndexOf("name: \"DetectedAccount\"", StringComparison.Ordinal);
        var nextDetectedTableIndex = migration.IndexOf("migrationBuilder.CreateTable(", detectedAccountIndex + 1, StringComparison.Ordinal);
        Assert.True(detectedAccountIndex >= 0 && nextDetectedTableIndex > detectedAccountIndex, "No se pudo delimitar la tabla DetectedAccount.");

        var detectedAccountDefinition = migration[detectedAccountIndex..nextDetectedTableIndex];
        Assert.Contains("IsPrivileged = table.Column<bool>", detectedAccountDefinition, StringComparison.Ordinal);
        Assert.DoesNotContain("IsOrphan = table.Column", detectedAccountDefinition, StringComparison.Ordinal);
        Assert.DoesNotContain("IsMapped = table.Column", detectedAccountDefinition, StringComparison.Ordinal);

        var detectedIdentityIndex = migration.IndexOf("name: \"DetectedIdentity\"", StringComparison.Ordinal);
        var nextDetectedIdentityTableIndex = migration.IndexOf("migrationBuilder.CreateTable(", detectedIdentityIndex + 1, StringComparison.Ordinal);
        Assert.True(detectedIdentityIndex >= 0 && nextDetectedIdentityTableIndex > detectedIdentityIndex, "No se pudo delimitar la tabla DetectedIdentity.");

        var detectedIdentityDefinition = migration[detectedIdentityIndex..nextDetectedIdentityTableIndex];
        Assert.Contains("PersonId = table.Column<long>(type: \"bigint\", nullable: true)", detectedIdentityDefinition, StringComparison.Ordinal);
        Assert.DoesNotContain("IsMapped = table.Column", detectedIdentityDefinition, StringComparison.Ordinal);
    }

    [Fact]
    public void CleanInstallBootstrapDoesNotRunLegacyDataTransforms()
    {
        var root = FindRepositoryRoot();
        var seedDataSource = File.ReadAllText(Path.Combine(
            root,
            "backend",
            "src",
            "SATAxis.Infrastructure",
            "Data",
            "SeedData.cs"));

        Assert.DoesNotContain(
            "await NormalizeSystemParametersAsync(db, logger, cancellationToken);",
            seedDataSource,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "await SoftDeleteBuiltInScheduledJobsAsync(db, logger, cancellationToken);",
            seedDataSource,
            StringComparison.Ordinal);
    }

    [Fact]
    public void ApplicationConnectorAccountRecipientAccessUsesOnePlatformPerAccountAndGovernedPermissionTasks()
    {
        var root = FindRepositoryRoot();
        var migration = File.ReadAllText(Path.Combine(
            root, "backend", "src", "SATAxis.Infrastructure", "Migrations", "20260731003703_SchemaChange001.cs"));
        var migrationDesigner = File.ReadAllText(Path.Combine(
            root, "backend", "src", "SATAxis.Infrastructure", "Migrations", "20260731003703_SchemaChange001.Designer.cs"));
        var modelSnapshot = File.ReadAllText(Path.Combine(
            root, "backend", "src", "SATAxis.Infrastructure", "Migrations", "SataxisDbContextModelSnapshot.cs"));
        var remediationTaskConfiguration = File.ReadAllText(Path.Combine(
            root, "backend", "src", "SATAxis.Infrastructure", "Configuration", "Execution", "AccessRemediationTaskConfiguration.cs"));
        var dbContext = File.ReadAllText(Path.Combine(
            root, "backend", "src", "SATAxis.Infrastructure", "Data", "SataxisDbContext.cs"));
        var accountConfiguration = File.ReadAllText(Path.Combine(
            root, "backend", "src", "SATAxis.Infrastructure", "Configuration", "Access", "AccountConfiguration.cs"));
        var account = File.ReadAllText(Path.Combine(
            root, "backend", "src", "SATAxis.Domain", "Entities", "Access", "Account.cs"));
        var accountTechnicalConnectionConfiguration = File.ReadAllText(Path.Combine(
            root, "backend", "src", "SATAxis.Infrastructure", "Configuration", "Access", "AccountTechnicalConnectionConfiguration.cs"));
        var businessApplication = File.ReadAllText(Path.Combine(
            root, "backend", "src", "SATAxis.Domain", "Entities", "Access", "BusinessApplication.cs"));
        var businessApplicationManagement = File.ReadAllText(Path.Combine(
            root, "backend", "src", "SATAxis.Infrastructure", "Operations", "BusinessApplicationManagementService.cs"));
        var applicationDialog = File.ReadAllText(Path.Combine(
            root, "frontend", "src", "features", "business-applications", "components", "ApplicationGeneralFields.tsx"));
        var service = File.ReadAllText(Path.Combine(
            root, "backend", "src", "SATAxis.Infrastructure", "Operations", "ApplicationConnectorAccountRecipientAccessService.cs"))
            + File.ReadAllText(Path.Combine(root, "backend", "src", "SATAxis.Infrastructure", "Operations",
                "ApplicationConnectorAccountRecipientAccessService.AccountCreationPlan.cs"));
        var accessImpactService = File.ReadAllText(Path.Combine(
            root, "backend", "src", "SATAxis.Infrastructure", "Services", "AccessImpactService.cs"));
        var accountsController = File.ReadAllText(Path.Combine(
            root, "backend", "src", "SATAxis.Api", "Controllers", "AccountsController.cs"));
        var crudControllers = BackendSourceGroupReader.ReadCrudControllerSources(root);

        foreach (var tableName in new[]
        {
            "ApplicationConnectorAccountRecipient",
            "AccountTechnicalConnection",
            "TechnicalConnection",
            "TechnicalConnectionParameter"
        })
        {
            Assert.Contains($"name: \"{tableName}\"", migration, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("DbSet<BusinessApplicationTechnicalPlatform>", dbContext, StringComparison.Ordinal);
        Assert.Contains("DbSet<ApplicationConnectorAccountRecipient>", dbContext, StringComparison.Ordinal);
        Assert.Contains("DbSet<AccountTechnicalConnection>", dbContext, StringComparison.Ordinal);
        Assert.Contains("DbSet<TechnicalConnection>", dbContext, StringComparison.Ordinal);
        Assert.Contains("DbSet<TechnicalConnectionParameter>", dbContext, StringComparison.Ordinal);
        foreach (var removedConcept in new[]
        {
            "ApplicationConnectorAccountRecipientTechnicalRoleBaseline",
            "ApplicationConnectorAccountRecipientTechnicalPermissionBaseline",
            "ApplicationConnectorAccountRecipientTechnicalRoleOverride",
            "ApplicationConnectorAccountRecipientTechnicalPermissionOverride",
            "ManagementMode",
            "ReceivesExpectedAccess"
        })
        {
            Assert.DoesNotContain(removedConcept, migration, StringComparison.Ordinal);
            Assert.DoesNotContain(removedConcept, migrationDesigner, StringComparison.Ordinal);
            Assert.DoesNotContain(removedConcept, modelSnapshot, StringComparison.Ordinal);
            Assert.DoesNotContain(removedConcept, dbContext, StringComparison.Ordinal);
        }
        Assert.DoesNotContain("IX_Account_TechnicalPlatformId_Username", migration, StringComparison.Ordinal);
        Assert.Contains("IX_Account_PossibleDuplicate", migration, StringComparison.Ordinal);
        Assert.DoesNotContain(".HasIndex(x => new { x.TechnicalPlatformId, x.Username }).IsUnique()", accountConfiguration, StringComparison.Ordinal);
        Assert.DoesNotContain("public long? BusinessApplicationId", account, StringComparison.Ordinal);
        Assert.DoesNotContain("x.BusinessApplicationId", accountConfiguration, StringComparison.Ordinal);
        Assert.DoesNotContain("IX_Account_SystemApplication_Search", migration, StringComparison.Ordinal);
        Assert.DoesNotContain("IX_Account_SystemApplication_Search", migrationDesigner, StringComparison.Ordinal);
        Assert.DoesNotContain("IX_Account_SystemApplication_Search", modelSnapshot, StringComparison.Ordinal);
        Assert.Contains("IX_AccountTechnicalConnection_ExternalIdentity", accountTechnicalConnectionConfiguration, StringComparison.Ordinal);
        Assert.Contains(".HasIndex(x => new { x.ConnectorId, x.ExternalScope, x.ExternalAccountIdType, x.ExternalAccountId })", accountTechnicalConnectionConfiguration, StringComparison.Ordinal);
        Assert.Contains("IX_AccountTechnicalConnection_ExternalIdentity", migration, StringComparison.Ordinal);
        Assert.Contains("unique: true", migration, StringComparison.Ordinal);
        Assert.DoesNotContain("public long TechnicalPlatformId", businessApplication, StringComparison.Ordinal);
        Assert.DoesNotContain("IReadOnlyList<long> TechnicalPlatformIds", businessApplication, StringComparison.Ordinal);
        Assert.Contains("IReadOnlyList<Guid> TechnicalPlatformPublicIds", businessApplication, StringComparison.Ordinal);
        Assert.DoesNotContain("FK_BusinessApplication_TechnicalPlatform", migration, StringComparison.Ordinal);
        Assert.Contains("ApplicationPlatformScopeQuery", businessApplicationManagement, StringComparison.Ordinal);
        Assert.DoesNotContain("technicalPlatformIds", applicationDialog, StringComparison.Ordinal);
        Assert.DoesNotContain("\n+            modelBuilder.Entity(", migrationDesigner, StringComparison.Ordinal);
        Assert.DoesNotContain("\n+            modelBuilder.Entity(", modelSnapshot, StringComparison.Ordinal);
        Assert.DoesNotContain("CreateAccountCommandTemplate", migration, StringComparison.Ordinal);
        Assert.DoesNotContain("CreateAccountCommandTemplate", migrationDesigner, StringComparison.Ordinal);
        Assert.DoesNotContain("CreateAccountCommandTemplate", modelSnapshot, StringComparison.Ordinal);
        Assert.Contains(
            "TechnicalPermissionId = table.Column<long>(type: \"bigint\", nullable: true),\n                    Status = table.Column<string>(type: \"nvarchar(64)\", maxLength: 64, nullable: false)",
            migration.Replace("\r\n", "\n", StringComparison.Ordinal),
            StringComparison.Ordinal);
        Assert.Contains(
            "builder.Property(x => x.Status).HasMaxLength(64);",
            remediationTaskConfiguration,
            StringComparison.Ordinal);
        Assert.Contains("PersonAgileRoleAssignment", service, StringComparison.Ordinal);
        Assert.Contains("StartsWith(\"Formal\"", service, StringComparison.Ordinal);
        Assert.Contains("Status = ResolveInitialTaskStatus", service, StringComparison.Ordinal);
        Assert.Contains("AccessRemediationStatuses.PendingExecution", service, StringComparison.Ordinal);
        Assert.Contains("AdvanceAutomaticTaskWithSatisfiedApprovals", service, StringComparison.Ordinal);
        Assert.Contains("TechnicalPermissionId = permission.Id", service, StringComparison.Ordinal);
        Assert.Contains("GovernedAccountResolveOrLink", service, StringComparison.Ordinal);
        Assert.Contains("ConnectorId = permission.ConnectorId", service, StringComparison.Ordinal);
        Assert.Contains("AccountTechnicalConnectionId = accountTechnicalConnection.Id", service, StringComparison.Ordinal);
        Assert.Contains("ApplicationConnectorAccountRecipientConnectorIdentityItem", service, StringComparison.Ordinal);
        Assert.DoesNotContain("TechnicalRoleId = permission.Id", service, StringComparison.Ordinal);
        Assert.Contains("LaborRoleAssignedWithGovernedImpact", accessImpactService, StringComparison.Ordinal);
        Assert.Contains("LaborRoleRemovedWithGovernedImpact", accessImpactService, StringComparison.Ordinal);
        Assert.Contains("OrganizationalAssignmentModelAppliedWithGovernedImpact", accessImpactService, StringComparison.Ordinal);
        Assert.Contains("AgileRoleAppliedWithGovernedImpact", accessImpactService, StringComparison.Ordinal);
        Assert.Contains("AgileRoleRemovedWithGovernedImpact", accessImpactService, StringComparison.Ordinal);
        Assert.Contains("CreateAccountsByConnectorAsync", service, StringComparison.Ordinal);
        Assert.Contains("SataxisEfTransaction.ExecuteAsync", service, StringComparison.Ordinal);
        Assert.DoesNotContain("ConfirmPossibleDuplicates", service, StringComparison.Ordinal);
        Assert.DoesNotContain("ReplaceManualBaselineAsync", service, StringComparison.Ordinal);
        Assert.DoesNotContain("Override", service, StringComparison.Ordinal);
        Assert.Contains("IsDirectPolicyExpected", service, StringComparison.Ordinal);
        Assert.Contains("!origin.ParentTechnicalRoleId.HasValue", service, StringComparison.Ordinal);
        Assert.Contains("workspace.ExpectedAccess", service, StringComparison.Ordinal);
        Assert.Contains("candidateAccountTechnicalConnections.Count != 1", service, StringComparison.Ordinal);
        Assert.Contains("x.TechnicalConnectionId == target.Connector.TechnicalConnectionId", service, StringComparison.Ordinal);
        Assert.DoesNotContain("Source = \"Selección automática\"", service, StringComparison.Ordinal);
        Assert.Contains("_db.ApplicationConnectorAccountRecipients.Add(new ApplicationConnectorAccountRecipient", service, StringComparison.Ordinal);
        Assert.Contains("ActivateAccountAsync", service, StringComparison.Ordinal);
        Assert.Contains("DeactivateAccountAsync", service, StringComparison.Ordinal);
        Assert.Contains("DeleteAccountAsync", service, StringComparison.Ordinal);
        Assert.DoesNotContain("request.GenerateTasks", service, StringComparison.Ordinal);
        Assert.DoesNotContain("request.CopyExpectedAccess", service, StringComparison.Ordinal);
        Assert.Contains("CreateAccountsByConnectorAsync", service, StringComparison.Ordinal);
        Assert.Contains("Las Cuentas deben crearse desde la ficha de la Identidad", accountsController, StringComparison.Ordinal);
        Assert.Contains("operaciones gobernadas", accountsController, StringComparison.Ordinal);
        Assert.Contains("AccountTechnicalPermissionAssignmentsController : DynamicReadOnlyPublicDtoController", crudControllers, StringComparison.Ordinal);
        Assert.Contains("AccountTechnicalRoleAssignmentsController : DynamicReadOnlyPublicDtoController", crudControllers, StringComparison.Ordinal);
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "SATAxis.All.sln")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("No se encontró la raíz del repositorio SATAxis.");
    }
}
