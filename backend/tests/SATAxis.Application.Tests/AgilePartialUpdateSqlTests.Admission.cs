using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Tests;

public sealed partial class AgilePartialUpdateSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false)] [InlineData(true)]
    public async Task PendingAssignmentProtectsItsActualAgileRole(bool legacy)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seeds = await SeedAsync(fixture);
        var assignment = await RegistrationSeedAsync(fixture, seeds, "Assignment", false);
        var first = await RegistrationOperationAsync(fixture, assignment, false);
        var second = await RegistrationOperationAsync(fixture, seeds.Single(x => x.Kind == "Role"), false);
        await using var db = fixture.CreateContext(); Assert.True(await first(Service(db), default));
        var task = await db.ExecutionQueueItems.SingleAsync();
        if (legacy) { ModelAdmissionSqlTestEvidence.RemoveAdmission(task); await db.SaveChangesAsync(); }
        await Assert.ThrowsAsync<ResourceVersionConflictException>(() => second(Service(db), default));
        Assert.Single(await db.ExecutionQueueItems.ToArrayAsync());
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false, false)] [InlineData(true, false)]
    [InlineData(false, true)] [InlineData(true, true)]
    public async Task AgileRoleAndConfigurationCannotFreezeIncompatibleVersions(bool configurationFirst, bool failed)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seeds = await SeedAsync(fixture);
        var configuration = await RegistrationSeedAsync(fixture, seeds, "Configuration", false);
        var role = seeds.Single(x => x.Kind == "Role");
        var first = await RegistrationOperationAsync(fixture, configurationFirst ? configuration : role, false);
        var second = await RegistrationOperationAsync(fixture, configurationFirst ? role : configuration, false);
        await using var db = fixture.CreateContext();
        await first(Service(db), default);
        var task = await db.ExecutionQueueItems.SingleAsync();
        if (failed) { task.Status = ExecutionQueueStatuses.Failed; await db.SaveChangesAsync(); }
        var notices = await db.NotificationOccurrences.CountAsync();
        // El control específico de padres activos sigue siendo anterior al registro;
        // el guard compartido cubre también el sentido inverso y Failed.
        if (!configurationFirst && !failed)
            await Assert.ThrowsAsync<InvalidOperationException>(() => second(Service(db), default));
        else await Assert.ThrowsAsync<ResourceVersionConflictException>(() => second(Service(db), default));
        Assert.Equal(task.PublicId, (await db.ExecutionQueueItems.AsNoTracking().SingleAsync()).PublicId);
        Assert.Single(await db.AccessChangeEntitySnapshots.ToArrayAsync());
        Assert.Equal(notices, await db.NotificationOccurrences.CountAsync());
        Assert.NotEqual("Nombre propuesto", (await db.AgileRoles.AsNoTracking().SingleAsync()).Name);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task LegacyConfigurationAlsoProtectsItsRoleWithoutANewScopeField()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seeds = await SeedAsync(fixture);
        var configuration = await RegistrationSeedAsync(fixture, seeds, "Configuration", false);
        var first = await RegistrationOperationAsync(fixture, configuration, false);
        var second = await RegistrationOperationAsync(fixture, seeds.Single(x => x.Kind == "Role"), false);
        await using var db = fixture.CreateContext(); await first(Service(db), default);
        var task = await db.ExecutionQueueItems.SingleAsync(); ModelAdmissionSqlTestEvidence.RemoveAdmission(task); await db.SaveChangesAsync();
        await Assert.ThrowsAsync<ResourceVersionConflictException>(() => second(Service(db), default));
        Assert.Single(await db.ExecutionQueueItems.ToArrayAsync());
    }
}
