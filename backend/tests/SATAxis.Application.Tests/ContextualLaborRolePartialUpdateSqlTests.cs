using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class ContextualLaborRolePartialUpdateSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CollectionReplacementIsStrictVersionedGovernedAndRetrySafe()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await fixture.StartAsync(provider =>
        {
            var db = provider.GetRequiredService<SataxisDbContext>();
            return new OrganizationUnitPositionsController(new CrudService<OrganizationUnitPosition>(db, PartialUpdateSqlFixture.Audit(db)),
                null!, Service(db), new RelationshipPublicBoundaryService(db));
        });
        var route = $"/api/organizationunitpositions/{seed.PublicId}/laborroles";
        var version = Convert.ToBase64String(seed.Version);
        string Body(params Guid[] roles) => JsonSerializer.Serialize(new { rowVersion = version, laborRoleIds = roles });
        Assert.Equal(HttpStatusCode.Unauthorized, await fixture.SendAsync(HttpMethod.Put, route, Body()));
        fixture.SetRole("Lectura");
        Assert.Equal(HttpStatusCode.Forbidden, await fixture.SendAsync(HttpMethod.Put, route, Body()));
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        var original = JsonNode.Parse(await fixture.Client.GetStringAsync(route))!;
        Assert.Equal(version, original["rowVersion"]!.GetValue<string>());
        foreach (var invalid in new[]
        {
            "{}", "{\"laborRoleIds\":[]}", JsonSerializer.Serialize(new { rowVersion = version }),
            JsonSerializer.Serialize(new { rowVersion = version, laborRoleIds = (Guid[]?)null }),
            Body(Guid.Empty), Body(seed.RoleId, seed.RoleId),
            JsonSerializer.Serialize(new { rowVersion = version, laborRoleIds = Array.Empty<Guid>(), organizationUnitId = Guid.NewGuid() }),
            $"{{\"rowVersion\":\"{version}\",\"laborRoleIds\":[],\"LABORROLEIDS\":[]}}",
            "{\"rowVersion\":\"AA==\",\"laborRoleIds\":[]}"
        }) Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Put, route, invalid));
        Assert.Equal(HttpStatusCode.NotFound, await fixture.SendAsync(HttpMethod.Put,
            route.Replace(seed.PublicId.ToString(), Guid.NewGuid().ToString()), Body()));
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Put, route, Body(Guid.NewGuid())));
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Put, route, Body(seed.RoleId)));
        await using (var db = fixture.CreateContext())
        {
            Assert.Empty(await db.ExecutionQueueItems.ToListAsync());
            Assert.Empty(await db.AuditLogs.ToListAsync());
            await Assert.ThrowsAsync<InvalidOperationException>(() => Service(db, new FailingAudit()).SyncLaborRolesAsync(seed.PublicId,
                new SyncOrganizationUnitPositionLaborRolesRequest([]) { RowVersion = seed.Version }));
        }
        await using (var db = fixture.CreateContext())
        {
            Assert.Empty(await db.ExecutionQueueItems.ToListAsync());
            Assert.Single(await db.OrganizationUnitPositionLaborRoles.ToListAsync());
            Assert.Equal(seed.Version, (await db.OrganizationUnitPositions.SingleAsync()).RowVersion);
        }
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Put, route, Body()));
        long taskId;
        string proposed;
        await using (var db = fixture.CreateContext())
        {
            Assert.Single(await db.OrganizationUnitPositionLaborRoles.ToListAsync());
            Assert.Equal(seed.Version, (await db.OrganizationUnitPositions.SingleAsync()).RowVersion);
            var task = await db.ExecutionQueueItems.SingleAsync(); taskId = task.Id;
            using var payload = JsonDocument.Parse(task.PayloadJson);
            Assert.Equal(version, payload.RootElement.GetProperty("baseRowVersion").GetString());
            Assert.Equal("laborRoleIds", payload.RootElement.GetProperty("updateIntent").GetProperty("ChangedProperties")[0].GetString());
            task.Status = ExecutionQueueStatuses.Running;
            await db.SaveChangesAsync();
            proposed = (await db.AccessChangeEntitySnapshots.SingleAsync()).AfterJson;
            await Assert.ThrowsAsync<InvalidOperationException>(() => Service(db).ApplyLaborRoleChangeByInternalIdAsync(seed.Id,
                JsonSerializer.Serialize(new { LaborRoleIds = new[] { seed.RoleId } }), taskId));
            await Assert.ThrowsAsync<InvalidOperationException>(() => Service(db, new FailingAudit())
                .ApplyLaborRoleChangeByInternalIdAsync(seed.Id, proposed, taskId));
        }
        await GovernedModelIntentSqlAssertions.RejectAlteredTaskAsync(fixture, taskId,
            async (db, after) => await Service(db).ApplyLaborRoleChangeByInternalIdAsync(seed.Id, after, taskId),
            async db => (await db.OrganizationUnitPositions.SingleAsync()).RowVersion);
        await using (var db = fixture.CreateContext())
        {
            Assert.Single(await db.OrganizationUnitPositionLaborRoles.ToListAsync());
            Assert.Equal(seed.Version, (await db.OrganizationUnitPositions.SingleAsync()).RowVersion);
            Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
            Assert.Equal(UseCaseHttpStatus.Ok, (await Service(db).ApplyLaborRoleChangeByInternalIdAsync(seed.Id, proposed, taskId)).Status);
        }
        await using (var db = fixture.CreateContext())
        {
            Assert.Empty(await db.OrganizationUnitPositionLaborRoles.ToListAsync());
            var appliedVersion = (await db.OrganizationUnitPositions.SingleAsync()).RowVersion.ToArray();
            Assert.NotEqual(seed.Version, appliedVersion);
            Assert.NotNull((await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
            var auditCount = await db.AuditLogs.CountAsync();
            Assert.Equal(UseCaseHttpStatus.Ok, (await Service(db).ApplyLaborRoleChangeByInternalIdAsync(seed.Id, proposed, taskId)).Status);
            db.ChangeTracker.Clear();
            Assert.Equal(appliedVersion, (await db.OrganizationUnitPositions.SingleAsync()).RowVersion);
            Assert.Equal(auditCount, await db.AuditLogs.CountAsync());
        }
        await GovernedModelIntentSqlAssertions.RejectAlteredTaskAsync(fixture, taskId,
            async (db, after) => await Service(db).ApplyLaborRoleChangeByInternalIdAsync(seed.Id, after, taskId),
            async db => (await db.OrganizationUnitPositions.SingleAsync()).RowVersion, alreadyApplied: true);
        Assert.Equal(HttpStatusCode.Conflict, await fixture.SendAsync(HttpMethod.Put, route, Body(seed.RoleId)));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ContextualLinkChangeInvalidatesBothEditorAndUnappliedProposal()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        long taskId;
        string proposed;
        await using (var db = fixture.CreateContext())
        {
            await Service(db).SyncLaborRolesAsync(seed.PublicId, new([]) { RowVersion = seed.Version });
            var task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Running; taskId = task.Id;
            await db.SaveChangesAsync();
            proposed = (await db.AccessChangeEntitySnapshots.SingleAsync()).AfterJson;
        }
        await using var staleContext = fixture.CreateContext();
        await staleContext.OrganizationUnitPositions.SingleAsync();
        await using (var db = fixture.CreateContext())
        {
            var link = await db.OrganizationUnitPositionLaborRoles.SingleAsync();
            link.ValidFrom = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);
            await db.SaveChangesAsync();
        }
        await Assert.ThrowsAsync<ResourceVersionConflictException>(() => Service(staleContext).SyncLaborRolesAsync(seed.PublicId,
            new([]) { RowVersion = seed.Version }));
        await Assert.ThrowsAsync<ResourceVersionConflictException>(() => Service(staleContext)
            .ApplyLaborRoleChangeByInternalIdAsync(seed.Id, proposed, taskId));
        await using (var db = fixture.CreateContext())
        {
            Assert.NotEqual(seed.Version, (await db.OrganizationUnitPositions.SingleAsync()).RowVersion);
            Assert.Single(await db.OrganizationUnitPositionLaborRoles.ToListAsync());
            Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
            Assert.Single(await db.AuditLogs.ToListAsync());
        }
    }

    private static async Task<Seed> SeedAsync(PartialUpdateSqlFixture fixture)
    {
        await using var db = fixture.CreateContext();
        db.SystemParameters.Add(new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" });
        var type = new OrganizationUnitType { Code = "TYPE", Name = "Tipo" };
        db.Add(type);
        await db.SaveChangesAsync();
        var unit = new OrganizationUnit { Code = "OU", Name = "Unidad", OrganizationUnitTypeId = type.Id };
        var position = new Position { Code = "POS", Name = "Posición" };
        var role = new LaborRole { Code = "LR", Name = "Rol contextual" };
        db.AddRange(unit, position, role);
        await db.SaveChangesAsync();
        var pair = new OrganizationUnitPosition { OrganizationUnitId = unit.Id, PositionId = position.Id };
        db.Add(pair);
        await db.SaveChangesAsync();
        db.Add(new OrganizationUnitPositionLaborRole { OrganizationUnitPositionId = pair.Id, LaborRoleId = role.Id });
        await db.SaveChangesAsync();
        return new(pair.Id, pair.PublicId, role.PublicId, pair.RowVersion.ToArray());
    }

    private sealed record Seed(long Id, Guid PublicId, Guid RoleId, byte[] Version);
    private static OrganizationUnitPositionLifecycleService Service(SataxisDbContext db, IAuditWriter? audit = null) =>
        new(db, audit ?? PartialUpdateSqlFixture.Audit(db), new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser()), null!);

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
