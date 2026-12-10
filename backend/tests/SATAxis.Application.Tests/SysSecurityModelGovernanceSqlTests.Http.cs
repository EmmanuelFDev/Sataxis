using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using SATAxis.Api.Controllers;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Application.Tests;

public sealed partial class SysSecurityModelGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task GroupHttpDefinitionEnforcesPermissionsBothVersionsAndOneCompleteProposal()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, _, group, first, second) = await SeedAsync(db);
        var service = Service(db, requester);
        var version = (await service.GetGroupRolesAsync(group.PublicId)).Value!.CollectionVersion;
        var request = GroupRequest((await service.GetGroupAsync(group.PublicId))!, "Cambio completo", false, [second.PublicId], version);
        var json = JsonSerializer.SerializeToNode(request, new JsonSerializerOptions(JsonSerializerDefaults.Web))!.AsObject();
        var route = $"/api/sysgroups/{group.PublicId}";
        await fixture.StartAsync(provider => new SysGroupsController(Service(provider.GetRequiredService<SataxisDbContext>(), requester),
            null!, null!, provider.GetRequiredService<IOptions<JsonOptions>>()));
        Assert.Equal(HttpStatusCode.Unauthorized, await fixture.SendAsync(HttpMethod.Put, route, json.ToJsonString()));
        fixture.SetRole(SysRoleCodes.Auditor);
        Assert.Equal(HttpStatusCode.Forbidden, await fixture.SendAsync(HttpMethod.Put, route, json.ToJsonString()));
        fixture.SetRole(SysRoleCodes.IamAdministrator);
        foreach (var invalid in new[] { "missing-version", "null-selection", "duplicate-selection", "protected-property" })
        {
            var payload = json.DeepClone().AsObject();
            if (invalid == "missing-version") payload.Remove("sysRoleCollectionVersion");
            if (invalid == "null-selection") payload["sysRoleIds"] = null;
            if (invalid == "duplicate-selection") payload["sysRoleIds"] = JsonSerializer.SerializeToNode(new[] { second.PublicId, second.PublicId });
            if (invalid == "protected-property") payload["creationPending"] = false;
            var status = await fixture.SendAsync(HttpMethod.Put, route, payload.ToJsonString());
            Assert.True(status == HttpStatusCode.BadRequest, invalid + ": " + status + " " + fixture.LastResponseBody);
        }
        var stale = json.DeepClone().AsObject(); stale["sysRoleCollectionVersion"] = JsonSerializer.SerializeToNode(new byte[32]);
        Assert.Equal(HttpStatusCode.Conflict, await fixture.SendAsync(HttpMethod.Put, route, stale.ToJsonString()));
        Assert.Empty(await db.ExecutionQueueItems.AsNoTracking().ToArrayAsync());
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Put, route, json.ToJsonString()));
        var response = JsonNode.Parse(fixture.LastResponseBody)!;
        Assert.NotNull(response["governedTask"]);
        Assert.Equal("Grupo original", response["name"]!.GetValue<string>());
        Assert.True(response["isActive"]!.GetValue<bool>());
        await using var verify = fixture.CreateContext();
        Assert.Equal(1, await verify.ExecutionQueueItems.CountAsync());
        Assert.Equal(3, await verify.ApprovalWorkflows.CountAsync());
        Assert.Equal(first.Id, (await verify.SysGroupRoles.SingleAsync(x => x.SysGroupId == group.Id)).SysRoleId);
    }
}
