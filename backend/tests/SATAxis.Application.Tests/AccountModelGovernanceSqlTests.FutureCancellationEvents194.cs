using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AccountModelGovernanceSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false), InlineData(true)]
    public async Task FutureCancellationEvent194KeepsItsAlreadyPreparedAccountAndDoesNotInventCleanup(bool movement)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext(); var creation = await CreationSeedAsync(setup, false);
        setup.Remove(await setup.PersonAdditionalLaborRoleAssignments.SingleAsync(x => x.PersonId == creation.Person.Id));
        await setup.SaveChangesAsync();
        await using var db = new SataxisDbContext(fixture.Options, new Actor(creation.Data.Requester));
        var model = Model(db, creation.Data.Requester);
        Assert.Equal(UseCaseHttpStatus.Ok, (await model.CreateAccountsByConnectorAsync(creation.Person.PublicId, creation.Request with
        { PreparationApplicationIds = [creation.Data.NewRelation.BusinessApplication.PublicId] })).Status);
        var prepared = await db.ExecutionQueueItems.SingleAsync();
        prepared.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await model.ApplyCreationPlanByInternalIdAsync(prepared.Id); await FinishAccountNotice194Async(db, prepared);
        foreach (var access in await db.AccessRemediationTasks.ToArrayAsync())
        {
            foreach (var job in await db.ExecutionQueueItems.Where(x => x.EntityType == nameof(AccessRemediationTask) && x.EntityId == access.Id).ToArrayAsync())
                await FinishAccountNotice194Async(db, job);
            access.Status = AccessRemediationStatuses.Verified; access.ExecutedAt = DateTimeOffset.UtcNow; access.VerifiedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
        }
        var account = await db.Accounts.SingleAsync(x => x.PersonId == creation.Person.Id);
        var accountVersion = account.RowVersion.ToArray();
        var preparationFact = await db.NotificationOccurrences.SingleAsync(x => x.SourceType == "Catalog" && x.SourceId == prepared.PublicId);
        var historyCopy = await db.UserNotifications.SingleAsync(x => x.NotificationOccurrenceId == preparationFact.Id);
        historyCopy.IsRead = true; historyCopy.IsArchived = true; await db.SaveChangesAsync();
        var accessBefore = JsonSerializer.Serialize(await db.AccessRemediationTasks.AsNoTracking().OrderBy(x => x.Id).ToArrayAsync());
        var identitiesBefore = JsonSerializer.Serialize(await db.AccountTechnicalConnections.AsNoTracking().OrderBy(x => x.Id).ToArrayAsync());
        var recipientsBefore = JsonSerializer.Serialize(await db.ApplicationConnectorAccountRecipients.AsNoTracking().OrderBy(x => x.Id).ToArrayAsync());
        var type = new OrganizationUnitType { Code = "CANCEL-TIPO194", Name = "Tipo para cancelación" };
        var sourcePosition = new Position { Code = "CANCEL-ORIGEN194", Name = "Origen" };
        var targetPosition = new Position { Code = "CANCEL-DESTINO194", Name = "Destino" };
        db.AddRange(type, sourcePosition, targetPosition); await db.SaveChangesAsync();
        var unit = new OrganizationUnit { Code = "CANCEL-UNIDAD194", Name = "Unidad para cancelación", OrganizationUnitTypeId = type.Id };
        db.Add(unit); await db.SaveChangesAsync();
        var sourcePair = new OrganizationUnitPosition { OrganizationUnitId = unit.Id, PositionId = sourcePosition.Id };
        var targetPair = new OrganizationUnitPosition { OrganizationUnitId = unit.Id, PositionId = targetPosition.Id };
        db.AddRange(sourcePair, targetPair); await db.SaveChangesAsync();
        var now = DateTimeOffset.UtcNow; var start = now.AddDays(1); var end = start.AddDays(1);
        var source = new PersonOrganizationalAssignment { PersonId = creation.Person.Id, OrganizationUnitPositionId = sourcePair.Id,
            IsPrimary = true, ValidFrom = now.AddDays(-1) };
        db.Add(source); await db.SaveChangesAsync();
        var actor = new Actor(creation.Data.Requester); var queue = new ExecutionQueueService(db, actor);
        var actions = new AccessChangeTaskApplicationService(db, actor, audit: PartialUpdateSqlFixture.Audit(db));
        var lifecycle = new PersonOrganizationalAssignmentLifecycleService(db, PartialUpdateSqlFixture.Audit(db), actions);
        var response = movement
            ? await lifecycle.MoveAsync(source.PublicId, new(targetPair.PublicId, start, true, end, Convert.ToBase64String(source.RowVersion), "Programar traslado"))
            : await lifecycle.CreateAsync(new(creation.Person.PublicId, targetPair.PublicId, false, start, end));
        Assert.Equal(UseCaseHttpStatus.Created, response.Status);
        var planRoot = await db.ExecutionQueueItems.SingleAsync(x => x.JobType == ExecutionQueueTypes.FormalOrganizationLifecycle && x.Status != ExecutionQueueStatuses.Completed);
        async Task<ExecutionQueueItemDto> Claim(long id)
        {
            if ((await actions.GetByIdAsync((await db.ExecutionQueueItems.SingleAsync(x => x.Id == id)).PublicId))?.WorkerDispatch?.Status == WorkerDispatchStatuses.WaitingManual)
                Assert.Equal(UseCaseHttpStatus.Ok, (await actions.ApplyNowAsync(new([(await db.ExecutionQueueItems.SingleAsync(x => x.Id == id)).PublicId]))).Status);
            var work = Assert.IsType<ExecutionQueueItemDto>(await queue.ClaimNextAsync("cancelacion-cuenta194", TimeSpan.FromMinutes(5)));
            Assert.Equal(id, work.Id); return work;
        }
        await Claim(planRoot.Id);
        if (movement) Assert.Equal(UseCaseHttpStatus.Ok, (await lifecycle.ApplyMovementByInternalIdAsync(source.Id, planRoot.Id)).Status);
        else await lifecycle.ApplyDefinitionByInternalTaskIdAsync(planRoot.Id);
        db.ChangeTracker.Clear();
        Assert.NotNull(await queue.CompleteOwnedByInternalIdAsync(planRoot.Id, "cancelacion-cuenta194", new(true, "{}")));
        var target = await db.PersonOrganizationalAssignments.SingleAsync(x => x.OrganizationUnitPositionId == targetPair.Id);
        var plan = movement ? await db.PersonOrganizationalMovements.SingleAsync() : null;
        var countBeforeCancel = await db.AccessRemediationTasks.CountAsync();
        var cancel = movement
            ? await lifecycle.CancelMovementAsync(plan!.PublicId, new(Convert.ToBase64String(plan.RowVersion), "Cancelar antes del inicio"))
            : await lifecycle.CancelFutureAsync(target.PublicId, new("Cancelar antes del inicio"));
        Assert.Equal(UseCaseHttpStatus.Created, cancel.Status);
        var cancellation = await db.ExecutionQueueItems.Where(x => x.JobType == ExecutionQueueTypes.FormalOrganizationLifecycle
            && x.Id != planRoot.Id).OrderByDescending(x => x.Id).FirstAsync();
        await Claim(cancellation.Id);
        if (movement)
        {
            Assert.Equal(UseCaseHttpStatus.Ok, (await lifecycle.ApplyPlanCancellationByInternalIdAsync(target.Id, cancellation.Id)).Status);
            Assert.Equal(UseCaseHttpStatus.Ok, (await lifecycle.ApplyPlanCancellationByInternalIdAsync(target.Id, cancellation.Id)).Status);
        }
        else
        {
            await lifecycle.ApplyCancelFutureByInternalIdAsync(target.Id, cancellation.Id);
            await lifecycle.ApplyCancelFutureByInternalIdAsync(target.Id, cancellation.Id);
        }
        db.ChangeTracker.Clear();
        Assert.NotNull(await queue.CompleteOwnedByInternalIdAsync(cancellation.Id, "cancelacion-cuenta194", new(true, "{}")));
        var final = Assert.Single(await db.NotificationOccurrences.Where(x => x.SourceId == cancellation.PublicId).ToArrayAsync());
        Assert.Equal("Information", final.Severity); Assert.Contains("cancelad", final.Title, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(await db.ExecutionQueueItems.ToArrayAsync(), x => x.ParentExecutionQueueItemId == cancellation.Id);
        Assert.Equal(countBeforeCancel, await db.AccessRemediationTasks.CountAsync());
        Assert.Equal(accountVersion, (await db.Accounts.SingleAsync(x => x.Id == account.Id)).RowVersion);
        Assert.Equal(accessBefore, JsonSerializer.Serialize(await db.AccessRemediationTasks.AsNoTracking().OrderBy(x => x.Id).ToArrayAsync()));
        Assert.Equal(identitiesBefore, JsonSerializer.Serialize(await db.AccountTechnicalConnections.AsNoTracking().OrderBy(x => x.Id).ToArrayAsync()));
        Assert.Equal(recipientsBefore, JsonSerializer.Serialize(await db.ApplicationConnectorAccountRecipients.AsNoTracking().OrderBy(x => x.Id).ToArrayAsync()));
        var oldCopy = await db.UserNotifications.SingleAsync(x => x.Id == historyCopy.Id); Assert.True(oldCopy.IsRead); Assert.True(oldCopy.IsArchived);
        Assert.Equal(preparationFact.Title, (await db.NotificationOccurrences.SingleAsync(x => x.Id == preparationFact.Id)).Title);
    }
}
