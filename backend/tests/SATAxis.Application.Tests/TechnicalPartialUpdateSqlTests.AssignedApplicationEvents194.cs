using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

public sealed partial class TechnicalPartialUpdateSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false, false), InlineData(false, true), InlineData(true, false), InlineData(true, true)]
    public async Task AssignedApplicationStateEvent194ClosesItsActualAccessScopeAndKeepsOtherApplications(bool activating, bool governed)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await SeedAsync(fixture);
        await using var setup = fixture.CreateContext(); var actors = await TechnicalNoticeActors194Async(setup);
        var focus = new Person { EmployeeNumber = "APP-ALCANZADA194", FirstName = "Persona", LastName = "Alcanzada" };
        var other = new Person { EmployeeNumber = "APP-AJENA194", FirstName = "Persona", LastName = "Ajena" };
        setup.AddRange(focus, other); await setup.SaveChangesAsync();
        var access = await AssignedCatalogEvent194Sql.SeedAccessAsync(setup, focus, other);
        var app = await setup.BusinessApplications.SingleAsync(x => x.Id == access.Shared.BusinessApplicationId);
        app.FunctionalOwnerPersonId = actors.Owner.PersonId; app.TechnicalOwnerPersonId = actors.Requester.PersonId;
        app.Status = activating ? "Inactive" : "Active";
        var independent = new BusinessApplication { Code = "APP-INDEPENDIENTE194", Name = "Aplicación fuera del cambio" };
        setup.Add(independent); await setup.SaveChangesAsync();
        access.Unrelated.BusinessApplicationId = independent.Id;
        (await setup.TechnicalAccessResources.SingleAsync(x => x.Id == access.Unrelated.TechnicalAccessResourceId)).BusinessApplicationId = independent.Id;
        var destination = new BusinessApplicationConnector { BusinessApplicationId = independent.Id, ConnectorId = access.Shared.ConnectorId };
        setup.Add(destination); await setup.SaveChangesAsync();
        foreach (var person in new[] { focus, other })
        {
            var identity = await setup.AccountTechnicalConnections.SingleAsync(x => x.Account!.PersonId == person.Id);
            setup.Add(new ApplicationConnectorAccountRecipient { PersonId = person.Id, AccountTechnicalConnectionId = identity.Id, BusinessApplicationConnectorId = destination.Id });
        }
        await AssignedCatalogEvent194Sql.PoliciesAsync(setup, nameof(BusinessApplication), governed);
        var assignmentCount = await setup.PersonAdditionalLaborRoleAssignments.CountAsync();
        var actor = new GovernanceActor(actors.Requester); await using var db = new SataxisDbContext(fixture.Options, actor);
        var actions = new AccessChangeTaskApplicationService(db, actor, audit: PartialUpdateSqlFixture.Audit(db));
        var queue = new ExecutionQueueService(db, actor); var population = new AccessImpactPopulationQuery(db);
        var service = new BusinessApplicationManagementService(db, PartialUpdateSqlFixture.Audit(db), actions, population);
        var before = await new EffectiveAccessCalculationService(db).CalculateAsync(focus.Id, DateTimeOffset.UtcNow);
        Assert.Equal(!activating, before!.Permissions.Any(x => x.AccessId == access.Shared.Id && x.Expected));
        Assert.Contains(before.Permissions, x => x.AccessId == access.Unrelated.Id && x.Expected);
        var node = JsonSerializer.SerializeToNode(PutBusinessApplicationRequest.From((await service.GetAsync(app.PublicId))!), Json)!;
        node["status"] = activating ? "Active" : "Inactive"; node["operationReason"] = "Cambio privado de Aplicación asignada";
        Assert.NotNull(await service.UpdateAsync(app.PublicId, node.Deserialize<PutBusinessApplicationRequest>(Json)!));
        var root = Assert.Single(await db.ExecutionQueueItems.ToArrayAsync());
        var impact = new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), new EffectiveAccessCalculationService(db), null!,
            AgileGovernedLifecycleRuntimeTests.RecipientAccessWithoutExternalEffects(), modelTasks: actions);
        var handler = new AccessImpactQueueJobHandler(impact, population, null!, null!, null!, null!, null!, executionQueue: queue,
            businessApplications: service, sodActivationGuard: new SoDActivationGuard(db));
        await AssignedCatalogEvent194Sql.FinishAsync(db, fixture, queue, handler, actions, root, focus, other, access,
            [actors.Requester.Id, actors.Owner.Id], assignedEvents194Output, "Application", activating, governed, expectedShared: activating);
        await using var verify = fixture.CreateContext();
        Assert.Equal(assignmentCount, await verify.PersonAdditionalLaborRoleAssignments.CountAsync());
        Assert.Equal("Active", (await verify.BusinessApplications.SingleAsync(x => x.Id == independent.Id)).Status);
        Assert.Equal(activating ? "Active" : "Inactive", (await verify.BusinessApplications.SingleAsync(x => x.Id == app.Id)).Status);
    }
}
