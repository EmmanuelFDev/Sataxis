using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Access;
using SATAxis.Application.Operations;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class PositionModelApplicationSqlTests
{
    [LiveSqlServerTheory, InlineData("Organizational"), InlineData("Additional"), Trait("Category", "LiveConnector")]
    public async Task TemporalDiscoveryLeavesTheExistingWorkerAndPendingIdentityProposalUsable(string kind)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await using var db = fixture.CreateContext();
        var (seed, _) = await SeedTemporalSchedulerAsync(db, kind);
        Assert.Equal(1, await DiscoverTemporalAsync(db, kind)); var worker = await db.ExecutionQueueItems.SingleAsync(); await RunAsync(db, worker);
        db.Add(new ExecutionQueueItem { QueueName = ExecutionQueueNames.IamAccess, JobType = ExecutionQueueTypes.AccessModelReconciliation,
            EntityType = nameof(Person), EntityId = seed.People[0].Id, OperationType = ExecutionOperationTypes.UpdateAttributes,
            Status = ExecutionQueueStatuses.Paused, PayloadJson = "{}" }); await db.SaveChangesAsync();
        var timer = System.Diagnostics.Stopwatch.StartNew();
        await SataxisEfTransaction.ExecuteAsync(db, async ct =>
        {
            Assert.Equal(0, await DiscoverTemporalAsync(db, kind));
            await Assert.ThrowsAsync<SATAxis.Application.Common.ResourceVersionConflictException>(() =>
                PersonDefinitionModelCommand.RequireNoPendingAsync(db, seed.People[0].Id, ct));
            await AssertProgressAsync(fixture, worker.Id); return true;
        }, isolationLevel: IsolationLevel.Serializable);
        output.WriteLine($"Descubrimiento {kind} con dependencia pendiente y heartbeat/progreso antes del commit: {timer.Elapsed.TotalMilliseconds:F0} ms.");
        db.ChangeTracker.Clear(); Assert.Equal(2, await db.ExecutionQueueItems.CountAsync());
        Assert.Equal(ExecutionQueueStatuses.Running, (await db.ExecutionQueueItems.SingleAsync(x => x.Id == worker.Id)).Status);
    }

    [LiveSqlServerTheory, InlineData("Organizational"), InlineData("Additional"), InlineData("Technical"), Trait("Category", "LiveConnector")]
    public async Task TemporalSchedulersTakeRegistrationBeforeBusinessRowsAndPublishProgress(string kind)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await using var setup = fixture.CreateContext();
        var (_, sourceId) = await SeedTemporalSchedulerAsync(setup, kind);
        var worker = new ExecutionQueueItem { QueueName = ExecutionQueueNames.IamAccess, JobType = ExecutionQueueTypes.PositionModelApplication,
            EntityType = nameof(Position), EntityId = (await setup.Positions.SingleAsync()).Id, PayloadJson = "{}" };
        setup.Add(worker); await setup.SaveChangesAsync(); await RunAsync(setup, worker);
        var locked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var holder = fixture.CreateContext(); await holder.Database.OpenConnectionAsync();
        await holder.Database.ExecuteSqlRawAsync("SET LOCK_TIMEOUT 1500;");
        await using var scanning = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options)
            .AddInterceptors(new FormalRegistrationObserver(attempted)).Options);
        var maintenance = SataxisEfTransaction.ExecuteAsync(holder, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(holder, ct); locked.TrySetResult();
            await attempted.Task.WaitAsync(TimeSpan.FromSeconds(10));
            if (kind == "Organizational")
            {
                var source = await holder.PersonOrganizationalAssignments.SingleAsync(x => x.Id == sourceId, ct);
                source.ValidFrom = source.ValidFrom.AddMinutes(-1);
            }
            else if (kind == "Additional") (await holder.PersonAdditionalLaborRoleAssignments.SingleAsync(x => x.Id == sourceId, ct)).Notes = "Motivo corregido";
            else (await holder.AccountTechnicalPermissionAssignmentSources.SingleAsync(x => x.Id == sourceId, ct)).Reason = "Motivo corregido";
            await holder.SaveChangesAsync(ct); return true;
        }, isolationLevel: IsolationLevel.Serializable);
        await locked.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var discovery = SataxisEfTransaction.ExecuteAsync(scanning, async ct =>
        {
            await DiscoverTemporalAsync(scanning, kind); await AssertProgressAsync(fixture, worker.Id); return true;
        }, isolationLevel: IsolationLevel.Serializable);
        await Task.WhenAll(maintenance, discovery);
        await using var verify = fixture.CreateContext();
        if (kind == "Organizational")
        {
            var source = await verify.PersonOrganizationalAssignments.SingleAsync(x => x.Id == sourceId);
            Assert.Equal(source.ValidTo!.Value.AddDays(-1).AddMinutes(-1), source.ValidFrom);
        }
        else if (kind == "Additional") Assert.Equal("Motivo corregido", (await verify.PersonAdditionalLaborRoleAssignments.SingleAsync(x => x.Id == sourceId)).Notes);
        else
        {
            var source = await verify.AccountTechnicalPermissionAssignmentSources.SingleAsync(x => x.Id == sourceId);
            Assert.Equal("Motivo corregido", source.Reason); Assert.NotNull(source.ClosedAt);
            Assert.True(await verify.ExecutionQueueItems.AnyAsync(x => x.RequestSource == TechnicalAccessExpirationRegistration.Source));
        }
    }

    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task OrganizationalExpirationIgnoresAnInertPersonCreationDraft(bool pending)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await using var db = fixture.CreateContext();
        var (seed, _) = await SeedTemporalSchedulerAsync(db, "Organizational"); seed.People[0].CreationPending = pending; await db.SaveChangesAsync();
        Assert.Equal(pending ? 0 : 1, await DiscoverTemporalAsync(db, "Organizational"));
        Assert.Equal(pending ? 0 : 1, await db.ExecutionQueueItems.CountAsync());
    }

    [LiveSqlServerTheory, InlineData("Failed", false), InlineData("Cancelled", false), InlineData("Rejected", false), InlineData("Completed", false),
        InlineData("Failed", true), InlineData("Cancelled", true), InlineData("Rejected", true), InlineData("Completed", true), Trait("Category", "LiveConnector")]
    public async Task AdditionalExpirationPreservesTheOriginalReceiptUnlessItsAuthorizedDateChanges(string status, bool changedDate)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await using var db = fixture.CreateContext();
        var (_, sourceId) = await SeedTemporalSchedulerAsync(db, "Additional"); Assert.Equal(1, await DiscoverTemporalAsync(db, "Additional"));
        var original = await db.ExecutionQueueItems.SingleAsync(); original.Status = status; var originalPayload = original.PayloadJson;
        if (changedDate) (await db.PersonAdditionalLaborRoleAssignments.SingleAsync(x => x.Id == sourceId)).ValidTo = DateTimeOffset.UtcNow.AddSeconds(-1);
        await db.SaveChangesAsync();
        Assert.Equal(changedDate ? 1 : 0, await DiscoverTemporalAsync(db, "Additional"));
        Assert.Equal(changedDate ? 2 : 1, await db.ExecutionQueueItems.CountAsync());
        Assert.Equal(status, original.Status); Assert.Equal(originalPayload, original.PayloadJson);
        Assert.Equal(changedDate ? 2 : 1, await db.AccessChangeEntitySnapshots.CountAsync()); Assert.Empty(await db.ApprovalWorkflows.ToArrayAsync());
    }

    [LiveSqlServerTheory, InlineData(ExecutionQueueStatuses.Paused), InlineData(ExecutionQueueStatuses.Failed), Trait("Category", "LiveConnector")]
    public async Task AdditionalExpirationScansPastAFullPageOfExistingReceipts(string status)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await using var db = fixture.CreateContext();
        var seed = await SeedAsync(db); var due = DateTimeOffset.UtcNow.AddMinutes(-2);
        var people = Enumerable.Range(0, 101).Select(i => new Person { EmployeeNumber = "PAGINA-" + i, FirstName = "Persona", LastName = i.ToString() }).ToArray();
        db.AddRange(people); await db.SaveChangesAsync();
        var assignments = people.Select(person => new PersonAdditionalLaborRoleAssignment { PersonId = person.Id, LaborRoleId = seed.Roles[1].Id,
            ValidFrom = due.AddDays(-1), ValidTo = due }).ToArray(); db.AddRange(assignments); await db.SaveChangesAsync();
        foreach (var assignment in assignments.Take(100)) db.Add(new ExecutionQueueItem { QueueName = ExecutionQueueNames.IamAccess,
            JobType = ExecutionQueueTypes.LaborRoleRemoval, EntityType = nameof(PersonAdditionalLaborRoleAssignment), EntityId = assignment.Id,
            OperationType = ExecutionOperationTypes.RemoveRelation, RequestSource = AdditionalLaborRoleRemovalRegistration.ExpirationSource, Status = status,
            PayloadJson = JsonSerializer.Serialize(new { operationVariant = AdditionalLaborRoleRemovalRegistration.ExpirationVariant,
                beforeJson = JsonSerializer.Serialize(AdditionalLaborRoleRemovalRegistration.Snapshot(assignment)) }) });
        await db.SaveChangesAsync(); Assert.Equal(1, await DiscoverTemporalAsync(db, "Additional"));
        var last = assignments[^1]; Assert.Equal(101, await db.ExecutionQueueItems.CountAsync());
        Assert.Single(await db.AccessChangeEntitySnapshots.Where(x => x.EntityId == last.Id).ToArrayAsync());
        Assert.Equal(0, await DiscoverTemporalAsync(db, "Additional")); Assert.Equal(101, await db.ExecutionQueueItems.CountAsync());
    }

    [LiveSqlServerTheory, InlineData("{}"), InlineData("no es json"), InlineData("[]"), InlineData("{\"operationVariant\":4}"),
        InlineData("{\"operationVariant\":\"AdditionalLaborRoleExpiration\",\"beforeJson\":\"{\\\"ValidTo\\\":4}\"}"), Trait("Category", "LiveConnector")]
    public async Task AdditionalExpirationDoesNotReplaceADamagedOriginalReceipt(string payload)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await using var db = fixture.CreateContext();
        await SeedTemporalSchedulerAsync(db, "Additional"); Assert.Equal(1, await DiscoverTemporalAsync(db, "Additional"));
        var original = await db.ExecutionQueueItems.SingleAsync(); original.Status = ExecutionQueueStatuses.Failed; original.PayloadJson = payload;
        await db.SaveChangesAsync();
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => DiscoverTemporalAsync(db, "Additional"));
        Assert.Contains("vencimiento", error.Message); db.ChangeTracker.Clear(); Assert.Single(await db.ExecutionQueueItems.ToArrayAsync());
        Assert.Equal(payload, (await db.ExecutionQueueItems.SingleAsync()).PayloadJson);
    }

    [LiveSqlServerTheory, InlineData(true, false), InlineData(false, false), InlineData(true, true), InlineData(false, true), Trait("Category", "LiveConnector")]
    public async Task TemporalDestinationsSurviveWorkerResultReplacement(bool success, bool onlyBindings)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await using var db = fixture.CreateContext();
        await SeedTemporalSchedulerAsync(db, "Additional"); await DiscoverTemporalAsync(db, "Additional");
        var task = await db.ExecutionQueueItems.SingleAsync(); await RunAsync(db, task);
        var original = System.Text.Json.Nodes.JsonNode.Parse(task.ResultJson)!.AsObject();
        var bindings = original[TemporalAccessDestinationBinding.ResultProperty]!.ToJsonString();
        if (onlyBindings) { original.Remove(PolicyAccessReconciliationCheckpoint.ResultProperty); task.ResultJson = original.ToJsonString(); await db.SaveChangesAsync(); }
        await new ExecutionQueueService(db).CompleteByInternalIdAsync(task.Id, new(success, "{\"resultado\":\"publicado\"}", success ? string.Empty : "Fallo controlado del fixture"));
        db.ChangeTracker.Clear(); var saved = System.Text.Json.Nodes.JsonNode.Parse((await db.ExecutionQueueItems.SingleAsync()).ResultJson)!.AsObject();
        Assert.Equal(bindings, saved[TemporalAccessDestinationBinding.ResultProperty]!.ToJsonString());
        Assert.Equal(!onlyBindings, saved.ContainsKey(PolicyAccessReconciliationCheckpoint.ResultProperty));
    }

    private static async Task<(Seed Seed, long SourceId)> SeedTemporalSchedulerAsync(SataxisDbContext db, string kind)
    {
        var seed = await SeedAsync(db); var due = DateTimeOffset.UtcNow.AddMinutes(-1);
        if (kind == "Organizational")
        {
            var source = new PersonOrganizationalAssignment { PersonId = seed.People[0].Id, OrganizationUnitPositionId = seed.Pairs[0].Id,
                ValidFrom = due.AddDays(-1), ValidTo = due }; db.Add(source); await db.SaveChangesAsync(); return (seed, source.Id);
        }
        if (kind == "Additional")
        {
            var source = new PersonAdditionalLaborRoleAssignment { PersonId = seed.People[0].Id, LaborRoleId = seed.Roles[1].Id,
                ValidFrom = due.AddDays(-1), ValidTo = due }; db.Add(source); await db.SaveChangesAsync(); return (seed, source.Id);
        }
        var account = new Account { Username = "cuenta-temporal", PersonId = seed.People[0].Id, TechnicalPlatformId = (await db.TechnicalPlatforms.SingleAsync()).Id };
        db.Add(account); await db.SaveChangesAsync(); var state = new TechnicalAccessAssignmentStateService(db);
        await state.RecordVerifiedPermissionStateAsync(account.Id, null, seed.Permissions[1].Id, true, null, "Observación del fixture");
        await state.SynchronizePermissionJustificationsAsync(account.Id, null, seed.Permissions[1].Id,
            [TechnicalAccessAssignmentSourceContext.Justification(TechnicalAccessAssignmentSourceTypes.Certification, "vencimiento-fixture", "Fuente temporal", validUntil: due.AddDays(1))], "Fixture");
        await db.SaveChangesAsync();
        var technicalSource = await db.AccountTechnicalPermissionAssignmentSources.SingleAsync(x => x.SourceReference == "vencimiento-fixture");
        technicalSource.ValidUntil = due; technicalSource.ValidFrom = due.AddDays(-1); technicalSource.CreatedAt = due.AddDays(-1);
        await db.SaveChangesAsync(); return (seed, technicalSource.Id);
    }

    private static Task<int> DiscoverTemporalAsync(SataxisDbContext db, string kind) => kind switch
    {
        "Organizational" => new PersonOrganizationalAssignmentExpirationService(db).DiscoverDueAsync(DateTimeOffset.UtcNow),
        "Additional" => new PersonAdditionalLaborRoleExpirationService(db).DiscoverDueAsync(DateTimeOffset.UtcNow),
        _ => new AccountTechnicalPermissionAssignmentExpirationService(db, new ApplicationConnectorAccountRecipientAccessService(db,
            new EffectiveAccessCalculationService(db), new AccessGovernancePolicyService(db), PartialUpdateSqlFixture.Audit(db), new ExecutionQueueService(db)))
            .DiscoverDueAsync(DateTimeOffset.UtcNow)
    };
}
