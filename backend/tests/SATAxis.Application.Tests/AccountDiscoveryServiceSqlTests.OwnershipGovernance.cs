using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Application.Abstractions;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Application.Certification;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.AccountDiscovery;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

public sealed partial class AccountDiscoveryServiceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task DiscoveredOwnershipWaitsForApprovalAndPreservesTheHistoricalCertification()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using var db = fixture.CreateContext(); var data = await SeedOwnershipAsync(db, seed, true);
        var service = OwnershipService(db, data.Requester);
        var preparation = await service.PrepareAsync(seed.Run, [seed.Person], new Dictionary<long, IReadOnlyList<long>> { [seed.Connector] = [seed.Application] });
        Assert.Empty(preparation.AccountIds); Assert.Equal("PendingOwnershipApproval", Assert.Single(preparation.Coverage).Status);
        var task = await db.ExecutionQueueItems.SingleAsync(); var observation = await db.AccountDiscoveryObservations.SingleAsync();
        var taskReason = OperationReasonContinuation.FromPayload(task.PayloadJson, task.PublicId)!;
        Assert.Equal("SystemGenerated", taskReason.Context.Origin);
        Assert.Contains("SATAxis identificó la titularidad", taskReason.Reason);
        var originalObservationVersion = observation.RowVersion.ToArray();
        var execution = await db.AccountDiscoveryExecutions.SingleAsync(); var coverage = execution.PersonCoverageJson; var executionVersion = execution.RowVersion.ToArray();
        await AssertOwnershipPendingAsync(fixture, data.Account.Id);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ApplyOwnershipAsync(task.Id));
        task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Paused; await db.SaveChangesAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await new AccessChangeTaskApplicationService(db, new TestActor(data.Approver.PublicId))
            .ApproveAsync(task.PublicId, new("Aceptar titularidad verificada"))).Status);
        db.SystemParameters.AddRange(
            new SystemParameter { Key = "ExecutionQueueSettingsSchemaVersion", Value = "1" },
            new SystemParameter { Key = "ExecutionQueue.InitialConfigurationCompleted", Value = "true" },
            new SystemParameter { Key = "ExecutionQueueEnabledQueues", Value = "iam-access" },
            new SystemParameter { Key = "ExecutionQueuePaused", Value = "false" });
        await db.SaveChangesAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await new AccessChangeTaskApplicationService(db, new TestActor(data.Requester.PublicId))
            .ApplyNowAsync(new([task.PublicId]))).Status);
        const string worker = "Worker de titularidad aprobada";
        var queue = new ExecutionQueueService(db);
        var claimed = await queue.ClaimNextAsync(worker, TimeSpan.FromMinutes(10));
        Assert.NotNull(claimed); Assert.Equal(task.PublicId, claimed.PublicId);
        var handler = new AccessImpactQueueJobHandler(null!, null!, null!, null!, null!, null!, null!, discoveredOwnership: service);
        await handler.HandleAsync(new((await new ExecutionQueueService(db).GetByInternalIdAsync(task.Id))!, QueuePayload.Parse(task.PayloadJson), new PreviewRuntime()), default);
        db.ChangeTracker.Clear();
        var account = await db.Accounts.SingleAsync(); var link = await db.AccountTechnicalConnections.SingleAsync();
        Assert.Equal(seed.Person, account.PersonId); Assert.Equal("1", link.ExternalAccountId);
        Assert.Equal(AccountTechnicalConnectionResolutionStatuses.Verified, link.ResolutionStatus);
        observation = await db.AccountDiscoveryObservations.SingleAsync();
        Assert.Equal("PendingOwnershipApproval", observation.Status); Assert.Null(observation.AccountId); Assert.Null(observation.PersonId);
        Assert.Equal(originalObservationVersion, observation.RowVersion);
        execution = await db.AccountDiscoveryExecutions.SingleAsync(); Assert.Equal(coverage, execution.PersonCoverageJson); Assert.Equal(executionVersion, execution.RowVersion);
        Assert.NotNull((await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        var appliedAudit = await db.AuditLogs.SingleAsync(x => x.Action == "ApplyDiscoveredAccountOwnership");
        Assert.Equal(taskReason.Reason, appliedAudit.Justification);
        Assert.Contains("SystemGenerated", appliedAudit.OperationReasonContextJson);
        Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync()); Assert.Empty(await db.ApplicationConnectorAccountRecipients.ToArrayAsync());
        var version = account.RowVersion.ToArray(); await service.ApplyOwnershipAsync(task.Id); Assert.Equal(version, account.RowVersion);
        await queue.CompleteOwnedByInternalIdAsync(task.Id, worker, new(true));
        var run = new CertificationCampaignRun { RunNumber = "AFTER-OWNERSHIP",
            CertificationCampaignId = await db.CertificationCampaignRuns.Where(x => x.Id == seed.Run).Select(x => x.CertificationCampaignId).SingleAsync() };
        db.Add(run); await db.SaveChangesAsync();
        var next = await service.PrepareAsync(run.Id, [seed.Person], new Dictionary<long, IReadOnlyList<long>> { [seed.Connector] = [seed.Application] });
        Assert.Equal(account.Id, Assert.Single(next.AccountIds)); Assert.Equal("Complete", Assert.Single(next.Coverage).Status);
        Assert.Single(await db.ExecutionQueueItems.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task RejectingDiscoveredOwnershipKeepsTheObservedAccountUnowned()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); var seed = await SeedAsync(fixture);
        await using var db = fixture.CreateContext(); var data = await SeedOwnershipAsync(db, seed, true);
        await OwnershipService(db, data.Requester).PrepareAsync(seed.Run, [seed.Person], new Dictionary<long, IReadOnlyList<long>> { [seed.Connector] = [seed.Application] });
        var task = await db.ExecutionQueueItems.SingleAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await new AccessChangeTaskApplicationService(db, new TestActor(data.Approver.PublicId))
            .RejectAsync(task.PublicId, new("No autorizar la titularidad"))).Status);
        await AssertOwnershipPendingAsync(fixture, data.Account.Id); Assert.Equal(ExecutionQueueStatuses.Rejected, task.Status);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task DiscoveredOwnershipRejectsAnExternalRenameAfterApproval() => VerifyChangedOwnershipAsync(true);

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task DiscoveredOwnershipRejectsChangedPersonInputsAfterApproval() => VerifyChangedOwnershipAsync(false);

    private static async Task VerifyChangedOwnershipAsync(bool external)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); var seed = await SeedAsync(fixture);
        await using var db = fixture.CreateContext(); var data = await SeedOwnershipAsync(db, seed, false);
        var service = OwnershipService(db, data.Requester);
        await service.PrepareAsync(seed.Run, [seed.Person], new Dictionary<long, IReadOnlyList<long>> { [seed.Connector] = [seed.Application] });
        var task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        var observationVersion = (await db.AccountDiscoveryObservations.SingleAsync()).RowVersion.ToArray();
        await using (var concurrent = fixture.CreateContext())
        {
            if (external) await concurrent.Database.ExecuteSqlRawAsync("UPDATE dbo.DiscoveryUsers SET Username=N'nova\\renombrado' WHERE Id=1");
            else { var person = await concurrent.Persons.SingleAsync(x => x.Id == seed.Person); person.FirstName = "Pedro"; await concurrent.SaveChangesAsync(); }
        }
        await Assert.ThrowsAsync<AccountNamePolicyException>(() => service.ApplyOwnershipAsync(task.Id));
        await AssertOwnershipPendingAsync(fixture, data.Account.Id);
        await using var verify = fixture.CreateContext(); Assert.Equal(observationVersion, (await verify.AccountDiscoveryObservations.SingleAsync()).RowVersion);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ObservingTheSameOwnerDoesNotRequireASecondModelApproval()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); var seed = await SeedAsync(fixture);
        await using var db = fixture.CreateContext(); var data = await SeedOwnershipAsync(db, seed, true);
        data.Account.PersonId = seed.Person; await db.SaveChangesAsync();
        var result = await OwnershipService(db, data.Requester).PrepareAsync(seed.Run, [seed.Person],
            new Dictionary<long, IReadOnlyList<long>> { [seed.Connector] = [seed.Application] });
        Assert.Equal(data.Account.Id, Assert.Single(result.AccountIds)); Assert.Equal("Applied", (await db.AccountDiscoveryObservations.SingleAsync()).Status);
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task DiscoveredOwnershipPreparationAllowsTheParentHeartbeatBeforeCommit()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); var seed = await SeedAsync(fixture);
        OwnershipSeed data; long parentId; const string worker = "Worker de descubrimiento";
        await using (var db = fixture.CreateContext())
        {
            data = await SeedOwnershipAsync(db, seed, false);
            var parent = new ExecutionQueueItem { JobType = ExecutionQueueTypes.CertificationCampaign, EntityType = nameof(CertificationCampaignRun),
                EntityId = seed.Run, Status = ExecutionQueueStatuses.Running, LockedByWorkerName = worker,
                LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10), LastHeartbeatAt = DateTimeOffset.UtcNow.AddMinutes(-1) };
            db.Add(parent); await db.SaveChangesAsync(); parentId = parent.Id;
        }
        await using var business = fixture.CreateContext();
        await SataxisEfTransaction.ExecuteAsync(business, async ct =>
        {
            await OwnershipService(business, data.Requester).PrepareAsync(seed.Run, [seed.Person],
                new Dictionary<long, IReadOnlyList<long>> { [seed.Connector] = [seed.Application] }, ct);
            await using var runtime = fixture.CreateContext(); var queue = new ExecutionQueueService(runtime);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await queue.HeartbeatByInternalIdAsync(parentId, worker, TimeSpan.FromMinutes(10), timeout.Token);
            Assert.Equal(80, (await queue.UpdateOwnedProgressByInternalIdAsync(parentId, worker, TimeSpan.FromMinutes(10),
                new(80, 1, 1, "Observación guardada con titularidad pendiente"), timeout.Token))!.ProgressPercent);
        }, isolationLevel: IsolationLevel.Serializable);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task DiscoveredOwnershipApplicationAllowsItsHeartbeatAndProgressBeforeCommit()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); var seed = await SeedAsync(fixture);
        OwnershipSeed data; long taskId; const string worker = "Worker de aceptación";
        await using (var setup = fixture.CreateContext())
        {
            data = await SeedOwnershipAsync(setup, seed, false);
            await OwnershipService(setup, data.Requester).PrepareAsync(seed.Run, [seed.Person],
                new Dictionary<long, IReadOnlyList<long>> { [seed.Connector] = [seed.Application] });
            var task = await setup.ExecutionQueueItems.SingleAsync(); taskId = task.Id;
            task.Status = ExecutionQueueStatuses.Running; task.LockedByWorkerName = worker;
            task.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10); task.LastHeartbeatAt = DateTimeOffset.UtcNow.AddMinutes(-1);
            await setup.SaveChangesAsync();
        }
        await using var applying = fixture.CreateContext();
        await SataxisEfTransaction.ExecuteAsync(applying, async ct =>
        {
            await OwnershipService(applying, data.Requester).ApplyOwnershipAsync(taskId, ct);
            await using var runtime = fixture.CreateContext(); var queue = new ExecutionQueueService(runtime);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await queue.HeartbeatByInternalIdAsync(taskId, worker, TimeSpan.FromMinutes(10), timeout.Token);
            Assert.Equal(90, (await queue.UpdateOwnedProgressByInternalIdAsync(taskId, worker, TimeSpan.FromMinutes(10),
                new(90, 1, 1, "Titularidad aplicada"), timeout.Token))!.ProgressPercent);
        }, isolationLevel: IsolationLevel.Serializable);
        await using var verify = fixture.CreateContext(); Assert.Equal(seed.Person, (await verify.Accounts.SingleAsync()).PersonId);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task DiscoveredOwnershipAuditFailureRollsBackTheModelAndAllowsAFreshRetry()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); var seed = await SeedAsync(fixture);
        OwnershipSeed data; long taskId; byte[] observationVersion;
        await using (var setup = fixture.CreateContext())
        {
            data = await SeedOwnershipAsync(setup, seed, false);
            await OwnershipService(setup, data.Requester).PrepareAsync(seed.Run, [seed.Person],
                new Dictionary<long, IReadOnlyList<long>> { [seed.Connector] = [seed.Application] });
            var task = await setup.ExecutionQueueItems.SingleAsync(); taskId = task.Id; task.Status = ExecutionQueueStatuses.Running;
            await setup.SaveChangesAsync(); observationVersion = (await setup.AccountDiscoveryObservations.SingleAsync()).RowVersion.ToArray();
        }
        await using (var applying = fixture.CreateContext())
            await Assert.ThrowsAsync<InvalidOperationException>(() => OwnershipService(applying, data.Requester, new OwnershipAuditFailure()).ApplyOwnershipAsync(taskId));
        await AssertOwnershipPendingAsync(fixture, data.Account.Id);
        await using (var verify = fixture.CreateContext())
        {
            Assert.Null((await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
            Assert.Equal(observationVersion, (await verify.AccountDiscoveryObservations.SingleAsync()).RowVersion);
        }
        await using var retry = fixture.CreateContext(); await OwnershipService(retry, data.Requester).ApplyOwnershipAsync(taskId);
        Assert.Equal(seed.Person, (await retry.Accounts.SingleAsync()).PersonId);
        Assert.NotNull((await retry.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ImmediateDiscoveredOwnershipUsesTheSameValidatedApplicationWithoutATask()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); var seed = await SeedAsync(fixture);
        await using var db = fixture.CreateContext(); var data = await SeedOwnershipAsync(db, seed, false);
        (await db.ActionGovernancePolicies.SingleAsync()).ExecutionMode = ActionExecutionModes.Immediate; await db.SaveChangesAsync();
        var preparation = await OwnershipService(db, data.Requester).PrepareAsync(seed.Run, [seed.Person],
            new Dictionary<long, IReadOnlyList<long>> { [seed.Connector] = [seed.Application] });
        Assert.Equal(data.Account.Id, Assert.Single(preparation.AccountIds)); Assert.Equal("Complete", Assert.Single(preparation.Coverage).Status);
        Assert.Equal(seed.Person, (await db.Accounts.SingleAsync()).PersonId);
        Assert.Equal("Applied", (await db.AccountDiscoveryObservations.SingleAsync()).Status); Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
        var automaticAudit = await db.AuditLogs.SingleAsync(x => x.Action == "ApplyDiscoveredAccountOwnership");
        Assert.Contains("SATAxis identificó la titularidad", automaticAudit.Justification);
        Assert.Contains("SystemGenerated", automaticAudit.OperationReasonContextJson);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ImmediateDiscoveredOwnershipAuditFailureDoesNotLeaveAnEffectiveOwner()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); var seed = await SeedAsync(fixture);
        await using var db = fixture.CreateContext(); var data = await SeedOwnershipAsync(db, seed, false);
        (await db.ActionGovernancePolicies.SingleAsync()).ExecutionMode = ActionExecutionModes.Immediate; await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => OwnershipService(db, data.Requester, new OwnershipAuditFailure()).PrepareAsync(seed.Run,
            [seed.Person], new Dictionary<long, IReadOnlyList<long>> { [seed.Connector] = [seed.Application] }));
        await AssertOwnershipPendingAsync(fixture, data.Account.Id);
        await using var verify = fixture.CreateContext(); Assert.Null((await verify.AccountDiscoveryObservations.SingleAsync()).AccountId);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task DiscoveredOwnershipDoesNotRegisterWhileAnotherAccountProposalIsPending()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); var seed = await SeedAsync(fixture);
        await using var db = fixture.CreateContext(); var data = await SeedOwnershipAsync(db, seed, false);
        var blocker = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelReconciliation, EntityType = nameof(Account),
            EntityId = data.Account.Id, OperationType = ExecutionOperationTypes.UpdateAttributes, Status = ExecutionQueueStatuses.Paused };
        db.Add(blocker); await db.SaveChangesAsync();
        var preparation = await OwnershipService(db, data.Requester).PrepareAsync(seed.Run, [seed.Person],
            new Dictionary<long, IReadOnlyList<long>> { [seed.Connector] = [seed.Application] });
        Assert.Empty(preparation.AccountIds); Assert.Equal("PendingAccountChange", Assert.Single(preparation.Coverage).Status);
        Assert.Single(await db.ExecutionQueueItems.ToArrayAsync()); await AssertOwnershipPendingAsync(fixture, data.Account.Id);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task DiscoveredOwnershipRechecksTheOriginalHumanResolutionWithoutTransferringTheAccount()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); var seed = await SeedAsync(fixture, collision: true);
        await using var db = fixture.CreateContext(); var data = await SeedOwnershipAsync(db, seed, false);
        var service = OwnershipService(db, data.Requester); var people = await db.Persons.Select(x => x.Id).ToArrayAsync();
        await service.PrepareAsync(seed.Run, people, new Dictionary<long, IReadOnlyList<long>> { [seed.Connector] = [seed.Application] });
        var original = await db.AccountDiscoveryObservations.SingleAsync(); Assert.Equal("Ambiguous", original.Status);
        var resolution = await service.ResolveAsync(original.PublicId, new(seed.PersonPublicId, "Se comprobó el titular", original.RowVersion, null));
        await AssertOwnershipPendingAsync(fixture, data.Account.Id); Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
        var run = new CertificationCampaignRun { RunNumber = "REVISADA", CertificationCampaignId = await db.CertificationCampaigns.Select(x => x.Id).SingleAsync() };
        db.Add(run); await db.SaveChangesAsync();
        var pending = await service.PrepareAsync(run.Id, people, new Dictionary<long, IReadOnlyList<long>> { [seed.Connector] = [seed.Application] });
        Assert.Empty(pending.AccountIds); Assert.All(pending.Coverage, x => Assert.Equal("PendingOwnershipApproval", x.Status));
        var task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        var taskReason = OperationReasonContinuation.FromPayload(task.PayloadJson, task.PublicId)!;
        Assert.Equal("Se comprobó el titular", taskReason.Reason);
        Assert.Equal("Human", taskReason.Context.AuthorKind);
        Assert.Equal(data.Requester.PublicId, taskReason.Context.AuthorUserId);
        var other = await db.Persons.Where(x => x.Id != seed.Person).Select(x => x.PublicId).SingleAsync();
        await service.ResolveAsync(original.PublicId, new(other, "Nueva evidencia del titular", original.RowVersion, resolution.Id));
        await Assert.ThrowsAsync<AccountNamePolicyException>(() => service.ApplyOwnershipAsync(task.Id));
        await AssertOwnershipPendingAsync(fixture, data.Account.Id);
        await using var verify = fixture.CreateContext(); Assert.Equal("Ambiguous", (await verify.AccountDiscoveryObservations.SingleAsync(x => x.Id == original.Id)).Status);
        Assert.Null((await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task DiscoveredOwnershipRejectsAChangedAccountVersion() => VerifyOwnershipDependencyChangeAsync("account");

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task DiscoveredOwnershipRejectsAChangedConnectorSource() => VerifyOwnershipDependencyChangeAsync("source");

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task DiscoveredOwnershipRejectsAChangedOriginObservation() => VerifyOwnershipDependencyChangeAsync("observation");

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task DiscoveredOwnershipPendingApprovalProducesNotEvaluableCertificationCoverage()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); var seed = await SeedAsync(fixture);
        var campaignId = await ConfigureCertificationAsync(fixture, seed);
        await using var db = fixture.CreateContext(); var data = await SeedOwnershipAsync(db, seed, true);
        var audit = PartialUpdateSqlFixture.Audit(db); var secrets = new TestProtector();
        var capture = new ConnectorCaptureService(db, new ExternalSqlReadService(), secrets, audit,
            NullLogger<ConnectorCaptureService>.Instance, accessImpact: new AccessImpactService(db, audit, null!, secrets));
        await new CertificationCampaignApplicationService(db, new(), audit, capture, null!, PartialUpdateSqlFixture.CurrentUser(),
            accountDiscovery: OwnershipService(db, data.Requester)).ExecuteAsync(campaignId, "Manual");
        await using var verify = fixture.CreateContext();
        Assert.Null((await verify.Accounts.SingleAsync()).PersonId); Assert.Single(await verify.ExecutionQueueItems.ToArrayAsync());
        var coverage = Assert.Single(await verify.CertificationItems.Where(x => x.AccessKind == CertificationAccessKinds.AccountDiscovery).ToArrayAsync());
        Assert.Equal(CertificationAccessComparisonResults.NotEvaluable, coverage.AccessComparisonResult);
        Assert.Equal("AccountDiscoveryPendingOwnershipApproval",
            CertificationAccessEvaluationEvidenceReader.ReadEvaluationReasonCode(coverage.AccessEvaluationEvidenceJson));
        Assert.DoesNotContain(await verify.CertificationItems.ToArrayAsync(), x => x.AccountId == data.Account.Id);
        Assert.Equal("PendingOwnershipApproval", (await verify.AccountDiscoveryObservations.SingleAsync()).Status);
    }

    private static async Task VerifyOwnershipDependencyChangeAsync(string dependency)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); var seed = await SeedAsync(fixture);
        await using var db = fixture.CreateContext(); var data = await SeedOwnershipAsync(db, seed, false);
        var service = OwnershipService(db, data.Requester);
        await service.PrepareAsync(seed.Run, [seed.Person], new Dictionary<long, IReadOnlyList<long>> { [seed.Connector] = [seed.Application] });
        var task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await using (var concurrent = fixture.CreateContext())
        {
            switch (dependency)
            {
                case "account": (await concurrent.Accounts.SingleAsync()).Notes = "Versión posterior a la solicitud"; break;
                case "source":
                    var connector = await concurrent.Connectors.SingleAsync();
                    connector.OperationalConfigurationJson = connector.OperationalConfigurationJson.Replace("\"accountNameColumn\":\"Username\"", "\"accountNameColumn\":\"OtroNombre\"");
                    break;
                case "observation": (await concurrent.AccountDiscoveryObservations.SingleAsync()).DependencyRevision = "OTRA"; break;
                default: throw new InvalidOperationException("Dependencia de prueba desconocida.");
            }
            await concurrent.SaveChangesAsync();
        }
        await Assert.ThrowsAsync<AccountNamePolicyException>(() => service.ApplyOwnershipAsync(task.Id));
        await AssertOwnershipPendingAsync(fixture, data.Account.Id);
        await using var verify = fixture.CreateContext(); Assert.Null((await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
    }

    private static AccountDiscoveryService OwnershipService(SataxisDbContext db, SysUser actor, IAuditWriter? audit = null)
    {
        var writer = audit ?? PartialUpdateSqlFixture.Audit(db);
        var tasks = new AccessChangeTaskApplicationService(db, new TestActor(actor.PublicId));
        var main = new MainAccountService(db, tasks, writer);
        return new(db, new AccountPolicyService(db, main), new(db), new(db, new TestProtector()),
            new(typeof(SATAxis.Worker.ExecutionQueueWorker).Assembly.Location), writer,
            new TestActor(actor.PublicId), modelTasks: tasks);
    }

    private static async Task<OwnershipSeed> SeedOwnershipAsync(SataxisDbContext db,
        (long Person, Guid PersonPublicId, long Connector, long Application, long Run) seed, bool approvals)
    {
        var connector = await db.Connectors.Include(x => x.TechnicalConnection).SingleAsync(x => x.Id == seed.Connector);
        var account = new Account { Username = "nova\\jperez", TechnicalPlatformId = connector.TechnicalConnection.TechnicalPlatformId };
        var requester = new SysUser { Username = "discovery-requester", DisplayName = "Solicitante", Email = "requester@example.invalid", IsActive = true };
        var approver = new SysUser { Username = "discovery-approver", DisplayName = "Aprobador", Email = "approver@example.invalid", IsActive = true };
        var role = new SysRole { Code = SysRoleCodes.IamAdministrator, Name = "Administrador IAM", IsActive = true };
        db.AddRange(account, requester, approver, role);
        if (!await db.SystemParameters.AnyAsync(x => x.Key == "SystemTimeZoneId"))
            db.Add(new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" });
        await db.SaveChangesAsync();
        db.AddRange(new AccountTechnicalConnection { AccountId = account.Id, ConnectorId = connector.Id,
            TechnicalConnectionId = connector.TechnicalConnectionId },
            new SysUserRole { SysUserId = requester.Id, SysRoleId = role.Id }, new SysUserRole { SysUserId = approver.Id, SysRoleId = role.Id },
            new ActionGovernancePolicy { Code = "DISCOVERED_OWNER", Name = "Aceptar titularidad descubierta", EntityType = nameof(Account),
                OperationType = ExecutionOperationTypes.UpdateAttributes, ExecutionMode = ActionExecutionModes.Governed, Status = "Active",
                RequiredApprovalCount = approvals ? 1 : 0, ApprovalLevels = approvals ? [new() { UserId = approver.PublicId }] : [] });
        await db.SaveChangesAsync(); return new(account, requester, approver);
    }

    private static async Task AssertOwnershipPendingAsync(PartialUpdateSqlFixture fixture, long accountId)
    {
        await using var verify = fixture.CreateContext(); Assert.Null((await verify.Accounts.SingleAsync(x => x.Id == accountId)).PersonId);
        Assert.Equal(AccountTechnicalConnectionResolutionStatuses.PendingResolution, (await verify.AccountTechnicalConnections.SingleAsync()).ResolutionStatus);
        Assert.Empty(await verify.AccessRemediationTasks.ToArrayAsync()); Assert.Empty(await verify.ApplicationConnectorAccountRecipients.ToArrayAsync());
    }

    private sealed record OwnershipSeed(Account Account, SysUser Requester, SysUser Approver);

    private sealed class OwnershipAuditFailure : IAuditWriter
    {
        public Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId, object? oldValues = null, object? newValues = null,
            string result = "Success", string justification = "", CancellationToken cancellationToken = default, string? module = null, string? category = null,
            string? severity = null, string? eventType = null, string? message = null, string? errorCode = null, string? source = null,
            Guid? sysUserPublicIdOverride = null, string? usernameOverride = null) => throw new InvalidOperationException("Fallo de auditoría de titularidad simulado.");
    }
}
