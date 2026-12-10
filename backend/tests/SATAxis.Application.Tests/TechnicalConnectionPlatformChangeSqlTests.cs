using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Certification;
using SATAxis.Application.Connectors;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class TechnicalConnectionPlatformChangeSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task MovesAllConnectorsAndTheirAccountWithoutRewritingHistory()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        long runId;
        await using (var db = fixture.CreateContext())
        {
            var run = new ConnectorRun { ConnectorId = seed.Connector, TechnicalConnectionId = seed.Connection,
                TechnicalPlatformId = seed.OriginalPlatform, RunNumber = "CAPTURA-ANTERIOR", Status = ConnectorRunStatuses.Completed };
            db.Add(run); await db.SaveChangesAsync(); runId = run.Id;
            db.Add(new ConnectorRawSnapshot { ConnectorRunId = run.Id, ContentJson = "{}" });
            await db.SaveChangesAsync();
        }
        Assert.Equal(UseCaseHttpStatus.Ok, (await MoveAsync(fixture, seed)).Status);
        await using var verify = fixture.CreateContext();
        Assert.Equal(seed.DestinationPlatform, (await verify.TechnicalConnections.SingleAsync(x => x.Id == seed.Connection)).TechnicalPlatformId);
        Assert.Equal(seed.DestinationPlatform, (await verify.Accounts.SingleAsync(x => x.Id == seed.Account)).TechnicalPlatformId);
        Assert.Equal(2, await verify.AccountTechnicalConnections.CountAsync(x => x.AccountId == seed.Account));
        Assert.Equal(seed.OriginalPlatform, (await verify.ConnectorRuns.SingleAsync(x => x.Id == runId)).TechnicalPlatformId);
        Assert.Equal(1, await verify.ConnectorRawSnapshots.CountAsync());
        var audit = await verify.AuditLogs.SingleAsync(x => x.Action == "Update");
        Assert.Contains("ReclassifiedAccountIds", JsonSerializer.Serialize(audit), StringComparison.OrdinalIgnoreCase);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SharedAccountBlocksMovementAndNamesTheOtherConnection()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using (var db = fixture.CreateContext())
        {
            db.Add(new AccountTechnicalConnection { AccountId = seed.Account, ConnectorId = seed.OtherConnector, TechnicalConnectionId = seed.OtherConnection });
            await db.SaveChangesAsync();
        }
        var result = await MoveAsync(fixture, seed);
        Assert.Equal(UseCaseHttpStatus.Conflict, result.Status);
        var body = JsonSerializer.Serialize(result);
        Assert.Contains("cuenta-compartida", body);
        Assert.Contains("OTRA-CONEXION", body);
        await using var verify = fixture.CreateContext();
        Assert.Equal(seed.OriginalPlatform, (await verify.Accounts.SingleAsync()).TechnicalPlatformId);
        Assert.Equal(seed.OriginalPlatform, (await verify.TechnicalConnections.SingleAsync(x => x.Id == seed.Connection)).TechnicalPlatformId);
        Assert.Empty(await verify.AuditLogs.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task RetiredBindingDoesNotPreventMovementAndIsRetained()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using (var db = fixture.CreateContext())
        {
            db.Add(new AccountTechnicalConnection { AccountId = seed.Account, ConnectorId = seed.OtherConnector,
                TechnicalConnectionId = seed.OtherConnection, IsDeleted = true });
            await db.SaveChangesAsync();
        }
        Assert.Equal(UseCaseHttpStatus.Ok, (await MoveAsync(fixture, seed)).Status);
        await using var verify = fixture.CreateContext();
        Assert.Equal(3, await verify.AccountTechnicalConnections.IgnoreQueryFilters().CountAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task RunningCaptureAndUnresolvedTaskBlockMovementUntilClosed()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using (var db = fixture.CreateContext())
        {
            db.Add(new ConnectorRun { ConnectorId = seed.Connector, TechnicalConnectionId = seed.Connection,
                TechnicalPlatformId = seed.OriginalPlatform, RunNumber = "CAPTURA-EN-CURSO", Status = ConnectorRunStatuses.Running });
            db.Add(new AccessRemediationTask { TaskNumber = "TAREA-PENDIENTE", AccountId = seed.Account,
                ConnectorId = seed.Connector, TechnicalPlatformId = seed.OriginalPlatform, Status = AccessRemediationStatuses.PendingApproval });
            await db.SaveChangesAsync();
        }
        var result = await MoveAsync(fixture, seed);
        Assert.Equal(UseCaseHttpStatus.Conflict, result.Status);
        Assert.Contains("CAPTURA-EN-CURSO", JsonSerializer.Serialize(result));
        Assert.Contains("TAREA-PENDIENTE", JsonSerializer.Serialize(result));
        await using (var db = fixture.CreateContext())
        {
            (await db.ConnectorRuns.SingleAsync()).Status = ConnectorRunStatuses.Completed;
            (await db.AccessRemediationTasks.SingleAsync()).Status = AccessRemediationStatuses.Cancelled;
            await db.SaveChangesAsync();
        }
        Assert.Equal(UseCaseHttpStatus.Ok, (await MoveAsync(fixture, seed)).Status);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task StaleAccountBindingCannotCrossPlatformsAfterMovement()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using var writer = fixture.CreateContext();
        var account = await writer.Accounts.SingleAsync(x => x.Id == seed.Account);
        var connection = await writer.TechnicalConnections.SingleAsync(x => x.Id == seed.OtherConnection);
        Assert.Equal(account.TechnicalPlatformId, connection.TechnicalPlatformId);
        writer.Add(new AccountTechnicalConnection { AccountId = account.Id, ConnectorId = seed.OtherConnector, TechnicalConnectionId = connection.Id });
        Assert.Equal(UseCaseHttpStatus.Ok, (await MoveAsync(fixture, seed)).Status);
        await Assert.ThrowsAsync<ResourceVersionConflictException>(() => writer.SaveChangesAsync());
        await using var verify = fixture.CreateContext();
        Assert.Equal(2, await verify.AccountTechnicalConnections.CountAsync());
        Assert.Equal(seed.DestinationPlatform, (await verify.Accounts.SingleAsync()).TechnicalPlatformId);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CapturePreparedBeforeMovementCannotRegisterAnObsoletePlatform()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using var capture = fixture.CreateContext();
        var connection = await capture.TechnicalConnections.SingleAsync(x => x.Id == seed.Connection);
        capture.Add(new ConnectorRun { ConnectorId = seed.Connector, TechnicalConnectionId = connection.Id,
            TechnicalPlatformId = connection.TechnicalPlatformId, RunNumber = "CAPTURA-OBSOLETA", Status = ConnectorRunStatuses.Running });
        Assert.Equal(UseCaseHttpStatus.Ok, (await MoveAsync(fixture, seed)).Status);
        await Assert.ThrowsAsync<ResourceVersionConflictException>(() => capture.SaveChangesAsync());
        await using var verify = fixture.CreateContext();
        Assert.Empty(await verify.ConnectorRuns.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task OldRowVersionCannotMoveTheConnectionOrItsAccounts()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        byte[] oldVersion;
        await using (var db = fixture.CreateContext())
        {
            var connection = await db.TechnicalConnections.SingleAsync(x => x.Id == seed.Connection);
            oldVersion = connection.RowVersion.ToArray(); connection.Name = "Nombre actualizado"; await db.SaveChangesAsync();
        }
        Assert.Equal(UseCaseHttpStatus.Conflict, (await MoveAsync(fixture, seed, oldVersion)).Status);
        await using var verify = fixture.CreateContext();
        Assert.Equal(seed.OriginalPlatform, (await verify.Accounts.SingleAsync()).TechnicalPlatformId);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CertificationBlocksItsPlatformsButNotAnExplicitlyUnrelatedPlatform()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using (var db = fixture.CreateContext())
        {
            var campaign = new CertificationCampaign { Code = "CERT", Name = "Certificación" };
            db.Add(campaign); await db.SaveChangesAsync();
            db.Add(new CertificationCampaignRun { CertificationCampaignId = campaign.Id, RunNumber = "CERT-PENDIENTE",
                Status = CertificationCampaignRunStatuses.PendingVerification,
                ScopeSnapshotJson = JsonSerializer.Serialize(new { technicalPlatformIds = new[] { seed.OriginalPlatform } }) });
            await db.SaveChangesAsync();
        }
        var blocked = await MoveAsync(fixture, seed);
        Assert.Equal(UseCaseHttpStatus.Conflict, blocked.Status);
        Assert.Contains("CERT-PENDIENTE", JsonSerializer.Serialize(blocked));
        await using (var db = fixture.CreateContext())
        {
            var unrelated = new TechnicalPlatform { Code = "TERCERA", Name = "Tercera" };
            db.Add(unrelated); await db.SaveChangesAsync();
            (await db.CertificationCampaignRuns.SingleAsync()).ScopeSnapshotJson = JsonSerializer.Serialize(new { technicalPlatformIds = new[] { unrelated.Id } });
            await db.SaveChangesAsync();
        }
        Assert.Equal(UseCaseHttpStatus.Ok, (await MoveAsync(fixture, seed)).Status);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PausedGovernedWorkBlocksItsConnectorThroughResourceKeys()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using (var db = fixture.CreateContext())
        {
            var work = new ExecutionQueueItem { JobType = "Prueba", OperationType = "Update", Status = ExecutionQueueStatuses.Paused };
            db.Add(work); await db.SaveChangesAsync();
            db.Add(new ExecutionQueueItemResource { ExecutionQueueItemId = work.Id,
                ResourceKey = $"connector-resolution:{seed.Connector}", SafeDescription = "Conector de prueba" });
            await db.SaveChangesAsync();
        }
        Assert.Equal(UseCaseHttpStatus.Conflict, (await MoveAsync(fixture, seed)).Status);
        await using (var db = fixture.CreateContext())
        {
            (await db.ExecutionQueueItems.SingleAsync()).Status = ExecutionQueueStatuses.Cancelled;
            await db.SaveChangesAsync();
        }
        Assert.Equal(UseCaseHttpStatus.Ok, (await MoveAsync(fixture, seed)).Status);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task MovementWaitsForConcurrentCaptureRegistrationAndThenReportsTheRunningCapture()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        var registered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var writer = Task.Run(async () =>
        {
            await using var db = fixture.CreateContext();
            await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                await using var transaction = await db.Database.BeginTransactionAsync();
                db.Add(new ConnectorRun { ConnectorId = seed.Connector, TechnicalConnectionId = seed.Connection,
                    TechnicalPlatformId = seed.OriginalPlatform, RunNumber = "CAPTURA-CONCURRENTE", Status = ConnectorRunStatuses.Running });
                await db.SaveChangesAsync();
                registered.TrySetResult();
                await release.Task.WaitAsync(TimeSpan.FromSeconds(20));
                await transaction.CommitAsync();
            });
        });
        await registered.Task.WaitAsync(TimeSpan.FromSeconds(20));
        Task<UseCaseResponse>? movement = null;
        try
        {
            movement = MoveAsync(fixture, seed);
            await Task.Delay(200);
            Assert.False(movement.IsCompleted);
        }
        finally { release.TrySetResult(); }
        await writer;
        var response = await movement!;
        Assert.Equal(UseCaseHttpStatus.Conflict, response.Status);
        Assert.Contains("CAPTURA-CONCURRENTE", JsonSerializer.Serialize(response));
        await using var verify = fixture.CreateContext();
        Assert.Equal(seed.OriginalPlatform, (await verify.Accounts.SingleAsync()).TechnicalPlatformId);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task HistoricalCertificationRetryIsRejectedAfterMovementIncludingSourcesWithoutCapture()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        Guid runId;
        await using (var db = fixture.CreateContext())
        {
            var campaign = new CertificationCampaign { Code = "REINTENTO", Name = "Reintento" };
            db.Add(campaign); await db.SaveChangesAsync();
            var connector = await db.Connectors.SingleAsync(x => x.Id == seed.Connector);
            var original = await db.TechnicalPlatforms.SingleAsync(x => x.Id == seed.OriginalPlatform);
            var source = new CertificationEvidenceSourceResult(connector.PublicId, connector.Code, connector.Name,
                "Prueba", ConnectorRunStatuses.Failed, null, 0, 0, 1, 0, null, "Fallo anterior a la captura");
            var run = new CertificationCampaignRun { CertificationCampaignId = campaign.Id, RunNumber = "CERT-FALLIDA",
                Status = CertificationCampaignRunStatuses.Failed, EvidenceSourcesJson = JsonSerializer.Serialize(new[] { source }),
                ScopeSnapshotJson = JsonSerializer.Serialize(new { connectorPlatformContexts = new[] {
                    new { ConnectorId = connector.PublicId, TechnicalPlatformId = original.PublicId } } }) };
            db.Add(run); await db.SaveChangesAsync(); runId = run.PublicId;
        }
        Assert.Equal(UseCaseHttpStatus.Ok, (await MoveAsync(fixture, seed)).Status);
        await using var verify = fixture.CreateContext();
        var service = new CertificationCampaignApplicationService(verify, new CertificationEvaluationEngine(), null!, null!, null!, PartialUpdateSqlFixture.CurrentUser());
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => service.GetRetryFailedSourcesQueuePlanAsync(runId));
        Assert.Contains("nueva evaluación completa", error.Message);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.RetryFailedSourcesAsync(runId, "Prueba"));
        Assert.Equal(1, await verify.CertificationCampaignRuns.CountAsync());
        Assert.Equal(CertificationCampaignRunStatuses.Failed, (await verify.CertificationCampaignRuns.SingleAsync()).Status);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AuditFailureRollsBackBothConnectionAndAccounts()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await Assert.ThrowsAsync<InvalidOperationException>(() => MoveAsync(fixture, seed, audit: _ => new FailingAudit()));
        await using var verify = fixture.CreateContext();
        Assert.Equal(seed.OriginalPlatform, (await verify.Accounts.SingleAsync()).TechnicalPlatformId);
        Assert.Equal(seed.OriginalPlatform, (await verify.TechnicalConnections.SingleAsync(x => x.Id == seed.Connection)).TechnicalPlatformId);
        Assert.DoesNotContain(await verify.AuditLogs.ToArrayAsync(), entry => entry.Action == "Update");
        Assert.Contains(await verify.AuditLogs.ToArrayAsync(), entry => entry.Action == "RequestTechnicalConfigurationChange");
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SoDScanPublishesOneConsistentContextBeforeConcurrentMovement()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using (var db = fixture.CreateContext())
        {
            var application = new BusinessApplication { Code = "SOD", Name = "Aplicación SoD" };
            db.Add(application); await db.SaveChangesAsync();
            var resource = new TechnicalAccessResource { Code = "SOD",
                TechnicalConnectionId = seed.Connection, BusinessApplicationId = application.Id };
            db.Add(resource); await db.SaveChangesAsync();
            var first = new TechnicalPermission { Code = "SOD-UNO", Name = "Primero", BusinessApplicationId = application.Id,
                ConnectorId = seed.Connector, TechnicalAccessResourceId = resource.Id };
            var second = new TechnicalPermission { Code = "SOD-DOS", Name = "Segundo", BusinessApplicationId = application.Id,
                ConnectorId = seed.Connector, TechnicalAccessResourceId = resource.Id };
            db.AddRange(first, second); await db.SaveChangesAsync();
            db.AddRange(new AccountTechnicalPermissionAssignment { AccountId = seed.Account, TechnicalPermissionId = first.Id,
                    ObservedState = TechnicalAccessAssignmentStates.Present },
                new AccountTechnicalPermissionAssignment { AccountId = seed.Account, TechnicalPermissionId = second.Id,
                    ObservedState = TechnicalAccessAssignmentStates.Present },
                new SoDRule { Code = "SOD", Name = "Conflicto", TechnicalPlatformId = seed.OriginalPlatform,
                    FirstTechnicalPermissionId = first.Id, SecondTechnicalPermissionId = second.Id,
                    IncompatibilityType = "MutuallyExclusivePermissions" });
            await db.SaveChangesAsync();
        }
        var barrier = new SoDSaveBarrier();
        await using var scanDb = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options).AddInterceptors(barrier).Options);
        var scan = new SoDService(scanDb).RunScanAsync(new RunSoDScanRequest());
        await barrier.Entered.Task.WaitAsync(TimeSpan.FromSeconds(20));
        Task<UseCaseResponse>? movement = null;
        try
        {
            movement = MoveAsync(fixture, seed);
            await Task.Delay(200);
            Assert.False(movement.IsCompleted);
        }
        finally { barrier.Release.TrySetResult(); }
        Assert.Equal(1, (await scan).ViolationsCreated);
        Assert.Equal(UseCaseHttpStatus.Ok, (await movement!).Status);
        await using var verify = fixture.CreateContext();
        Assert.Equal(seed.DestinationPlatform, (await verify.Accounts.SingleAsync()).TechnicalPlatformId);
        Assert.Equal(seed.OriginalPlatform, (await verify.SoDViolations.SingleAsync()).TechnicalPlatformId);
        Assert.Equal(seed.OriginalPlatform, (await verify.AccessDeviations.SingleAsync()).TechnicalPlatformId);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task GovernedParentPopulationBlocksBeforeChildrenExistIncludingUnresolvedFailures()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        long personId;
        Guid workId;
        await using (var db = fixture.CreateContext())
        {
            var person = new Person { EmployeeNumber = "PERSONA", FirstName = "Persona", LastName = "Prueba" };
            db.Add(person); await db.SaveChangesAsync();
            personId = person.Id;
            (await db.Accounts.SingleAsync()).PersonId = person.Id;
            var work = new ExecutionQueueItem { JobType = ExecutionQueueTypes.LaborRoleModelApplication,
                EntityType = nameof(LaborRole), EntityId = 123, OperationType = "Update",
                Status = ExecutionQueueStatuses.Paused,
                PayloadJson = JsonSerializer.Serialize(new { personIds = new[] { person.Id } }) };
            db.Add(work); await db.SaveChangesAsync();
            workId = work.PublicId;
            db.Add(new AccessChangeEntitySnapshot { ExecutionQueueItemId = work.Id,
                EntityType = nameof(LaborRole), EntityId = 123, Status = AccessChangeSnapshotStatuses.PendingApproval });
            await db.SaveChangesAsync();
        }
        var blocked = await MoveAsync(fixture, seed);
        Assert.Equal(UseCaseHttpStatus.Conflict, blocked.Status);
        Assert.Contains(workId.ToString(), JsonSerializer.Serialize(blocked));
        await using (var db = fixture.CreateContext())
        {
            (await db.ExecutionQueueItems.SingleAsync()).Status = ExecutionQueueStatuses.Failed;
            (await db.AccessChangeEntitySnapshots.SingleAsync()).Status = AccessChangeSnapshotStatuses.BlockedByStateConflict;
            await db.SaveChangesAsync();
        }
        Assert.Equal(UseCaseHttpStatus.Conflict, (await MoveAsync(fixture, seed)).Status);
        await using (var db = fixture.CreateContext())
        {
            (await db.ExecutionQueueItems.SingleAsync()).PayloadJson = JsonSerializer.Serialize(new { personIds = new[] { personId + 100 } });
            await db.SaveChangesAsync();
        }
        Assert.Equal(UseCaseHttpStatus.Ok, (await MoveAsync(fixture, seed)).Status);
    }

    private static async Task<UseCaseResponse> MoveAsync(PartialUpdateSqlFixture fixture, Seed seed, byte[]? version = null,
        Func<SataxisDbContext, IAuditWriter>? audit = null)
    {
        await using var db = fixture.CreateContext();
        var connection = await db.TechnicalConnections.SingleAsync(x => x.Id == seed.Connection);
        var destination = await db.TechnicalPlatforms.SingleAsync(x => x.Id == seed.DestinationPlatform);
        var patch = JsonSerializer.SerializeToElement(new { rowVersion = Convert.ToBase64String(version ?? connection.RowVersion),
            changes = new { technicalPlatformId = destination.PublicId } });
        var requestAudit = PartialUpdateSqlFixture.Audit(db);
        var tasks = new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser(), audit: requestAudit);
        var result = await new TechnicalConnectionConsoleApplicationService(db, null!, requestAudit, modelTasks: tasks).PatchAsync(connection.PublicId, patch);
        if (result.Status != UseCaseHttpStatus.Ok) return result;
        var work = await db.ExecutionQueueItems.SingleAsync(x => x.JobType == ExecutionQueueTypes.TechnicalCatalogLifecycle
            && x.EntityType == nameof(TechnicalConnection) && x.EntityId == seed.Connection && x.FinishedAt == null);
        work.Status = ExecutionQueueStatuses.Running;
        work.StartedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        var worker = new TechnicalConnectionConsoleApplicationService(db, null!, audit?.Invoke(db) ?? requestAudit);
        await worker.ApplyModelChangeByInternalTaskIdAsync(work.Id);
        db.ChangeTracker.Clear();
        await new ExecutionQueueService(db).CompleteByInternalIdAsync(work.Id, new(true));
        return result;
    }

    private static async Task<Seed> SeedAsync(PartialUpdateSqlFixture fixture)
    {
        await using var db = fixture.CreateContext();
        var original = new TechnicalPlatform { Code = "ORIGEN", Name = "Origen" };
        var destination = new TechnicalPlatform { Code = "DESTINO", Name = "Destino" };
        db.AddRange(original, destination); await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = "CONEXION", Name = "Conexión a reclasificar", TechnicalPlatformId = original.Id };
        var other = new TechnicalConnection { Code = "OTRA-CONEXION", Name = "Otra conexión", TechnicalPlatformId = original.Id };
        var account = new Account { Username = "cuenta-compartida", TechnicalPlatformId = original.Id };
        db.AddRange(connection, other, account); await db.SaveChangesAsync();
        var first = new Connector { Code = "PRIMERO", Name = "Primero", TechnicalConnectionId = connection.Id };
        var second = new Connector { Code = "SEGUNDO", Name = "Segundo", TechnicalConnectionId = connection.Id };
        var third = new Connector { Code = "OTRO", Name = "Otro", TechnicalConnectionId = other.Id };
        db.AddRange(first, second, third); await db.SaveChangesAsync();
        db.AddRange(new AccountTechnicalConnection { AccountId = account.Id, ConnectorId = first.Id, TechnicalConnectionId = connection.Id },
            new AccountTechnicalConnection { AccountId = account.Id, ConnectorId = second.Id, TechnicalConnectionId = connection.Id });
        await db.SaveChangesAsync();
        return new Seed(original.Id, destination.Id, connection.Id, other.Id, first.Id, third.Id, account.Id);
    }

    private sealed record Seed(long OriginalPlatform, long DestinationPlatform, long Connection, long OtherConnection,
        long Connector, long OtherConnector, long Account);

    private sealed class SoDSaveBarrier : SaveChangesInterceptor
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (eventData.Context!.ChangeTracker.Entries<SoDViolation>().Any(x => x.State == EntityState.Added))
            {
                Entered.TrySetResult();
                await Release.Task.WaitAsync(TimeSpan.FromSeconds(20), cancellationToken);
            }
            return result;
        }
    }

    private sealed class FailingAudit : IAuditWriter
    {
        public Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId, object? oldValues = null,
            object? newValues = null, string result = "Success", string justification = "", CancellationToken cancellationToken = default,
            string? module = null, string? category = null, string? severity = null, string? eventType = null,
            string? message = null, string? errorCode = null, string? source = null, Guid? sysUserPublicIdOverride = null,
            string? usernameOverride = null) => throw new InvalidOperationException("Fallo de auditoría controlado.");
    }
}
