using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Domain.Common;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

public sealed partial class AgilePartialUpdateSqlTests
{
    public static IEnumerable<object[]> DiscoveredTemporalKinds194()
        => from kind in new[] { "Tribe", "Squad", "Role", "Configuration" }
           from starting in new[] { false, true } select new object[] { kind, starting };

    [LiveSqlServerTheory, MemberData(nameof(DiscoveredTemporalKinds194)), Trait("Category", "LiveConnector")]
    public async Task DiscoveredAgileTemporalEvent194KeepsThePlannerSilentAndPublishesOneBriefResult(string kind, bool starting)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seeds = await SeedAsync(fixture); var seed = await RegistrationSeedAsync(fixture, seeds, kind, false);
        long[] ownerIds;
        await using (var setup = fixture.CreateContext())
        {
            var people = await setup.Persons.Where(x => x.EmployeeNumber.StartsWith("P")).OrderBy(x => x.EmployeeNumber).ToArrayAsync();
            var owners = people.Select((person,index) => new SysUser { Username = "calendario194-" + index, Email = "calendario194-" + index + "@example.invalid", PersonId = person.Id, IsActive = true }).ToArray();
            setup.AddRange(owners); await setup.SaveChangesAsync(); ownerIds = owners.Select(x => x.Id).ToArray();
        }
        var start = starting ? DateTimeOffset.UtcNow.AddSeconds(3) : DateTimeOffset.UtcNow.AddMinutes(-10);
        var end = starting ? start.AddDays(1) : DateTimeOffset.UtcNow.AddMinutes(-1);
        await InitializeRenewableScheduleAsync(fixture, seed, start, end);
        await using var db = fixture.CreateContext();
        if (!starting)
        {
            if (kind == "Configuration") (await db.AgileStructureRoleConfigurations.SingleAsync()).CreatedAt = start.AddMinutes(-1);
            else (await EntityAsync(db, seed)).CreatedAt = start.AddMinutes(-1);
            await db.SaveChangesAsync();
        }
        var scheduler = new AgileExpirationService(db);
        await scheduler.DiscoverDueAsync(DateTimeOffset.UtcNow);
        Assert.Empty(await db.NotificationOccurrences.ToArrayAsync());
        if (starting && start > DateTimeOffset.UtcNow) await Task.Delay(start - DateTimeOffset.UtcNow + TimeSpan.FromMilliseconds(20));
        await scheduler.DiscoverDueAsync(DateTimeOffset.UtcNow);
        await scheduler.DiscoverDueAsync(DateTimeOffset.UtcNow);
        var prefix = (starting ? "AgileActivation:" : "AgileExpiration:") + RegistrationEntityType(kind) + ":";
        var root = Assert.Single(await db.ExecutionQueueItems.Where(x => x.EntityType.StartsWith(prefix) && x.EntityId == seed.Id).ToArrayAsync());
        Assert.Null(root.RequestedBySysUserId); Assert.True(root.AvailableAt <= DateTimeOffset.UtcNow);
        var checkpoint = PolicyAccessReconciliationCheckpoint.Read(root.ResultJson)!; Assert.Empty(checkpoint.PersonScopes);
        Assert.Empty(await db.NotificationOccurrences.ToArrayAsync());
        var queue = new ExecutionQueueService(db);
        var impact = new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), new EffectiveAccessCalculationService(db), null!,
            AgileGovernedLifecycleRuntimeTests.RecipientAccessWithoutExternalEffects());
        var handler = new AccessImpactQueueJobHandler(impact, new AccessImpactPopulationQuery(db), null!, null!, null!, null!, null!, executionQueue: queue);
        for (var step = 0; step < 12; step++)
        {
            if (await db.ExecutionQueueItems.AsNoTracking().AnyAsync(x => x.Id == root.Id && x.Status == ExecutionQueueStatuses.Completed)) break;
            var work = Assert.IsType<ExecutionQueueItemDto>(await queue.ClaimNextAsync("calendario-real194", TimeSpan.FromMinutes(5)));
            var context = new ExecutionQueueJobContext(work, QueuePayload.Parse(work.PayloadJson), new DiscoveredTemporalRuntime194(fixture, work.Id));
            var result = await handler.HandleAsync(context, default); await handler.HandleAsync(context, default);
            db.ChangeTracker.Clear(); Assert.NotNull(await queue.CompleteOwnedByInternalIdAsync(work.Id, "calendario-real194", new(true, JsonSerializer.Serialize(result))));
        }
        _registrationOutput.WriteLine(JsonSerializer.Serialize(new { kind, starting,
            jobs = await db.ExecutionQueueItems.Select(x => new { x.Id, x.PublicId, x.EntityType, x.EntityId, x.JobType, x.Status, x.PayloadJson, x.ResultJson }).ToArrayAsync(),
            notices = await db.NotificationOccurrences.Select(x => new { x.SourceId, x.SourceType, x.Kind, x.Title, x.Severity, x.ResourceType, x.ResourceId }).ToArrayAsync() }));
        var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == root.Id);
        Assert.Equal(nameof(TemporalCatalogNotice), snapshot.EntityType);
        Assert.Equal(root.EntityType, PolicyAccessReconciliationCheckpoint.Read((await db.ExecutionQueueItems.SingleAsync(x => x.Id == root.Id)).ResultJson)!.EntityType);
        Assert.Equal(64, db.Model.FindEntityType(typeof(AccessChangeEntitySnapshot))!.FindProperty(nameof(AccessChangeEntitySnapshot.EntityType))!.GetMaxLength());
        var allFacts = await db.NotificationOccurrences.ToArrayAsync();
        // Si ambas fechas quedaron atrás, el arranque descubre dos transiciones
        // distintas; cada una tiene su propia causa y su único resultado.
        Assert.Equal(starting ? 1 : 2, allFacts.Length);
        Assert.Equal(allFacts.Length, allFacts.Select(x => x.SourceId).Distinct().Count());
        Assert.All(allFacts, x => { Assert.Equal("Catalog", x.SourceType); Assert.Equal("ProcessResult", x.Kind); });
        var fact = Assert.Single(allFacts, x => x.SourceId == root.PublicId); Assert.Equal("Catalog", fact.SourceType);
        Assert.Equal("ProcessResult", fact.Kind); Assert.Equal("Success", fact.Severity); Assert.Equal(seed.PublicId, fact.ResourceId);
        Assert.Contains(starting ? "Inicio efectivo" : "Fin efectivo", fact.Summary);
        var indexes = kind switch { "Tribe" => new[] { 0 }, "Squad" => [1,2,5], "Configuration" => [3], _ => [] };
        Assert.Equal(indexes.Select(index => ownerIds[index]).Order(), await db.UserNotifications.Where(x => x.NotificationOccurrenceId == fact.Id).Select(x => x.RecipientSysUserId).OrderBy(x => x).ToArrayAsync());
        Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
        var count = await db.ExecutionQueueItems.CountAsync();
        await scheduler.DiscoverDueAsync(DateTimeOffset.UtcNow); await scheduler.DiscoverDueAsync(DateTimeOffset.UtcNow);
        Assert.Equal(count, await db.ExecutionQueueItems.CountAsync()); Assert.Equal(allFacts.Length, await db.NotificationOccurrences.CountAsync());
    }

    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task DiscoveredAssignedAgileTemporalEvent194FreezesItsPersonAndWaitsForEveryDescendant(bool starting)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); var seeds = await SeedAsync(fixture);
        await using var setup = fixture.CreateContext();
        var people = await setup.Persons.Where(x => x.EmployeeNumber.StartsWith("P")).OrderBy(x => x.EmployeeNumber).ToArrayAsync();
        var focus = people[0]; var other = people[1];
        var graph = await AssignedCatalogEvent194Sql.SeedAccessAsync(setup, focus, other);
        var role = await setup.AgileRoles.SingleAsync(); role.ValidFrom = null; role.ValidTo = null;
        var tribe = await setup.AgileTribes.SingleAsync(); tribe.StartDate = null; tribe.EndDate = null;
        var squad = await setup.AgileSquads.SingleAsync(); squad.StartDate = null; squad.EndDate = null;
        var chapter = await setup.AgileChapters.SingleAsync();
        var owner = new SysUser { Username = "responsable-calendario194", Email = "responsable-calendario194@example.invalid", PersonId = people[3].Id, IsActive = true };
        var config = new AgileStructureRoleConfiguration { StructureType = "Chapter", ChapterId = chapter.Id, AgileRoleId = role.Id, Status = "Activo" };
        setup.AddRange(owner, config); await setup.SaveChangesAsync();
        setup.Add(new AgileStructureRoleTechnicalPermission { AgileStructureRoleConfigurationId = config.Id, TechnicalPermissionId = graph.Shared.Id });
        var start = starting ? DateTimeOffset.UtcNow.AddSeconds(3) : DateTimeOffset.UtcNow.AddMinutes(-10);
        var end = starting ? start.AddDays(1) : DateTimeOffset.UtcNow.AddMinutes(-1);
        var assignment = new PersonAgileRoleAssignment { PersonId = focus.Id, StructureType = "Chapter", ChapterId = chapter.Id, AgileRoleId = role.Id,
            Status = "Activo", AssignmentMode = "Temporal", StartDate = start, EndDate = end };
        setup.Add(assignment);
        foreach (var entry in setup.ChangeTracker.Entries<BaseEntity>()) entry.Entity.CreatedAt = start.AddMinutes(-1);
        await setup.SaveChangesAsync();
        if (!starting)
        {
            // El alta fija CreatedAt al guardar. El fixture vencido representa
            // una asignación/configuración que ya existía antes de ese período.
            await setup.PersonAgileRoleAssignments.Where(x => x.Id == assignment.Id).ExecuteUpdateAsync(update => update
                .SetProperty(x => x.CreatedAt, start.AddMinutes(-1)).SetProperty(x => x.UpdatedAt, (DateTimeOffset?)null));
            await setup.AgileStructureRoleConfigurations.Where(x => x.Id == config.Id).ExecuteUpdateAsync(update => update
                .SetProperty(x => x.CreatedAt, start.AddMinutes(-1)).SetProperty(x => x.UpdatedAt, (DateTimeOffset?)null));
        }
        var holder = await setup.SysUsers.SingleAsync(x => x.PersonId == focus.Id);
        await using var db = fixture.CreateContext(); var scheduler = new AgileExpirationService(db);
        await scheduler.DiscoverDueAsync(DateTimeOffset.UtcNow); Assert.Empty(await db.NotificationOccurrences.ToArrayAsync());
        if (starting && start > DateTimeOffset.UtcNow) await Task.Delay(start - DateTimeOffset.UtcNow + TimeSpan.FromMilliseconds(20));
        await scheduler.DiscoverDueAsync(DateTimeOffset.UtcNow); await scheduler.DiscoverDueAsync(DateTimeOffset.UtcNow);
        var prefix = (starting ? "AgileActivation:" : "AgileExpiration:") + nameof(PersonAgileRoleAssignment) + ":";
        var root = Assert.Single(await db.ExecutionQueueItems.Where(x => x.EntityType.StartsWith(prefix) && x.EntityId == assignment.Id).ToArrayAsync());
        var scope = PolicyAccessReconciliationCheckpoint.Read(root.ResultJson)!;
        Assert.Equal(focus.Id, Assert.Single(scope.PersonScopes).Key);
        Assert.Contains(graph.Shared.Id, scope.PersonScopes[focus.Id].TechnicalPermissionIds);
        Assert.DoesNotContain(graph.Unrelated.Id, scope.PersonScopes[focus.Id].TechnicalPermissionIds);
        if (!starting) Assert.Empty(scope.PersonScopes[focus.Id].GrantTechnicalPermissionIds!);
        var queue = new ExecutionQueueService(db);
        var impact = new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), new EffectiveAccessCalculationService(db), null!,
            AgileGovernedLifecycleRuntimeTests.RecipientAccessWithoutExternalEffects());
        var handler = new AccessImpactQueueJobHandler(impact, new AccessImpactPopulationQuery(db), null!, null!, null!, null!, null!, executionQueue: queue);
        long? markedId = null;
        for (var step = 0; step < 24 && !await db.NotificationOccurrences.AnyAsync(x => x.SourceId == root.PublicId && x.Kind == "ProcessResult"); step++)
        {
            var work = Assert.IsType<ExecutionQueueItemDto>(await queue.ClaimNextAsync("calendario-real194", TimeSpan.FromMinutes(5)));
            var context = new ExecutionQueueJobContext(work, QueuePayload.Parse(work.PayloadJson), new DiscoveredTemporalRuntime194(fixture, work.Id));
            var result = await handler.HandleAsync(context, default); await handler.HandleAsync(context, default);
            var startFact = await db.NotificationOccurrences.SingleOrDefaultAsync(x => x.SourceId == root.PublicId && x.Kind == "ProcessStarted");
            if (startFact is not null && markedId is null)
            {
                var copy = await db.UserNotifications.SingleAsync(x => x.NotificationOccurrenceId == startFact.Id && x.RecipientSysUserId == owner.Id);
                copy.IsRead = true; copy.IsArchived = true; await db.SaveChangesAsync(); markedId = copy.Id;
            }
            db.ChangeTracker.Clear(); Assert.NotNull(await queue.CompleteOwnedByInternalIdAsync(work.Id,"calendario-real194",new(true,JsonSerializer.Serialize(result))));
        }
        var facts = await db.NotificationOccurrences.Where(x => x.SourceId == root.PublicId).ToArrayAsync(); Assert.Equal(2, facts.Length);
        Assert.Single(facts, x => x.Kind == "ProcessStarted"); Assert.Equal("Success", Assert.Single(facts,x => x.Kind == "ProcessResult").Severity);
        foreach (var fact in facts)
        {
            Assert.Equal("Catalog", fact.SourceType); Assert.Equal(focus.PublicId, fact.ResourceId);
            Assert.Equal(new[] { holder.Id, owner.Id }.Order(), await db.UserNotifications.Where(x => x.NotificationOccurrenceId == fact.Id).Select(x => x.RecipientSysUserId).OrderBy(x => x).ToArrayAsync());
        }
        var retained = await db.UserNotifications.SingleAsync(x => x.Id == markedId); Assert.True(retained.IsRead); Assert.True(retained.IsArchived);
        var expected = await new EffectiveAccessCalculationService(db).CalculateAsync(focus.Id, DateTimeOffset.UtcNow);
        Assert.Contains(expected!.Permissions, x => x.AccessId == graph.Shared.Id && x.Expected);
        var unaffected = await new EffectiveAccessCalculationService(db).CalculateAsync(other.Id, DateTimeOffset.UtcNow);
        Assert.Contains(unaffected!.Permissions, x => x.AccessId == graph.Unrelated.Id && x.Expected);
        var count = await db.NotificationOccurrences.CountAsync(); await scheduler.DiscoverDueAsync(DateTimeOffset.UtcNow);
        Assert.Equal(count, await db.NotificationOccurrences.CountAsync());
    }

    private sealed class DiscoveredTemporalRuntime194(PartialUpdateSqlFixture fixture,long id):IExecutionQueueJobRuntime
    {
        public CancellationToken Token => default;
        public Task EnsureCanContinueAsync(CancellationToken ct) { ct.ThrowIfCancellationRequested(); return Task.CompletedTask; }
        public async Task UpdateProgressAsync(int? percent,long? current,long? total,string message,CancellationToken ct,string? checkpointToken=null)
        {
            await using var db = fixture.CreateContext();
            Assert.NotNull(await new ExecutionQueueService(db).UpdateOwnedProgressByInternalIdAsync(id,"calendario-real194",TimeSpan.FromMinutes(5),new(percent,current,total,message,checkpointToken),ct));
        }
    }
}
