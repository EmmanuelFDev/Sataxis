using System.Data;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Application.Tests;

public sealed partial class PersonAttributeGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task RecoveredFailedPersonProposalAllowsANewProfileChange()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var person = NewPerson("RECOVERED"); db.Add(person); await db.SaveChangesAsync();
        var failed = new ExecutionQueueItem
        {
            JobType = ExecutionQueueTypes.FormalOrganizationLifecycle,
            EntityType = nameof(Person),
            EntityId = person.Id,
            EntitySequence = 1,
            OperationType = ExecutionOperationTypes.UpdateAttributes,
            Status = ExecutionQueueStatuses.Failed,
            ResultJson = "{\"error\":\"Fallo histórico conservado\"}",
        };
        db.Add(failed); await db.SaveChangesAsync();
        failed.ResultJson = OperationalRecoveryMetadata.Record(failed.ResultJson, new(
            OperationalRecoveryMetadata.CurrentVersion,
            failed.PublicId,
            Guid.NewGuid(),
            DateTimeOffset.UtcNow,
            "Permitir un cambio nuevo conservando la incidencia.",
            ExecutionQueueStatuses.Failed,
            true));
        failed.WaitingReasonCode = OperationalRecoveryMetadata.WaitingReasonCode;
        await db.SaveChangesAsync();
        await ExplicitGovernanceTestPolicies.ImmediateAsync(db, nameof(Person));

        var proposed = Copy(person); proposed.Notes = "Cambio posterior a la recuperación";
        var result = await Tasks(db).UpdatePersonByInternalIdAsync(person.Id, proposed, requestedProperties: ["notes"]);

        Assert.Equal(UseCaseHttpStatus.Ok, result.Status);
        db.ChangeTracker.Clear();
        Assert.Equal("Cambio posterior a la recuperación", (await db.Persons.SingleAsync()).Notes);
        Assert.Equal(ExecutionQueueStatuses.Failed, (await db.ExecutionQueueItems.SingleAsync()).Status);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ProfileApplicationRollsBackPersonLinkedUserAndCheckpointWhenAuditFailsThenRetriesOnce()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var person = NewPerson("ROLLBACK"); db.Add(person); await db.SaveChangesAsync();
        var user = new SysUser { Username = "vinculado", PersonId = person.Id, Email = person.Email, DisplayName = person.FullName };
        db.Add(user); await db.SaveChangesAsync(); var userVersion = user.RowVersion.ToArray();
        var proposed = Copy(person); proposed.FirstName = "Nuevo"; proposed.Email = "nuevo@example.invalid";
        await Tasks(db).UpdatePersonByInternalIdAsync(person.Id, proposed);
        var task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        var auditCount = await db.AuditLogs.CountAsync();
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Formal(db, new FailingAudit()).ApplyPersonProfileByInternalTaskIdAsync(task.Id));
        Assert.Equal("Fallo de auditoría de prueba.", error.Message);
        db.ChangeTracker.Clear();
        Assert.Equal(person.RowVersion, (await db.Persons.SingleAsync()).RowVersion);
        Assert.Equal(userVersion, (await db.SysUsers.SingleAsync()).RowVersion);
        Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        Assert.Equal(auditCount, await db.AuditLogs.CountAsync());
        await Formal(db).ApplyPersonProfileByInternalTaskIdAsync(task.Id);
        await Formal(db).ApplyPersonProfileByInternalTaskIdAsync(task.Id);
        db.ChangeTracker.Clear();
        Assert.Equal("Nuevo", (await db.Persons.SingleAsync()).FirstName);
        Assert.Equal("nuevo@example.invalid", (await db.SysUsers.SingleAsync()).Email);
        Assert.Equal("Nuevo Prueba", (await db.SysUsers.SingleAsync()).DisplayName);
        Assert.Equal(auditCount + 1, await db.AuditLogs.CountAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ConcurrentPersonEditBlocksTheWholeApprovedProfileWithoutOverwritingEitherRecord()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var person = NewPerson("VERSION"); db.Add(person); await db.SaveChangesAsync();
        var proposed = Copy(person); proposed.Notes = "Propuesta";
        await Tasks(db).UpdatePersonByInternalIdAsync(person.Id, proposed);
        var task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await using (var other = fixture.CreateContext())
        {
            var current = await other.Persons.SingleAsync(); current.FirstName = "Cambio concurrente"; await other.SaveChangesAsync();
        }
        await Assert.ThrowsAsync<ResourceVersionConflictException>(() => Formal(db).ApplyPersonProfileByInternalTaskIdAsync(task.Id));
        db.ChangeTracker.Clear();
        Assert.Equal("Cambio concurrente", (await db.Persons.SingleAsync()).FirstName);
        Assert.Equal("", (await db.Persons.SingleAsync()).Notes);
        Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ProfileApplicationAndPendingChecksAllowHeartbeatWithTheBusinessTransactionStillOpen()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var person = NewPerson("HEARTBEAT"); db.Add(person); await db.SaveChangesAsync();
        var proposed = Copy(person); proposed.Notes = "Aplicación temporal";
        await Tasks(db).UpdatePersonByInternalIdAsync(person.Id, proposed);
        var task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            await Formal(db).ApplyPersonProfileByInternalTaskIdAsync(task.Id);
            var pending = await db.Persons.AsNoTracking().SingleAsync(); pending.Notes = "No reemplazar";
            Assert.Equal(UseCaseHttpStatus.Conflict, (await Tasks(db).UpdatePersonByInternalIdAsync(person.Id, pending)).Status);
            await using var heartbeat = fixture.CreateContext(); using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            Assert.Equal(1, await heartbeat.ExecutionQueueItems.Where(x => x.Id == task.Id).ExecuteUpdateAsync(update => update
                .SetProperty(x => x.LastHeartbeatAt, DateTimeOffset.UtcNow).SetProperty(x => x.ProgressPercent, 63)
                .SetProperty(x => x.LockedUntil, DateTimeOffset.UtcNow.AddMinutes(10)), deadline.Token));
            await tx.RollbackAsync();
        });
        db.ChangeTracker.Clear();
        Assert.Equal("", (await db.Persons.SingleAsync()).Notes);
        Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        Assert.Equal(63, (await db.ExecutionQueueItems.SingleAsync()).ProgressPercent);
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task JointProfileAndStateApplicationAllowsHeartbeatWithBothApprovedFlowsAndItsTransactionOpen(bool activate)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (requester, approver, person) = await SeedAsync(db, activate);
        var proposed = Copy(person); proposed.FirstName = "Propuesta conjunta"; proposed.EmploymentStatus = activate ? "Active" : "Inactive";
        var requested = await Tasks(db, requester).UpdatePersonByInternalIdAsync(person.Id, proposed,
            operationReason: "Validar la propuesta gobernada de Identidad", canManageLinkedUser: true);
        Assert.Equal(UseCaseHttpStatus.Accepted, requested.Status);
        var task = await db.ExecutionQueueItems.SingleAsync();
        foreach (var flow in await db.ApprovalWorkflows.OrderBy(x => x.Id).ToArrayAsync())
            Assert.Equal(UseCaseHttpStatus.Ok, (await Tasks(db, approver).ApproveAsync(task.PublicId, new("Apruebo alcance", flow.PublicId))).Status);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            await ApplyStateAsync(db, task, activate);
            await using var heartbeat = fixture.CreateContext(); using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            Assert.Equal(1, await heartbeat.ExecutionQueueItems.Where(x => x.Id == task.Id).ExecuteUpdateAsync(update => update
                .SetProperty(x => x.LastHeartbeatAt, DateTimeOffset.UtcNow).SetProperty(x => x.ProgressPercent, 74), deadline.Token));
            await tx.RollbackAsync();
        });
        db.ChangeTracker.Clear();
        Assert.Equal("Original", (await db.Persons.SingleAsync()).FirstName);
        Assert.Equal(person.EmploymentStatus, (await db.Persons.SingleAsync()).EmploymentStatus);
        Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        Assert.Equal(74, (await db.ExecutionQueueItems.SingleAsync()).ProgressPercent);
        Assert.All(await db.ApprovalWorkflows.ToArrayAsync(), flow => Assert.Equal("Approved", flow.Status));
    }

    private sealed class FailingAudit : IAuditWriter
    {
        public Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId, object? oldValues = null, object? newValues = null,
            string result = "Success", string justification = "", CancellationToken cancellationToken = default, string? module = null, string? category = null,
            string? severity = null, string? eventType = null, string? message = null, string? errorCode = null, string? source = null,
            Guid? sysUserPublicIdOverride = null, string? usernameOverride = null) => throw new InvalidOperationException("Fallo de auditoría de prueba.");
    }
}
