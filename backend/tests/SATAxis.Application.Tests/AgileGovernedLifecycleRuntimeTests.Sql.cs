using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Agile;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AgileGovernedLifecycleRuntimeTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("Tribe")]
    [InlineData("Squad")]
    [InlineData("Chapter")]
    [InlineData("Guild")]
    public async Task WorkerLogicallyDeletesAgileStructureAndItsHistoricalDependents(string structureType)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedSqlRootAggregateAsync(db, structureType);
        await RootEnterprise(db).DeleteStructureAsync(structureType, seed.Structure.PublicId, "Retiro del agregado de prueba");
        var taskId = await db.ExecutionQueueItems.Select(x => x.Id).SingleAsync();
        await ApplySqlRootTaskAsync(db, taskId);
        await using var verify = fixture.CreateContext();
        Assert.True(await IsStructureDeletedAsync(verify, structureType, seed.Structure.Id));
        var configuration = await verify.AgileStructureRoleConfigurations.IgnoreQueryFilters().SingleAsync(x => x.Id == seed.Configuration.Id);
        var assignment = await verify.PersonAgileRoleAssignments.IgnoreQueryFilters().SingleAsync(x => x.Id == seed.Assignment.Id);
        Assert.True(configuration.IsDeleted); Assert.Equal("Retirado", configuration.Status);
        Assert.True(assignment.IsDeleted); Assert.Equal("Removido", assignment.Status);
        Assert.Equal("Retiro del agregado de prueba", assignment.RemovalReason);
        Assert.Empty(await verify.AgileStructureRoleTechnicalRoles.ToArrayAsync());
        Assert.Empty(await verify.AgileStructureRoleTechnicalPermissions.ToArrayAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(() => CreateService(verify).ApplyAgileStructureChangeByInternalIdAsync(
            structureType, seed.Structure.Id, JsonSerializer.Serialize(new { Kind = structureType, InternalId = seed.Structure.Id,
                Name = "Restauración no permitida", Status = "Activo" }), taskId));
        verify.ChangeTracker.Clear(); Assert.True(await IsStructureDeletedAsync(verify, structureType, seed.Structure.Id));
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("Tribe")]
    [InlineData("Squad")]
    [InlineData("Chapter")]
    [InlineData("Guild")]
    public async Task WorkerDeactivationPreservesAgileConfigurationAssignmentAndComposition(string structureType)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedSqlRootAggregateAsync(db, structureType);
        foreach (var status in new[] { "Inactivo", "Activo" })
        {
            var enterprise = RootEnterprise(db);
            var current = (await enterprise.GetStructureAsync(structureType, seed.Structure.PublicId))!;
            await enterprise.SaveStructureAsync(structureType, seed.Structure.PublicId,
                AgileStructureUpdateContract.FromModel(current) with { Status = status, Reason = "Cambio de estado gobernado" });
            var taskId = await db.ExecutionQueueItems.OrderByDescending(x => x.Id).Select(x => x.Id).FirstAsync();
            await ApplySqlRootTaskAsync(db, taskId);
            await using var verify = fixture.CreateContext();
            Assert.Equal(status, await StructureStatusAsync(verify, structureType, seed.Structure.Id));
            var configuration = await verify.AgileStructureRoleConfigurations.IgnoreQueryFilters().SingleAsync(x => x.Id == seed.Configuration.Id);
            var assignment = await verify.PersonAgileRoleAssignments.IgnoreQueryFilters().SingleAsync(x => x.Id == seed.Assignment.Id);
            Assert.False(configuration.IsDeleted); Assert.Equal("Activo", configuration.Status);
            Assert.False(assignment.IsDeleted); Assert.Equal("Activo", assignment.Status); Assert.Null(assignment.RemovalCompletedAt);
            Assert.Single(await verify.AgileStructureRoleTechnicalRoles.ToArrayAsync());
            Assert.Single(await verify.AgileStructureRoleTechnicalPermissions.ToArrayAsync());
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task WorkerBlocksTribeDeletionWhenANonDeletedSquadExistsAtExecutionTime()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedSqlRootAggregateAsync(db, "Tribe");
        await RootEnterprise(db).DeleteStructureAsync("Tribe", seed.Structure.PublicId, "Retiro anterior al nuevo Squad");
        var taskId = await db.ExecutionQueueItems.Select(x => x.Id).SingleAsync();
        var squad = new AgileSquad { Code = "SQUAD-NUEVO", Name = "Squad agregado después de la propuesta",
            TribeId = seed.Structure.Id, Status = "Inactivo" };
        db.Add(squad); await db.SaveChangesAsync();
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => ApplySqlRootTaskAsync(db, taskId));
        Assert.Contains("Squads no eliminados", error.Message, StringComparison.OrdinalIgnoreCase);
        await using var verify = fixture.CreateContext();
        Assert.False((await verify.AgileTribes.SingleAsync()).IsDeleted); Assert.False((await verify.AgileSquads.SingleAsync()).IsDeleted);
        Assert.Null((await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task WorkerLogicallyDeletesAgileRoleConfigurationsAndAssignmentsAndPhysicallyDeletesPureCompositions()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedSqlRootAggregateAsync(db, "Chapter");
        await RootEnterprise(db).DeleteRoleModelAsync(seed.Role.PublicId, "Retiro gobernado del Rol");
        var taskId = await db.ExecutionQueueItems.Select(x => x.Id).SingleAsync();
        await ApplySqlRootTaskAsync(db, taskId);
        await using var verify = fixture.CreateContext();
        var role = await verify.AgileRoles.IgnoreQueryFilters().SingleAsync();
        var configuration = await verify.AgileStructureRoleConfigurations.IgnoreQueryFilters().SingleAsync();
        var assignment = await verify.PersonAgileRoleAssignments.IgnoreQueryFilters().SingleAsync();
        Assert.True(role.IsDeleted); Assert.Equal("Retirado", role.Status); Assert.NotNull(role.DeletedAt);
        Assert.True(configuration.IsDeleted); Assert.Equal("Retirado", configuration.Status); Assert.NotNull(configuration.DeletedAt);
        Assert.True(assignment.IsDeleted); Assert.Equal("Removido", assignment.Status); Assert.NotNull(assignment.RemovalCompletedAt);
        Assert.Equal("Retiro gobernado del Rol", assignment.RemovalReason);
        Assert.Empty(await verify.AgileStructureRoleTechnicalRoles.ToArrayAsync());
        Assert.Empty(await verify.AgileStructureRoleTechnicalPermissions.ToArrayAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(() => CreateService(verify).ApplyAgileRoleChangeByInternalIdAsync(role.Id,
            JsonSerializer.Serialize(new { InternalId = role.Id, Name = "Restauración no permitida", Status = "Activo" }), taskId));
        verify.ChangeTracker.Clear(); Assert.True((await verify.AgileRoles.IgnoreQueryFilters().SingleAsync()).IsDeleted);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task WorkerReconcilesTribeBusinessProcessesAndClosesTheirLinksOnDelete()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedSqlRootAggregateAsync(db, "Tribe");
        var first = await db.BusinessProcesses.SingleAsync();
        var second = new BusinessProcess { Code = "COBROS", Name = "Cobros", Status = "Active" };
        var inactive = new BusinessProcess { Code = "LEGADO", Name = "Legado", Status = "Inactive" };
        db.AddRange(second, inactive); await db.SaveChangesAsync();
        var enterprise = RootEnterprise(db); var current = (await enterprise.GetStructureAsync("Tribe", seed.Structure.PublicId))!;
        await enterprise.SaveStructureAsync("Tribe", seed.Structure.PublicId,
            AgileStructureUpdateContract.FromModel(current) with { BusinessProcessIds = [second.PublicId], Reason = "Cambio de procesos" });
        var taskId = await db.ExecutionQueueItems.Select(x => x.Id).SingleAsync();
        await ApplySqlRootTaskAsync(db, taskId);
        db.ChangeTracker.Clear();
        var links = await db.AgileTribeBusinessProcesses.IgnoreQueryFilters().OrderBy(x => x.BusinessProcessId).ToArrayAsync();
        Assert.Collection(links, old => { Assert.Equal(first.Id, old.BusinessProcessId); Assert.True(old.IsDeleted); },
            active => { Assert.Equal(second.Id, active.BusinessProcessId); Assert.False(active.IsDeleted); });
        current = (await enterprise.GetStructureAsync("Tribe", seed.Structure.PublicId))!;
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => enterprise.SaveStructureAsync("Tribe", seed.Structure.PublicId,
            AgileStructureUpdateContract.FromModel(current) with { BusinessProcessIds = [second.PublicId, inactive.PublicId], Reason = "No agregar proceso inactivo" }));
        Assert.Contains("inactivo", error.Message, StringComparison.OrdinalIgnoreCase);
        await RootEnterprise(db).DeleteStructureAsync("Tribe", seed.Structure.PublicId, "Retiro de la Tribe");
        taskId = await db.ExecutionQueueItems.OrderByDescending(x => x.Id).Select(x => x.Id).FirstAsync();
        await ApplySqlRootTaskAsync(db, taskId);
        await using var verify = fixture.CreateContext();
        Assert.Empty(await verify.AgileTribeBusinessProcesses.ToArrayAsync());
        Assert.All(await verify.AgileTribeBusinessProcesses.IgnoreQueryFilters().ToArrayAsync(), link => Assert.True(link.IsDeleted));
    }

    private static AgileEnterpriseService RootEnterprise(SataxisDbContext db)
        => new(db, new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser(), audit: PartialUpdateSqlFixture.Audit(db)));

    private static async Task ApplySqlRootTaskAsync(SataxisDbContext db, long taskId)
    {
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.Id == taskId);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        var after = (await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == taskId)).AfterJson;
        var service = CreateService(db);
        for (var repeat = 0; repeat < 2; repeat++)
            if (task.EntityType == nameof(AgileRole)) await service.ApplyAgileRoleChangeByInternalIdAsync(task.EntityId!.Value, after, taskId);
            else await service.ApplyAgileStructureChangeByInternalIdAsync(task.EntityType["Agile".Length..], task.EntityId!.Value, after, taskId);
        task = await db.ExecutionQueueItems.SingleAsync(x => x.Id == taskId);
        task.Status = ExecutionQueueStatuses.Completed; await db.SaveChangesAsync();
    }

    private static async Task<SqlRootAggregate> SeedSqlRootAggregateAsync(SataxisDbContext db, string type)
    {
        var people = Enumerable.Range(1, 6).Select(i => new Person { EmployeeNumber = "AGILE-SQL-" + i, FirstName = "Persona", LastName = i.ToString() }).ToArray();
        var role = new AgileRole { Code = "ROL", Name = "Rol Agile", Status = "Activo" };
        var technicalRole = new TechnicalRole { Code = "TECNICO", Name = "Rol Técnico lógico", Status = "Active" };
        var process = new BusinessProcess { Code = "VENTAS", Name = "Ventas", Status = "Active" };
        db.AddRange(people); db.AddRange(role, technicalRole, process); await db.SaveChangesAsync();
        PublicEntity structure;
        if (type is "Tribe" or "Squad")
        {
            var tribe = new AgileTribe { Code = "TRIBE", Name = "Tribe", Status = "Activo", TribeOwnerPersonId = people[0].Id };
            db.Add(tribe); await db.SaveChangesAsync();
            db.Add(new AgileTribeBusinessProcess { AgileTribeId = tribe.Id, BusinessProcessId = process.Id });
            structure = type == "Tribe" ? tribe : new AgileSquad { Code = "SQUAD", Name = "Squad", Objective = "Objetivo", Status = "Activo",
                TribeId = tribe.Id, ProductOwnerPersonId = people[1].Id, TechnicalLeadPersonId = people[2].Id, FunctionalOwnerPersonId = people[3].Id };
            if (type == "Squad") db.Add(structure);
        }
        else
        {
            structure = type == "Chapter" ? new AgileChapter { Code = "CHAPTER", Name = "Chapter", Status = "Activo", ChapterLeadPersonId = people[0].Id }
                : new AgileGuild { Code = "GUILD", Name = "Guild", Status = "Activo", CommunityLeadPersonId = people[0].Id };
            db.Add(structure);
        }
        await db.SaveChangesAsync();
        var configuration = new AgileStructureRoleConfiguration { StructureType = type, AgileRoleId = role.Id, Status = "Activo" };
        SetConfigurationStructure(configuration, type, structure.Id); db.Add(configuration); await db.SaveChangesAsync();
        var permission = (await TemporalAssignmentSqlCatalog.AddPermissionsAsync(db, 1)).Single();
        db.AddRange(new AgileStructureRoleTechnicalRole { AgileStructureRoleConfigurationId = configuration.Id, TechnicalRoleId = technicalRole.Id },
            new AgileStructureRoleTechnicalPermission { AgileStructureRoleConfigurationId = configuration.Id, TechnicalPermissionId = permission.Id });
        var assignment = new PersonAgileRoleAssignment { PersonId = people[5].Id, AgileRoleId = role.Id, StructureType = type, Status = "Activo", AssignmentMode = "Permanente" };
        switch (type) { case "Tribe": assignment.TribeId = structure.Id; break; case "Squad": assignment.SquadId = structure.Id; break;
            case "Chapter": assignment.ChapterId = structure.Id; break; default: assignment.GuildId = structure.Id; break; }
        db.Add(assignment); await db.SaveChangesAsync();
        return new(structure, role, configuration, assignment);
    }

    private sealed record SqlRootAggregate(PublicEntity Structure, AgileRole Role,
        AgileStructureRoleConfiguration Configuration, PersonAgileRoleAssignment Assignment);
}
