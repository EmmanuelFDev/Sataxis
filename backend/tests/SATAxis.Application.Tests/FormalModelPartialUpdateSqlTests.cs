using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using SATAxis.Api.Controllers;
using SATAxis.Api.Security;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Auth;
using SATAxis.Application.Common;
using SATAxis.Application.LaborRoles;
using SATAxis.Application.Positions;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class FormalModelPartialUpdateSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task PositionContractsPreserveTheModelUntilGovernedApplication() => VerifyAsync(true);

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task LaborRoleContractsPreserveTheModelUntilGovernedApplication() => VerifyAsync(false);

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task LaborRoleRegistersAttributesCompositionAndStatusAsOneProposal()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var role = new LaborRole { Code = "ROLE", Name = "Original", Status = "Active" };
        var technical = new TechnicalRole { Code = "TECH", Name = "Contenedor lógico", Status = "Active" };
        db.AddRange(role, technical, new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" });
        await db.SaveChangesAsync();
        var service = LaborService(db);
        var original = (await service.GetAsync(role.PublicId))!;
        var request = PutLaborRoleModelRequest.From(original).ToSaveRequest() with { TechnicalRoleIds = [technical.PublicId] };
        await service.SaveAsync(role.PublicId, request with { Name = "Mi borrador", Status = "Inactive" });
        db.ChangeTracker.Clear();
        var task = await db.ExecutionQueueItems.SingleAsync();
        Assert.Equal(3, SATAxis.Application.Operations.ModelChangeApprovalRequirements.Read(task.PayloadJson).Count);
        var unchanged = (await service.GetAsync(role.PublicId))!;
        Assert.Equal(original.RowVersion, unchanged.RowVersion);
        Assert.Equal("Original", unchanged.Name);
        Assert.Equal("Active", unchanged.Status);
        Assert.Empty(unchanged.TechnicalRoles);
        task.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync();
        await new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), null!, null!)
            .ApplyLaborRoleModelChangeByInternalIdAsync(role.Id, snapshot.AfterJson, task.Id);
        var applied = await db.LaborRoles.AsNoTracking().SingleAsync();
        Assert.Equal("Mi borrador", applied.Name);
        Assert.Equal("Inactive", applied.Status);
        Assert.Equal(technical.Id, (await db.LaborRoleTechnicalRoleRequirements.SingleAsync()).TechnicalRoleId);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task EveryDescriptiveAttributeUsesGovernanceAndEmptyCreatesRemainPending()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using (var db = fixture.CreateContext())
        {
            db.SystemParameters.Add(new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" });
            await db.SaveChangesAsync();
        }
        foreach (var position in new[] { true, false })
        {
            Guid id;
            long internalId;
            await using (var db = fixture.CreateContext())
            {
                if (position)
                {
                    var created = await PositionService(db).SaveAsync(null,
                        new SavePositionLaborRoleModelRequest("P", "Original", "", "Medium", "Active", [], null, null));
                    id = created.Id;
                    internalId = (await db.Positions.SingleAsync()).Id;
                    Assert.Equal("Pending", created.Status);
                    Assert.NotNull(created.ReconciliationTaskId);
                }
                else
                {
                    var created = await LaborService(db).SaveAsync(null,
                        new SaveLaborRoleModelRequest("R", "Original", "", "Medium", "Active", [], [], null, null));
                    id = created.Id;
                    internalId = (await db.LaborRoles.SingleAsync()).Id;
                    Assert.Equal("Pending", created.Status);
                }
                var task = await db.ExecutionQueueItems.OrderByDescending(x => x.Id).FirstAsync();
                Assert.Equal(ExecutionOperationTypes.Create, task.OperationType);
                await ApplyAndCompleteAsync(db, task, internalId, position);
            }
            foreach (var field in new[] { "code", "name", "description", "criticality" })
            {
                await using var db = fixture.CreateContext();
                var count = await db.ExecutionQueueItems.CountAsync();
                string version;
                if (position)
                {
                    var original = (await PositionService(db).GetAsync(id))!;
                    version = original.RowVersion;
                    var request = PutPositionLaborRoleModelRequest.From(original).ToSaveRequest();
                    await PositionService(db).SaveAsync(id, request);
                    Assert.Equal(count, await db.ExecutionQueueItems.CountAsync());
                    request = field switch
                    {
                        "code" => request with { Code = "P-NUEVO" },
                        "name" => request with { Name = "Nombre nuevo" },
                        "description" => request with { Description = "Descripción nueva" },
                        _ => request with { Criticality = "High" }
                    };
                    var pending = await PositionService(db).SaveAsync(id, request);
                    Assert.Equal(original.Code, pending.Code);
                    Assert.Equal(original.Name, pending.Name);
                    Assert.Equal(original.Description, pending.Description);
                    Assert.Equal(original.Criticality, pending.Criticality);
                    Assert.Equal(version, pending.RowVersion);
                }
                else
                {
                    var original = (await LaborService(db).GetAsync(id))!;
                    version = original.RowVersion;
                    var request = PutLaborRoleModelRequest.From(original).ToSaveRequest();
                    await LaborService(db).SaveAsync(id, request);
                    Assert.Equal(count, await db.ExecutionQueueItems.CountAsync());
                    request = field switch
                    {
                        "code" => request with { Code = "R-NUEVO" },
                        "name" => request with { Name = "Nombre nuevo" },
                        "description" => request with { Description = "Descripción nueva" },
                        _ => request with { Criticality = "High" }
                    };
                    var pending = await LaborService(db).SaveAsync(id, request);
                    Assert.Equal(original.Code, pending.Code);
                    Assert.Equal(original.Name, pending.Name);
                    Assert.Equal(original.Description, pending.Description);
                    Assert.Equal(original.Criticality, pending.Criticality);
                    Assert.Equal(version, pending.RowVersion);
                }
                db.ChangeTracker.Clear();
                var task = await db.ExecutionQueueItems.OrderByDescending(x => x.Id).FirstAsync();
                Assert.Equal(count + 1, await db.ExecutionQueueItems.CountAsync());
                Assert.Equal(ExecutionOperationTypes.UpdateAttributes, task.OperationType);
                using var payload = JsonDocument.Parse(task.PayloadJson);
                Assert.Equal(new[] { field }, payload.RootElement.GetProperty("updateIntent")
                    .GetProperty("ChangedProperties").EnumerateArray().Select(value => value.GetString()));
                Assert.Empty(payload.RootElement.GetProperty("personIds").EnumerateArray());
                await ApplyAndCompleteAsync(db, task, internalId, position);
                var actual = position
                    ? JsonSerializer.SerializeToElement(await db.Positions.AsNoTracking().SingleAsync())
                    : JsonSerializer.SerializeToElement(await db.LaborRoles.AsNoTracking().SingleAsync());
                var property = char.ToUpperInvariant(field[0]) + field[1..];
                using var after = JsonDocument.Parse(payload.RootElement.GetProperty("afterJson").GetString()!);
                Assert.Equal(after.RootElement.GetProperty(property).GetString(), actual.GetProperty(property).GetString());
                Assert.Empty(SATAxis.Application.Operations.PolicyAccessReconciliationCheckpoint.Read(task.ResultJson)!.PersonScopes);
            }
        }

        static async Task ApplyAndCompleteAsync(SataxisDbContext db, ExecutionQueueItem task, long internalId, bool position)
        {
            task.Status = ExecutionQueueStatuses.Running;
            await db.SaveChangesAsync();
            if (position) await PositionService(db).ApplyProposedModelByInternalTaskIdAsync(task.Id);
            else
            {
                var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == task.Id);
                await new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), null!, null!)
                    .ApplyLaborRoleModelChangeByInternalIdAsync(internalId, snapshot.AfterJson, task.Id);
            }
            task.Status = ExecutionQueueStatuses.Completed;
            await db.SaveChangesAsync();
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PositionAggregateVersionIncludesTrackedAndPhysicalRelationshipChanges()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        long positionId, roleId, linkId;
        byte[] originalVersion;
        await using (var db = fixture.CreateContext())
        {
            var position = new Position { Code = "P", Name = "Posición" };
            var role = new LaborRole { Code = "R", Name = "Rol" };
            db.AddRange(position, role);
            await db.SaveChangesAsync();
            positionId = position.Id; roleId = role.Id; originalVersion = position.RowVersion.ToArray();
            db.PositionLaborRoles.Add(new PositionLaborRole { PositionId = positionId, LaborRoleId = roleId });
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            linkId = await db.PositionLaborRoles.Select(link => link.Id).SingleAsync();
            Assert.NotEqual(originalVersion, (await db.Positions.SingleAsync()).RowVersion);
        }
        await using (var db = fixture.CreateContext())
        {
            var position = await db.Positions.SingleAsync();
            originalVersion = position.RowVersion.ToArray();
            position.Description = "Otro cambio en la misma unidad de trabajo";
            Assert.Equal(1, await db.HardDeleteAsync<PositionLaborRole>([linkId]));
            await db.SaveChangesAsync();
        }
        await using (var db = fixture.CreateContext())
        {
            Assert.Empty(await db.PositionLaborRoles.IgnoreQueryFilters().ToListAsync());
            var position = await db.Positions.SingleAsync();
            Assert.NotEqual(originalVersion, position.RowVersion);
            Assert.Equal("Otro cambio en la misma unidad de trabajo", position.Description);
            db.PositionLaborRoles.Add(new PositionLaborRole { PositionId = positionId, LaborRoleId = roleId });
            await db.SaveChangesAsync();
            linkId = await db.PositionLaborRoles.Select(link => link.Id).SingleAsync();
            originalVersion = position.RowVersion.ToArray();
        }
        await using (var db = fixture.CreateContext())
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                SATAxis.Infrastructure.Persistence.SataxisEfTransaction.ExecuteAsync(db, async ct =>
                {
                    await db.HardDeleteAsync<PositionLaborRole>([linkId], ct);
                    throw new InvalidOperationException("Forzar rollback de vínculo y versión.");
                }));
        }
        await using (var db = fixture.CreateContext())
        {
            Assert.Single(await db.PositionLaborRoles.ToListAsync());
            Assert.Equal(originalVersion, (await db.Positions.SingleAsync()).RowVersion);
            // No debe actualizarse una copia seguida obsoleta al retirar una relación.
            await using var concurrent = fixture.CreateContext();
            var fresh = await concurrent.Positions.SingleAsync();
            fresh.Name = "Cambio concurrente";
            await concurrent.SaveChangesAsync();
            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => db.HardDeleteAsync<PositionLaborRole>([linkId]));
        }
        await using (var db = fixture.CreateContext())
        {
            Assert.Single(await db.PositionLaborRoles.ToListAsync());
            Assert.Equal("Cambio concurrente", (await db.Positions.SingleAsync()).Name);
        }
    }

    private static async Task VerifyAsync(bool position)
    {
        await using var fixture = new PartialUpdateSqlFixture
        {
            ConfigureServices = position ? services =>
            {
                services.AddHttpContextAccessor();
                services.AddScoped<ICurrentSysUserService, CurrentSysUserService>();
                services.AddScoped<IResourcePermissionEvaluator, ResourcePermissionEvaluator>();
                services.AddScoped<IAuthorizationHandler, ResourcePermissionHandler>();
            } : null
        };
        await fixture.InitializeAsync();
        Guid id;
        long internalId;
        Guid viewerId = default;
        Guid editorId = default;
        await using (var db = fixture.CreateContext())
        {
            db.SystemParameters.Add(new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" });
            if (position)
            {
                var entity = new Position { Code = "P", Name = "Original", Description = "Conservar" };
                var viewer = new SysUser { Username = "lector-posiciones", Email = "lector@example.invalid" };
                var editor = new SysUser { Username = "editor-posiciones", Email = "editor@example.invalid" };
                var readRole = new SysRole { Code = "POSICION_LECTURA", Name = "Lectura" };
                var editRole = new SysRole { Code = "POSICION_ATRIBUTOS", Name = "Atributos" };
                db.AddRange(entity, viewer, editor, readRole, editRole);
                await db.SaveChangesAsync();
                db.AddRange(new SysUserRole { SysUserId = viewer.Id, SysRoleId = readRole.Id },
                    new SysUserRole { SysUserId = editor.Id, SysRoleId = readRole.Id },
                    new SysUserRole { SysUserId = editor.Id, SysRoleId = editRole.Id },
                    new SysRoleResourcePermission { SysRoleId = readRole.Id, PermissionKey = PositionPermissions.Read },
                    new SysRoleResourcePermission { SysRoleId = editRole.Id, PermissionKey = PositionPermissions.UpdateAttributes });
                await db.SaveChangesAsync();
                id = entity.PublicId; internalId = entity.Id;
                viewerId = viewer.PublicId; editorId = editor.PublicId;
            }
            else
            {
                var entity = new LaborRole { Code = "R", Name = "Original", Description = "Conservar" };
                db.LaborRoles.Add(entity);
                await db.SaveChangesAsync();
                id = entity.PublicId; internalId = entity.Id;
            }
        }
        if (position)
            await fixture.StartAsync(provider =>
            {
                var db = provider.GetRequiredService<SataxisDbContext>();
                return new PositionsController(new CrudService<Position>(db, PartialUpdateSqlFixture.Audit(db)), null!, null!,
                    PositionService(db, actor: provider.GetRequiredService<ICurrentSysUserService>(),
                        permissions: provider.GetRequiredService<IResourcePermissionEvaluator>()),
                    null!, new RelationshipPublicBoundaryService(db),
                    provider.GetRequiredService<IOptions<Microsoft.AspNetCore.Mvc.JsonOptions>>());
            });
        else
            await fixture.StartAsync(provider =>
            {
                var db = provider.GetRequiredService<SataxisDbContext>();
                return new LaborRolesController(null!, null!, LaborService(db), null!, null!,
                    provider.GetRequiredService<IOptions<Microsoft.AspNetCore.Mvc.JsonOptions>>());
            });
        var route = position ? $"/api/positions/{id}/laborrolemodel" : $"/api/laborroles/{id}/model";
        Assert.Equal(HttpStatusCode.Unauthorized, await fixture.SendAsync(HttpMethod.Patch, route, "{}"));
        fixture.SetRole("Lectura");
        if (position) fixture.SetUser(viewerId);
        Assert.Equal(HttpStatusCode.Forbidden, await fixture.SendAsync(HttpMethod.Put, route, "{}"));
        Assert.Equal(HttpStatusCode.Forbidden, await fixture.SendAsync(HttpMethod.Patch, route, "{}"));
        fixture.SetRole(position ? "EDITOR_POSICIONES" : SysRoleCodes.SuperAdministrator);
        if (position) fixture.SetUser(editorId);
        var original = await Read();
        var originalVersion = original["rowVersion"]!.GetValue<string>();
        if (position) Assert.Equal(HttpStatusCode.Forbidden, await Patch(originalVersion, "{\"status\":\"Inactive\"}"));
        var replacement = new JsonObject
        {
            ["rowVersion"] = originalVersion, ["code"] = original["code"]!.DeepClone(),
            ["name"] = "Original", ["description"] = "Conservar", ["criticality"] = "Medium", ["status"] = "Active"
        };
        if (position)
        {
            replacement["laborRoleIds"] = new JsonArray();
            replacement["responsiblePersonId"] = null;
        }
        else { replacement["technicalRoleIds"] = new JsonArray(); replacement["technicalPermissionIds"] = new JsonArray(); }
        foreach (var key in replacement.Select(pair => pair.Key).ToArray())
        {
            var missing = (JsonObject)replacement.DeepClone(); missing.Remove(key);
            Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Put, route, missing.ToJsonString()));
        }
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Put, route, replacement.ToJsonString()));
        Assert.Equal(originalVersion, (await Read())["rowVersion"]!.GetValue<string>());
        Assert.Equal(originalVersion, (await Read())["rowVersion"]!.GetValue<string>());
        Assert.Equal("Original", (await Read())["name"]!.GetValue<string>());
        foreach (var invalid in new[] { "{}", "{\"id\":null}", "{\"rowVersion\":null}", "{\"isDeleted\":true}",
                     "{\"ownerPersonId\":null}", "{\"description\":null}", "{\"status\":\"Pending\"}", "{\"name\":\"\"}",
                     "{\"name\":\"Uno\",\"NAME\":\"Dos\"}",
                     position ? "{\"laborRoleIds\":[\"00000000-0000-0000-0000-000000000000\"]}" : "{\"technicalPermissionIds\":[\"00000000-0000-0000-0000-000000000000\"]}" })
            Assert.Equal(HttpStatusCode.BadRequest, await Patch(originalVersion, invalid));
        if (position) Assert.Equal(HttpStatusCode.OK, await Patch(originalVersion, "{\"laborRoleIds\":null}"));
        else Assert.Equal(HttpStatusCode.OK, await Patch(originalVersion, "{\"technicalRoleIds\":null}"));
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Patch, route, "{\"changes\":{\"name\":\"X\"}}"));
        Assert.Equal(HttpStatusCode.NotFound, await fixture.SendAsync(HttpMethod.Patch, route.Replace(id.ToString(), Guid.NewGuid().ToString()),
            JsonSerializer.Serialize(new { rowVersion = originalVersion, changes = new { name = "X" } })));
        if (position)
        {
            var profileRoute = $"/api/positions/{id}";
            Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Patch, profileRoute,
                JsonSerializer.Serialize(new { rowVersion = originalVersion, changes = new { laborRoleIds = Array.Empty<Guid>() } })));
            var profile = (JsonObject)replacement.DeepClone(); profile.Remove("laborRoleIds");
            Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Put, profileRoute, profile.ToJsonString()));
            Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Post, profileRoute + "/update", profile.ToJsonString()));
        }
        // Otra unidad de trabajo cambió la versión mientras el cliente conservaba su borrador.
        await using (var concurrent = fixture.CreateContext())
        {
            if (position) (await concurrent.Positions.SingleAsync()).Name = "Editado";
            else (await concurrent.LaborRoles.SingleAsync()).Name = "Editado";
            await concurrent.SaveChangesAsync();
        }
        var saved = await Read(); var version = saved["rowVersion"]!.GetValue<string>();
        Assert.NotEqual(originalVersion, version);
        Assert.Equal("Conservar", saved["description"]!.GetValue<string>());
        Assert.Equal(HttpStatusCode.Conflict, await Patch(originalVersion, "{\"description\":\"Obsoleto\"}"));
        Assert.Equal(HttpStatusCode.OK, await Patch(version, "{\"name\":\"Editado\"}"));
        Assert.Equal(version, (await Read())["rowVersion"]!.GetValue<string>());
        await using (var db = fixture.CreateContext())
        {
            Assert.Empty(await db.ExecutionQueueItems.ToListAsync());
            Assert.Empty(await db.AuditLogs.ToListAsync());
            if (position)
            {
                var request = PutPositionLaborRoleModelRequest.From((await PositionService(db).GetAsync(id))!).ToSaveRequest() with { Name = "No guardar" };
                await Assert.ThrowsAsync<InvalidOperationException>(() => PositionService(db, new FailingAudit()).SaveAsync(id, request));
            }
            else
            {
                var request = PutLaborRoleModelRequest.From((await LaborService(db).GetAsync(id))!).ToSaveRequest() with { Name = "No guardar" };
                await Assert.ThrowsAsync<InvalidOperationException>(() => LaborService(db, new FailingAudit()).SaveAsync(id, request));
            }
        }
        Assert.Equal(version, (await Read())["rowVersion"]!.GetValue<string>());
        await using (var db = fixture.CreateContext()) Assert.Empty(await db.ExecutionQueueItems.ToListAsync());
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Patch, route,
            JsonSerializer.Serialize(new { rowVersion = version, operationReason = "Prueba atómica", changes = new { name = "Propuesto" } })));
        var pending = await Read();
        Assert.Equal("Editado", pending["name"]!.GetValue<string>());
        Assert.Equal("Active", pending["status"]!.GetValue<string>());
        Assert.Equal(version, pending["rowVersion"]!.GetValue<string>());
        long taskId;
        await using (var db = fixture.CreateContext())
        {
            var task = await db.ExecutionQueueItems.SingleAsync();
            Assert.Equal(ExecutionOperationTypes.UpdateAttributes, task.OperationType);
            taskId = task.Id;
            using var payload = JsonDocument.Parse(task.PayloadJson);
            Assert.Equal(version, payload.RootElement.GetProperty("baseRowVersion").GetString());
            Assert.Equal(new[] { "name" }, payload.RootElement.GetProperty("updateIntent").GetProperty("RequestedProperties").EnumerateArray().Select(value => value.GetString()));
            Assert.Equal("Prueba atómica", payload.RootElement.GetProperty("reason").GetString());
            if (position)
            {
                using var definition = JsonDocument.Parse(payload.RootElement.GetProperty("modelDefinitionJson").GetString()!);
                Assert.False(definition.RootElement.TryGetProperty("operationReason", out _));
            }
            Assert.Equal(new[] { "name" }, payload.RootElement.GetProperty("updateIntent").GetProperty("ChangedProperties").EnumerateArray().Select(value => value.GetString()));
            Assert.Empty(payload.RootElement.GetProperty("personIds").EnumerateArray());
            Assert.NotNull(SATAxis.Application.Operations.PolicyAccessReconciliationCheckpoint.Read(task.ResultJson));
            task.Status = ExecutionQueueStatuses.Running;
            await db.SaveChangesAsync();
        }
        await GovernedModelIntentSqlAssertions.RejectAlteredTaskAsync(fixture, taskId,
            async (db, after) =>
            {
                if (position) await PositionService(db).ApplyProposedModelByInternalTaskIdAsync(taskId);
                else await new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), null!, null!)
                    .ApplyLaborRoleModelChangeByInternalIdAsync(internalId, after, taskId);
            },
            async db => position ? (await db.Positions.SingleAsync()).RowVersion : (await db.LaborRoles.SingleAsync()).RowVersion,
            hasModelDefinition: position);
        await using (var db = fixture.CreateContext())
        {
            var registrationAuditCount = await db.AuditLogs.CountAsync();
            if (position) await Assert.ThrowsAsync<InvalidOperationException>(() =>
                PositionService(db, new FailingAudit()).ApplyProposedModelByInternalTaskIdAsync(taskId));
            else await Assert.ThrowsAsync<InvalidOperationException>(() =>
                new AccessImpactService(db, new FailingAudit(), null!, null!).ApplyLaborRoleModelChangeByInternalIdAsync(
                    internalId, db.AccessChangeEntitySnapshots.Single().AfterJson, taskId));
            db.ChangeTracker.Clear();
            Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
            Assert.Equal(registrationAuditCount, await db.AuditLogs.CountAsync());
            Assert.Single(await db.ExecutionQueueItems.ToListAsync());
        }
        Assert.Equal(version, (await Read())["rowVersion"]!.GetValue<string>());
        await using (var db = fixture.CreateContext())
        {
            if (position) await PositionService(db).ApplyProposedModelByInternalTaskIdAsync(taskId);
            else
            {
                var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync();
                await new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), null!, null!)
                    .ApplyLaborRoleModelChangeByInternalIdAsync(internalId, snapshot.AfterJson, taskId);
            }
        }
        var applied = await Read();
        Assert.Equal("Propuesto", applied["name"]!.GetValue<string>());
        Assert.Equal("Active", applied["status"]!.GetValue<string>());
        Assert.NotEqual(version, applied["rowVersion"]!.GetValue<string>());
        string originalPayload;
        int auditCount;
        await using (var db = fixture.CreateContext())
        {
            originalPayload = (await db.ExecutionQueueItems.SingleAsync()).PayloadJson;
            auditCount = await db.AuditLogs.CountAsync();
            var appliedAudit = await db.AuditLogs.OrderByDescending(x => x.Id).FirstAsync();
            var auditProfile = JsonNode.Parse(appliedAudit.NewValuesJson)!;
            Assert.Equal("Propuesto", auditProfile["Profile"]!["Name"]!.GetValue<string>());
            Assert.Equal("Editado", JsonNode.Parse(appliedAudit.OldValuesJson)!["Name"]!.GetValue<string>());
            Assert.True(JsonNode.DeepEquals(JsonNode.Parse(originalPayload)!["updateIntent"], auditProfile["Intent"]));
            if (position) (await db.Positions.SingleAsync()).Name = "Edición posterior";
            else (await db.LaborRoles.SingleAsync()).Name = "Edición posterior";
            await db.SaveChangesAsync();
        }
        var later = await Read();
        await GovernedModelIntentSqlAssertions.RejectAlteredTaskAsync(fixture, taskId,
            async (db, after) =>
            {
                if (position) await PositionService(db).ApplyProposedModelByInternalTaskIdAsync(taskId);
                else await new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), null!, null!)
                    .ApplyLaborRoleModelChangeByInternalIdAsync(internalId, after, taskId);
            },
            async db => position ? (await db.Positions.SingleAsync()).RowVersion : (await db.LaborRoles.SingleAsync()).RowVersion,
            hasModelDefinition: position, alreadyApplied: true);
        await using (var db = fixture.CreateContext())
        {
            Assert.NotNull((await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
            if (position) await PositionService(db).ApplyProposedModelByInternalTaskIdAsync(taskId);
            else await new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), null!, null!)
                .ApplyLaborRoleModelChangeByInternalIdAsync(internalId, (await db.AccessChangeEntitySnapshots.SingleAsync()).AfterJson, taskId);
        }
        var replayed = await Read();
        Assert.Equal("Edición posterior", replayed["name"]!.GetValue<string>());
        Assert.Equal(later["rowVersion"]!.GetValue<string>(), replayed["rowVersion"]!.GetValue<string>());
        await using (var db = fixture.CreateContext())
        {
            Assert.Equal(auditCount, await db.AuditLogs.CountAsync());
            Assert.Equal(originalPayload, (await db.ExecutionQueueItems.SingleAsync()).PayloadJson);
        }

        async Task<JsonObject> Read() => JsonNode.Parse(await fixture.Client.GetStringAsync(route))!.AsObject();
        Task<HttpStatusCode> Patch(string rowVersion, string changes) => fixture.SendAsync(HttpMethod.Patch, route,
            new JsonObject { ["rowVersion"] = rowVersion, ["changes"] = JsonNode.Parse(changes) }.ToJsonString());
    }

    private static PositionLaborRoleModelService PositionService(SataxisDbContext db, IAuditWriter? audit = null,
        ICurrentSysUserService? actor = null, IResourcePermissionEvaluator? permissions = null) =>
        new(db, audit ?? PartialUpdateSqlFixture.Audit(db), new AccessChangeTaskApplicationService(db, actor ?? PartialUpdateSqlFixture.CurrentUser()),
            new AccessImpactPopulationQuery(db), null!, permissions);
    private static LaborRoleModelService LaborService(SataxisDbContext db, IAuditWriter? audit = null) =>
        new(db, new TechnicalAccessCatalogService(db), audit ?? PartialUpdateSqlFixture.Audit(db),
            new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser()), new AccessImpactPopulationQuery(db), null!);

    private sealed class FailingAudit : IAuditWriter
    {
        public Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId,
            object? oldValues = null, object? newValues = null, string result = "Success", string justification = "",
            CancellationToken cancellationToken = default, string? module = null, string? category = null,
            string? severity = null, string? eventType = null, string? message = null, string? errorCode = null,
            string? source = null, Guid? sysUserPublicIdOverride = null, string? usernameOverride = null)
            => throw new InvalidOperationException("Fallo de auditoría simulado.");
    }
}
