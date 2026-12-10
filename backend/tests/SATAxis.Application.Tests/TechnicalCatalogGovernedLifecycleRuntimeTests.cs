using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class TechnicalCatalogGovernedLifecycleRuntimeTests
{
    [Fact]
    public async Task TechnicalPlatformBoundaryProjectsGovernedSummariesForLargePageInOneBatch()
    {
        await using var db = CreateDatabase();
        var platforms = Enumerable.Range(1, 121)
            .Select(index => new TechnicalPlatform
            {
                Code = $"PLATFORM-{index:000}",
                Name = $"Plataforma {index:000}",
                Type = "Application",
                Status = "Active",
                RowVersion = new byte[8]
            })
            .ToArray();
        db.TechnicalPlatforms.AddRange(platforms);
        await db.SaveChangesAsync();
        db.ExecutionQueueItems.AddRange(platforms.Select(platform => new ExecutionQueueItem
        {
            EntityType = ModelActionExecutionPolicies.TechnicalPlatformEntityType,
            EntityId = platform.Id,
            OperationType = ExecutionOperationTypes.Delete,
            JobType = ExecutionQueueTypes.TechnicalCatalogLifecycle,
            Status = ExecutionQueueStatuses.Paused
        }));
        await db.SaveChangesAsync();

        var responses = await new AccessCatalogPublicBoundaryService(db)
            .ToResponsesAsync(platforms);

        Assert.Equal(121, responses.Count);
        Assert.All(responses, response =>
        {
            var operation = Assert.Single(response.GovernedOperations);
            Assert.True(operation.IsPending);
            Assert.True(response.DeletionPending);
            Assert.Equal(operation.TaskId, response.DeletionTaskId);
        });
    }

    [Fact]
    [Trait("Category", "LegacyFrontendSourceInspection")]
    public void FrontendShowsPendingDeletionAndDoesNotExposeRestoreOrDeletedCatalogFilters()
    {
        var root = FindRepositoryRoot();
        var technicalContracts = File.ReadAllText(Path.Combine(root, "frontend", "src", "features", "technical-platforms", "api", "technicalPlatformContracts.ts"));
        var technicalTable = File.ReadAllText(Path.Combine(root, "frontend", "src", "features", "technical-platforms", "components", "TechnicalPlatformsTable.tsx"));
        var technicalHook = File.ReadAllText(Path.Combine(root, "frontend", "src", "features", "technical-platforms", "hooks", "useTechnicalPlatforms.ts"));
        var applicationTable = File.ReadAllText(Path.Combine(root, "frontend", "src", "features", "business-applications", "components", "BusinessApplicationsTable.tsx"));
        var applicationDetail = File.ReadAllText(Path.Combine(root, "frontend", "src", "features", "business-applications", "components", "BusinessApplicationDetailWorkspace.tsx"));
        var applicationCrud = File.ReadAllText(Path.Combine(root, "frontend", "src", "features", "business-applications", "hooks", "useApplicationCrud.ts"));
        var applicationPanels = File.ReadAllText(Path.Combine(root, "frontend", "src", "features", "business-applications", "components", "BusinessApplicationDetailPanels.tsx"));
        var applicationRelations = File.ReadAllText(Path.Combine(root, "frontend", "src", "features", "business-applications", "hooks", "useApplicationRelations.ts"));
        var permissionTable = File.ReadAllText(Path.Combine(root, "frontend", "src", "features", "business-applications", "components", "ApplicationTechnicalAccessList.tsx"));
        var connectorTypes = File.ReadAllText(Path.Combine(root, "frontend", "src", "features", "connectors", "connectorTypes.ts"));
        var connectorTable = File.ReadAllText(Path.Combine(root, "frontend", "src", "features", "connectors", "components", "ConnectorsTable.tsx"));
        var connectorCatalogTable = File.ReadAllText(Path.Combine(root, "frontend", "src", "features", "connectors", "components", "useConnectorCatalogTable.tsx"));
        var connectorEditor = File.ReadAllText(Path.Combine(root, "frontend", "src", "features", "connectors", "components", "ConnectorEditorForm.tsx"));
        var connectorHook = File.ReadAllText(Path.Combine(root, "frontend", "src", "features", "connectors", "hooks", "useConnectorsPage.ts"));
        var technicalConnectionPage = File.ReadAllText(Path.Combine(root, "frontend", "src", "features", "connectors", "pages", "TechnicalConnectionsPage.tsx"));
        var connectorConsole = File.ReadAllText(Path.Combine(root, "backend", "src", "SATAxis.Infrastructure", "Operations", "ConnectorConsoleApplicationService.cs"));
        var connectorOperations = File.ReadAllText(Path.Combine(root, "backend", "src", "SATAxis.Infrastructure", "Operations", "ConnectorOperationConfigurationService.cs"));
        var applicationController = File.ReadAllText(Path.Combine(root, "backend", "src", "SATAxis.Api", "Controllers", "BusinessApplicationsController.cs"));
        var accountBoundary = File.ReadAllText(Path.Combine(root, "backend", "src", "SATAxis.Application", "Operations", "AccountResponse.cs"));
        var accountPanel = File.ReadAllText(Path.Combine(root, "frontend", "src", "features", "persons", "accounts", "components", "PersonApplicationConnectorAccountRecipientsPanel.tsx"));
        var accountDrawer = File.ReadAllText(Path.Combine(root, "frontend", "src", "features", "accounts", "components", "AccountDetailDrawer.tsx"))
            + File.ReadAllText(Path.Combine(root, "frontend", "src", "features", "accounts", "components", "AccountDetailView.tsx"));
        var policies = File.ReadAllText(Path.Combine(root, "backend", "src", "SATAxis.Application", "Operations", "ModelActionExecutionPolicies.cs"));
        var worker = File.ReadAllText(Path.Combine(root, "backend", "src", "SATAxis.Worker", "QueueProcessing", "AccessImpactQueueJobHandler.cs"));

        Assert.Contains("deletionPending", technicalContracts, StringComparison.Ordinal);
        Assert.Contains("createGovernanceTasksColumn<TechnicalPlatform>", technicalTable, StringComparison.Ordinal);
        Assert.Contains("getDeletionPending: row => row.deletionPending", technicalTable, StringComparison.Ordinal);
        Assert.Contains("getDeletionTaskId: row => row.deletionTaskId", technicalTable, StringComparison.Ordinal);
        Assert.Contains("GovernedOperationStatusCell", File.ReadAllText(Path.Combine(root, "frontend", "src", "shared", "ui", "GovernedOperationStatusPill", "governanceTasksColumn.tsx")), StringComparison.Ordinal);
        Assert.Contains("DeletionPendingPill", File.ReadAllText(Path.Combine(root, "frontend", "src", "shared", "ui", "GovernedOperationStatusPill", "GovernedOperationStatusCell.tsx")), StringComparison.Ordinal);
        Assert.Contains("GovernedOperationStatusPill", technicalTable, StringComparison.Ordinal);
        Assert.Contains("disabled={blocked}", technicalTable, StringComparison.Ordinal);
        Assert.Contains("governedWorkActiveOf", applicationTable + applicationDetail + applicationCrud, StringComparison.Ordinal);
        Assert.Contains("GovernedOperationStatusPill", applicationTable + applicationDetail, StringComparison.Ordinal);
        Assert.Contains("governedWorkActiveOf(item)", permissionTable, StringComparison.Ordinal);
        Assert.Contains("deletionPendingOf(link)", applicationPanels + applicationRelations, StringComparison.Ordinal);
        Assert.Contains("governedWorkActiveOf(item)", permissionTable, StringComparison.Ordinal);
        Assert.Contains("GovernedOperationStatusPill", applicationPanels + permissionTable, StringComparison.Ordinal);
        Assert.Contains("deletionPending", connectorTypes, StringComparison.Ordinal);
        Assert.Contains("hasActiveTechnicalCatalogWork", connectorHook, StringComparison.Ordinal);
        Assert.Contains("Eliminación pendiente", connectorCatalogTable, StringComparison.Ordinal);
        Assert.Contains("testaccountresolution", applicationController, StringComparison.Ordinal);
        Assert.DoesNotContain("test-account-resolution", applicationController, StringComparison.Ordinal);
        Assert.Contains("BusinessApplicationConnectorEntityType", policies, StringComparison.Ordinal);
        Assert.Contains("ConnectorEntityType", policies, StringComparison.Ordinal);
        Assert.Contains("TechnicalConnectionEntityType", policies, StringComparison.Ordinal);
        Assert.Contains("AccountEntityType", policies, StringComparison.Ordinal);
        Assert.Contains("ApplyDeleteBusinessApplicationConnectorByInternalIdAsync", worker, StringComparison.Ordinal);
        Assert.Contains("ApplyDeleteConnectorByInternalIdAsync", worker, StringComparison.Ordinal);
        Assert.Contains("ApplyDeleteTechnicalConnectionByInternalIdAsync", worker, StringComparison.Ordinal);
        Assert.Contains("ApplyDeleteAccountByInternalIdAsync", worker, StringComparison.Ordinal);
        Assert.Contains("useScopedTechnicalCatalogStates('technicalconnections', [form.id])", technicalConnectionPage, StringComparison.Ordinal);
        Assert.Contains("useTechnicalCatalogTableQuery", technicalConnectionPage, StringComparison.Ordinal);
        Assert.DoesNotContain("useTechnicalCatalogGovernedStates('technicalconnections')", technicalConnectionPage, StringComparison.Ordinal);
        Assert.Contains("useConnectorCatalogTable", technicalConnectionPage, StringComparison.Ordinal);
        Assert.DoesNotContain("restaur", technicalConnectionPage, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("DeletionPending", accountBoundary, StringComparison.Ordinal);
        Assert.Contains("accountMutationBlocked = deletionPending || retiring || governedWorkActive", accountDrawer, StringComparison.Ordinal);
        Assert.Contains("Eliminación pendiente", accountDrawer, StringComparison.Ordinal);
        Assert.Contains("Where(x => !x.IsDeleted", connectorConsole, StringComparison.Ordinal);
        Assert.Contains("Where(x => !x.IsDeleted", connectorOperations, StringComparison.Ordinal);
        Assert.DoesNotContain("row.IsDeleted = false", connectorConsole + connectorOperations, StringComparison.Ordinal);
        Assert.DoesNotContain("showDeleted", technicalHook + applicationCrud + connectorHook, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Restaurar", technicalTable + technicalHook + applicationTable + applicationDetail + applicationCrud + applicationPanels + applicationRelations + permissionTable + connectorTable + connectorEditor + connectorHook + accountPanel + accountDrawer, StringComparison.Ordinal);
    }

    [Fact]
    public void TechnicalCatalogAndConnectorForeignKeysUseTheExpectedNoActionCardinalityAndIndexes()
    {
        using var db = CreateDatabase();

        AssertForeignKeys(db, typeof(TechnicalPlatform), new[]
        {
            "AccessDeviation.TechnicalPlatformId|NoAction|required:False|unique:False",
            "AccessGovernancePolicy.TechnicalPlatformId|NoAction|required:False|unique:False",
            "AccessReconciliationResult.TechnicalPlatformId|NoAction|required:False|unique:False",
            "AccessRemediationTask.TechnicalPlatformId|NoAction|required:False|unique:False",
            "Account.TechnicalPlatformId|NoAction|required:True|unique:False",
            "CertificationItem.TechnicalPlatformId|NoAction|required:False|unique:False",
            "ConnectorRun.TechnicalPlatformId|NoAction|required:True|unique:False",
            "TechnicalConnection.TechnicalPlatformId|NoAction|required:True|unique:False",
            "DetectedTechnicalAccess.TechnicalPlatformId|NoAction|required:False|unique:False",
            "MatrixTemplate.TechnicalPlatformId|NoAction|required:False|unique:False",
            "SecurityMatrix.TechnicalPlatformId|NoAction|required:False|unique:False",
            "SecurityMatrixRow.TechnicalPlatformId|NoAction|required:False|unique:False",
            "SoDRule.TechnicalPlatformId|NoAction|required:False|unique:False",
            "SoDViolation.TechnicalPlatformId|NoAction|required:False|unique:False"
        });
        AssertForeignKeys(db, typeof(BusinessApplication), new[]
        {
            "AccessDeviation.BusinessApplicationId|NoAction|required:False|unique:False",
            "AccessGovernancePolicy.BusinessApplicationId|NoAction|required:False|unique:False",
            "AccessReconciliationResult.BusinessApplicationId|NoAction|required:False|unique:False",
            "AccessRemediationTask.BusinessApplicationId|NoAction|required:False|unique:False",
            "BusinessApplicationBusinessProcess.BusinessApplicationId|NoAction|required:True|unique:False",
            "BusinessApplicationConnector.BusinessApplicationId|NoAction|required:True|unique:False",
            "CertificationItem.BusinessApplicationId|NoAction|required:False|unique:False",
            "DetectedTechnicalAccess.BusinessApplicationId|NoAction|required:False|unique:False",
            "MatrixTemplate.BusinessApplicationId|NoAction|required:False|unique:False",
            "SecurityMatrix.BusinessApplicationId|NoAction|required:False|unique:False",
            "SecurityMatrixRow.BusinessApplicationId|NoAction|required:False|unique:False",
            "SoDRule.BusinessApplicationId|NoAction|required:False|unique:False",
            "SoDViolation.BusinessApplicationId|NoAction|required:False|unique:False",
            "TechnicalAccessResource.BusinessApplicationId|NoAction|required:False|unique:False",
            "TechnicalPermission.BusinessApplicationId|NoAction|required:True|unique:False",
            "TechnicalRole.BusinessApplicationId|NoAction|required:False|unique:False"
        });
        AssertForeignKeys(db, typeof(TechnicalAccessResource), new[]
        {
            "SecurityMatrixRow.TechnicalAccessResourceId|NoAction|required:False|unique:False",
            "TechnicalAccessResource.ParentTechnicalAccessResourceId|NoAction|required:False|unique:False",
            "TechnicalPermission.TechnicalAccessResourceId|NoAction|required:True|unique:False",
            "TechnicalRole.TechnicalAccessResourceId|NoAction|required:False|unique:False"
        });
        AssertForeignKeys(db, typeof(BusinessApplicationConnector), new[]
        {
            "AccessDeviation.BusinessApplicationConnectorId|NoAction|required:False|unique:False",
            "ApplicationConnectorAccountRecipient.BusinessApplicationConnectorId|NoAction|required:True|unique:False"
        });
        AssertForeignKeys(db, typeof(Connector), new[]
        {
            "AccessDeviation.ConnectorId|NoAction|required:False|unique:False",
            "AccountDiscoveryExecution.ConnectorId|NoAction|required:True|unique:False",
            "AccountTechnicalConnection.ConnectorId+TechnicalConnectionId|NoAction|required:True|unique:False",
            "AccessGovernancePolicy.ConnectorId|NoAction|required:False|unique:False",
            "AccessRemediationTask.ConnectorId|NoAction|required:False|unique:False",
            "AutomatedRemediationRun.ConnectorId|NoAction|required:False|unique:False",
            "BusinessApplicationConnector.ConnectorId|NoAction|required:True|unique:False",
            "ConnectorOperationConfiguration.ConnectorId|NoAction|required:True|unique:False",
            "ConnectorRun.ConnectorId|NoAction|required:True|unique:False",
            "PlatformAccessChangeEvidence.ConnectorId|NoAction|required:False|unique:False",
            "TechnicalPermission.ConnectorId|NoAction|required:True|unique:False",
            "TechnicalRole.ConnectorId|NoAction|required:False|unique:False"
        });
        AssertForeignKeys(db, typeof(TechnicalConnection), new[]
        {
            "AccountTechnicalConnection.TechnicalConnectionId|NoAction|required:True|unique:False",
            "Connector.TechnicalConnectionId|NoAction|required:True|unique:False",
            "TechnicalConnectionParameter.TechnicalConnectionId|NoAction|required:True|unique:False",
            "ConnectorRun.TechnicalConnectionId|NoAction|required:True|unique:False",
            "TechnicalAccessResource.TechnicalConnectionId|NoAction|required:True|unique:False"
        });
        AssertForeignKeys(db, typeof(ConnectorRun), new[]
        {
            "AccessReconciliationRun.ConnectorRunId|NoAction|required:False|unique:False",
            "ConnectorRawSnapshot.ConnectorRunId|NoAction|required:True|unique:False",
            "ConnectorRunLog.ConnectorRunId|NoAction|required:True|unique:False",
            "ConnectorSyncError.ConnectorRunId|NoAction|required:True|unique:False",
            "ConnectorSyncWarning.ConnectorRunId|NoAction|required:True|unique:False",
            "DetectedAccount.ConnectorRunId|NoAction|required:True|unique:False",
            "DetectedIdentity.ConnectorRunId|NoAction|required:True|unique:False",
            "DetectedTechnicalAccess.ConnectorRunId|NoAction|required:True|unique:False"
        });
        AssertForeignKeys(db, typeof(Account), new[]
        {
            "AccountDiscoveryObservation.AccountId|NoAction|required:False|unique:False",
            "AccessDeviation.AccountId|NoAction|required:False|unique:False",
            "AccessReconciliationResult.AccountId|NoAction|required:False|unique:False",
            "AccessRemediationTask.AccountId|NoAction|required:False|unique:False",
            "AccountTechnicalConnection.AccountId|NoAction|required:True|unique:False",
            "AccountTechnicalPermissionAssignment.AccountId|NoAction|required:True|unique:False",
            "AccountTechnicalRoleAssignment.AccountId|NoAction|required:True|unique:False",
            "CertificationItem.AccountId|NoAction|required:False|unique:False",
            "DetectedAccount.AccountId|NoAction|required:False|unique:False",
            "DetectedTechnicalAccess.AccountId|NoAction|required:False|unique:False",
            "PlatformAccessChangeEvidence.AccountId|NoAction|required:False|unique:False",
            "SecurityMatrixRow.AccountId|NoAction|required:False|unique:False",
            "SoDViolation.AccountId|NoAction|required:False|unique:False"
        });
        AssertForeignKey<Account, Person>(db, nameof(Account.PersonId), required: false);
        Assert.Null(db.Model.FindEntityType(typeof(Account))!.FindProperty("OwnerPersonId"));
        AssertForeignKey<Account, TechnicalPlatform>(db, nameof(Account.TechnicalPlatformId), required: true);
        var accountIndexes = db.Model.FindEntityType(typeof(Account))!.GetIndexes().ToArray();
        Assert.Contains(accountIndexes, index => index.Properties.Select(property => property.Name).SequenceEqual(new[] { nameof(Account.PersonId) }));
        Assert.DoesNotContain(accountIndexes, index => index.Properties.Any(property => property.Name == "OwnerPersonId"));
        Assert.Contains(accountIndexes, index => index.Properties.Select(property => property.Name).SequenceEqual(new[] { nameof(Account.TechnicalPlatformId) }));
        AssertForeignKey<AccessReconciliationResult, AccessReconciliationRun>(db, nameof(AccessReconciliationResult.AccessReconciliationRunId), required: true);
        AssertForeignKey<AccessReconciliationResult, DetectedTechnicalAccess>(db, nameof(AccessReconciliationResult.DetectedTechnicalAccessId), required: false);
        AssertForeignKey<AccessReconciliationResult, SecurityMatrixRow>(db, nameof(AccessReconciliationResult.SecurityMatrixRowId), required: false);
        AssertForeignKey<DetectedAccount, Account>(db, nameof(DetectedAccount.AccountId), required: false);
        AssertForeignKey<DetectedIdentity, Person>(db, nameof(DetectedIdentity.PersonId), required: false);
        AssertForeignKey<DetectedTechnicalAccess, Account>(db, nameof(DetectedTechnicalAccess.AccountId), required: false);
        AssertForeignKey<DetectedTechnicalAccess, TechnicalRole>(db, nameof(DetectedTechnicalAccess.TechnicalRoleId), required: false);
        AssertForeignKey<DetectedTechnicalAccess, TechnicalPermission>(db, nameof(DetectedTechnicalAccess.TechnicalPermissionId), required: false);
        AssertForeignKey<BusinessApplicationConnector, BusinessApplication>(
            db,
            nameof(BusinessApplicationConnector.BusinessApplicationId),
            required: true);
        AssertForeignKey<BusinessApplicationConnector, Connector>(
            db,
            nameof(BusinessApplicationConnector.ConnectorId),
            required: true);
    }

    [Fact]
    public void TechnicalRolePermissionUsesPhysicalUniquenessAndRequiredNoActionForeignKeys()
    {
        using var db = CreateDatabase();
        var entity = db.Model.FindEntityType(typeof(TechnicalRolePermission))!;
        var foreignKeys = entity.GetForeignKeys().ToArray();

        foreach (var propertyName in new[]
                 {
                     "CreatedAt", "CreatedBySysUserId", "CreatedBySysUserPublicId",
                     "UpdatedAt", "UpdatedBySysUserId", "UpdatedBySysUserPublicId",
                     "DeletedAt", "DeletedBySysUserId", "DeletedBySysUserPublicId",
                     "IsDeleted", "RowVersion"
                 })
            Assert.Null(entity.FindProperty(propertyName));

        Assert.Equal(2, foreignKeys.Length);
        Assert.All(foreignKeys, foreignKey =>
        {
            Assert.True(foreignKey.IsRequired);
            Assert.False(foreignKey.IsUnique);
            Assert.Equal(DeleteBehavior.NoAction, foreignKey.DeleteBehavior);
        });
        Assert.Contains(foreignKeys, foreignKey => foreignKey.PrincipalEntityType.ClrType == typeof(TechnicalRole)
                                                   && foreignKey.Properties.Single().Name == nameof(TechnicalRolePermission.TechnicalRoleId));
        Assert.Contains(foreignKeys, foreignKey => foreignKey.PrincipalEntityType.ClrType == typeof(TechnicalPermission)
                                                   && foreignKey.Properties.Single().Name == nameof(TechnicalRolePermission.TechnicalPermissionId));

        var pairIndex = Assert.Single(entity.GetIndexes().Where(index => index.Properties.Select(property => property.Name)
            .SequenceEqual(new[]
            {
                nameof(TechnicalRolePermission.TechnicalRoleId),
                nameof(TechnicalRolePermission.TechnicalPermissionId)
            })));
        Assert.True(pairIndex.IsUnique);
        Assert.Null(pairIndex.GetFilter());
        var permissionIndex = Assert.Single(entity.GetIndexes().Where(index => index.Properties.Select(property => property.Name)
            .SequenceEqual(new[] { nameof(TechnicalRolePermission.TechnicalPermissionId) })));
        Assert.False(permissionIndex.IsUnique);
        Assert.Null(permissionIndex.GetFilter());
        Assert.DoesNotContain(entity.GetIndexes(), index => index.Properties.Select(property => property.Name)
            .SequenceEqual(new[] { nameof(TechnicalRolePermission.TechnicalRoleId) }));
    }

    [Fact]
    public async Task GovernedApplicationConnectorDeleteKeepsHistoricalReferencesAndNeverRestoresTheDeletedRow()
    {
        await using var db = CreateDatabase();
        var platform = new TechnicalPlatform { Code = "PLATFORM-CONNECTOR", Name = "Plataforma del vínculo", Status = "Active" };
        var application = new BusinessApplication { Code = "APP-CONNECTOR", Name = "Aplicación del vínculo", Status = "Active" };
        db.AddRange(platform, application);
        await db.SaveChangesAsync();
        var technicalConnection = new TechnicalConnection
        {
            Code = "TECH-CONNECTOR-LIFECYCLE",
            Name = "Acceso técnico del vínculo",
            Type = TechnicalConnectionTypes.SqlServer,
            TechnicalPlatformId = platform.Id,
            Status = "Active"
        };
        db.TechnicalConnections.Add(technicalConnection);
        await db.SaveChangesAsync();
        var connector = new Connector
        {
            Code = "CONNECTOR-LIFECYCLE",
            Name = "Conector del vínculo",
            TechnicalConnectionId = technicalConnection.Id,
            Status = "Active"
        };
        db.Connectors.Add(connector);

        var link = new BusinessApplicationConnector
        {
            BusinessApplicationId = application.Id,
            ConnectorId = connector.Id,
        };
        // InMemory sólo acredita el flujo; las versiones y el rollback se prueban en SQL Server.
        application.RowVersion = new byte[8];
        link.RowVersion = new byte[8];
        db.BusinessApplicationConnectors.Add(link);
        await db.SaveChangesAsync();
        db.AccessDeviations.Add(new AccessDeviation
        {
            DeviationNumber = "DEV-CONNECTOR-HISTORY",
            BusinessApplicationConnectorId = link.Id,
            Status = AccessDeviationStatuses.Closed,
            Description = "Referencia histórica"
        });
        await db.SaveChangesAsync();

        var tasks = new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService());
        var audit = new NoOpAuditWriter();
        var service = new TechnicalCatalogLifecycleService(db, audit, tasks, new EmptyAccessImpactPopulationQuery());
        var management = new BusinessApplicationManagementService(db, new NoOpAuditWriter());

        const string operationReason = "Se retira el vínculo porque el Conector dejó de prestar servicio";
        var response = await service.DeleteBusinessApplicationConnectorAsync(application.PublicId, connector.PublicId,
            operationReason: operationReason);
        Assert.Equal(UseCaseHttpStatus.Created, response.Status);
        Assert.False((await db.BusinessApplicationConnectors.IgnoreQueryFilters().SingleAsync(x => x.Id == link.Id)).IsDeleted);
        var pendingResponse = Assert.Single(await management.GetConnectorsAsync(application.PublicId) ?? []);
        Assert.True(pendingResponse.DeletionPending);
        Assert.NotNull(pendingResponse.DeletionTaskId);
        Assert.Equal(
            UseCaseHttpStatus.Conflict,
            (await service.ValidateBusinessApplicationConnectorMutationAsync(application.PublicId, connector.PublicId))!.Status);

        var task = await db.ExecutionQueueItems.IgnoreQueryFilters()
            .SingleAsync(x => x.EntityType == ModelActionExecutionPolicies.BusinessApplicationConnectorEntityType);
        using (var payload = JsonDocument.Parse(task.PayloadJson))
            Assert.Equal(operationReason, payload.RootElement.GetProperty("reason").GetString());
        task.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        await service.ApplyDeleteBusinessApplicationConnectorByInternalIdAsync(link.Id, task.Id);
        Assert.Contains(audit.ReusedReasons, entry => entry.Action == "Delete" && entry.EntityType == nameof(BusinessApplicationConnector)
            && entry.Reason == operationReason && entry.Context.OriginTaskId == task.PublicId);
        db.ChangeTracker.Clear();

        var deleted = await db.BusinessApplicationConnectors.IgnoreQueryFilters().SingleAsync(x => x.Id == link.Id);
        Assert.True(deleted.IsDeleted);
        Assert.Equal(application.Id, deleted.BusinessApplicationId);
        Assert.Equal(connector.Id, deleted.ConnectorId);
        Assert.Equal(
            link.Id,
            (await db.AccessDeviations.IgnoreQueryFilters().SingleAsync(x => x.DeviationNumber == "DEV-CONNECTOR-HISTORY"))
                .BusinessApplicationConnectorId);

        db.Add(new ActionGovernancePolicy { Code = "ASOCIAR_INMEDIATO_PRUEBA", Name = "Asociación inmediata de prueba",
            EntityType = nameof(BusinessApplication), OperationType = ExecutionOperationTypes.UpdateConnectors,
            ExecutionMode = ActionExecutionModes.Immediate, Status = GovernancePolicyStatuses.Active });
        await db.SaveChangesAsync();
        // Aplicar el checkpoint no termina la autoridad del Worker: primero se
        // comprueba el bloqueo y luego se usa su cierre real, sin cambiar Status.
        await Assert.ThrowsAsync<ResourceVersionConflictException>(() => management.CreateConnectorAsync(
            application.PublicId, new SaveBusinessApplicationConnectorRequest(connector.PublicId)));
        var completed = await new ExecutionQueueService(db).CompleteByInternalIdAsync(task.Id, new(true));
        Assert.Equal(ExecutionQueueStatuses.Completed, completed!.Status);
        using var authority = new BusinessApplicationDefinitionExecution(db, application.PublicId, applying: true);
        var recreated = await management.CreateConnectorAsync(
            application.PublicId,
            new SaveBusinessApplicationConnectorRequest(
                connector.PublicId));
        Assert.NotNull(recreated);
        var rows = await db.BusinessApplicationConnectors.IgnoreQueryFilters()
            .Where(x => x.BusinessApplicationId == application.Id && x.ConnectorId == connector.Id)
            .OrderBy(x => x.Id)
            .ToListAsync();
        Assert.Equal(2, rows.Count);
        Assert.True(rows[0].IsDeleted);
        Assert.False(rows[1].IsDeleted);
        Assert.NotEqual(rows[0].Id, rows[1].Id);
    }

    [Fact]
    public async Task GovernedConnectorDeleteKeepsTechnicalConnectionAndHistoryAndSoftDeletesOnlyOperationalConfiguration()
    {
        await using var db = CreateDatabase();
        var platform = new TechnicalPlatform { Code = "PLATFORM-CONNECTOR-DELETE", Name = "Plataforma eliminable", Status = "Active" };
        db.TechnicalPlatforms.Add(platform);
        await db.SaveChangesAsync();
        var technicalConnection = new TechnicalConnection
        {
            Code = "TECH-CONNECTOR-DELETE",
            Name = "Acceso técnico conservado",
            Type = TechnicalConnectionTypes.SqlServer,
            TechnicalPlatformId = platform.Id,
            Status = "Active"
        };
        db.TechnicalConnections.Add(technicalConnection);
        await db.SaveChangesAsync();
        var connector = new Connector
        {
            Code = "CONNECTOR-DELETE",
            Name = "Conector eliminable",
            TechnicalConnectionId = technicalConnection.Id,
            Status = "Inactive",
            Description = "Descripción que debe conservarse"
        };
        db.Connectors.Add(connector);
        await db.SaveChangesAsync();
        var configuration = new TechnicalConnectionParameter
        {
            TechnicalConnectionId = technicalConnection.Id,
            Key = "server",
            Value = "sql.example.local",
            ValueType = "String",
            Description = "Configuración propia"
        };
        var operationConfiguration = new ConnectorOperationConfiguration
        {
            ConnectorId = connector.Id,
            OperationType = "Grant",
            ExecutionMode = "Template",
            IdempotencyMode = "None",
            Status = "Inactive",
            TimeoutSeconds = 30,
            MaxRetries = 1
        };
        var completedRun = new ConnectorRun
        {
            ConnectorId = connector.Id,
            TechnicalConnectionId = technicalConnection.Id,
            TechnicalPlatformId = platform.Id,
            TechnicalConnectionType = technicalConnection.Type,
            RunNumber = "RUN-CONNECTOR-HISTORY",
            StartedAt = DateTimeOffset.UtcNow.AddMinutes(-5),
            FinishedAt = DateTimeOffset.UtcNow,
            Status = "Completed",
            Summary = "Ejecución histórica",
            TriggeredBy = "Test"
        };
        db.AddRange(configuration, operationConfiguration, completedRun);
        await db.SaveChangesAsync();

        var tasks = new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService());
        var service = new TechnicalCatalogLifecycleService(db, new NoOpAuditWriter(), tasks, new EmptyAccessImpactPopulationQuery());

        var response = await service.DeleteConnectorAsync(connector.PublicId,
            operationReason: "Retirar el Conector conservando su historia");
        Assert.Equal(UseCaseHttpStatus.Created, response.Status);
        Assert.False((await db.Connectors.IgnoreQueryFilters().SingleAsync(x => x.Id == connector.Id)).IsDeleted);
        Assert.Equal(
            UseCaseHttpStatus.Conflict,
            (await service.ValidateConnectorMutationAsync(connector.PublicId))!.Status);

        var task = await db.ExecutionQueueItems.IgnoreQueryFilters()
            .SingleAsync(x => x.EntityType == ModelActionExecutionPolicies.ConnectorEntityType);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await service.ApplyDeleteConnectorByInternalIdAsync(connector.Id, task.Id);
        db.ChangeTracker.Clear();

        var deletedConnector = await db.Connectors.IgnoreQueryFilters().SingleAsync(x => x.Id == connector.Id);
        var preservedTechnicalConnection = await db.TechnicalConnections.IgnoreQueryFilters().SingleAsync(x => x.Id == technicalConnection.Id);
        var preservedConnectionParameter = await db.TechnicalConnectionParameters.IgnoreQueryFilters().SingleAsync(x => x.Id == configuration.Id);
        var deletedOperationConfiguration = await db.ConnectorOperationConfigurations.IgnoreQueryFilters().SingleAsync(x => x.Id == operationConfiguration.Id);
        var historicalRun = await db.ConnectorRuns.IgnoreQueryFilters().SingleAsync(x => x.Id == completedRun.Id);
        Assert.True(deletedConnector.IsDeleted);
        Assert.NotNull(deletedConnector.DeletedAt);
        Assert.Equal("Inactive", deletedConnector.Status);
        Assert.Equal("Descripción que debe conservarse", deletedConnector.Description);
        Assert.False(preservedTechnicalConnection.IsDeleted);
        Assert.False(preservedConnectionParameter.IsDeleted);
        Assert.True(deletedOperationConfiguration.IsDeleted);
        Assert.NotNull(deletedOperationConfiguration.DeletedAt);
        Assert.Equal("Inactive", deletedOperationConfiguration.Status);
        Assert.False(historicalRun.IsDeleted);
        Assert.Equal("Completed", historicalRun.Status);
    }

    [Fact]
    public async Task GovernedTechnicalConnectionDeleteSoftDeletesTheConnectionAndItsParameters()
    {
        await using var db = CreateDatabase();
        var platform = new TechnicalPlatform { Code = "PLATFORM-TECH-DELETE", Name = "Plataforma técnica", Status = "Active" };
        db.TechnicalPlatforms.Add(platform);
        await db.SaveChangesAsync();
        var technicalConnection = new TechnicalConnection
        {
            Code = "TECH-DELETE",
            Name = "Conexión técnica eliminable",
            Type = TechnicalConnectionTypes.SqlServer,
            TechnicalPlatformId = platform.Id,
            Status = "Inactive"
        };
        db.TechnicalConnections.Add(technicalConnection);
        await db.SaveChangesAsync();
        var parameter = new TechnicalConnectionParameter
        {
            TechnicalConnectionId = technicalConnection.Id,
            Key = "server",
            Value = "sql.example.local",
            ValueType = "String"
        };
        db.TechnicalConnectionParameters.Add(parameter);
        await db.SaveChangesAsync();

        var tasks = new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService());
        var service = new TechnicalCatalogLifecycleService(db, new NoOpAuditWriter(), tasks, new EmptyAccessImpactPopulationQuery());

        var response = await service.DeleteTechnicalConnectionAsync(technicalConnection.PublicId,
            operationReason: "Retirar la Conexión Técnica conservando su historia");
        Assert.Equal(UseCaseHttpStatus.Created, response.Status);
        Assert.False((await db.TechnicalConnections.IgnoreQueryFilters().SingleAsync(x => x.Id == technicalConnection.Id)).IsDeleted);

        var task = await db.ExecutionQueueItems.IgnoreQueryFilters()
            .SingleAsync(x => x.EntityType == ModelActionExecutionPolicies.TechnicalConnectionEntityType);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        var applied = await service.ApplyDeleteTechnicalConnectionByInternalIdAsync(technicalConnection.Id, task.Id);
        Assert.Equal(UseCaseHttpStatus.Ok, applied.Status);
        db.ChangeTracker.Clear();

        Assert.True((await db.TechnicalConnections.IgnoreQueryFilters().SingleAsync(x => x.Id == technicalConnection.Id)).IsDeleted);
        Assert.True((await db.TechnicalConnectionParameters.IgnoreQueryFilters().SingleAsync(x => x.Id == parameter.Id)).IsDeleted);
    }

    [Fact]
    public async Task TechnicalConnectionDeletionIsBlockedByConnectorsAccountsAndHistoricalRuns()
    {
        await using var db = CreateDatabase();
        var platform = new TechnicalPlatform { Code = "PLATFORM-TECH-BLOCK", Name = "Plataforma bloqueante", Status = "Active" };
        db.TechnicalPlatforms.Add(platform);
        await db.SaveChangesAsync();
        var technicalConnection = new TechnicalConnection
        {
            Code = "TECH-BLOCK",
            Name = "Conexión técnica bloqueada",
            Type = TechnicalConnectionTypes.SqlServer,
            TechnicalPlatformId = platform.Id,
            Status = "Inactive"
        };
        db.TechnicalConnections.Add(technicalConnection);
        await db.SaveChangesAsync();
        var connector = new Connector
        {
            Code = "CONNECTOR-TECH-BLOCK",
            Name = "Conector bloqueante",
            TechnicalConnectionId = technicalConnection.Id,
            Status = "Inactive"
        };
        var account = new Account
        {
            TechnicalPlatformId = platform.Id,
            Username = "blocked.account",
            NormalizedUsername = "BLOCKED.ACCOUNT",
            Status = "Inactive"
        };
        db.AddRange(connector, account);
        await db.SaveChangesAsync();
        db.AddRange(
            new AccountTechnicalConnection
            { ConnectorId = connector.Id,
                AccountId = account.Id,
                TechnicalConnectionId = technicalConnection.Id,
                ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified
            },
            new ConnectorRun
            {
                ConnectorId = connector.Id,
                TechnicalConnectionId = technicalConnection.Id,
                TechnicalPlatformId = platform.Id,
                TechnicalConnectionType = technicalConnection.Type,
                RunNumber = "RUN-TECH-BLOCK",
                Status = ConnectorRunStatuses.Completed,
                FinishedAt = DateTimeOffset.UtcNow,
                IsDeleted = true,
                DeletedAt = DateTimeOffset.UtcNow
            });
        await db.SaveChangesAsync();

        var tasks = new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService());
        var service = new TechnicalCatalogLifecycleService(db, new NoOpAuditWriter(), tasks, new EmptyAccessImpactPopulationQuery());

        var response = await service.DeleteTechnicalConnectionAsync(technicalConnection.PublicId);

        Assert.Equal(UseCaseHttpStatus.Conflict, response.Status);
        using var json = JsonSerializer.SerializeToDocument(response.Value);
        var blockerEntities = json.RootElement.GetProperty("blockers").EnumerateArray()
            .Select(x => x.GetProperty("Entity").GetString())
            .ToArray();
        Assert.Contains(nameof(Connector), blockerEntities);
        Assert.Contains(nameof(AccountTechnicalConnection), blockerEntities);
        Assert.Contains(nameof(ConnectorRun), blockerEntities);
        Assert.Empty(await db.ExecutionQueueItems.ToListAsync());
    }

    [Fact]
    public async Task ConnectorMutationIsBlockedWhileItsTechnicalConnectionDeletionIsPending()
    {
        await using var db = CreateDatabase();
        var platform = new TechnicalPlatform { Code = "PLATFORM-TECH-PENDING", Name = "Plataforma", Status = "Active" };
        db.TechnicalPlatforms.Add(platform);
        await db.SaveChangesAsync();
        var technicalConnection = new TechnicalConnection
        {
            Code = "TECH-PENDING-MUTATION",
            Name = "Conexión pendiente",
            Type = TechnicalConnectionTypes.SqlServer,
            TechnicalPlatformId = platform.Id,
            Status = "Active"
        };
        db.TechnicalConnections.Add(technicalConnection);
        await db.SaveChangesAsync();
        var connector = new Connector
        {
            Code = "CONNECTOR-PENDING-MUTATION",
            Name = "Conector bloqueado",
            TechnicalConnectionId = technicalConnection.Id,
            Status = "Active"
        };
        db.Connectors.Add(connector);
        db.ExecutionQueueItems.Add(new ExecutionQueueItem
        {
            QueueName = "technical-catalog-lifecycle",
            JobType = ExecutionQueueTypes.TechnicalCatalogLifecycle,
            OperationType = ExecutionOperationTypes.Delete,
            Status = ExecutionQueueStatuses.Paused,
            EntityType = ModelActionExecutionPolicies.TechnicalConnectionEntityType,
            EntityId = technicalConnection.Id
        });
        await db.SaveChangesAsync();

        var tasks = new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService());
        var service = new TechnicalCatalogLifecycleService(db, new NoOpAuditWriter(), tasks, new EmptyAccessImpactPopulationQuery());

        var response = await service.ValidateConnectorMutationAsync(connector.PublicId);

        Assert.NotNull(response);
        Assert.Equal(UseCaseHttpStatus.Conflict, response!.Status);
    }

    [Fact]
    public async Task LiveConnectorRelationsAndRunsInProgressBlockDeletionRegardlessOfStatus()
    {
        await using var db = CreateDatabase();
        var platform = new TechnicalPlatform { Code = "PLATFORM-CONNECTOR-OWNER", Name = "Plataforma", Status = "Active" };
        var application = new BusinessApplication { Code = "APP-CONNECTOR-OWNER", Name = "Aplicación", Status = "Inactive" };
        db.AddRange(platform, application);
        await db.SaveChangesAsync();
        var technicalConnection = new TechnicalConnection { Code = "TECH-CONNECTOR-OWNER", Name = "Acceso técnico", Type = TechnicalConnectionTypes.SqlServer, TechnicalPlatformId = platform.Id };
        db.TechnicalConnections.Add(technicalConnection);
        await db.SaveChangesAsync();
        var connector = new Connector { Code = "CONNECTOR-BLOCKED", Name = "Conector bloqueado", TechnicalConnectionId = technicalConnection.Id, Status = "Inactive" };
        db.Connectors.Add(connector);
        await db.SaveChangesAsync();
        db.BusinessApplicationConnectors.Add(new BusinessApplicationConnector
        {
            BusinessApplicationId = application.Id,
            ConnectorId = connector.Id,
        });
        db.ConnectorRuns.Add(new ConnectorRun
        {
            ConnectorId = connector.Id,
            TechnicalConnectionId = technicalConnection.Id,
            TechnicalPlatformId = platform.Id,
            TechnicalConnectionType = technicalConnection.Type,
            RunNumber = "RUN-CONNECTOR-PENDING",
            StartedAt = DateTimeOffset.UtcNow,
            Status = ConnectorRunStatuses.Pending,
            Summary = "Ejecución pendiente",
            TriggeredBy = "Test"
        });
        await db.SaveChangesAsync();

        var tasks = new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService());
        var service = new TechnicalCatalogLifecycleService(db, new NoOpAuditWriter(), tasks, new EmptyAccessImpactPopulationQuery());

        var response = await service.DeleteConnectorAsync(connector.PublicId);

        Assert.Equal(UseCaseHttpStatus.Conflict, response.Status);
        using var json = JsonSerializer.SerializeToDocument(response.Value);
        var blockerEntities = json.RootElement.GetProperty("blockers").EnumerateArray()
            .Select(x => x.GetProperty("Entity").GetString())
            .ToArray();
        Assert.Contains(nameof(BusinessApplicationConnector), blockerEntities);
        Assert.Contains(nameof(ConnectorRun), blockerEntities);
        Assert.Empty(await db.ExecutionQueueItems.ToListAsync());
    }

    [Fact]
    public async Task LiveConnectorRecipientsRolesAndPermissionsBlockApplicationConnectorDeletionRegardlessOfStatus()
    {
        await using var db = CreateDatabase();
        var platform = new TechnicalPlatform { Code = "PLATFORM-CONNECTOR-BLOCK", Name = "Plataforma bloqueada", Status = "Active" };
        var application = new BusinessApplication { Code = "APP-CONNECTOR-BLOCK", Name = "Aplicación bloqueada", Status = "Inactive" };
        db.AddRange(platform, application);
        await db.SaveChangesAsync();
        var technicalConnection = new TechnicalConnection { Code = "TECH-CONNECTOR-BLOCK", Name = "Acceso técnico", Type = TechnicalConnectionTypes.SqlServer, TechnicalPlatformId = platform.Id };
        db.TechnicalConnections.Add(technicalConnection);
        await db.SaveChangesAsync();
        var connector = new Connector { Code = "CONNECTOR-BLOCK", Name = "Conector bloqueado", TechnicalConnectionId = technicalConnection.Id, Status = "Inactive" };
        db.Connectors.Add(connector);
        await db.SaveChangesAsync();
        var link = new BusinessApplicationConnector
        {
            BusinessApplicationId = application.Id,
            ConnectorId = connector.Id,
        };
        var resource = new TechnicalAccessResource
        {
            Code = "RESOURCE-CONNECTOR-BLOCK",
            TechnicalConnectionId = technicalConnection.Id
        };
        db.AddRange(link, resource);
        await db.SaveChangesAsync();
        db.AddRange(
            new TechnicalRole
            {
                Code = "ROLE-CONNECTOR-BLOCK",
                Name = "Rol bloqueante",
                BusinessApplicationId = application.Id,
                ConnectorId = connector.Id,
                Status = "Inactive"
            },
            new TechnicalPermission
            {
                Code = "PERMISSION-CONNECTOR-BLOCK",
                Name = "Permiso bloqueante",
                BusinessApplicationId = application.Id,
                ConnectorId = connector.Id,
                TechnicalAccessResourceId = resource.Id,
                Status = "Inactive"
            },
            new ApplicationConnectorAccountRecipient
            {
                PersonId = 1001,
                BusinessApplicationConnectorId = link.Id,
                AccountTechnicalConnectionId = 1002,
                Status = "Inactive"
            });
        await db.SaveChangesAsync();

        var tasks = new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService());
        var service = new TechnicalCatalogLifecycleService(db, new NoOpAuditWriter(), tasks, new EmptyAccessImpactPopulationQuery());

        var response = await service.DeleteBusinessApplicationConnectorAsync(application.PublicId, connector.PublicId);
        Assert.Equal(UseCaseHttpStatus.Conflict, response.Status);
        using var json = JsonSerializer.SerializeToDocument(response.Value);
        var blockerEntities = json.RootElement.GetProperty("blockers").EnumerateArray()
            .Select(x => x.GetProperty("Entity").GetString())
            .ToArray();
        Assert.Contains(nameof(ApplicationConnectorAccountRecipient), blockerEntities);
        Assert.Contains(nameof(TechnicalRole), blockerEntities);
        Assert.Contains(nameof(TechnicalPermission), blockerEntities);
        Assert.Empty(await db.ExecutionQueueItems.ToListAsync());
    }

    [Fact]
    public void RoleAndPermissionCompensationDoesNotDeleteOrRestoreTechnicalResourcesImplicitly()
    {
        var root = FindRepositoryRoot();
        var service = File.ReadAllText(Path.Combine(root, "backend", "src", "SATAxis.Infrastructure", "Operations", "AccessChangeTaskApplicationService.cs"));
        var model = File.ReadAllText(Path.Combine(root, "backend", "src", "SATAxis.Infrastructure", "Services", "TechnicalAccessModelService.cs"));

        Assert.DoesNotContain("SoftDeleteUnreferencedTechnicalResourceAsync", service, StringComparison.Ordinal);
        Assert.DoesNotContain("RestoreTechnicalAccessResourceAsync", service, StringComparison.Ordinal);
        Assert.DoesNotContain("RestoreTechnicalRoleAsync", service, StringComparison.Ordinal);
        Assert.DoesNotContain("RestoreTechnicalPermissionAsync", service, StringComparison.Ordinal);
        Assert.Contains("RevertPendingTechnicalRoleAsync", service, StringComparison.Ordinal);
        Assert.Contains("RevertPendingTechnicalPermissionAsync", service, StringComparison.Ordinal);
        Assert.Contains("if (item.Status == ExecutionQueueStatuses.Running)", service, StringComparison.Ordinal);
        Assert.Contains("if (item.Status == ExecutionQueueStatuses.Completed)", service, StringComparison.Ordinal);
        Assert.Contains("ReapplyTechnicalAccessResourceSnapshotAsync", service, StringComparison.Ordinal);
        Assert.DoesNotContain("Debe restaurarlo", model, StringComparison.Ordinal);
        Assert.DoesNotContain("private static void Restore(", model, StringComparison.Ordinal);
        Assert.DoesNotContain("Restore(keep)", model, StringComparison.Ordinal);
        Assert.DoesNotContain("Restore(operation)", model, StringComparison.Ordinal);
        Assert.Contains("HardDeleteAsync<TechnicalRolePermission>", model, StringComparison.Ordinal);
        Assert.Contains("HardDeleteAsync<TechnicalRoleComposition>", model, StringComparison.Ordinal);
        Assert.Contains("Un Rol Técnico receptor debe estar activo para agregar Permisos Técnicos.", model, StringComparison.Ordinal);
        Assert.Contains("Un Rol Técnico receptor debe estar activo para agregar Roles Técnicos incluidos.", model, StringComparison.Ordinal);
        Assert.Contains("ValidateRoleTargetsAsync(permissionIds, childIds, scope, ct)", model, StringComparison.Ordinal);
        Assert.Contains("ValidateNoRoleCycleAsync(technicalRoleId, childIds, ct)", model, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Category", "LegacyFrontendSourceInspection")]
    public void TechnicalAccessResourceHasNoIndependentAdministrativeWriteSurfaceOrDeletePolicy()
    {
        var root = FindRepositoryRoot();
        var controller = BackendSourceGroupReader.ReadCrudControllerSources(root);
        var policies = File.ReadAllText(Path.Combine(root, "backend", "src", "SATAxis.Application", "Operations", "ModelActionExecutionPolicies.cs"));
        var app = File.ReadAllText(Path.Combine(root, "frontend", "src", "app", "App.tsx"));
        var resourceConfigs = File.ReadAllText(Path.Combine(root, "frontend", "src", "features", "admin", "resourceConfigs.ts"));

        var start = controller.IndexOf("public sealed class TechnicalAccessResourcesController", StringComparison.Ordinal);
        var end = controller.IndexOf("public sealed class TechnicalRolesController", start, StringComparison.Ordinal);
        var resourceController = controller[start..end];
        Assert.Equal(5, resourceController.Split("[NonAction]", StringSplitOptions.None).Length - 1);
        Assert.DoesNotContain("TechnicalAccessResourceEntityType", policies, StringComparison.Ordinal);
        Assert.Contains("TechnicalRoleEntityType", policies, StringComparison.Ordinal);
        Assert.Contains("TechnicalPermissionEntityType", policies, StringComparison.Ordinal);
        Assert.DoesNotContain("path=\"technicalaccessresources\"", app, StringComparison.Ordinal);
        Assert.DoesNotContain("resource: 'technicalaccessresources', path: 'technicalaccessresources'", resourceConfigs, StringComparison.Ordinal);
    }

    [Fact]
    public void AccountTechnicalAssignmentsAndTheirRequestedRoleSourcesHaveTheExpectedForeignKeys()
    {
        using var db = CreateDatabase();

        AssertForeignKey<AccountTechnicalRoleAssignment, Account>(db, nameof(AccountTechnicalRoleAssignment.AccountId), required: true);
        AssertForeignKey<AccountTechnicalRoleAssignment, TechnicalRole>(db, nameof(AccountTechnicalRoleAssignment.TechnicalRoleId), required: true);
        AssertForeignKey<AccountTechnicalPermissionAssignment, Account>(db, nameof(AccountTechnicalPermissionAssignment.AccountId), required: true);
        AssertForeignKey<AccountTechnicalPermissionAssignment, TechnicalPermission>(db, nameof(AccountTechnicalPermissionAssignment.TechnicalPermissionId), required: true);
        AssertForeignKey<AccountTechnicalRoleAssignmentSource, TechnicalRole>(db, nameof(AccountTechnicalRoleAssignmentSource.RequestedTechnicalRoleId), required: false);
        AssertForeignKey<AccountTechnicalPermissionAssignmentSource, TechnicalRole>(db, nameof(AccountTechnicalPermissionAssignmentSource.RequestedTechnicalRoleId), required: false);
    }

    [Fact]
    public async Task GovernedRoleAndPermissionDeletesKeepTheSharedResourceUntilItsLastLiveOwnerIsDeleted()
    {
        await using var db = CreateDatabase();
        var platform = new TechnicalPlatform { Code = "PLATFORM-SHARED", Name = "Plataforma compartida", Status = "Active" };
        var application = new BusinessApplication { Code = "APP-SHARED", Name = "Aplicación compartida", Status = "Active" };
        db.AddRange(platform, application);
        await db.SaveChangesAsync();
        var technicalConnection = new TechnicalConnection { Code = "TECH-SHARED", Name = "Acceso técnico compartido", Type = TechnicalConnectionTypes.SqlServer, TechnicalPlatformId = platform.Id };
        db.TechnicalConnections.Add(technicalConnection);
        await db.SaveChangesAsync();
        var connector = new Connector { Code = "CONNECTOR-SHARED", Name = "Conector compartido", TechnicalConnectionId = technicalConnection.Id, Status = "Active" };
        db.Connectors.Add(connector);
        await db.SaveChangesAsync();
        var resource = new TechnicalAccessResource
        {
            Code = "RESOURCE-SHARED",
            TechnicalConnectionId = technicalConnection.Id,
            BusinessApplicationId = application.Id,
            ResourceType = TechnicalAccessResourceTypes.Function
        };
        db.Add(resource);
        await db.SaveChangesAsync();
        var role = new TechnicalRole
        {
            Code = "ROLE-SHARED",
            Name = "Rol compartido",
            MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement,
            BusinessApplicationId = application.Id,
            ConnectorId = connector.Id,
            TechnicalAccessResourceId = resource.Id,
            Status = "Inactive"
        };
        var permission = new TechnicalPermission
        {
            Code = "PERMISSION-SHARED",
            Name = "Permiso compartido",
            BusinessApplicationId = application.Id,
            ConnectorId = connector.Id,
            TechnicalAccessResourceId = resource.Id,
            Action = "Read",
            Status = "Inactive"
        };
        db.AddRange(role, permission);
        await db.SaveChangesAsync();

        var tasks = new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService());
        var service = new TechnicalCatalogLifecycleService(db, new NoOpAuditWriter(), tasks, new EmptyAccessImpactPopulationQuery());

        var roleResponse = await service.DeleteTechnicalRoleAsync(role.PublicId);
        Assert.Equal(UseCaseHttpStatus.Created, roleResponse.Status);
        Assert.False((await db.TechnicalRoles.IgnoreQueryFilters().SingleAsync(x => x.Id == role.Id)).IsDeleted);
        var roleTask = await db.ExecutionQueueItems.IgnoreQueryFilters()
            .SingleAsync(x => x.EntityType == ModelActionExecutionPolicies.TechnicalRoleEntityType);
        roleTask.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await service.ApplyDeleteTechnicalRoleByInternalIdAsync(role.Id, roleTask.Id);
        db.ChangeTracker.Clear();
        Assert.True((await db.TechnicalRoles.IgnoreQueryFilters().SingleAsync(x => x.Id == role.Id)).IsDeleted);
        Assert.False((await db.TechnicalAccessResources.IgnoreQueryFilters().SingleAsync(x => x.Id == resource.Id)).IsDeleted);

        var permissionResponse = await service.DeleteTechnicalPermissionAsync(permission.PublicId);
        Assert.Equal(UseCaseHttpStatus.Created, permissionResponse.Status);
        Assert.False((await db.TechnicalPermissions.IgnoreQueryFilters().SingleAsync(x => x.Id == permission.Id)).IsDeleted);
        var permissionTask = await db.ExecutionQueueItems.IgnoreQueryFilters()
            .SingleAsync(x => x.EntityType == ModelActionExecutionPolicies.TechnicalPermissionEntityType);
        permissionTask.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await service.ApplyDeleteTechnicalPermissionByInternalIdAsync(permission.Id, permissionTask.Id);
        db.ChangeTracker.Clear();

        var deletedPermission = await db.TechnicalPermissions.IgnoreQueryFilters().SingleAsync(x => x.Id == permission.Id);
        var deletedResource = await db.TechnicalAccessResources.IgnoreQueryFilters().SingleAsync(x => x.Id == resource.Id);
        Assert.True(deletedPermission.IsDeleted);
        Assert.Equal("Inactive", deletedPermission.Status);
        Assert.True(deletedResource.IsDeleted);
    }

    [Fact]
    public async Task LiveRoleCompositionAndPermissionLinksBlockDeletingTheirReferencedCatalogEntries()
    {
        await using var db = CreateDatabase();
        var resource = new TechnicalAccessResource { Code = "RESOURCE-BLOCK", TechnicalConnectionId = 1};
        var referencedRole = new TechnicalRole { Code = "ROLE-CHILD", Name = "Rol aportante", BusinessApplicationId = 1, ConnectorId = 1 };
        var receivingRole = new TechnicalRole { Code = "ROLE-PARENT", Name = "Rol receptor", BusinessApplicationId = 1, ConnectorId = 1 };
        var permission = new TechnicalPermission { Code = "PERMISSION-BLOCK", Name = "Permiso referenciado", BusinessApplicationId = 1, ConnectorId = 1, TechnicalAccessResourceId = 1 };
        db.AddRange(resource, referencedRole, receivingRole, permission);
        await db.SaveChangesAsync();
        permission.TechnicalAccessResourceId = resource.Id;
        db.Add(new TechnicalRoleComposition
        {
            ReceivingTechnicalRoleId = receivingRole.Id,
            ContributingTechnicalRoleId = referencedRole.Id
        });
        db.Add(new TechnicalRolePermission
        {
            TechnicalRoleId = receivingRole.Id,
            TechnicalPermissionId = permission.Id
        });
        await db.SaveChangesAsync();

        var tasks = new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService());
        var service = new TechnicalCatalogLifecycleService(db, new NoOpAuditWriter(), tasks, new EmptyAccessImpactPopulationQuery());

        var roleResponse = await service.DeleteTechnicalRoleAsync(referencedRole.PublicId);
        var permissionResponse = await service.DeleteTechnicalPermissionAsync(permission.PublicId);

        Assert.Equal(UseCaseHttpStatus.Conflict, roleResponse.Status);
        Assert.Equal(UseCaseHttpStatus.Conflict, permissionResponse.Status);
        Assert.Empty(await db.ExecutionQueueItems.ToListAsync());
    }

    [Fact]
    public async Task DeletedLaborRoleRequirementsPreserveHistoryWithoutBlockingTechnicalCatalogDeletion()
    {
        await using var db = CreateDatabase();
        var platform = new TechnicalPlatform { Code = "PLATFORM-LABOR-HISTORY", Name = "Plataforma histórica" };
        var application = new BusinessApplication { Code = "APP-LABOR-HISTORY", Name = "Aplicación histórica" };
        var laborRole = new LaborRole { Code = "LABOR-HISTORY", Name = "Rol Laboral histórico", Status = "Inactive" };
        db.AddRange(platform, application, laborRole);
        await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = "TECH-LABOR-HISTORY", Name = "Conexión histórica", Type = "Test", TechnicalPlatformId = platform.Id };
        db.Add(connection);
        await db.SaveChangesAsync();
        var connector = new Connector { Code = "CONNECTOR-LABOR-HISTORY", Name = "Conector histórico", TechnicalConnectionId = connection.Id };
        var resource = new TechnicalAccessResource { Code = "RESOURCE-LABOR-HISTORY", TechnicalConnectionId = connection.Id, BusinessApplicationId = application.Id };
        var role = new TechnicalRole { Code = "ROLE-LABOR-HISTORY", Name = "Contenedor histórico", MaterializationMode = TechnicalRoleMaterializationModes.LogicalContainer };
        db.AddRange(connector, resource, role);
        await db.SaveChangesAsync();
        var permission = new TechnicalPermission
        {
            Code = "PERMISSION-LABOR-HISTORY", Name = "Permiso histórico",
            BusinessApplicationId = application.Id, ConnectorId = connector.Id,
            TechnicalAccessResourceId = resource.Id
        };
        db.Add(permission);
        await db.SaveChangesAsync();
        var roleRequirement = new LaborRoleTechnicalRoleRequirement { LaborRoleId = laborRole.Id, TechnicalRoleId = role.Id };
        var permissionRequirement = new LaborRoleTechnicalPermissionRequirement { LaborRoleId = laborRole.Id, TechnicalPermissionId = permission.Id };
        db.AddRange(roleRequirement, permissionRequirement);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var tasks = new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService());
        var service = new TechnicalCatalogLifecycleService(db, new NoOpAuditWriter(), tasks, new EmptyAccessImpactPopulationQuery());
        Assert.Equal(UseCaseHttpStatus.Conflict, (await service.DeleteTechnicalRoleAsync(role.PublicId)).Status);
        Assert.Equal(UseCaseHttpStatus.Conflict, (await service.DeleteTechnicalPermissionAsync(permission.PublicId)).Status);
        Assert.Empty(await db.ExecutionQueueItems.ToListAsync());

        var deletedLaborRole = await db.LaborRoles.SingleAsync(x => x.Id == laborRole.Id);
        deletedLaborRole.IsDeleted = true;
        deletedLaborRole.DeletedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        Assert.Equal(UseCaseHttpStatus.Created, (await service.DeleteTechnicalRoleAsync(role.PublicId)).Status);
        var roleTask = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == ModelActionExecutionPolicies.TechnicalRoleEntityType && x.EntityId == role.Id);
        roleTask.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await service.ApplyDeleteTechnicalRoleByInternalIdAsync(role.Id, roleTask.Id)).Status);
        Assert.Equal(UseCaseHttpStatus.Created, (await service.DeleteTechnicalPermissionAsync(permission.PublicId)).Status);
        var permissionTask = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == ModelActionExecutionPolicies.TechnicalPermissionEntityType && x.EntityId == permission.Id);
        permissionTask.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await service.ApplyDeleteTechnicalPermissionByInternalIdAsync(permission.Id, permissionTask.Id)).Status);
        db.ChangeTracker.Clear();

        var retainedRoleRequirement = await db.LaborRoleTechnicalRoleRequirements.IgnoreQueryFilters()
            .Include(x => x.LaborRole).Include(x => x.TechnicalRole).SingleAsync(x => x.Id == roleRequirement.Id);
        var retainedPermissionRequirement = await db.LaborRoleTechnicalPermissionRequirements.IgnoreQueryFilters()
            .Include(x => x.LaborRole).Include(x => x.TechnicalPermission).SingleAsync(x => x.Id == permissionRequirement.Id);
        Assert.False(retainedRoleRequirement.IsDeleted);
        Assert.False(retainedPermissionRequirement.IsDeleted);
        Assert.True(retainedRoleRequirement.LaborRole!.IsDeleted);
        Assert.True(retainedPermissionRequirement.LaborRole!.IsDeleted);
        Assert.True(retainedRoleRequirement.TechnicalRole!.IsDeleted);
        Assert.True(retainedPermissionRequirement.TechnicalPermission!.IsDeleted);
    }

    [Fact]
    public async Task DeletingBothTechnicalRoleEndpointsPreservesTheirComposition()
    {
        await using var db = CreateDatabase();
        var platform = new TechnicalPlatform { Code = "PLATFORM-COMPOSITION", Name = "Plataforma de composición" };
        var application = new BusinessApplication { Code = "APP-COMPOSITION", Name = "Aplicación de composición" };
        db.AddRange(platform, application);
        await db.SaveChangesAsync();
        var connection = new TechnicalConnection
        {
            Code = "TECH-COMPOSITION",
            Name = "Acceso técnico de composición",
            Type = "Test",
            TechnicalPlatformId = platform.Id
        };
        db.Add(connection);
        await db.SaveChangesAsync();
        var connector = new Connector
        {
            Code = "CONNECTOR-COMPOSITION",
            Name = "Conector de composición",
            TechnicalConnectionId = connection.Id
        };
        db.Add(connector);
        await db.SaveChangesAsync();
        var contributingRole = new TechnicalRole
        {
            Code = "ROLE-COMPOSITION-CHILD",
            Name = "Rol aportante de la composición",
            BusinessApplicationId = application.Id,
            ConnectorId = connector.Id,
            Status = "Inactive"
        };
        var receivingRole = new TechnicalRole
        {
            Code = "ROLE-COMPOSITION-PARENT",
            Name = "Rol receptor de la composición",
            BusinessApplicationId = application.Id,
            ConnectorId = connector.Id,
            Status = "Inactive"
        };
        db.AddRange(contributingRole, receivingRole);
        await db.SaveChangesAsync();
        var composition = new TechnicalRoleComposition
        {
            ReceivingTechnicalRoleId = receivingRole.Id,
            ContributingTechnicalRoleId = contributingRole.Id
        };
        db.Add(composition);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var tasks = new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService());
        var service = new TechnicalCatalogLifecycleService(db, new NoOpAuditWriter(), tasks, new EmptyAccessImpactPopulationQuery());

        var receivingResponse = await service.DeleteTechnicalRoleAsync(receivingRole.PublicId);
        Assert.Equal(UseCaseHttpStatus.Created, receivingResponse.Status);
        var receivingTask = await db.ExecutionQueueItems.IgnoreQueryFilters()
            .SingleAsync(x => x.EntityType == ModelActionExecutionPolicies.TechnicalRoleEntityType
                              && x.EntityId == receivingRole.Id);
        receivingTask.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        var receivingApply = await service.ApplyDeleteTechnicalRoleByInternalIdAsync(receivingRole.Id, receivingTask.Id);
        Assert.Equal(UseCaseHttpStatus.Ok, receivingApply.Status);

        var contributingResponse = await service.DeleteTechnicalRoleAsync(contributingRole.PublicId);
        Assert.Equal(UseCaseHttpStatus.Created, contributingResponse.Status);
        var contributingTask = await db.ExecutionQueueItems.IgnoreQueryFilters()
            .SingleAsync(x => x.EntityType == ModelActionExecutionPolicies.TechnicalRoleEntityType
                              && x.EntityId == contributingRole.Id);
        contributingTask.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        var contributingApply = await service.ApplyDeleteTechnicalRoleByInternalIdAsync(contributingRole.Id, contributingTask.Id);
        Assert.Equal(UseCaseHttpStatus.Ok, contributingApply.Status);

        db.ChangeTracker.Clear();
        Assert.True((await db.TechnicalRoles.IgnoreQueryFilters().SingleAsync(x => x.Id == receivingRole.Id)).IsDeleted);
        Assert.True((await db.TechnicalRoles.IgnoreQueryFilters().SingleAsync(x => x.Id == contributingRole.Id)).IsDeleted);
        var preserved = await db.TechnicalRoleCompositions.IgnoreQueryFilters()
            .SingleAsync(x => x.Id == composition.Id);
        Assert.Equal(receivingRole.Id, preserved.ReceivingTechnicalRoleId);
        Assert.Equal(contributingRole.Id, preserved.ContributingTechnicalRoleId);
    }

    [Fact]
    public async Task DeletingTechnicalRoleThenPermissionPreservesTheirDirectLink()
    {
        await using var db = CreateDatabase();
        var platform = new TechnicalPlatform { Code = "PLATFORM-ROLE-PERMISSION", Name = "Plataforma Rol-Permiso" };
        var application = new BusinessApplication { Code = "APP-ROLE-PERMISSION", Name = "Aplicación Rol-Permiso" };
        db.AddRange(platform, application);
        await db.SaveChangesAsync();
        var connection = new TechnicalConnection
        {
            Code = "TECH-ROLE-PERMISSION",
            Name = "Acceso técnico de relación Rol-Permiso",
            Type = "Test",
            TechnicalPlatformId = platform.Id
        };
        db.Add(connection);
        await db.SaveChangesAsync();
        var connector = new Connector
        {
            Code = "CONNECTOR-ROLE-PERMISSION",
            Name = "Conector de relación Rol-Permiso",
            TechnicalConnectionId = connection.Id
        };
        db.Add(connector);
        await db.SaveChangesAsync();
        var resource = new TechnicalAccessResource
        {
            Code = "RESOURCE-ROLE-PERMISSION-LINK",
            TechnicalConnectionId = connection.Id,
            BusinessApplicationId = application.Id
        };
        var role = new TechnicalRole
        {
            Code = "ROLE-PERMISSION-LINK",
            Name = "Rol con permiso directo",
            BusinessApplicationId = application.Id,
            ConnectorId = connector.Id,
            Status = "Inactive"
        };
        db.AddRange(resource, role);
        await db.SaveChangesAsync();
        var permission = new TechnicalPermission
        {
            Code = "PERMISSION-DIRECT-LINK",
            Name = "Permiso directo del Rol",
            BusinessApplicationId = application.Id,
            ConnectorId = connector.Id,
            TechnicalAccessResourceId = resource.Id,
            Status = "Inactive"
        };
        db.Add(permission);
        await db.SaveChangesAsync();
        var link = new TechnicalRolePermission
        {
            TechnicalRoleId = role.Id,
            TechnicalPermissionId = permission.Id
        };
        db.Add(link);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var tasks = new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService());
        var service = new TechnicalCatalogLifecycleService(db, new NoOpAuditWriter(), tasks, new EmptyAccessImpactPopulationQuery());

        var roleResponse = await service.DeleteTechnicalRoleAsync(role.PublicId);
        Assert.Equal(UseCaseHttpStatus.Created, roleResponse.Status);
        var roleTask = await db.ExecutionQueueItems.IgnoreQueryFilters()
            .SingleAsync(x => x.EntityType == ModelActionExecutionPolicies.TechnicalRoleEntityType
                              && x.EntityId == role.Id);
        roleTask.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        var roleApply = await service.ApplyDeleteTechnicalRoleByInternalIdAsync(role.Id, roleTask.Id);
        Assert.Equal(UseCaseHttpStatus.Ok, roleApply.Status);

        var permissionResponse = await service.DeleteTechnicalPermissionAsync(permission.PublicId);
        Assert.Equal(UseCaseHttpStatus.Created, permissionResponse.Status);
        var permissionTask = await db.ExecutionQueueItems.IgnoreQueryFilters()
            .SingleAsync(x => x.EntityType == ModelActionExecutionPolicies.TechnicalPermissionEntityType
                              && x.EntityId == permission.Id);
        permissionTask.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        var permissionApply = await service.ApplyDeleteTechnicalPermissionByInternalIdAsync(permission.Id, permissionTask.Id);
        Assert.Equal(UseCaseHttpStatus.Ok, permissionApply.Status);

        db.ChangeTracker.Clear();
        Assert.True((await db.TechnicalRoles.IgnoreQueryFilters().SingleAsync(x => x.Id == role.Id)).IsDeleted);
        Assert.True((await db.TechnicalPermissions.IgnoreQueryFilters().SingleAsync(x => x.Id == permission.Id)).IsDeleted);
        var preserved = await db.TechnicalRolePermissions.IgnoreQueryFilters()
            .SingleAsync(x => x.Id == link.Id);
        Assert.Equal(role.Id, preserved.TechnicalRoleId);
        Assert.Equal(permission.Id, preserved.TechnicalPermissionId);
    }

    [Fact]
    public async Task RevertingNewTechnicalRolePhysicallyRemovesItsPureLinks()
    {
        await using var db = CreateDatabase();
        await SeedEligibleApproverAsync(db);
        var permission = new TechnicalPermission
        {
            Code = "PERMISSION-ROLLBACK-CREATED-ROLE",
            Name = "Permiso del Rol creado",
            BusinessApplicationId = 1,
            ConnectorId = 1,
            TechnicalAccessResourceId = 1
        };
        var contributingRole = new TechnicalRole
        {
            Code = "ROLE-ROLLBACK-CHILD",
            Name = "Rol aportante para reversión",
            BusinessApplicationId = 1,
            ConnectorId = 1
        };
        var createdRole = new TechnicalRole
        {
            Code = "ROLE-ROLLBACK-PARENT",
            Name = "Rol creado para reversión",
            BusinessApplicationId = 1,
            ConnectorId = 1
        };
        db.AddRange(permission, contributingRole, createdRole);
        await db.SaveChangesAsync();
        var composition = new TechnicalRoleComposition
        {
            ReceivingTechnicalRoleId = createdRole.Id,
            ContributingTechnicalRoleId = contributingRole.Id
        };
        var permissionLink = new TechnicalRolePermission
        {
            TechnicalRoleId = createdRole.Id,
            TechnicalPermissionId = permission.Id
        };
        db.AddRange(composition, permissionLink);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var tasks = new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService());
        var prepared = await tasks.PrepareEntityAsync(new PrepareEntityAccessChangeTaskRequest(
            nameof(TechnicalRole),
            createdRole.Id,
            ExecutionQueueTypes.RoleModelApplication,
            ExecutionOperationTypes.Create,
            "Crear Rol Técnico temporal",
            "Prueba de reversión",
            "{}",
            JsonSerializer.Serialize(new { createdRole.Id, createdRole.Code, createdRole.Name }),
            Array.Empty<long>()));
        Assert.Equal(UseCaseHttpStatus.Created, prepared.Status);
        var task = await db.ExecutionQueueItems.AsNoTracking()
            .SingleAsync(x => x.EntityType == nameof(TechnicalRole) && x.EntityId == createdRole.Id);

        var reverted = await tasks.RevertAsync(task.PublicId);
        db.ChangeTracker.Clear();

        Assert.Equal(UseCaseHttpStatus.Ok, reverted.Status);
        Assert.True((await db.TechnicalRoles.IgnoreQueryFilters()
            .SingleAsync(x => x.Id == createdRole.Id)).IsDeleted);
        Assert.Empty(await db.TechnicalRoleCompositions.IgnoreQueryFilters()
            .Where(x => x.Id == composition.Id)
            .ToArrayAsync());
        Assert.Empty(await db.TechnicalRolePermissions.IgnoreQueryFilters()
            .Where(x => x.Id == permissionLink.Id)
            .ToArrayAsync());
    }

    [Fact]
    public async Task RevertingTechnicalRoleUpdateRecreatesRemovedPureLinksWithoutRestoringRows()
    {
        await using var db = CreateDatabase();
        await SeedEligibleApproverAsync(db);
        var originalPermission = new TechnicalPermission
        {
            Code = "PERMISSION-ROLLBACK-ORIGINAL",
            Name = "Permiso original",
            BusinessApplicationId = 1,
            ConnectorId = 1,
            TechnicalAccessResourceId = 1
        };
        var replacementPermission = new TechnicalPermission
        {
            Code = "PERMISSION-ROLLBACK-REPLACEMENT",
            Name = "Permiso temporal",
            BusinessApplicationId = 1,
            ConnectorId = 1,
            TechnicalAccessResourceId = 1
        };
        var originalChild = new TechnicalRole
        {
            Code = "ROLE-ROLLBACK-ORIGINAL",
            Name = "Rol aportante original",
            BusinessApplicationId = 1,
            ConnectorId = 1
        };
        var replacementChild = new TechnicalRole
        {
            Code = "ROLE-ROLLBACK-REPLACEMENT",
            Name = "Rol aportante temporal",
            BusinessApplicationId = 1,
            ConnectorId = 1
        };
        var receivingRole = new TechnicalRole
        {
            Code = "ROLE-ROLLBACK-RECEIVING",
            Name = "Rol receptor de la reversión",
            BusinessApplicationId = 1,
            ConnectorId = 1
        };
        db.AddRange(originalPermission, replacementPermission, originalChild, replacementChild, receivingRole);
        await db.SaveChangesAsync();
        var originalComposition = new TechnicalRoleComposition
        {
            ReceivingTechnicalRoleId = receivingRole.Id,
            ContributingTechnicalRoleId = originalChild.Id
        };
        var originalPermissionLink = new TechnicalRolePermission
        {
            TechnicalRoleId = receivingRole.Id,
            TechnicalPermissionId = originalPermission.Id
        };
        db.AddRange(originalComposition, originalPermissionLink);
        await db.SaveChangesAsync();

        var before = JsonSerializer.Serialize(new
        {
            receivingRole.Code,
            receivingRole.Name,
            receivingRole.MaterializationMode,
            receivingRole.DefaultTargetScope,
            TechnicalPlatformId = 1,
            receivingRole.BusinessApplicationId,
            receivingRole.ConnectorId,
            receivingRole.TechnicalAccessResourceId,
            receivingRole.Description,
            receivingRole.Criticality,
            receivingRole.Status,
            TechnicalPermissionIds = new[] { originalPermission.Id },
            RoleRelations = new[]
            {
                new
                {
                    ContributingTechnicalRoleId = originalChild.Id
                }
            },
            Operations = Array.Empty<object>()
        });
        var after = JsonSerializer.Serialize(new
        {
            receivingRole.Code,
            receivingRole.Name,
            receivingRole.MaterializationMode,
            receivingRole.DefaultTargetScope,
            TechnicalPlatformId = 1,
            receivingRole.BusinessApplicationId,
            receivingRole.ConnectorId,
            receivingRole.TechnicalAccessResourceId,
            receivingRole.Description,
            receivingRole.Criticality,
            receivingRole.Status,
            TechnicalPermissionIds = new[] { replacementPermission.Id },
            RoleRelations = new[]
            {
                new
                {
                    ContributingTechnicalRoleId = replacementChild.Id
                }
            },
            Operations = Array.Empty<object>()
        });
        var tasks = new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService());
        var prepared = await tasks.PrepareEntityAsync(new PrepareEntityAccessChangeTaskRequest(
            nameof(TechnicalRole),
            receivingRole.Id,
            ExecutionQueueTypes.RoleModelApplication,
            ExecutionOperationTypes.UpdateAttributes,
            "Modificar composición temporalmente",
            "Prueba de reversión",
            before,
            after,
            Array.Empty<long>()));
        Assert.Equal(UseCaseHttpStatus.Created, prepared.Status);

        // Simula una fotografía ya guardada por una versión anterior, fuera del contrato de solicitudes nuevas.
        var historical = JsonNode.Parse(before)!.AsObject();
        historical["RoleRelations"]![0]!["RelationKind"] = "InheritsFrom";
        before = historical.ToJsonString();
        var historicalSnapshot = await db.AccessChangeEntitySnapshots.SingleAsync();
        historicalSnapshot.BeforeJson = before;
        await db.SaveChangesAsync();

        db.RemoveRange(originalComposition, originalPermissionLink);
        await db.SaveChangesAsync();
        var replacementComposition = new TechnicalRoleComposition
        {
            ReceivingTechnicalRoleId = receivingRole.Id,
            ContributingTechnicalRoleId = replacementChild.Id
        };
        var replacementPermissionLink = new TechnicalRolePermission
        {
            TechnicalRoleId = receivingRole.Id,
            TechnicalPermissionId = replacementPermission.Id
        };
        db.AddRange(replacementComposition, replacementPermissionLink);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var task = await db.ExecutionQueueItems.AsNoTracking()
            .SingleAsync(x => x.EntityType == nameof(TechnicalRole) && x.EntityId == receivingRole.Id);

        var reverted = await tasks.RevertAsync(task.PublicId);
        db.ChangeTracker.Clear();

        Assert.Equal(UseCaseHttpStatus.Ok, reverted.Status);
        var compositions = await db.TechnicalRoleCompositions.IgnoreQueryFilters()
            .Where(x => x.ReceivingTechnicalRoleId == receivingRole.Id)
            .ToArrayAsync();
        var restoredComposition = Assert.Single(compositions);
        Assert.NotEqual(originalComposition.Id, restoredComposition.Id);
        Assert.Equal(originalChild.Id, restoredComposition.ContributingTechnicalRoleId);
        var permissionLinks = await db.TechnicalRolePermissions.IgnoreQueryFilters()
            .Where(x => x.TechnicalRoleId == receivingRole.Id)
            .ToArrayAsync();
        var restoredPermissionLink = Assert.Single(permissionLinks);
        Assert.NotEqual(originalPermissionLink.Id, restoredPermissionLink.Id);
        Assert.Equal(originalPermission.Id, restoredPermissionLink.TechnicalPermissionId);
        var snapshot = await db.AccessChangeEntitySnapshots.AsNoTracking()
            .SingleAsync(x => x.ExecutionQueueItemId == task.Id);
        Assert.Equal(before, snapshot.BeforeJson);
        Assert.Contains("InheritsFrom", snapshot.BeforeJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GovernedDeletesCreateTasksAndKeepBothCatalogsVisibleUntilWorkerApplication()
    {
        await using var db = CreateDatabase();
        var standalonePlatform = new TechnicalPlatform
        {
            Code = "PLATFORM-STANDALONE",
            Name = "Plataforma independiente",
            RowVersion = new byte[8],
            Status = "Inactive"
        };
        var applicationPlatform = new TechnicalPlatform
        {
            Code = "PLATFORM-APP",
            Name = "Plataforma de aplicación",
            Status = "Active"
        };
        var application = new BusinessApplication
        {
            Code = "APP-DELETE",
            Name = "Aplicación eliminable",
            Status = "Inactive",
            RowVersion = new byte[8]
        };
        db.AddRange(standalonePlatform, applicationPlatform, application);
        await db.SaveChangesAsync();

        var tasks = new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService());
        var service = new TechnicalCatalogLifecycleService(db, new NoOpAuditWriter(), tasks, new EmptyAccessImpactPopulationQuery());

        var platformResponse = await service.DeleteTechnicalPlatformAsync(standalonePlatform.PublicId,
            operationReason: "Retirar la Plataforma Técnica independiente");
        var applicationResponse = await service.DeleteBusinessApplicationAsync(application.PublicId);
        db.ChangeTracker.Clear();

        Assert.Equal(UseCaseHttpStatus.Created, platformResponse.Status);
        Assert.Equal(UseCaseHttpStatus.Created, applicationResponse.Status);
        Assert.False((await db.TechnicalPlatforms.IgnoreQueryFilters().SingleAsync(x => x.Id == standalonePlatform.Id)).IsDeleted);
        Assert.False((await db.BusinessApplications.IgnoreQueryFilters().SingleAsync(x => x.Id == application.Id)).IsDeleted);

        var queued = await db.ExecutionQueueItems.IgnoreQueryFilters().OrderBy(x => x.Id).ToListAsync();
        Assert.Equal(2, queued.Count);
        Assert.All(queued, task =>
        {
            Assert.Equal(ExecutionQueueTypes.TechnicalCatalogLifecycle, task.JobType);
            Assert.Equal(ExecutionOperationTypes.Delete, task.OperationType);
            Assert.Contains(task.Status, new[] { ExecutionQueueStatuses.Paused, ExecutionQueueStatuses.Queued });
        });

        var platformBoundary = new AccessCatalogPublicBoundaryService(db);
        var publicPlatform = await platformBoundary.ToResponseAsync(
            await db.TechnicalPlatforms.IgnoreQueryFilters().SingleAsync(x => x.Id == standalonePlatform.Id));
        var applicationManagement = new BusinessApplicationManagementService(db, new NoOpAuditWriter());
        var publicApplication = await applicationManagement.GetAsync(application.PublicId);
        Assert.True(publicPlatform.DeletionPending);
        Assert.NotNull(publicPlatform.DeletionTaskId);
        var platformOperation = Assert.Single(publicPlatform.GovernedOperations);
        Assert.Equal(ModelActionExecutionPolicies.TechnicalPlatformEntityType, platformOperation.EntityType);
        Assert.Equal(ExecutionOperationTypes.Delete, platformOperation.OperationType);
        Assert.Equal(standalonePlatform.PublicId, platformOperation.EntityId);
        Assert.True(platformOperation.IsPending);
        Assert.NotNull(publicApplication);
        Assert.True(publicApplication!.DeletionPending);
        Assert.NotNull(publicApplication.DeletionTaskId);

        var platformMutation = await service.ValidateTechnicalPlatformMutationAsync(standalonePlatform.PublicId);
        var applicationMutation = await service.ValidateBusinessApplicationMutationAsync(application.PublicId);
        Assert.Equal(UseCaseHttpStatus.Conflict, platformMutation!.Status);
        Assert.Equal(UseCaseHttpStatus.Conflict, applicationMutation!.Status);

        queued[0].Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        await service.ApplyDeleteTechnicalPlatformByInternalIdAsync(standalonePlatform.Id, queued[0].Id);
        queued[1].Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        await service.ApplyDeleteBusinessApplicationByInternalIdAsync(application.Id, queued[1].Id);
        db.ChangeTracker.Clear();

        var deletedPlatform = await db.TechnicalPlatforms.IgnoreQueryFilters().SingleAsync(x => x.Id == standalonePlatform.Id);
        var deletedApplication = await db.BusinessApplications.IgnoreQueryFilters().SingleAsync(x => x.Id == application.Id);
        Assert.True(deletedPlatform.IsDeleted);
        Assert.Equal("Inactive", deletedPlatform.Status);
        Assert.True(deletedApplication.IsDeleted);
        Assert.Equal("Inactive", deletedApplication.Status);
    }

    [Fact]
    public async Task GovernedAccountDeleteKeepsTheInactiveAccountVisibleUntilWorkerAndSoftDeletesOwnedRelations()
    {
        await using var db = CreateDatabase();
        db.SystemParameters.Add(new SystemParameter
        {
            Key = WorkerDispatchParameterKeys.AccessModelChange,
            Value = WorkerDispatchModes.AutomaticAfterApproval,
            ValueType = "String",
            Group = "Governance",
            Description = "Despacho automático de cambios del modelo para la prueba."
        });
        var person = new Person
        {
            EmployeeNumber = "ACCOUNT-DELETE",
            FirstName = "Cuenta",
            LastName = "Eliminable"
        };
        var platform = new TechnicalPlatform
        {
            Code = "ACCOUNT-PLATFORM",
            Name = "Plataforma de Cuenta",
            Status = "Active"
        };
        var application = new BusinessApplication
        {
            Code = "ACCOUNT-APP",
            Name = "Aplicación de Cuenta",
            Status = "Active"
        };
        db.AddRange(person, platform, application);
        await db.SaveChangesAsync();

        var technicalConnection = new TechnicalConnection
        {
            TechnicalPlatformId = platform.Id,
            Code = "ACCOUNT-TECHNICAL-CONNECTION",
            Name = "Conexión Técnica de Cuenta",
            Type = "Test",
            Status = "Active"
        };
        db.Add(technicalConnection);
        await db.SaveChangesAsync();
        var connector = new Connector
        {
            TechnicalConnectionId = technicalConnection.Id,
            Code = "ACCOUNT-CONNECTOR",
            Name = "Conector de Cuenta",
            Status = "Active"
        };
        var account = new Account
        {
            PersonId = person.Id,
            TechnicalPlatformId = platform.Id,
            Username = "account.delete",
            AccountType = "Named",
            RowVersion = new byte[8],
            Status = "Inactive"
        };
        db.AddRange(connector, account);
        await db.SaveChangesAsync();

        var applicationConnector = new BusinessApplicationConnector
        {
            BusinessApplicationId = application.Id,
            ConnectorId = connector.Id,
        };
        var accountTechnicalConnection = new AccountTechnicalConnection
        { ConnectorId = connector.Id,
            AccountId = account.Id,
            TechnicalConnectionId = technicalConnection.Id
        };
        db.AddRange(applicationConnector, accountTechnicalConnection);
        await db.SaveChangesAsync();
        var recipient = new ApplicationConnectorAccountRecipient
        {
            PersonId = person.Id,
            BusinessApplicationConnectorId = applicationConnector.Id,
            AccountTechnicalConnectionId = accountTechnicalConnection.Id,
            Status = "Inactive",
            SelectionSource = "manual"
        };
        db.Add(recipient);
        await db.SaveChangesAsync();

        var audit = new NoOpAuditWriter();
        var tasks = new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService());
        var service = new ApplicationConnectorAccountRecipientAccessService(
            db,
            new EffectiveAccessCalculationService(db),
            new AccessGovernancePolicyService(db),
            audit,
            modelTasks: tasks);

        var requested = await service.DeleteAccountAsync(
            person.PublicId,
            account.PublicId,
            new ChangePersonAccountStatusRequest("Retirar Cuenta de prueba"));
        db.ChangeTracker.Clear();

        Assert.Equal(UseCaseHttpStatus.Created, requested.Status);
        var task = await db.ExecutionQueueItems.IgnoreQueryFilters()
            .SingleAsync(x => x.EntityType == ModelActionExecutionPolicies.AccountEntityType
                              && x.EntityId == account.Id
                              && x.OperationType == ExecutionOperationTypes.Delete);
        Assert.Equal(ExecutionQueueStatuses.Queued, task.Status);
        using (var result = JsonDocument.Parse(task.ResultJson))
        {
            var dispatchDecision = result.RootElement.GetProperty("workerDispatch")
                .Deserialize<WorkerDispatchDecisionDto>();
            Assert.NotNull(dispatchDecision);
            Assert.Equal(WorkerDispatchGroups.AccessModelChange, dispatchDecision!.Group);
            Assert.Equal(WorkerDispatchModes.AutomaticAfterApproval, dispatchDecision.Mode);
            Assert.Equal(WorkerDispatchStatuses.Queued, dispatchDecision.Status);
        }
        var pendingAccount = await db.Accounts.IgnoreQueryFilters().SingleAsync(x => x.Id == account.Id);
        Assert.False(pendingAccount.IsDeleted);
        Assert.Equal("Inactive", pendingAccount.Status);
        var publicAccount = await new AccessCatalogPublicBoundaryService(db).ToResponseAsync(pendingAccount);
        Assert.True(publicAccount.DeletionPending);
        Assert.Equal(task.PublicId, publicAccount.DeletionTaskId);

        var blockedMutation = await service.UpdateAccountByInternalIdsAsync(
            person.Id,
            account.Id,
            new PutAccountRequest { RowVersion = pendingAccount.RowVersion, Username = "account.changed", Domain = null,
                IsPrivileged = false, Notes = string.Empty, Status = pendingAccount.Status, OperationReason = "No debe editar" });
        Assert.Equal(UseCaseHttpStatus.Conflict, blockedMutation.Status);

        task.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        await service.ApplyDeleteAccountByInternalIdAsync(account.Id, task.Id);
        db.ChangeTracker.Clear();

        var deletedAccount = await db.Accounts.IgnoreQueryFilters().SingleAsync(x => x.Id == account.Id);
        var deletedAccountTechnicalConnection = await db.AccountTechnicalConnections.IgnoreQueryFilters().SingleAsync(x => x.Id == accountTechnicalConnection.Id);
        var deletedRecipient = await db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters().SingleAsync(x => x.Id == recipient.Id);
        Assert.True(deletedAccount.IsDeleted);
        Assert.Equal("Inactive", deletedAccount.Status);
        Assert.True(deletedAccountTechnicalConnection.IsDeleted);
        Assert.True(deletedRecipient.IsDeleted);
    }

    [Fact]
    public async Task NonDeletedOperationalDependenciesBlockDeletionRegardlessOfTheirStatus()
    {
        await using var db = CreateDatabase();
        var platform = new TechnicalPlatform { Code = "PLATFORM-BLOCKED", Name = "Plataforma bloqueada", Status = "Inactive" };
        var application = new BusinessApplication { Code = "APP-BLOCKED", Name = "Aplicación bloqueada", Status = "Inactive" };
        db.AddRange(platform, application);
        await db.SaveChangesAsync();
        db.Add(new Account
        {
            TechnicalPlatformId = platform.Id,
            Username = "cuenta.inactiva",
            NormalizedUsername = "CUENTA.INACTIVA",
            Status = "Inactive"
        });
        db.Add(new TechnicalRole
        {
            BusinessApplicationId = application.Id,
            ConnectorId = 1000,
            Code = "ROLE-INACTIVE",
            Name = "Rol inactivo",
            Status = "Inactive"
        });
        db.Add(new TechnicalPermission
        {
            BusinessApplicationId = application.Id,
            ConnectorId = 1000,
            TechnicalAccessResourceId = 1000,
            Code = "PERMISSION-INACTIVE",
            Name = "Permiso inactivo",
            Status = "Inactive"
        });
        db.Add(new BusinessApplicationConnector
        {
            BusinessApplicationId = application.Id,
            ConnectorId = 1000
        });
        await db.SaveChangesAsync();

        var tasks = new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService());
        var service = new TechnicalCatalogLifecycleService(db, new NoOpAuditWriter(), tasks, new EmptyAccessImpactPopulationQuery());

        var platformResponse = await service.DeleteTechnicalPlatformAsync(platform.PublicId);
        var applicationResponse = await service.DeleteBusinessApplicationAsync(application.PublicId);

        Assert.Equal(UseCaseHttpStatus.Conflict, platformResponse.Status);
        Assert.Equal(UseCaseHttpStatus.Conflict, applicationResponse.Status);
        using var platformJson = JsonSerializer.SerializeToDocument(platformResponse.Value);
        using var applicationJson = JsonSerializer.SerializeToDocument(applicationResponse.Value);
        Assert.Contains(
            platformJson.RootElement.GetProperty("blockers").EnumerateArray(),
            blocker => blocker.GetProperty("Entity").GetString() == nameof(Account));
        Assert.Contains(
            applicationJson.RootElement.GetProperty("blockers").EnumerateArray(),
            blocker => blocker.GetProperty("Entity").GetString() == nameof(TechnicalRole));
        var message = applicationJson.RootElement.GetProperty("message").GetString()!;
        Assert.Contains("«Aplicación bloqueada»", message);
        Assert.DoesNotContain(application.PublicId.ToString(), message);
        Assert.Contains("Conectores asociados: 1", message);
        Assert.Contains("Roles Técnicos: 1", message);
        Assert.Contains("Permisos Técnicos: 1", message);
        Assert.Contains("desasocie sus Conectores", message);
        Assert.Contains("elimine los Roles y Permisos Técnicos que la referencian", message);
        Assert.Contains("Desactivarlas no alcanza", message);
        Assert.Empty(await db.ExecutionQueueItems.ToListAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task GovernedApplicationStateChangePreservesSourcesAndRestoresExpectedAccessOnReactivation()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var person = new Person
        {
            EmployeeNumber = "APP-STATE-PERSON",
            FirstName = "Persona",
            LastName = "Estado de Aplicación",
            EmploymentStatus = "Active"
        };
        var platform = new TechnicalPlatform
        {
            Code = "APP-STATE-PLATFORM",
            Name = "Plataforma para estado de Aplicación",
            Status = "Active"
        };
        var laborRole = new LaborRole
        {
            Code = "APP-STATE-LABOR",
            Name = "Rol Laboral para estado de Aplicación",
            Status = "Active"
        };
        db.AddRange(person, platform, laborRole);
        await db.SaveChangesAsync();

        var tasks = new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService());
        var service = new BusinessApplicationManagementService(
            db,
            new NoOpAuditWriter(),
            tasks,
            new EmptyAccessImpactPopulationQuery(new SATAxis.Application.Batch.AccessEntityImpactPopulation(
                0,
                nameof(BusinessApplication),
                "Aplicación con cambio gobernado",
                [person.Id])));
        var application = new BusinessApplication { Code = "APP-STATE", Name = "Aplicación con cambio gobernado", Status = "Active" };
        db.Add(application); await db.SaveChangesAsync();
        var technicalConnection = new TechnicalConnection
        {
            TechnicalPlatformId = platform.Id,
            Code = "APP-STATE-CONNECTION",
            Name = "Conexión para estado de Aplicación",
            Type = TechnicalConnectionTypes.SqlServer,
            Status = "Active"
        };
        db.Add(technicalConnection);
        await db.SaveChangesAsync();
        var connector = new Connector
        {
            TechnicalConnectionId = technicalConnection.Id,
            Code = "APP-STATE-CONNECTOR",
            Name = "Conector para estado de Aplicación",
            Status = "Active"
        };
        db.Add(connector);
        await db.SaveChangesAsync();
        db.Add(new BusinessApplicationConnector { BusinessApplicationId = application.Id, ConnectorId = connector.Id });
        await db.SaveChangesAsync();
        var technicalRole = new TechnicalRole
        {
            BusinessApplicationId = application.Id,
            ConnectorId = connector.Id,
            Code = "APP-STATE-TECHNICAL",
            Name = "Rol Técnico para estado de Aplicación",
            Status = "Active",
            MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement,
            DefaultTargetScope = TechnicalRoleOperationTargetScopes.RoleOnly
        };
        db.AddRange(
            technicalRole,
            new PersonAdditionalLaborRoleAssignment
            {
                PersonId = person.Id,
                LaborRoleId = laborRole.Id,
                Status = "Active"
            });
        await db.SaveChangesAsync();
        var requirement = new LaborRoleTechnicalRoleRequirement
        {
            LaborRoleId = laborRole.Id,
            TechnicalRoleId = technicalRole.Id
        };
        db.Add(requirement);
        application = await db.BusinessApplications.SingleAsync(x => x.Id == application.Id);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var effectiveAccess = new EffectiveAccessCalculationService(db);
        Assert.Contains((await effectiveAccess.CalculateAsync(person.Id, DateTimeOffset.UtcNow))!.Roles,
            role => role.AccessId == technicalRole.Id && role.Expected);

        var current = (await service.GetAsync(application.PublicId))!;
        var deactivatePreview = await service.PreviewStateChangeAsync(
            application.PublicId, ExecutionOperationTypes.Deactivate);
        Assert.NotNull(deactivatePreview);
        Assert.Equal(1, deactivatePreview!.PersonCount);
        Assert.Equal(1, deactivatePreview.TechnicalRoleCount);
        Assert.Equal(0, deactivatePreview.TechnicalPermissionCount);
        Assert.Equal(1, deactivatePreview.RevokeCandidateCount);
        var requested = await service.UpdateAsync(application.PublicId, StateRequest(current, "Inactive"));
        Assert.NotNull(requested);
        Assert.Equal("Active", requested!.Status);
        Assert.True(requested.StateChangePending);
        Assert.Equal(ExecutionOperationTypes.Deactivate, requested.PendingStateOperation);
        Assert.NotNull(requested.StateChangeTaskId);
        Assert.Equal("Active", requested.EffectiveState.EffectiveStatus);

        var deactivateTask = await db.ExecutionQueueItems.IgnoreQueryFilters().SingleAsync(x =>
            x.EntityType == ModelActionExecutionPolicies.BusinessApplicationEntityType
            && x.EntityId == application.Id
            && x.OperationType == ExecutionOperationTypes.Deactivate);
        Assert.Null(PolicyAccessReconciliationCheckpoint.Read(deactivateTask.ResultJson));
        deactivateTask.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        await service.PrepareModelPopulationAsync(deactivateTask.Id);
        var deactivated = await new SoDActivationGuard(db).ExecuteAsync(deactivateTask.Id,
            ct => service.ApplyDefinitionModelAsync(deactivateTask.Id, ct));
        Assert.Contains(technicalRole.Id, deactivated.ReconciliationScope.RemovedTechnicalRoleIds!);
        Assert.Empty(deactivated.ReconciliationScope.GrantTechnicalRoleIds!);
        await service.ValidateModelResultAsync(deactivateTask.Id, deactivated);
        deactivateTask = await db.ExecutionQueueItems.SingleAsync(x => x.Id == deactivateTask.Id);
        deactivateTask.Status = ExecutionQueueStatuses.Completed;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        Assert.Equal("Inactive", (await db.BusinessApplications.SingleAsync(x => x.Id == application.Id)).Status);
        Assert.False((await db.PersonAdditionalLaborRoleAssignments.IgnoreQueryFilters().SingleAsync()).IsDeleted);
        Assert.False((await db.LaborRoleTechnicalRoleRequirements.IgnoreQueryFilters().SingleAsync()).IsDeleted);
        Assert.DoesNotContain((await effectiveAccess.CalculateAsync(person.Id, DateTimeOffset.UtcNow))!.Roles,
            role => role.AccessId == technicalRole.Id && role.Expected);

        current = (await service.GetAsync(application.PublicId))!;
        Assert.Equal("Inactive", current.EffectiveState.EffectiveStatus);
        Assert.Contains(current.EffectiveState.BlockingReasons,
            reason => reason.Code == "ConfiguredInactive" && reason.RelatedEntityId == application.PublicId);
        requested = await service.UpdateAsync(application.PublicId, StateRequest(current, "Active"));
        Assert.NotNull(requested);
        Assert.Equal("Inactive", requested!.Status);
        Assert.True(requested.StateChangePending);
        Assert.Equal(ExecutionOperationTypes.Activate, requested.PendingStateOperation);

        var activateTask = await db.ExecutionQueueItems.IgnoreQueryFilters().SingleAsync(x =>
            x.EntityType == ModelActionExecutionPolicies.BusinessApplicationEntityType
            && x.EntityId == application.Id
            && x.OperationType == ExecutionOperationTypes.Activate);
        Assert.Null(PolicyAccessReconciliationCheckpoint.Read(activateTask.ResultJson));
        activateTask.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        await service.PrepareModelPopulationAsync(activateTask.Id);
        var activated = await new SoDActivationGuard(db).ExecuteAsync(activateTask.Id,
            ct => service.ApplyDefinitionModelAsync(activateTask.Id, ct));
        Assert.Contains(technicalRole.Id, activated.ReconciliationScope.GrantTechnicalRoleIds!);
        Assert.Empty(activated.ReconciliationScope.RemovedTechnicalRoleIds!);
        await service.ValidateModelResultAsync(activateTask.Id, activated);
        db.ChangeTracker.Clear();

        Assert.Equal("Active", (await db.BusinessApplications.SingleAsync(x => x.Id == application.Id)).Status);
        Assert.Contains((await effectiveAccess.CalculateAsync(person.Id, DateTimeOffset.UtcNow))!.Roles,
            role => role.AccessId == technicalRole.Id && role.Expected);

    }

    private static PutBusinessApplicationRequest StateRequest(BusinessApplication current, string status)
    {
        var request = PutBusinessApplicationRequest.From(current);
        return new PutBusinessApplicationRequest
        {
            Code = request.Code,
            Name = request.Name,
            Description = request.Description,
            Criticality = request.Criticality,
            FunctionalOwnerPersonId = request.FunctionalOwnerPersonId,
            TechnicalOwnerPersonId = request.TechnicalOwnerPersonId,
            Status = status,
            CertificationFrequency = request.CertificationFrequency,
            BusinessProcessIds = request.BusinessProcessIds,
            RowVersion = request.RowVersion
        };
    }

    private static SaveBusinessApplicationRequest Request(
        string code,
        params Guid[] platformIds
    )
    {
        return new(
            code,
            "Aplicación de prueba",
            "Aplicación para validar vínculos",
            "Medium",
            null,
            null,
            "Active",
            "OnDemand");
    }

    private static void AssertForeignKeys(
        SataxisDbContext db,
        Type principalType,
        string[] expected
    )
    {
        var foreignKeys = db.Model.GetEntityTypes()
            .SelectMany(entityType => entityType.GetForeignKeys())
            .Where(foreignKey => foreignKey.PrincipalEntityType.ClrType == principalType)
            .ToArray();
        var actual = foreignKeys
            .Select(foreignKey => $"{foreignKey.DeclaringEntityType.ClrType.Name}.{string.Join("+", foreignKey.Properties.Select(property => property.Name))}|{foreignKey.DeleteBehavior}|required:{foreignKey.IsRequired}|unique:{foreignKey.IsUnique}")
            .OrderBy(value => value, StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(expected.OrderBy(value => value, StringComparer.Ordinal), actual);
        Assert.All(foreignKeys, foreignKey => Assert.Contains(
            foreignKey.DeclaringEntityType.GetIndexes(),
            index => index.Properties.Take(foreignKey.Properties.Count).SequenceEqual(foreignKey.Properties)));
    }

    private static void AssertForeignKey<TDependent, TPrincipal>(
        SataxisDbContext db,
        string propertyName,
        bool required
    )
    {
        var dependent = db.Model.FindEntityType(typeof(TDependent))!;
        var foreignKey = dependent.GetForeignKeys().Single(x =>
            x.PrincipalEntityType.ClrType == typeof(TPrincipal)
            && x.Properties.Select(property => property.Name).SequenceEqual(new[] { propertyName }));
        Assert.Equal(DeleteBehavior.NoAction, foreignKey.DeleteBehavior);
        Assert.Equal(required, foreignKey.IsRequired);
        Assert.Contains(
            dependent.GetIndexes(),
            index => index.Properties.Take(foreignKey.Properties.Count).SequenceEqual(foreignKey.Properties));
    }

    private static SataxisDbContext CreateDatabase()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase("technical-catalog-lifecycle-" + Guid.NewGuid().ToString("N"))
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        var db = new SataxisDbContext(options);
        db.Database.EnsureCreated();
        // Estos casos sólo acreditan flujo e historia. Versiones, FK y rollback se prueban con SQL Server.
        db.SavingChanges += (_, _) =>
        {
            foreach (var entry in db.ChangeTracker.Entries<SATAxis.Domain.Common.PublicEntity>().Where(x => x.State == EntityState.Added))
                if (entry.Entity.RowVersion.Length == 0) entry.Entity.RowVersion = new byte[8];
        };
        return db;
    }

    private static async Task SeedEligibleApproverAsync(SataxisDbContext db)
    {
        var role = new SysRole
        {
            Code = SysRoleCodes.SuperAdministrator,
            Name = "Administrador de prueba",
            IsActive = true
        };
        var approver = new SysUser
        {
            Username = "aprobador-ciclo-tecnico",
            DisplayName = "Aprobador de ciclo técnico",
            IsActive = true
        };
        db.AddRange(role, approver);
        await db.SaveChangesAsync();
        db.SysUserRoles.Add(new SysUserRole
        {
            SysUserId = approver.Id,
            SysRoleId = role.Id
        });
        await db.SaveChangesAsync();
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, "backend"))
                && Directory.Exists(Path.Combine(directory.FullName, "frontend")))
                return directory.FullName;
            directory = directory.Parent;
        }
        throw new DirectoryNotFoundException("No se encontró la raíz del repositorio SATAxis.");
    }

    private sealed class EmptyAccessImpactPopulationQuery(
        SATAxis.Application.Batch.AccessEntityImpactPopulation? businessApplicationPopulation = null)
        : SATAxis.Application.Batch.IAccessImpactPopulationQuery
    {
        public Task<SATAxis.Application.Batch.AccessEntityImpactPopulation?> GetForBusinessApplicationByInternalIdAsync(
            long internalBusinessApplicationId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(businessApplicationPopulation);

        public Task<IReadOnlyList<long>> GetForTechnicalPermissionCompositionByInternalIdsAsync(
            long internalTechnicalPermissionId, IReadOnlyCollection<long> internalTechnicalRoleIds,
            CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<long>>([]);

        public Task<SATAxis.Application.Batch.AccessEntityImpactPopulation?> GetForOrganizationUnitByInternalIdAsync(
            long internalOrganizationUnitId, CancellationToken cancellationToken = default) =>
            Task.FromResult<SATAxis.Application.Batch.AccessEntityImpactPopulation?>(null);

        public Task<SATAxis.Application.Batch.PositionImpactPopulation?> GetForPositionChangeByInternalIdAsync(
            long internalPositionId, CancellationToken cancellationToken = default) =>
            GetForPositionByInternalIdAsync(internalPositionId, cancellationToken);

        public Task<SATAxis.Application.Batch.AccessEntityImpactPopulation?> GetForOrganizationUnitPositionByInternalIdAsync(
            long internalOrganizationUnitPositionId, CancellationToken cancellationToken = default) =>
            Task.FromResult<SATAxis.Application.Batch.AccessEntityImpactPopulation?>(null);

        public Task<SATAxis.Application.Batch.PositionImpactPopulation?> GetForPositionByInternalIdAsync(
            long internalPositionId,
            CancellationToken cancellationToken = default
        )
        {
            return Task.FromResult<SATAxis.Application.Batch.PositionImpactPopulation?>(null);
        }

        public Task<SATAxis.Application.Batch.RoleImpactPopulation?> GetForTechnicalRoleByInternalIdAsync(
            long internalTechnicalRoleId,
            CancellationToken cancellationToken = default
        )
        {
            return Task.FromResult<SATAxis.Application.Batch.RoleImpactPopulation?>(
                new SATAxis.Application.Batch.RoleImpactPopulation(internalTechnicalRoleId, "Rol técnico", 1, Array.Empty<long>(), Array.Empty<long>()));
        }

        public Task<SATAxis.Application.Batch.AccessEntityImpactPopulation?> GetForLaborRoleByInternalIdAsync(
            long internalLaborRoleId,
            CancellationToken cancellationToken = default
        )
        {
            return Task.FromResult<SATAxis.Application.Batch.AccessEntityImpactPopulation?>(null);
        }

        public Task<SATAxis.Application.Batch.AccessEntityImpactPopulation?> GetForTechnicalPermissionByInternalIdAsync(
            long internalTechnicalPermissionId,
            CancellationToken cancellationToken = default
        )
        {
            return Task.FromResult<SATAxis.Application.Batch.AccessEntityImpactPopulation?>(
                new SATAxis.Application.Batch.AccessEntityImpactPopulation(internalTechnicalPermissionId, "TechnicalPermission", "Permiso técnico", Array.Empty<long>()));
        }

        public Task<SATAxis.Application.Batch.AccessEntityImpactPopulation?> GetForAgileRoleByInternalIdAsync(
            long internalAgileRoleId,
            CancellationToken cancellationToken = default
        )
        {
            return Task.FromResult<SATAxis.Application.Batch.AccessEntityImpactPopulation?>(null);
        }

        public Task<SATAxis.Application.Batch.AccessEntityImpactPopulation?> GetForAgileStructureByInternalIdAsync(
            string structureType,
            long internalStructureId,
            CancellationToken cancellationToken = default
        )
        {
            return Task.FromResult<SATAxis.Application.Batch.AccessEntityImpactPopulation?>(null);
        }
    }

    private sealed class NoOpAuditWriter : IAuditWriter
    {
        public List<(string Action, string EntityType, string Reason, OperationReasonContext Context)> ReusedReasons { get; } = [];

        public Task WriteOperationReasonAsync(string action, string targetEntityType, Guid? targetEntityPublicId,
            object? oldValues, object? newValues, string justification, OperationReasonContext context,
            CancellationToken cancellationToken = default, string? module = null, string? category = null,
            string? severity = null, string? eventType = null, string? message = null,
            string result = "Success", string? source = null)
        {
            ReusedReasons.Add((action, targetEntityType, justification, context));
            return Task.CompletedTask;
        }

        public Task WriteAsync(
            string action,
            string targetEntityType,
            Guid? targetEntityPublicId,
            object? oldValues = null,
            object? newValues = null,
            string result = "Success",
            string justification = "",
            CancellationToken cancellationToken = default,
            string? module = null,
            string? category = null,
            string? severity = null,
            string? eventType = null,
            string? message = null,
            string? errorCode = null,
            string? source = null,
            Guid? sysUserPublicIdOverride = null,
            string? usernameOverride = null
        )
        {
            return Task.CompletedTask;
        }
    }

    private sealed class TestCurrentSysUserService : ICurrentSysUserService
    {
        public Guid? SysUserPublicId => null;
        public string Username => "prueba-ciclo-vida-catalogo-tecnico";
        public IReadOnlyList<string> Roles => Array.Empty<string>();
        public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba automatizada";
        public string CorrelationId => "technical-catalog-lifecycle-test";
        public string RequestPath => "/tests/technical-catalog-lifecycle";
        public string HttpMethod => "DELETE";
    }
}
