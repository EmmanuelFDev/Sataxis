using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Notifications;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class TemporaryPrimaryMovementSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PrimaryChangeDoesNotAnnounceItsContinuedPeriodsAsExpired()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var source = await db.PersonOrganizationalAssignments.SingleAsync();
        var targetPair = await db.OrganizationUnitPositions.SingleAsync(row => row.PublicId == seed.Target);
        var clock = new MovementClock(DateTimeOffset.UtcNow);
        var target = new PersonOrganizationalAssignment
        {
            PersonId = source.PersonId, OrganizationUnitPositionId = targetPair.Id,
            IsPrimary = false, ValidFrom = clock.Now.AddDays(-1), ValidTo = clock.Now.AddDays(1)
        };
        db.Add(target); await db.SaveChangesAsync();
        await AddNoticeRecipientsAsync(db, source.PersonId);
        Assert.Equal(UseCaseHttpStatus.Accepted, (await Service(db, clock).MakePrimaryAsync(target.PublicId,
            new(clock.Now, "Cambio de posición principal"))).Status);
        var rootId = await ClaimContinuationCommandAsync(db, ExecutionOperationTypes.UpdateAttributes);
        await Service(db, clock).ApplyDefinitionByInternalTaskIdAsync(rootId);
        var root = await db.ExecutionQueueItems.SingleAsync(row => row.Id == rootId);
        root.Status = ExecutionQueueStatuses.Completed; root.FinishedAt = clock.Now;
        await db.SaveChangesAsync();
        var phase = await db.ExecutionQueueItems.SingleAsync(row => row.ParentExecutionQueueItemId == rootId);
        phase.Status = ExecutionQueueStatuses.Completed; phase.FinishedAt = clock.Now;
        await db.SaveChangesAsync();
        var facts = await db.NotificationOccurrences.Where(row => row.Kind == OrganizationalNoticeContext.Kind)
            .Select(row => row.EventKey).ToArrayAsync();
        Assert.Equal(2, facts.Length);
        Assert.Equal(2, await db.PersonOrganizationalAssignments.CountAsync(row => row.ValidFrom <= clock.Now
            && (!row.ValidTo.HasValue || row.ValidTo > clock.Now)));
        var expiration = new PersonOrganizationalAssignmentExpirationService(db);
        Assert.Equal(0, await expiration.DiscoverDueAsync(clock.Now.AddMinutes(1)));
        Assert.Equal(0, await expiration.DiscoverDueAsync(clock.Now.AddMinutes(2)));
        Assert.Equal(facts.Order(), (await db.NotificationOccurrences.Where(row => row.Kind == OrganizationalNoticeContext.Kind)
            .Select(row => row.EventKey).ToArrayAsync()).Order());
        Assert.False(await db.ExecutionQueueItems.AnyAsync(row => row.RequestSource == "SATAxis.FormalOrganizationExpiration"));
        // El vencimiento real de la continuación temporal debe seguir funcionando.
        Assert.Equal(1, await expiration.DiscoverDueAsync(clock.Now.AddDays(1)));
        var expirationTask = await db.ExecutionQueueItems.SingleAsync(row => row.RequestSource == "SATAxis.FormalOrganizationExpiration");
        var continuedTarget = await db.PersonOrganizationalAssignments.SingleAsync(row => row.IsPrimary
            && row.OrganizationUnitPositionId == targetPair.Id && row.ValidFrom == clock.Now);
        Assert.Equal(continuedTarget.Id, expirationTask.EntityId);
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(ExecutionQueueStatuses.Completed)]
    [InlineData(ExecutionQueueStatuses.Failed)]
    [InlineData(ExecutionQueueStatuses.Cancelled)]
    public async Task DelayedManualClosureDoesNotCreateAnotherExpirationOrRepeatItsNotices(string outcome)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var source = await db.PersonOrganizationalAssignments.SingleAsync();
        await AddNoticeRecipientsAsync(db, source.PersonId);
        var clock = new MovementClock(DateTimeOffset.UtcNow);
        var effectiveAt = clock.Now.ToOffset(TimeSpan.FromHours(-3));
        Assert.Equal(UseCaseHttpStatus.Created, (await Service(db, clock).CloseAsync(source.PublicId,
            new(effectiveAt, "Finalización con aplicación demorada"))).Status);
        var rootId = await ClaimContinuationCommandAsync(db, ExecutionOperationTypes.Delete);
        clock.Now = clock.Now.AddMinutes(1);
        Assert.Equal(UseCaseHttpStatus.Ok,
            (await Service(db, clock).ApplyCloseByInternalIdAsync(source.Id, effectiveAt, rootId)).Status);
        var root = await db.ExecutionQueueItems.SingleAsync(row => row.Id == rootId);
        root.Status = ExecutionQueueStatuses.Completed; root.FinishedAt = clock.Now;
        await db.SaveChangesAsync();
        var phase = await db.ExecutionQueueItems.SingleAsync(row => row.ParentExecutionQueueItemId == rootId);
        Assert.True(phase.AvailableAt > effectiveAt);
        phase.Status = outcome; phase.FinishedAt = clock.Now;
        await db.SaveChangesAsync();
        var facts = await db.NotificationOccurrences.Where(row => row.Kind == OrganizationalNoticeContext.Kind)
            .Select(row => row.EventKey).ToArrayAsync();
        Assert.Equal(2, facts.Length);
        var expiration = new PersonOrganizationalAssignmentExpirationService(db);
        Assert.Equal(0, await expiration.DiscoverDueAsync(clock.Now.AddSeconds(1)));
        Assert.Equal(0, await expiration.DiscoverDueAsync(clock.Now.AddMinutes(1)));
        Assert.Equal(2, await db.ExecutionQueueItems.CountAsync());
        Assert.Equal(facts.Order(), (await db.NotificationOccurrences.Where(row => row.Kind == OrganizationalNoticeContext.Kind)
            .Select(row => row.EventKey).ToArrayAsync()).Order());
        Assert.False(await db.ExecutionQueueItems.AnyAsync(row => row.RequestSource == "SATAxis.FormalOrganizationExpiration"));
    }
}
