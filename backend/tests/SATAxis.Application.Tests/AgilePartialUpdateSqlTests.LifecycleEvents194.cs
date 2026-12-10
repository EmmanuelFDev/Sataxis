using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Agile;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AgilePartialUpdateSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("Tribe", false), InlineData("Tribe", true)]
    [InlineData("Squad", false), InlineData("Squad", true)]
    [InlineData("Chapter", false), InlineData("Chapter", true)]
    [InlineData("Guild", false), InlineData("Guild", true)]
    [InlineData("Role", false), InlineData("Role", true)]
    public async Task AgileLifecycleEvents194PublishCreationAndDeletionOnlyWhenApplied(string kind, bool governed)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); var seeds = await SeedAsync(fixture);
        await using var setup = fixture.CreateContext(); var (requester, _) = await DecisionActorsAsync(setup);
        var owners = Enumerable.Range(0, 3).Select(i => new Person { EmployeeNumber = "NUEVO-RESP194-" + i,
            FirstName = "Responsable nuevo", LastName = i.ToString() }).ToArray();
        setup.AddRange(owners); await setup.SaveChangesAsync();
        var owner = owners[0];
        var users = owners.Select((person, i) => new SysUser { Username = "responsable-agile194-" + i,
            Email = "responsable-agile194-" + i + "@example.invalid", PersonId = person.Id, IsActive = true }).ToArray();
        setup.AddRange(users); await setup.SaveChangesAsync();
        var entityType = "Agile" + kind;
        await ExplicitGovernanceTestPolicies.ImmediateAsync(setup, entityType);
        if (governed)
        {
            foreach (var policy in await setup.ActionGovernancePolicies.Where(x => x.EntityType == entityType).ToArrayAsync())
            { policy.ExecutionMode = ActionExecutionModes.Governed; policy.RequiredApprovalCount = 0; policy.ApprovalLevels = []; }
            await setup.SaveChangesAsync();
        }
        await using var db = new SataxisDbContext(fixture.Options, new DecisionActor(requester));
        var service = new AgileEnterpriseService(db, new AccessChangeTaskApplicationService(db, new DecisionActor(requester)));
        Guid id;
        if (kind == "Role") id = (await service.SaveRoleModelAsync(null, new("ROL-ALTA194", "Rol de aceptación", "", "Active", null, null, "Alta de prueba"))).Id;
        else id = (await service.SaveStructureAsync(kind, null, new("EST-ALTA194", "Estructura de aceptación", "", "", "Active", null, null,
            kind == "Squad" ? seeds.Single(x => x.Kind == "Tribe").PublicId : null,
            kind == "Squad" ? null : owner.PublicId, kind == "Squad" ? owner.PublicId : null,
            kind == "Squad" ? owners[1].PublicId : null, kind == "Squad" ? owners[2].PublicId : null,
            null, null, "Alta de prueba"))).Id;
        var internalId = kind switch
        {
            "Tribe" => await db.AgileTribes.Where(x => x.PublicId == id).Select(x => x.Id).SingleAsync(),
            "Squad" => await db.AgileSquads.Where(x => x.PublicId == id).Select(x => x.Id).SingleAsync(),
            "Chapter" => await db.AgileChapters.Where(x => x.PublicId == id).Select(x => x.Id).SingleAsync(),
            "Guild" => await db.AgileGuilds.Where(x => x.PublicId == id).Select(x => x.Id).SingleAsync(),
            _ => await db.AgileRoles.Where(x => x.PublicId == id).Select(x => x.Id).SingleAsync()
        };
        var seed = new Seed(kind, internalId, id);
        async Task Finish(int expected)
        {
            var root = await db.ExecutionQueueItems.SingleOrDefaultAsync(x => x.EntityType == entityType && x.EntityId == internalId && x.FinishedAt == null);
            if (root is not null)
            {
                Assert.Equal(expected - 1, await db.NotificationOccurrences.CountAsync(x => x.SourceType == "Catalog" && x.ResourceId == id));
                root.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
                var after = (await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == root.Id)).AfterJson;
                await ApplyAsync(db, seed, after, root.Id); await ApplyAsync(db, seed, after, root.Id);
                root.Status = ExecutionQueueStatuses.Completed; root.FinishedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
            }
            var facts = await db.NotificationOccurrences.Where(x => x.SourceType == "Catalog" && x.ResourceId == id).ToArrayAsync();
            Assert.Equal(expected, facts.Length); Assert.All(facts, fact => Assert.Equal("ProcessResult", fact.Kind));
            foreach (var fact in facts)
            {
                var recipients = await db.UserNotifications.Where(x => x.NotificationOccurrenceId == fact.Id).Select(x => x.RecipientSysUserId).OrderBy(x => x).ToArrayAsync();
                var expectedRecipients = kind == "Role" ? new[] { requester.Id }
                    : kind == "Squad" ? users.Select(x => x.Id).Append(requester.Id).ToArray() : new[] { requester.Id, users[0].Id };
                Assert.Equal(expectedRecipients.OrderBy(x => x), recipients);
            }
            Assert.Empty(await db.NotificationOccurrences.Where(x => x.SourceType == "Model" && x.Kind == "ProcessResult").ToArrayAsync());
        }
        await Finish(1);
        if (kind == "Role") await service.DeleteRoleModelAsync(id, "Baja de aceptación");
        else await service.DeleteStructureAsync(kind, id, "Baja de aceptación");
        await Finish(2);
        await using var verify = fixture.CreateContext();
        Assert.True(kind switch
        {
            "Tribe" => await verify.AgileTribes.IgnoreQueryFilters().Where(x => x.PublicId == id).Select(x => x.IsDeleted).SingleAsync(),
            "Squad" => await verify.AgileSquads.IgnoreQueryFilters().Where(x => x.PublicId == id).Select(x => x.IsDeleted).SingleAsync(),
            "Chapter" => await verify.AgileChapters.IgnoreQueryFilters().Where(x => x.PublicId == id).Select(x => x.IsDeleted).SingleAsync(),
            "Guild" => await verify.AgileGuilds.IgnoreQueryFilters().Where(x => x.PublicId == id).Select(x => x.IsDeleted).SingleAsync(),
            _ => await verify.AgileRoles.IgnoreQueryFilters().Where(x => x.PublicId == id).Select(x => x.IsDeleted).SingleAsync()
        });
    }
}
