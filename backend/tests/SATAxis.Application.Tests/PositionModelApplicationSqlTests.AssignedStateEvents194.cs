using Microsoft.EntityFrameworkCore;
using SATAxis.Application.LaborRoles;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

public sealed partial class PositionModelApplicationSqlTests
{
    public static IEnumerable<object[]> AssignedFormalStates194()
    {
        foreach (var kind in new[] { "Unit", "Position", "LaborRole" })
            foreach (var activating in new[] { false, true })
                foreach (var governed in new[] { false, true }) yield return [kind, activating, governed];
    }

    [LiveSqlServerTheory, MemberData(nameof(AssignedFormalStates194)), Trait("Category", "LiveConnector")]
    public async Task AssignedFormalStateEvents194FinishTheirActualDescendantsAndKeepIndependentAccess(string kind, bool activating, bool governed)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext(); var seed = await SeedAsync(setup); var actors = await ActorsAsync(setup);
        var focus = seed.People[0]; var other = seed.People[1]; var ownerPerson = seed.People[2];
        var owner = new SysUser { Username = "responsable194", Email = "responsable194@example.invalid", PersonId = ownerPerson.Id, IsActive = true };
        var unit = await setup.OrganizationUnits.SingleAsync(x => x.Id == seed.Pairs[0].OrganizationUnitId);
        unit.ResponsiblePersonId = ownerPerson.Id; seed.Position.ResponsiblePersonId = ownerPerson.Id;
        setup.Add(owner); setup.OrganizationUnitPositionLaborRoles.RemoveRange(await setup.OrganizationUnitPositionLaborRoles.ToArrayAsync());
        var access = await AssignedCatalogEvent194Sql.SeedAccessAsync(setup, focus, other);
        var requirement = await setup.LaborRoleTechnicalPermissionRequirements.SingleAsync(x => x.LaborRoleId == seed.Roles[0].Id);
        setup.Remove(requirement); setup.Add(new LaborRoleTechnicalPermissionRequirement { LaborRoleId = seed.Roles[0].Id, TechnicalPermissionId = access.Shared.Id });
        await AssignAsync(setup, seed, 0);
        if (kind == "Unit") unit.Status = activating ? "Inactive" : "Active";
        else if (kind == "Position") seed.Position.Status = activating ? "Inactive" : "Active";
        else seed.Roles[0].Status = activating ? "Inactive" : "Active";
        await setup.SaveChangesAsync();
        await AssignedCatalogEvent194Sql.PoliciesAsync(setup, kind == "Unit" ? nameof(OrganizationUnit) : kind, governed);
        var actor = new Actor(actors.Requester); await using var db = new SataxisDbContext(fixture.Options, actor);
        var actions = new AccessChangeTaskApplicationService(db, actor); var queue = new ExecutionQueueService(db, actor);
        var positions = Models(db, actor); var units = new OrganizationTreeAdministrationService(db, null!, actions, PartialUpdateSqlFixture.Audit(db));
        var impact = new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), new EffectiveAccessCalculationService(db), null!,
            AgileGovernedLifecycleRuntimeTests.RecipientAccessWithoutExternalEffects(), modelTasks: actions);
        var handler = new AccessImpactQueueJobHandler(impact, new AccessImpactPopulationQuery(db), null!, null!, null!, null!, null!,
            executionQueue: queue, positionModels: positions, organizationUnits: units, sodActivationGuard: new SoDActivationGuard(db));
        var status = activating ? "Active" : "Inactive";
        if (kind == "Unit")
        {
            var request = await FormalUnitRequestAsync(db, seed, status: status);
            Assert.Equal(UseCaseHttpStatus.Accepted, (await units.UpdateAsync("unit", unit.PublicId, request with { ResponsiblePersonId = ownerPerson.PublicId })).Status);
        }
        else if (kind == "Position")
        {
            var current = (await positions.GetAsync(seed.Position.PublicId))!;
            await positions.SaveAsync(current.Id, new(current.Code, current.Name, current.Description, current.Criticality, status,
                current.LaborRoles.Select(x => x.Id).ToArray(), current.RowVersion, "Motivo privado 194") { ResponsiblePersonId = ownerPerson.PublicId });
        }
        else
        {
            var models = new LaborRoleModelService(db, new TechnicalAccessCatalogService(db), PartialUpdateSqlFixture.Audit(db), actions, new AccessImpactPopulationQuery(db), null!);
            var current = (await models.GetAsync(seed.Roles[0].PublicId))!;
            await models.SaveAsync(current.Id, PutLaborRoleModelRequest.From(current).ToSaveRequest() with { Status = status, Reason = "Motivo privado 194" });
        }
        var root = await db.ExecutionQueueItems.SingleAsync();
        var recipients = kind == "LaborRole" ? new[] { actors.Requester.Id } : [actors.Requester.Id, owner.Id];
        await AssignedCatalogEvent194Sql.FinishAsync(db, fixture, queue, handler, actions, root, focus, other, access, recipients, output, kind, activating, governed);
        await using var verify = fixture.CreateContext();
        var savedStatus = kind switch
        {
            "Unit" => await verify.OrganizationUnits.Where(x => x.Id == unit.Id).Select(x => x.Status).SingleAsync(),
            "Position" => await verify.Positions.Where(x => x.Id == seed.Position.Id).Select(x => x.Status).SingleAsync(),
            _ => await verify.LaborRoles.Where(x => x.Id == seed.Roles[0].Id).Select(x => x.Status).SingleAsync()
        };
        Assert.Equal(status, savedStatus);
    }
}
