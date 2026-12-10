using System.Net;
using System.Data;
using System.Data.Common;
using System.Text.Json.Nodes;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class TechnicalPartialUpdateSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task NewResourcesAreAlwaysSharedAndReusedAcrossApplicationsWithoutDuplicatingTheDestination()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await StartTechnicalHttpAsync(fixture);
        Guid applicationId;
        Guid otherApplicationId;
        Guid connectorId;
        await using (var db = fixture.CreateContext())
        {
            var application = await db.BusinessApplications.SingleAsync();
            var connector = await db.Connectors.SingleAsync();
            var other = new BusinessApplication { Code = "SECOND", Name = "Segunda Aplicación" };
            db.Add(other); await db.SaveChangesAsync();
            db.Add(new BusinessApplicationConnector { BusinessApplicationId = other.Id, ConnectorId = connector.Id });
            await db.SaveChangesAsync();
            applicationId = application.PublicId; otherApplicationId = other.PublicId; connectorId = connector.PublicId;
        }
        TechnicalPermissionModelReadModel shared = null!;
        foreach (var code in new[] { "FIRST_SHARED", "SHARED" })
        {
            await using var db = fixture.CreateContext();
            var model = await Service(db).SaveTechnicalPermissionAsync(null,
                NewSharedResourcePermission(applicationId, connectorId, code));
            Assert.True(model.Resource.Shared);
            var resource = await db.TechnicalAccessResources.AsNoTracking().SingleAsync(x => x.PublicId == model.TechnicalAccessResourceId);
            Assert.Null(resource.BusinessApplicationId);
            var task = await db.ExecutionQueueItems.SingleAsync(x => x.EntityId == model.InternalId && x.EntityType == nameof(TechnicalPermission));
            task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
            var taskId = task.Id;
            await ApplyTechnicalAndVerifyRetryAsync(fixture, false, model.Id, taskId, verifyRollback: true);
            shared = model;
        }
        var roleTask = await ProposeTechnicalPatchAsync(fixture, true, seed.Role, new JsonObject
        {
            ["businessApplicationId"] = applicationId, ["connectorId"] = connectorId,
            ["materializationMode"] = "PlatformEntitlement", ["action"] = "AdGroupMembership", ["defaultTargetScope"] = "RoleOnly",
            ["technicalAccessResourceId"] = shared.TechnicalAccessResourceId, ["resource"] = null,
        });
        await ApplyTechnicalAndVerifyRetryAsync(fixture, true, seed.Role, roleTask, verifyRollback: true);
        await using (var db = fixture.CreateContext())
        {
            var other = await Service(db).SaveTechnicalPermissionAsync(null,
                NewSharedResourcePermission(otherApplicationId, connectorId, "SECOND_USE") with
                { TechnicalAccessResourceId = shared.TechnicalAccessResourceId, Resource = null });
            var task = await db.ExecutionQueueItems.SingleAsync(x => x.EntityId == other.InternalId && x.EntityType == nameof(TechnicalPermission));
            task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
            var taskId = task.Id;
            await ApplyTechnicalAndVerifyRetryAsync(fixture, false, other.Id, taskId, verifyRollback: true);
            Assert.Equal(shared.TechnicalAccessResourceId, other.TechnicalAccessResourceId);
            Assert.True(other.Resource.Shared);
        }
        await using (var verify = fixture.CreateContext())
        {
            Assert.Equal(shared.TechnicalAccessResourceId, (await Service(verify).GetTechnicalRoleAsync(seed.Role))!.TechnicalAccessResourceId);
            Assert.Equal(1, await verify.TechnicalAccessResources.CountAsync(x => x.ExternalReference == "GRUPO_SHARED"));
            var eligible = await Service(verify).GetEligibleResourcesAsync(connectorId, otherApplicationId, "AdGroupMembership");
            Assert.Contains(eligible, x => x.Id == shared.TechnicalAccessResourceId && x.Shared);
            Assert.DoesNotContain(eligible, x => x.ExternalReference == "GRUPO_FICTICIO");
            Assert.Contains(eligible, x => x.ExternalReference == "GRUPO_FIRST_SHARED" && x.Shared);
            var originalEligible = await Service(verify).GetEligibleResourcesAsync(connectorId, applicationId, "AdGroupMembership");
            Assert.Contains(originalEligible, x => x.ExternalReference == "GRUPO_FICTICIO" && !x.Shared);
        }
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Get,
            $"/api/technicalaccessmodels/resources?connectorId={connectorId}&action=AdGroupMembership&businessApplicationId={otherApplicationId}", ""));
        var response = JsonNode.Parse(fixture.LastResponseBody)!.AsArray();
        Assert.Contains(response, value => value!["id"]!.GetValue<Guid>() == shared.TechnicalAccessResourceId && value["shared"]!.GetValue<bool>());
        Assert.DoesNotContain(response, value => value!["externalReference"]!.GetValue<string>() == "GRUPO_FICTICIO");
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PrivateResourceConflictIdentifiesItsApplicationAndReferencesBeforeRegisteringATask()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await StartTechnicalHttpAsync(fixture);
        await using (var db = fixture.CreateContext())
        {
            var resource = await db.TechnicalAccessResources.SingleAsync();
            var owner = new BusinessApplication { Code = "INTRANET", Name = "452-Intranet" };
            db.Add(owner); await db.SaveChangesAsync();
            var privateResource = new TechnicalAccessResource { Code = "GRP", ExternalReference = "GRP",
                ResourceType = TechnicalAccessResourceTypes.ActiveDirectoryGroup, ExternalReferenceType = "SamAccountName",
                BusinessApplicationId = owner.Id, TechnicalConnectionId = resource.TechnicalConnectionId };
            db.Add(privateResource); await db.SaveChangesAsync();
            var connector = await db.Connectors.SingleAsync();
            db.Add(new TechnicalRole { Code = "ROL1", Name = "Rol1", BusinessApplicationId = owner.Id,
                ConnectorId = connector.Id, TechnicalAccessResourceId = privateResource.Id,
                MaterializationMode = "PlatformEntitlement", Action = "AdGroupMembership" });
            await db.SaveChangesAsync();
        }
        JsonObject put;
        await using (var db = fixture.CreateContext()) put = await ReadPutAsync(db, false, seed.Permission);
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Patch, TechnicalRoute(false, seed.Permission),
            Patch(put["rowVersion"]!.GetValue<string>(), new JsonObject
            { ["technicalAccessResourceId"] = null, ["resource"] = NewResourceJson("", "GRP") })));
        var problem = JsonNode.Parse(fixture.LastResponseBody)!;
        var message = (problem["detail"] ?? problem["title"])!.GetValue<string>();
        Assert.Contains("no está compartido", message, StringComparison.Ordinal);
        Assert.Contains("452-Intranet", message, StringComparison.Ordinal);
        Assert.Contains("Rol1", message, StringComparison.Ordinal);
        await using var verify = fixture.CreateContext();
        Assert.Empty(await verify.ExecutionQueueItems.ToListAsync());
        Assert.Equal(put.ToJsonString(), (await ReadPutAsync(verify, false, seed.Permission)).ToJsonString());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task DeletingEitherOwnerKeepsResourcesReferencedByInactiveRolesOrPermissionsInAnotherApplication()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await SeedAsync(fixture);
        foreach (var (firstIsRole, secondIsRole) in new[] { (true, true), (false, false), (true, false), (false, true) })
        {
            var suffix = $"{firstIsRole}_{secondIsRole}";
            long resourceId;
            Guid firstId, secondId;
            await using (var db = fixture.CreateContext())
            {
                var original = await db.BusinessApplications.SingleAsync(x => x.Code == "APP");
                var connector = await db.Connectors.SingleAsync();
                var other = new BusinessApplication { Code = "OTHER_" + suffix, Name = "Otra Aplicación " + suffix };
                db.Add(other); await db.SaveChangesAsync();
                var resource = new TechnicalAccessResource { Code = "SHARED_" + suffix,
                    ExternalReference = "GRUPO_" + suffix, ExternalReferenceType = "SamAccountName",
                    ResourceType = TechnicalAccessResourceTypes.ActiveDirectoryGroup, TechnicalConnectionId = connector.TechnicalConnectionId };
                db.Add(resource); await db.SaveChangesAsync();
                resourceId = resource.Id;
                firstId = await AddInactiveResourceOwnerAsync(db, firstIsRole, original.Id, connector.Id, resourceId, "FIRST_" + suffix);
                secondId = await AddInactiveResourceOwnerAsync(db, secondIsRole, other.Id, connector.Id, resourceId, "SECOND_" + suffix);
            }
            await DeleteResourceOwnerAsync(fixture, firstIsRole, firstId);
            await using (var verify = fixture.CreateContext())
            {
                Assert.False((await verify.TechnicalAccessResources.IgnoreQueryFilters().SingleAsync(x => x.Id == resourceId)).IsDeleted);
                if (secondIsRole) Assert.False((await verify.TechnicalRoles.IgnoreQueryFilters().SingleAsync(x => x.PublicId == secondId)).IsDeleted);
                else Assert.False((await verify.TechnicalPermissions.IgnoreQueryFilters().SingleAsync(x => x.PublicId == secondId)).IsDeleted);
            }
            await DeleteResourceOwnerAsync(fixture, secondIsRole, secondId);
            await using var final = fixture.CreateContext();
            Assert.True((await final.TechnicalAccessResources.IgnoreQueryFilters().SingleAsync(x => x.Id == resourceId)).IsDeleted);
            // La baja conserva también la referencia histórica de ambos accesos.
            if (firstIsRole) Assert.Equal(resourceId, (await final.TechnicalRoles.IgnoreQueryFilters().SingleAsync(x => x.PublicId == firstId)).TechnicalAccessResourceId);
            else Assert.Equal(resourceId, (await final.TechnicalPermissions.IgnoreQueryFilters().SingleAsync(x => x.PublicId == firstId)).TechnicalAccessResourceId);
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SelectingSharedResourceAndDeletingItsLastOwnerConcurrentlyCannotLeaveALiveReferenceToADeletedResource()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        Guid otherApplicationId, connectorId, resourcePublicId;
        long resourceId, permissionId, deleteTaskId;
        await using (var db = fixture.CreateContext())
        {
            var resource = await db.TechnicalAccessResources.SingleAsync();
            resource.BusinessApplicationId = null;
            var other = new BusinessApplication { Code = "CONCURRENT", Name = "Aplicación concurrente" };
            db.Add(other); await db.SaveChangesAsync();
            var connector = await db.Connectors.SingleAsync();
            db.Add(new BusinessApplicationConnector { BusinessApplicationId = other.Id, ConnectorId = connector.Id });
            await db.SaveChangesAsync();
            otherApplicationId = other.PublicId; connectorId = connector.PublicId;
            resourceId = resource.Id; resourcePublicId = resource.PublicId;
            permissionId = await db.TechnicalPermissions.Where(x => x.PublicId == seed.Permission).Select(x => x.Id).SingleAsync();
            Assert.Equal(UseCaseHttpStatus.Created, (await ResourceLifecycle(db).DeleteTechnicalPermissionAsync(seed.Permission)).Status);
            var task = await db.ExecutionQueueItems.SingleAsync();
            task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync(); deleteTaskId = task.Id;
        }
        var selectionGate = new SharedResourceSelectionGate();
        var deleteGate = new SharedResourceDeleteObserver();
        await using var selectionDb = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options).AddInterceptors(selectionGate).Options);
        await using var deleteDb = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options).AddInterceptors(deleteGate).Options);
        var creation = Record.ExceptionAsync(async () => await Service(selectionDb).SaveTechnicalPermissionAsync(null,
            NewSharedResourcePermission(otherApplicationId, connectorId, "CONCURRENT_USE") with
            { TechnicalAccessResourceId = resourcePublicId, Resource = null }));
        Task<UseCaseResponse>? deletion = null;
        try
        {
            var firstCompleted = await Task.WhenAny(selectionGate.Reached.Task, creation);
            if (firstCompleted == creation)
            {
                // La propuesta real puede impedir la selección antes de leer el recurso.
                Assert.IsType<InvalidOperationException>(await creation);
                deletion = ResourceLifecycle(deleteDb).ApplyDeleteTechnicalPermissionByInternalIdAsync(permissionId, deleteTaskId);
            }
            else
            {
                await selectionGate.Reached.Task.WaitAsync(TimeSpan.FromSeconds(20));
                deletion = ResourceLifecycle(deleteDb).ApplyDeleteTechnicalPermissionByInternalIdAsync(permissionId, deleteTaskId);
                await deleteGate.Reached.Task.WaitAsync(TimeSpan.FromSeconds(20));
                // Si la selección alcanza la frontera SQL, la baja debe esperar su lectura serializable.
                await using var observer = fixture.CreateContext();
                await observer.Database.OpenConnectionAsync();
                await using var command = observer.Database.GetDbConnection().CreateCommand();
                command.CommandText = "SELECT COUNT(*) FROM sys.dm_exec_requests WHERE session_id = @writer AND blocking_session_id = @reader AND wait_type LIKE 'LCK%';";
                command.Parameters.Add(new SqlParameter("@writer", deleteGate.SessionId));
                command.Parameters.Add(new SqlParameter("@reader", selectionGate.SessionId));
                var blocked = false;
                for (var attempt = 0; attempt < 100 && !blocked; attempt++)
                {
                    blocked = Convert.ToInt32(await command.ExecuteScalarAsync()) > 0;
                    if (!blocked) await Task.Delay(25);
                }
                Assert.True(blocked, "La baja debe esperar el bloqueo de lectura del recurso dentro de la selección serializable.");
            }
        }
        finally { selectionGate.Release.TrySetResult(); }
        var creationError = await creation.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.NotNull(deletion);
        Assert.Equal(UseCaseHttpStatus.Ok, (await deletion.WaitAsync(TimeSpan.FromSeconds(30))).Status);
        if (creationError is not null)
        {
            Assert.IsType<InvalidOperationException>(creationError);
            Assert.Contains("recurso", creationError.Message, StringComparison.OrdinalIgnoreCase);
        }
        await using var verify = fixture.CreateContext();
        var persistedResource = await verify.TechnicalAccessResources.IgnoreQueryFilters().SingleAsync(x => x.Id == resourceId);
        var newOwner = await verify.TechnicalPermissions.SingleOrDefaultAsync(x => x.Code == "CONCURRENT_USE");
        Assert.Equal(creationError is null, newOwner is not null);
        if (newOwner is not null) { Assert.False(persistedResource.IsDeleted); Assert.Equal(resourceId, newOwner.TechnicalAccessResourceId); }
        else Assert.True(persistedResource.IsDeleted);
        Assert.True((await verify.TechnicalPermissions.IgnoreQueryFilters().SingleAsync(x => x.Id == permissionId)).IsDeleted);
    }

    private sealed class SharedResourceSelectionGate : DbCommandInterceptor
    {
        public TaskCompletionSource Reached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int SessionId { get; private set; }
        private int _intercepted;
        public override async ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command, CommandExecutedEventData eventData,
            DbDataReader result, CancellationToken cancellationToken = default)
        {
            if (command.Transaction?.IsolationLevel == IsolationLevel.Serializable
                && command.CommandText.Contains("TechnicalAccessResource", StringComparison.Ordinal)
                && Interlocked.Exchange(ref _intercepted, 1) == 0)
            {
                SessionId = ((SqlConnection)command.Connection!).ServerProcessId;
                Reached.TrySetResult();
                await Release.Task.WaitAsync(TimeSpan.FromSeconds(20), cancellationToken);
            }
            return result;
        }
    }

    private sealed class SharedResourceDeleteObserver : DbCommandInterceptor
    {
        public TaskCompletionSource Reached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int SessionId { get; private set; }
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("UPDATE", StringComparison.Ordinal)
                && command.CommandText.Contains("TechnicalAccessResource", StringComparison.Ordinal))
            { SessionId = ((SqlConnection)command.Connection!).ServerProcessId; Reached.TrySetResult(); }
            return ValueTask.FromResult(result);
        }
    }

    private static async Task<Guid> AddInactiveResourceOwnerAsync(SataxisDbContext db, bool role, long applicationId, long connectorId, long resourceId, string code)
    {
        if (role)
        {
            var owner = new TechnicalRole { Code = code, Name = code, BusinessApplicationId = applicationId,
                ConnectorId = connectorId, TechnicalAccessResourceId = resourceId, Status = "Inactive",
                MaterializationMode = "PlatformEntitlement", Action = "AdGroupMembership", DefaultTargetScope = "RoleOnly" };
            db.Add(owner); await db.SaveChangesAsync(); return owner.PublicId;
        }
        var permission = new TechnicalPermission { Code = code, Name = code, BusinessApplicationId = applicationId,
            ConnectorId = connectorId, TechnicalAccessResourceId = resourceId, Status = "Inactive", Action = "AdGroupMembership" };
        db.Add(permission); await db.SaveChangesAsync(); return permission.PublicId;
    }

    private static TechnicalCatalogLifecycleService ResourceLifecycle(SataxisDbContext db)
        => new(db, PartialUpdateSqlFixture.Audit(db),
            new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser()), new AccessImpactPopulationQuery(db));

    private static async Task DeleteResourceOwnerAsync(PartialUpdateSqlFixture fixture, bool role, Guid id)
    {
        await using var db = fixture.CreateContext();
        var service = ResourceLifecycle(db);
        var response = role ? await service.DeleteTechnicalRoleAsync(id) : await service.DeleteTechnicalPermissionAsync(id);
        Assert.Equal(UseCaseHttpStatus.Created, response.Status);
        var ownerId = role ? await db.TechnicalRoles.Where(x => x.PublicId == id).Select(x => x.Id).SingleAsync()
            : await db.TechnicalPermissions.Where(x => x.PublicId == id).Select(x => x.Id).SingleAsync();
        var type = role ? nameof(TechnicalRole) : nameof(TechnicalPermission);
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == type && x.EntityId == ownerId);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        response = role ? await service.ApplyDeleteTechnicalRoleByInternalIdAsync(ownerId, task.Id)
            : await service.ApplyDeleteTechnicalPermissionByInternalIdAsync(ownerId, task.Id);
        Assert.Equal(UseCaseHttpStatus.Ok, response.Status);
    }

    private static SaveTechnicalPermissionModelRequest NewSharedResourcePermission(Guid applicationId, Guid connectorId, string code)
        => new(code, "Permiso " + code, applicationId, connectorId, null,
            new PutTechnicalPermissionResourceRequest { Code = "", ResourceType = TechnicalAccessResourceTypes.ActiveDirectoryGroup,
                ExternalReference = "GRUPO_" + code, ExternalReferenceType = "SamAccountName", ExternalScope = null, ResourcePath = null },
            "AdGroupMembership", "", "Medium", "Active", Operations: new[] { "Query", "Grant", "Revoke", "Verify", "Rollback" }
                .Select(type => new TechnicalPermissionOperationModel(null, type, "InheritConnector", null, null, null, null, "Active")).ToArray());
}
