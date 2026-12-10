using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class TemporaryPrimaryMovementSqlTests
{
    [LiveSqlServerTheory, InlineData(true), InlineData(false), Trait("Category", "LiveSqlServer")]
    public async Task ExclusionCutoverSerializesCancellationAndActivationAtTheExactStart(bool cancelWins)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        var start = DateTimeOffset.UtcNow.AddDays(2);
        long cancelledPlanId;
        long destinationId;
        long personId;
        long excludedId;
        long keptId;
        await using (var setup = fixture.CreateContext())
        {
            var source = await setup.PersonOrganizationalAssignments.SingleAsync();
            var destination = await setup.OrganizationUnitPositions.SingleAsync(x => x.PublicId == seed.Target);
            personId = source.PersonId;
            var permissions = await TemporalAssignmentSqlCatalog.AddPermissionsAsync(setup, 2);
            excludedId = permissions[0].Id;
            keptId = permissions[1].Id;
            var role = new LaborRole { Code = "INICIO-199", Name = "Rol de destino" };
            setup.Add(role);
            await setup.SaveChangesAsync();
            setup.Add(new PositionLaborRole { PositionId = destination.PositionId, LaborRoleId = role.Id });
            foreach (var permission in permissions)
                setup.Add(new LaborRoleTechnicalPermissionRequirement { LaborRoleId = role.Id, TechnicalPermissionId = permission.Id });
            await setup.SaveChangesAsync();

            var preview = await new PersonAccessExclusionService(setup, PartialUpdateSqlFixture.Audit(setup)).PreviewAsync(
                new(seed.Person, "Position", OrganizationUnitPositionId: seed.Target, ValidFrom: start), default);
            var select = new AccessExclusionSelection([new("TechnicalPermission", permissions[0].PublicId)], "Excluir desde el inicio", preview.Version);
            var staged = await Service(setup).MoveAsync(source.PublicId, new(seed.Target, start, RowVersion: Convert.ToBase64String(source.RowVersion),
                Reason: "Movimiento para comprobar el corte", Exclusions: select));
            Assert.Equal(UseCaseHttpStatus.Created, staged.Status);
            var root = await RunningAsync(setup, ExecutionOperationTypes.Move);
            Assert.Equal(UseCaseHttpStatus.Ok, (await Service(setup).ApplyMovementByInternalIdAsync(source.Id, root)).Status);
            var preparation = await setup.ExecutionQueueItems.SingleAsync(x => x.Id == root);
            preparation.Status = ExecutionQueueStatuses.Completed;
            await setup.SaveChangesAsync();

            var plan = await setup.PersonOrganizationalMovements.SingleAsync();
            destinationId = plan.TargetAssignmentId;
            var untilStart = new MovementClock(start.AddTicks(-1));
            Assert.Empty(await AccessExclusionRules.AtAsync(setup, personId, untilStart.GetUtcNow(), default));
            var cancel = await Service(setup, untilStart).CancelMovementAsync(plan.PublicId,
                new(Convert.ToBase64String(plan.RowVersion), "Cancelar antes del inicio"));
            Assert.Equal(UseCaseHttpStatus.Created, cancel.Status);
            cancelledPlanId = await RunningAsync(setup, ExecutionOperationTypes.UpdateAttributes);
        }

        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var ct = deadline.Token;
        await using var cancelDb = fixture.CreateContext();
        await using var activationDb = fixture.CreateContext();
        await cancelDb.Database.OpenConnectionAsync(ct);
        await activationDb.Database.OpenConnectionAsync(ct);
        async Task<int> ActivateAsync(CancellationToken token)
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(activationDb, token);
            await PersonFunctionPolicyPersistence.AcquirePersonAsync(activationDb, personId, token);
            await AccessExclusionRules.ConsolidateAsync(activationDb, personId, start, token);
            return (await AccessExclusionRules.AtAsync(activationDb, personId, start, token)).Count;
        }

        Task<int> ActivateInTransactionAsync() =>
            SataxisEfTransaction.ExecuteAsync(activationDb, ActivateAsync, ct, IsolationLevel.Serializable);
        Task<UseCaseResponse> ApplyCancellationAsync(CancellationToken token) => Service(cancelDb,
            new MovementClock(cancelWins ? start.AddTicks(-1) : start)).ApplyPlanCancellationByInternalIdAsync(destinationId, cancelledPlanId, token);

        int active;
        UseCaseResponse response;
        if (cancelWins)
        {
            Task<int>? activation = null;
            response = await SataxisEfTransaction.ExecuteAsync(cancelDb, async token =>
            {
                await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(cancelDb, token);
                activation = ActivateInTransactionAsync();
                await WaitForCutoverReservationAsync(fixture, activationDb, token);
                return await ApplyCancellationAsync(token);
            }, ct, IsolationLevel.Serializable);
            active = await activation!;
        }
        else
        {
            Task<UseCaseResponse>? cancellation = null;
            active = await SataxisEfTransaction.ExecuteAsync(activationDb, async token =>
            {
                await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(activationDb, token);
                cancellation = ApplyCancellationAsync(ct);
                await WaitForCutoverReservationAsync(fixture, cancelDb, token);
                return await ActivateAsync(token);
            }, ct, IsolationLevel.Serializable);
            response = await cancellation!;
        }
        Assert.Equal(cancelWins ? UseCaseHttpStatus.Ok : UseCaseHttpStatus.Conflict, response.Status);
        Assert.Equal(cancelWins ? 0 : 1, active);
        await using var read = fixture.CreateContext();
        var stored = await read.PersonAccessExclusions.IgnoreQueryFilters().SingleAsync(ct);
        Assert.Null(stored.PendingPositionAssignmentId);
        Assert.Equal(cancelWins, stored.IsDeleted);
        Assert.Equal(cancelWins, (await read.PersonOrganizationalMovements.SingleAsync(ct)).CancelledAt.HasValue);
        var expected = await new EffectiveAccessCalculationService(read).CalculateAsync(personId, start, ct);
        Assert.DoesNotContain(expected!.Permissions, p => p.AccessId == excludedId && p.Expected);
        Assert.Equal(!cancelWins, expected.Permissions.Any(p => p.AccessId == keptId && p.Expected));
        var transition = await read.ExecutionQueueItems.SingleAsync(x => x.EntityId == destinationId
            && x.JobType == ExecutionQueueTypes.AccessModelReconciliation, ct);
        Assert.Equal(cancelWins ? ExecutionQueueStatuses.Cancelled : ExecutionQueueStatuses.Scheduled, transition.Status);
        Assert.Empty(await read.AccessRemediationTasks.ToArrayAsync(ct));
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task FormalMovementReconciliationOmitsExcludedGrantAndRecipient()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var movement = await SeedRecipientMovementAsync(fixture, automaticExistingLink: true, directTarget: true);
        await using var db = fixture.CreateContext();
        var target = await db.OrganizationUnitPositions.SingleAsync(x => x.Id == movement.Target.OrganizationUnitPositionId);
        db.Add(new PersonAccessExclusion
        {
            PersonId = movement.Person.Id,
            OrganizationUnitId = target.OrganizationUnitId,
            PositionId = target.PositionId,
            TechnicalPermissionId = movement.TargetPermission.Id,
            PendingPositionAssignmentId = movement.Target.Id,
            Reason = "Exclusión preparada para el inicio"
        });
        await db.SaveChangesAsync();

        Assert.Contains(movement.TargetPermission.Id, movement.Scope.GrantTechnicalPermissionIds!);
        var result = await RecipientService(db).ReconcilePolicyAccountsByInternalIdAsync(movement.Person.Id,
            "Reconciliar al inicio del movimiento", internalOriginExecutionQueueItemId: movement.OriginId,
            reconciliationScope: movement.Scope);
        Assert.Empty(result.Issues);
        Assert.Equal(1, result.GeneratedTasks);
        db.ChangeTracker.Clear();
        var task = await db.AccessRemediationTasks.SingleAsync();
        Assert.Equal(movement.SourcePermission.Id, task.TechnicalPermissionId);
        Assert.Equal("GovernedPermissionRevoke", task.RemediationType);
        Assert.False(await db.ApplicationConnectorAccountRecipients.AnyAsync(x => x.BusinessApplicationConnectorId == movement.TargetRelation.Id));
        Assert.Null((await db.PersonAccessExclusions.SingleAsync()).PendingPositionAssignmentId);
    }

    private static async Task WaitForCutoverReservationAsync(PartialUpdateSqlFixture fixture, SataxisDbContext waiting, CancellationToken ct)
    {
        var session = ((SqlConnection)waiting.Database.GetDbConnection()).ServerProcessId;
        await using var monitor = fixture.CreateContext();
        await using var connection = new SqlConnection(monitor.Database.GetConnectionString());
        await connection.OpenAsync(ct);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sys.dm_tran_locks WHERE resource_database_id=DB_ID() AND resource_type='APPLICATION' AND request_session_id=@session AND request_status='WAIT';";
        command.Parameters.AddWithValue("@session", session);
        while ((int)(await command.ExecuteScalarAsync(ct))! == 0)
            await Task.Delay(25, ct);
    }
}
