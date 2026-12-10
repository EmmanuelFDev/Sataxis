using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed partial class AccessRemediationCompletionSqlTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task SynchronizationClosesPersistedTaskAfterTrackingIsCleared(bool concurrentNote, bool authorityChange)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, false);
        await ConfigureExecutableSqlTaskAsync(fixture, seed);
        var reasonAuthor = Guid.NewGuid();
        await using (var setup = fixture.CreateContext())
        {
            var task = await setup.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId);
            task.RemediationType = "GovernedApplicationConnectorAccountRecipientSynchronization";
            task.RecommendedAction = "Consultar y reconciliar el acceso";
            task.TechnicalPermissionId = null;
            task.OperationReasonContextJson = OperationReasonContextStorage.Write(new OperationReasonContext(
                "HumanCaptured", "Human", reasonAuthor, "Human", reasonAuthor, null, true));
            setup.Add(new TechnicalPermissionOperation
            {
                TechnicalPermissionId = seed.AccessId, OperationType = "Query", ExecutionMode = "Automatic"
            });
            // El escenario sólo consulta el permiso del trabajo. Los demás
            // destinos permanecen fuera del alcance, sin escritura externa.
            foreach (var role in await setup.TechnicalRoles.ToArrayAsync()) role.Status = "Inactive";
            foreach (var state in await setup.AccountTechnicalRoleAssignments.ToArrayAsync())
                state.ObservedState = TechnicalAccessAssignmentStates.Absent;
            var unrelated = await setup.TechnicalPermissions.SingleAsync(x => x.Code.StartsWith("AJENO-"));
            unrelated.Status = "Inactive";
            (await setup.AccountTechnicalPermissionAssignments.SingleAsync(x => x.Id == seed.UnrelatedAssignmentId))
                .ObservedState = TechnicalAccessAssignmentStates.Absent;
            await setup.SaveChangesAsync();
        }

        var interceptor = new ClearSynchronizationTrackingInterceptor(fixture, seed.TaskId, concurrentNote, authorityChange);
        await using var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options)
            .AddInterceptors(interceptor).Options);
        var audit = PartialUpdateSqlFixture.Audit(db);
        var effective = new EffectiveAccessCalculationService(db);
        var recipients = new ApplicationConnectorAccountRecipientAccessService(db, effective,
            new AccessGovernancePolicyService(db), audit, new ExecutionQueueService(db));
        var service = new AccessImpactService(db, audit, effective, null!, recipients);
        if (authorityChange)
        {
            var failure = await Assert.ThrowsAsync<SataxisExecutionException>(() =>
                service.ExecuteAccessRemediationTaskByInternalIdAsync(seed.TaskId, Request(seed)));
            Assert.True(interceptor.Cleared);
            Assert.Equal("ACCESS_REMEDIATION_COMPLETION_STATE_CHANGED", failure.ErrorCode);
            Assert.False(AccessRemediationExecutionPolicy.HasPossibleExternalMutation(1, failure.ResultJson));
            await using var refused = fixture.CreateContext();
            var changed = await refused.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId);
            Assert.Equal("Otro motivo autorizado.", changed.Justification);
            Assert.NotEqual(AccessRemediationStatuses.Verified, changed.Status);
            Assert.Null(changed.VerifiedAt);
            Assert.Empty(await refused.AutomatedRemediationRuns.Where(x => x.AccessRemediationTaskId == seed.TaskId)
                .ToArrayAsync());
            Assert.All(await refused.Set<PlatformAccessChangeEvidence>().Where(x => x.AccessRemediationTaskId == seed.TaskId)
                .ToArrayAsync(), x => Assert.Equal("Query", x.Operation));
            return;
        }
        var result = await service.ExecuteAccessRemediationTaskByInternalIdAsync(seed.TaskId, Request(seed));

        Assert.True(interceptor.Cleared, result?.ResultJson + " | " + result?.ErrorMessage);
        Assert.NotNull(result);
        Assert.Equal(AccessRemediationStatuses.Verified, result.Status);
        await using var check = fixture.CreateContext();
        var persisted = await check.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId);
        Assert.Equal(AccessRemediationStatuses.Verified, persisted.Status);
        Assert.NotNull(persisted.ExecutedAt);
        Assert.NotNull(persisted.VerifiedAt);
        Assert.NotEmpty(persisted.EvidenceReference);
        if (concurrentNote) Assert.Equal("Nota concurrente conservada.", persisted.Comment);
        Assert.Equal(AccessRemediationStatuses.Verified,
            Assert.Single(await check.AutomatedRemediationRuns.Where(x => x.AccessRemediationTaskId == seed.TaskId)
                .ToArrayAsync()).Status);
        var evidence = Assert.Single(await check.Set<PlatformAccessChangeEvidence>()
            .Where(x => x.AccessRemediationTaskId == seed.TaskId).ToArrayAsync());
        Assert.Equal("Query", evidence.Operation);
        var appliedAudit = await check.AuditLogs.SingleAsync(x =>
            x.Action == "ApplicationConnectorAccountRecipientPlatformSynchronized");
        Assert.Equal("Retorno de posición.", appliedAudit.Justification);
        var appliedReason = OperationReasonContextStorage.Read(appliedAudit.OperationReasonContextJson);
        Assert.Equal(reasonAuthor, appliedReason?.AuthorUserId);
        Assert.True(appliedReason?.Required == true);
        await check.Database.OpenConnectionAsync();
        await using var command = check.Database.GetDbConnection().CreateCommand();
        command.CommandText = "SELECT IS_ROLEMEMBER(N'rol_retorno', N'cuenta_retorno')";
        Assert.Equal(1, Convert.ToInt32(await command.ExecuteScalarAsync()));
    }

    // El corte ocurre en el reconciliador real, después de la consulta SQL y
    // antes del cierre. El propio guard de cierre no se sustituye con un mock.
    private sealed class ClearSynchronizationTrackingInterceptor(
        PartialUpdateSqlFixture fixture, long taskId, bool concurrentNote, bool authorityChange) : SaveChangesInterceptor
    {
        private bool _clearAfterSave;
        public bool Cleared { get; private set; }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            _clearAfterSave = !Cleared && eventData.Context!.ChangeTracker.Entries<AuditLog>().Any(x =>
                x.State == EntityState.Added && x.Entity.Action == "ApplicationConnectorAccountRecipientPlatformSynchronized");
            return ValueTask.FromResult(result);
        }

        public override async ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData,
            int result, CancellationToken cancellationToken = default)
        {
            if (!_clearAfterSave) return result;
            Cleared = true;
            _clearAfterSave = false;
            eventData.Context!.ChangeTracker.Clear();
            if (concurrentNote || authorityChange)
            {
                await using var writer = fixture.CreateContext();
                var task = await writer.AccessRemediationTasks.SingleAsync(x => x.Id == taskId, cancellationToken);
                if (authorityChange) task.Justification = "Otro motivo autorizado.";
                else task.Comment = "Nota concurrente conservada.";
                await writer.SaveChangesAsync(cancellationToken);
            }
            return result;
        }
    }
}
