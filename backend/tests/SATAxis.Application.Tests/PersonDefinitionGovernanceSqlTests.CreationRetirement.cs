using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

public sealed partial class PersonDefinitionGovernanceSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(true), InlineData(false)]
    public async Task GovernedPersonCreationCanBeFollowedByItsOwnApprovedOrRejectedDeletion(bool approve)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (requester, approver) = await ActorsAsync(db);
        var created = await Creation(db, requester).CreateAsync(new(Input("CADENA"), [], [], [], "Alta de Identidad para probar su baja."));
        Assert.Equal(UseCaseHttpStatus.Created, created.Status);
        var creationReceipt = Assert.IsType<GovernedUpdateReceipt>(created.Value);
        var creationTask = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == creationReceipt.ReconciliationTaskId);
        await RunHandlerAsync(db, creationTask.Id, requester);
        Assert.NotNull((await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        creationTask.Status = ExecutionQueueStatuses.Completed; await db.SaveChangesAsync();
        var person = await db.Persons.SingleAsync();
        db.Add(new ActionGovernancePolicy { Code = "BAJA-PERSONA", Name = "Baja de Persona", EntityType = nameof(Person),
            OperationType = ExecutionOperationTypes.Delete, ExecutionMode = "Governed", Status = "Active",
            RequiredApprovalCount = 1, ApprovalLevels = [new() { UserId = approver.PublicId }] });
        await db.SaveChangesAsync();
        var lifecycle = new FormalOrganizationLifecycleService(db, PartialUpdateSqlFixture.Audit(db), null!, Tasks(db, requester));
        var requested = await lifecycle.DeletePersonAsync(person.PublicId, operationReason: "Baja de Identidad solicitada por prueba.");
        Assert.Equal(UseCaseHttpStatus.Created, requested.Status);
        var deletion = await db.ExecutionQueueItems.SingleAsync(x => x.OperationType == ExecutionOperationTypes.Delete);
        Assert.Equal(ExecutionQueueStatuses.Paused, deletion.Status);
        Assert.False((await db.Persons.IgnoreQueryFilters().AsNoTracking().SingleAsync()).IsDeleted);
        var decisions = Tasks(db, approver);
        Assert.Equal(UseCaseHttpStatus.Ok, (approve ? await decisions.ApproveAsync(deletion.PublicId)
            : await decisions.RejectAsync(deletion.PublicId, new("Conservar la Identidad"))).Status);
        deletion.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        var item = (await new ExecutionQueueService(db).GetByInternalIdAsync(deletion.Id))!;
        var handler = new AccessImpactQueueJobHandler(Impact(db, requester), null!, null!, lifecycle, null!, Assignments(db, requester), null!);
        var context = new ExecutionQueueJobContext(item, QueuePayload.Parse(item.PayloadJson), new QuietRuntime());
        if (approve) await handler.HandleAsync(context, default);
        else await Assert.ThrowsAsync<InvalidOperationException>(() => handler.HandleAsync(context, default));
        await using var verify = fixture.CreateContext();
        Assert.Equal(approve, (await verify.Persons.IgnoreQueryFilters().SingleAsync()).IsDeleted);
        var snapshot = await verify.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == deletion.Id);
        Assert.Equal(approve, snapshot.AppliedAt.HasValue);
        Assert.Equal(approve ? 1 : 0, await verify.AuditLogs.CountAsync(x => x.Action == "Delete" && x.TargetEntityType == nameof(Person)));
        if (approve)
        {
            await handler.HandleAsync(context, default);
            Assert.Equal(snapshot.AppliedAt, (await verify.AccessChangeEntitySnapshots.AsNoTracking().SingleAsync(x => x.ExecutionQueueItemId == deletion.Id)).AppliedAt);
            Assert.Equal(1, await verify.AuditLogs.CountAsync(x => x.Action == "Delete" && x.TargetEntityType == nameof(Person)));
        }
    }
}
