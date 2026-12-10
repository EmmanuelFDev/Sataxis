using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Agile;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AgilePartialUpdateSqlTests
{
    public static IEnumerable<object[]> TemporalCatalogVariants194()
        => from kind in new[] { "Tribe", "Squad", "Chapter", "Guild", "Role" }
           from starting in new[] { true, false }
           from population in new[] { true, false }
           select new object[] { kind, starting, population };

    [LiveSqlServerTheory, MemberData(nameof(TemporalCatalogVariants194)), Trait("Category", "LiveConnector")]
    public async Task TemporalAgileEvent194UsesItsFrozenScopeAndWaitsForItsRealCompletion(string kind, bool starting, bool population)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = (await SeedAsync(fixture)).Single(x => x.Kind == kind);
        await using var db = fixture.CreateContext(); var personId = await db.Persons.Select(x => x.Id).FirstAsync();
        var boundary = DateTimeOffset.UtcNow.AddMinutes(-1);
        var resourceType = "Agile" + kind;
        var type = $"{(starting ? "AgileActivation" : "AgileExpiration")}:{resourceType}:{boundary.UtcTicks}";
        var scope = population ? new Dictionary<long, PolicyAccessReconciliationScope> { [personId] = PolicyAccessReconciliationScope.Empty }
            : new Dictionary<long, PolicyAccessReconciliationScope>();
        var task = new ExecutionQueueItem { EntityType = type, EntityId = seed.Id, JobType = ExecutionQueueTypes.AccessModelReconciliation,
            OperationType = starting ? ExecutionOperationTypes.Activate : ExecutionOperationTypes.Expire, Status = ExecutionQueueStatuses.Running,
            RequestSource = starting ? "SATAxis.AgileValidity" : "SATAxis.AgileExpiration", StartedAt = DateTimeOffset.UtcNow,
            PayloadJson = JsonSerializer.Serialize(new { sourceType = resourceType, activationAt = boundary, expirationAt = boundary }),
            ResultJson = new PolicyAccessReconciliationCheckpoint(type, seed.Id, scope).Write("{}") };
        db.Add(task); await db.SaveChangesAsync();
        var impact = new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), null!, null!);
        await impact.BeginTemporalReconciliationNoticeByInternalIdAsync(task.Id);
        await impact.BeginTemporalReconciliationNoticeByInternalIdAsync(task.Id);
        var initial = await db.NotificationOccurrences.Where(x => x.SourceType == "Catalog").ToArrayAsync();
        if (population)
        {
            var started = Assert.Single(initial); Assert.Equal("ProcessStarted", started.Kind);
            Assert.Contains(starting ? "Inicio efectivo" : "Fin efectivo", started.Summary);
        }
        else Assert.Empty(initial);
        task.Status = ExecutionQueueStatuses.Completed; task.FinishedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
        var final = Assert.Single(await db.NotificationOccurrences.Where(x => x.SourceType == "Catalog" && x.Kind == "ProcessResult").ToArrayAsync());
        Assert.Contains(starting ? "Inicio efectivo" : "Fin efectivo", final.Summary);
        Assert.Equal(resourceType, final.ResourceType); Assert.Equal(seed.PublicId, final.ResourceId);
        Assert.Contains(kind == "Role" ? "Rol Agile" : kind, final.Title);
        Assert.Equal(population ? 2 : 1, await db.NotificationOccurrences.CountAsync(x => x.SourceType == "Catalog"));
        Assert.DoesNotContain(await db.NotificationOccurrences.ToArrayAsync(), x => x.SourceType == "Model" && x.Kind == "ProcessResult");
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AgileRoleEvent194PublishesOnlyAfterTheWholeDefinitionIsApplied()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = (await SeedAsync(fixture)).Single(x => x.Kind == "Role"); await using var db = fixture.CreateContext();
        var role = await db.AgileRoles.SingleAsync(x => x.Id == seed.Id);
        await Service(db).SaveRoleModelAsync(role.PublicId, new SaveAgileRoleModelRequest(role.Code, "Rol visible EV194", role.Description,
            role.Status, role.ValidFrom, role.ValidTo, "Motivo privado EV194") { RowVersion = Convert.ToBase64String(role.RowVersion) });
        Assert.Empty(await db.NotificationOccurrences.Where(x => x.SourceType == "Catalog").ToArrayAsync());
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == nameof(AgileRole));
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        var after = (await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == task.Id)).AfterJson;
        await ApplyAsync(db, seed, after, task.Id); await ApplyAsync(db, seed, after, task.Id);
        Assert.Empty(await db.NotificationOccurrences.Where(x => x.SourceType == "Catalog").ToArrayAsync());
        await new ExecutionQueueService(db).CompleteByInternalIdAsync(task.Id, new(true));
        var fact = Assert.Single(await db.NotificationOccurrences.Where(x => x.SourceType == "Catalog").ToArrayAsync());
        Assert.DoesNotContain("Motivo privado", fact.Summary); Assert.Equal(role.PublicId, fact.ResourceId);
    }
}
