using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class TemporaryPrimaryMovementSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task GovernedTemporaryClosureCancelsAndRecoversOnlyItsFutureReturn() => VerifyMovementClosureAsync(false, false);

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task ImmediateTemporaryClosureCancelsAndRecoversOnlyItsFutureReturn() => VerifyMovementClosureAsync(true, false);

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task GovernedClosureCancelsAndRecoversScheduledManualReturn() => VerifyMovementClosureAsync(false, true);

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task ImmediateClosureCancelsAndRecoversScheduledManualReturn() => VerifyMovementClosureAsync(true, true);

    private static async Task VerifyMovementClosureAsync(bool immediate, bool manualReturn)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        var clock = new MovementClock(DateTimeOffset.UtcNow);
        await ApplyMovementForScheduledReturnAsync(fixture, clock, seed.Target, temporary: !manualReturn);
        if (manualReturn) await ScheduleReturnAsync(fixture, clock, clock.Now.AddHours(3));
        var end = clock.Now.AddHours(1);
        long returnId;
        DateTimeOffset returnAt;
        await using (var db = fixture.CreateContext())
        {
            var movement = await db.PersonOrganizationalMovements.SingleAsync();
            returnId = movement.ReturnAssignmentId!.Value;
            var target = await db.PersonOrganizationalAssignments.SingleAsync(x => x.Id == movement.TargetAssignmentId);
            returnAt = target.ValidTo!.Value;
            await CloseMovementPositionAsync(db, clock, target, end, immediate);
        }
        await using (var db = fixture.CreateContext())
        {
            var movement = await db.PersonOrganizationalMovements.SingleAsync();
            var target = await db.PersonOrganizationalAssignments.SingleAsync(x => x.Id == movement.TargetAssignmentId);
            Assert.Equal(end, target.ValidTo);
            Assert.Equal(PersonOrganizationalAssignmentClosureReasons.ManualClosure, target.ClosureReason);
            Assert.Equal(target.ValidFrom, (await db.PersonOrganizationalAssignments.SingleAsync(x => x.Id == movement.SourceAssignmentId)).ValidTo);
            Assert.True((await db.PersonOrganizationalAssignments.IgnoreQueryFilters().SingleAsync(x => x.Id == returnId)).IsDeleted);
            Assert.Empty(await db.PersonOrganizationalAssignments.Where(x => x.ValidFrom <= returnAt
                && (!x.ValidTo.HasValue || x.ValidTo > returnAt)).ToArrayAsync());
            var cancelled = await db.ExecutionQueueItems.SingleAsync(x => x.EntityId == returnId
                && x.JobType == ExecutionQueueTypes.AccessModelReconciliation);
            Assert.Equal(ExecutionQueueStatuses.Cancelled, cancelled.Status);
            Assert.Equal(ExecutionQueueStatuses.Completed, (await db.ExecutionQueueItems.SingleAsync(x =>
                x.ParentExecutionQueueItemId == movement.PreparationQueueItemId && x.EntityId == target.Id)).Status);
            var dto = Assert.Single(await Service(db, clock).GetMovementsAsync(seed.Person));
            Assert.True(dto.ReturnCancelledByClosure); Assert.Null(dto.EffectiveReturnAt);
            Assert.False(dto.CanCancelReturn); Assert.False(dto.CanCompensate); Assert.False(dto.HasReturned);
            Assert.Equal(UseCaseHttpStatus.Created, (await Service(db, clock).CancelClosureAsync(target.PublicId,
                new(Convert.ToBase64String(target.RowVersion), "Conservar el plan original"))).Status);
            var queueId = await ClaimContinuationCommandAsync(db, ExecutionOperationTypes.UpdateAttributes);
            Assert.Equal(UseCaseHttpStatus.Ok, (await Service(db, clock).ApplyPlanCancellationByInternalIdAsync(target.Id, queueId)).Status);
            Assert.Equal(UseCaseHttpStatus.Ok, (await Service(db, clock).ApplyPlanCancellationByInternalIdAsync(target.Id, queueId)).Status);
            await CompleteContinuationCommandAsync(db, queueId, completeTransitions: false);
        }
        await using var verification = fixture.CreateContext();
        var persisted = await verification.PersonOrganizationalMovements.SingleAsync();
        Assert.NotEqual(returnId, persisted.ReturnAssignmentId);
        Assert.True((await verification.PersonOrganizationalAssignments.IgnoreQueryFilters().SingleAsync(x => x.Id == returnId)).IsDeleted);
        var restored = await verification.PersonOrganizationalAssignments.SingleAsync(x => x.Id == persisted.ReturnAssignmentId);
        Assert.Equal(returnAt, restored.ValidFrom);
        Assert.Equal(persisted.SourceAssignmentId, restored.ContinuationOfAssignmentId);
        Assert.Equal(returnAt, (await verification.PersonOrganizationalAssignments.SingleAsync(x => x.Id == persisted.TargetAssignmentId)).ValidTo);
        var transition = Assert.Single(await verification.ExecutionQueueItems.Where(x => x.Status == ExecutionQueueStatuses.Scheduled).ToArrayAsync());
        Assert.Equal(restored.Id, transition.EntityId);
        Assert.Equal(returnAt, transition.AvailableAt);
        Assert.False(Assert.Single(await Service(verification, clock).GetMovementsAsync(seed.Person)).ReturnCancelledByClosure);
    }

    private static async Task CloseMovementPositionAsync(SataxisDbContext db, MovementClock clock,
        PersonOrganizationalAssignment target, DateTimeOffset end, bool immediate)
    {
        if (immediate)
        {
            db.ActionGovernancePolicies.Add(new ActionGovernancePolicy { Code = "CLOSE", Name = "Cierre inmediato",
                EntityType = nameof(Person), OperationType = ExecutionOperationTypes.RemoveOrganizationalAssignment,
                ExecutionMode = ActionExecutionModes.Immediate, RequiredApprovalCount = 0, Status = GovernancePolicyStatuses.Active });
            await db.SaveChangesAsync();
        }
        var response = await Service(db, clock).CloseAsync(target.PublicId, new(end, "Finalización durante el movimiento"));
        // La configuración histórica Immediate no reemplaza el modo de producto.
        Assert.True(response.Status == UseCaseHttpStatus.Created, System.Text.Json.JsonSerializer.Serialize(response.Value));
        // La solicitud no modifica todavía ni el destino ni el retorno.
        Assert.NotEqual(end, target.ValidTo);
        var queueId = await ClaimContinuationCommandAsync(db, ExecutionOperationTypes.Delete);
        Assert.Equal(UseCaseHttpStatus.Ok, (await Service(db, clock).ApplyCloseByInternalIdAsync(target.Id, end, queueId)).Status);
        Assert.Equal(UseCaseHttpStatus.Ok, (await Service(db, clock).ApplyCloseByInternalIdAsync(target.Id, end, queueId)).Status);
        await CompleteContinuationCommandAsync(db, queueId, completeTransitions: false);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task TemporaryClosureRemovesPositionAccessWithoutRestoringOriginOrTouchingOtherSources()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        var clock = new MovementClock(DateTimeOffset.UtcNow);
        long[] permissions;
        long personId;
        await using (var db = fixture.CreateContext())
        {
            var source = await db.PersonOrganizationalAssignments.SingleAsync();
            personId = source.PersonId;
            var sourcePair = await db.OrganizationUnitPositions.SingleAsync(x => x.Id == source.OrganizationUnitPositionId);
            var targetPair = await db.OrganizationUnitPositions.SingleAsync(x => x.PublicId == seed.Target);
            permissions = (await TemporalAssignmentSqlCatalog.AddPermissionsAsync(db, 5)).Select(x => x.Id).ToArray();
            var roles = Enumerable.Range(0, 3).Select(i => new LaborRole { Code = $"CLOSE-{i}", Name = $"Rol {i}" }).ToArray();
            var secondaryPosition = new Position { Code = "CLOSE-SECONDARY", Name = "Secundaria" };
            db.AddRange(roles); db.Add(secondaryPosition);
            await db.SaveChangesAsync();
            var secondaryPair = new OrganizationUnitPosition { OrganizationUnitId = sourcePair.OrganizationUnitId, PositionId = secondaryPosition.Id };
            db.AddRange(secondaryPair,
                new PositionLaborRole { PositionId = sourcePair.PositionId, LaborRoleId = roles[0].Id },
                new PositionLaborRole { PositionId = targetPair.PositionId, LaborRoleId = roles[1].Id },
                new PositionLaborRole { PositionId = secondaryPosition.Id, LaborRoleId = roles[2].Id },
                new LaborRoleTechnicalPermissionRequirement { LaborRoleId = roles[0].Id, TechnicalPermissionId = permissions[0] },
                new LaborRoleTechnicalPermissionRequirement { LaborRoleId = roles[1].Id, TechnicalPermissionId = permissions[1] },
                new LaborRoleTechnicalPermissionRequirement { LaborRoleId = roles[1].Id, TechnicalPermissionId = permissions[2] },
                new LaborRoleTechnicalPermissionRequirement { LaborRoleId = roles[2].Id, TechnicalPermissionId = permissions[2] },
                new LaborRoleTechnicalPermissionRequirement { LaborRoleId = roles[2].Id, TechnicalPermissionId = permissions[3] });
            await db.SaveChangesAsync();
            db.Add(new PersonOrganizationalAssignment { PersonId = personId, OrganizationUnitPositionId = secondaryPair.Id,
                ValidFrom = clock.Now.AddDays(-1) });
            await db.SaveChangesAsync();
        }
        await ApplyMovementForScheduledReturnAsync(fixture, clock, seed.Target, temporary: true);
        DateTimeOffset returnAt;
        await using (var db = fixture.CreateContext())
        {
            var movement = await db.PersonOrganizationalMovements.SingleAsync();
            returnAt = movement.RequestedReturnAt!.Value;
            var target = await db.PersonOrganizationalAssignments.SingleAsync(x => x.Id == movement.TargetAssignmentId);
            await CloseMovementPositionAsync(db, clock, target, clock.Now, immediate: false);
        }
        await using var verification = fixture.CreateContext();
        foreach (var at in new[] { clock.Now, returnAt, returnAt.AddDays(1) })
        {
            var expected = (await new EffectiveAccessCalculationService(verification).CalculateAsync(personId, at))!
                .Permissions.Where(x => x.Expected).Select(x => x.AccessId).Order();
            Assert.Equal(new[] { permissions[2], permissions[3] }.Order(), expected);
        }
        var removal = await verification.ExecutionQueueItems.SingleAsync(x => x.JobType == ExecutionQueueTypes.AccessModelReconciliation
            && x.OperationType == ExecutionOperationTypes.RemoveRelation);
        var scope = PolicyAccessReconciliationCheckpoint.Read(removal.ResultJson)!.PersonScopes[personId];
        Assert.Equal(new[] { permissions[1], permissions[2] }.Order(), scope.RemovedTechnicalPermissionIds!.Order());
        Assert.Empty(scope.GrantTechnicalPermissionIds!);
        Assert.DoesNotContain(permissions[0], scope.TechnicalPermissionIds);
        Assert.DoesNotContain(permissions[3], scope.TechnicalPermissionIds);
        Assert.DoesNotContain(permissions[4], scope.TechnicalPermissionIds);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task WorkerClaimWinsAgainstConcurrentTemporaryClosureWithoutPartialChanges()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        var clock = new MovementClock(DateTimeOffset.UtcNow);
        await ApplyMovementForScheduledReturnAsync(fixture, clock, seed.Target, temporary: true);
        long closureId, transitionId, targetId;
        var end = clock.Now.AddHours(1);
        await using (var db = fixture.CreateContext())
        {
            var movement = await db.PersonOrganizationalMovements.SingleAsync();
            var target = await db.PersonOrganizationalAssignments.SingleAsync(x => x.Id == movement.TargetAssignmentId);
            targetId = target.Id;
            transitionId = (await db.ExecutionQueueItems.SingleAsync(x => x.EntityId == movement.ReturnAssignmentId
                && x.JobType == ExecutionQueueTypes.AccessModelReconciliation)).Id;
            Assert.Equal(UseCaseHttpStatus.Created, (await Service(db, clock).CloseAsync(target.PublicId, new(end, "Finalización concurrente"))).Status);
            closureId = await ClaimContinuationCommandAsync(db, ExecutionOperationTypes.Delete);
        }
        var gate = new ClosureReadGate();
        await using var closing = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options).AddInterceptors(gate).Options);
        await using var claim = fixture.CreateContext();
        var applying = Service(closing, clock).ApplyCloseByInternalIdAsync(targetId, end, closureId);
        await gate.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        try
        {
            Assert.Equal(1, await claim.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE sataxis.ExecutionQueueItem SET Status=N'Running' WHERE Id={transitionId} AND Status=N'Scheduled'"));
        }
        finally { gate.Release.TrySetResult(); }
        Assert.Contains("ejecutándose", (await Assert.ThrowsAsync<InvalidOperationException>(() => applying)).Message);
        await using var verification = fixture.CreateContext();
        var persisted = await verification.PersonOrganizationalMovements.SingleAsync();
        Assert.Equal(persisted.RequestedReturnAt, (await verification.PersonOrganizationalAssignments.SingleAsync(x => x.Id == targetId)).ValidTo);
        Assert.True(await verification.PersonOrganizationalAssignments.AnyAsync(x => x.Id == persisted.ReturnAssignmentId));
        Assert.Null((await verification.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == closureId)).AppliedAt);
        Assert.Equal(ExecutionQueueStatuses.Running, (await verification.ExecutionQueueItems.SingleAsync(x => x.Id == transitionId)).Status);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task TemporaryClosureFailureRollsBackReturnAndAllowsSafeRetry()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        var clock = new MovementClock(DateTimeOffset.UtcNow);
        await ApplyMovementForScheduledReturnAsync(fixture, clock, seed.Target, temporary: true);
        var end = clock.Now.AddHours(1);
        long queueId, targetId, returnId;
        await using (var db = fixture.CreateContext())
        {
            var movement = await db.PersonOrganizationalMovements.SingleAsync();
            targetId = movement.TargetAssignmentId; returnId = movement.ReturnAssignmentId!.Value;
            var target = await db.PersonOrganizationalAssignments.SingleAsync(x => x.Id == targetId);
            Assert.Equal(UseCaseHttpStatus.Created, (await Service(db, clock).CloseAsync(target.PublicId, new(end, "Finalización con reintento"))).Status);
            queueId = await ClaimContinuationCommandAsync(db, ExecutionOperationTypes.Delete);
            var service = new PersonOrganizationalAssignmentLifecycleService(db, new ClosureFailingAudit(),
                new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser()), clock);
            Assert.Contains("simulado", (await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.ApplyCloseByInternalIdAsync(targetId, end, queueId))).Message);
        }
        await using (var verification = fixture.CreateContext())
        {
            var movement = await verification.PersonOrganizationalMovements.SingleAsync();
            Assert.True(await verification.PersonOrganizationalAssignments.AnyAsync(x => x.Id == returnId));
            Assert.Equal(movement.RequestedReturnAt, (await verification.PersonOrganizationalAssignments.SingleAsync(x => x.Id == targetId)).ValidTo);
            Assert.Equal(ExecutionQueueStatuses.Scheduled, (await verification.ExecutionQueueItems.SingleAsync(x => x.EntityId == returnId)).Status);
            Assert.Null((await verification.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == queueId)).AppliedAt);
            Assert.Equal(UseCaseHttpStatus.Ok, (await Service(verification, clock).ApplyCloseByInternalIdAsync(targetId, end, queueId)).Status);
            Assert.Equal(UseCaseHttpStatus.Ok, (await Service(verification, clock).ApplyCloseByInternalIdAsync(targetId, end, queueId)).Status);
        }
        await using var persisted = fixture.CreateContext();
        Assert.True((await persisted.PersonOrganizationalAssignments.IgnoreQueryFilters().SingleAsync(x => x.Id == returnId)).IsDeleted);
        Assert.Single(await persisted.ExecutionQueueItems.Where(x => x.ParentExecutionQueueItemId == queueId).ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task TemporaryClosureRejectsChangedReturnAndExpiredApprovalWithoutCancellingAnything()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        var clock = new MovementClock(DateTimeOffset.UtcNow);
        await ApplyMovementForScheduledReturnAsync(fixture, clock, seed.Target, temporary: true);
        long queueId, targetId;
        var end = clock.Now.AddHours(1);
        await using (var db = fixture.CreateContext())
        {
            var movement = await db.PersonOrganizationalMovements.SingleAsync();
            targetId = movement.TargetAssignmentId;
            var target = await db.PersonOrganizationalAssignments.SingleAsync(x => x.Id == targetId);
            Assert.Equal(UseCaseHttpStatus.Created, (await Service(db, clock).CloseAsync(target.PublicId, new(end, "Propuesta anterior al cambio"))).Status);
            queueId = await ClaimContinuationCommandAsync(db, ExecutionOperationTypes.Delete);
            var returning = await db.PersonOrganizationalAssignments.SingleAsync(x => x.Id == movement.ReturnAssignmentId);
            returning.ValidTo = returning.ValidFrom.AddDays(1);
            await db.SaveChangesAsync();
        }
        await using (var db = fixture.CreateContext())
        {
            Assert.Equal(UseCaseHttpStatus.Conflict, (await Service(db, clock).ApplyCloseByInternalIdAsync(targetId, end, queueId)).Status);
            clock.Now = (await db.PersonOrganizationalMovements.SingleAsync()).RequestedReturnAt!.Value;
            Assert.Equal(UseCaseHttpStatus.Conflict, (await Service(db, clock).ApplyCloseByInternalIdAsync(targetId, end, queueId)).Status);
        }
        await using var verification = fixture.CreateContext();
        var persisted = await verification.PersonOrganizationalMovements.SingleAsync();
        Assert.Equal(3, await verification.PersonOrganizationalAssignments.CountAsync());
        Assert.Equal(persisted.RequestedReturnAt, (await verification.PersonOrganizationalAssignments.SingleAsync(x => x.Id == targetId)).ValidTo);
        Assert.Null((await verification.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == queueId)).AppliedAt);
        Assert.DoesNotContain(await verification.ExecutionQueueItems.ToArrayAsync(), x => x.Status == ExecutionQueueStatuses.Cancelled);
    }

    private sealed class ClosureFailingAudit : IAuditWriter
    {
        public Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId,
            object? oldValues = null, object? newValues = null, string result = "Success", string justification = "",
            CancellationToken cancellationToken = default, string? module = null, string? category = null,
            string? severity = null, string? eventType = null, string? message = null, string? errorCode = null,
            string? source = null, Guid? sysUserPublicIdOverride = null, string? usernameOverride = null)
            => throw new InvalidOperationException("Fallo de auditoría simulado después de retirar el retorno.");
    }

    private sealed class ClosureReadGate : DbCommandInterceptor
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (Started.TrySetResult()) await Release.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
            return result;
        }
    }
}
