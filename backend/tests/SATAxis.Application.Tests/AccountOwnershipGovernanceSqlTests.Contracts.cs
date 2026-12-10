using System.Data;
using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AccountOwnershipGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ManualOwnershipHttpRequiresTheReadVersionAndRejectsUnknownAuthority()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); Seeded data;
        await using (var setup = fixture.CreateContext()) data = await SeedAsync(setup, false);
        await fixture.StartAsync(provider =>
        {
            var db = provider.GetRequiredService<SATAxis.Infrastructure.Data.SataxisDbContext>();
            return new AccountsController(null!, null!, Service(db, data), new AccessCatalogPublicBoundaryService(db));
        });
        var route = $"/api/accounts/{data.Account.PublicId}/linkperson";
        var body = JsonSerializer.Serialize(new { personId = data.Next.PublicId, rowVersion = data.Account.RowVersion });
        Assert.Equal(HttpStatusCode.Unauthorized, await fixture.SendAsync(HttpMethod.Post, route, body));
        fixture.SetRole(SysRoleCodes.Auditor);
        Assert.Equal(HttpStatusCode.Forbidden, await fixture.SendAsync(HttpMethod.Post, route, body));
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Post, route, JsonSerializer.Serialize(new { personId = data.Next.PublicId })));
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Post, route,
            JsonSerializer.Serialize(new { personId = data.Next.PublicId, rowVersion = data.Account.RowVersion, requiredApprovalCount = 0 })));
        await using (var concurrent = fixture.CreateContext())
        {
            (await concurrent.Accounts.SingleAsync()).Notes = "Cambió desde su lectura"; await concurrent.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.Conflict, await fixture.SendAsync(HttpMethod.Post, route, body));
        await using (var read = fixture.CreateContext())
        {
            Assert.Empty(await read.ExecutionQueueItems.ToArrayAsync());
            body = JsonSerializer.Serialize(new { personId = data.Next.PublicId, rowVersion = (await read.Accounts.SingleAsync()).RowVersion });
        }
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Post, route, body));
        await using var verify = fixture.CreateContext(); Assert.Single(await verify.ExecutionQueueItems.ToArrayAsync());
        Assert.Equal(data.Previous.Id, (await verify.Accounts.SingleAsync()).PersonId);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ManualOwnershipUnlinkHttpRequiresAVersionAndKeepsTheEffectiveOwner()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); Seeded data;
        await using (var setup = fixture.CreateContext()) data = await SeedAsync(setup, false);
        await fixture.StartAsync(provider =>
        {
            var db = provider.GetRequiredService<SATAxis.Infrastructure.Data.SataxisDbContext>();
            return new AccountsController(null!, null!, Service(db, data), new AccessCatalogPublicBoundaryService(db));
        });
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        var route = $"/api/accounts/{data.Account.PublicId}/unlinkperson";
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Post, route, "{}"));
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Post, route, JsonSerializer.Serialize(new { rowVersion = data.Account.RowVersion })));
        await AssertOriginalAsync(fixture, data);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ManualOwnershipScopeKeepsOnlyFrozenConnectorsEvenWhenAConnectionIsShared()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db, false);
        var firstApplication = new BusinessApplication { Code = "APP-A", Name = "Aplicación A" };
        var otherApplication = new BusinessApplication { Code = "APP-B", Name = "Aplicación B" };
        var labor = new LaborRole { Code = "OWN", Name = "Rol Laboral" };
        db.AddRange(firstApplication, otherApplication, labor); await db.SaveChangesAsync();
        var firstRole = new TechnicalRole { Code = "ROL-A", Name = "Rol A", ConnectorId = data.First.Id,
            BusinessApplicationId = firstApplication.Id, MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement,
            DefaultTargetScope = TechnicalRoleOperationTargetScopes.RoleOnly };
        var otherRole = new TechnicalRole { Code = "ROL-B", Name = "Rol B", ConnectorId = data.Other.Id,
            BusinessApplicationId = otherApplication.Id, MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement,
            DefaultTargetScope = TechnicalRoleOperationTargetScopes.RoleOnly };
        db.AddRange(firstRole, otherRole, new PersonAdditionalLaborRoleAssignment { PersonId = data.Next.Id, LaborRoleId = labor.Id });
        await db.SaveChangesAsync();
        db.AddRange(new LaborRoleTechnicalRoleRequirement { LaborRoleId = labor.Id, TechnicalRoleId = firstRole.Id },
            new LaborRoleTechnicalRoleRequirement { LaborRoleId = labor.Id, TechnicalRoleId = otherRole.Id });
        await db.SaveChangesAsync();
        var service = Service(db, data); await service.LinkPersonAsync(data.Account.PublicId, data.Next.PublicId,
            operationReason: "Asignar la nueva titularidad de la Cuenta");
        var task = await db.ExecutionQueueItems.SingleAsync(); var scopes = new PolicyAccessReconciliationScopeService(db);
        var scope = await scopes.ForAccountOwnershipChangeAsync(data.Next.Id, data.Account.Id, task.PayloadJson, default, requireAppliedOwnership: false);
        Assert.Equal(new[] { firstRole.Id }, scope.RequestedTechnicalRoleIds);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        Assert.Equal(OperationStatus.Success, (await ApplyAsync(db, service, task)).Status);
        task.Status = ExecutionQueueStatuses.Completed; task.FinishedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
        db.Add(new AccountTechnicalConnection { AccountId = data.Account.Id, ConnectorId = data.Other.Id, TechnicalConnectionId = data.Connection.Id });
        await db.SaveChangesAsync();
        scope = await scopes.ForAccountOwnershipChangeAsync(data.Next.Id, data.Account.Id, task.PayloadJson, default);
        Assert.Equal(new[] { firstRole.Id }, scope.RequestedTechnicalRoleIds);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ManualOwnershipRegistrationAllowsAnotherWorkersHeartbeatBeforeCommit()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        Seeded data; long parentId; const string worker = "Worker de observación";
        await using (var setup = fixture.CreateContext())
        {
            data = await SeedAsync(setup, false);
            var parent = new ExecutionQueueItem { JobType = ExecutionQueueTypes.CertificationCampaign, EntityType = nameof(CertificationCampaignRun),
                EntityId = 1, Status = ExecutionQueueStatuses.Running, LockedByWorkerName = worker, LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10) };
            setup.Add(parent); await setup.SaveChangesAsync(); parentId = parent.Id;
        }
        await using var business = fixture.CreateContext();
        await SataxisEfTransaction.ExecuteAsync(business, async ct =>
        {
            Assert.Equal(OperationStatus.Success, (await Service(business, data).LinkPersonAsync(data.Account.PublicId, data.Next.PublicId,
                ct, operationReason: "Asignar la nueva titularidad de la Cuenta")).Status);
            await using var runtime = fixture.CreateContext(); var queue = new ExecutionQueueService(runtime);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await queue.HeartbeatByInternalIdAsync(parentId, worker, TimeSpan.FromMinutes(10), deadline.Token);
            Assert.Equal(40, (await queue.UpdateOwnedProgressByInternalIdAsync(parentId, worker, TimeSpan.FromMinutes(10),
                new(40, 1, 1, "Propuesta registrada"), deadline.Token))!.ProgressPercent);
        }, isolationLevel: IsolationLevel.Serializable);
    }
}
