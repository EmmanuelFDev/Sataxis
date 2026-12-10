using System.Net;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.LaborRoles;
using SATAxis.Application.Operations;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Services;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Application.Tests;

public sealed partial class TechnicalPartialUpdateSqlTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PolicySelectorsIntersectDeclaredAccessScopeBeforePaging()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var permission = await db.TechnicalPermissions.SingleAsync();
        permission.Criticality = "Critical";
        var logicalRole = await db.TechnicalRoles.SingleAsync();
        var physicalRole = new TechnicalRole
        {
            Code = "PHYSICAL", Name = "Rol físico", Criticality = "High",
            MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement,
            DefaultTargetScope = TechnicalRoleOperationTargetScopes.RoleOnly,
            BusinessApplicationId = permission.BusinessApplicationId,
            ConnectorId = permission.ConnectorId,
            Action = permission.Action,
            TechnicalAccessResourceId = permission.TechnicalAccessResourceId,
        };
        db.AddRange(physicalRole, new TechnicalRolePermission { TechnicalRoleId = logicalRole.Id, TechnicalPermissionId = permission.Id });
        await db.SaveChangesAsync();
        var applicationId = (await db.BusinessApplications.SingleAsync()).PublicId;
        var connectorId = (await db.Connectors.SingleAsync()).PublicId;
        var connectorType = (await db.TechnicalConnections.SingleAsync()).Type;
        var catalog = new TechnicalAccessCatalogService(db);

        foreach (var (platform, application, connector, type) in new (Guid?, Guid?, Guid?, string?)[]
        {
            (seed.Platform, null, null, null),
            (null, applicationId, null, null),
            (null, null, connectorId, null),
            (null, null, null, connectorType),
            (seed.Platform, applicationId, connectorId, connectorType),
        })
        {
            var scope = new TechnicalAccessCatalogScope(platform, type, "High", MatchDeclaredRoleScope: true);
            var roles = await catalog.SearchTechnicalRolesAsync(null, application, connector, 1, 10, scope: scope);
            var permissions = await catalog.SearchTechnicalPermissionsAsync(null, application, connector, 1, 10,
                technicalAction: permission.Action, scope: scope);
            Assert.Equal(1, roles.Total);
            Assert.Equal(physicalRole.PublicId, Assert.Single(roles.Items).Id);
            Assert.Equal(1, permissions.Total);
            Assert.Equal(permission.PublicId, Assert.Single(permissions.Items).Id);
        }

        var wrongPlatform = new TechnicalAccessCatalogScope(Guid.NewGuid(), connectorType, "High", MatchDeclaredRoleScope: true);
        Assert.Empty((await catalog.SearchTechnicalRolesAsync(null, applicationId, connectorId, 1, 10, scope: wrongPlatform)).Items);
        Assert.Empty((await catalog.SearchTechnicalPermissionsAsync(null, applicationId, connectorId, 1, 10, scope: wrongPlatform)).Items);
        var critical = new TechnicalAccessCatalogScope(seed.Platform, connectorType, "Critical", MatchDeclaredRoleScope: true);
        Assert.Empty((await catalog.SearchTechnicalRolesAsync(null, applicationId, connectorId, 1, 10, scope: critical)).Items);
        Assert.Empty((await catalog.SearchTechnicalPermissionsAsync(null, applicationId, connectorId, 1, 10,
            technicalAction: "Acción incompatible", scope: critical)).Items);
        Assert.Equal(new[] { permission.Action }, await new AccessGovernancePolicyService(db)
            .SearchTechnicalActionsAsync(seed.Platform, applicationId, connectorType, connectorId, minimumCriticality: "Critical"));
        Assert.Contains((await catalog.SearchTechnicalRolesAsync(null, applicationId, connectorId, 1, 10)).Items,
            item => item.Id == logicalRole.PublicId);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task MixedTechnicalHttpSaveRegistersBothOperationsAndAppliesThemAtomically()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await fixture.StartAsync(provider => new TechnicalAccessModelsController(Service(provider.GetRequiredService<SataxisDbContext>())));
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        foreach (var role in new[] { true, false })
        {
            var id = role ? seed.Role : seed.Permission;
            JsonObject original;
            await using (var db = fixture.CreateContext()) original = await ReadPutAsync(db, role, id);
            var version = original["rowVersion"]!.GetValue<string>();
            var changes = new JsonObject { ["name"] = "Cambio conjunto", ["status"] = "Inactive" };
            Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Patch,
                $"/api/technicalaccessmodels/technical{(role ? "roles" : "permissions")}/{id}", Patch(version, changes, "Prueba conjunta")));
            await using var apply = fixture.CreateContext();
            var task = await apply.ExecutionQueueItems.SingleAsync(x => x.EntityType == (role ? "TechnicalRole" : "TechnicalPermission"));
            var requirements = ModelChangeApprovalRequirements.Read(task.PayloadJson);
            Assert.Equal(new[] { "Deactivate", "UpdateAttributes" }, requirements.Select(x => x.OperationType).Order());
            Assert.Equal(original["name"]!.GetValue<string>(), (await ReadPutAsync(apply, role, id))["name"]!.GetValue<string>());
            Assert.Equal(version, (await ReadPutAsync(apply, role, id))["rowVersion"]!.GetValue<string>());
            task.Status = ExecutionQueueStatuses.Running;
            await apply.SaveChangesAsync();
            await Assert.ThrowsAsync<InvalidOperationException>(() => Service(apply, new FailingAudit()).ApplyProposedModelByInternalTaskIdAsync(task.Id));
            apply.ChangeTracker.Clear();
            Assert.Equal(version, (await ReadPutAsync(apply, role, id))["rowVersion"]!.GetValue<string>());
            Assert.Equal("Active", (await ReadPutAsync(apply, role, id))["status"]!.GetValue<string>());
            await Service(apply).ApplyProposedModelByInternalTaskIdAsync(task.Id);
            apply.ChangeTracker.Clear();
            var actual = await ReadPutAsync(apply, role, id);
            Assert.Equal("Cambio conjunto", actual["name"]!.GetValue<string>());
            Assert.Equal("Inactive", actual["status"]!.GetValue<string>());
            var appliedVersion = actual["rowVersion"]!.GetValue<string>();
            await Service(apply).ApplyProposedModelByInternalTaskIdAsync(task.Id);
            Assert.Equal(appliedVersion, (await ReadPutAsync(apply, role, id))["rowVersion"]!.GetValue<string>());
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AdministrationCatalogIncludesInactiveTechnicalAccessWithoutChangingSelectorDefault()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var role = await db.TechnicalRoles.SingleAsync();
        var permission = await db.TechnicalPermissions.SingleAsync();
        role.Status = "Inactive";
        role.MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement;
        role.DefaultTargetScope = TechnicalRoleOperationTargetScopes.RoleOnly;
        role.BusinessApplicationId = permission.BusinessApplicationId;
        role.ConnectorId = permission.ConnectorId;
        role.Action = "AdGroupMembership";
        role.TechnicalAccessResourceId = permission.TechnicalAccessResourceId;
        permission.Status = "Inactive";
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var catalog = new TechnicalAccessCatalogService(db);
        var activeRoles = await catalog.SearchTechnicalRolesAsync(null, null, null, 1, 20);
        var adminRoles = await catalog.SearchTechnicalRolesAsync(null, null, null, 1, 20, includeInactive: true);
        var activePermissions = await catalog.SearchTechnicalPermissionsAsync(null, null, null, 1, 20);
        var adminPermissions = await catalog.SearchTechnicalPermissionsAsync(null, null, null, 1, 20, includeInactive: true);

        Assert.Empty(activeRoles.Items);
        Assert.Equal(role.PublicId, Assert.Single(adminRoles.Items).Id);
        Assert.Empty(activePermissions.Items);
        Assert.Equal(permission.PublicId, Assert.Single(adminPermissions.Items).Id);

        var application = await db.BusinessApplications.SingleAsync();
        var connector = await db.Connectors.SingleAsync();
        var platform = await db.TechnicalPlatforms.SingleAsync();
        var connection = await db.TechnicalConnections.SingleAsync();
        application.Status = "Inactive";
        connector.Status = "Inactive";
        platform.Status = "Inactive";
        connection.Status = "Inactive";
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        Assert.Equal(role.PublicId, Assert.Single((await catalog.SearchTechnicalRolesAsync(null, null, null, 1, 20,
            includeInactive: true)).Items).Id);
        Assert.Equal(permission.PublicId, Assert.Single((await catalog.SearchTechnicalPermissionsAsync(null, null, null, 1, 20,
            includeInactive: true)).Items).Id);
        Assert.Empty((await catalog.SearchTechnicalRolesAsync(null, null, null, 1, 20)).Items);
        Assert.Empty((await catalog.SearchTechnicalPermissionsAsync(null, null, null, 1, 20)).Items);
        Assert.Equal(role.PublicId, Assert.Single(await catalog.GetTechnicalRolesByInternalIdsAsync([role.Id])).Id);
        Assert.Equal(permission.PublicId, Assert.Single(await catalog.GetTechnicalPermissionsByInternalIdsAsync([permission.Id])).Id);
        Assert.Empty(await catalog.GetTechnicalRolesByPublicIdsAsync([role.PublicId]));
        Assert.Empty(await catalog.GetTechnicalPermissionsByPublicIdsAsync([permission.PublicId]));
        Assert.Equal(role.PublicId, Assert.Single(await catalog.GetTechnicalRolesByPublicIdsAsync([role.PublicId], includeInactive: true)).Id);
        Assert.Equal(permission.PublicId, Assert.Single(await catalog.GetTechnicalPermissionsByPublicIdsAsync([permission.PublicId], includeInactive: true)).Id);

        Assert.Equal("Inactive", (await db.TechnicalPlatforms.AsNoTracking().SingleAsync()).Status);
        var applications = await new BusinessApplicationManagementService(db, PartialUpdateSqlFixture.Audit(db))
            .ListAsync(new PagedRequest(1, 20));
        Assert.Equal("Inactive", Assert.Single(applications.Items).Status);
        var accessModel = await new TechnicalAccessModelService(db, catalog, null!, null!,
            new AccessImpactPopulationQuery(db)).GetBusinessApplicationModelAsync(application.PublicId);
        Assert.Equal("Inactive", Assert.Single(accessModel!.TechnicalRoles).Status);
        Assert.Equal("Inactive", Assert.Single(accessModel.TechnicalPermissions).Status);
        var connectorList = JsonSerializer.Serialize(await new ConnectorConsoleApplicationService(
            db, null!, null!, PartialUpdateSqlFixture.Audit(db)).GetOperationalListAsync(1, 20), Json);
        var connectionList = JsonSerializer.Serialize(await new TechnicalConnectionConsoleApplicationService(
            db, null!, PartialUpdateSqlFixture.Audit(db)).GetOperationalListAsync(1, 20), Json);
        Assert.Contains(connector.PublicId.ToString(), connectorList, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(connection.PublicId.ToString(), connectionList, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Inactive", connectorList, StringComparison.Ordinal);
        Assert.Contains("Inactive", connectionList, StringComparison.Ordinal);
        var applicationService = new BusinessApplicationManagementService(db, PartialUpdateSqlFixture.Audit(db));
        Assert.Equal(connector.PublicId, Assert.Single((await applicationService.GetConnectorsAsync(application.PublicId))!).ConnectorId);
        Assert.Empty(await applicationService.GetAllConnectorsAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task RoleAndPermissionHttpContractsAreStrictMinimalVersionedAndGoverned()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using (var db = fixture.CreateContext())
            Assert.Equal(seed.Platform, (await Service(db).GetTechnicalPermissionAsync(seed.Permission))!.TechnicalPlatformId);
        await fixture.StartAsync(provider => new TechnicalAccessModelsController(Service(provider.GetRequiredService<SataxisDbContext>())));
        foreach (var role in new[] { true, false })
        {
            var id = role ? seed.Role : seed.Permission;
            var route = $"/api/technicalaccessmodels/technical{(role ? "roles" : "permissions")}/{id}";
            JsonObject put;
            await using (var db = fixture.CreateContext()) put = await ReadPutAsync(db, role, id);
            var version = put["rowVersion"]!.GetValue<string>();
            var noop = Patch(version, new() { ["name"] = put["name"]!.DeepClone() }, "Sólo justificación");
            fixture.SetRole(null);
            Assert.Equal(HttpStatusCode.Unauthorized, await fixture.SendAsync(HttpMethod.Patch, route, noop));
            fixture.SetRole(SysRoleCodes.ConnectorOperator);
            Assert.Equal(HttpStatusCode.Forbidden, await fixture.SendAsync(HttpMethod.Patch, route, noop));
            fixture.SetRole(SysRoleCodes.SuperAdministrator);
            foreach (var changes in new JsonObject[] {
                new() { ["impactedPeople"] = 0 }, new() { ["rowVersion"] = version }, new(),
                new() { ["name"] = null }, new() { ["connectorId"] = Guid.Empty }, new() { ["reason"] = "No editable" },
                new() { ["operations"] = new JsonArray(new JsonObject { ["effectiveExecutionMode"] = "Automatic" }) },
                new() { ["operations"] = new JsonArray((JsonNode?)null) }
            }) Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Patch, route, Patch(version, changes)));
            if (put["operations"] is JsonArray { Count: > 0 } operations)
            {
                var operation = operations[0]!;
                Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Patch, route,
                    Patch(version, new() { ["operations"] = new JsonArray(operation.DeepClone(), operation.DeepClone()) })));
            }
            Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Patch, route, "{\"changes\":{\"name\":\"X\"}}"));
            Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Patch, route,
                $"{{\"rowVersion\":\"{version}\",\"changes\":{{\"name\":\"X\",\"NAME\":\"Y\"}}}}"));
            var invalid = put.DeepClone().AsObject(); invalid.Remove("code");
            Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Put, route, invalid.ToJsonString()));
            invalid = put.DeepClone().AsObject(); invalid["internalId"] = 1;
            Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Put, route, invalid.ToJsonString()));
            Assert.Equal(HttpStatusCode.NotFound, await fixture.SendAsync(HttpMethod.Patch, route.Replace(id.ToString(), Guid.NewGuid().ToString()), noop));
            Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Put, route, put.ToJsonString()));
            Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Patch, route, noop));
            await using (var db = fixture.CreateContext())
            {
                Assert.Equal(version, (await ReadPutAsync(db, role, id))["rowVersion"]!.GetValue<string>());
                Assert.False(await db.ExecutionQueueItems.AnyAsync(x => x.EntityType == (role ? "TechnicalRole" : "TechnicalPermission")));
                var request = role ? (object)(PutTechnicalRoleRequest.From((await Service(db).GetTechnicalRoleAsync(id))!).ToSaveRequest() with { RowVersion = null })
                    : PutTechnicalPermissionRequest.From((await Service(db).GetTechnicalPermissionAsync(id))!).ToSaveRequest() with { RowVersion = null };
                await Assert.ThrowsAsync<ValidationException>(async () => {
                    if (role) await Service(db).SaveTechnicalRoleAsync(id, (SaveTechnicalRoleModelRequest)request);
                    else await Service(db).SaveTechnicalPermissionAsync(id, (SaveTechnicalPermissionModelRequest)request);
                });
            }
            var change = new JsonObject { ["name"] = role ? "Rol editado" : "Permiso editado", ["description"] = "" };
            Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Patch, route, Patch(version, change, "Prueba parcial")));
            long taskId;
            await using (var db = fixture.CreateContext())
            {
                Assert.Equal(version, (await ReadPutAsync(db, role, id))["rowVersion"]!.GetValue<string>());
                var task = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == (role ? "TechnicalRole" : "TechnicalPermission"));
                taskId = task.Id;
                using var payload = JsonDocument.Parse(task.PayloadJson);
                Assert.Equal(version, payload.RootElement.GetProperty("baseRowVersion").GetString());
                var intent = payload.RootElement.GetProperty("updateIntent");
                Assert.Equal(new[] { "description", "name" }, intent.GetProperty("RequestedProperties").EnumerateArray().Select(x => x.GetString()).Order());
                Assert.Equal(new[] { "description", "name" }, intent.GetProperty("ChangedProperties").EnumerateArray().Select(x => x.GetString()).Order());
                Assert.Equal("Prueba parcial", payload.RootElement.GetProperty("reason").GetString());
                task.Status = ExecutionQueueStatuses.Running;
                await db.SaveChangesAsync();
            }
            await using (var db = fixture.CreateContext())
                await Assert.ThrowsAsync<InvalidOperationException>(() => Service(db, new FailingAudit()).ApplyProposedModelByInternalTaskIdAsync(taskId));
            await GovernedModelIntentSqlAssertions.RejectAlteredTaskAsync(fixture, taskId,
                (db, _) => Service(db).ApplyProposedModelByInternalTaskIdAsync(taskId),
                async db => Convert.FromBase64String((await ReadPutAsync(db, role, id))["rowVersion"]!.GetValue<string>()),
                hasModelDefinition: true);
            await AssertTechnicalProposalIntegrityAsync(fixture, taskId, role, id);
            int auditBeforeFinalFailure;
            string resultBeforeFinalFailure;
            await using (var db = fixture.CreateContext())
            {
                auditBeforeFinalFailure = await db.AuditLogs.CountAsync();
                resultBeforeFinalFailure = (await db.ExecutionQueueItems.SingleAsync(x => x.Id == taskId)).ResultJson;
                await Assert.ThrowsAsync<InvalidOperationException>(() => Service(db,
                    new FailingProposalApplicationAudit(PartialUpdateSqlFixture.Audit(db))).ApplyProposedModelByInternalTaskIdAsync(taskId));
            }
            await using (var db = fixture.CreateContext())
            {
                Assert.Equal(auditBeforeFinalFailure, await db.AuditLogs.CountAsync());
                Assert.Equal(resultBeforeFinalFailure, (await db.ExecutionQueueItems.SingleAsync(x => x.Id == taskId)).ResultJson);
                Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == taskId)).AppliedAt);
                Assert.Equal(version, (await ReadPutAsync(db, role, id))["rowVersion"]!.GetValue<string>());
                await Service(db).ApplyProposedModelByInternalTaskIdAsync(taskId);
            }
            await using (var db = fixture.CreateContext())
            {
                var applied = await ReadPutAsync(db, role, id);
                Assert.Equal(change["name"]!.GetValue<string>(), applied["name"]!.GetValue<string>());
                Assert.Equal("", applied["description"]!.GetValue<string>());
                Assert.NotEqual(version, applied["rowVersion"]!.GetValue<string>());
                var auditCount = await db.AuditLogs.CountAsync();
                var appliedAt = (await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == taskId)).AppliedAt;
                var payload = JsonNode.Parse((await db.ExecutionQueueItems.SingleAsync(x => x.Id == taskId)).PayloadJson)!;
                var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == taskId);
                var audit = await db.AuditLogs.SingleAsync(x => x.Action == "ApplyTechnicalModelProposal" && x.TargetEntityType == (role ? "TechnicalRole" : "TechnicalPermission"));
                var modelAudit = await db.AuditLogs.SingleAsync(x => x.Action == (role ? "UpdateTechnicalRoleModel" : "UpdateTechnicalPermissionModel"));
                Assert.Equal("Prueba parcial", modelAudit.Justification);
                using (var reasonContext = JsonDocument.Parse(modelAudit.OperationReasonContextJson))
                    Assert.Equal((await db.ExecutionQueueItems.SingleAsync(x => x.Id == taskId)).PublicId.ToString(),
                        reasonContext.RootElement.GetProperty("originTaskId").GetString());
                var values = JsonNode.Parse(audit.NewValuesJson)!;
                Assert.Equal(version, values["BaseRowVersion"]!.GetValue<string>());
                Assert.True(JsonNode.DeepEquals(payload["updateIntent"], values["Intent"]));
                Assert.True(JsonNode.DeepEquals(JsonNode.Parse(snapshot.BeforeJson), JsonNode.Parse(audit.OldValuesJson)));
                Assert.True(JsonNode.DeepEquals(JsonNode.Parse(snapshot.AfterJson), values["Profile"]));
                // Un reintento confirmado no vuelve a imponer la ficha de la propuesta anterior.
                if (role) (await db.TechnicalRoles.SingleAsync(x => x.PublicId == id)).Name = "Edición posterior de Rol";
                else (await db.TechnicalPermissions.SingleAsync(x => x.PublicId == id)).Name = "Edición posterior de Permiso";
                await db.SaveChangesAsync();
                db.ChangeTracker.Clear();
                applied = await ReadPutAsync(db, role, id);
                var result = (await db.ExecutionQueueItems.SingleAsync(x => x.Id == taskId)).ResultJson;
                await Service(db).ApplyProposedModelByInternalTaskIdAsync(taskId);
                db.ChangeTracker.Clear();
                Assert.Equal(applied.ToJsonString(), (await ReadPutAsync(db, role, id)).ToJsonString());
                Assert.Equal(auditCount, await db.AuditLogs.CountAsync());
                Assert.Equal(appliedAt, (await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == taskId)).AppliedAt);
                Assert.Equal(result, (await db.ExecutionQueueItems.SingleAsync(x => x.Id == taskId)).ResultJson);
            }
            await GovernedModelIntentSqlAssertions.RejectAlteredTaskAsync(fixture, taskId,
                (db, _) => Service(db).ApplyProposedModelByInternalTaskIdAsync(taskId),
                async db => Convert.FromBase64String((await ReadPutAsync(db, role, id))["rowVersion"]!.GetValue<string>()),
                hasModelDefinition: true, alreadyApplied: true);
            await AssertTechnicalProposalIntegrityAsync(fixture, taskId, role, id, alreadyApplied: true);
            await using (var db = fixture.CreateContext())
            {
                (await db.ExecutionQueueItems.SingleAsync(x => x.Id == taskId)).Status = ExecutionQueueStatuses.Completed;
                await db.SaveChangesAsync();
            }
            Assert.Equal(HttpStatusCode.Conflict, await fixture.SendAsync(HttpMethod.Patch, route, Patch(version, change)));
            Assert.Equal(HttpStatusCode.Conflict, await fixture.SendAsync(HttpMethod.Put, route, put.ToJsonString()));
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task LinksOperationsAndResourcesInvalidateTheOriginalEditorsAndProposals()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var service = Service(db);
        var role = (await service.GetTechnicalRoleAsync(seed.Role))!;
        var permission = (await service.GetTechnicalPermissionAsync(seed.Permission))!;
        db.Add(new TechnicalRolePermission { TechnicalRoleId = role.InternalId, TechnicalPermissionId = permission.InternalId });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        Assert.NotEqual(role.RowVersion, (await service.GetTechnicalRoleAsync(seed.Role))!.RowVersion);
        Assert.NotEqual(permission.RowVersion, (await service.GetTechnicalPermissionAsync(seed.Permission))!.RowVersion);
        await Assert.ThrowsAsync<ResourceVersionConflictException>(() => service.SaveTechnicalRoleAsync(seed.Role,
            PutTechnicalRoleRequest.From(role).ToSaveRequest() with { Name = "Obsoleto" }));
        await Assert.ThrowsAsync<ResourceVersionConflictException>(() => service.SaveTechnicalPermissionAsync(seed.Permission,
            PutTechnicalPermissionRequest.From(permission).ToSaveRequest() with { Name = "Obsoleto" }));
        role = (await service.GetTechnicalRoleAsync(seed.Role))!;
        permission = (await service.GetTechnicalPermissionAsync(seed.Permission))!;
        var proposal = await service.SaveTechnicalRoleAsync(seed.Role, PutTechnicalRoleRequest.From(role).ToSaveRequest() with { Name = "Propuesto" });
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == proposal.ModelChangeTaskId);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        var link = await db.TechnicalRolePermissions.SingleAsync();
        await db.HardDeleteAsync<TechnicalRolePermission>([link.Id]);
        db.ChangeTracker.Clear();
        Assert.NotEqual(role.RowVersion, (await service.GetTechnicalRoleAsync(seed.Role))!.RowVersion);
        Assert.NotEqual(permission.RowVersion, (await service.GetTechnicalPermissionAsync(seed.Permission))!.RowVersion);
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => service.ApplyProposedModelByInternalTaskIdAsync(task.Id));
        db.ChangeTracker.Clear();
        Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        permission = (await service.GetTechnicalPermissionAsync(seed.Permission))!;
        var operation = await db.TechnicalPermissionOperations.FirstAsync(value => value.OperationType == "Grant");
        operation.ExecutionMode = "Unavailable";
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        Assert.NotEqual(permission.RowVersion, (await service.GetTechnicalPermissionAsync(seed.Permission))!.RowVersion);
        permission = (await service.GetTechnicalPermissionAsync(seed.Permission))!;
        await db.HardDeleteAsync<TechnicalPermissionOperation>([operation.Id]); db.ChangeTracker.Clear();
        Assert.NotEqual(permission.RowVersion, (await service.GetTechnicalPermissionAsync(seed.Permission))!.RowVersion);
        permission = (await service.GetTechnicalPermissionAsync(seed.Permission))!;
        (await db.TechnicalAccessResources.SingleAsync()).ResourcePath = "Cambio externo al editor";
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        Assert.NotEqual(permission.RowVersion, (await service.GetTechnicalPermissionAsync(seed.Permission))!.RowVersion);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task MissingWorkerVersionAndFailedProposalAuditCannotApplyOrLeavePartialChanges()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        foreach (var role in new[] { true, false })
        {
            var id = role ? seed.Role : seed.Permission;
            await using (var db = fixture.CreateContext())
            {
                if (role)
                {
                    var request = PutTechnicalRoleRequest.From((await Service(db).GetTechnicalRoleAsync(id))!).ToSaveRequest() with { Name = "Fallido" };
                    await Assert.ThrowsAsync<InvalidOperationException>(() => Service(db, new FailingAudit()).SaveTechnicalRoleAsync(id, request));
                }
                else
                {
                    var request = PutTechnicalPermissionRequest.From((await Service(db).GetTechnicalPermissionAsync(id))!).ToSaveRequest() with { Name = "Fallido" };
                    await Assert.ThrowsAsync<InvalidOperationException>(() => Service(db, new FailingAudit()).SaveTechnicalPermissionAsync(id, request));
                }
            }
            await using (var db = fixture.CreateContext())
            {
                Assert.False(await db.ExecutionQueueItems.AnyAsync(x => x.EntityType == (role ? "TechnicalRole" : "TechnicalPermission")));
                if (role) await Service(db).SaveTechnicalRoleAsync(id, PutTechnicalRoleRequest.From((await Service(db).GetTechnicalRoleAsync(id))!).ToSaveRequest() with { Name = "Propuesto" });
                else await Service(db).SaveTechnicalPermissionAsync(id, PutTechnicalPermissionRequest.From((await Service(db).GetTechnicalPermissionAsync(id))!).ToSaveRequest() with { Name = "Propuesto" });
                var task = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == (role ? "TechnicalRole" : "TechnicalPermission"));
                task.Status = ExecutionQueueStatuses.Running;
                var payload = JsonNode.Parse(task.PayloadJson)!.AsObject(); payload.Remove("baseRowVersion"); task.PayloadJson = payload.ToJsonString();
                await db.SaveChangesAsync();
                await Assert.ThrowsAsync<InvalidOperationException>(() => Service(db).ApplyProposedModelByInternalTaskIdAsync(task.Id));
            }
            await using (var db = fixture.CreateContext())
            {
                Assert.NotEqual("Propuesto", (await ReadPutAsync(db, role, id))["name"]!.GetValue<string>());
                Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync(x => x.EntityType == (role ? "TechnicalRole" : "TechnicalPermission"))).AppliedAt);
            }
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CatalogPutPostAliasesAndPatchUseTheSameSpecificContract()
    {
        foreach (var role in new[] { true, false })
        {
            await using var fixture = new PartialUpdateSqlFixture();
            await fixture.InitializeAsync();
            var seed = await SeedAsync(fixture);
            if (role) await fixture.StartAsync(provider =>
            {
                var db = provider.GetRequiredService<SataxisDbContext>();
                var audit = PartialUpdateSqlFixture.Audit(db);
                var tasks = new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser());
                var population = new AccessImpactPopulationQuery(db);
                return new TechnicalRolesController(new CrudService<TechnicalRole>(db, audit), null!, tasks, population,
                    new TechnicalAccessCatalogService(db), Service(db), new TechnicalCatalogLifecycleService(db, audit, tasks, population),
                    new AccessCatalogPublicBoundaryService(db));
            });
            else await fixture.StartAsync(provider =>
            {
                var db = provider.GetRequiredService<SataxisDbContext>();
                var audit = PartialUpdateSqlFixture.Audit(db);
                var tasks = new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser());
                var population = new AccessImpactPopulationQuery(db);
                return new TechnicalPermissionsController(new CrudService<TechnicalPermission>(db, audit), null!, tasks, population,
                    new TechnicalAccessCatalogService(db), Service(db), new TechnicalCatalogLifecycleService(db, audit, tasks, population),
                    new AccessCatalogPublicBoundaryService(db));
            });
            fixture.SetRole(SysRoleCodes.SuperAdministrator);
            var id = role ? seed.Role : seed.Permission;
            var route = $"/api/technical{(role ? "roles" : "permissions")}/{id}";
            JsonObject put;
            await using (var db = fixture.CreateContext()) put = await ReadPutAsync(db, role, id);
            var version = put["rowVersion"]!.GetValue<string>();
            var missingVersion = put.DeepClone().AsObject(); missingVersion.Remove("rowVersion");
            Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Post, route + "/update", missingVersion.ToJsonString()));
            Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Put, route, missingVersion.ToJsonString()));
            Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Post, route + "/update", put.ToJsonString()));
            Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Put, route, put.ToJsonString()));
            Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Patch, route,
                Patch(version, new() { ["name"] = "Alias protegido" })));
            await using (var db = fixture.CreateContext())
            {
                var task = await db.ExecutionQueueItems.SingleAsync();
                task.Status = ExecutionQueueStatuses.Running;
                await db.SaveChangesAsync();
                await Service(db).ApplyProposedModelByInternalTaskIdAsync(task.Id);
                task.Status = ExecutionQueueStatuses.Completed;
                await db.SaveChangesAsync();
            }
            Assert.Equal(HttpStatusCode.Conflict, await fixture.SendAsync(HttpMethod.Post, route + "/update", put.ToJsonString()));
            Assert.Equal(HttpStatusCode.Conflict, await fixture.SendAsync(HttpMethod.Patch, route, Patch(version, new() { ["name"] = "Viejo" })));
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ClearingPhysicalRoleOperationsOnlyProposesWhenOverridesActuallyChange()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var role = await db.TechnicalRoles.SingleAsync();
        role.Action = "AdGroupMembership"; role.MaterializationMode = "PlatformEntitlement"; role.DefaultTargetScope = "RoleOnly";
        var permission = await db.TechnicalPermissions.SingleAsync();
        role.BusinessApplicationId = permission.BusinessApplicationId;
        role.ConnectorId = permission.ConnectorId;
        role.TechnicalAccessResourceId = (await db.TechnicalAccessResources.SingleAsync()).Id;
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var service = Service(db);
        var before = (await service.GetTechnicalRoleAsync(seed.Role))!;
        Assert.Equal(5, before.Operations!.Count);
        var noOverrides = PutTechnicalRoleRequest.From(before).ToSaveRequest() with { Operations = [] };
        var unchanged = await service.SaveTechnicalRoleAsync(seed.Role, noOverrides);
        Assert.Null(unchanged.ModelChangeTaskId);
        Assert.Equal(before.RowVersion, unchanged.RowVersion);
        Assert.False(await db.ExecutionQueueItems.AnyAsync());
        db.Add(new TechnicalRoleOperation { TechnicalRoleId = role.Id, OperationType = "Grant", ConfigurationSource = "Override", ExecutionMode = "Automatic" });
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        before = (await service.GetTechnicalRoleAsync(seed.Role))!;
        var proposed = await service.SaveTechnicalRoleAsync(seed.Role, PutTechnicalRoleRequest.From(before).ToSaveRequest() with { Operations = [] });
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == proposed.ModelChangeTaskId);
        using var payload = JsonDocument.Parse(task.PayloadJson);
        Assert.Equal(new[] { "operations" }, payload.RootElement.GetProperty("updateIntent").GetProperty("ChangedProperties")
            .EnumerateArray().Select(value => value.GetString()));
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await service.ApplyProposedModelByInternalTaskIdAsync(task.Id); db.ChangeTracker.Clear();
        Assert.All((await service.GetTechnicalRoleAsync(seed.Role))!.Operations!, operation => Assert.Equal("Inherited", operation.ConfigurationSource));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task InitialSqlSchemaRejectsRetiredRoleOperationMode()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await SeedAsync(fixture);
        await using (var db = fixture.CreateContext())
        {
            var roleId = await db.TechnicalRoles.Select(role => role.Id).SingleAsync();
            db.Add(new TechnicalRoleOperation
            {
                TechnicalRoleId = roleId, OperationType = "Grant", ConfigurationSource = "Override", ExecutionMode = "TaskOnly"
            });
            var error = await Assert.ThrowsAnyAsync<Exception>(() => db.SaveChangesAsync());
            var sql = Assert.IsType<Microsoft.Data.SqlClient.SqlException>(error.GetBaseException());
            Assert.Equal(547, sql.Number);
            Assert.Contains("CK_TechnicalRoleOperation_ExecutionMode", sql.Message);
        }
        await using (var verify = fixture.CreateContext())
        {
            Assert.Empty(await verify.TechnicalRoleOperations.ToListAsync());
            var roleId = await verify.TechnicalRoles.Select(role => role.Id).SingleAsync();
            verify.Add(new TechnicalRoleOperation
            {
                TechnicalRoleId = roleId, OperationType = "Grant", ConfigurationSource = "Override", ExecutionMode = "Automatic"
            });
            await verify.SaveChangesAsync();
        }
        await using var persisted = fixture.CreateContext();
        Assert.Equal("Automatic", (await persisted.TechnicalRoleOperations.SingleAsync()).ExecutionMode);
    }

    private static async Task<JsonObject> ReadPutAsync(SataxisDbContext db, bool role, Guid id) => role
        ? JsonSerializer.SerializeToNode(PutTechnicalRoleRequest.From((await Service(db).GetTechnicalRoleAsync(id))!), Json)!.AsObject()
        : JsonSerializer.SerializeToNode(PutTechnicalPermissionRequest.From((await Service(db).GetTechnicalPermissionAsync(id))!), Json)!.AsObject();
    private static string Patch(string version, JsonObject changes, string? operationReason = null) =>
        new JsonObject { ["rowVersion"] = version, ["changes"] = changes.DeepClone(), ["operationReason"] = operationReason }.ToJsonString();
    private static TechnicalAccessModelService Service(SataxisDbContext db, IAuditWriter? audit = null) =>
        new(db, new TechnicalAccessCatalogService(db), audit ?? PartialUpdateSqlFixture.Audit(db),
            new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser()), new AccessImpactPopulationQuery(db));

    private static async Task<(Guid Role, Guid Permission, Guid Platform)> SeedAsync(PartialUpdateSqlFixture fixture)
    {
        await using var db = fixture.CreateContext();
        db.Add(new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" });
        var platform = new TechnicalPlatform { Code = "PLAT", Name = "Plataforma" };
        var application = new BusinessApplication { Code = "APP", Name = "Aplicación" };
        db.AddRange(platform, application); await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = "CONN", Name = "Conexión", TechnicalPlatformId = platform.Id, Type = TechnicalConnectionTypes.ActiveDirectoryLdap };
        db.Add(connection); await db.SaveChangesAsync();
        var connector = new Connector { Code = "CONNECTOR", Name = "Conector", TechnicalConnectionId = connection.Id };
        db.Add(connector); await db.SaveChangesAsync();
        var resource = new TechnicalAccessResource { Code = "RESOURCE", ResourceType = TechnicalAccessResourceTypes.ActiveDirectoryGroup,
            ExternalReference = "GRUPO_FICTICIO", ExternalReferenceType = "SamAccountName", BusinessApplicationId = application.Id, TechnicalConnectionId = connection.Id};
        db.AddRange(resource, new BusinessApplicationConnector { BusinessApplicationId = application.Id, ConnectorId = connector.Id });
        await db.SaveChangesAsync();
        var role = new TechnicalRole { Code = "ROLE", Name = "Rol", Description = "Descripción" };
        var permission = new TechnicalPermission { Code = "PERM", Name = "Permiso", Description = "Descripción", BusinessApplicationId = application.Id, ConnectorId = connector.Id,
            TechnicalAccessResourceId = resource.Id, Action = "AdGroupMembership" };
        db.AddRange(role, permission); await db.SaveChangesAsync();
        foreach (var operation in new[] { "Query", "Grant", "Revoke", "Verify", "Rollback" })
            db.Add(new TechnicalPermissionOperation { TechnicalPermissionId = permission.Id, OperationType = operation, ExecutionMode = "InheritConnector" });
        await db.SaveChangesAsync();
        return (role.PublicId, permission.PublicId, platform.PublicId);
    }

    private sealed class FailingAudit : IAuditWriter
    {
        public Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId, object? oldValues = null,
            object? newValues = null, string result = "Success", string justification = "", CancellationToken cancellationToken = default,
            string? module = null, string? category = null, string? severity = null, string? eventType = null, string? message = null,
            string? errorCode = null, string? source = null, Guid? sysUserPublicIdOverride = null, string? usernameOverride = null)
            => throw new InvalidOperationException("Fallo de auditoría simulado.");
    }
}
