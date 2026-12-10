using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Agile;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

public sealed partial class AgilePartialUpdateSqlTests
{
    public static IEnumerable<object[]> AssignedConfigurationVariants194()
    {
        foreach (var kind in new[] { "Tribe", "Squad", "Chapter", "Guild" })
            foreach (var variant in new[] { "AddPermission", "RemovePermission", "ReplacePermission", "ReplaceRole", "Activate", "Deactivate" })
                foreach (var governed in new[] { false, true })
                    if (kind != "Chapter" || variant is not ("Activate" or "Deactivate")) yield return [kind, variant, governed];
    }

    [LiveSqlServerTheory, MemberData(nameof(AssignedConfigurationVariants194)), Trait("Category", "LiveConnector")]
    public async Task AssignedConfigurationEvents194KeepTheExactPairAndCloseActualWorkerDescendants(string kind, string variant, bool governed)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); var seeds = await SeedAsync(fixture);
        await using var setup = fixture.CreateContext(); var (requester, _) = await DecisionActorsAsync(setup);
        var focus = new Person { EmployeeNumber = "ALCANZADA194", FirstName = "Persona", LastName = "Alcanzada" };
        var other = new Person { EmployeeNumber = "AJENA194", FirstName = "Persona", LastName = "Otra pareja del mismo Rol Agile" };
        setup.AddRange(focus, other); await setup.SaveChangesAsync();
        var stateChange = variant is "Activate" or "Deactivate";
        var definition = await AssignedCompositionEvent194Sql.SeedAsync(setup, focus, other, stateChange ? "State" : variant);
        var structure = seeds.Single(x => x.Kind == kind); var role = seeds.Single(x => x.Kind == "Role");
        var otherKind = kind == "Tribe" ? "Chapter" : "Tribe"; var otherStructure = seeds.Single(x => x.Kind == otherKind);
        var config = new AgileStructureRoleConfiguration { StructureType = kind, AgileRoleId = role.Id, Status = variant == "Activate" ? "Inactivo" : "Activo",
            TribeId = kind == "Tribe" ? structure.Id : null, SquadId = kind == "Squad" ? structure.Id : null,
            ChapterId = kind == "Chapter" ? structure.Id : null, GuildId = kind == "Guild" ? structure.Id : null };
        var unaffectedConfig = new AgileStructureRoleConfiguration { StructureType = otherKind, AgileRoleId = role.Id, Status = "Activo",
            TribeId = otherKind == "Tribe" ? otherStructure.Id : null, ChapterId = otherKind == "Chapter" ? otherStructure.Id : null };
        setup.AddRange(config, unaffectedConfig); await setup.SaveChangesAsync();
        foreach (var permissionId in definition.BeforePermissions)
            setup.Add(new AgileStructureRoleTechnicalPermission { AgileStructureRoleConfigurationId = config.Id,
                TechnicalPermissionId = permissionId == definition.Access.Shared.PublicId ? definition.Access.Shared.Id : definition.Added.Id });
        foreach (var _ in definition.BeforeRoles)
            setup.Add(new AgileStructureRoleTechnicalRole { AgileStructureRoleConfigurationId = config.Id, TechnicalRoleId = definition.BeforeRole.Id });
        setup.Add(new AgileStructureRoleTechnicalPermission { AgileStructureRoleConfigurationId = unaffectedConfig.Id, TechnicalPermissionId = definition.Access.Unrelated.Id });
        foreach (var pair in new[] { (focus, config), (other, unaffectedConfig) })
            setup.Add(new PersonAgileRoleAssignment { PersonId = pair.Item1.Id, StructureType = pair.Item2.StructureType, AgileRoleId = role.Id,
                TribeId = pair.Item2.TribeId, SquadId = pair.Item2.SquadId, ChapterId = pair.Item2.ChapterId, GuildId = pair.Item2.GuildId,
                Status = "Activo", AssignmentMode = "Permanente", StartDate = DateTimeOffset.UtcNow.AddYears(-1) });
        var owners = await setup.Persons.Where(x => x.EmployeeNumber.StartsWith("P")).OrderBy(x => x.EmployeeNumber).ToArrayAsync();
        var users = owners.Select((p, i) => new SysUser { Username = "responsable194-" + i, PersonId = p.Id, IsActive = true,
            Email = "responsable194-" + i + "@example.invalid" }).ToArray();
        setup.AddRange(users); await setup.SaveChangesAsync();
        await AssignedCatalogEvent194Sql.PoliciesAsync(setup, nameof(AgileStructureRoleConfiguration), governed);
        var ownerIndexes = kind switch { "Tribe" => new[] { 0 }, "Squad" => [1, 2, 5], "Chapter" => [3], _ => [4] };
        var recipients = new[] { requester.Id }.Concat(ownerIndexes.Select(i => users[i].Id)).ToArray();
        await using var db = new SataxisDbContext(fixture.Options, new DecisionActor(requester));
        var actions = new AccessChangeTaskApplicationService(db, new DecisionActor(requester));
        var queue = new ExecutionQueueService(db, new DecisionActor(requester)); var model = DecisionService(db, requester);
        var impact = new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), new EffectiveAccessCalculationService(db), null!,
            AgileGovernedLifecycleRuntimeTests.RecipientAccessWithoutExternalEffects(), modelTasks: actions);
        var handler = new AccessImpactQueueJobHandler(impact, new AccessImpactPopulationQuery(db), null!, null!, null!, null!, null!,
            executionQueue: queue, agileEnterprise: model, sodActivationGuard: new SoDActivationGuard(db));
        await model.UpdateStructureRoleConfigurationAsync(config.PublicId, new(kind, structure.PublicId, role.PublicId, null, null,
            definition.AfterRoles, definition.AfterPermissions, "Motivo privado 194")
            { Status = variant == "Deactivate" ? "Inactivo" : "Activo", RowVersion = Convert.ToBase64String(config.RowVersion) });
        var root = await db.ExecutionQueueItems.SingleAsync();
        await AssignedCatalogEvent194Sql.FinishAsync(db, fixture, queue, handler, actions, root, focus, other, definition.Access, recipients,
            _registrationOutput, kind, variant == "Activate", governed);
        await using var verify = fixture.CreateContext();
        await AssignedCompositionEvent194Sql.VerifyAddedAsync(verify, focus, definition, variant);
        Assert.Equal(variant == "Deactivate" ? "Inactivo" : "Activo", (await verify.AgileStructureRoleConfigurations.SingleAsync(x => x.Id == config.Id)).Status);
        Assert.Equal(definition.AfterPermissions.Order(), await verify.AgileStructureRoleTechnicalPermissions.Where(x => x.AgileStructureRoleConfigurationId == config.Id)
            .Join(verify.TechnicalPermissions, x => x.TechnicalPermissionId, p => p.Id, (_, p) => p.PublicId).OrderBy(x => x).ToArrayAsync());
        Assert.Equal(definition.AfterRoles.Order(), await verify.AgileStructureRoleTechnicalRoles.Where(x => x.AgileStructureRoleConfigurationId == config.Id)
            .Join(verify.TechnicalRoles, x => x.TechnicalRoleId, r => r.Id, (_, r) => r.PublicId).OrderBy(x => x).ToArrayAsync());
        Assert.True(await AgileEffectiveAssignmentQuery.At(verify, DateTimeOffset.UtcNow).AnyAsync(x => x.PersonId == other.Id && x.AgileRoleId == role.Id));
    }
}
