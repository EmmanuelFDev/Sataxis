using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class RecipientNeedClosureSqlTests
{
    [Fact]
    public async Task RetentionReviewPagesRespectConsentAndResumeAfterCancellationWithoutDoubleCounting()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedAsync(db, false);
        var connector = await db.Connectors.SingleAsync();
        async Task<ApplicationConnectorAccountRecipient> AddRecipientAsync(int number, long connectorId, long relationId)
        {
            var app = new BusinessApplication { Code = $"REV-{number}", Name = $"Aplicación {number}" };
            db.Add(app); await db.SaveChangesAsync();
            var target = new BusinessApplicationConnector { BusinessApplicationId = app.Id, ConnectorId = connectorId };
            db.Add(target); await db.SaveChangesAsync();
            var link = new ApplicationConnectorAccountRecipient { PersonId = seed.PersonId,
                BusinessApplicationConnectorId = target.Id, AccountTechnicalConnectionId = relationId };
            db.Add(link); await db.SaveChangesAsync(); return link;
        }
        for (var number = 1; number <= 25; number++) await AddRecipientAsync(number, connector.Id, seed.RelationId);
        var other = new Connector { Code = "OTRO-REV", Name = "Otro Conector", TechnicalConnectionId = connector.TechnicalConnectionId };
        db.Add(other); await db.SaveChangesAsync();
        var relation = await db.AccountTechnicalConnections.SingleAsync();
        var otherRelation = new AccountTechnicalConnection { AccountId = relation.AccountId, ConnectorId = other.Id,
            TechnicalConnectionId = other.TechnicalConnectionId };
        db.Add(otherRelation); await db.SaveChangesAsync();
        var outside = await AddRecipientAsync(26, other.Id, otherRelation.Id);
        var queue = new ExecutionQueueService(db);
        var receipt = (await AccountRecipientRetentionReviewService.QueueAsync(db, queue, [connector.Id], default))!;
        var late = await AddRecipientAsync(27, connector.Id, seed.RelationId);
        var work = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == receipt.Id);
        work.Status = ExecutionQueueStatuses.Running; work.Attempts = 1; work.LockedByWorkerName = "revision-paginas";
        await db.SaveChangesAsync();
        var execution = (await queue.GetByInternalIdAsync(work.Id))!;
        var first = await Service(db).ReviewUnusedRecipientsPageAsync(execution);
        Assert.True(first.HasMore); Assert.Equal(25, first.Reviewed); Assert.Equal(25, first.Retired);
        // Otra conexión modifica el estado operativo, como la cancelación y recuperación reales.
        await using (var operational = fixture.CreateContext())
            await operational.ExecutionQueueItems.Where(x => x.Id == work.Id)
                .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.Status, ExecutionQueueStatuses.Cancelled));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Service(db).ReviewUnusedRecipientsPageAsync(execution));
        await using (var operational = fixture.CreateContext())
            await operational.ExecutionQueueItems.Where(x => x.Id == work.Id).ExecuteUpdateAsync(setters => setters
                .SetProperty(x => x.Status, ExecutionQueueStatuses.Running).SetProperty(x => x.Attempts, 2)
                .SetProperty(x => x.LockedByWorkerName, "revision-recuperada").SetProperty(x => x.LockedUntil, DateTimeOffset.UtcNow.AddMinutes(5)));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Service(db).ReviewUnusedRecipientsPageAsync(execution));
        db.ChangeTracker.Clear();
        var resumedExecution = (await queue.GetByInternalIdAsync(work.Id))!;
        var resumed = await Service(db).ReviewUnusedRecipientsPageAsync(resumedExecution);
        Assert.False(resumed.HasMore); Assert.Equal(26, resumed.Reviewed); Assert.Equal(26, resumed.Retired);
        var repeated = await Service(db).ReviewUnusedRecipientsPageAsync(resumedExecution);
        Assert.Equal(resumed.Reviewed, repeated.Reviewed); Assert.Equal(resumed.Retired, repeated.Retired);
        Assert.False(await db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters().Where(x => x.Id == outside.Id).Select(x => x.IsDeleted).SingleAsync());
        Assert.False(await db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters().Where(x => x.Id == late.Id).Select(x => x.IsDeleted).SingleAsync());
        var page = (await RecipientRetentionReviewQuery.ReadAsync(db, receipt.Id, 3, 10, default))!;
        Assert.Equal(26, page.Total); Assert.Equal(6, page.Items.Count);
        Assert.True((await db.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.Id == work.Id)).ResultJson.Length < 2000);
        Assert.Single(await db.Accounts.ToArrayAsync()); Assert.Equal(2, await db.AccountTechnicalConnections.CountAsync());
    }

    [Theory]
    [InlineData("Future", "Pending")]
    [InlineData("MissingEvidence", "Pending")]
    [InlineData("PendingModel", "Pending")]
    [InlineData("Present", "ObservedOnly")]
    [InlineData("NoRecipient", "ObservedOnly")]
    public async Task RetentionPresentationDistinguishesUncertaintyFutureAndUnselectedEvidence(string situation, string group)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedAsync(db, false);
        db.SystemParameters.Add(new() { Key = AccountRecipientRetentionPolicy.ParameterKey, Value = "Keep" });
        if (situation == "Future") await AddNeedAsync(db, seed, DateTimeOffset.UtcNow.AddDays(5));
        if (situation == "MissingEvidence") db.Remove(await db.PlatformAccessChangeEvidence.SingleAsync());
        if (situation == "PendingModel")
            await SATAxis.Infrastructure.Persistence.ExecutionQueueModelRegistration.RegisterNewAsync(db, new ExecutionQueueItem
            { EntityType = nameof(Person), EntityId = seed.PersonId, JobType = ExecutionQueueTypes.AccessModelReconciliation,
              OperationType = ExecutionOperationTypes.UpdateAttributes, Status = ExecutionQueueStatuses.Queued }, [seed.PersonId], null, "{}", default);
        if (situation is "Present" or "NoRecipient")
            (await db.AccountTechnicalPermissionAssignments.SingleAsync()).ObservedState = TechnicalAccessAssignmentStates.Present;
        if (situation == "NoRecipient") (await db.ApplicationConnectorAccountRecipients.SingleAsync()).IsDeleted = true;
        await db.SaveChangesAsync();
        var workspace = Assert.IsType<ApplicationConnectorAccountRecipientAccessWorkspace>((await Service(db).GetByInternalIdAsync(seed.PersonId)).Value);
        var presentation = Assert.Single(workspace.Associations);
        Assert.Equal(group, presentation.Group);
        Assert.Equal(situation != "NoRecipient", presentation.HasRecipient);
        if (situation == "NoRecipient") Assert.Empty(workspace.Items);
        if (situation == "Future") Assert.True(presentation.HasFutureNeed);
        if (situation == "PendingModel") { Assert.True(presentation.HasOtherBlockingOperations); Assert.Contains("Otra operación", presentation.Reason); }
        if (situation == "MissingEvidence") { Assert.Null(presentation.ObservedRoleCount); Assert.Null(presentation.ObservedPermissionCount); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RetentionKeepPreservesSelectionWithVerifiedAbsenceAndShowsItSeparately(bool role)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedAsync(db, role);
        db.SystemParameters.Add(new() { Key = AccountRecipientRetentionPolicy.ParameterKey, Value = "Keep" });
        await db.SaveChangesAsync();
        await Service(db).CompleteRetirementByInternalIdAsync(seed.TaskId);
        Assert.False(await Service(db).TryCloseUnusedRecipientAsync(seed.RecipientId));
        db.ChangeTracker.Clear();
        Assert.False((await db.ApplicationConnectorAccountRecipients.SingleAsync()).IsDeleted);
        var workspace = Assert.IsType<ApplicationConnectorAccountRecipientAccessWorkspace>((await Service(db).GetByInternalIdAsync(seed.PersonId)).Value);
        var presentation = Assert.Single(workspace.Associations);
        Assert.Equal("Retained", presentation.Group);
        Assert.Equal("VerifiedRegisteredAbsence", presentation.ObservationCoverage);
        Assert.Equal(0, presentation.ExpectedRoleCount + presentation.ExpectedPermissionCount);
        Assert.Single(workspace.Items);
    }

    [Fact]
    public async Task RetentionReviewIsScopedResumableAndDoesNotRestoreOrMutateAccounts()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedAsync(db, false);
        var connectorId = (await db.Connectors.SingleAsync()).Id;
        var queue = new ExecutionQueueService(db);
        var receipt = await AccountRecipientRetentionReviewService.QueueAsync(db, queue, [connectorId], default);
        Assert.NotNull(receipt);
        var row = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == receipt.Id);
        row.Status = ExecutionQueueStatuses.Running; row.Attempts = 1; row.LockedByWorkerName = "revision-prueba";
        await db.SaveChangesAsync();
        var execution = (await queue.GetByInternalIdAsync(row.Id))!;
        var first = await Service(db).ReviewUnusedRecipientsPageAsync(execution);
        Assert.False(first.HasMore); Assert.Equal(1, first.Reviewed); Assert.Equal(1, first.Retired);
        var resumed = await Service(db).ReviewUnusedRecipientsPageAsync(execution);
        Assert.Equal(first.Reviewed, resumed.Reviewed); Assert.Equal(first.Retired, resumed.Retired);
        Assert.Single(await db.ExecutionQueueItemLogs.Where(x => x.ExecutionQueueItemId == row.Id && x.Message.StartsWith("Revisión de")).ToArrayAsync());
        Assert.Single(await db.AccessRemediationTasks.ToArrayAsync());
        Assert.Single(await db.Accounts.ToArrayAsync()); Assert.Single(await db.AccountTechnicalConnections.ToArrayAsync());
        Assert.True(await db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters().Where(x => x.Id == seed.RecipientId).Select(x => x.IsDeleted).SingleAsync());
        var results = await RecipientRetentionReviewQuery.ReadAsync(db, receipt.Id, 1, 10, default);
        Assert.NotNull(results); Assert.Equal(1, results.Total); Assert.Equal("Retired", Assert.Single(results.Items).Outcome);
    }

    [Fact]
    public async Task RetentionReviewRejectsForgedOriginAndStopsAfterKeep()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedAsync(db, false);
        var connectorId = (await db.Connectors.SingleAsync()).Id;
        var queue = new ExecutionQueueService(db);
        var receipt = (await AccountRecipientRetentionReviewService.QueueAsync(db, queue, [connectorId], default))!;
        var row = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == receipt.Id);
        row.Status = ExecutionQueueStatuses.Running; row.Attempts = 1; row.LockedByWorkerName = "revision-prueba";
        db.SystemParameters.Add(new() { Key = AccountRecipientRetentionPolicy.ParameterKey, Value = "Keep" });
        await db.SaveChangesAsync();
        var page = await Service(db).ReviewUnusedRecipientsPageAsync((await queue.GetByInternalIdAsync(row.Id))!);
        Assert.Equal(0, page.Retired); Assert.Equal(1, page.Retained);
        Assert.False(await Service(db).TryCloseUnusedRecipientAsync(seed.RecipientId, reviewOriginId: long.MaxValue));
        Assert.False((await db.ApplicationConnectorAccountRecipients.SingleAsync()).IsDeleted);
        Assert.Single(await db.AccessRemediationTasks.ToArrayAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RetentionReviewOnlyQueriesRecordedTargetsAndWaitsForChild(bool role)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        await db.Database.ExecuteSqlRawAsync("CREATE USER [cuenta_cierre] WITHOUT LOGIN; CREATE ROLE [rol_cierre];");
        var seed = await SeedAsync(db, role, nativeSql: true);
        var mechanism = role ? (await db.TechnicalRoles.SingleAsync()).AccessMechanismId : (await db.TechnicalPermissions.SingleAsync()).AccessMechanismId;
        var extra = await AddUnobservedSqlTargetAsync(db, seed, false, mechanism);
        var connectorId = (await db.Connectors.SingleAsync()).Id;
        var queue = ClosureQueue(db);
        var receipt = (await AccountRecipientRetentionReviewService.QueueAsync(db, queue, [connectorId], default))!;
        var row = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == receipt.Id);
        row.Status = ExecutionQueueStatuses.Running; row.Attempts = 1; row.LockedByWorkerName = "revision-prueba";
        row.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10); await db.SaveChangesAsync();
        var page = await Service(db).ReviewUnusedRecipientsPageAsync((await queue.GetByInternalIdAsync(row.Id))!);
        Assert.Equal(1, page.PendingVerification); Assert.Equal(0, page.Retired);
        var child = await db.AccessRemediationTasks.SingleAsync(x => x.RemediationType == AccessRemediationTypes.RecipientClosureVerification);
        var childQueue = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == nameof(AccessRemediationTask) && x.EntityId == child.Id);
        Assert.Equal(row.Id, childQueue.ParentExecutionQueueItemId);
        var scope = PolicyAccessReconciliationCheckpoint.Read(childQueue.ResultJson)!.PersonScopes[seed.PersonId];
        Assert.Empty(scope.GrantTechnicalPermissionIds!); Assert.Empty(scope.GrantTechnicalRoleIds!);
        Assert.Equal(new[] { extra.AccessId }, scope.TechnicalPermissionIds);
        Assert.False((await RecipientRetentionReviewQuery.ReadAsync(db, receipt.Id, 1, 10, default))!.IsFinal);
        await queue.CompleteOwnedByInternalIdAsync(row.Id, "revision-prueba", new(true,
            RecipientRetentionReviewResultStorage.Write(RecipientRetentionReviewCheckpoint.Read(page.CheckpointJson)!, page.CheckpointJson)));
        var result = await RunClosureQueryAsync(db, child.Id);
        Assert.True(result.Status == AccessRemediationStatuses.Verified, result.ErrorMessage);
        db.ChangeTracker.Clear();
        var final = (await RecipientRetentionReviewQuery.ReadAsync(db, receipt.Id, 1, 10, default))!;
        Assert.True(final.IsFinal); Assert.Equal(1, final.Retired); Assert.Equal(0, final.PendingVerification);
        Assert.Equal("Retired", Assert.Single(final.Items).Outcome);
        Assert.All(await db.PlatformAccessChangeEvidence.Where(x => x.AccessRemediationTaskId == child.Id).ToArrayAsync(),
            evidence => Assert.Equal("Query", evidence.Operation));
    }

    [Fact]
    public async Task RetentionExplicitReviewCanRetireAnEmptySelectionWithoutQueryingCatalog()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedAsync(db, false);
        (await db.AccessRemediationTasks.SingleAsync()).IsDeleted = true;
        (await db.AccountTechnicalPermissionAssignments.SingleAsync()).GrantedAt = null;
        await db.SaveChangesAsync();
        Assert.False(await Service(db).TryCloseUnusedRecipientAsync(seed.RecipientId));
        var connectorId = (await db.Connectors.SingleAsync()).Id;
        var queue = ClosureQueue(db);
        var receipt = (await AccountRecipientRetentionReviewService.QueueAsync(db, queue, [connectorId], default))!;
        var row = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == receipt.Id);
        row.Status = ExecutionQueueStatuses.Running; row.Attempts = 1; row.LockedByWorkerName = "revision-prueba";
        await db.SaveChangesAsync();
        var page = await Service(db).ReviewUnusedRecipientsPageAsync((await queue.GetByInternalIdAsync(row.Id))!);
        Assert.Equal(1, page.Retired); Assert.Equal(0, page.PendingVerification);
        Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
    }
}
