using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AgilePartialUpdateSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("Tribe"), InlineData("Squad"), InlineData("Role"), InlineData("Configuration")]
    public async Task ImmediatePastStartEvent194DoesNotInventAnActivationBeforeTheSourceExisted(string kind)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seeds = await SeedAsync(fixture);
        var seed = await RegistrationSeedAsync(fixture, seeds, kind, false);
        var start = DateTimeOffset.UtcNow.AddMinutes(-10);
        var end = DateTimeOffset.UtcNow.AddDays(2);
        await InitializeRenewableScheduleAsync(fixture, seed, start, end);
        await using var db = fixture.CreateContext();
        var created = kind == "Configuration"
            ? (await db.AgileStructureRoleConfigurations.SingleAsync()).CreatedAt
            : (await EntityAsync(db, seed)).CreatedAt;
        Assert.True(created > start);
        var planner = new AgileExpirationService(db);
        await planner.DiscoverDueAsync(DateTimeOffset.UtcNow);
        await planner.DiscoverDueAsync(DateTimeOffset.UtcNow);
        Assert.Empty(await db.ExecutionQueueItems.Where(x => x.EntityId == seed.Id
            && x.EntityType.StartsWith("AgileActivation:" + RegistrationEntityType(kind) + ":")).ToArrayAsync());
        var expiration = await db.ExecutionQueueItems.SingleAsync(x => x.EntityId == seed.Id
            && x.EntityType.StartsWith("AgileExpiration:" + RegistrationEntityType(kind) + ":"));
        Assert.Equal(ExecutionQueueStatuses.Scheduled, expiration.Status);
        Assert.Equal(0, expiration.Attempts);
        Assert.Empty(await db.NotificationOccurrences.ToArrayAsync());
        Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("Tribe", false), InlineData("Squad", false), InlineData("Role", false), InlineData("Configuration", false)]
    [InlineData("Tribe", true), InlineData("Squad", true), InlineData("Role", true), InlineData("Configuration", true)]
    public async Task AppliedPastStartEvent194DistinguishesTheMainChangeFromAnUnrelatedMetadataEdit(string kind, bool metadataOnly)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await RegistrationSeedAsync(fixture, await SeedAsync(fixture), kind, false);
        var start = DateTimeOffset.UtcNow.AddMinutes(-10);
        await InitializeRenewableScheduleAsync(fixture, seed, start, start.AddDays(2));
        await using var db = fixture.CreateContext();
        var type = RegistrationEntityType(kind);
        if (kind == "Configuration") (await db.AgileStructureRoleConfigurations.SingleAsync()).CreatedAt = start.AddMinutes(-1);
        else (await EntityAsync(db, seed)).CreatedAt = start.AddMinutes(-1);
        var root = new ExecutionQueueItem { EntityType = type, EntityId = seed.Id, Status = ExecutionQueueStatuses.Completed };
        db.Add(root);
        await db.SaveChangesAsync();
        db.Add(new AccessChangeEntitySnapshot
        {
            ExecutionQueueItemId = root.Id, EntityType = type, EntityId = seed.Id, AppliedAt = DateTimeOffset.UtcNow,
            BeforeJson = metadataOnly ? JsonSerializer.Serialize(new { ValidFrom = start, Status = "Activo", Name = "Anterior" }) : "{}",
            AfterJson = JsonSerializer.Serialize(new { ValidFrom = start, Status = "Activo", Name = "Actual" })
        });
        await db.SaveChangesAsync();
        var planner = new AgileExpirationService(db);
        await planner.DiscoverDueAsync(DateTimeOffset.UtcNow);
        await planner.DiscoverDueAsync(DateTimeOffset.UtcNow);
        var activations = await db.ExecutionQueueItems.Where(x => x.EntityId == seed.Id
            && x.EntityType.StartsWith("AgileActivation:" + type + ":")).ToArrayAsync();
        Assert.Equal(metadataOnly ? 1 : 0, activations.Length);
        Assert.Empty(await db.NotificationOccurrences.ToArrayAsync());
        Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
    }
}
