using Microsoft.EntityFrameworkCore;
using SATAxis.Application.LaborRoles;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

public sealed partial class PositionModelApplicationSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("AddPermission", false), InlineData("AddPermission", true)]
    [InlineData("RemovePermission", false), InlineData("RemovePermission", true)]
    [InlineData("ReplacePermission", false), InlineData("ReplacePermission", true)]
    [InlineData("ReplaceRole", false), InlineData("ReplaceRole", true)]
    public async Task AssignedLaborCompositionEvents194WaitForTheirWorkerAndProtectOtherOrigins(string variant, bool governed)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext(); var seed = await SeedAsync(setup); var actors = await ActorsAsync(setup);
        var focus = seed.People[0]; var other = seed.People[1]; var subject = seed.Roles[0];
        var definition = await AssignedCompositionEvent194Sql.SeedAsync(setup, focus, other, variant);
        setup.LaborRoleTechnicalPermissionRequirements.RemoveRange(await setup.LaborRoleTechnicalPermissionRequirements.Where(x => x.LaborRoleId == subject.Id).ToArrayAsync());
        foreach (var id in definition.BeforePermissions)
            setup.Add(new LaborRoleTechnicalPermissionRequirement { LaborRoleId = subject.Id, TechnicalPermissionId = id == definition.Access.Shared.PublicId ? definition.Access.Shared.Id : definition.Added.Id });
        foreach (var _ in definition.BeforeRoles)
            setup.Add(new LaborRoleTechnicalRoleRequirement { LaborRoleId = subject.Id, TechnicalRoleId = definition.BeforeRole.Id });
        setup.Add(new PersonAdditionalLaborRoleAssignment { PersonId = focus.Id, LaborRoleId = subject.Id, ValidFrom = DateTimeOffset.UtcNow.AddYears(-1) });
        await setup.SaveChangesAsync(); await AssignedCatalogEvent194Sql.PoliciesAsync(setup, nameof(LaborRole), governed);
        var actor = new Actor(actors.Requester); await using var db = new SataxisDbContext(fixture.Options, actor);
        var actions = new AccessChangeTaskApplicationService(db, actor); var queue = new ExecutionQueueService(db, actor);
        var model = new LaborRoleModelService(db, new TechnicalAccessCatalogService(db), PartialUpdateSqlFixture.Audit(db), actions, new AccessImpactPopulationQuery(db), null!);
        var impact = new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), new EffectiveAccessCalculationService(db), null!,
            AgileGovernedLifecycleRuntimeTests.RecipientAccessWithoutExternalEffects(), modelTasks: actions);
        var handler = new AccessImpactQueueJobHandler(impact, new AccessImpactPopulationQuery(db), null!, null!, null!, null!, null!,
            executionQueue: queue, sodActivationGuard: new SoDActivationGuard(db));
        var current = (await model.GetAsync(subject.PublicId))!;
        await model.SaveAsync(current.Id, PutLaborRoleModelRequest.From(current).ToSaveRequest() with
            { TechnicalRoleIds = definition.AfterRoles, TechnicalPermissionIds = definition.AfterPermissions, Reason = "Motivo privado 194" });
        var root = await db.ExecutionQueueItems.SingleAsync();
        await AssignedCatalogEvent194Sql.FinishAsync(db, fixture, queue, handler, actions, root, focus, other, definition.Access,
            [actors.Requester.Id], output, "LaborRole", false, governed);
        await using var verify = fixture.CreateContext();
        await AssignedCompositionEvent194Sql.VerifyAddedAsync(verify, focus, definition, variant);
        Assert.Equal(definition.AfterPermissions.Order(), await verify.LaborRoleTechnicalPermissionRequirements.Where(x => x.LaborRoleId == subject.Id)
            .Join(verify.TechnicalPermissions, x => x.TechnicalPermissionId, p => p.Id, (_, p) => p.PublicId).OrderBy(x => x).ToArrayAsync());
        Assert.Equal(definition.AfterRoles.Order(), await verify.LaborRoleTechnicalRoleRequirements.Where(x => x.LaborRoleId == subject.Id)
            .Join(verify.TechnicalRoles, x => x.TechnicalRoleId, r => r.Id, (_, r) => r.PublicId).OrderBy(x => x).ToArrayAsync());
    }
}
