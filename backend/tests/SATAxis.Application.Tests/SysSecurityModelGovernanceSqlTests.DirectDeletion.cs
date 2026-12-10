using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Api.Security;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Auth;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class SysSecurityModelGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task DirectModelChangeDeletionSecurity()
    {
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        SysUser requester = null!;
        await using var fixture = new PartialUpdateSqlFixture
        {
            AdditionalControllers = [typeof(SysGroupsController), typeof(SysRolesController)],
            ConfigureServices = services =>
            {
                services.AddHttpContextAccessor();
                services.AddTransient(provider => new SysGroupsController(Security(provider), null!, null!));
                services.AddTransient(provider => new SysRolesController(Security(provider), null!, null!));
            }
        };
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var audit = PartialUpdateSqlFixture.Audit(db);
        var seed = await SeedAsync(db);
        requester = seed.Requester;
        await fixture.StartAsync(provider =>
        {
            var context = provider.GetRequiredService<SataxisDbContext>();
            var writer = PartialUpdateSqlFixture.Audit(context);
            var actor = User(provider);
            var tasks = new AccessChangeTaskApplicationService(context, actor, audit: writer);
            var users = new SysUserSecurityAssignmentService(new EfApplicationDataSession(context), writer, new Pbkdf2PasswordHasher(), actor, tasks);
            return new SysUsersController(users, null!, null!);
        });
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        var decisions = new AccessChangeTaskApplicationService(db, new Actor(seed.Approver), audit: audit);
        var group = await Save<SysGroupResponse>(HttpMethod.Post, "/api/sysgroups",
            new SaveSysGroupRequest("GRUPO_BAJA", "Grupo para retirar", "", SysGroupSources.Internal, "", true) { OperationReason = TestOperationReason });
        await Approve(group.GovernedTask!);
        var user = await Save<SysUserResponse>(HttpMethod.Post, "/api/sysusers",
            new SaveSysUserRequest("baja", "baja@example.invalid", "Baja", SysUserTypes.ExternalAd, true, null) { OperationReason = TestOperationReason });
        Assert.Equal("Applied", user.GovernedTask!.ApplicationStatus);
        var role = await Save<SysRoleResponse>(HttpMethod.Post, "/api/sysroles",
            new SaveSysRoleRequest("ROL_BAJA", "Rol para retirar", "", "{}", true) { OperationReason = TestOperationReason });
        await Approve(role.GovernedTask!);
        var roleRoute = $"/api/sysroles/{role.Id:D}";
        var current = (await fixture.Client.GetFromJsonAsync<SysRoleResponse>(roleRoute))!;
        var put = JsonSerializer.SerializeToNode(PutSysRoleRequest.From(current), json)!.AsObject();
        put["name"] = "Rol actualizado";
        put["operationReason"] = TestOperationReason;
        var changed = await Save<SysRoleResponse>(HttpMethod.Put, roleRoute, put);
        Assert.Equal(current.Name, changed.Name);
        await Approve(changed.GovernedTask!);
        current = (await fixture.Client.GetFromJsonAsync<SysRoleResponse>(roleRoute))!;
        Assert.Equal("Rol actualizado", current.Name);
        var disabled = await Save<SysRoleResponse>(HttpMethod.Patch, roleRoute,
            new { rowVersion = current.RowVersion, changes = new { isActive = false }, operationReason = TestOperationReason });
        Assert.True(disabled.IsActive);
        await Approve(disabled.GovernedTask!);
        Assert.False((await fixture.Client.GetFromJsonAsync<SysRoleResponse>(roleRoute))!.IsActive);

        var removed = await Delete("sysusers", user.Id);
        Assert.Equal("Applied", removed.ApplicationStatus);
        await Approve(await Delete("sysgroups", group.Id));
        await Approve(await Delete("sysroles", role.Id));
        Assert.True(await db.SysGroups.AsNoTracking().IgnoreQueryFilters().AnyAsync(x => x.PublicId == group.Id && x.IsDeleted));
        Assert.True(await db.SysRoles.AsNoTracking().IgnoreQueryFilters().AnyAsync(x => x.PublicId == role.Id && x.IsDeleted));
        Assert.True(await db.SysUsers.AsNoTracking().IgnoreQueryFilters().AnyAsync(x => x.PublicId == user.Id && x.IsDeleted));
        await using var verify = fixture.CreateContext();
        Assert.False(await verify.ExecutionQueueItems.AnyAsync(x => x.JobType != ExecutionQueueTypes.Notification));
        var requests = await verify.ModelChangeRequests.Include(x => x.Snapshot).ToArrayAsync();
        Assert.Equal(8, requests.Length);
        Assert.All(requests, request =>
        {
            Assert.Equal("Applied", request.Status);
            Assert.NotNull(request.Snapshot.EffectiveJson);
            Assert.Null(request.Snapshot.ApplicationCheckpointJson);
        });

        LocalModelChangeTestActor User(IServiceProvider provider)
        {
            var http = new CurrentSysUserService(provider.GetRequiredService<IHttpContextAccessor>());
            return new(requester) { ModelSubmissionKey = http.ModelSubmissionKey };
        }
        SysSecurityCatalogService Security(IServiceProvider provider)
        {
            var context = provider.GetRequiredService<SataxisDbContext>();
            var writer = PartialUpdateSqlFixture.Audit(context);
            var tasks = new AccessChangeTaskApplicationService(context, User(provider), audit: writer);
            return new(new EfApplicationDataSession(context), writer, tasks);
        }
        async Task<AccessChangeTaskDto> Delete(string collection, Guid id)
        {
            var status = await fixture.SendAsync(HttpMethod.Delete, $"/api/{collection}/{id:D}",
                JsonSerializer.Serialize(new { operationReason = TestOperationReason }));
            Assert.True(status is HttpStatusCode.OK or HttpStatusCode.Accepted, fixture.LastResponseBody);
            var task = JsonSerializer.Deserialize<AccessChangeTaskDto>(fixture.LastResponseBody, json)!;
            Assert.Null(task.WorkerJobId);
            return task;
        }
        async Task<T> Save<T>(HttpMethod method, string route, object body)
        {
            var status = await fixture.SendAsync(method, route, JsonSerializer.Serialize(body, json));
            Assert.True(status is HttpStatusCode.OK or HttpStatusCode.Created or HttpStatusCode.Accepted, $"{method} {route} devolvió {(int)status}. {fixture.LastResponseBody}");
            return JsonSerializer.Deserialize<T>(fixture.LastResponseBody, json)!;
        }
        async Task Approve(AccessChangeTaskDto task)
        {
            Assert.Equal("PendingApproval", task.ApplicationStatus);
            var flows = await db.ApprovalWorkflows.AsNoTracking().Where(x => x.SourceId == task.Id).ToArrayAsync();
            Assert.NotEmpty(flows);
            foreach (var flow in flows)
            {
                var approved = await decisions.ApproveAsync(task.Id, new("Revisado", flow.PublicId));
                Assert.Equal(UseCaseHttpStatus.Ok, approved.Status);
            }
            Assert.Equal("Applied", (await decisions.GetByIdAsync(task.Id))!.ApplicationStatus);
        }
    }
}
