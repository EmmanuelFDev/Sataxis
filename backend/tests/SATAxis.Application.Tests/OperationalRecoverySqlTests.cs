using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class OperationalRecoverySqlTests
{
    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task RecoveryKeepsPlatformFailuresAndPhysicalFencingWhileAllowingIndependentEntityChanges(bool uncertain)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var user = new SysUser { Username = "recovery-admin", DisplayName = "Administración de recuperación" };
        var role = new SysRole { Code = SysRoleCodes.IamAdministrator, Name = "Administración" };
        var unitType = new OrganizationUnitType { Code = "RECOVERY", Name = "Tipo de prueba" };
        db.AddRange(user, role, unitType); await db.SaveChangesAsync();
        var unit = new OrganizationUnit { Code = "RECOVERY-UNIT", Name = "Unidad multiplataforma", Status = "Inactive" };
        unit.OrganizationUnitTypeId = unitType.Id;
        db.Add(unit); await db.SaveChangesAsync();
        db.Add(new SysUserRole { SysUserId = user.Id, SysRoleId = role.Id }); await db.SaveChangesAsync();
        var root = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelReconciliation,
            EntityType = nameof(OrganizationUnit), EntityId = unit.Id, EntitySequence = 1,
            Status = ExecutionQueueStatuses.Completed, FinishedAt = DateTimeOffset.UtcNow,
            ResultJson = "{\"modelApplied\":true}", PayloadJson = "{}" };
        db.Add(root); await db.SaveChangesAsync();
        var failedTask = new AccessRemediationTask { TaskNumber = "RECOVERY-SQL", Status = AccessRemediationStatuses.Failed,
            IsAutomatic = true, ResultSummary = uncertain ? "{\"externalMutationStarted\":true}" : "{\"externalMutationStarted\":false}" };
        db.Add(failedTask); await db.SaveChangesAsync();
        var failed = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessRemediationExecution,
            EntityType = nameof(AccessRemediationTask), EntityId = failedTask.Id, Status = ExecutionQueueStatuses.Failed,
            ParentExecutionQueueItemId = root.Id, Attempts = 1, ResultJson = failedTask.ResultSummary,
            FinishedAt = DateTimeOffset.UtcNow, ErrorMessage = "Fallo simulado sólo en SQL" };
        var succeeded = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessRemediationExecution,
            Status = ExecutionQueueStatuses.Completed, ParentExecutionQueueItemId = root.Id, FinishedAt = DateTimeOffset.UtcNow };
        db.AddRange(failed, succeeded); await db.SaveChangesAsync();
        var personPlan = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelPersonReconciliation,
            EntityType = nameof(Person), EntityId = 999, ParentExecutionQueueItemId = root.Id, Status = ExecutionQueueStatuses.Failed };
        db.Add(personPlan); await db.SaveChangesAsync();
        var personResource = new ExecutionQueueItemResource { ExecutionQueueItemId = personPlan.Id, ResourceKey = "person-access:00000000000000000999" };
        var applicationResource = new ExecutionQueueItemResource { ExecutionQueueItemId = root.Id, ResourceKey = "application-connector-links:00000000000000000001" };
        db.AddRange(personResource, applicationResource); await db.SaveChangesAsync();
        var retiredProposal = new ExecutionQueueItem { JobType = ExecutionQueueTypes.RoleModelApplication,
            EntityType = nameof(TechnicalRole), EntityId = 999, EntitySequence = 1,
            ParentExecutionQueueItemId = root.Id, Status = ExecutionQueueStatuses.Failed };
        db.Add(retiredProposal); await db.SaveChangesAsync();
        db.Add(new ExecutionQueueItemResource { ExecutionQueueItemId = retiredProposal.Id, ResourceKey = "model-entity:technicalrole:999" });
        await db.SaveChangesAsync();
        var future = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelReconciliation,
            ParentExecutionQueueItemId = root.Id, Status = ExecutionQueueStatuses.Scheduled, AvailableAt = DateTimeOffset.UtcNow.AddDays(1) };
        var unstarted = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelPersonReconciliation,
            ParentExecutionQueueItemId = root.Id, Status = ExecutionQueueStatuses.Queued, AvailableAt = DateTimeOffset.UtcNow.AddMinutes(-1) };
        db.AddRange(future, unstarted); await db.SaveChangesAsync();
        var administrative = new ExecutionQueueItemResource { ExecutionQueueItemId = root.Id, ResourceKey = "model-entity:organizationunit:00000000000000000001", IsPrimary = true };
        var physical = new ExecutionQueueItemResource { ExecutionQueueItemId = failed.Id, ResourceKey = "accounttechnicalconnection:501" };
        db.AddRange(administrative, physical); await db.SaveChangesAsync();
        var queue = new ExecutionQueueService(db, new Actor(user.PublicId), PartialUpdateSqlFixture.Audit(db));
        var version = Convert.ToBase64String(root.RowVersion);
        var result = (await queue.RecoverOperabilityAsync(root.PublicId, new(version, "Continuar con la incidencia SQL abierta", true)))!;
        Assert.NotNull(result.OperationalRecovery); Assert.Equal(user.PublicId, result.OperationalRecovery!.RecoveredBySysUserId);
        db.ChangeTracker.Clear();
        Assert.Equal(ExecutionQueueStatuses.Scheduled, (await db.ExecutionQueueItems.SingleAsync(x => x.Id == future.Id)).Status);
        Assert.Equal(ExecutionQueueStatuses.Cancelled, (await db.ExecutionQueueItems.SingleAsync(x => x.Id == unstarted.Id)).Status);
        Assert.Equal(ExecutionQueueStatuses.Failed, (await db.ExecutionQueueItems.SingleAsync(x => x.Id == failed.Id)).Status);
        Assert.Equal(AccessRemediationStatuses.Failed, (await db.AccessRemediationTasks.SingleAsync()).Status);
        Assert.Equal(ExecutionQueueStatuses.Completed, (await db.ExecutionQueueItems.SingleAsync(x => x.Id == succeeded.Id)).Status);
        Assert.True((await db.ExecutionQueueItemResources.IgnoreQueryFilters().SingleAsync(x => x.Id == administrative.Id)).IsDeleted);
        Assert.True((await db.ExecutionQueueItemResources.IgnoreQueryFilters().SingleAsync(x => x.Id == personResource.Id)).IsDeleted);
        Assert.True((await db.ExecutionQueueItemResources.IgnoreQueryFilters().SingleAsync(x => x.Id == applicationResource.Id)).IsDeleted);
        Assert.False(await ExecutionQueueDependencyQuery.ReadCommittedForEntity(db, nameof(Person), 999).BlockingModelOperations().AnyAsync());
        Assert.False((await db.ExecutionQueueItemResources.SingleAsync(x => x.Id == physical.Id)).IsDeleted);
        Assert.False(await ExecutionQueueDependencyQuery.ReadCommittedForEntity(db, nameof(OrganizationUnit), unit.Id)
            .BlockingModelOperations().AnyAsync());
        var summary = (await GovernedOperationSummaryQuery.LatestByEntityAsync(db, nameof(OrganizationUnit),
            new Dictionary<long, Guid> { [unit.Id] = unit.PublicId }, default))[unit.Id].Single();
        Assert.False(summary.BlocksEntityOperations); Assert.True(summary.ChildSummary.Failed > 0);
        Assert.Equal(1, summary.ChildSummary.Active); // Sólo la programación futura está pendiente; el fallo conserva su reserva física.
        Assert.Equal(0, summary.ChildSummary.VerificationPending);
        Assert.False(GovernedOperationPresentation.RequiresResolution(summary));
        // La edición no cierra el fallo ni vuelve a enviar los destinos que ya terminaron.
        var editable = await db.OrganizationUnits.SingleAsync(); editable.Description = "Editada con incidencia abierta";
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => queue.RetryAsync(root.PublicId));
        var unchanged = (await queue.CancelAsync(root.PublicId, "No alterar la propuesta retirada"))!;
        Assert.Equal(ExecutionQueueStatuses.Completed, unchanged.Status);
        Assert.NotNull(unchanged.OperationalRecovery);
        // Un resultado tardío tampoco sustituye por éxito la ejecución física fallida.
        Assert.Equal(ExecutionQueueStatuses.Failed, (await queue.CompleteOwnedByInternalIdAsync(failed.Id,
            "worker-tardío", new(true, ResultJson: "{\"lateSuccess\":true}")))!.Status);
        db.ChangeTracker.Clear();
        if (uncertain) await Assert.ThrowsAsync<InvalidOperationException>(() => queue.RetryAsync(failed.PublicId));
        else Assert.Equal(ExecutionQueueStatuses.Retry, (await queue.RetryAsync(failed.PublicId))!.Status);
        Assert.Equal(ExecutionQueueStatuses.Completed, (await db.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.Id == succeeded.Id)).Status);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task FailedModelRecoveryUsesTheSameContractAcrossEntityFamilies()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var user = new SysUser { Username = "recovery-families" };
        var role = new SysRole { Code = SysRoleCodes.IamAdministrator, Name = "Administración" };
        db.AddRange(user, role); await db.SaveChangesAsync();
        db.Add(new SysUserRole { SysUserId = user.Id, SysRoleId = role.Id }); await db.SaveChangesAsync();
        var queue = new ExecutionQueueService(db, new Actor(user.PublicId));
        foreach (var kind in new[] { nameof(OrganizationUnit), nameof(Position), nameof(AgileRole), nameof(BusinessApplication),
                     nameof(Account), nameof(Connector), nameof(SoDRule), nameof(Person) })
        {
            var item = new ExecutionQueueItem { JobType = kind == nameof(Person) ? ExecutionQueueTypes.AccessModelPersonReconciliation : ExecutionQueueTypes.AccessModelReconciliation,
                EntityType = kind, EntityId = 99, EntitySequence = kind == nameof(Person) ? null : 1, Status = ExecutionQueueStatuses.Failed,
                ResultJson = "{\"error\":\"Se conservó el fallo original\"}" };
            db.Add(item); await db.SaveChangesAsync();
            var result = (await queue.RecoverOperabilityAsync(item.PublicId,
                new(Convert.ToBase64String(item.RowVersion), " R ", true)))!;
            Assert.Equal(ExecutionQueueStatuses.Failed, result.Status);
            Assert.NotNull(result.OperationalRecovery);
            Assert.Equal("R", result.OperationalRecovery!.Reason);
            await using var verified = fixture.CreateContext();
            var persisted = await verified.ExecutionQueueItems.SingleAsync(x => x.Id == item.Id);
            Assert.Equal("R", OperationalRecoveryMetadata.Read(persisted.ResultJson, item.PublicId)!.Reason);
            using var preserved = JsonDocument.Parse(result.ResultJson);
            Assert.Equal("Se conservó el fallo original", preserved.RootElement.GetProperty("error").GetString());
            Assert.False(result.ActionCapabilities!.CanRetry.Allowed);
            Assert.True(result.ActionCapabilities.CanCloseAdministrative.Visible);
            var followUp = (await GovernedOperationSummaryQuery.ForTasksAsync(db, [item.Id], false, default)).Single().Summary;
            Assert.True(GovernedOperationSummaryFactory.ShouldExpose(followUp));
            Assert.Equal("RequiresAttention", followUp.PresentationState);
            Assert.False(followUp.BlocksEntityOperations);
            Assert.False(await ExecutionQueueDependencyQuery.ReadCommittedForEntity(db, kind, 99)
                .BlockingModelOperations().AnyAsync());
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task RecoveryRejectsStaleVersionsMissingAuthorityAndLiveExecutors()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var user = new SysUser { Username = "recovery-races" }; var role = new SysRole { Code = SysRoleCodes.IamAdministrator, Name = "Administración" };
        db.AddRange(user, role); await db.SaveChangesAsync(); db.Add(new SysUserRole { SysUserId = user.Id, SysRoleId = role.Id });
        var root = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelReconciliation, EntityType = "OrganizationUnit",
            EntityId = 1, EntitySequence = 1, Status = ExecutionQueueStatuses.Failed };
        db.Add(root); await db.SaveChangesAsync();
        var queue = new ExecutionQueueService(db, new Actor(user.PublicId));
        var version = Convert.ToBase64String(root.RowVersion);
        foreach (var emptyReason in new[] { "", " \t " })
            await Assert.ThrowsAsync<InvalidOperationException>(() => queue.RecoverOperabilityAsync(root.PublicId, new(version, emptyReason, true)));
        await Assert.ThrowsAsync<InvalidOperationException>(() => queue.RecoverOperabilityAsync(root.PublicId, new(version, "Motivo de recuperación", false)));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => new ExecutionQueueService(db, new Actor(user.PublicId, true))
            .RecoverOperabilityAsync(root.PublicId, new(version, "Motivo de recuperación", true)));
        await using (var second = fixture.CreateContext())
            await second.ExecutionQueueItems.Where(x => x.Id == root.Id).ExecuteUpdateAsync(x => x.SetProperty(i => i.ProgressMessage, "Cambio concurrente"));
        await Assert.ThrowsAsync<ResourceVersionConflictException>(() => queue.RecoverOperabilityAsync(root.PublicId, new(version, "Motivo de recuperación", true)));
        db.ChangeTracker.Clear(); root = await db.ExecutionQueueItems.SingleAsync();
        var child = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessRemediationExecution,
            ParentExecutionQueueItemId = root.Id, Status = ExecutionQueueStatuses.Running, LockedByWorkerName = "Worker-activo" };
        db.Add(child); await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => queue.RecoverOperabilityAsync(root.PublicId,
            new(Convert.ToBase64String(root.RowVersion), "Motivo de recuperación", true)));
        Assert.False(OperationalRecoveryMetadata.IsRecovered((await db.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.Id == root.Id)).ResultJson, root.PublicId));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task RecoveredModelQueriesKeepRealPendingProposalsAndDoNotBlockAnotherConnectionsHeartbeat()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var recovered = new ExecutionQueueItem { EntityType = "OrganizationUnit", EntityId = 10, EntitySequence = 1,
            Status = ExecutionQueueStatuses.Failed, WaitingReasonCode = OperationalRecoveryMetadata.WaitingReasonCode };
        var active = new ExecutionQueueItem { EntityType = "OrganizationUnit", EntityId = 10, EntitySequence = 2, Status = ExecutionQueueStatuses.Running, LockedByWorkerName = "Worker" };
        var physical = new ExecutionQueueItem { EntityType = "AccessRemediationTask", EntityId = 10, Status = ExecutionQueueStatuses.Failed };
        db.AddRange(recovered, active, physical); await db.SaveChangesAsync();
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            var pending = await ExecutionQueueDependencyQuery.ReadCommittedForEntity(db, "OrganizationUnit", 10).AsNoTracking()
                .BlockingModelOperations().Select(x => x.Id).ToArrayAsync();
            Assert.Equal(new[] { active.Id }, pending);
            Assert.True(await ExecutionQueueDependencyQuery.ReadCommittedForEntity(db, "AccessRemediationTask", 10).AsNoTracking().BlockingModelOperations().AnyAsync());
            await using var heartbeat = fixture.CreateContext(); using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            Assert.Equal(1, await heartbeat.ExecutionQueueItems.Where(x => x.Id == active.Id).ExecuteUpdateAsync(
                x => x.SetProperty(i => i.LastHeartbeatAt, DateTimeOffset.UtcNow).SetProperty(i => i.ProgressPercent, 47), deadline.Token));
            await tx.RollbackAsync();
        });
    }

    private sealed record Actor(Guid Id, bool ReadOnly = false) : ICurrentSysUserService
    {
        public Guid? SysUserPublicId => Id;
        public string Username => "recovery-admin";
        public IReadOnlyList<string> Roles => ReadOnly ? [SysRoleCodes.ReadOnlyUser] : [SysRoleCodes.IamAdministrator];
        public string IpAddress => ""; public string UserAgent => "Pruebas de recuperación";
        public string CorrelationId => "operational-recovery"; public string RequestPath => ""; public string HttpMethod => "";
    }
}
