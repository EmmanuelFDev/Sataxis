using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using SATAxis.Api.Controllers;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Application.Tests;

public sealed class SecurityMembershipSyncSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task UserGroupSyncRequiresExplicitIntentAndPreservesExternalMemberships() => VerifyAsync("usergroups");

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task UserRoleSyncRequiresExplicitIntentAndPreservesSystemAssignments() => VerifyAsync("userroles");

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task GroupRoleSyncRequiresExplicitIntentAndPreservesSystemAssignments() => VerifyAsync("grouproles");

    private static async Task VerifyAsync(string kind)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using (var policyDb = fixture.CreateContext())
        {
            await ExplicitGovernanceTestPolicies.ImmediateAsync(policyDb, nameof(SysUser), nameof(SysGroup));
        }
        Guid owner, otherOwner, target;
        long userId, groupId, roleId;
        LocalModelChangeTestActor actor;
        await using (var db = fixture.CreateContext())
        {
            var administrator = new SysUser { Username = "administrador-prueba", Email = "administrador@example.invalid", DisplayName = "Administrador de prueba", IsActive = true };
            var adminRole = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administrador", IsSystemRole = true, IsActive = true };
            var user = new SysUser { Username = "usuario-prueba", Email = "usuario@example.invalid", DisplayName = "Usuario de prueba", IsActive = true };
            var group = new SysGroup { Code = "GRUPO", Name = "Grupo de prueba", GroupSource = SysGroupSources.Internal, IsActive = true };
            var role = new SysRole { Code = "ROL", Name = "Rol de prueba", IsActive = true };
            var otherGroup = new SysGroup { Code = "OTRO", Name = "Otro Grupo", IsActive = true };
            db.AddRange(administrator, adminRole, user, group, role, otherGroup);
            await db.SaveChangesAsync();
            db.Add(new SysUserRole { SysUserId = administrator.Id, SysRoleId = adminRole.Id, IsSystemAssignment = true });
            if (kind == "usergroups") db.Add(new SysUserGroup { SysUserId = user.Id, SysGroupId = group.Id, Source = SysGroupSources.Internal });
            else if (kind == "userroles") db.Add(new SysUserRole { SysUserId = user.Id, SysRoleId = role.Id });
            else db.Add(new SysGroupRole { SysGroupId = group.Id, SysRoleId = role.Id });
            await db.SaveChangesAsync();
            owner = kind == "grouproles" ? group.PublicId : user.PublicId;
            otherOwner = kind == "grouproles" ? otherGroup.PublicId : administrator.PublicId;
            target = kind == "usergroups" ? group.PublicId : role.PublicId;
            userId = user.Id; groupId = group.Id; roleId = role.Id;
            actor = new(administrator);
        }
        if (kind == "grouproles")
            await fixture.StartAsync(provider =>
            {
                var db = provider.GetRequiredService<SataxisDbContext>();
                return new SysGroupsController(Groups(db),
                    null!, null!, provider.GetRequiredService<IOptions<JsonOptions>>());
            });
        else
            await fixture.StartAsync(provider =>
            {
                var db = provider.GetRequiredService<SataxisDbContext>();
                return new SysUsersController(Users(db),
                    null!, null!, provider.GetRequiredService<IOptions<JsonOptions>>());
            });
        var route = kind == "grouproles" ? $"/api/sysgroups/{owner}/sysroles/sync"
            : $"/api/sysusers/{owner}/{(kind == "usergroups" ? "sysgroups" : "sysroles")}/sync";
        var field = kind == "usergroups" ? "sysGroupIds" : "sysRoleIds";
        var version = new byte[32];
        SysSecurityCatalogService Groups(SataxisDbContext db, IAuditWriter? writer = null)
        {
            var audit = writer ?? PartialUpdateSqlFixture.Audit(db);
            return new(new EfApplicationDataSession(db), audit, new AccessChangeTaskApplicationService(db, actor.ForSubmission(), audit: audit));
        }
        SysUserSecurityAssignmentService Users(SataxisDbContext db, IAuditWriter? writer = null)
        {
            var audit = writer ?? PartialUpdateSqlFixture.Audit(db);
            var current = actor.ForSubmission();
            return new(new EfApplicationDataSession(db), audit, null!, current, new AccessChangeTaskApplicationService(db, current, audit: audit));
        }
        string Request(params Guid[] ids) => new JsonObject
        {
            [field] = JsonSerializer.SerializeToNode(ids),
            ["collectionVersion"] = JsonSerializer.SerializeToNode(version)
        }.ToJsonString();
        async Task<byte[]> ReadVersionAsync(string? snapshotRoute = null)
        {
            using var response = await fixture.Client.GetAsync(snapshotRoute ?? route[..^5]);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var snapshot = JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
            Assert.NotNull(snapshot["items"]);
            var result = Convert.FromBase64String(snapshot["collectionVersion"]!.GetValue<string>());
            Assert.Equal(32, result.Length);
            return result;
        }
        var selected = Request(target);
        var empty = Request();
        var before = await StateAsync(fixture);
        Assert.Equal(HttpStatusCode.Unauthorized, await fixture.SendAsync(HttpMethod.Post, route, selected));
        fixture.SetRole("Lectura");
        Assert.Equal(HttpStatusCode.Forbidden, await fixture.SendAsync(HttpMethod.Post, route, selected));
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        version = await ReadVersionAsync(route[..^5].Replace(owner.ToString(), otherOwner.ToString()));
        Assert.Equal(HttpStatusCode.Conflict, await fixture.SendAsync(HttpMethod.Post, route, Request(target)));
        Assert.True(JsonNode.DeepEquals(before, await StateAsync(fixture)));
        version = await ReadVersionAsync();
        var otherCollectionRoute = kind == "grouproles" ? null
            : $"/api/sysusers/{owner}/{(kind == "usergroups" ? "sysroles" : "sysgroups")}";
        var otherCollectionVersion = otherCollectionRoute is null ? null : await ReadVersionAsync(otherCollectionRoute);
        selected = Request(target);
        empty = Request();
        foreach (var invalidVersion in new string?[] { null, "", "no-base64", Convert.ToBase64String(new byte[8]), Convert.ToBase64String(new byte[33]) })
        {
            var invalid = JsonNode.Parse(empty)!.AsObject();
            if (invalidVersion is null) invalid.Remove("collectionVersion");
            else invalid["collectionVersion"] = invalidVersion;
            Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Post, route, invalid.ToJsonString()));
            Assert.True(JsonNode.DeepEquals(before, await StateAsync(fixture)));
        }
        var nullVersion = JsonNode.Parse(empty)!.AsObject();
        nullVersion["collectionVersion"] = null;
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Post, route, nullVersion.ToJsonString()));
        foreach (var invalid in new[]
        {
            "{}", "null", "[]", "", "{", $"{{\"{field}\":null}}", $"{{\"{field}\":\"{target}\"}}",
            $"{{\"{field}\":[\"{Guid.Empty}\"]}}", $"{{\"{field}\":[\"{Guid.NewGuid()}\"]}}",
            $"{{\"{field}\":[\"{target}\",\"{target}\"]}}",
            $"{{\"{field}\":[\"{target}\"],\"{field}\":[]}}",
            $"{{\"{field}\":[\"{target}\"],\"{field.ToUpperInvariant()}\":[]}}",
            $"{{\"{field}\":[],\"isSystemAssignment\":false}}",
            $"{{\"{field}\":[],\"source\":\"Internal\"}}",
            $"{{\"{field}\":[],\"collectionVersion\":\"{Convert.ToBase64String(version)}\"}}",
            $"{{\"{field}\":[],\"id\":\"{owner}\"}}"
        })
        {
            Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Post, route,
                invalid.StartsWith('{') && invalid.EndsWith('}') && invalid != "{}"
                    ? "{\"collectionVersion\":\"" + Convert.ToBase64String(version) + "\"," + invalid[1..] : invalid));
            Assert.True(JsonNode.DeepEquals(before, await StateAsync(fixture)), invalid);
        }
        // Guardar el perfil no debe invalidar las colecciones de este propietario.
        await using (var db = fixture.CreateContext())
        {
            if (kind == "grouproles") (await db.SysGroups.SingleAsync(item => item.Id == groupId)).Description = "Perfil actualizado";
            else (await db.SysUsers.SingleAsync(item => item.Id == userId)).DisplayName = "Perfil actualizado";
            await db.SaveChangesAsync();
        }
        Assert.Equal(version, await ReadVersionAsync());
        before = await StateAsync(fixture);
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Post, route, selected));
        Assert.True(JsonNode.DeepEquals(before, await StateAsync(fixture)));
        await using (var db = fixture.CreateContext())
        {
            var audit = new FailAfterPersistingAudit(PartialUpdateSqlFixture.Audit(db));
            var failure = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            {
                if (kind == "grouproles")
                    await Groups(db, audit).SyncGroupRolesAsync(owner, [], version);
                else if (kind == "usergroups")
                    await Users(db, audit).SyncSysGroupsAsync(owner, [], version);
                else
                    await Users(db, audit).SyncSysRolesAsync(owner, [], version);
            });
            Assert.Equal("Fallo posterior a persistir auditoría.", failure.Message);
            Assert.True(audit.Persisted);
        }
        Assert.True(JsonNode.DeepEquals(before, await StateAsync(fixture)));
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Post, route, empty));
        await using (var db = fixture.CreateContext())
        {
            Assert.False(kind == "usergroups" ? await db.SysUserGroups.IgnoreQueryFilters().AnyAsync(link => link.SysUserId == userId)
                : kind == "userroles" ? await db.SysUserRoles.IgnoreQueryFilters().AnyAsync(link => link.SysUserId == userId)
                : await db.SysGroupRoles.IgnoreQueryFilters().AnyAsync(link => link.SysGroupId == groupId));
            Assert.Single(await db.AuditLogs.Where(x => x.Action == "Delete").ToArrayAsync());
            Assert.Single(await db.ModelChangeRequests.Where(x => x.Status == "Applied" && x.ExecutionQueueItemId == null).ToArrayAsync());
        }
        var cleared = await StateAsync(fixture);
        if (otherCollectionRoute is not null)
            Assert.Equal(otherCollectionVersion, await ReadVersionAsync(otherCollectionRoute));
        // Un no-op con la versión anterior también debe ser rechazado.
        Assert.Equal(HttpStatusCode.Conflict, await fixture.SendAsync(HttpMethod.Post, route, empty));
        Assert.True(JsonNode.DeepEquals(cleared, await StateAsync(fixture)));
        var emptyVersion = await ReadVersionAsync();
        Assert.NotEqual(version, emptyVersion);
        version = emptyVersion;
        empty = Request();
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Post, route, empty));
        Assert.True(JsonNode.DeepEquals(cleared, await StateAsync(fixture)));
        selected = Request(target);
        // Dos sesiones parten de la misma colección vacía: sólo una puede escribir.
        var concurrent = await Task.WhenAll(fixture.SendAsync(HttpMethod.Post, route, selected),
            fixture.SendAsync(HttpMethod.Post, route, selected));
        Assert.Single(concurrent, status => status == HttpStatusCode.OK);
        Assert.Single(concurrent, status => status == HttpStatusCode.Conflict);
        version = await ReadVersionAsync();
        empty = Request();
        // Mantener un contexto con filas anteriores permite probar que los flags protegidos
        // se releen de SQL, no del seguimiento de una consulta previa.
        await using var staleContext = fixture.CreateContext();
        await staleContext.SysUserGroups.ToListAsync();
        await staleContext.SysUserRoles.ToListAsync();
        await staleContext.SysGroupRoles.ToListAsync();
        await using (var db = fixture.CreateContext())
        {
            Assert.Equal(2, await db.AuditLogs.CountAsync(x => x.Action == "Create" || x.Action == "Delete"));
            Assert.Equal(2, await db.ModelChangeRequests.CountAsync(x => x.Status == "Applied" && x.ExecutionQueueItemId == null));
            if (kind == "usergroups")
            {
                var link = await db.SysUserGroups.SingleAsync(item => item.SysUserId == userId && item.SysGroupId == groupId);
                link.Source = SysGroupSources.ActiveDirectory;
                (await db.SysGroups.SingleAsync(item => item.Id == groupId)).GroupSource = SysGroupSources.ActiveDirectory;
            }
            else if (kind == "userroles")
                (await db.SysUserRoles.SingleAsync(item => item.SysUserId == userId && item.SysRoleId == roleId)).IsSystemAssignment = true;
            else
                (await db.SysGroupRoles.SingleAsync(item => item.SysGroupId == groupId && item.SysRoleId == roleId)).IsSystemAssignment = true;
            await db.SaveChangesAsync();
        }
        before = await StateAsync(fixture);
        Assert.Equal(HttpStatusCode.Conflict, await fixture.SendAsync(HttpMethod.Post, route, empty));
        Assert.True(JsonNode.DeepEquals(before, await StateAsync(fixture)));
        version = await ReadVersionAsync();
        empty = Request();
        Assert.Equal(kind == "usergroups" ? HttpStatusCode.OK : HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Post, route, empty));
        Assert.True(JsonNode.DeepEquals(before, await StateAsync(fixture)));
        var status = kind == "grouproles"
            ? (await Groups(staleContext).SyncGroupRolesAsync(owner, [], version)).Status
            : kind == "usergroups"
                ? (await Users(staleContext).SyncSysGroupsAsync(owner, [], version)).Status
                : (await Users(staleContext).SyncSysRolesAsync(owner, [], version)).Status;
        Assert.Equal(kind == "usergroups" ? OperationStatus.Success : OperationStatus.ValidationError, status);
        Assert.True(JsonNode.DeepEquals(before, await StateAsync(fixture)));
    }

    private static async Task<JsonNode> StateAsync(PartialUpdateSqlFixture fixture)
    {
        await using var db = fixture.CreateContext();
        return JsonSerializer.SerializeToNode(new
        {
            Users = await db.SysUsers.AsNoTracking().OrderBy(item => item.Id).Select(item => new { item.Id, item.RowVersion }).ToArrayAsync(),
            Groups = await db.SysGroups.AsNoTracking().OrderBy(item => item.Id).Select(item => new { item.Id, item.RowVersion }).ToArrayAsync(),
            Roles = await db.SysRoles.AsNoTracking().OrderBy(item => item.Id).Select(item => new { item.Id, item.RowVersion }).ToArrayAsync(),
            UserGroups = await db.SysUserGroups.AsNoTracking().IgnoreQueryFilters().OrderBy(item => item.Id).ToArrayAsync(),
            UserRoles = await db.SysUserRoles.AsNoTracking().IgnoreQueryFilters().OrderBy(item => item.Id).ToArrayAsync(),
            GroupRoles = await db.SysGroupRoles.AsNoTracking().IgnoreQueryFilters().OrderBy(item => item.Id).ToArrayAsync(),
            Audits = await db.AuditLogs.CountAsync(), Tasks = await db.ExecutionQueueItems.CountAsync(),
            Requests = await db.ModelChangeRequests.CountAsync()
        })!;
    }

    private sealed class FailAfterPersistingAudit(IAuditWriter inner) : IAuditWriter
    {
        public bool Persisted { get; private set; }
        public async Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId,
            object? oldValues = null, object? newValues = null, string result = "Success", string justification = "",
            CancellationToken cancellationToken = default, string? module = null, string? category = null,
            string? severity = null, string? eventType = null, string? message = null, string? errorCode = null,
            string? source = null, Guid? sysUserPublicIdOverride = null, string? usernameOverride = null)
        {
            await inner.WriteAsync(action, targetEntityType, targetEntityPublicId, oldValues, newValues, result, justification,
                cancellationToken, module, category, severity, eventType, message, errorCode, source, sysUserPublicIdOverride, usernameOverride);
            Persisted = true;
            throw new InvalidOperationException("Fallo posterior a persistir auditoría.");
        }
    }
}
