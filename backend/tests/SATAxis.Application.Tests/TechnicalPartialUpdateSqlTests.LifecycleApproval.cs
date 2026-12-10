using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class TechnicalPartialUpdateSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(nameof(TechnicalPlatform), false), InlineData(nameof(TechnicalPlatform), true)]
    [InlineData(nameof(BusinessApplication), false), InlineData(nameof(BusinessApplication), true)]
    [InlineData(nameof(BusinessApplicationConnector), false), InlineData(nameof(BusinessApplicationConnector), true)]
    [InlineData(nameof(TechnicalConnection), false), InlineData(nameof(TechnicalConnection), true)]
    [InlineData(nameof(Connector), false), InlineData(nameof(Connector), true)]
    [InlineData(nameof(TechnicalRole), false), InlineData(nameof(TechnicalRole), true)]
    [InlineData(nameof(TechnicalPermission), false), InlineData(nameof(TechnicalPermission), true)]
    public async Task TechnicalCatalogDeletionNotifiesItsApproverAndOnlyRetiresAnApprovedProposal(string entity, bool approve)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver) = await SeedGovernanceActorsAsync(db);
        var seed = await SeedDeletionTargetAsync(db, entity);
        db.Add(TechnicalPolicy(entity, ExecutionOperationTypes.Delete, approver)); await db.SaveChangesAsync();
        var service = new TechnicalCatalogLifecycleService(db, PartialUpdateSqlFixture.Audit(db),
            new AccessChangeTaskApplicationService(db, new GovernanceActor(requester)), new AccessImpactPopulationQuery(db));
        var requested = entity switch
        {
            nameof(TechnicalPlatform) => await service.DeleteTechnicalPlatformAsync(seed.PublicId,
                operationReason: "Retirar la Plataforma Técnica"),
            nameof(BusinessApplication) => await service.DeleteBusinessApplicationAsync(seed.PublicId,
                operationReason: "Retirar la Aplicación"),
            nameof(BusinessApplicationConnector) => await service.DeleteBusinessApplicationConnectorAsync(seed.Application, seed.Connector,
                operationReason: "Retirar el vínculo Aplicación-Conector"),
            nameof(TechnicalConnection) => await service.DeleteTechnicalConnectionAsync(seed.PublicId,
                operationReason: "Retirar la Conexión Técnica"),
            nameof(Connector) => await service.DeleteConnectorAsync(seed.PublicId,
                operationReason: "Retirar el Conector"),
            nameof(TechnicalRole) => await service.DeleteTechnicalRoleAsync(seed.PublicId,
                operationReason: "Retirar el Rol Técnico"),
            nameof(TechnicalPermission) => await service.DeleteTechnicalPermissionAsync(seed.PublicId,
                operationReason: "Retirar el Permiso Técnico"),
            _ => throw new ArgumentOutOfRangeException(nameof(entity))
        };
        Assert.Equal(UseCaseHttpStatus.Created, requested.Status);
        var task = await db.ExecutionQueueItems.SingleAsync();
        Assert.Equal(entity, task.EntityType); Assert.Equal(ExecutionOperationTypes.Delete, task.OperationType);
        using (var payload = JsonDocument.Parse(task.PayloadJson))
        {
            Assert.Equal(entity switch
            {
                nameof(TechnicalPlatform) => "Retirar la Plataforma Técnica",
                nameof(BusinessApplication) => "Retirar la Aplicación",
                nameof(BusinessApplicationConnector) => "Retirar el vínculo Aplicación-Conector",
                nameof(TechnicalConnection) => "Retirar la Conexión Técnica",
                nameof(Connector) => "Retirar el Conector",
                nameof(TechnicalRole) => "Retirar el Rol Técnico",
                _ => "Retirar el Permiso Técnico"
            }, payload.RootElement.GetProperty("reason").GetString());
        }
        Assert.Equal(ExecutionQueueStatuses.Paused, task.Status);
        var flow = await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == task.PublicId && x.IsCurrent);
        await CatalogCommandApprovalSqlAssertions.VerifyNoticeAsync(db, approver.Id, task.PublicId, flow.PublicId);
        await using (var pending = fixture.CreateContext()) Assert.False(await DeletionTargetIsDeletedAsync(pending, entity, seed.Id));
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => ApplyDeletionAsync(service, entity, seed.Id, task.Id));
        db.ChangeTracker.Clear(); task = await db.ExecutionQueueItems.SingleAsync();
        task.Status = ExecutionQueueStatuses.Paused; await db.SaveChangesAsync();
        var decisions = new AccessChangeTaskApplicationService(db, new GovernanceActor(approver));
        Assert.Equal(UseCaseHttpStatus.Ok, (approve ? await decisions.ApproveAsync(task.PublicId)
            : await decisions.RejectAsync(task.PublicId, new("Conservar el registro"))).Status);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        if (approve) Assert.Equal(UseCaseHttpStatus.Ok, (await ApplyDeletionAsync(service, entity, seed.Id, task.Id)).Status);
        else await Assert.ThrowsAsync<InvalidOperationException>(() => ApplyDeletionAsync(service, entity, seed.Id, task.Id));
        await using var verify = fixture.CreateContext();
        Assert.Equal(approve, await DeletionTargetIsDeletedAsync(verify, entity, seed.Id));
        var snapshot = await verify.AccessChangeEntitySnapshots.SingleAsync();
        Assert.Equal(approve, snapshot.AppliedAt.HasValue);
        Assert.Equal(approve ? 1 : 0, await verify.AuditLogs.CountAsync(x => x.Action == "Delete" && x.TargetEntityType == entity));
        if (entity == nameof(TechnicalPermission))
            Assert.Equal(approve, (await verify.TechnicalAccessResources.IgnoreQueryFilters().SingleAsync()).IsDeleted);
        if (entity == nameof(BusinessApplicationConnector))
        {
            Assert.False((await verify.BusinessApplications.SingleAsync()).IsDeleted);
            Assert.False((await verify.Connectors.SingleAsync()).IsDeleted);
        }
        if (approve)
        {
            Assert.Equal(UseCaseHttpStatus.Ok, (await ApplyDeletionAsync(service, entity, seed.Id, task.Id)).Status);
            Assert.Equal(snapshot.AppliedAt, (await verify.AccessChangeEntitySnapshots.AsNoTracking().SingleAsync()).AppliedAt);
            Assert.Equal(1, await verify.AuditLogs.CountAsync(x => x.Action == "Delete" && x.TargetEntityType == entity));
        }
    }

    private static Task<UseCaseResponse> ApplyDeletionAsync(TechnicalCatalogLifecycleService service, string entity, long id, long taskId) => entity switch
    {
        nameof(TechnicalPlatform) => service.ApplyDeleteTechnicalPlatformByInternalIdAsync(id, taskId),
        nameof(BusinessApplication) => service.ApplyDeleteBusinessApplicationByInternalIdAsync(id, taskId),
        nameof(BusinessApplicationConnector) => service.ApplyDeleteBusinessApplicationConnectorByInternalIdAsync(id, taskId),
        nameof(TechnicalConnection) => service.ApplyDeleteTechnicalConnectionByInternalIdAsync(id, taskId),
        nameof(Connector) => service.ApplyDeleteConnectorByInternalIdAsync(id, taskId),
        nameof(TechnicalRole) => service.ApplyDeleteTechnicalRoleByInternalIdAsync(id, taskId),
        nameof(TechnicalPermission) => service.ApplyDeleteTechnicalPermissionByInternalIdAsync(id, taskId),
        _ => throw new ArgumentOutOfRangeException(nameof(entity))
    };

    private static Task<bool> DeletionTargetIsDeletedAsync(SataxisDbContext db, string entity, long id) => entity switch
    {
        nameof(TechnicalPlatform) => db.TechnicalPlatforms.IgnoreQueryFilters().Where(x => x.Id == id).Select(x => x.IsDeleted).SingleAsync(),
        nameof(BusinessApplication) => db.BusinessApplications.IgnoreQueryFilters().Where(x => x.Id == id).Select(x => x.IsDeleted).SingleAsync(),
        nameof(BusinessApplicationConnector) => db.BusinessApplicationConnectors.IgnoreQueryFilters().Where(x => x.Id == id).Select(x => x.IsDeleted).SingleAsync(),
        nameof(TechnicalConnection) => db.TechnicalConnections.IgnoreQueryFilters().Where(x => x.Id == id).Select(x => x.IsDeleted).SingleAsync(),
        nameof(Connector) => db.Connectors.IgnoreQueryFilters().Where(x => x.Id == id).Select(x => x.IsDeleted).SingleAsync(),
        nameof(TechnicalRole) => db.TechnicalRoles.IgnoreQueryFilters().Where(x => x.Id == id).Select(x => x.IsDeleted).SingleAsync(),
        nameof(TechnicalPermission) => db.TechnicalPermissions.IgnoreQueryFilters().Where(x => x.Id == id).Select(x => x.IsDeleted).SingleAsync(),
        _ => throw new ArgumentOutOfRangeException(nameof(entity))
    };

    private static async Task<(long Id, Guid PublicId, Guid Application, Guid Connector)> SeedDeletionTargetAsync(SataxisDbContext db, string entity)
    {
        db.Add(new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" });
        if (entity == nameof(TechnicalRole))
        {
            var role = new TechnicalRole { Code = "RETIRAR", Name = "Rol sin dependencias" };
            db.Add(role); await db.SaveChangesAsync(); return (role.Id, role.PublicId, Guid.Empty, Guid.Empty);
        }
        var platform = new TechnicalPlatform { Code = "RETIRAR", Name = "Plataforma de prueba" };
        var application = new BusinessApplication { Code = "RETIRAR", Name = "Aplicación de prueba" };
        db.AddRange(platform, application); await db.SaveChangesAsync();
        if (entity == nameof(TechnicalPlatform)) return (platform.Id, platform.PublicId, application.PublicId, Guid.Empty);
        if (entity == nameof(BusinessApplication)) return (application.Id, application.PublicId, application.PublicId, Guid.Empty);
        var connection = new TechnicalConnection { Code = "RETIRAR", Name = "Conexión ficticia", TechnicalPlatformId = platform.Id };
        db.Add(connection); await db.SaveChangesAsync();
        if (entity == nameof(TechnicalConnection)) return (connection.Id, connection.PublicId, application.PublicId, Guid.Empty);
        var connector = new Connector { Code = "RETIRAR", Name = "Conector ficticio", TechnicalConnectionId = connection.Id };
        db.Add(connector); await db.SaveChangesAsync();
        if (entity == nameof(Connector)) return (connector.Id, connector.PublicId, application.PublicId, connector.PublicId);
        var link = new BusinessApplicationConnector { BusinessApplicationId = application.Id, ConnectorId = connector.Id };
        db.Add(link); await db.SaveChangesAsync();
        if (entity == nameof(BusinessApplicationConnector)) return (link.Id, connector.PublicId, application.PublicId, connector.PublicId);
        var resource = new TechnicalAccessResource { Code = "RETIRAR", ResourceType = TechnicalAccessResourceTypes.ActiveDirectoryGroup,
            ExternalReference = "GRUPO_FICTICIO", ExternalReferenceType = "SamAccountName", TechnicalConnectionId = connection.Id };
        db.Add(resource); await db.SaveChangesAsync();
        var permission = new TechnicalPermission { Code = "RETIRAR", Name = "Permiso sin dependencias", BusinessApplicationId = application.Id,
            ConnectorId = connector.Id, TechnicalAccessResourceId = resource.Id, Action = "AdGroupMembership" };
        db.Add(permission); await db.SaveChangesAsync();
        return (permission.Id, permission.PublicId, application.PublicId, connector.PublicId);
    }
}
