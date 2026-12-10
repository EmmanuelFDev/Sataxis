using Microsoft.EntityFrameworkCore;
using SATAxis.Application.LaborRoles;
using SATAxis.Application.Operations;
using SATAxis.Application.Positions;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class PositionModelApplicationSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false, false), InlineData(false, true), InlineData(true, false), InlineData(true, true)]
    public async Task FormalCatalogEvents194KeepCreationAndAttributesBriefWithoutPopulation(bool position, bool governed)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext(); var (requester, _) = await ActorsAsync(setup);
        setup.Add(new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" }); await setup.SaveChangesAsync();
        var kind = position ? nameof(Position) : nameof(LaborRole);
        await ExplicitGovernanceTestPolicies.ImmediateAsync(setup, kind);
        if (governed)
        {
            foreach (var policy in await setup.ActionGovernancePolicies.Where(x => x.EntityType == kind).ToArrayAsync())
            { policy.ExecutionMode = ActionExecutionModes.Governed; policy.RequiredApprovalCount = 0; policy.ApprovalLevels = []; }
            await setup.SaveChangesAsync();
        }
        await using var db = new SataxisDbContext(fixture.Options, new Actor(requester));
        var positions = Models(db, new Actor(requester));
        var roles = new LaborRoleModelService(db, new TechnicalAccessCatalogService(db), PartialUpdateSqlFixture.Audit(db),
            new AccessChangeTaskApplicationService(db, new Actor(requester)), new AccessImpactPopulationQuery(db), null!);
        var id = position ? (await positions.SaveAsync(null, new("CAT194", "Catálogo de aceptación", "", "Medium", "Active", [], null, "Alta privada"))).Id
            : (await roles.SaveAsync(null, new("CAT194", "Catálogo de aceptación", "", "Medium", "Active", [], [], null, "Alta privada"))).Id;
        async Task Finish(int expected)
        {
            var root = await db.ExecutionQueueItems.SingleOrDefaultAsync(x => x.EntityType == kind && x.FinishedAt == null);
            if (root is not null)
            {
                Assert.Equal(expected - 1, await db.NotificationOccurrences.CountAsync(x => x.SourceType == "Catalog"));
                await RunAsync(db, root);
                if (position) { await positions.ApplyProposedModelByInternalTaskIdAsync(root.Id); await positions.ApplyProposedModelByInternalTaskIdAsync(root.Id); }
                else
                {
                    var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == root.Id);
                    var impact = new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), null!, null!);
                    await impact.ApplyLaborRoleModelChangeByInternalIdAsync(root.EntityId!.Value, snapshot.AfterJson, root.Id);
                    await impact.ApplyLaborRoleModelChangeByInternalIdAsync(root.EntityId!.Value, snapshot.AfterJson, root.Id);
                }
                await new ExecutionQueueService(db).CompleteOwnedByInternalIdAsync(root.Id, "worker-posicion", new(true));
            }
            var facts = await db.NotificationOccurrences.Where(x => x.SourceType == "Catalog").ToArrayAsync();
            Assert.Equal(expected, facts.Length);
            foreach (var fact in facts)
            {
                Assert.Equal("ProcessResult", fact.Kind); Assert.Equal(id, fact.ResourceId); Assert.DoesNotContain("privada", fact.Summary);
                Assert.Equal(requester.Id, Assert.Single(await db.UserNotifications.Where(x => x.NotificationOccurrenceId == fact.Id).ToArrayAsync()).RecipientSysUserId);
            }
            Assert.Empty(await db.NotificationOccurrences.Where(x => x.SourceType == "Model" && x.Kind == "ProcessResult").ToArrayAsync());
        }
        async Task Save()
        {
            if (position)
            {
                var current = (await positions.GetAsync(id))!;
                await positions.SaveAsync(id, PutPositionLaborRoleModelRequest.From(current).ToSaveRequest() with { Name = "Nombre actualizado" });
            }
            else
            {
                var current = (await roles.GetAsync(id))!;
                await roles.SaveAsync(id, PutLaborRoleModelRequest.From(current).ToSaveRequest() with { Name = "Nombre actualizado" });
            }
        }
        await Finish(1); await Save(); await Finish(2); await Save(); await Finish(2);
        Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
    }
}
