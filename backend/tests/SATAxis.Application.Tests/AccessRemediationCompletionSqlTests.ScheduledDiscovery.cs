using System.Data;
using System.Data.Common;
using System.Diagnostics;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;
using Xunit.Abstractions;

namespace SATAxis.Application.Tests;

public sealed partial class AccessRemediationCompletionSqlTests
{
    private readonly ITestOutputHelper _scheduledOutput;
    public AccessRemediationCompletionSqlTests(ITestOutputHelper scheduledOutput) => _scheduledOutput = scheduledOutput;

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AgileSquadExpirationRefreshesLatePeopleBeforeFirstClaimAndDispatchesFrozenScope()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var end = DateTimeOffset.UtcNow.AddMinutes(-1);
        var tribe = new AgileTribe { Code = "TR-VIG", Name = "Tribe de vigencia" };
        var roles = Enumerable.Range(1, 3).Select(i => new AgileRole { Code = $"R{i}", Name = $"Rol {i}" }).ToArray();
        var people = Enumerable.Range(1, 10).Select(i => new Person
        {
            EmployeeNumber = $"VIG-{i}", FirstName = $"Persona {i}", LastName = "Vigencia"
        }).ToArray();
        db.AddRange(people);
        db.AddRange(roles);
        db.Add(tribe);
        await db.SaveChangesAsync();
        var squad = new AgileSquad { Code = "SQ-VIG", Name = "Squad de vigencia", TribeId = tribe.Id, EndDate = end };
        db.Add(squad);
        var permissions = await TemporalAssignmentSqlCatalog.AddPermissionsAsync(db, 4);
        var platformId = await db.TechnicalPlatforms.Select(x => x.Id).SingleAsync();
        var accounts = people.Select((person, i) => new Account
        {
            PersonId = person.Id, TechnicalPlatformId = platformId, Username = $"vigencia-{i}"
        }).ToArray();
        var configurations = roles.Select(role => new AgileStructureRoleConfiguration
        {
            StructureType = "Squad", SquadId = squad.Id, AgileRoleId = role.Id
        }).ToArray();
        db.AddRange(accounts);
        db.AddRange(configurations);
        await db.SaveChangesAsync();
        db.AddRange(configurations.Select((configuration, i) => new AgileStructureRoleTechnicalPermission
        {
            AgileStructureRoleConfigurationId = configuration.Id, TechnicalPermissionId = permissions[i == 2 ? 3 : i].Id
        }));
        // La fecha de prueba ya pasó. Las fechas de registro simulan los cambios confirmados antes del límite.
        var beforeEnd = end.AddHours(-1);
        await db.AgileStructureRoleConfigurations.ExecuteUpdateAsync(set => set.SetProperty(x => x.CreatedAt, beforeEnd));
        await db.AgileStructureRoleConfigurations.Where(x => x.Id == configurations[2].Id)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.UpdatedAt, end.AddTicks(1)));

        PersonAgileRoleAssignment Assignment(int person, int role) => new()
        {
            PersonId = people[person].Id, AgileRoleId = roles[role].Id, StructureType = "Squad",
            SquadId = squad.Id, Status = "Activo", AssignmentMode = "Permanente"
        };
        var toCancel = Assignment(1, 0);
        db.AddRange(Assignment(0, 0), toCancel);
        await db.SaveChangesAsync();
        await db.PersonAgileRoleAssignments.ExecuteUpdateAsync(set => set.SetProperty(x => x.CreatedAt, beforeEnd));
        await db.Entry(toCancel).ReloadAsync();
        var discovery = new AgileExpirationService(db);
        Assert.Equal(1, await discovery.DiscoverDueAsync(beforeEnd));
        var scheduled = await ReadAgileScheduleAsync(db, nameof(AgileSquad), grant: false);
        var originalScope = JsonSerializer.Serialize(PolicyAccessReconciliationCheckpoint.Read(scheduled.ResultJson)!.PersonScopes[people[0].Id]);

        toCancel.Status = "Cancelado";
        var addedDuringNotice = Assignment(2, 1);
        db.Add(addedDuringNotice);
        await db.SaveChangesAsync();
        await db.PersonAgileRoleAssignments.Where(x => x.Id == addedDuringNotice.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.CreatedAt, beforeEnd));
        Assert.Equal(1, await discovery.DiscoverDueAsync(beforeEnd));
        Assert.Equal(0, await discovery.DiscoverDueAsync(beforeEnd));
        var refreshed = PolicyAccessReconciliationCheckpoint.Read(scheduled.ResultJson)!;
        Assert.Equal(new[] { people[0].Id, people[2].Id }.Order(), refreshed.PersonScopes.Keys.Order());
        Assert.Equal(originalScope, JsonSerializer.Serialize(refreshed.PersonScopes[people[0].Id]));
        using var refreshedResult = JsonDocument.Parse(scheduled.ResultJson);
        var bindings = refreshedResult.RootElement.GetProperty(TemporalAccessDestinationBinding.ResultProperty)
            .Deserialize<TemporalAccessDestinationBinding[]>()!;
        Assert.Equal(permissions.Take(2).Select(x => x.Id).Order(), bindings.Select(x => x.PermissionId!.Value).Order());

        await using var workerDb = fixture.CreateContext();
        var queue = new ExecutionQueueService(workerDb);
        squad.EndDate = end.AddHours(1);
        var otherSquad = new AgileSquad { Code = "SQ-OTRO", Name = "Otro Squad", TribeId = tribe.Id, EndDate = end };
        db.Add(otherSquad);
        await db.SaveChangesAsync();
        var incomplete = new ExecutionQueueItem
        {
            EntityType = scheduled.EntityType, EntityId = otherSquad.Id, QueueName = ExecutionQueueNames.IamAccess,
            JobType = ExecutionQueueTypes.AccessModelReconciliation, OperationType = ExecutionOperationTypes.Expire,
            RequestSource = "SATAxis.AgileExpiration", Status = ExecutionQueueStatuses.Scheduled,
            AvailableAt = end, PriorityWeight = 1,
            PayloadJson = JsonSerializer.Serialize(new { sourceType = nameof(AgileSquad), expirationAt = end }),
            ResultJson = new PolicyAccessReconciliationCheckpoint(scheduled.EntityType, otherSquad.Id,
                refreshed.PersonScopes).Write("{}")
        };
        var incompleteResult = incomplete.ResultJson;
        db.Add(incomplete);
        await db.SaveChangesAsync();
        Assert.Null(await queue.ClaimNextAsync("worker-prueba", TimeSpan.FromMinutes(5)));
        var failed = await workerDb.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.Id == incomplete.Id);
        Assert.Equal(ExecutionQueueStatuses.Failed, failed.Status);
        Assert.Equal(incompleteResult, failed.ResultJson);
        workerDb.ChangeTracker.Clear();

        // La última alta ocurre entre el barrido del calendario y la toma del trabajo.
        squad.EndDate = end;
        var noOverlap = Assignment(5, 1);
        noOverlap.StartDate = end;
        var alreadyExpired = Assignment(6, 1);
        alreadyExpired.EndDate = end.AddTicks(-1);
        var late = Assignment(3, 1);
        var declaredAfterEnd = Assignment(7, 1);
        var changedAfterEnd = Assignment(8, 2);
        var appliedAfterEnd = Assignment(9, 1);
        db.AddRange(late, noOverlap, alreadyExpired, declaredAfterEnd, changedAfterEnd, appliedAfterEnd);
        db.Add(new AgileStructureRoleTechnicalPermission
        {
            AgileStructureRoleConfigurationId = configurations[1].Id, TechnicalPermissionId = permissions[2].Id
        });
        await db.SaveChangesAsync();
        var lateApplication = new ExecutionQueueItem
        {
            QueueName = ExecutionQueueNames.IamAccess, JobType = ExecutionQueueTypes.PersonAgileRoleAssignmentApplication,
            OperationType = ExecutionOperationTypes.AssignRelation, Status = ExecutionQueueStatuses.Completed,
            EntityType = nameof(PersonAgileRoleAssignment), EntityId = appliedAfterEnd.Id
        };
        db.Add(lateApplication);
        await db.SaveChangesAsync();
        appliedAfterEnd.ExecutionQueueItemId = lateApplication.Id;
        db.Add(new AccessChangeEntitySnapshot
        {
            ExecutionQueueItemId = lateApplication.Id, EntityType = nameof(PersonAgileRoleAssignment),
            EntityId = appliedAfterEnd.Id, AppliedAt = end.AddTicks(1)
        });
        await db.SaveChangesAsync();
        var registeredBeforeEnd = new[] { late.Id, noOverlap.Id, alreadyExpired.Id, changedAfterEnd.Id, appliedAfterEnd.Id };
        await db.PersonAgileRoleAssignments.Where(x => registeredBeforeEnd.Contains(x.Id))
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.CreatedAt, beforeEnd));
        var claimed = await queue.ClaimNextAsync("worker-prueba", TimeSpan.FromMinutes(5));
        Assert.NotNull(claimed);
        Assert.Equal(scheduled.Id, claimed.Id);
        Assert.Equal(1, claimed.Attempts);
        var frozen = PolicyAccessReconciliationCheckpoint.Read(claimed.ResultJson)!;
        var expectedIds = new[] { people[0].Id, people[2].Id, people[3].Id }.Order().ToArray();
        Assert.Equal(expectedIds, frozen.PersonScopes.Keys.Order());
        using var payload = JsonDocument.Parse(claimed.PayloadJson);
        Assert.Equal(expectedIds, payload.RootElement.GetProperty("personIds").Deserialize<long[]>());

        db.Add(Assignment(4, 1));
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        await discovery.DiscoverDueAsync(DateTimeOffset.UtcNow);
        Assert.Equal(claimed.ResultJson, (await db.ExecutionQueueItems.SingleAsync(x => x.Id == scheduled.Id)).ResultJson);

        var impact = new AccessImpactService(workerDb, PartialUpdateSqlFixture.Audit(workerDb),
            new EffectiveAccessCalculationService(workerDb), null!);
        var handler = new AccessImpactQueueJobHandler(impact, null!, null!, null!, null!, null!, null!, executionQueue: queue);
        await handler.HandleAsync(new(claimed, QueuePayload.Parse(claimed.PayloadJson), new SapSqlRuntime(fixture, claimed.Id)), default);
        var children = await db.ExecutionQueueItems.AsNoTracking().Where(x => x.ParentExecutionQueueItemId == claimed.Id).ToArrayAsync();
        Assert.Equal(expectedIds, children.Select(x => x.EntityId!.Value).Order());
        foreach (var child in children)
        {
            var index = Array.FindIndex(people, person => person.Id == child.EntityId);
            var request = JsonSerializer.Deserialize<AccessModelPersonReconciliationRequest>(child.PayloadJson)!;
            var scope = request.ReconciliationScope!;
            Assert.Equal(new[] { accounts[index].Id }, scope.AccountIds);
            var expectedPermissions = index == 0 ? [permissions[0].Id] : new[] { permissions[1].Id, permissions[2].Id };
            Assert.Equal(expectedPermissions.Order(), scope.RemovedTechnicalPermissionIds!.Order());
            Assert.Empty(scope.GrantTechnicalPermissionIds!);
        }
    }

    public static IEnumerable<object[]> AgileScheduledSources()
    {
        foreach (var type in new[] { "AgileTribe", "AgileSquad", "AgileRole", "AgileStructureRoleConfiguration", "PersonAgileRoleAssignment" })
            foreach (var grant in new[] { false, true }) yield return [type, grant];
    }

    public static IEnumerable<object[]> AgileScheduledReceipts()
    {
        foreach (var source in AgileScheduledSources())
            foreach (var status in new[] { "Cancelled", "Rejected", "Failed", "Completed", "Retry", "Paused" })
                yield return [source[0], source[1], status];
    }

    [LiveSqlServerTheory, MemberData(nameof(AgileScheduledReceipts)), Trait("Category", "LiveConnector")]
    public async Task AgileDiscoveryKeepsTheOriginalTerminalOrAttemptedReceipt(string sourceType, bool grant, string status)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, false, reserveQueue: false); await using var db = fixture.CreateContext();
        var (_, cause) = await TemporalRootAsync(db, seed, sourceType, grant);
        cause.Status = ExecutionQueueStatuses.Completed; await db.SaveChangesAsync();
        var service = new AgileExpirationService(db);
        Assert.Equal(1, await service.DiscoverDueAsync(DateTimeOffset.UtcNow));
        var receipt = await ReadAgileScheduleAsync(db, sourceType, grant);
        receipt.Status = status; receipt.Attempts = 1; receipt.ErrorMessage = status == "Failed" ? "Fallo conservado" : "";
        await db.SaveChangesAsync();
        var payload = receipt.PayloadJson; var result = receipt.ResultJson; var version = receipt.RowVersion.ToArray();
        await RenameAgileScheduledSourceAsync(db, sourceType, cause.EntityId!.Value);
        Assert.Equal(0, await service.DiscoverDueAsync(DateTimeOffset.UtcNow));
        db.ChangeTracker.Clear(); var retained = await ReadAgileScheduleAsync(db, sourceType, grant);
        Assert.Equal(receipt.Id, retained.Id); Assert.Equal(status, retained.Status); Assert.Equal(1, retained.Attempts);
        Assert.Equal(payload, retained.PayloadJson); Assert.Equal(result, retained.ResultJson); Assert.Equal(version, retained.RowVersion);
        Assert.Empty(await db.ApprovalWorkflows.ToArrayAsync());
    }

    [LiveSqlServerTheory, MemberData(nameof(AgileScheduledSources)), Trait("Category", "LiveConnector")]
    public async Task AgileChangedDateCreatesItsOwnReceiptWithoutRewritingTheFailedDate(string sourceType, bool grant)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, false, reserveQueue: false); await using var db = fixture.CreateContext();
        var (_, cause) = await TemporalRootAsync(db, seed, sourceType, grant);
        cause.Status = ExecutionQueueStatuses.Completed; await db.SaveChangesAsync();
        var service = new AgileExpirationService(db); await service.DiscoverDueAsync(DateTimeOffset.UtcNow);
        var first = await ReadAgileScheduleAsync(db, sourceType, grant); first.Status = ExecutionQueueStatuses.Failed; first.Attempts = 1;
        await db.SaveChangesAsync(); var originalPayload = first.PayloadJson; var originalScope = first.ResultJson;
        var nextDate = cause.AvailableAt.AddMinutes(-2);
        await ChangeAgileScheduledDateAsync(db, sourceType, cause.EntityId!.Value, grant, nextDate);
        Assert.Equal(1, await service.DiscoverDueAsync(DateTimeOffset.UtcNow));
        var rows = await db.ExecutionQueueItems.AsNoTracking().Where(x => x.EntityType.StartsWith(SchedulePrefix(sourceType, grant))).OrderBy(x => x.Id).ToArrayAsync();
        Assert.Equal(2, rows.Length); Assert.Equal(first.Id, rows[0].Id); Assert.Equal(originalPayload, rows[0].PayloadJson);
        Assert.Equal(originalScope, rows[0].ResultJson); Assert.Equal(ExecutionQueueStatuses.Failed, rows[0].Status);
        Assert.EndsWith(nextDate.UtcTicks.ToString(), rows[1].EntityType);
        Assert.Equal(0, await service.DiscoverDueAsync(DateTimeOffset.UtcNow));
    }

    public static IEnumerable<object[]> ConcurrentAgileScheduledSources()
    {
        foreach (var source in AgileScheduledSources()) yield return [source[0], (bool)source[1] ? "Start" : "End"];
        foreach (var type in AgileScheduledSources().Where(x => (bool)x[1]).Select(x => (string)x[0])) yield return [type, "FutureStart"];
    }

    [LiveSqlServerTheory, MemberData(nameof(ConcurrentAgileScheduledSources)), Trait("Category", "LiveConnector")]
    public async Task ConcurrentAgileDiscoveryReadsTheConfirmedSourceAndRegistersOnlyOnce(string sourceType, string phase)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, false, reserveQueue: false); long sourceId;
        await using (var setup = fixture.CreateContext())
        {
            var (_, cause) = await TemporalRootAsync(setup, seed, sourceType, phase != "End");
            sourceId = cause.EntityId!.Value; cause.Status = ExecutionQueueStatuses.Completed; await setup.SaveChangesAsync();
            if (phase == "FutureStart") await ChangeAgileScheduledDateAsync(setup, sourceType, sourceId, true, DateTimeOffset.UtcNow.AddHours(1));
        }
        var firstGate = new ScheduledRegistrationObserver(); var secondGate = new ScheduledRegistrationObserver();
        await using var first = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options).AddInterceptors(firstGate).Options);
        await using var second = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options).AddInterceptors(secondGate).Options);
        await using var holder = fixture.CreateContext(); await holder.Database.OpenConnectionAsync();
        await holder.Database.ExecuteSqlRawAsync("SET LOCK_TIMEOUT 1500;");
        Task<int>? firstRun = null; Task<int>? secondRun = null;
        await SataxisEfTransaction.ExecuteAsync(holder, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(holder, ct);
            firstRun = new AgileExpirationService(first).DiscoverDueAsync(DateTimeOffset.UtcNow);
            secondRun = new AgileExpirationService(second).DiscoverDueAsync(DateTimeOffset.UtcNow);
            await Task.WhenAll(firstGate.Attempted.Task, secondGate.Attempted.Task).WaitAsync(TimeSpan.FromSeconds(10));
            await RenameAgileScheduledSourceAsync(holder, sourceType, sourceId);
            Assert.False(firstRun.IsCompleted); Assert.False(secondRun.IsCompleted); return true;
        }, isolationLevel: IsolationLevel.Serializable);
        Assert.Equal(1, (await Task.WhenAll(firstRun!, secondRun!)).Sum());
        await using var verify = fixture.CreateContext();
        var prefix = phase == "FutureStart" ? $"AgileStartAuthorization:{sourceType}:" : SchedulePrefix(sourceType, phase == "Start");
        var receipt = Assert.Single(await verify.ExecutionQueueItems.Where(x => x.EntityType.StartsWith(prefix)).ToArrayAsync());
        if (phase != "FutureStart") Assert.Contains("Nombre confirmado", receipt.PayloadJson);
        Assert.Empty(await verify.ApprovalWorkflows.ToArrayAsync());
    }

    [LiveSqlServerTheory, MemberData(nameof(AgileScheduledSources)), Trait("Category", "LiveConnector")]
    public async Task AgileDiscoveryPublishesWorkerProgressWithItsBusinessTransactionStillOpen(string sourceType, bool grant)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, false); await using var db = fixture.CreateContext();
        var (_, cause) = await TemporalRootAsync(db, seed, sourceType, grant);
        cause.Status = ExecutionQueueStatuses.Completed; await db.SaveChangesAsync(); var elapsed = Stopwatch.StartNew();
        await SataxisEfTransaction.ExecuteAsync(db, async ct =>
        {
            Assert.Equal(1, await new AgileExpirationService(db).DiscoverDueAsync(DateTimeOffset.UtcNow, ct));
            await using var progressDb = fixture.CreateContext(); progressDb.Database.SetCommandTimeout(5);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            var queue = new ExecutionQueueService(progressDb);
            await queue.HeartbeatByInternalIdAsync(seed.QueueId, "worker-prueba", TimeSpan.FromMinutes(5), timeout.Token);
            Assert.NotNull(await queue.UpdateOwnedProgressByInternalIdAsync(seed.QueueId, "worker-prueba", TimeSpan.FromMinutes(5),
                new(43, 0, 1, "Descubrimiento Agile todavía sin commit", "calendario"), timeout.Token)); return true;
        }, isolationLevel: IsolationLevel.Serializable);
        _scheduledOutput.WriteLine($"Descubrimiento {sourceType}, inicio={grant}, con heartbeat/progreso antes del commit: {elapsed.ElapsedMilliseconds} ms.");
    }

    private static string SchedulePrefix(string sourceType, bool grant) => $"Agile{(grant ? "Activation" : "Expiration")}:{sourceType}:";

    private static Task<ExecutionQueueItem> ReadAgileScheduleAsync(SataxisDbContext db, string sourceType, bool grant) =>
        db.ExecutionQueueItems.SingleAsync(x => x.EntityType.StartsWith(SchedulePrefix(sourceType, grant)));

    private static async Task RenameAgileScheduledSourceAsync(SataxisDbContext db, string type, long id)
    {
        switch (type)
        {
            case "AgileTribe": (await db.AgileTribes.SingleAsync(x => x.Id == id)).Name = "Nombre confirmado"; break;
            case "AgileSquad": (await db.AgileSquads.SingleAsync(x => x.Id == id)).Name = "Nombre confirmado"; break;
            case "AgileRole": (await db.AgileRoles.SingleAsync(x => x.Id == id)).Name = "Nombre confirmado"; break;
            case "AgileStructureRoleConfiguration": (await db.AgileRoles.SingleAsync()).Name = "Nombre confirmado"; break;
            case "PersonAgileRoleAssignment": (await db.PersonAgileRoleAssignments.SingleAsync(x => x.Id == id)).PersonDisplayName = "Nombre confirmado"; break;
            default: throw new InvalidOperationException("Fuente de calendario desconocida.");
        }
        await db.SaveChangesAsync();
    }

    private static async Task ChangeAgileScheduledDateAsync(SataxisDbContext db, string type, long id, bool grant, DateTimeOffset date)
    {
        switch (type)
        {
            case "AgileTribe":
                var tribe = await db.AgileTribes.SingleAsync(x => x.Id == id); if (grant) tribe.StartDate = date; else tribe.EndDate = date; break;
            case "AgileSquad":
                var squad = await db.AgileSquads.SingleAsync(x => x.Id == id); if (grant) squad.StartDate = date; else squad.EndDate = date; break;
            case "AgileRole":
                var role = await db.AgileRoles.SingleAsync(x => x.Id == id); if (grant) role.ValidFrom = date; else role.ValidTo = date; break;
            case "AgileStructureRoleConfiguration":
                var config = await db.AgileStructureRoleConfigurations.SingleAsync(x => x.Id == id); if (grant) config.ValidFrom = date; else config.ValidTo = date; break;
            case "PersonAgileRoleAssignment":
                var assignment = await db.PersonAgileRoleAssignments.SingleAsync(x => x.Id == id); if (grant) assignment.StartDate = date; else assignment.EndDate = date; break;
            default: throw new InvalidOperationException("Fuente de calendario desconocida.");
        }
        await db.SaveChangesAsync();
    }

    private sealed class ScheduledRegistrationObserver : DbCommandInterceptor
    {
        internal TaskCompletionSource Attempted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("sp_getapplock", StringComparison.OrdinalIgnoreCase)) Attempted.TrySetResult();
            return ValueTask.FromResult(result);
        }
    }
}
