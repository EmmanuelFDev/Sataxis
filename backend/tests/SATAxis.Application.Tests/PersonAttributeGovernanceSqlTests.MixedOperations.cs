using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class PersonAttributeGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task MixedApprovalAndDispatchKeepOneAtomicPersonProposal()
    {
        // Una sola base aislada para las 14 combinaciones; cada propuesta usa su propia Identidad.
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver, _) = await SeedAsync(db, false);
        var caseNumber = 0;
        foreach (var deactivation in new[] { 0, 1 })
        foreach (var attributes in new[] { 0, 1 })
        foreach (var mode in new[] { WorkerDispatchModes.Manual, WorkerDispatchModes.AutomaticAfterApproval })
        foreach (var reject in deactivation + attributes == 0 ? new[] { false } : new[] { false, true })
        {
            var caseName = $"Desactivar={deactivation}; Atributos={attributes}; Despacho={mode}; Rechazar={reject}";
            try
            {
                db.ChangeTracker.Clear();
                var policies = await db.ActionGovernancePolicies.Where(policy => policy.EntityType == nameof(Person)).ToArrayAsync();
                foreach (var policy in policies)
                {
                    policy.RequiredApprovalCount = policy.OperationType == "Deactivate" ? deactivation : attributes;
                    policy.ApprovalLevels = policy.RequiredApprovalCount == 0 ? [] : [new() { UserId = approver.PublicId }];
                }
                var key = WorkerDispatchParameterKeys.ForGroup(WorkerDispatchGroups.AccessModelChange);
                var parameter = await db.SystemParameters.SingleOrDefaultAsync(item => item.Key == key);
                if (parameter is null) db.Add(new SystemParameter { Key = key, Value = mode }); else parameter.Value = mode;
                var person = NewPerson("MIX-" + ++caseNumber);
                db.Add(person); await db.SaveChangesAsync();
                var original = Copy(person); var input = Copy(person);
                input.Notes = "Descripción combinada"; input.EmploymentStatus = "Inactive";
                var requested = await Tasks(db, requester).UpdatePersonByInternalIdAsync(person.Id, input, operationReason: "Validar la propuesta gobernada de Identidad");
                Assert.Equal(UseCaseHttpStatus.Accepted, requested.Status);
                var task = await db.ExecutionQueueItems.AsNoTracking().SingleAsync(item => item.EntityType == nameof(Person) && item.EntityId == person.Id);
                AssertPersonUnchanged(await db.Persons.AsNoTracking().SingleAsync(item => item.Id == person.Id), original);
                var decisions = Tasks(db, approver);
                var flows = await db.ApprovalWorkflows.AsNoTracking().Where(flow => flow.SourceType == "Model" && flow.SourceId == task.PublicId && flow.IsCurrent)
                    .OrderBy(flow => flow.OperationType).ToArrayAsync();
                Assert.Equal(deactivation + attributes, flows.Length);
                var pending = await ProposalSummary(db, person);
                Assert.Equal(task.PublicId, pending.TaskId);
                Assert.Equal(2, pending.OperationApprovals.Count);
                foreach (var operation in pending.OperationApprovals)
                    Assert.Equal(operation.RequiredApprovalCount == 0 ? "NotRequired" : "Pending", operation.Status);

                // Con dos flujos, la primera aprobación no aplica ni habilita el despacho.
                if (flows.Length > 1)
                {
                    Assert.Equal(UseCaseHttpStatus.Ok, (await decisions.ApproveAsync(task.PublicId, new("Primer flujo", flows[0].PublicId))).Status);
                    var partial = await ProposalSummary(db, person);
                    Assert.Single(partial.OperationApprovals, item => item.Status == "Approved");
                    Assert.Single(partial.OperationApprovals, item => item.Status == "Pending");
                    AssertPersonUnchanged(await db.Persons.AsNoTracking().SingleAsync(item => item.Id == person.Id), original);
                    var early = await decisions.ApplyNowAsync(new([task.PublicId]));
                    Assert.InRange((int)early.Status, 400, 499);
                    await Assert.ThrowsAsync<InvalidOperationException>(() => ApplyStateAsync(db, task, false));
                    db.ChangeTracker.Clear();
                }

                if (reject)
                {
                    var remaining = flows[^1];
                    Assert.Equal(UseCaseHttpStatus.Ok, (await decisions.RejectAsync(task.PublicId, new("Rechazo de la propuesta", remaining.PublicId))).Status);
                    db.ChangeTracker.Clear();
                    Assert.Equal(ExecutionQueueStatuses.Rejected, (await db.ExecutionQueueItems.AsNoTracking().SingleAsync(item => item.Id == task.Id)).Status);
                    AssertPersonUnchanged(await db.Persons.AsNoTracking().SingleAsync(item => item.Id == person.Id), original);
                    Assert.Null((await db.AccessChangeEntitySnapshots.AsNoTracking().SingleAsync(item => item.ExecutionQueueItemId == task.Id && item.EntityType == nameof(Person))).AppliedAt);
                    Assert.InRange((int)(await decisions.ApplyNowAsync(new([task.PublicId]))).Status, 400, 499);
                    await Assert.ThrowsAsync<InvalidOperationException>(() => ApplyStateAsync(db, task, false));
                    Assert.Empty(await GovernedOperationSummaryQuery.LatestByEntityAsync(db, nameof(Person), new Dictionary<long, Guid> { [person.Id] = person.PublicId }));
                    continue;
                }

                if (flows.Length > 0)
                    Assert.Equal(UseCaseHttpStatus.Ok, (await decisions.ApproveAsync(task.PublicId, new("Último flujo", flows[^1].PublicId))).Status);
                db.ChangeTracker.Clear();
                var authorized = await ProposalSummary(db, person);
                Assert.All(authorized.OperationApprovals, item => Assert.Equal(item.RequiredApprovalCount == 0 ? "NotRequired" : "Approved", item.Status));
                AssertPersonUnchanged(await db.Persons.AsNoTracking().SingleAsync(item => item.Id == person.Id), original);
                if (mode == WorkerDispatchModes.Manual)
                {
                    Assert.Equal("WaitingManual", authorized.PresentationState);
                    Assert.Equal(WorkerDispatchStatuses.WaitingManual, authorized.WorkerDispatch?.Status);
                    Assert.InRange((int)(await decisions.ApplyNowAsync(new([task.PublicId]))).Status, 200, 299);
                }
                else
                {
                    Assert.Equal("Queued", authorized.PresentationState);
                    Assert.Equal(WorkerDispatchStatuses.Queued, authorized.WorkerDispatch?.Status);
                }
                task = await db.ExecutionQueueItems.AsNoTracking().SingleAsync(item => item.Id == task.Id);
                Assert.Equal(ExecutionQueueStatuses.Queued, task.Status);
                // Ejecutar el aplicador real sólo después de comprobar la admisión a la cola.
                await ApplyStateAsync(db, task, false);
                db.ChangeTracker.Clear();
                var applied = await db.Persons.AsNoTracking().SingleAsync(item => item.Id == person.Id);
                Assert.Equal("Descripción combinada", applied.Notes); Assert.Equal("Inactive", applied.EmploymentStatus);
            }
            catch (Exception error)
            {
                throw new Xunit.Sdk.XunitException(caseName + Environment.NewLine + error);
            }
        }
        Assert.Equal(14, caseNumber);
    }

    private static void AssertPersonUnchanged(Person actual, Person original)
    {
        Assert.Equal(original.Notes, actual.Notes); Assert.Equal(original.EmploymentStatus, actual.EmploymentStatus);
        Assert.Equal(original.RowVersion, actual.RowVersion);
    }
    private static async Task<GovernedOperationSummaryDto> ProposalSummary(SataxisDbContext db, Person person)
    {
        var result = await GovernedOperationSummaryQuery.LatestByEntityAsync(db, nameof(Person), new Dictionary<long, Guid> { [person.Id] = person.PublicId });
        return Assert.Single(result[person.Id]);
    }
}
