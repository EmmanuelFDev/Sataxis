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
    public async Task AgileConfigurationAliasEvents194KeepOneAuthorityThroughTheWholeConcretePair(string kind, bool governed)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); var seeds = await SeedAsync(fixture);
        await using var setup = fixture.CreateContext(); var (requester, _) = await DecisionActorsAsync(setup);
        var people = await setup.Persons.OrderBy(x => x.EmployeeNumber).ToArrayAsync();
        var users = people.Select((p, i) => new SysUser { Username = "alias194-" + i, Email = "alias194-" + i + "@example.invalid",
            PersonId = p.Id, IsActive = true }).ToArray();
        var technical = new TechnicalRole { Code = "ALIAS-LOGICO194", Name = "Contenedor lógico sin población" };
        setup.AddRange(users); setup.Add(technical); await setup.SaveChangesAsync();
        var actor = new DecisionActor(requester); var policyCommands = new AccessChangeTaskApplicationService(setup, actor);
        foreach (var operation in new[] { "AssignStructureRole", "UpdateStructureRoleValidity", "DeactivateStructureRole",
                     "ActivateStructureRole", "ChangeTechnicalComposition", "RemoveStructureRole" })
        {
            var policy = await policyCommands.CreateActionGovernancePolicyAsync(new("ALIAS194-" + operation, "Política de la entrada " + kind,
                "Agile" + kind, operation, governed ? ActionExecutionModes.Governed : ActionExecutionModes.Immediate,
                0, GovernancePolicyStatuses.Active, []));
            Assert.Equal(nameof(AgileRole), policy.EntityType); Assert.Equal(operation, policy.OperationType);
        }
        await using var db = new SataxisDbContext(fixture.Options, actor);
        var service = new AgileEnterpriseService(db, new AccessChangeTaskApplicationService(db, actor));
        var structure = seeds.Single(x => x.Kind == kind); var role = seeds.Single(x => x.Kind == "Role");
        var request = new SaveAgileStructureRoleConfigurationRequest(kind, structure.PublicId, role.PublicId, null, null, [], [], "Motivo privado del par");
        var created = await service.AddStructureRoleConfigurationAsync(request);
        var ownerIndexes = kind switch { "Tribe" => new[] { 0 }, "Squad" => [1, 2, 5], "Chapter" => [3], _ => [4] };
        var audience = ownerIndexes.Select(i => users[i].Id).Append(requester.Id).Order().ToArray();
        async Task Finish(int expected)
        {
            var root = await db.ExecutionQueueItems.SingleOrDefaultAsync(x => x.EntityType == nameof(AgileStructureRoleConfiguration)
                && x.EntityId == created.InternalId && x.FinishedAt == null);
            if (root is not null)
            {
                Assert.Equal(expected - 1, await db.NotificationOccurrences.CountAsync(x => x.SourceType == "Catalog" && x.ResourceId == created.Id));
                root.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
                var after = (await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == root.Id)).AfterJson;
                var impact = new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), null!, null!);
                await impact.ApplyAgileStructureRoleConfigurationChangeByInternalIdAsync(created.InternalId, after, root.Id);
                await impact.ApplyAgileStructureRoleConfigurationChangeByInternalIdAsync(created.InternalId, after, root.Id);
                await new ExecutionQueueService(db).CompleteByInternalIdAsync(root.Id, new(true));
            }
            var facts = await db.NotificationOccurrences.Where(x => x.SourceType == "Catalog" && x.ResourceId == created.Id).ToArrayAsync();
            Assert.Equal(expected, facts.Length);
            foreach (var fact in facts)
            {
                Assert.Equal("ProcessResult", fact.Kind); Assert.Contains(kind, fact.Title);
                Assert.DoesNotContain("Motivo privado", fact.Summary);
                Assert.Equal(audience, await db.UserNotifications.Where(x => x.NotificationOccurrenceId == fact.Id)
                    .Select(x => x.RecipientSysUserId).OrderBy(x => x).ToArrayAsync());
            }
            Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
            Assert.Empty(await db.NotificationOccurrences.Where(x => x.SourceType == "Model" && x.Kind == "ProcessResult").ToArrayAsync());
        }
        async Task Save(string status, DateTimeOffset? validTo, Guid[] technicalIds)
        {
            var version = await db.AgileStructureRoleConfigurations.Where(x => x.Id == created.InternalId).Select(x => x.RowVersion).SingleAsync();
            request = request with { Status = status, ValidTo = validTo, TechnicalRoleIds = technicalIds, RowVersion = Convert.ToBase64String(version) };
            await service.UpdateStructureRoleConfigurationAsync(created.Id, request);
        }
        await Finish(1);
        var until = new DateTimeOffset(2030, 12, 31, 0, 0, 0, TimeSpan.Zero);
        await Save("Activo", until, []); await Finish(2);
        await Save("Inactivo", until, []); await Finish(3);
        await Save("Activo", until, []); await Finish(4);
        await Save("Activo", until, [technical.PublicId]); await Finish(5);
        await Save("Activo", until, [technical.PublicId]); await Finish(5);
        var lastVersion = await db.AgileStructureRoleConfigurations.Where(x => x.Id == created.InternalId).Select(x => x.RowVersion).SingleAsync();
        await service.RemoveStructureRoleConfigurationAsync(created.Id, "Baja del par de aceptación", rowVersion: Convert.ToBase64String(lastVersion));
        await Finish(6);
        Assert.True(await db.AgileStructureRoleConfigurations.IgnoreQueryFilters().AnyAsync(x => x.Id == created.InternalId && x.IsDeleted));
    }
}
