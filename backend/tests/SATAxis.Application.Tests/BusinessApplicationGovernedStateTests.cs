using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using SATAxis.Application.Batch;
using SATAxis.Application.Operations;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class BusinessApplicationGovernedStateTests
{
    private static readonly InMemoryDatabaseRoot DatabaseRoot = new();

    [Fact]
    public async Task ApplicationStatesAreBatchedAndDoNotExposeCatalogData()
    {
        await using var db = CreateDatabase();
        var applications = Enumerable.Range(1, 121).Select(index => new BusinessApplication
        {
            Code = $"APP-{index:000}",
            Name = $"Aplicación {index:000}",
            Description = "dato-no-exponer",
            Status = "Active"
        }).ToArray();
        db.BusinessApplications.AddRange(applications);
        await db.SaveChangesAsync();
        db.ExecutionQueueItems.AddRange(applications.Select(application => TaskFor(
            ModelActionExecutionPolicies.BusinessApplicationEntityType,
            application.Id,
            ExecutionQueueTypes.TechnicalCatalogLifecycle)));
        await db.SaveChangesAsync();

        var states = await new BusinessApplicationManagementService(db, null!)
            .GetGovernedStatesAsync();

        Assert.Equal(121, states.Count);
        Assert.All(states, state => Assert.True(Assert.Single(state.GovernedOperations).IsPending));
        var serialized = JsonSerializer.Serialize(states);
        Assert.DoesNotContain("dato-no-exponer", serialized, StringComparison.Ordinal);
        Assert.DoesNotContain("Description", serialized, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DetailStateIsScopedAndKeepsParentActiveUntilChildrenFinish()
    {
        await using var db = CreateDatabase();
        var platform = new TechnicalPlatform { Code = "PLATFORM", Name = "Plataforma", Status = "Active" };
        var application = new BusinessApplication { Code = "APP", Name = "Aplicación", Status = "Active" };
        db.AddRange(platform, application);
        await db.SaveChangesAsync();
        var connection = new TechnicalConnection
        {
            Code = "CONNECTION",
            Name = "Conexión",
            TechnicalPlatformId = platform.Id,
            Status = "Active"
        };
        db.Add(connection);
        await db.SaveChangesAsync();
        var connector = new Connector
        {
            Code = "CONNECTOR",
            Name = "Conector",
            TechnicalConnectionId = connection.Id,
            Status = "Active"
        };
        db.Add(connector);
        await db.SaveChangesAsync();
        var link = new BusinessApplicationConnector
        {
            BusinessApplicationId = application.Id,
            ConnectorId = connector.Id,
        };
        var role = new TechnicalRole
        {
            BusinessApplicationId = application.Id,
            ConnectorId = connector.Id,
            Code = "ROLE",
            Name = "Rol"
        };
        var permission = new TechnicalPermission
        {
            BusinessApplicationId = application.Id,
            ConnectorId = connector.Id,
            TechnicalAccessResourceId = 1,
            Code = "PERMISSION",
            Name = "Permiso",
            IsDeleted = true
        };
        db.AddRange(link, role, permission);
        await db.SaveChangesAsync();

        var linkParent = TaskFor(
            ModelActionExecutionPolicies.BusinessApplicationConnectorEntityType,
            link.Id,
            ExecutionQueueTypes.TechnicalCatalogLifecycle);
        linkParent.Status = ExecutionQueueStatuses.Completed;
        db.Add(linkParent);
        await db.SaveChangesAsync();
        db.Add(new ExecutionQueueItem
        {
            ParentExecutionQueueItemId = linkParent.Id,
            EntityType = "AccessReconciliation",
            EntityId = link.Id,
            OperationType = ExecutionOperationTypes.Reconcile,
            JobType = ExecutionQueueTypes.AccessModelPersonReconciliation,
            Status = ExecutionQueueStatuses.Running
        });
        db.Add(TaskFor(
            ModelActionExecutionPolicies.TechnicalRoleEntityType,
            role.Id,
            ExecutionQueueTypes.RoleModelApplication,
            ExecutionOperationTypes.UpdateAttributes));
        var permissionTask = TaskFor(
            ModelActionExecutionPolicies.TechnicalPermissionEntityType,
            permission.Id,
            ExecutionQueueTypes.PermissionModelApplication);
        permissionTask.Status = ExecutionQueueStatuses.Failed;
        permissionTask.ErrorMessage = "Fallo de prueba";
        db.Add(permissionTask);
        await db.SaveChangesAsync();

        var service = new BusinessApplicationManagementService(db, null!);
        var connectorState = Assert.IsType<BusinessApplicationGovernedDetailStateDto>(
            await service.GetGovernedDetailStateAsync(application.PublicId, "connectors"));
        var accessModelState = Assert.IsType<BusinessApplicationGovernedDetailStateDto>(
            await service.GetGovernedDetailStateAsync(application.PublicId, "accessmodel"));

        Assert.Equal(application.PublicId, connectorState.BusinessApplicationId);
        Assert.Empty(connectorState.TechnicalRoles);
        Assert.Empty(connectorState.TechnicalPermissions);
        var linkState = Assert.Single(connectorState.ConnectorLinks);
        Assert.Equal(connector.PublicId, linkState.EntityId);
        var linkOperation = Assert.Single(linkState.GovernedOperations);
        Assert.False(linkOperation.IsPending);
        Assert.Equal(1, linkOperation.ChildSummary.Active);
        Assert.Equal("AppliedWithChildren", linkOperation.PresentationState);

        Assert.Empty(accessModelState.ConnectorLinks);
        Assert.Equal(role.PublicId, Assert.Single(accessModelState.TechnicalRoles).EntityId);
        var permissionState = Assert.Single(accessModelState.TechnicalPermissions);
        Assert.Equal(permission.PublicId, permissionState.EntityId);
        Assert.True(permissionState.IsDeleted);
        var failedPermission = Assert.Single(permissionState.GovernedOperations);
        Assert.Equal("RequiresAttention", failedPermission.PresentationState);
        Assert.Equal(ExecutionQueueStatuses.Failed, failedPermission.Status);
        Assert.True(GovernedOperationPresentation.RequiresResolution(failedPermission));

        var connectorResponse = Assert.Single((await service.GetConnectorsAsync(application.PublicId))!);
        Assert.Equal(connector.PublicId, connectorResponse.Id);
        Assert.True(connectorResponse.DeletionPending);
        Assert.Equal(linkParent.PublicId, connectorResponse.DeletionTaskId);
        Assert.Single(connectorResponse.GovernedOperations);
        Assert.DoesNotContain("dato-no-exponer", JsonSerializer.Serialize(connectorState), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TechnicalAccessModelIncludesTheSameGovernedSummary()
    {
        await using var db = CreateDatabase();
        var platform = new TechnicalPlatform { Code = "PLATFORM", Name = "Plataforma", Status = "Active" };
        var application = new BusinessApplication { Code = "APP", Name = "Aplicación", Status = "Active" };
        db.AddRange(platform, application);
        await db.SaveChangesAsync();
        var connection = new TechnicalConnection
        {
            Code = "CONNECTION",
            Name = "Conexión",
            TechnicalPlatformId = platform.Id,
            Status = "Active"
        };
        db.Add(connection);
        await db.SaveChangesAsync();
        var connector = new Connector
        {
            Code = "CONNECTOR",
            Name = "Conector",
            TechnicalConnectionId = connection.Id,
            Status = "Active"
        };
        db.Add(connector);
        await db.SaveChangesAsync();
        var resource = new TechnicalAccessResource
        {
            Code = "RESOURCE",
            TechnicalConnectionId = connection.Id,
            BusinessApplicationId = application.Id
        };
        db.AddRange(
            resource,
            new BusinessApplicationConnector
            {
                BusinessApplicationId = application.Id,
                ConnectorId = connector.Id
            });
        await db.SaveChangesAsync();
        var role = new TechnicalRole
        {
            BusinessApplicationId = application.Id,
            ConnectorId = connector.Id,
            Code = "ROLE",
            Name = "Rol"
        };
        var permission = new TechnicalPermission
        {
            BusinessApplicationId = application.Id,
            ConnectorId = connector.Id,
            TechnicalAccessResourceId = resource.Id,
            Code = "PERMISSION",
            Name = "Permiso"
        };
        db.AddRange(role, permission);
        await db.SaveChangesAsync();
        var roleTask = TaskFor(
            ModelActionExecutionPolicies.TechnicalRoleEntityType,
            role.Id,
            ExecutionQueueTypes.RoleModelApplication,
            ExecutionOperationTypes.UpdateAttributes);
        var permissionTask = TaskFor(
            ModelActionExecutionPolicies.TechnicalPermissionEntityType,
            permission.Id,
            ExecutionQueueTypes.PermissionModelApplication,
            ExecutionOperationTypes.UpdateAttributes);
        db.AddRange(roleTask, permissionTask);
        await db.SaveChangesAsync();

        var service = new TechnicalAccessModelService(
            db,
            new TechnicalAccessCatalogService(db),
            null!,
            null!,
            new EmptyAccessImpactPopulationQuery());
        var model = Assert.IsType<BusinessApplicationTechnicalAccessModel>(
            await service.GetBusinessApplicationModelAsync(application.PublicId));

        var roleModel = Assert.Single(model.TechnicalRoles);
        Assert.Equal(roleTask.PublicId, Assert.Single(roleModel.GovernedOperations).TaskId);
        Assert.Equal(roleTask.PublicId, roleModel.ModelChangeTaskId);
        Assert.Equal(1, roleModel.PendingChanges);
        var permissionModel = Assert.Single(model.TechnicalPermissions);
        Assert.Equal(permissionTask.PublicId, Assert.Single(permissionModel.GovernedOperations).TaskId);
        Assert.Equal(permissionTask.PublicId, permissionModel.ModelChangeTaskId);
        Assert.Equal(1, permissionModel.PendingChanges);
    }

    private static ExecutionQueueItem TaskFor(
        string entityType,
        long entityId,
        string jobType,
        string operationType = ExecutionOperationTypes.Delete) => new()
    {
        EntityType = entityType,
        EntityId = entityId,
        OperationType = operationType,
        JobType = jobType,
        Status = ExecutionQueueStatuses.Paused
    };

    private static SataxisDbContext CreateDatabase()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString(), DatabaseRoot)
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new SataxisDbContext(options);
    }

    private sealed class EmptyAccessImpactPopulationQuery : IAccessImpactPopulationQuery
    {
        public Task<PositionImpactPopulation?> GetForPositionByInternalIdAsync(
            long internalPositionId,
            CancellationToken cancellationToken = default) => Task.FromResult<PositionImpactPopulation?>(null);

        public Task<PositionImpactPopulation?> GetForPositionChangeByInternalIdAsync(
            long internalPositionId,
            CancellationToken cancellationToken = default) => Task.FromResult<PositionImpactPopulation?>(null);

        public Task<AccessEntityImpactPopulation?> GetForOrganizationUnitByInternalIdAsync(
            long internalOrganizationUnitId,
            CancellationToken cancellationToken = default) => Task.FromResult<AccessEntityImpactPopulation?>(null);

        public Task<AccessEntityImpactPopulation?> GetForOrganizationUnitPositionByInternalIdAsync(
            long internalOrganizationUnitPositionId,
            CancellationToken cancellationToken = default) => Task.FromResult<AccessEntityImpactPopulation?>(null);

        public Task<RoleImpactPopulation?> GetForTechnicalRoleByInternalIdAsync(
            long internalTechnicalRoleId,
            CancellationToken cancellationToken = default) => Task.FromResult<RoleImpactPopulation?>(null);

        public Task<IReadOnlyList<long>> GetForTechnicalPermissionCompositionByInternalIdsAsync(
            long internalTechnicalPermissionId,
            IReadOnlyCollection<long> internalTechnicalRoleIds,
            CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<long>>([]);

        public Task<AccessEntityImpactPopulation?> GetForLaborRoleByInternalIdAsync(
            long internalLaborRoleId,
            CancellationToken cancellationToken = default) => Task.FromResult<AccessEntityImpactPopulation?>(null);

        public Task<AccessEntityImpactPopulation?> GetForTechnicalPermissionByInternalIdAsync(
            long internalTechnicalPermissionId,
            CancellationToken cancellationToken = default) => Task.FromResult<AccessEntityImpactPopulation?>(null);

        public Task<AccessEntityImpactPopulation?> GetForBusinessApplicationByInternalIdAsync(
            long internalBusinessApplicationId,
            CancellationToken cancellationToken = default) => Task.FromResult<AccessEntityImpactPopulation?>(null);

        public Task<AccessEntityImpactPopulation?> GetForAgileRoleByInternalIdAsync(
            long internalAgileRoleId,
            CancellationToken cancellationToken = default) => Task.FromResult<AccessEntityImpactPopulation?>(null);

        public Task<AccessEntityImpactPopulation?> GetForAgileStructureByInternalIdAsync(
            string structureType,
            long internalStructureId,
            CancellationToken cancellationToken = default) => Task.FromResult<AccessEntityImpactPopulation?>(null);
    }
}
