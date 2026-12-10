using System.Data;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class TemporaryPrimaryMovementSqlTests
{
    [LiveSqlServerTheory, InlineData("Late"), InlineData("Immediate"), InlineData("Superseded"), InlineData("ChangedComposition"),
        InlineData("ChangedDestination"), InlineData("NewAccount"), InlineData("MissingBindings"), InlineData("RevertedParent"),
        InlineData("CancelReturn"), InlineData("CancelClosure"), InlineData("LateCancelClosure"), Trait("Category", "LiveConnector")]
    public Task ManualReturnKeepsItsOwnAuthorityActualDateAndOriginalPhysicalTargets(string scenario)
        => VerifyManualReturnAuthorityAsync(scenario, false);

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task SupersededManualReturnEvent194KeepsOneNoEffectFactWithoutRepeatingAccess()
        => VerifyManualReturnAuthorityAsync("Superseded", true);

    private async Task VerifyManualReturnAuthorityAsync(string scenario, bool verifyEvents)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); var seed = await SeedAsync(fixture);
        // El reloj simula una solicitud y su ejecución ya vencidas; sólo se consulta autoridad, sin operaciones externas.
        var replan = scenario is "CancelReturn" or "CancelClosure" or "LateCancelClosure";
        var clock = new MovementClock(DateTimeOffset.UtcNow.AddHours(replan ? 0 : -2));
        await using var db = fixture.CreateContext(); var source = await db.PersonOrganizationalAssignments.SingleAsync();
        var noticeUsers = verifyEvents ? await AddNoticeRecipientsAsync(db, source.PersonId) : [];
        var sourcePair = await db.OrganizationUnitPositions.SingleAsync(x => x.Id == source.OrganizationUnitPositionId);
        var targetPair = await db.OrganizationUnitPositions.SingleAsync(x => x.PublicId == seed.Target);
        var permissions = await TemporalAssignmentSqlCatalog.AddPermissionsAsync(db, 4);
        var roles = Enumerable.Range(0, 3).Select(i => new LaborRole { Code = "VUELTA-" + i, Name = "Rol " + i }).ToArray();
        db.AddRange(roles); await db.SaveChangesAsync();
        db.AddRange(new PositionLaborRole { PositionId = sourcePair.PositionId, LaborRoleId = roles[0].Id },
            new PositionLaborRole { PositionId = targetPair.PositionId, LaborRoleId = roles[1].Id });
        for (var i = 0; i < roles.Length; i++) db.Add(new LaborRoleTechnicalPermissionRequirement { LaborRoleId = roles[i].Id, TechnicalPermissionId = permissions[i].Id });
        var account = new Account { Username = "vuelta-original", PersonId = source.PersonId, TechnicalPlatformId = (await db.TechnicalPlatforms.SingleAsync()).Id };
        db.Add(account); await db.SaveChangesAsync();
        var start = clock.Now.AddMinutes(10); var temporary = scenario == "Superseded" || replan;
        Assert.Equal(UseCaseHttpStatus.Created, (await Service(db, clock).MoveAsync(source.PublicId,
            new(seed.Target, start, temporary, temporary ? start.AddHours(3) : null, Convert.ToBase64String(source.RowVersion), Reason: "Movimiento original"))).Status);
        var originalId = await RunningAsync(db, ExecutionOperationTypes.Move);
        Assert.Equal(UseCaseHttpStatus.Ok, (await Service(db, clock).ApplyMovementByInternalIdAsync(source.Id, originalId)).Status);
        await CompleteContinuationCommandAsync(db, originalId, completeTransitions: false);
        var forward = await db.ExecutionQueueItems.Where(x => x.ParentExecutionQueueItemId == originalId).OrderBy(x => x.AvailableAt).FirstAsync();
        await new ExecutionQueueService(db).CompleteByInternalIdAsync(forward.Id, new(true, "{}", string.Empty));
        clock.Now = start.AddMinutes(1);
        // Este Rol no existía en la ida: la nueva vuelta debe capturarlo por su propia definición.
        db.Add(new PositionLaborRole { PositionId = sourcePair.PositionId, LaborRoleId = roles[2].Id }); await db.SaveChangesAsync();
        var movement = await db.PersonOrganizationalMovements.SingleAsync(); var requested = clock.Now.AddMinutes(10);
        Assert.Equal(UseCaseHttpStatus.Created, (await Service(db, clock).CancelMovementAsync(movement.PublicId,
            new(Convert.ToBase64String(movement.RowVersion), "Vuelta aprobada", scenario == "Immediate" ? null : requested))).Status);
        var queueId = await ClaimContinuationCommandAsync(db, ExecutionOperationTypes.UpdateAttributes);
        await db.ExecutionQueueItems.Where(x => x.Id == queueId).ExecuteUpdateAsync(x => x.SetProperty(p => p.CreatedAt, clock.Now.AddSeconds(-1)));
        var root = await db.ExecutionQueueItems.SingleAsync(x => x.Id == queueId); await db.Entry(root).ReloadAsync();
        if (verifyEvents) { root.RequestedBySysUserId = noticeUsers[0].Id; await db.SaveChangesAsync(); }
        var worker = root.LockedByWorkerName; var countBefore = await db.ExecutionQueueItems.CountAsync();
        var originalTarget = await db.PersonOrganizationalAssignments.AsNoTracking().SingleAsync(x => x.Id == movement.TargetAssignmentId);
        if (scenario == "ChangedComposition") db.Add(new LaborRoleTechnicalPermissionRequirement { LaborRoleId = roles[2].Id, TechnicalPermissionId = permissions[3].Id });
        else if (scenario == "ChangedDestination") (await db.TechnicalAccessResources.SingleAsync()).ExternalReference = "OTRO-DESTINO";
        else if (scenario == "MissingBindings")
        {
            var result = JsonNode.Parse(root.ResultJson)!.AsObject(); result.Remove(TemporalAccessDestinationBinding.ResultProperty); root.ResultJson = result.ToJsonString();
        }
        Account? laterAccount = null;
        if (scenario == "NewAccount") { laterAccount = new Account { Username = "cuenta-posterior", PersonId = source.PersonId, TechnicalPlatformId = account.TechnicalPlatformId }; db.Add(laterAccount); }
        await db.SaveChangesAsync();
        clock.Now = replan ? clock.Now.AddMinutes(1) : scenario == "Superseded" ? movement.RequestedReturnAt!.Value.AddMinutes(1)
            : scenario == "Immediate" ? clock.Now.AddMinutes(1) : requested.AddMinutes(1);
        if (scenario is "ChangedComposition" or "MissingBindings")
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Service(db, clock).ApplyPlanCancellationByInternalIdAsync(movement.TargetAssignmentId, queueId));
            Assert.Contains(scenario == "ChangedComposition" ? "composición" : "destinos", error.Message);
            db.ChangeTracker.Clear(); Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == queueId)).AppliedAt);
            Assert.Equal(originalTarget.ValidTo, (await db.PersonOrganizationalAssignments.SingleAsync(x => x.Id == movement.TargetAssignmentId)).ValidTo);
            Assert.Equal(countBefore, await db.ExecutionQueueItems.CountAsync()); return;
        }
        await SataxisEfTransaction.ExecuteAsync(db, async ct =>
        {
            Assert.Equal(UseCaseHttpStatus.Ok, (await Service(db, clock).ApplyPlanCancellationByInternalIdAsync(movement.TargetAssignmentId, queueId, ct)).Status);
            await using var progress = fixture.CreateContext(); progress.Database.SetCommandTimeout(5);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8)); var queue = new ExecutionQueueService(progress);
            await queue.HeartbeatByInternalIdAsync(queueId, worker, TimeSpan.FromMinutes(5), timeout.Token);
            Assert.NotNull(await queue.UpdateOwnedProgressByInternalIdAsync(queueId, worker, TimeSpan.FromMinutes(5),
                new(55, 0, 1, "Transacción de retorno todavía abierta", "vuelta"), timeout.Token)); return true;
        }, isolationLevel: IsolationLevel.Serializable);
        db.ChangeTracker.Clear(); var applied = await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == queueId); Assert.NotNull(applied.AppliedAt);
        if (replan)
        {
            var manualChild = await db.ExecutionQueueItems.SingleAsync(x => x.ParentExecutionQueueItemId == queueId);
            var manualPeriodId = manualChild.EntityId!.Value;
            await CompleteContinuationCommandAsync(db, queueId, completeTransitions: false);
            var target = await db.PersonOrganizationalAssignments.SingleAsync(x => x.Id == movement.TargetAssignmentId);
            if (scenario != "CancelReturn") await CloseMovementPositionAsync(db, clock, target, requested.AddMinutes(-1), immediate: false);
            movement = await db.PersonOrganizationalMovements.SingleAsync();
            if (scenario == "CancelReturn") Assert.Equal(UseCaseHttpStatus.Created, (await Service(db, clock).CancelMovementAsync(movement.PublicId,
                new(Convert.ToBase64String(movement.RowVersion), "Cancelar la vuelta manual"))).Status);
            else
            {
                await db.Entry(target).ReloadAsync();
                Assert.Equal(UseCaseHttpStatus.Created, (await Service(db, clock).CancelClosureAsync(target.PublicId,
                    new(Convert.ToBase64String(target.RowVersion), "Conservar la vuelta autorizada"))).Status);
            }
            var nextId = await ClaimContinuationCommandAsync(db, ExecutionOperationTypes.UpdateAttributes);
            var noticeHashBefore = AccessChangeTaskApprovalState.ComputePayloadHash((await db.ExecutionQueueItems.SingleAsync(x => x.Id == nextId)).PayloadJson);
            if (scenario == "LateCancelClosure") clock.Now = requested.AddMinutes(1);
            var beforeCancellation = await db.PersonOrganizationalAssignments.AsNoTracking().SingleAsync(x => x.Id == target.Id);
            var cancellation = await Service(db, clock).ApplyPlanCancellationByInternalIdAsync(target.Id, nextId);
            if (scenario == "LateCancelClosure")
            {
                // Esta finalización sí ocurrió: cancelar ahora reescribiría historia; la excepción de vuelta tardía no la alcanza.
                Assert.Equal(UseCaseHttpStatus.Conflict, cancellation.Status);
                db.ChangeTracker.Clear();
                Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == nextId)).AppliedAt);
                Assert.Equal(beforeCancellation.RowVersion, (await db.PersonOrganizationalAssignments.SingleAsync(x => x.Id == target.Id)).RowVersion);
                Assert.False(await db.ExecutionQueueItems.AnyAsync(x => x.ParentExecutionQueueItemId == nextId)); return;
            }
            Assert.Equal(UseCaseHttpStatus.Ok, cancellation.Status);
            db.ChangeTracker.Clear();
            Assert.Equal(ExecutionQueueStatuses.Cancelled, (await db.ExecutionQueueItems.SingleAsync(x => x.Id == manualChild.Id)).Status);
            Assert.True((await db.PersonOrganizationalAssignments.IgnoreQueryFilters().SingleAsync(x => x.Id == manualPeriodId)).IsDeleted);
            var next = await db.ExecutionQueueItems.SingleAsync(x => x.ParentExecutionQueueItemId == nextId);
            var scope = PolicyAccessReconciliationCheckpoint.Read(next.ResultJson)!.PersonScopes[source.PersonId];
            Assert.True(scope.ReconcileAccountSelection);
            Assert.Equal(new[] { permissions[0].Id, permissions[2].Id }.Order(), scope.GrantTechnicalPermissionIds!.Order());
            var expectedAt = scenario == "CancelReturn" ? movement.RequestedReturnAt!.Value : requested;
            var noticeTask = await db.ExecutionQueueItems.SingleAsync(x => x.Id == nextId);
            var noticeContext = (await OrganizationalNoticeMetadata.ReadAppliedAsync(db, noticeTask, default))!;
            Assert.Equal(expectedAt, noticeContext.RestoredReturnAt);
            Assert.Equal(expectedAt, noticeContext.RestoredValidTo);
            Assert.Equal(noticeHashBefore, AccessChangeTaskApprovalState.ComputePayloadHash(noticeTask.PayloadJson));
            Assert.Equal(expectedAt, (await db.PersonOrganizationalAssignments.SingleAsync(x => x.Id == next.EntityId)).ValidFrom);
            Assert.Equal(expectedAt, (await db.PersonOrganizationalAssignments.SingleAsync(x => x.Id == target.Id)).ValidTo);
            Assert.Empty(await db.ApprovalWorkflows.ToArrayAsync()); return;
        }
        if (scenario == "Superseded")
        {
            using var outcome = JsonDocument.Parse(applied.ApplicationCheckpointJson ?? "{}"); Assert.True(outcome.RootElement.GetProperty("returnSuperseded").GetBoolean());
            Assert.Equal(originalTarget.ValidTo, (await db.PersonOrganizationalAssignments.SingleAsync(x => x.Id == movement.TargetAssignmentId)).ValidTo);
            Assert.Equal(countBefore, await db.ExecutionQueueItems.CountAsync()); Assert.True(await db.AuditLogs.AnyAsync(x => x.Action == "SupersededReturn"));
            if (verifyEvents)
            {
                var fact = Assert.Single(await db.NotificationOccurrences.Where(x => x.SourceId == root.PublicId
                    && x.Kind == SATAxis.Application.Notifications.OrganizationalNoticeContext.Kind).ToArrayAsync());
                Assert.StartsWith("Solicitud de retorno sin efecto", fact.Title);
                Assert.Equal("Information", fact.Severity);
                Assert.Equal(noticeUsers.Select(x => x.Id).OrderBy(x => x), await db.UserNotifications
                    .Where(x => x.NotificationOccurrenceId == fact.Id).Select(x => x.RecipientSysUserId).OrderBy(x => x).ToArrayAsync());
                Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
            }
        }
        else
        {
            var child = await db.ExecutionQueueItems.SingleAsync(x => x.ParentExecutionQueueItemId == queueId); child.Status = ExecutionQueueStatuses.Running;
            await db.SaveChangesAsync(); var scope = PolicyAccessReconciliationCheckpoint.Read(child.ResultJson)!.PersonScopes[source.PersonId];
            Assert.True(scope.ReconcileAccountSelection);
            Assert.Equal(new[] { permissions[0].Id, permissions[2].Id }.Order(), scope.GrantTechnicalPermissionIds!.Order());
            Assert.Equal(new[] { account.Id }, scope.AccountIds!);
            Assert.Equal(clock.Now, (await db.PersonOrganizationalAssignments.SingleAsync(x => x.Id == child.EntityId)).ValidFrom);
            if (scenario == "RevertedParent") { applied.RevertedAt = clock.Now; await db.SaveChangesAsync(); }
            var approver = new SysUser { Username = "aprobador-retorno", Email = "aprobador-retorno@example.invalid" };
            db.Add(approver); await db.SaveChangesAsync();
            db.Add(new AccessGovernancePolicy { Code = "RETORNO", Name = "Aprobación independiente del acceso", Status = "Active",
                RequiredApprovalCount = 1, ApprovalLevels = [new ApprovalLevelDefinition { UserId = approver.PublicId }] });
            await db.SaveChangesAsync();
            var accessPolicy = await new AccessGovernancePolicyService(db).ResolveForTechnicalPermissionAsync(permissions[2].Id, "Grant");
            Assert.Equal(1, accessPolicy.RequiredApprovalCount);
            Assert.Equal(approver.PublicId, Assert.Single(accessPolicy.ApprovalLevels!).UserId);
            if (laterAccount is not null) Assert.DoesNotContain(laterAccount.Id, scope.AccountIds!);
        }
        if (scenario != "RevertedParent")
        {
            var count = await db.ExecutionQueueItems.CountAsync(); var again = await Service(db, clock).ApplyPlanCancellationByInternalIdAsync(movement.TargetAssignmentId, queueId);
            Assert.Equal(UseCaseHttpStatus.Ok, again.Status); Assert.Equal(count, await db.ExecutionQueueItems.CountAsync());
            using var result = JsonDocument.Parse(JsonSerializer.Serialize(again.Value));
            Assert.True(result.RootElement.GetProperty("alreadyApplied").GetBoolean());
            if (scenario == "Superseded") Assert.False(result.RootElement.GetProperty("applied").GetBoolean());
        }
        if (verifyEvents)
        {
            await new ExecutionQueueService(db).CompleteByInternalIdAsync(queueId, new(true));
            Assert.Single(await db.NotificationOccurrences.Where(x => x.SourceId == root.PublicId
                && x.Kind == SATAxis.Application.Notifications.OrganizationalNoticeContext.Kind).ToArrayAsync());
        }
        Assert.Empty(await db.ApprovalWorkflows.ToArrayAsync());
    }
}
