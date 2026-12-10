using System.Reflection;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class PositionModelApplicationSqlTests
{
    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task UnitAdministrativeLifecycleAndPairAliasesPublishOnlyTheirAppliedFacts(bool legacyGovernedMode)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext(); var seed = await SeedAsync(setup); var actors = await ActorsAsync(setup);
        var actor = new Actor(actors.Requester); await using var db = new SataxisDbContext(fixture.Options, actor);
        (await db.SysUsers.SingleAsync(user => user.Id == actors.Requester.Id)).PersonId = seed.People[0].Id;
        foreach (var scope in ModelActionExecutionPolicies.Defaults.Where(item => item.EntityType == nameof(OrganizationUnit)))
            db.Add(new ActionGovernancePolicy { Code = "UNIDAD194" + scope.OperationType, Name = "Política de Unidad de prueba",
                EntityType = scope.EntityType, OperationType = scope.OperationType,
                ExecutionMode = legacyGovernedMode ? ActionExecutionModes.Governed : ActionExecutionModes.Immediate,
                Status = GovernancePolicyStatuses.Active, RequiredApprovalCount = 0 });
        await db.SaveChangesAsync();
        var tasks = new AccessChangeTaskApplicationService(db, actor); var audit = PartialUpdateSqlFixture.Audit(db);
        var units = new OrganizationTreeAdministrationService(db, Deletions(db, actor), tasks, audit);
        var relationships = new FormalOrganizationRelationshipLifecycleService(db, audit, tasks, new AccessImpactPopulationQuery(db), null!);
        var pairs = new OrganizationUnitPositionLifecycleService(db, audit, tasks, relationships);
        var typeId = (await db.OrganizationUnitTypes.SingleAsync()).PublicId;
        await units.CreateAsync(new("UNIDAD194", "Unidad de prueba", "", "Active", typeId, null, null, seed.People[0].PublicId));
        var created = await db.OrganizationUnits.SingleAsync(unit => unit.Code == "UNIDAD194");
        async Task Finish()
        {
            var root = await db.ExecutionQueueItems.SingleOrDefaultAsync(item => item.Status != "Completed");
            if (root is null) { db.ChangeTracker.Clear(); return; }
            var before = await db.NotificationOccurrences.CountAsync(notice => notice.SourceType == "Catalog");
            await RunAsync(db, root);
            if (root.EntityType == nameof(OrganizationUnitPosition)) await pairs.ApplyDeleteByInternalIdAsync(root.EntityId!.Value, root.Id);
            else if (root.JobType == ExecutionQueueTypes.FormalOrganizationLifecycle)
                await Deletions(db).ApplyDeleteOrganizationUnitByInternalIdAsync(root.EntityId!.Value, root.Id);
            else await units.ApplyModelByInternalTaskIdAsync(root.Id);
            Assert.Equal(before, await db.NotificationOccurrences.CountAsync(notice => notice.SourceType == "Catalog"));
            var continuation = DispatchProxy.Create<IApplicationConnectorAccountRecipientAccessService, TemporaryPrimaryMovementSqlTests.LateRecipientContinuation>();
            ((TemporaryPrimaryMovementSqlTests.LateRecipientContinuation)continuation).Reevaluate = () => Task.CompletedTask;
            await new ExecutionQueueService(db, recipientAccess: () => continuation).CompleteOwnedByInternalIdAsync(root.Id, "worker-posicion", new(true));
            Assert.Equal(before + 1, await db.NotificationOccurrences.CountAsync(notice => notice.SourceType == "Catalog"));
            Assert.False(await db.NotificationOccurrences.AnyAsync(notice => notice.SourceId == root.PublicId && notice.Kind == "ProcessResult"
                && (notice.SourceType == "Model" || notice.SourceType == "Execution")));
            db.ChangeTracker.Clear();
        }
        await Finish();
        async Task Save(string name, string status, Guid? parent, bool noChange = false)
        {
            var unit = await db.OrganizationUnits.SingleAsync(item => item.Id == created.Id);
            Assert.Equal(noChange ? UseCaseHttpStatus.Ok : UseCaseHttpStatus.Accepted, (await units.UpdateAsync("unit", unit.PublicId,
                new(unit.Code, name, unit.Description, status, typeId, parent, null, seed.People[0].PublicId, unit.RowVersion))).Status);
            await Finish();
        }
        await Save("Unidad renombrada", "Active", null);
        await Save("Unidad renombrada", "Active", null, noChange: true);
        await Save("Unidad renombrada", "Active", (await db.OrganizationUnits.SingleAsync(unit => unit.Id == seed.Pairs[1].OrganizationUnitId)).PublicId);
        var parent = (await db.OrganizationUnits.SingleAsync(unit => unit.Id == seed.Pairs[1].OrganizationUnitId)).PublicId;
        await Save("Unidad renombrada", "Inactive", parent); await Save("Unidad renombrada", "Active", parent);
        Assert.Equal(UseCaseHttpStatus.Created, (await pairs.CreateAsync(new(created.PublicId, seed.Position.PublicId))).Status); await Finish();
        var pair = await db.OrganizationUnitPositions.SingleAsync(item => item.OrganizationUnitId == created.Id);
        Assert.True((await pairs.DeleteAsync(pair.PublicId)).Status is UseCaseHttpStatus.Ok or UseCaseHttpStatus.Created); await Finish();
        Assert.True((await units.DeleteAsync("unit", created.PublicId)).Status is UseCaseHttpStatus.Ok or UseCaseHttpStatus.Created); await Finish();
        var facts = await db.NotificationOccurrences.Where(notice => notice.SourceType == "Catalog").ToArrayAsync();
        Assert.Equal(8, facts.Length); Assert.All(facts, fact => Assert.Equal("ProcessResult", fact.Kind));
        var copies = await db.UserNotifications.Include(copy => copy.Occurrence).Where(copy => copy.Occurrence.SourceType == "Catalog").ToArrayAsync();
        Assert.Equal(8, copies.Length); Assert.All(copies, copy => Assert.Equal(actors.Requester.Id, copy.RecipientSysUserId));
        // La modalidad heredada de la política no cambia qué operaciones corresponden al Worker.
        Assert.Equal(8, await db.ExecutionQueueItems.CountAsync());
    }
}
