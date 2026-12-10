using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class TechnicalPartialUpdateSqlTests
{
    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task ApplicationLifecycleEvents194WaitForTheWholeDefinitionAndKeepOwners(bool governed)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await SeedAsync(fixture);
        await using var setup = fixture.CreateContext(); var actors = await TechnicalNoticeActors194Async(setup);
        await ExplicitGovernanceTestPolicies.ImmediateAsync(setup, nameof(BusinessApplication));
        if (governed)
        {
            foreach (var policy in await setup.ActionGovernancePolicies.Where(x => x.EntityType == nameof(BusinessApplication)).ToArrayAsync())
            { policy.ExecutionMode = ActionExecutionModes.Governed; policy.RequiredApprovalCount = 0; policy.ApprovalLevels = []; }
            await setup.SaveChangesAsync();
        }
        await using var db = new SataxisDbContext(fixture.Options, new GovernanceActor(actors.Requester));
        var tasks = new AccessChangeTaskApplicationService(db, new GovernanceActor(actors.Requester));
        var audit = PartialUpdateSqlFixture.Audit(db); var population = new AccessImpactPopulationQuery(db);
        var service = new BusinessApplicationManagementService(db, audit, tasks, population);
        var owner = await db.Persons.Where(x => x.Id == actors.Owner.PersonId).Select(x => x.PublicId).SingleAsync();
        var requester = await db.Persons.Where(x => x.Id == actors.Requester.PersonId).Select(x => x.PublicId).SingleAsync();
        var app = await service.CreateAsync(new("APP-CRUD194", "Aplicación de aceptación", "Descripción privada", "Medium", requester, owner, "Active", "Annual"));
        async Task Finish(int expected)
        {
            var root = await db.ExecutionQueueItems.SingleOrDefaultAsync(x => x.EntityType == nameof(BusinessApplication) && x.EntityId == app.Id && x.FinishedAt == null);
            if (root is not null)
            {
                Assert.Equal(expected - 1, await db.NotificationOccurrences.CountAsync(x => x.SourceType == "Catalog" && x.ResourceId == app.PublicId));
                root.Status = ExecutionQueueStatuses.Running; root.StartedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
                if (root.OperationType == ExecutionOperationTypes.Delete)
                    Assert.Equal(UseCaseHttpStatus.Ok, (await new TechnicalCatalogLifecycleService(db, audit, tasks, population)
                        .ApplyDeleteBusinessApplicationByInternalIdAsync(app.Id, root.Id)).Status);
                else
                {
                    await service.PrepareModelPopulationAsync(root.Id);
                    await new SoDActivationGuard(db).ExecuteAsync(root.Id, ct => service.ApplyDefinitionModelAsync(root.Id, ct));
                    await service.ApplyDefinitionModelAsync(root.Id);
                }
                await FinishTechnicalNotice194Async(db, root);
            }
            var facts = await db.NotificationOccurrences.Where(x => x.SourceType == "Catalog" && x.ResourceId == app.PublicId).ToArrayAsync();
            Assert.Equal(expected, facts.Length);
            foreach (var fact in facts)
            {
                Assert.Equal("ProcessResult", fact.Kind); Assert.DoesNotContain("privad", fact.Summary, StringComparison.OrdinalIgnoreCase);
                var recipients = await db.UserNotifications.Where(x => x.NotificationOccurrenceId == fact.Id).Select(x => x.RecipientSysUserId).OrderBy(x => x).ToArrayAsync();
                Assert.Equal(new[] { actors.Requester.Id, actors.Owner.Id }.OrderBy(x => x), recipients);
            }
            Assert.Empty(await db.NotificationOccurrences.Where(x => x.SourceType == "Model" && x.Kind == "ProcessResult").ToArrayAsync());
        }
        async Task Save(string name, string status)
        {
            var current = (await service.GetAsync(app.PublicId))!;
            var node = JsonSerializer.SerializeToNode(PutBusinessApplicationRequest.From(current), Json)!;
            node["name"] = name; node["status"] = status;
            Assert.NotNull(await service.UpdateAsync(app.PublicId, node.Deserialize<PutBusinessApplicationRequest>(Json)!));
        }
        await Finish(1);
        await Save("Aplicación actualizada", "Active"); await Finish(2);
        await Save("Aplicación actualizada", "Active"); await Finish(2);
        await Save("Aplicación actualizada", "Inactive"); await Finish(3);
        await Save("Aplicación actualizada", "Active"); await Finish(4);
        Assert.True((int)(await new TechnicalCatalogLifecycleService(db, audit, tasks, population)
            .DeleteBusinessApplicationAsync(app.PublicId, operationReason: "Baja de aceptación")).Status < 400);
        await Finish(5);
        Assert.False(await db.BusinessApplications.AnyAsync(x => x.PublicId == app.PublicId));
        Assert.True(await db.BusinessApplications.IgnoreQueryFilters().AnyAsync(x => x.PublicId == app.PublicId && x.IsDeleted));
    }
}
