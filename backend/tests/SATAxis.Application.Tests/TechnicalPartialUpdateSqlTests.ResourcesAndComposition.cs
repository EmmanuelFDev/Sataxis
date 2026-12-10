using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Application.Operations;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class TechnicalPartialUpdateSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task RoleCompositionIsImplicitAndRejectsAnExplicitRelationKind()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        Guid childId;
        await using (var db = fixture.CreateContext())
        {
            var child = new TechnicalRole { Code = "IMPLICIT_CHILD", Name = "Rol incluido" };
            db.Add(child);
            await db.SaveChangesAsync();
            childId = child.PublicId;
        }
        await StartTechnicalHttpAsync(fixture);
        JsonObject original;
        int originalJobs;
        await using (var db = fixture.CreateContext())
        {
            original = await ReadPutAsync(db, true, seed.Role);
            originalJobs = await db.ExecutionQueueItems.CountAsync();
        }
        foreach (var kind in new[] { "Contains", "InheritsFrom" })
        {
            var invalid = original.DeepClone().AsObject();
            invalid["roleRelations"] = new JsonArray(new JsonObject
                { ["contributingTechnicalRoleId"] = childId, ["relationKind"] = kind });
            Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Put,
                $"/api/technicalaccessmodels/technicalroles/{seed.Role:D}", invalid.ToJsonString()));
            await using var db = fixture.CreateContext();
            Assert.Equal(original.ToJsonString(), (await ReadPutAsync(db, true, seed.Role)).ToJsonString());
            Assert.Equal(originalJobs, await db.ExecutionQueueItems.CountAsync());
        }
        var taskId = await ProposeTechnicalPatchAsync(fixture, true, seed.Role, new JsonObject
        {
            ["roleRelations"] = new JsonArray(new JsonObject { ["contributingTechnicalRoleId"] = childId })
        });
        await ApplyTechnicalAndVerifyRetryAsync(fixture, true, seed.Role, taskId, verifyRollback: true);
        await using (var db = fixture.CreateContext())
        {
            var relation = Assert.Single((await ReadPutAsync(db, true, seed.Role))["roleRelations"]!.AsArray())!.AsObject();
            Assert.Equal(childId, relation["contributingTechnicalRoleId"]!.GetValue<Guid>());
            Assert.False(relation.ContainsKey("relationKind"));
            var snapshot = await db.AccessChangeEntitySnapshots.AsNoTracking()
                .SingleAsync(x => x.ExecutionQueueItemId == taskId);
            Assert.DoesNotContain("RelationKind", snapshot.AfterJson, StringComparison.OrdinalIgnoreCase);
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task TechnicalReadsFailClosedWhenResourceDisagreesWithConnectorOrApplication()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        long originalConnectionId;
        long originalApplicationId;
        long resourceId;
        await using (var setup = fixture.CreateContext())
        {
            var role = await setup.TechnicalRoles.SingleAsync();
            var permission = await setup.TechnicalPermissions.SingleAsync();
            var resource = await setup.TechnicalAccessResources.SingleAsync();
            originalConnectionId = resource.TechnicalConnectionId;
            originalApplicationId = permission.BusinessApplicationId;
            resourceId = resource.Id;
            role.BusinessApplicationId = permission.BusinessApplicationId;
            role.ConnectorId = permission.ConnectorId;
            role.Action = "AdGroupMembership"; role.MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement;
            role.DefaultTargetScope = TechnicalRoleOperationTargetScopes.RoleOnly;
            role.TechnicalAccessResourceId = resource.Id;
            var originalConnection = await setup.TechnicalConnections.SingleAsync(x => x.Id == originalConnectionId);
            var otherConnection = new TechnicalConnection { Code = "OTHER", Name = "Otra Conexión", TechnicalPlatformId = originalConnection.TechnicalPlatformId, Status = "Active" };
            setup.Add(otherConnection);
            await setup.SaveChangesAsync();
            resource.TechnicalConnectionId = otherConnection.Id;
            await setup.SaveChangesAsync();
        }
        await using (var verify = fixture.CreateContext())
        {
            var roleError = await Assert.ThrowsAsync<InvalidOperationException>(() => Service(verify).GetTechnicalRoleAsync(seed.Role));
            Assert.Contains("Conexión Técnica resuelta por el Conector", roleError.Message, StringComparison.Ordinal);
            var permissionError = await Assert.ThrowsAsync<InvalidOperationException>(() => Service(verify).GetTechnicalPermissionAsync(seed.Permission));
            Assert.Contains("Conexión Técnica resuelta por el Conector", permissionError.Message, StringComparison.Ordinal);
        }
        await using (var setup = fixture.CreateContext())
        {
            var resource = await setup.TechnicalAccessResources.SingleAsync(x => x.Id == resourceId);
            resource.TechnicalConnectionId = originalConnectionId;
            var otherApplication = new BusinessApplication { Code = "OTHER", Name = "Otra Aplicación", Status = "Active" };
            setup.Add(otherApplication);
            await setup.SaveChangesAsync();
            Assert.NotEqual(originalApplicationId, otherApplication.Id);
            resource.BusinessApplicationId = otherApplication.Id;
            await setup.SaveChangesAsync();
        }
        await using (var verify = fixture.CreateContext())
        {
            var roleError = await Assert.ThrowsAsync<InvalidOperationException>(() => Service(verify).GetTechnicalRoleAsync(seed.Role));
            Assert.Contains("Aplicación del acceso", roleError.Message, StringComparison.Ordinal);
            var permissionError = await Assert.ThrowsAsync<InvalidOperationException>(() => Service(verify).GetTechnicalPermissionAsync(seed.Permission));
            Assert.Contains("Aplicación del acceso", permissionError.Message, StringComparison.Ordinal);
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task RoleMaterializationCanSelectOrCreateItsOwnResourceAndReturnToLogicalWithoutTouchingOtherAccess()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await StartTechnicalHttpAsync(fixture);
        Guid originalResource;
        Guid applicationId;
        Guid connectorId;
        string permissionBefore;
        await using (var db = fixture.CreateContext())
        {
            originalResource = (await db.TechnicalAccessResources.SingleAsync()).PublicId;
            permissionBefore = (await ReadPutAsync(db, false, seed.Permission)).ToJsonString();
            var permission = (await Service(db).GetTechnicalPermissionAsync(seed.Permission))!;
            applicationId = permission.BusinessApplicationId;
            connectorId = permission.ConnectorId;
        }
        foreach (var create in new[] { false, true })
        {
            var changes = new JsonObject { ["action"] = "AdGroupMembership", ["materializationMode"] = "PlatformEntitlement", ["defaultTargetScope"] = "RoleOnly",
                ["businessApplicationId"] = applicationId, ["connectorId"] = connectorId,
                ["technicalAccessResourceId"] = create ? null : JsonValue.Create(originalResource),
                ["resource"] = create ? NewResourceJson("ROLE_NEW", "GRUPO_NUEVO_ROL") : null };
            if (!create) changes.Remove("resource");
            var taskId = await ProposeTechnicalPatchAsync(fixture, true, seed.Role, changes);
            await ApplyTechnicalAndVerifyRetryAsync(fixture, true, seed.Role, taskId, verifyRollback: true);
            Guid physicalResource;
            await using (var db = fixture.CreateContext())
            {
                var model = (await Service(db).GetTechnicalRoleAsync(seed.Role))!;
                Assert.Equal("PlatformEntitlement", model.MaterializationMode);
                Assert.Equal("RoleOnly", model.DefaultTargetScope);
                physicalResource = model.TechnicalAccessResourceId!.Value;
                Assert.Equal(!create, physicalResource == originalResource);
                Assert.Equal(create ? "GRUPO_NUEVO_ROL" : "GRUPO_FICTICIO", model.Resource!.ExternalReference);
                Assert.Equal(permissionBefore, (await ReadPutAsync(db, false, seed.Permission)).ToJsonString());
            }
            taskId = await ProposeTechnicalPatchAsync(fixture, true, seed.Role, new JsonObject
            {
                ["action"] = "", ["accessRight"] = "", ["materializationMode"] = "LogicalContainer", ["defaultTargetScope"] = "ContentsOnly",
                ["businessApplicationId"] = null, ["connectorId"] = null,
                ["technicalAccessResourceId"] = null, ["resource"] = null, ["operations"] = new JsonArray()
            });
            await ApplyTechnicalAndVerifyRetryAsync(fixture, true, seed.Role, taskId, verifyRollback: true);
            await using (var db = fixture.CreateContext())
            {
                var model = (await Service(db).GetTechnicalRoleAsync(seed.Role))!;
                Assert.Equal("LogicalContainer", model.MaterializationMode);
                Assert.Equal("ContentsOnly", model.DefaultTargetScope);
                Assert.Null(model.TechnicalAccessResourceId);
                Assert.Null(model.Resource);
                Assert.Null(model.BusinessApplicationId);
                Assert.Null(model.ConnectorId);
                Assert.Null(model.TechnicalPlatformId);
                Assert.Empty(model.Operations!);
                Assert.False((await db.TechnicalAccessResources.IgnoreQueryFilters().SingleAsync(x => x.PublicId == physicalResource)).IsDeleted);
                Assert.Equal(permissionBefore, (await ReadPutAsync(db, false, seed.Permission)).ToJsonString());
            }
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ResourceSelectionRejectsInvalidResourcesAndRechecksLatePhysicalEvidence()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        Guid target;
        Guid foreign;
        Guid retired;
        await using (var db = fixture.CreateContext())
        {
            var role = await db.TechnicalRoles.SingleAsync();
            var original = await db.TechnicalAccessResources.SingleAsync();
            var permission = await db.TechnicalPermissions.SingleAsync();
            role.BusinessApplicationId = permission.BusinessApplicationId;
            role.ConnectorId = permission.ConnectorId;
            role.Action = "AdGroupMembership"; role.MaterializationMode = "PlatformEntitlement"; role.DefaultTargetScope = "RoleOnly";
            role.TechnicalAccessResourceId = original.Id;
            var otherApp = new BusinessApplication { Code = "FOREIGN", Name = "Aplicación ajena" };
            db.Add(otherApp); await db.SaveChangesAsync();
            var resources = new[]
            {
                Resource("SELECTED", permission.BusinessApplicationId),
                Resource("FOREIGN_RESOURCE", otherApp.Id),
                Resource("RETIRED", permission.BusinessApplicationId)
            };
            db.AddRange(resources); await db.SaveChangesAsync();
            target = resources[0].PublicId; foreign = resources[1].PublicId; retired = resources[2].PublicId;
            db.Remove(resources[2]); await db.SaveChangesAsync();

            TechnicalAccessResource Resource(string code, long applicationId) => new()
            {
                Code = code, ResourceType = TechnicalAccessResourceTypes.ActiveDirectoryGroup,
                BusinessApplicationId = applicationId, TechnicalConnectionId = original.TechnicalConnectionId,
                ExternalReference = "GRUPO_" + code, ExternalReferenceType = "SamAccountName"
            };
        }
        await StartTechnicalHttpAsync(fixture);
        foreach (var role in new[] { true, false })
        {
            var id = role ? seed.Role : seed.Permission;
            JsonObject put;
            await using (var db = fixture.CreateContext()) put = await ReadPutAsync(db, role, id);
            var version = put["rowVersion"]!.GetValue<string>();
            foreach (var resourceId in new[] { foreign, retired, Guid.NewGuid() })
                Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Patch, TechnicalRoute(role, id),
                    Patch(version, new JsonObject { ["technicalAccessResourceId"] = resourceId, ["resource"] = null })));
            // No se elige silenciosamente entre dos referencias incompatibles.
            Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Patch, TechnicalRoute(role, id),
                Patch(version, new JsonObject { ["technicalAccessResourceId"] = target })));
            var invalidDefinition = put["resource"]!.DeepClone();
            invalidDefinition["externalReference"] = "OTRA_IDENTIDAD";
            Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Patch, TechnicalRoute(role, id),
                Patch(version, new JsonObject { ["resource"] = invalidDefinition })));
            await using var unchanged = fixture.CreateContext();
            Assert.Equal(put.ToJsonString(), (await ReadPutAsync(unchanged, role, id)).ToJsonString());
            Assert.Empty(await unchanged.ExecutionQueueItems.ToListAsync());
            Assert.Empty(await unchanged.AuditLogs.ToListAsync());
        }

        var taskId = await ProposeTechnicalPatchAsync(fixture, true, seed.Role,
            new JsonObject { ["technicalAccessResourceId"] = target, ["resource"] = null });
        string state;
        await using (var db = fixture.CreateContext())
        {
            var account = new Account { Username = "evidencia-tardia", TechnicalPlatformId = await db.TechnicalPlatforms.Select(x => x.Id).SingleAsync() };
            db.Add(account); await db.SaveChangesAsync();
            db.Add(new AccountTechnicalRoleAssignment { AccountId = account.Id, TechnicalRoleId = (await db.TechnicalRoles.SingleAsync()).Id,
                LastObservedAt = DateTimeOffset.UtcNow, ObservedState = TechnicalAccessAssignmentStates.Present });
            await db.SaveChangesAsync();
            state = await TechnicalStateAsync(db, true, seed.Role, taskId);
        }
        await using (var db = fixture.CreateContext())
            await Assert.ThrowsAsync<InvalidOperationException>(() => Service(db).ApplyProposedModelByInternalTaskIdAsync(taskId));
        await using (var db = fixture.CreateContext())
        {
            Assert.Equal(state, await TechnicalStateAsync(db, true, seed.Role, taskId));
            Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == taskId)).AppliedAt);
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task RoleOwnsPermissionCompositionAndKeepsOnlyChangedTargetsInTheCheckpoint()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        Guid child;
        long personId;
        long permissionId;
        await using (var db = fixture.CreateContext())
        {
            var root = await db.TechnicalRoles.SingleAsync();
            var childRole = new TechnicalRole { Code = "CHILD", Name = "Rol incluido", BusinessApplicationId = root.BusinessApplicationId, ConnectorId = root.ConnectorId };
            var labor = new LaborRole { Code = "SOURCE", Name = "Origen laboral" };
            var person = new Person { EmployeeNumber = "COMPOSITION", FirstName = "Persona", LastName = "Alcanzada" };
            db.AddRange(childRole, labor, person); await db.SaveChangesAsync();
            child = childRole.PublicId; personId = person.Id;
            permissionId = (await db.TechnicalPermissions.SingleAsync()).Id;
            db.Add(new LaborRoleTechnicalRoleRequirement { LaborRoleId = labor.Id, TechnicalRoleId = root.Id });
            db.Add(new PersonAdditionalLaborRoleAssignment { PersonId = person.Id, LaborRoleId = labor.Id, ValidFrom = DateTimeOffset.UtcNow.AddDays(-1) });
            await db.SaveChangesAsync();
        }
        await StartTechnicalHttpAsync(fixture);
        var taskId = await ProposeTechnicalPatchAsync(fixture, true, seed.Role, new JsonObject
        {
            ["technicalPermissionIds"] = new JsonArray(JsonValue.Create(seed.Permission)),
            ["roleRelations"] = new JsonArray(new JsonObject { ["contributingTechnicalRoleId"] = child })
        });
        await ApplyTechnicalAndVerifyRetryAsync(fixture, true, seed.Role, taskId, verifyRollback: true);
        await using (var db = fixture.CreateContext())
        {
            var rolePut = await ReadPutAsync(db, true, seed.Role);
            Assert.Single(rolePut["technicalPermissionIds"]!.AsArray());
            var relation = Assert.Single(rolePut["roleRelations"]!.AsArray())!.AsObject();
            Assert.Equal(child, relation["contributingTechnicalRoleId"]!.GetValue<Guid>());
            Assert.False(relation.ContainsKey("relationKind"));
            var checkpoint = PolicyAccessReconciliationCheckpoint.Read((await new ExecutionQueueService(db).GetByInternalIdAsync(taskId))!.ResultJson)!;
            Assert.Equal(new[] { personId }, checkpoint.PersonScopes.Keys);
            var scope = checkpoint.PersonScopes[personId];
            Assert.Equal(new[] { permissionId }, scope.TechnicalPermissionIds);
            Assert.Equal(new[] { permissionId }, scope.GrantTechnicalPermissionIds);
            Assert.Empty(scope.RemovedTechnicalPermissionIds!);
            Assert.Empty(scope.TechnicalRoleIds);
        }
        // La misma autoridad de escritura que agregó el vínculo debe retirarlo.
        taskId = await ProposeTechnicalPatchAsync(fixture, true, seed.Role,
            new JsonObject { ["technicalPermissionIds"] = new JsonArray() });
        await ApplyTechnicalAndVerifyRetryAsync(fixture, true, seed.Role, taskId, verifyRollback: true);
        await using (var db = fixture.CreateContext())
        {
            Assert.Empty((await ReadPutAsync(db, true, seed.Role))["technicalPermissionIds"]!.AsArray());
            Assert.Single((await ReadPutAsync(db, true, seed.Role))["roleRelations"]!.AsArray());
            Assert.Empty((await Service(db).GetTechnicalPermissionAsync(seed.Permission))!.TechnicalRoleIds);
            var checkpoint = PolicyAccessReconciliationCheckpoint.Read((await new ExecutionQueueService(db).GetByInternalIdAsync(taskId))!.ResultJson)!;
            Assert.Equal(new[] { personId }, checkpoint.PersonScopes.Keys);
            Assert.Equal(new[] { permissionId }, checkpoint.PersonScopes[personId].TechnicalPermissionIds);
            Assert.Equal(new[] { permissionId }, checkpoint.PersonScopes[personId].RemovedTechnicalPermissionIds);
            Assert.Empty(checkpoint.PersonScopes[personId].GrantTechnicalPermissionIds!);
            Assert.Empty(checkpoint.PersonScopes[personId].TechnicalRoleIds);
        }
        taskId = await ProposeTechnicalPatchAsync(fixture, true, seed.Role, new JsonObject { ["roleRelations"] = new JsonArray() });
        await ApplyTechnicalAndVerifyRetryAsync(fixture, true, seed.Role, taskId, verifyRollback: true);
        await using (var db = fixture.CreateContext())
        {
            Assert.Empty((await ReadPutAsync(db, true, seed.Role))["roleRelations"]!.AsArray());
            Assert.False((await db.TechnicalRoles.SingleAsync(x => x.PublicId == child)).IsDeleted);
            Assert.False((await db.TechnicalPermissions.SingleAsync(x => x.PublicId == seed.Permission)).IsDeleted);
            var checkpoint = PolicyAccessReconciliationCheckpoint.Read((await new ExecutionQueueService(db).GetByInternalIdAsync(taskId))!.ResultJson)!;
            Assert.Empty(checkpoint.PersonScopes);
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task OperationReplacementIsAtomicOwnerSpecificAndRetrySafeForBothTechnicalContracts()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using (var db = fixture.CreateContext())
        {
            var role = await db.TechnicalRoles.SingleAsync();
            var permission = await db.TechnicalPermissions.SingleAsync();
            role.BusinessApplicationId = permission.BusinessApplicationId;
            role.ConnectorId = permission.ConnectorId;
            role.Action = "AdGroupMembership"; role.MaterializationMode = "PlatformEntitlement"; role.DefaultTargetScope = "RoleOnly";
            role.TechnicalAccessResourceId = (await db.TechnicalAccessResources.SingleAsync()).Id;
            await db.SaveChangesAsync();
        }
        await StartTechnicalHttpAsync(fixture);
        foreach (var role in new[] { true, false })
        {
            var id = role ? seed.Role : seed.Permission;
            JsonObject before;
            string otherBefore;
            int taskCountBefore;
            await using (var db = fixture.CreateContext())
            {
                before = await ReadPutAsync(db, role, id);
                otherBefore = (await ReadPutAsync(db, !role, role ? seed.Permission : seed.Role)).ToJsonString();
                taskCountBefore = await db.ExecutionQueueItems.CountAsync();
            }
            var operations = before["operations"]!.DeepClone().AsArray();
            var grant = operations.Single(node => node!["operationType"]!.GetValue<string>() == "Grant")!;
            grant["executionMode"] = "TaskOnly";
            if (role) grant["configurationSource"] = "Override";
            Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Patch, TechnicalRoute(role, id),
                Patch(before["rowVersion"]!.GetValue<string>(), new JsonObject { ["operations"] = operations.DeepClone() })));
            await using (var unchanged = fixture.CreateContext())
            {
                Assert.Equal(before.ToJsonString(), (await ReadPutAsync(unchanged, role, id)).ToJsonString());
                Assert.Equal(taskCountBefore, await unchanged.ExecutionQueueItems.CountAsync());
            }
            var executionMode = role ? "Automatic" : "Unavailable";
            grant["executionMode"] = executionMode;
            var duplicate = operations.DeepClone().AsArray(); duplicate.Add(grant.DeepClone());
            Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Patch, TechnicalRoute(role, id),
                Patch(before["rowVersion"]!.GetValue<string>(), new JsonObject { ["operations"] = duplicate })));
            var taskId = await ProposeTechnicalPatchAsync(fixture, role, id, new JsonObject { ["operations"] = operations });
            await ApplyTechnicalAndVerifyRetryAsync(fixture, role, id, taskId, verifyRollback: true);
            await using (var db = fixture.CreateContext())
            {
                var effective = await ReadPutAsync(db, role, id);
                Assert.Equal(executionMode, effective["operations"]!.AsArray().Single(node => node!["operationType"]!.GetValue<string>() == "Grant")!["executionMode"]!.GetValue<string>());
                Assert.Equal(otherBefore, (await ReadPutAsync(db, !role, role ? seed.Permission : seed.Role)).ToJsonString());
                var payload = JsonNode.Parse((await db.ExecutionQueueItems.SingleAsync(x => x.Id == taskId)).PayloadJson)!;
                Assert.Equal(new[] { "operations" }, payload["updateIntent"]!["ChangedProperties"]!.AsArray().Select(node => node!.GetValue<string>()));
                Assert.Empty(await db.ExecutionQueueItems.Where(x => x.ParentExecutionQueueItemId == taskId).ToListAsync());
            }
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PermissionContractRejectsRoleCompositionAndLeavesExistingLinksUnchanged()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        Guid[] roles;
        long[] people;
        long permissionId;
        await using (var db = fixture.CreateContext())
        {
            var root = await db.TechnicalRoles.SingleAsync();
            var resource = await db.TechnicalAccessResources.SingleAsync();
            var added = Enumerable.Range(1, 5).Select(index => new TechnicalRole
            {
                Code = "SOURCE_" + index, Name = "Rol origen " + index,
                BusinessApplicationId = index is 3 or 4 ? resource.BusinessApplicationId : null,
                ConnectorId = index is 3 or 4 ? db.Connectors.Select(connector => connector.Id).Single() : null,
                MaterializationMode = index is 3 or 4 ? "PlatformEntitlement" : "LogicalContainer",
                DefaultTargetScope = index is 3 or 4 ? "RoleOnly" : "ContentsOnly",
                TechnicalAccessResourceId = index is 3 or 4 ? resource.Id : null
            }).ToArray();
            var persons = Enumerable.Range(0, 7).Select(index => new Person
                { EmployeeNumber = "DIRECTION_" + index, FirstName = "Persona", LastName = index.ToString() }).ToArray();
            var laborRoles = Enumerable.Range(0, 6).Select(index => new LaborRole { Code = "LABOR_" + index, Name = "Origen " + index }).ToArray();
            db.AddRange(added); db.AddRange(persons); db.AddRange(laborRoles); await db.SaveChangesAsync();
            var technicalRoles = new[] { root }.Concat(added).ToArray();
            roles = technicalRoles.Select(role => role.PublicId).ToArray();
            people = persons.Select(person => person.Id).ToArray();
            permissionId = (await db.TechnicalPermissions.SingleAsync()).Id;
            for (var index = 0; index < 6; index++)
                db.Add(new LaborRoleTechnicalRoleRequirement { LaborRoleId = laborRoles[index].Id, TechnicalRoleId = technicalRoles[index].Id });
            // El padre físico no aporta contenidos; el padre lógico sí alcanza el vínculo añadido.
            foreach (var index in new[] { 4, 5 })
                db.Add(new TechnicalRoleComposition { ReceivingTechnicalRoleId = technicalRoles[index].Id,
                    ContributingTechnicalRoleId = technicalRoles[1].Id });
            var origins = new[] { new[] { 0, 2 }, new[] { 1 }, new[] { 2 }, new[] { 0, 1 }, new[] { 3 }, new[] { 4 }, new[] { 5 } };
            for (var index = 0; index < origins.Length; index++)
                foreach (var origin in origins[index])
                    db.Add(new PersonAdditionalLaborRoleAssignment { PersonId = people[index], LaborRoleId = laborRoles[origin].Id, ValidFrom = DateTimeOffset.UtcNow.AddDays(-1) });
            foreach (var index in new[] { 0, 2 })
                db.Add(new TechnicalRolePermission { TechnicalRoleId = technicalRoles[index].Id, TechnicalPermissionId = permissionId });
            await db.SaveChangesAsync();
        }
        await StartTechnicalHttpAsync(fixture);
        string rowVersion;
        await using (var db = fixture.CreateContext())
            rowVersion = (await ReadPutAsync(db, false, seed.Permission))["rowVersion"]!.GetValue<string>();
        var response = await fixture.SendAsync(HttpMethod.Patch, TechnicalRoute(false, seed.Permission),
            Patch(rowVersion, new JsonObject
            {
                ["technicalRoleIds"] = new JsonArray(roles.Skip(1).Take(3)
                    .Select(id => (JsonNode?)JsonValue.Create(id)).ToArray())
            }));
        Assert.Equal(HttpStatusCode.BadRequest, response);

        await using var verify = fixture.CreateContext();
        Assert.Empty(await verify.ExecutionQueueItems.ToListAsync());
        Assert.Equal(9, await verify.PersonAdditionalLaborRoleAssignments.CountAsync());
        Assert.Equal(2, await verify.TechnicalRolePermissions.CountAsync());
        Assert.Equal(6, await verify.TechnicalRoles.CountAsync());
        var read = await Service(verify).GetTechnicalPermissionAsync(seed.Permission);
        Assert.NotNull(read);
        Assert.Equal(2, read.TechnicalRoleIds.Count);
    }

    private static JsonObject NewResourceJson(string code, string externalReference) => new()
    {
        ["code"] = code, ["resourceType"] = "ActiveDirectoryGroup",
        ["externalReference"] = externalReference, ["externalReferenceType"] = "SamAccountName",
        ["externalScope"] = null, ["resourcePath"] = null
    };

    private static async Task StartTechnicalHttpAsync(PartialUpdateSqlFixture fixture)
    {
        await fixture.StartAsync(provider => new TechnicalAccessModelsController(Service(provider.GetRequiredService<SataxisDbContext>())));
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
    }

    private static string TechnicalRoute(bool role, Guid id) => $"/api/technicalaccessmodels/technical{(role ? "roles" : "permissions")}/{id}";

    private static async Task<long> ProposeTechnicalPatchAsync(PartialUpdateSqlFixture fixture, bool role, Guid id, JsonObject changes)
    {
        string version;
        int count;
        await using (var db = fixture.CreateContext())
        {
            version = (await ReadPutAsync(db, role, id))["rowVersion"]!.GetValue<string>();
            count = await db.ExecutionQueueItems.CountAsync();
        }
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Patch, TechnicalRoute(role, id), Patch(version, changes)));
        await using var verify = fixture.CreateContext();
        Assert.Equal(version, (await ReadPutAsync(verify, role, id))["rowVersion"]!.GetValue<string>());
        Assert.Equal(count + 1, await verify.ExecutionQueueItems.CountAsync());
        var task = await verify.ExecutionQueueItems.OrderByDescending(x => x.Id).FirstAsync();
        task.Status = ExecutionQueueStatuses.Running;
        await verify.SaveChangesAsync();
        return task.Id;
    }

    private static async Task ApplyTechnicalAndVerifyRetryAsync(PartialUpdateSqlFixture fixture, bool role, Guid id, long taskId, bool verifyRollback)
    {
        if (verifyRollback)
        {
            string before;
            await using (var db = fixture.CreateContext()) before = await TechnicalStateAsync(db, role, id, taskId);
            await using (var db = fixture.CreateContext())
                await Assert.ThrowsAsync<InvalidOperationException>(() => Service(db,
                    new FailingProposalApplicationAudit(PartialUpdateSqlFixture.Audit(db))).ApplyProposedModelByInternalTaskIdAsync(taskId));
            await using (var db = fixture.CreateContext()) Assert.Equal(before, await TechnicalStateAsync(db, role, id, taskId));
        }
        await using (var db = fixture.CreateContext()) await Service(db).ApplyProposedModelByInternalTaskIdAsync(taskId);
        string applied;
        await using (var db = fixture.CreateContext())
        {
            Assert.NotNull((await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == taskId)).AppliedAt);
            applied = await TechnicalStateAsync(db, role, id, taskId);
        }
        await using (var db = fixture.CreateContext()) await Service(db).ApplyProposedModelByInternalTaskIdAsync(taskId);
        await using (var db = fixture.CreateContext())
        {
            Assert.Equal(applied, await TechnicalStateAsync(db, role, id, taskId));
            (await db.ExecutionQueueItems.SingleAsync(x => x.Id == taskId)).Status = ExecutionQueueStatuses.Completed;
            await db.SaveChangesAsync();
        }
    }

    private static async Task<string> TechnicalStateAsync(SataxisDbContext db, bool role, Guid id, long taskId) => JsonSerializer.Serialize(new
    {
        model = await ReadPutAsync(db, role, id),
        resources = await db.TechnicalAccessResources.IgnoreQueryFilters().OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.RowVersion, x.Code, x.ExternalScope, x.ResourcePath, x.ExternalReference, x.IsDeleted }).ToArrayAsync(),
        roleLinks = await db.TechnicalRolePermissions.IgnoreQueryFilters().OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.TechnicalRoleId, x.TechnicalPermissionId }).ToArrayAsync(),
        relations = await db.TechnicalRoleCompositions.IgnoreQueryFilters().OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.ReceivingTechnicalRoleId, x.ContributingTechnicalRoleId }).ToArrayAsync(),
        audits = await db.AuditLogs.CountAsync(), tasks = await db.ExecutionQueueItems.CountAsync(),
        result = (await db.ExecutionQueueItems.SingleAsync(x => x.Id == taskId)).ResultJson,
        appliedAt = (await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == taskId)).AppliedAt
    });
}
