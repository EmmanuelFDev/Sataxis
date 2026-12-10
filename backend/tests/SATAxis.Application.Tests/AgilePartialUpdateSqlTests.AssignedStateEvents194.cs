using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Agile;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

public sealed partial class AgilePartialUpdateSqlTests
{
    public static IEnumerable<object[]> AssignedAgileStates194()
    {
        foreach (var kind in new[] { "Tribe", "Squad", "Chapter", "Guild", "Role", "Configuration" })
            foreach (var activating in new[] { false, true })
                foreach (var governed in new[] { false, true }) yield return [kind, activating, governed];
    }

    [LiveSqlServerTheory, MemberData(nameof(AssignedAgileStates194)), Trait("Category", "LiveConnector")]
    public async Task AssignedAgileStateEvents194FinishTheirActualDescendantsWithoutTouchingOtherOrigins(string kind, bool activating, bool governed)
        => await VerifyAssignedAgileStateEvents194Async(kind, activating, governed, false);

    private async Task VerifyAssignedAgileStateEvents194Async(string kind, bool activating, bool governed, bool deleting)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); var seeds = await SeedAsync(fixture);
        await using var setup = fixture.CreateContext(); var (requester, _) = await DecisionActorsAsync(setup);
        var structureKind = kind is "Role" or "Configuration" ? "Chapter" : kind;
        var structure = seeds.Single(x => x.Kind == structureKind); var role = seeds.Single(x => x.Kind == "Role");
        var focus = new Person { EmployeeNumber = "ALCANZADA194", FirstName = "Persona", LastName = "Alcanzada" };
        var other = new Person { EmployeeNumber = "AJENA194", FirstName = "Persona", LastName = "Ajena" };
        setup.AddRange(focus, other); await setup.SaveChangesAsync();
        var access = await AssignedCatalogEvent194Sql.SeedAccessAsync(setup, focus, other);
        if (deleting && kind == "Tribe")
        {
            // La Tribe admite asignación directa; no admite borrar sus Squads en cascada.
            var independent = new AgileTribe { Code = "TRIBE-AJENA194", Name = "Tribe ajena a la baja" };
            setup.Add(independent); await setup.SaveChangesAsync();
            (await setup.AgileSquads.SingleAsync()).TribeId = independent.Id;
            await setup.SaveChangesAsync();
        }
        var config = new AgileStructureRoleConfiguration { StructureType = structureKind, AgileRoleId = role.Id, Status = "Activo",
            TribeId = structureKind == "Tribe" ? structure.Id : null, SquadId = structureKind == "Squad" ? structure.Id : null,
            ChapterId = structureKind == "Chapter" ? structure.Id : null, GuildId = structureKind == "Guild" ? structure.Id : null };
        var assignment = new PersonAgileRoleAssignment { PersonId = focus.Id, StructureType = structureKind, AgileRoleId = role.Id,
            TribeId = config.TribeId, SquadId = config.SquadId, ChapterId = config.ChapterId, GuildId = config.GuildId,
            StartDate = DateTimeOffset.UtcNow.AddYears(-1), Status = "Activo", AssignmentMode = "Permanente" };
        setup.AddRange(config, assignment); await setup.SaveChangesAsync();
        setup.Add(new AgileStructureRoleTechnicalPermission { AgileStructureRoleConfigurationId = config.Id, TechnicalPermissionId = access.Shared.Id });
        var owners = await setup.Persons.Where(p => p.EmployeeNumber.StartsWith("P")).OrderBy(p => p.EmployeeNumber).ToArrayAsync();
        var users = owners.Select((p, i) => new SysUser { Username = "responsable194-" + i, PersonId = p.Id,
            Email = "responsable194-" + i + "@example.invalid", IsActive = true }).ToArray();
        setup.AddRange(users);
        if (kind == "Configuration") config.Status = activating ? "Inactivo" : "Activo";
        else SetDecisionRootStatus(await EntityAsync(setup, seeds.Single(x => x.Kind == kind)), activating ? "Inactivo" : "Activo");
        await setup.SaveChangesAsync();
        var entityType = kind == "Configuration" ? nameof(AgileStructureRoleConfiguration) : "Agile" + kind;
        await AssignedCatalogEvent194Sql.PoliciesAsync(setup, entityType, governed);
        if (deleting && kind == "Configuration")
        {
            await ExplicitGovernanceTestPolicies.ImmediateAsync(setup, nameof(AgileRole));
            foreach (var policy in await setup.ActionGovernancePolicies.Where(x => x.EntityType == nameof(AgileRole)
                         && x.OperationType == "RemoveStructureRole").ToArrayAsync())
                policy.ExecutionMode = governed ? ActionExecutionModes.Governed : ActionExecutionModes.Immediate;
            await setup.SaveChangesAsync();
        }
        var ownerIndexes = structureKind switch { "Tribe" => new[] { 0 }, "Squad" => [1, 2, 5], "Chapter" => [3], _ => [4] };
        var recipients = new[] { requester.Id }.Concat(ownerIndexes.Select(i => users[i].Id)).ToArray();
        await using var db = new SataxisDbContext(fixture.Options, new DecisionActor(requester));
        var model = DecisionService(db, requester); var actions = new AccessChangeTaskApplicationService(db, new DecisionActor(requester));
        var queue = new ExecutionQueueService(db, new DecisionActor(requester));
        var impact = new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), new EffectiveAccessCalculationService(db), null!,
            AgileGovernedLifecycleRuntimeTests.RecipientAccessWithoutExternalEffects(), modelTasks: actions);
        var handler = new AccessImpactQueueJobHandler(impact, new AccessImpactPopulationQuery(db), null!, null!, null!, null!, null!,
            executionQueue: queue, agileEnterprise: model, sodActivationGuard: new SoDActivationGuard(db));
        Assert.Equal(!activating, await AgileEffectiveAssignmentQuery.At(db, DateTimeOffset.UtcNow).AnyAsync(x => x.Id == assignment.Id));
        var status = activating ? "Activo" : "Inactivo";
        if (deleting)
        {
            if (kind == "Configuration")
                await model.RemoveStructureRoleConfigurationAsync(config.PublicId, "Baja del par con Persona asignada", rowVersion: Convert.ToBase64String(config.RowVersion));
            else if (kind == "Role") await model.DeleteRoleModelAsync(role.PublicId, "Baja del Rol con Persona asignada");
            else await model.DeleteStructureAsync(kind, structure.PublicId, "Baja de estructura con Persona asignada");
        }
        else if (kind == "Configuration")
            await model.UpdateStructureRoleConfigurationAsync(config.PublicId, new(structureKind, structure.PublicId, role.PublicId,
                null, null, [], [access.Shared.PublicId], "Motivo privado 194") { Status = status, RowVersion = Convert.ToBase64String(config.RowVersion) });
        else if (kind == "Role")
        {
            var row = await db.AgileRoles.SingleAsync(x => x.Id == role.Id);
            await model.SaveRoleModelAsync(role.PublicId, new(row.Code, row.Name, row.Description, status, row.ValidFrom, row.ValidTo,
                "Motivo privado 194") { RowVersion = Convert.ToBase64String(row.RowVersion) });
        }
        else
            await model.SaveStructureAsync(kind, structure.PublicId, AgileStructureUpdateContract.FromModel((await model.GetStructureAsync(kind, structure.PublicId))!)
                with { Status = status, Reason = "Motivo privado 194" });
        var root = await db.ExecutionQueueItems.SingleAsync();
        await AssignedCatalogEvent194Sql.FinishAsync(db, fixture, queue, handler, actions, root, focus, other, access, recipients,
            _registrationOutput, kind, activating, governed);
        await using var verify = fixture.CreateContext();
        Assert.Equal(activating, await AgileEffectiveAssignmentQuery.At(verify, DateTimeOffset.UtcNow).AnyAsync(x => x.Id == assignment.Id));
        var expected = await new EffectiveAccessCalculationService(verify).CalculateAsync(focus.Id, DateTimeOffset.UtcNow);
        var permission = Assert.Single(expected!.Permissions, p => p.AccessId == access.Shared.Id && p.Expected);
        Assert.Equal(activating, permission.ExpectedOrigins.Any(o => o.PersonAgileRoleAssignmentId == assignment.Id));
        if (deleting)
            Assert.True(kind switch
            {
                "Tribe" => await verify.AgileTribes.IgnoreQueryFilters().AnyAsync(x => x.Id == structure.Id && x.IsDeleted),
                "Squad" => await verify.AgileSquads.IgnoreQueryFilters().AnyAsync(x => x.Id == structure.Id && x.IsDeleted),
                "Chapter" => await verify.AgileChapters.IgnoreQueryFilters().AnyAsync(x => x.Id == structure.Id && x.IsDeleted),
                "Guild" => await verify.AgileGuilds.IgnoreQueryFilters().AnyAsync(x => x.Id == structure.Id && x.IsDeleted),
                "Role" => await verify.AgileRoles.IgnoreQueryFilters().AnyAsync(x => x.Id == role.Id && x.IsDeleted),
                _ => await verify.AgileStructureRoleConfigurations.IgnoreQueryFilters().AnyAsync(x => x.Id == config.Id && x.IsDeleted)
            });
    }
}
