using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Api.Security;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Auth;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class BusinessApplicationDefinitionSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CombinedTechnicalDefinitionRequiresAllGrantsAndExecutesAfterApproval()
    {
        await using var fixture = new PartialUpdateSqlFixture
        {
            ConfigureServices = services =>
            {
                services.AddHttpContextAccessor();
                services.AddScoped<ICurrentSysUserService, CurrentSysUserService>();
                services.AddScoped<IResourcePermissionEvaluator, ResourcePermissionEvaluator>();
                services.AddScoped<IBusinessApplicationDefinitionService>(provider =>
                {
                    var db = provider.GetRequiredService<SataxisDbContext>();
                    var actor = provider.GetRequiredService<ICurrentSysUserService>();
                    var authorization = provider.GetRequiredService<IResourcePermissionEvaluator>();
                    var audit = PartialUpdateSqlFixture.Audit(db);
                    var tasks = new AccessChangeTaskApplicationService(db, actor, audit: audit);
                    var population = new AccessImpactPopulationQuery(db);
                    return new BusinessApplicationDefinitionService(db,
                        new BusinessApplicationManagementService(db, audit, tasks, population, authorization),
                        new TechnicalAccessModelService(db, new TechnicalAccessCatalogService(db), audit, tasks, population, authorization),
                        new TechnicalCatalogLifecycleService(db, audit, tasks, population));
                });
            },
            ApplyPublicIdentifierResponseFilter = true
        };
        await fixture.InitializeAsync();
        var connector = await SeedConnectorAsync(fixture);
        var definition = Request(connector);
        await using var db = fixture.CreateContext();
        var initial = (await Definitions(db).SaveAsync(null, definition with { Permissions = [], Roles = [] })).Application;
        foreach (var pending in await db.ExecutionQueueItems.Select(task => task.Id).ToArrayAsync())
            await ApplyAsync(fixture, pending);
        db.ChangeTracker.Clear();
        var application = await db.BusinessApplications.AsNoTracking().SingleAsync();
        Assert.Equal(initial.PublicId, application.PublicId);
        var (requester, approver) = await ActorsAsync(db);
        var editorRole = new SysRole { Code = "EDITOR_DEFINICION_TECNICA", Name = "Editor de definición técnica" };
        db.Add(editorRole);
        await db.SaveChangesAsync();
        var approverRole = await db.SysUserRoles.Where(link => link.SysUserId == approver.Id).Select(link => link.SysRoleId).SingleAsync();
        string[] grants = [BusinessApplicationPermissions.Read, TechnicalRolePermissions.Read, TechnicalRolePermissions.Create,
            TechnicalRolePermissions.ChangeTechnicalComposition, TechnicalPermissionPermissions.Read];
        db.AddRange(grants.Select(key => new SysRoleResourcePermission { SysRoleId = editorRole.Id, PermissionKey = key }));
        db.AddRange(new SysUserRole { SysUserId = requester.Id, SysRoleId = editorRole.Id },
            ApplicationPolicy(nameof(TechnicalRole), ExecutionOperationTypes.Create, approver),
            ApplicationPolicy(nameof(TechnicalPermission), ExecutionOperationTypes.Create, approver));
        await db.SaveChangesAsync();
        var existingJobs = await db.ExecutionQueueItems.Select(item => item.Id).ToArrayAsync();

        var request = definition with { Application = definition.Application with { ConnectorIds = null },
            RowVersion = Convert.ToBase64String(application.RowVersion), Roles = [definition.Roles[1]] };
        await StartAsync(fixture);
        fixture.SetRole(editorRole.Code);
        fixture.SetUser(requester.PublicId);
        Task<HttpStatusCode> PreviewAsync() => fixture.SendAsync(HttpMethod.Post,
            $"/api/applications/{application.PublicId}/definition/approval-preview", JsonSerializer.Serialize(request, Json));
        Assert.Equal(HttpStatusCode.Forbidden, await PreviewAsync());
        Assert.Equal(HttpStatusCode.Forbidden, await SendAsync(fixture, application.PublicId, request));
        Assert.Equal(existingJobs.Order(), (await db.ExecutionQueueItems.Select(item => item.Id).ToArrayAsync()).Order());
        Assert.Empty(await db.TechnicalRoles.IgnoreQueryFilters().ToListAsync());
        Assert.Empty(await db.TechnicalPermissions.IgnoreQueryFilters().ToListAsync());

        var createPermission = new SysRoleResourcePermission { SysRoleId = editorRole.Id, PermissionKey = TechnicalPermissionPermissions.Create };
        db.Add(createPermission);
        await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.OK, await PreviewAsync());
        Assert.Equal(HttpStatusCode.OK, await SendAsync(fixture, application.PublicId, request));
        var task = await db.ExecutionQueueItems.AsNoTracking().SingleAsync(item => !existingJobs.Contains(item.Id));
        using (var payload = JsonDocument.Parse(task.PayloadJson))
            Assert.Equal(grants.Append(TechnicalPermissionPermissions.Create).Order(StringComparer.Ordinal),
                payload.RootElement.GetProperty(ResourcePermissionApprovalGuard.PayloadProperty).Deserialize<string[]>()!.Order(StringComparer.Ordinal));
        var flows = await db.ApprovalWorkflows.AsNoTracking().Where(flow => flow.SourceId == task.PublicId).OrderBy(flow => flow.Id).ToArrayAsync();
        Assert.Equal(2, flows.Length);
        var decisions = new AccessChangeTaskApplicationService(db, new ApplicationActor(approver));
        Assert.Equal(UseCaseHttpStatus.Ok, (await decisions.ApproveAsync(task.PublicId, new("Primer ámbito", flows[0].PublicId))).Status);
        db.Remove(createPermission);
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<ResourceVersionConflictException>(() =>
            decisions.ApproveAsync(task.PublicId, new("Segundo ámbito", flows[1].PublicId)));
        Assert.Empty(await db.TechnicalRoles.ToListAsync());
        Assert.Empty(await db.TechnicalPermissions.ToListAsync());

        var restored = new SysRoleResourcePermission { SysRoleId = editorRole.Id, PermissionKey = TechnicalPermissionPermissions.Create };
        db.Add(restored);
        await db.SaveChangesAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await decisions.ApproveAsync(task.PublicId, new("Segundo ámbito", flows[1].PublicId))).Status);
        db.Remove(restored);
        await db.SaveChangesAsync();
        await ApplyAsync(fixture, task.Id);
        var role = await db.TechnicalRoles.AsNoTracking().SingleAsync();
        var permission = await db.TechnicalPermissions.AsNoTracking().SingleAsync();
        var relation = await db.TechnicalRolePermissions.AsNoTracking().SingleAsync();
        Assert.Equal((role.Id, permission.Id), (relation.TechnicalRoleId, relation.TechnicalPermissionId));
        Assert.Equal(application.Name, (await db.BusinessApplications.AsNoTracking().SingleAsync()).Name);
    }
}
