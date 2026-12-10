using System.Data.Common;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Access;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed partial class AccessRemediationCompletionSqlTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AuthorizedExpirationRequiresItsIndependentAccessApproval(bool role)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, role);
        await ConfigureExecutableSqlTaskAsync(fixture, seed);
        await PrepareExpiringTaskAsync(fixture, seed);
        long originalRequesterId;
        await using (var setup = fixture.CreateContext())
        {
            var requester = new SysUser { Username = "solicitante-original", Email = "solicitante-original@example.invalid", IsActive = true };
            setup.Add(requester); await setup.SaveChangesAsync(); originalRequesterId = requester.Id;
            var originalId = await setup.Set<AccessRemediationTaskOrigin>().Where(x => x.AccessRemediationTaskId == seed.TaskId)
                .OrderBy(x => x.Id).Select(x => x.ExecutionQueueItemId).FirstAsync();
            (await setup.ExecutionQueueItems.SingleAsync(x => x.Id == originalId)).RequestedBySysUserId = originalRequesterId;
            var task = await setup.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId);
            task.Status = AccessRemediationStatuses.Approved;
            task.RequiredApprovalCount = 1;
            task.ApprovalCount = 1;
            setup.Add(new AccessGovernancePolicy
            {
                Code = "EXPIRATION", Name = "Aprobación del retiro por vencimiento",
                TechnicalRoleId = task.TechnicalRoleId, TechnicalPermissionId = task.TechnicalPermissionId,
                RequiredApprovalCount = 1, Status = "Active", ApprovalLevels = await SeedApprovalLevelsAsync(setup, 1)
            });
            (await setup.ExecutionQueueItems.SingleAsync(x => x.Id == seed.QueueId)).Status = ExecutionQueueStatuses.Completed;
            await setup.SaveChangesAsync();
        }
        await using (var db = fixture.CreateContext())
        {
            var recipients = new ApplicationConnectorAccountRecipientAccessService(db,
                new EffectiveAccessCalculationService(db), new AccessGovernancePolicyService(db),
                PartialUpdateSqlFixture.Audit(db), new ExecutionQueueService(db));
            await new AccountTechnicalPermissionAssignmentExpirationService(db, recipients).DiscoverDueAsync(DateTimeOffset.UtcNow);
        }
        await using var check = fixture.CreateContext();
        var current = await check.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId);
        Assert.Equal(AccessRemediationStatuses.PendingApproval, current.Status);
        Assert.Equal(0, current.ApprovalCount);
        Assert.Equal(1, current.RequiredApprovalCount);
        Assert.NotEmpty(current.EffectiveOperationHash);
        Assert.Contains("vencimiento-concurrente", current.AssignmentSourcesSnapshotJson);
        Assert.Equal(2, await check.Set<AccessRemediationTaskOrigin>().CountAsync(x => x.AccessRemediationTaskId == seed.TaskId));
        Assert.Empty(await check.Set<PlatformAccessChangeEvidence>().ToArrayAsync());
        var expiration = await check.ExecutionQueueItems.SingleAsync(x => x.RequestSource == "SATAxis.TechnicalAccessExpiration");
        Assert.Equal(ExecutionQueueStatuses.Completed, expiration.Status);
        var historical = await new AccessGovernancePolicyService(check).ResolveForHistoricalTaskAsync(current, [], current.PersonId!.Value, null, default);
        Assert.Equal(1, historical.Policy.RequiredApprovalCount);
        Assert.Single(historical.Policy.ApprovalLevels!);
        var approval = await check.ApprovalWorkflows.SingleAsync(x => x.SourceId == current.PublicId && x.IsCurrent);
        Assert.Equal("Pending", approval.Status);
        Assert.Equal(originalRequesterId, approval.RequesterSysUserId);
        Assert.Null(current.CreatedBySysUserId);
        Assert.Equal(seed.UnrelatedVersion, (await check.AccountTechnicalPermissionAssignments
            .SingleAsync(x => x.Id == seed.UnrelatedAssignmentId)).RowVersion);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExpirationWaitsForExecutingTaskWithoutChangingItsDefinitionOrRepeatingSql(bool role)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, role);
        await ConfigureExecutableSqlTaskAsync(fixture, seed);
        await PrepareExpiringTaskAsync(fixture, seed);

        // Interrumpir el cierre DESPUÉS del SQL real, antes de releer la tarea.
        // El descubridor debe esperar la reserva de registro y, una vez confirmado
        // el cierre, no registrar otro vencimiento para la fuente ya retirada.
        var interceptor = new ExpirationBeforeCompletionInterceptor(fixture, seed.TaskId);
        await using var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options)
            .AddInterceptors(interceptor).Options);
        var service = new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), new EffectiveAccessCalculationService(db), null!);
        var result = await service.ExecuteAccessRemediationTaskByInternalIdAsync(seed.TaskId, Request(seed));
        Assert.True(interceptor.Executed, "El vencimiento debe cruzarse con un comando externo efectivamente ejecutado. " + result?.ErrorMessage + " | " + result?.ResultJson);
        Assert.NotNull(interceptor.Discovery);
        Assert.Equal(0, await interceptor.Discovery.WaitAsync(TimeSpan.FromSeconds(20)));
        Assert.NotNull(result);
        Assert.True(result.Status == AccessRemediationStatuses.Verified, result.ResultJson + " | " + result.ErrorMessage);

        await using var check = fixture.CreateContext();
        var taskAfter = await check.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId);
        Assert.Equal(AccessRemediationStatuses.Verified, taskAfter.Status);
        Assert.Equal(interceptor.Authority, AccessImpactService.CompletionAuthority(taskAfter));
        Assert.Equal(2, await check.Set<AccessRemediationTaskOrigin>().CountAsync(x => x.AccessRemediationTaskId == seed.TaskId));
        Assert.Single(await check.ExecutionQueueItems.Where(x => x.RequestSource == TechnicalAccessExpirationRegistration.Source).ToArrayAsync());
        Assert.Single(await check.AutomatedRemediationRuns.Where(x => x.AccessRemediationTaskId == seed.TaskId).ToArrayAsync());
        var evidence = Assert.Single(await check.Set<PlatformAccessChangeEvidence>()
            .Where(x => x.AccessRemediationTaskId == seed.TaskId && x.Operation == "Revoke").ToArrayAsync());
        using var verification = JsonDocument.Parse(evidence.VerificationJson);
        Assert.True(verification.RootElement.GetProperty("Verified").GetBoolean());
        Assert.Equal(TechnicalAccessAssignmentStates.Absent, await ObservedAsync(check, seed));
        Assert.Equal(seed.UnrelatedVersion, (await check.AccountTechnicalPermissionAssignments
            .SingleAsync(x => x.Id == seed.UnrelatedAssignmentId)).RowVersion);
        Assert.Single(await check.AccessRemediationTasks.ToArrayAsync());
    }

    [Fact]
    public async Task DefinitionRefreshRereadsRunningStateAndSerializesWithWorkerStart()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, false);
        await using var planning = fixture.CreateContext();
        var task = await planning.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId);
        task.Status = AccessRemediationStatuses.PendingExecution;
        await planning.SaveChangesAsync();
        Assert.False(await AccessRemediationTaskDefinitionWriter.TryUpdateAsync(planning, task, ct =>
            throw new InvalidOperationException("La cola ya reclamada debe congelar también la preparación."), default));
        Assert.True(await AccessRemediationTaskDefinitionWriter.IsReservedAsync(planning, task, default));
        await using (var worker = fixture.CreateContext())
        {
            var executing = await worker.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId);
            await Service(worker).TransitionAccessRemediationTaskToRunningAsync(executing, Request(seed));
        }
        var changed = await AccessRemediationTaskDefinitionWriter.TryUpdateAsync(planning, task, ct =>
        {
            task.AssignmentSourcesSnapshotJson = "[\"no debe guardarse\"]";
            return Task.CompletedTask;
        }, default);
        Assert.False(changed);
        Assert.Equal(AccessRemediationStatuses.Running, task.Status);
        Assert.Equal("[]", task.AssignmentSourcesSnapshotJson);

        // Orden inverso: el planificador tiene la reserva antes del inicio.
        task.Status = AccessRemediationStatuses.PendingExecution;
        (await planning.ExecutionQueueItems.SingleAsync(x => x.Id == seed.QueueId)).Status = ExecutionQueueStatuses.Queued;
        await planning.SaveChangesAsync();
        await using var contender = fixture.CreateContext();
        async Task<AccessRemediationTask> StartAsync()
        {
            var queue = await contender.ExecutionQueueItems.SingleAsync(x => x.Id == seed.QueueId);
            queue.Status = ExecutionQueueStatuses.Running;
            await contender.SaveChangesAsync();
            var pending = await contender.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId);
            return await Service(contender).TransitionAccessRemediationTaskToRunningAsync(pending, Request(seed));
        }
        Task<AccessRemediationTask>? start = null;
        changed = await AccessRemediationTaskDefinitionWriter.TryUpdateAsync(planning, task, async ct =>
        {
            task.AssignmentSourcesSnapshotJson = "[\"fuente antes del inicio\"]";
            start = StartAsync();
            // Un UPDATE directo con LOCK_TIMEOUT acredita la reserva real, sin
            // depender de dormir ni de adivinar cuándo planificó el otro Task.
            await using var probe = fixture.CreateContext();
            await probe.Database.OpenConnectionAsync();
            await probe.Database.ExecuteSqlRawAsync("SET LOCK_TIMEOUT 100");
            await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => probe.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE sataxis.AccessRemediationTask SET Comment = N'No debe escribirse' WHERE Id = {seed.TaskId}"));
        }, default);
        Assert.True(changed);
        Assert.NotNull(start);
        await start;
        await using var check = fixture.CreateContext();
        var saved = await check.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId);
        Assert.Equal(AccessRemediationStatuses.Running, saved.Status);
        Assert.Equal("[\"fuente antes del inicio\"]", saved.AssignmentSourcesSnapshotJson);
        Assert.NotEqual("No debe escribirse", saved.Comment);
    }

    [Theory]
    [InlineData(AccessRemediationStatuses.Running)]
    [InlineData(AccessRemediationStatuses.VerificationPending)]
    public async Task FrozenDefinitionPreservesOperationApprovalAndSources(string status)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, true);
        await using var db = fixture.CreateContext();
        var task = await db.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId);
        task.Status = status;
        await db.SaveChangesAsync();
        var authority = AccessImpactService.CompletionAuthority(task);
        Assert.False(await AccessRemediationTaskDefinitionWriter.TryUpdateAsync(db, task, ct =>
        {
            task.EffectiveOperationHash = "otra-operacion";
            task.RequiredApprovalCount = 4;
            task.AssignmentSourcesSnapshotJson = "[\"otra fuente\"]";
            return Task.CompletedTask;
        }, default));
        await using var check = fixture.CreateContext();
        Assert.Equal(authority, AccessImpactService.CompletionAuthority(await check.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId)));
    }

    [Fact]
    public async Task FailurePersistenceRespectsOriginalOwnerAttemptAndTerminalDecision()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        foreach (var change in new[] { "Propietario", "Intento", "Reserva vencida", "Estado terminal", "Sin propietario", "Mismo intento" })
        {
            var seed = await SeedAsync(fixture, false);
            await using var staleWorker = fixture.CreateContext();
            _ = await staleWorker.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId);
            await using (var writer = fixture.CreateContext())
            {
                var queue = await writer.ExecutionQueueItems.SingleAsync(x => x.Id == seed.QueueId);
                if (change == "Propietario") queue.LockedByWorkerName = "otro-worker";
                if (change == "Intento") queue.Attempts++;
                if (change == "Reserva vencida") queue.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(-1);
                if (change == "Estado terminal")
                    (await writer.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId)).Status = AccessRemediationStatuses.Verified;
                await writer.SaveChangesAsync();
            }
            await Service(staleWorker).PersistAccessRemediationFailureAsync(seed.TaskId, "Error del intento original", default,
                "{}", change == "Sin propietario" ? null : Request(seed), change == "Sin propietario" ? null : Owner(seed));
            await using var check = fixture.CreateContext();
            var task = await check.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId);
            Assert.Equal(change == "Mismo intento" ? AccessRemediationStatuses.Failed
                : change == "Estado terminal" ? AccessRemediationStatuses.Verified : AccessRemediationStatuses.Running, task.Status);
            if (change != "Mismo intento") Assert.NotEqual("Error del intento original", task.ErrorMessage);
        }
    }

    private static async Task PrepareExpiringTaskAsync(PartialUpdateSqlFixture fixture, Seed seed)
    {
        await using (var setup = fixture.CreateContext())
        {
            var task = await setup.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId);
            var recipientId = task.ApplicationConnectorAccountRecipientId;
            var state = new TechnicalAccessAssignmentStateService(setup);
            var sources = new[] { TechnicalAccessAssignmentSourceContext.Justification(
                TechnicalAccessAssignmentSourceTypes.Certification, "vencimiento-concurrente", "Fuente temporal",
                validUntil: DateTimeOffset.UtcNow.AddDays(1)) };
            if (seed.Role)
            {
                var assignment = await setup.AccountTechnicalRoleAssignments.SingleAsync(x =>
                    x.AccountId == seed.AccountId && x.TechnicalRoleId == seed.AccessId);
                assignment.ApplicationConnectorAccountRecipientId = recipientId;
                await setup.SaveChangesAsync();
                await state.SynchronizeRoleJustificationsAsync(seed.AccountId, recipientId, seed.AccessId, sources, "Retorno");
                await setup.SaveChangesAsync();
                var source = await setup.AccountTechnicalRoleAssignmentSources.SingleAsync(x => x.SourceReference == "vencimiento-concurrente");
                source.ValidUntil = DateTimeOffset.UtcNow.AddMinutes(-1);
                source.CreatedAt = source.ValidUntil.Value.AddDays(-1);
            }
            else
            {
                var assignment = await setup.AccountTechnicalPermissionAssignments.SingleAsync(x =>
                    x.AccountId == seed.AccountId && x.TechnicalPermissionId == seed.AccessId);
                assignment.ApplicationConnectorAccountRecipientId = recipientId;
                await setup.SaveChangesAsync();
                await state.SynchronizePermissionJustificationsAsync(seed.AccountId, recipientId, seed.AccessId, sources, "Retorno");
                await setup.SaveChangesAsync();
                var source = await setup.AccountTechnicalPermissionAssignmentSources.SingleAsync(x => x.SourceReference == "vencimiento-concurrente");
                source.ValidUntil = DateTimeOffset.UtcNow.AddMinutes(-1);
                source.CreatedAt = source.ValidUntil.Value.AddDays(-1);
            }
            var origin = new ExecutionQueueItem
            {
                QueueName = ExecutionQueueNames.IamAccess, JobType = ExecutionQueueTypes.AccessModelReconciliation,
                EntityType = nameof(Person), EntityId = task.PersonId, Status = ExecutionQueueStatuses.Completed,
                ResultJson = new PolicyAccessReconciliationCheckpoint(nameof(Person), task.PersonId!.Value,
                    new Dictionary<long, PolicyAccessReconciliationScope>
                    {
                        [task.PersonId.Value] = new([], seed.Role ? [seed.AccessId] : [], seed.Role ? [] : [seed.AccessId],
                            AccountIds: [seed.AccountId], ReconcileRemovedTargets: true)
                    }).Write("{}")
            };
            setup.Add(origin);
            await setup.SaveChangesAsync();
            setup.Add(new AccessRemediationTaskOrigin { AccessRemediationTaskId = seed.TaskId, ExecutionQueueItemId = origin.Id });
            await setup.SaveChangesAsync();
        }

    }

    private sealed class ExpirationBeforeCompletionInterceptor(PartialUpdateSqlFixture fixture, long taskId) : DbCommandInterceptor
    {
        public bool Executed { get; private set; }
        public Task<int>? Discovery { get; private set; }
        public string Authority { get; private set; } = "";

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (Executed || !command.CommandText.Contains("AccessRemediationTask", StringComparison.Ordinal)) return result;
            await using var concurrent = fixture.CreateContext();
            if (!await concurrent.Set<PlatformAccessChangeEvidence>().AnyAsync(x =>
                    x.AccessRemediationTaskId == taskId && x.Operation == "Revoke", cancellationToken)) return result;
            Executed = true;
            var task = await concurrent.AccessRemediationTasks.AsNoTracking().SingleAsync(x => x.Id == taskId, cancellationToken);
            Assert.Equal(AccessRemediationStatuses.Running, task.Status);
            Authority = AccessImpactService.CompletionAuthority(task);
            Discovery = DiscoverAfterRegistrationIsAvailableAsync();
            return result;
        }

        private async Task<int> DiscoverAfterRegistrationIsAvailableAsync()
        {
            await using var concurrent = fixture.CreateContext();
            var recipients = new ApplicationConnectorAccountRecipientAccessService(concurrent,
                new EffectiveAccessCalculationService(concurrent), new AccessGovernancePolicyService(concurrent),
                PartialUpdateSqlFixture.Audit(concurrent), new ExecutionQueueService(concurrent));
            var generated = await new AccountTechnicalPermissionAssignmentExpirationService(concurrent, recipients)
                .DiscoverDueAsync(DateTimeOffset.UtcNow);
            concurrent.ChangeTracker.Clear();
            Assert.Equal(Authority, AccessImpactService.CompletionAuthority(await concurrent.AccessRemediationTasks
                .SingleAsync(x => x.Id == taskId)));
            return generated;
        }
    }
}
