using Microsoft.EntityFrameworkCore;
using SATAxis.Application.TechnicalAccess;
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
    [InlineData("AddPermission", false), InlineData("AddPermission", true)]
    [InlineData("RemovePermission", false), InlineData("RemovePermission", true)]
    [InlineData("ReplacePermission", false), InlineData("ReplacePermission", true)]
    [InlineData("ReplaceRole", false), InlineData("ReplaceRole", true)]
    public async Task AssignedTechnicalCompositionEvents194PreserveContainersAndWaitForTheirPeople(string variant, bool governed)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); var seed = await SeedAsync(fixture);
        await using var setup = fixture.CreateContext(); var actors = await TechnicalNoticeActors194Async(setup);
        var subject = await setup.TechnicalRoles.SingleAsync(x => x.PublicId == seed.Role);
        var focus = new Person { EmployeeNumber = "ALCANZADA194", FirstName = "Persona", LastName = "Alcanzada" };
        var other = new Person { EmployeeNumber = "AJENA194", FirstName = "Persona", LastName = "Ajena" };
        var source = new LaborRole { Code = "CONSUME194", Name = "Consume el contenedor técnico" };
        setup.AddRange(focus, other, source); await setup.SaveChangesAsync();
        var definition = await AssignedCompositionEvent194Sql.SeedAsync(setup, focus, other, variant);
        var app = await setup.BusinessApplications.SingleAsync(x => x.Id == definition.Access.Shared.BusinessApplicationId);
        app.FunctionalOwnerPersonId = actors.Requester.PersonId; app.TechnicalOwnerPersonId = actors.Owner.PersonId;
        var connector = await setup.Connectors.SingleAsync(x => x.Id == definition.Access.Shared.ConnectorId); connector.TechnicalOwnerPersonId = actors.Owner.PersonId;
        foreach (var id in definition.BeforePermissions)
            setup.Add(new TechnicalRolePermission { TechnicalRoleId = subject.Id, TechnicalPermissionId = id == definition.Access.Shared.PublicId ? definition.Access.Shared.Id : definition.Added.Id });
        foreach (var _ in definition.BeforeRoles)
            setup.Add(new TechnicalRoleComposition { ReceivingTechnicalRoleId = subject.Id, ContributingTechnicalRoleId = definition.BeforeRole.Id });
        setup.AddRange(new LaborRoleTechnicalRoleRequirement { LaborRoleId = source.Id, TechnicalRoleId = subject.Id },
            new PersonAdditionalLaborRoleAssignment { PersonId = focus.Id, LaborRoleId = source.Id, ValidFrom = DateTimeOffset.UtcNow.AddYears(-1) });
        await setup.SaveChangesAsync(); await AssignedCatalogEvent194Sql.PoliciesAsync(setup, nameof(TechnicalRole), governed);
        await using var db = new SataxisDbContext(fixture.Options, new GovernanceActor(actors.Requester));
        var actions = new AccessChangeTaskApplicationService(db, new GovernanceActor(actors.Requester));
        var queue = new ExecutionQueueService(db, new GovernanceActor(actors.Requester)); var model = GovernanceService(db, actors.Requester);
        var impact = new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), new EffectiveAccessCalculationService(db), null!,
            AgileGovernedLifecycleRuntimeTests.RecipientAccessWithoutExternalEffects(), modelTasks: actions);
        var handler = new AccessImpactQueueJobHandler(impact, new AccessImpactPopulationQuery(db), null!, null!, null!, null!, null!,
            executionQueue: queue, technicalModels: model, sodActivationGuard: new SoDActivationGuard(db));
        var current = (await model.GetTechnicalRoleAsync(subject.PublicId))!;
        await model.SaveTechnicalRoleAsync(current.Id, PutTechnicalRoleRequest.From(current).ToSaveRequest() with
            { TechnicalPermissionIds = definition.AfterPermissions, RoleRelations = definition.AfterRoles.Select(id => new TechnicalRoleRelationModel(id)).ToArray(), Reason = "Motivo privado 194" });
        var root = await db.ExecutionQueueItems.SingleAsync();
        await AssignedCatalogEvent194Sql.FinishAsync(db, fixture, queue, handler, actions, root, focus, other, definition.Access,
            [actors.Requester.Id, actors.Owner.Id], assignedEvents194Output, "TechnicalRole", false, governed);
        await using var verify = fixture.CreateContext();
        await AssignedCompositionEvent194Sql.VerifyAddedAsync(verify, focus, definition, variant);
        Assert.Equal(definition.AfterPermissions.Order(), await verify.TechnicalRolePermissions.Where(x => x.TechnicalRoleId == subject.Id)
            .Join(verify.TechnicalPermissions, x => x.TechnicalPermissionId, p => p.Id, (_, p) => p.PublicId).OrderBy(x => x).ToArrayAsync());
        Assert.Equal(definition.AfterRoles.Order(), await verify.TechnicalRoleCompositions.Where(x => x.ReceivingTechnicalRoleId == subject.Id)
            .Join(verify.TechnicalRoles, x => x.ContributingTechnicalRoleId, r => r.Id, (_, r) => r.PublicId).OrderBy(x => x).ToArrayAsync());
    }
}
