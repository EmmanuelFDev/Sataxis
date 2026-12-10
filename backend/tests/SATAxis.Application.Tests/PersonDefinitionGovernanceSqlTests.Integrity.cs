using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Application.Tests;

public sealed partial class PersonDefinitionGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task RejectingCreationKeepsTheReservationInertAndAllowsResubmittingItsWholeDefinition()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (requester, approver) = await ActorsAsync(db); await PoliciesAsync(db, approver);
        var (pair, _, role) = await CatalogAsync(db);
        var request = new CreateIntegralPersonRequest(Input("REJECT"), [new(pair.PublicId, true, DateTimeOffset.UtcNow, null)], [role.PublicId], [], "Alta de Identidad que podría rechazarse.");
        await Creation(db, requester).CreateAsync(request); var task = await db.ExecutionQueueItems.SingleAsync();
        var originalId = (await db.Persons.IgnoreQueryFilters().SingleAsync()).PublicId;
        Assert.Single(await db.ApprovalWorkflows.ToArrayAsync());
        Assert.Equal(UseCaseHttpStatus.Ok, (await Tasks(db, approver).RejectAsync(task.PublicId, new("Rechazo el guardado completo"))).Status);
        Assert.Equal(0, await db.ApprovalWorkflowDecisions.CountAsync(x => x.Decision == "Approved"));
        Assert.Empty(await db.Persons.ToArrayAsync()); Assert.Empty(await db.PersonOrganizationalAssignments.ToArrayAsync());
        Assert.Empty(await db.PersonAdditionalLaborRoleAssignments.ToArrayAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(() => Creation(db, requester).ApplyByInternalTaskIdAsync(task.Id));
        var retry = await Creation(db, requester).CreateAsync(new(request.Person with { Notes = "Nueva propuesta" }, [], [], [], "Nueva solicitud de alta de Identidad."));
        Assert.Equal(UseCaseHttpStatus.Created, retry.Status);
        var receipt = Assert.IsType<GovernedUpdateReceipt>(retry.Value); Assert.Equal(originalId, receipt.Id);
        Assert.Equal(2, await db.ExecutionQueueItems.CountAsync()); Assert.Single(await db.Persons.IgnoreQueryFilters().ToArrayAsync());
        Assert.Empty(await db.Persons.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task IntegralApplicationRollsBackPersonEveryAssignmentAndAllChildrenThenRetriesOnce()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (pair, _, role) = await CatalogAsync(db);
        await Creation(db).CreateAsync(new(Input("ROLLBACK"), [new(pair.PublicId, true, DateTimeOffset.UtcNow, null)], [role.PublicId], [], "Alta integral para validar reversión."));
        var task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        var reservedVersion = (await db.Persons.IgnoreQueryFilters().AsNoTracking().SingleAsync()).RowVersion;
        await Assert.ThrowsAsync<InvalidOperationException>(() => Creation(db, audit: new FailingApplicationAudit())
            .ApplyByInternalTaskIdAsync(task.Id));
        db.ChangeTracker.Clear();
        Assert.Empty(await db.Persons.ToArrayAsync()); Assert.Empty(await db.PersonOrganizationalAssignments.ToArrayAsync());
        Assert.Empty(await db.PersonAdditionalLaborRoleAssignments.ToArrayAsync()); Assert.Single(await db.ExecutionQueueItems.ToArrayAsync());
        Assert.Equal(reservedVersion, (await db.Persons.IgnoreQueryFilters().SingleAsync()).RowVersion);
        Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        await RunHandlerAsync(db, task.Id); await RunHandlerAsync(db, task.Id);
        Assert.Single(await db.Persons.ToArrayAsync()); Assert.Single(await db.PersonOrganizationalAssignments.ToArrayAsync());
        Assert.Single(await db.PersonAdditionalLaborRoleAssignments.ToArrayAsync()); Assert.Equal(3, await db.ExecutionQueueItems.CountAsync());
        var appliedAudit = await db.AuditLogs.SingleAsync(x => x.Action == "ApplyPersonCreation");
        Assert.Equal("Alta integral para validar reversión.", appliedAudit.Justification);
        using var reasonContext = JsonDocument.Parse(appliedAudit.OperationReasonContextJson);
        Assert.Equal(task.PublicId.ToString(), reasonContext.RootElement.GetProperty("originTaskId").GetString());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task IntegralApplicationAllowsLeaseRenewalAndProgressWithItsBusinessTransactionOpen()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (pair, _, role) = await CatalogAsync(db);
        await Creation(db).CreateAsync(new(Input("ROOTLEASE"), [new(pair.PublicId, true, DateTimeOffset.UtcNow, null)], [role.PublicId], [], "Alta integral para validar avance."));
        var task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            await Creation(db).ApplyByInternalTaskIdAsync(task.Id);
            await using var heartbeat = fixture.CreateContext(); using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            Assert.Equal(1, await heartbeat.ExecutionQueueItems.Where(x => x.Id == task.Id).ExecuteUpdateAsync(update => update
                .SetProperty(x => x.LastHeartbeatAt, DateTimeOffset.UtcNow).SetProperty(x => x.ProgressPercent, 68)
                .SetProperty(x => x.LockedUntil, DateTimeOffset.UtcNow.AddMinutes(10)), timeout.Token));
            await tx.RollbackAsync();
        });
        db.ChangeTracker.Clear(); Assert.Empty(await db.Persons.ToArrayAsync());
        Assert.Empty(await db.PersonOrganizationalAssignments.ToArrayAsync()); Assert.Empty(await db.PersonAdditionalLaborRoleAssignments.ToArrayAsync());
        Assert.Equal(68, (await db.ExecutionQueueItems.SingleAsync()).ProgressPercent);
        Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
    }

    private sealed class FailingApplicationAudit : IAuditWriter
    {
        public Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId, object? oldValues = null, object? newValues = null,
            string result = "Success", string justification = "", CancellationToken cancellationToken = default, string? module = null, string? category = null,
            string? severity = null, string? eventType = null, string? message = null, string? errorCode = null, string? source = null,
            Guid? sysUserPublicIdOverride = null, string? usernameOverride = null)
            => action == "ApplyPersonCreation" ? throw new InvalidOperationException("Fallo de auditoría de aplicación de prueba.") : Task.CompletedTask;
    }
}
