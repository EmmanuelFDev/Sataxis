using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class RecipientNeedClosureSqlTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LastSharedConnectionRevokeClosesEveryEligibleApplicationWithoutSynchronization(bool role)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var first = await SeedAsync(db, role);
        var second = await AddSharedConnectionRecipientAsync(db, first);
        var third = await AddSharedConnectionRecipientAsync(db, first);
        var unrelated = await SeedAsync(db, role);
        var seeds = new[] { first, second, third };
        var jobs = new List<ExecutionQueueItem>();
        foreach (var seed in seeds)
        {
            (await db.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId)).Status = AccessRemediationStatuses.PendingExecution;
            jobs.Add(await RegisterClosureBlockerAsync(db, seed, remediation: true));
        }
        await db.SaveChangesAsync();
        var queue = ClosureQueue(db);
        for (var index = 0; index < seeds.Length; index++)
        {
            var task = await db.AccessRemediationTasks.SingleAsync(x => x.Id == seeds[index].TaskId);
            task.Status = AccessRemediationStatuses.Verified; task.VerifiedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
            await Service(db).CompleteRetirementByInternalIdAsync(task.Id);
            await queue.CompleteByInternalIdAsync(jobs[index].Id, new(true, "{}"));
            db.ChangeTracker.Clear();
            Assert.Equal(index == seeds.Length - 1 ? 3 : 0,
                await db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters()
                    .CountAsync(x => seeds.Select(seed => seed.RecipientId).Contains(x.Id) && x.IsDeleted));
        }
        Assert.False(await db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters()
            .Where(x => x.Id == unrelated.RecipientId).Select(x => x.IsDeleted).SingleAsync());
        Assert.Equal(3, await db.AuditLogs.CountAsync());
        await queue.CompleteByInternalIdAsync(jobs[^1].Id, new(true, "{}"));
        Assert.Equal(3, await db.AuditLogs.CountAsync());
    }

    [Theory]
    [InlineData("Completed", true)]
    [InlineData("Cancelled", true)]
    [InlineData("Paused", false)]
    [InlineData("Failed", false)]
    [InlineData("Retry", false)]
    public async Task ReleasingAnotherConnectionJobRechecksDeferredClosuresAndPreservesUnresolvedWork(string outcome, bool closes)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var first = await SeedAsync(db, false);
        var second = await AddSharedConnectionRecipientAsync(db, first);
        var job = await RegisterClosureBlockerAsync(db, first, remediation: false, queued: outcome == "Cancelled");
        Assert.False(await Service(db).TryCloseUnusedRecipientAsync(first.RecipientId));
        Assert.False(await Service(db).TryCloseUnusedRecipientAsync(second.RecipientId));
        var queue = ClosureQueue(db);
        if (outcome == "Cancelled") await queue.CancelByInternalIdAsync(job.Id, "Cancelar la preparación que retenía la conexión");
        else
        {
            if (outcome == "Paused") { job.PauseRequested = true; await db.SaveChangesAsync(); }
            await queue.CompleteByInternalIdAsync(job.Id, new(outcome == "Completed", "{}",
                ErrorCode: outcome is "Failed" or "Retry" ? "FALLO_CONTROLADO" : "",
                ErrorMessage: outcome is "Failed" or "Retry" ? "Fallo controlado del escenario SQL" : "",
                Retryable: outcome == "Retry"));
        }
        db.ChangeTracker.Clear();
        Assert.Equal(outcome, await db.ExecutionQueueItems.Where(x => x.Id == job.Id).Select(x => x.Status).SingleAsync());
        Assert.Equal(closes ? 2 : 0, await db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters().CountAsync(x => x.IsDeleted));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LastGrantReleasesOtherApplicationsAndKeepsItsOwnNeededRecipient(bool role)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var unused = await SeedAsync(db, role);
        var needed = await AddSharedConnectionRecipientAsync(db, unused);
        await AddNeedAsync(db, needed, DateTimeOffset.UtcNow.AddDays(-1));
        var grant = await db.AccessRemediationTasks.SingleAsync(x => x.Id == needed.TaskId);
        grant.RemediationType = role ? "GovernedRoleGrant" : "GovernedPermissionGrant";
        grant.Status = AccessRemediationStatuses.PendingExecution;
        var job = await RegisterClosureBlockerAsync(db, needed, remediation: true);
        await db.SaveChangesAsync();
        Assert.False(await Service(db).TryCloseUnusedRecipientAsync(unused.RecipientId));
        grant.Status = AccessRemediationStatuses.Verified; grant.VerifiedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        await ClosureQueue(db).CompleteByInternalIdAsync(job.Id, new(true, "{}"));
        db.ChangeTracker.Clear();
        Assert.True(await db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters()
            .Where(x => x.Id == unused.RecipientId).Select(x => x.IsDeleted).SingleAsync());
        Assert.False(await db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters()
            .Where(x => x.Id == needed.RecipientId).Select(x => x.IsDeleted).SingleAsync());
    }

    [Theory]
    [InlineData("CurrentNeed")]
    [InlineData("FutureNeed")]
    [InlineData("MissingEvidence")]
    [InlineData("ObservedPresent")]
    [InlineData("ObservationUnknown")]
    [InlineData("PreparationOnly")]
    public async Task ContinuationRevalidatesEveryRecipientInsteadOfClosingTheWholeConnection(string blocker)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var eligible = await SeedAsync(db, false);
        var guarded = await AddSharedConnectionRecipientAsync(db, eligible);
        switch (blocker)
        {
            case "CurrentNeed": await AddNeedAsync(db, guarded, DateTimeOffset.UtcNow.AddDays(-1)); break;
            case "FutureNeed": await AddNeedAsync(db, guarded, DateTimeOffset.UtcNow.AddDays(1)); break;
            case "MissingEvidence": db.Remove(await db.PlatformAccessChangeEvidence.SingleAsync(x => x.AccessRemediationTaskId == guarded.TaskId)); break;
            case "PreparationOnly":
                (await db.AccessRemediationTasks.SingleAsync(x => x.Id == guarded.TaskId)).RemediationType = "GovernedAccountResolveOrLink";
                break;
            default:
                (await db.AccountTechnicalPermissionAssignments.SingleAsync(x => x.TechnicalPermissionId == guarded.AccessId)).ObservedState =
                    blocker == "ObservedPresent" ? TechnicalAccessAssignmentStates.Present : TechnicalAccessAssignmentStates.Unknown;
                break;
        }
        await db.SaveChangesAsync();
        var job = await RegisterClosureBlockerAsync(db, eligible, remediation: false);
        await ClosureQueue(db).CompleteByInternalIdAsync(job.Id, new(true, "{}"));
        db.ChangeTracker.Clear();
        Assert.True(await db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters()
            .Where(x => x.Id == eligible.RecipientId).Select(x => x.IsDeleted).SingleAsync());
        Assert.False(await db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters()
            .Where(x => x.Id == guarded.RecipientId).Select(x => x.IsDeleted).SingleAsync());
    }

    [Theory]
    [InlineData("Connection")]
    [InlineData("PersonAccess")]
    [InlineData(nameof(Person))]
    [InlineData(nameof(Account))]
    [InlineData(nameof(Connector))]
    [InlineData(nameof(TechnicalConnection))]
    public async Task CompletionReevaluatesEverySupportedBlockingResource(string scope)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var first = await SeedAsync(db, false);
        await AddSharedConnectionRecipientAsync(db, first);
        var relation = await db.AccountTechnicalConnections.SingleAsync(x => x.Id == first.RelationId);
        var key = scope switch
        {
            "Connection" => AccessRemediationQueueResources.ForConnection(relation.Id).ResourceKey,
            "PersonAccess" => "person-access:" + first.PersonId.ToString("D20", System.Globalization.CultureInfo.InvariantCulture),
            nameof(Person) => ExecutionQueueModelRegistration.EntityResourceKey(scope, first.PersonId),
            nameof(Account) => ExecutionQueueModelRegistration.EntityResourceKey(scope, relation.AccountId),
            nameof(Connector) => ExecutionQueueModelRegistration.EntityResourceKey(scope, relation.ConnectorId),
            _ => ExecutionQueueModelRegistration.EntityResourceKey(scope, relation.TechnicalConnectionId)
        };
        var job = await ExecutionQueueModelRegistration.RegisterNewAsync(db, new ExecutionQueueItem
        {
            EntityType = nameof(BusinessApplication), EntityId = 1,
            JobType = ExecutionQueueSystemJobTypes.QueueSmokeTest, OperationType = ExecutionOperationTypes.UpdateAttributes,
            QueueName = ExecutionQueueNames.PlatformRemediation, Status = ExecutionQueueStatuses.Running,
            Attempts = 1, MaxAttempts = 3, LockedByWorkerName = "worker-cierre",
            LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10)
        }, null, [new(key, "Recurso compartido de la prueba")], "{}", default);
        Assert.False(await Service(db).TryCloseUnusedRecipientAsync(first.RecipientId));
        await ClosureQueue(db).CompleteByInternalIdAsync(job.Id, new(true, "{}"));
        Assert.Equal(2, await db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters().CountAsync(x => x.IsDeleted));
    }

    [Fact]
    public async Task QueueCompletionAndDeferredClosuresRollBackTogetherOnAuditFailure()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var seed = await SeedAsync(db, false);
        await AddSharedConnectionRecipientAsync(db, seed);
        var job = await RegisterClosureBlockerAsync(db, seed, remediation: false);
        var audit = db.Model.FindEntityType(typeof(AuditLog))!;
        static string Quote(string value) => "[" + value.Replace("]", "]]") + "]";
        var triggerName = Quote(audit.GetSchema()!) + ".[FailDeferredClosureAudit]";
        await db.Database.ExecuteSqlRawAsync("CREATE TRIGGER " + triggerName + " ON " + Quote(audit.GetSchema()!)
            + "." + Quote(audit.GetTableName()!)
            + " AFTER INSERT AS BEGIN THROW 51001, N'Fallo de auditoría de cierre diferido en base aislada.', 1; END;");
        await Assert.ThrowsAnyAsync<Exception>(() => ClosureQueue(db).CompleteByInternalIdAsync(job.Id, new(true, "{}")));
        await using var verify = fixture.CreateContext();
        Assert.Equal(ExecutionQueueStatuses.Running, await verify.ExecutionQueueItems.Where(x => x.Id == job.Id).Select(x => x.Status).SingleAsync());
        Assert.False(await verify.ApplicationConnectorAccountRecipients.IgnoreQueryFilters().AnyAsync(x => x.IsDeleted));
        await verify.Database.ExecuteSqlRawAsync("DROP TRIGGER " + triggerName);
        await ClosureQueue(verify).CompleteByInternalIdAsync(job.Id, new(true, "{}"));
        Assert.Equal(2, await verify.ApplicationConnectorAccountRecipients.IgnoreQueryFilters().CountAsync(x => x.IsDeleted));
    }

    private static ExecutionQueueService ClosureQueue(SataxisDbContext db) => new(db,
        audit: PartialUpdateSqlFixture.Audit(db), recipientAccess: () => Service(db));

    private static async Task<ExecutionQueueItem> RegisterClosureBlockerAsync(SataxisDbContext db, Seed seed,
        bool remediation, bool queued = false)
    {
        var relation = await db.AccountTechnicalConnections.SingleAsync(x => x.Id == seed.RelationId);
        var resource = AccessRemediationQueueResources.ForConnection(seed.RelationId);
        return await ExecutionQueueModelRegistration.RegisterNewAsync(db, new ExecutionQueueItem
        {
            EntityType = remediation ? nameof(AccessRemediationTask) : nameof(Account),
            EntityId = remediation ? seed.TaskId : relation.AccountId,
            JobType = remediation ? ExecutionQueueTypes.AccessRemediationExecution : ExecutionQueueSystemJobTypes.QueueSmokeTest,
            OperationType = remediation ? ExecutionOperationTypes.Revoke : ExecutionOperationTypes.UpdateAttributes,
            QueueName = ExecutionQueueNames.PlatformRemediation,
            Status = queued ? ExecutionQueueStatuses.Queued : ExecutionQueueStatuses.Running,
            Attempts = queued ? 0 : 1, MaxAttempts = 3,
            LockedByWorkerName = queued ? "" : "worker-cierre",
            LockedUntil = queued ? null : DateTimeOffset.UtcNow.AddMinutes(10)
        }, null, [new(resource.ResourceKey, resource.SafeDescription)], "{}", default);
    }

    private static async Task<Seed> AddSharedConnectionRecipientAsync(SataxisDbContext db, Seed first)
    {
        var suffix = Guid.NewGuid().ToString("N");
        var relation = await db.AccountTechnicalConnections.SingleAsync(x => x.Id == first.RelationId);
        var account = await db.Accounts.SingleAsync(x => x.Id == relation.AccountId);
        var application = new BusinessApplication { Code = "APP-" + suffix, Name = "Aplicación de la misma conexión" };
        db.Add(application); await db.SaveChangesAsync();
        var resource = new TechnicalAccessResource { Code = "RES-" + suffix, BusinessApplicationId = application.Id,
            TechnicalConnectionId = relation.TechnicalConnectionId, ExternalReference = "destino-" + suffix };
        var target = new BusinessApplicationConnector { BusinessApplicationId = application.Id, ConnectorId = relation.ConnectorId };
        db.AddRange(resource, target); await db.SaveChangesAsync();
        long accessId;
        if (first.Role)
        {
            var role = new TechnicalRole { Code = "ROL-" + suffix, Name = "Rol físico independiente",
                BusinessApplicationId = application.Id, ConnectorId = relation.ConnectorId, TechnicalAccessResourceId = resource.Id,
                MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement,
                DefaultTargetScope = TechnicalRoleOperationTargetScopes.RoleOnly };
            db.Add(role); await db.SaveChangesAsync(); accessId = role.Id;
        }
        else
        {
            var permission = new TechnicalPermission { Code = "PER-" + suffix, Name = "Permiso independiente",
                BusinessApplicationId = application.Id, ConnectorId = relation.ConnectorId, TechnicalAccessResourceId = resource.Id };
            db.Add(permission); await db.SaveChangesAsync(); accessId = permission.Id;
        }
        var recipient = new ApplicationConnectorAccountRecipient { PersonId = first.PersonId,
            AccountTechnicalConnectionId = relation.Id, BusinessApplicationConnectorId = target.Id };
        db.Add(recipient); await db.SaveChangesAsync();
        var at = DateTimeOffset.UtcNow;
        var task = new AccessRemediationTask { TaskNumber = "CIERRE-" + suffix, PersonId = first.PersonId,
            AccountId = account.Id, TechnicalPlatformId = account.TechnicalPlatformId, ConnectorId = relation.ConnectorId,
            AccountTechnicalConnectionId = relation.Id, BusinessApplicationId = application.Id,
            ApplicationConnectorAccountRecipientId = recipient.Id, IsDryRunOnly = false,
            RemediationType = first.Role ? "GovernedRoleRevoke" : "GovernedPermissionRevoke",
            TechnicalRoleId = first.Role ? accessId : null, TechnicalPermissionId = first.Role ? null : accessId,
            Status = AccessRemediationStatuses.Verified, VerifiedAt = at, RecommendedAction = "Revoke" };
        db.Add(task); await db.SaveChangesAsync();
        var state = new TechnicalAccessAssignmentStateService(db);
        if (first.Role) await state.RecordVerifiedRoleStateAsync(account.Id, recipient.Id, accessId, false, [], "Ausencia controlada del fixture SQL");
        else await state.RecordVerifiedPermissionStateAsync(account.Id, recipient.Id, accessId, false, [], "Ausencia controlada del fixture SQL");
        task.VerifiedAt = DateTimeOffset.UtcNow;
        db.Add(new PlatformAccessChangeEvidence
        {
            AccessRemediationTaskId = task.Id, PersonId = first.PersonId, AccountId = account.Id, ConnectorId = relation.ConnectorId,
            TechnicalRoleId = first.Role ? accessId : null, TechnicalPermissionId = first.Role ? null : accessId,
            Operation = TechnicalPermissionOperationTypes.Query, StartedAt = at, FinishedAt = at,
            Status = AccessRemediationStatuses.Verified, VerificationJson = "{\"Verified\":true}",
            ResultJson = JsonSerializer.Serialize(new { Executed = true, StructuredOutputJson = "{\"accessPresent\":false}" }),
            RequestJson = JsonSerializer.Serialize(new { account = new { externalAccountId = relation.ExternalAccountId,
                externalAccountIdType = relation.ExternalAccountIdType, externalAccountScope = relation.ExternalScope },
                technicalAccessResource = new { id = resource.Id, externalReference = resource.ExternalReference,
                    externalReferenceType = resource.ExternalReferenceType, externalScope = resource.ExternalScope,
                    resourcePath = resource.ResourcePath, resolvedExternalReference = resource.ResolvedExternalReference,
                    resolvedExternalReferenceType = resource.ResolvedExternalReferenceType, resolvedResourcePath = resource.ResolvedResourcePath } })
        });
        await db.SaveChangesAsync();
        return new(first.PersonId, recipient.Id, first.RelationId, task.Id, accessId, first.Role);
    }
}
