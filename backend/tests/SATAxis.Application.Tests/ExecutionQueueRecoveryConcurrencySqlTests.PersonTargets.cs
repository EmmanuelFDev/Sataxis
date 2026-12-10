using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class ExecutionQueueRecoveryConcurrencySqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task TwoSqlSessionsHoldIndependentPersonDestinationsUntilBothWritersArrive()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        await SeedPersonWritersAsync(db);

        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var count = 0;
        async Task Writer(string name)
        {
            await using var session = fixture.CreateContext();
            await session.Database.OpenConnectionAsync();
            var queue = new ExecutionQueueService(session);
            var claim = await queue.ClaimNextAsync(name, TimeSpan.FromMinutes(5));
            Assert.NotNull(claim);
            if (Interlocked.Increment(ref count) == 2) entered.TrySetResult();
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(2, await session.ExecutionQueueItems.CountAsync(x => x.Status == ExecutionQueueStatuses.Running));
        }
        var first = Writer("worker-A");
        while (Volatile.Read(ref count) == 0 && !first.IsCompleted) await Task.Delay(10);
        await Task.WhenAll(first, Writer("worker-B"));
    }

    [LiveSqlServerTheory, Trait("Category", "LiveSqlServer")]
    [InlineData("current", true, "001:PRUEBA", true)]
    [InlineData("old-scope", true, "001:PRUEBA", true)]
    [InlineData("old-scope", true, "002:PRUEBA", false)]
    [InlineData("current", false, "001:PRUEBA", false)]
    [InlineData("old-task", true, "001:PRUEBA", true)]
    [InlineData("uncertain", true, "001:PRUEBA", true)]
    [InlineData("uncertain", true, "002:PRUEBA", false)]
    public async Task PersonWritersRespectPhysicalAliasesAcrossRevisionsAndOldReservations(string writer, bool sap, string identity, bool wait)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        await SeedPersonWritersAsync(db, sap, identity);
        var queue = new ExecutionQueueService(db);
        var first = await queue.ClaimNextAsync("worker-A", TimeSpan.FromMinutes(5));
        Assert.NotNull(first);
        db.ChangeTracker.Clear();
        var held = await db.ExecutionQueueItems.SingleAsync(x => x.Id == first.Id);
        if (sap)
        {
            Assert.Contains("sap-client-user:", held.ResourceKeysJson);
            Assert.DoesNotContain("001:PRUEBA", held.ResourceKeysJson);
        }
        if (writer == "old-scope")
        {
            var keys = JsonSerializer.Deserialize<JsonElement[]>(held.ResourceKeysJson)!;
            held.ResourceKeysJson = JsonSerializer.Serialize(keys.Where(x =>
                !x.GetProperty("key").GetString()!.StartsWith("sap-client-user:", StringComparison.Ordinal)));
            Assert.Contains("external-identity:", held.ResourceKeysJson);
        }
        if (writer is "old-task" or "uncertain")
        {
            // El ejecutor antiguo conservaba Cuenta y Conector en la tarea y sólo su Id en el payload.
            var account = await db.Accounts.SingleAsync(x => x.PersonId == held.EntityId);
            var task = new AccessRemediationTask
            {
                TaskNumber = "ANTERIOR", RemediationType = "GovernedRoleRevoke", RecommendedAction = "Revoke",
                AccountId = account.Id, ConnectorId = await db.Connectors.Select(x => x.Id).SingleAsync(),
                IsDryRunOnly = false, IsAutomatic = true, Justification = "Revisión anterior",
                Status = writer == "uncertain" ? AccessRemediationStatuses.Failed : AccessRemediationStatuses.Running
            };
            db.Add(task);
            await db.SaveChangesAsync();
            held.JobType = ExecutionQueueTypes.AccessRemediationExecution;
            held.EntityType = "";
            held.EntityId = null;
            held.PayloadJson = JsonSerializer.Serialize(new { remediationTaskId = task.Id });
            held.ResourceKeysJson = "[]";
            if (writer == "uncertain")
            {
                held.Status = ExecutionQueueStatuses.Failed;
                held.ResultJson = """{"externalMutationStarted":true}""";
                held.LockedUntil = null;
                held.LockedByWorkerName = "";
            }
        }
        await db.SaveChangesAsync();
        await using var other = fixture.CreateContext();
        var service = new ExecutionQueueService(other);
        var next = await service.ClaimNextAsync("worker-B", TimeSpan.FromMinutes(5));
        var second = await db.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.Id != first.Id);
        Assert.Equal(held.ResourceKeysJson,
            (await db.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.Id == first.Id)).ResourceKeysJson);
        if (!wait)
        {
            Assert.Equal(second.Id, next?.Id);
            Assert.Equal(1, second.Attempts);
            return;
        }
        Assert.Null(next);
        Assert.Equal(first.Id, second.WaitingForExecutionQueueItemId);
        Assert.Equal(0, second.Attempts);
        Assert.Contains("identidad", second.WaitingForResource);
        Assert.DoesNotContain("PRUEBA", second.WaitingForResource);
        if (writer == "uncertain")
            await db.AccessRemediationTasks.ExecuteUpdateAsync(x => x.SetProperty(t => t.Status, AccessRemediationStatuses.Verified));
        else
            await db.ExecutionQueueItems.Where(x => x.Id == first.Id)
                .ExecuteUpdateAsync(x => x.SetProperty(t => t.Status, ExecutionQueueStatuses.Completed));
        Assert.Equal(second.Id, (await service.ClaimNextAsync("worker-B", TimeSpan.FromMinutes(5)))?.Id);
    }

    [LiveSqlServerTheory, Trait("Category", "LiveSqlServer")]
    [InlineData("SID", true)]
    [InlineData("SID", false)]
    [InlineData("SqlDatabasePrincipal", true)]
    [InlineData("SqlDatabasePrincipal", false)]
    [InlineData("SqlTableKey", true)]
    [InlineData("SqlTableKey", false)]
    public async Task RevisionsCollideOnlyWithProofOfTheSameExternalObject(string kind, bool same)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        await SeedPersonWritersAsync(db, secondIdentity: "001:PRUEBA");
        var links = await db.AccountTechnicalConnections.OrderBy(x => x.Id).ToArrayAsync();
        var ad = kind == "SID";
        if (ad) (await db.TechnicalConnections.SingleAsync()).Type = TechnicalConnectionTypes.ActiveDirectoryLdap;
        foreach (var link in links)
        {
            var original = same || link.Id == links[0].Id;
            link.ExternalAccountIdType = kind;
            link.ResolutionEvidenceJson = ad
                ? JsonSerializer.Serialize(new { objectGuid = original ? "abcdef10-1122-4344-8555-666666666666" : "00000001-1122-4344-8555-666666666666" })
                : JsonSerializer.Serialize(new { continuity = new { repositoryIdentity = "laboratorio", sourceIdentity = original ? "original" : "otro" } });
        }
        await db.SaveChangesAsync();
        var first = await new ExecutionQueueService(db).ClaimNextAsync("worker-A", TimeSpan.FromMinutes(5));
        Assert.NotNull(first);
        await using var peer = fixture.CreateContext();
        var held = (await peer.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.Id == first.Id)).ResourceKeysJson;
        Assert.Contains("verified-object:", held);
        Assert.DoesNotContain("laboratorio", held);
        Assert.DoesNotContain("PRUEBA", held);
        var second = await new ExecutionQueueService(peer).ClaimNextAsync("worker-B", TimeSpan.FromMinutes(5));
        Assert.Equal(same, second is null);
        var other = await peer.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.Id != first.Id);
        Assert.Equal(same ? 0 : 1, other.Attempts);
        if (same) Assert.Equal(first.Id, other.WaitingForExecutionQueueItemId);
    }

    [LiveSqlServerTheory, Trait("Category", "LiveSqlServer")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OnlyAnExplicitAccountSelectionExcludesAnUnrelatedUnresolvedLink(bool limited)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        await SeedPersonWritersAsync(db, limitAccounts: limited);
        var account = await db.Accounts.OrderBy(x => x.Id).FirstAsync();
        var unused = new Account { PersonId = account.PersonId, TechnicalPlatformId = account.TechnicalPlatformId, Username = "sin-resolver" };
        db.Add(unused);
        await db.SaveChangesAsync();
        var first = await new ExecutionQueueService(db).ClaimNextAsync("worker-A", TimeSpan.FromMinutes(5));
        Assert.NotNull(first);
        await using var peer = fixture.CreateContext();
        var claimed = await new ExecutionQueueService(peer).ClaimNextAsync("worker-B", TimeSpan.FromMinutes(5));
        Assert.Equal(limited, claimed is not null);
        if (limited)
        {
            var keys = await peer.ExecutionQueueItems.Select(x => x.ResourceKeysJson).ToArrayAsync();
            Assert.All(keys, json => Assert.DoesNotContain($"account:{unused.Id}\"", json));
        }
    }

    private static async Task SeedPersonWritersAsync(SataxisDbContext db, bool sap = false, string? secondIdentity = null, bool limitAccounts = false)
    {
        var aliases = secondIdentity is not null;
        var platform = new TechnicalPlatform { Code = "P195", Name = "Plataforma aislada" };
        db.AddRange(platform, Parameter("ExecutionQueueSettingsSchemaVersion", "1"),
            Parameter("ExecutionQueue.InitialConfigurationCompleted", "true"),
            Parameter("ExecutionQueueEnabledQueues", "iam-access"), Parameter("ExecutionQueuePaused", "false"),
            Parameter("ExecutionQueueWorkerThreads", "2"), Parameter("ExecutionQueuePollingSeconds", "1"),
            Parameter("ExecutionQueueLockMinutes", "10"));
        await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = "P195", Name = "Conexión de prueba",
            Type = sap ? TechnicalConnectionTypes.SapRoles : TechnicalConnectionTypes.SqlServer, TechnicalPlatformId = platform.Id };
        db.Add(connection);
        await db.SaveChangesAsync();
        var connector = new Connector { Code = "P195", Name = "Conector de prueba", TechnicalConnectionId = connection.Id };
        db.Add(connector);
        var service = new ExecutionQueueService(db);
        foreach (var key in new[] { "A", "B" })
        {
            var person = new Person { EmployeeNumber = key, FirstName = "Persona", LastName = key, Email = $"{key}@example.invalid" };
            db.Add(person);
            await db.SaveChangesAsync();
            var account = new Account { PersonId = person.Id, TechnicalPlatformId = platform.Id, Username = key };
            db.Add(account);
            await db.SaveChangesAsync();
            db.Add(new AccountTechnicalConnection { AccountId = account.Id, TechnicalConnectionId = connection.Id, ConnectorId = connector.Id,
                ExternalAccountId = !aliases ? key : key == "A" ? "001:PRUEBA" : secondIdentity,
                ExternalAccountIdType = sap ? "SapClientUserName" : "SqlDatabasePrincipal", ObservedAccountName = key,
                ExternalScope = aliases ? "revision-" + key : "P195", ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified });
            await db.SaveChangesAsync();
            var request = new AccessModelPersonReconciliationRequest(person.Id, "Reconcile", null, true, false, "", key,
                ReconciliationScope: new PolicyAccessReconciliationScope([], [], [5], AccountIds: limitAccounts ? [account.Id] : null));
            await service.EnqueueAsync(new EnqueueExecutionRequest(JobType: ExecutionQueueTypes.AccessModelPersonReconciliation,
                QueueName: ExecutionQueueNames.IamAccess, PayloadJson: JsonSerializer.Serialize(request), EntityType: nameof(Person),
                InternalEntityId: person.Id, Resources: [new($"person-access:{person.Id:D20}", "Persona")]));
        }
    }
}
