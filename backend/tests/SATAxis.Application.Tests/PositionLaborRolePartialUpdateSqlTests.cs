using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using SATAxis.Api.Controllers;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class PositionLaborRolePartialUpdateSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task RelationshipContractIsVersionedAndGovernedWithoutChangingItsParentsEarly()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        Guid id, targetPosition, targetRole;
        byte[] version, oldParentVersion, newParentVersion;
        long firstPositionId, secondPositionId;
        await using (var db = fixture.CreateContext())
        {
            db.SystemParameters.Add(new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" });
            var first = new Position { Code = "P1", Name = "Origen" };
            var second = new Position { Code = "P2", Name = "Destino" };
            var role = new LaborRole { Code = "R1", Name = "Rol original" };
            var other = new LaborRole { Code = "R2", Name = "Rol nuevo" };
            db.AddRange(first, second, role, other);
            await db.SaveChangesAsync();
            var link = new PositionLaborRole { PositionId = first.Id, LaborRoleId = role.Id };
            db.Add(link);
            await db.SaveChangesAsync();
            id = link.PublicId; version = link.RowVersion;
            targetPosition = second.PublicId; targetRole = other.PublicId;
            firstPositionId = first.Id; secondPositionId = second.Id;
            oldParentVersion = first.RowVersion.ToArray(); newParentVersion = second.RowVersion.ToArray();
        }
        await fixture.StartAsync(provider =>
        {
            var db = provider.GetRequiredService<SataxisDbContext>();
            return new PositionLaborRolesController(new CrudService<PositionLaborRole>(db, PartialUpdateSqlFixture.Audit(db)), null!,
                Service(db), new RelationshipPublicBoundaryService(db), provider.GetRequiredService<IOptions<Microsoft.AspNetCore.Mvc.JsonOptions>>());
        });
        var route = $"/api/positionlaborroles/{id}";
        Assert.Equal(HttpStatusCode.Unauthorized, await fixture.SendAsync(HttpMethod.Patch, route, "{}"));
        fixture.SetRole("Lectura");
        foreach (var method in new[] { HttpMethod.Put, HttpMethod.Post, HttpMethod.Patch })
            Assert.Equal(HttpStatusCode.Forbidden, await fixture.SendAsync(method, method == HttpMethod.Post ? route + "/update" : route, "{}"));
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        var current = JsonNode.Parse(await fixture.Client.GetStringAsync(route))!.AsObject();
        var replacement = new JsonObject { ["positionId"] = current["positionId"]!.DeepClone(), ["laborRoleId"] = current["laborRoleId"]!.DeepClone(),
            ["status"] = "Active", ["rowVersion"] = Convert.ToBase64String(version) };
        foreach (var method in new[] { HttpMethod.Put, HttpMethod.Post })
        {
            var endpoint = method == HttpMethod.Post ? route + "/update" : route;
            foreach (var key in replacement.Select(pair => pair.Key).ToArray())
            {
                var missing = (JsonObject)replacement.DeepClone(); missing.Remove(key);
                Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(method, endpoint, missing.ToJsonString()));
            }
            Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(method, endpoint, replacement.ToJsonString()));
        }
        foreach (var changes in new[] { "{}", "{\"positionId\":null}", "{\"laborRoleId\":\"00000000-0000-0000-0000-000000000000\"}",
            "{\"isDeleted\":true}", "{\"status\":\"Pending\"}", "{\"status\":\"Active\",\"STATUS\":\"Inactive\"}" })
            Assert.Equal(HttpStatusCode.BadRequest, await Patch(changes));
        Assert.Equal(HttpStatusCode.NotFound, await fixture.SendAsync(HttpMethod.Patch, route.Replace(id.ToString(), Guid.NewGuid().ToString()),
            JsonSerializer.Serialize(new { rowVersion = version, changes = new { status = "Inactive" } })));
        await using (var db = fixture.CreateContext())
        {
            Assert.Empty(await db.ExecutionQueueItems.ToListAsync());
            Assert.Empty(await db.AuditLogs.ToListAsync());
            var link = await db.PositionLaborRoles.SingleAsync();
            link.UpdatedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.Conflict, await Patch("{\"status\":\"Inactive\"}"));
        await using (var db = fixture.CreateContext())
        {
            version = (await db.PositionLaborRoles.SingleAsync()).RowVersion;
            oldParentVersion = (await db.Positions.SingleAsync(value => value.Id == firstPositionId)).RowVersion.ToArray();
        }
        Assert.Equal(HttpStatusCode.OK, await Patch(JsonSerializer.Serialize(new { positionId = targetPosition, laborRoleId = targetRole, status = "Inactive" })));
        long taskId;
        await using (var db = fixture.CreateContext())
        {
            var link = await db.PositionLaborRoles.SingleAsync();
            Assert.Equal(firstPositionId, link.PositionId); Assert.Equal("Active", link.Status);
            Assert.Equal(version, link.RowVersion);
            Assert.Equal(oldParentVersion, (await db.Positions.SingleAsync(value => value.Id == firstPositionId)).RowVersion);
            Assert.Equal(newParentVersion, (await db.Positions.SingleAsync(value => value.Id == secondPositionId)).RowVersion);
            var task = await db.ExecutionQueueItems.SingleAsync(); taskId = task.Id;
            using var payload = JsonDocument.Parse(task.PayloadJson);
            Assert.Equal(Convert.ToBase64String(version), payload.RootElement.GetProperty("baseRowVersion").GetString());
            Assert.Equal(3, payload.RootElement.GetProperty("updateIntent").GetProperty("ChangedProperties").GetArrayLength());
            task.Status = ExecutionQueueStatuses.Running;
            await db.SaveChangesAsync();
        }
        await GovernedModelIntentSqlAssertions.RejectAlteredTaskAsync(fixture, taskId,
            async (db, after) => await Service(db).ApplyPositionLaborRoleChangeByInternalIdAsync(
                (await db.PositionLaborRoles.SingleAsync()).Id, after, taskId),
            async db => (await db.PositionLaborRoles.SingleAsync()).RowVersion);
        await using (var db = fixture.CreateContext())
        {
            var link = await db.PositionLaborRoles.SingleAsync();
            var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync();
            var different = JsonNode.Parse(snapshot.AfterJson)!;
            different["Status"] = "Active";
            await Assert.ThrowsAsync<InvalidOperationException>(() => Service(db)
                .ApplyPositionLaborRoleChangeByInternalIdAsync(link.Id, different.ToJsonString(), taskId));
            Assert.Equal(UseCaseHttpStatus.Ok, (await Service(db).ApplyPositionLaborRoleChangeByInternalIdAsync(link.Id, snapshot.AfterJson, taskId)).Status);
        }
        await using (var db = fixture.CreateContext())
        {
            var link = await db.PositionLaborRoles.SingleAsync();
            Assert.Equal(secondPositionId, link.PositionId); Assert.Equal("Inactive", link.Status);
            Assert.NotEqual(version, link.RowVersion);
            Assert.NotEqual(oldParentVersion, (await db.Positions.SingleAsync(value => value.Id == firstPositionId)).RowVersion);
            Assert.NotEqual(newParentVersion, (await db.Positions.SingleAsync(value => value.Id == secondPositionId)).RowVersion);
            var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync();
            Assert.NotNull(snapshot.AppliedAt);
            var appliedVersion = link.RowVersion.ToArray();
            Assert.Equal(UseCaseHttpStatus.Ok, (await Service(db).ApplyPositionLaborRoleChangeByInternalIdAsync(link.Id, snapshot.AfterJson, taskId)).Status);
            db.ChangeTracker.Clear();
            Assert.Equal(appliedVersion, (await db.PositionLaborRoles.SingleAsync()).RowVersion);
        }
        await GovernedModelIntentSqlAssertions.RejectAlteredTaskAsync(fixture, taskId,
            async (db, after) => await Service(db).ApplyPositionLaborRoleChangeByInternalIdAsync(
                (await db.PositionLaborRoles.SingleAsync()).Id, after, taskId),
            async db => (await db.PositionLaborRoles.SingleAsync()).RowVersion, alreadyApplied: true);
        Task<HttpStatusCode> Patch(string changes) => fixture.SendAsync(HttpMethod.Patch, route,
            new JsonObject { ["rowVersion"] = Convert.ToBase64String(version), ["changes"] = JsonNode.Parse(changes) }.ToJsonString());
    }

    private static FormalOrganizationRelationshipLifecycleService Service(SataxisDbContext db) =>
        new(db, PartialUpdateSqlFixture.Audit(db), new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser()),
            new AccessImpactPopulationQuery(db), null!);
}
