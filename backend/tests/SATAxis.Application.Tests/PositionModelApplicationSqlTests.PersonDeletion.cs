using System.Data;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Application.Tests;

public sealed partial class PositionModelApplicationSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("Identity"), InlineData("Version"), InlineData("Payload"), InlineData("Checkpoint")]
    public async Task PersonDeletionRejectsAnUnrelatedTaskOrChangedApprovedEvidence(string change)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await using var db = fixture.CreateContext();
        var (person, task, requester) = await ApprovedPersonDeletionAsync(db); await RunAsync(db, task);
        var targetId = person.Id;
        await using (var other = fixture.CreateContext())
        {
            if (change == "Identity")
            {
                var unrelated = new Person { EmployeeNumber = "OTRA", FirstName = "Otra", LastName = "Identidad", EmploymentStatus = "Active" };
                other.Add(unrelated); await other.SaveChangesAsync(); targetId = unrelated.Id;
            }
            if (change == "Version") (await other.Persons.SingleAsync()).Notes = "Cambio posterior";
            if (change == "Payload")
            {
                var persisted = await other.ExecutionQueueItems.SingleAsync();
                var payload = JsonNode.Parse(persisted.PayloadJson)!.AsObject(); payload["dryRun"] = true; persisted.PayloadJson = payload.ToJsonString();
            }
            if (change == "Checkpoint") (await other.AccessChangeEntitySnapshots.SingleAsync()).ApplicationCheckpointJson = null;
            await other.SaveChangesAsync();
        }
        await Assert.ThrowsAnyAsync<Exception>(() => Deletions(db, new Actor(requester))
            .ApplyDeletePersonByInternalIdAsync(targetId, task.Id));
        await using var verify = fixture.CreateContext();
        Assert.All(await verify.Persons.IgnoreQueryFilters().ToArrayAsync(), saved => Assert.False(saved.IsDeleted));
        Assert.Equal(change == "Version" ? "Cambio posterior" : "Conservar", (await verify.Persons.SingleAsync(x => x.Id == person.Id)).Notes);
        Assert.Null((await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        Assert.Empty(await verify.AuditLogs.Where(x => x.Action == "Delete").ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PersonDeletionRollsBackAndAllowsWorkerProgressBeforeItsBusinessCommit()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await using var db = fixture.CreateContext();
        var (person, task, requester) = await ApprovedPersonDeletionAsync(db); await RunAsync(db, task);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Deletions(db, new Actor(requester), new FailingAudit())
            .ApplyDeletePersonByInternalIdAsync(person.Id, task.Id));
        await using (var rollback = fixture.CreateContext())
        {
            Assert.False((await rollback.Persons.SingleAsync()).IsDeleted);
            Assert.Null((await rollback.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
            Assert.Empty(await rollback.AuditLogs.Where(x => x.Action == "Delete").ToArrayAsync());
        }
        var duration = System.Diagnostics.Stopwatch.StartNew();
        await SataxisEfTransaction.ExecuteAsync(db, async ct =>
        {
            Assert.Equal(UseCaseHttpStatus.Ok, (await Deletions(db, new Actor(requester)).ApplyDeletePersonByInternalIdAsync(person.Id, task.Id, ct)).Status);
            await AssertProgressAsync(fixture, task.Id);
        }, isolationLevel: IsolationLevel.Serializable);
        output.WriteLine($"Baja de Persona con reserva y progreso independientes antes del commit: {duration.Elapsed.TotalMilliseconds:F0} ms.");
        await using var verify = fixture.CreateContext();
        var saved = await verify.Persons.IgnoreQueryFilters().SingleAsync(); Assert.True(saved.IsDeleted);
        Assert.Equal("Active", saved.EmploymentStatus); Assert.Equal("Conservar", saved.Notes);
        var checkpoint = await verify.AccessChangeEntitySnapshots.SingleAsync(); Assert.NotNull(checkpoint.AppliedAt);
        Assert.Equal(UseCaseHttpStatus.Ok, (await Deletions(db).ApplyDeletePersonByInternalIdAsync(person.Id, task.Id)).Status);
        Assert.Equal(saved.RowVersion, (await verify.Persons.IgnoreQueryFilters().AsNoTracking().SingleAsync()).RowVersion);
        Assert.Equal(checkpoint.AppliedAt, (await verify.AccessChangeEntitySnapshots.AsNoTracking().SingleAsync()).AppliedAt);
        Assert.Equal(1, await verify.AuditLogs.CountAsync(x => x.Action == "Delete"));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ImmediatePersonDeletionCannotBypassAnExistingProfileProposal()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await using var db = fixture.CreateContext();
        var (requester, approver) = await ActorsAsync(db); var person = Assert.IsType<Person>(await DecisionDeletionTargetAsync(db, nameof(Person)));
        db.AddRange(Policy(nameof(Person), ExecutionOperationTypes.UpdateAttributes, approver),
            new ActionGovernancePolicy { Code = "BAJA_DIRECTA", Name = "Baja directa de prueba", EntityType = nameof(Person),
                OperationType = ExecutionOperationTypes.Delete, ExecutionMode = ActionExecutionModes.Immediate, Status = GovernancePolicyStatuses.Active });
        await db.SaveChangesAsync();
        var proposed = new Person { EmployeeNumber = person.EmployeeNumber, FirstName = person.FirstName, LastName = person.LastName,
            Email = person.Email, DocumentNumber = person.DocumentNumber, EmploymentType = person.EmploymentType, EmploymentStatus = person.EmploymentStatus,
            HireDate = person.HireDate, TerminationDate = person.TerminationDate, CompanyId = person.CompanyId, CostCenterId = person.CostCenterId,
            Notes = "Perfil pendiente", RowVersion = person.RowVersion };
        Assert.Equal(UseCaseHttpStatus.Accepted, (await new AccessChangeTaskApplicationService(db, new Actor(requester))
            .UpdatePersonByInternalIdAsync(person.Id, proposed, requestedProperties: ["notes"],
                operationReason: "Conservar una propuesta de perfil antes de intentar eliminar")).Status);
        Assert.Equal(UseCaseHttpStatus.Conflict, (await Deletions(db, new Actor(requester)).DeletePersonAsync(person.PublicId, operationReason: "Validar la baja gobernada de Identidad")).Status);
        await using var verify = fixture.CreateContext();
        Assert.False((await verify.Persons.SingleAsync()).IsDeleted); Assert.Equal("Conservar", (await verify.Persons.SingleAsync()).Notes);
        Assert.Single(await verify.ExecutionQueueItems.ToArrayAsync()); Assert.Single(await verify.ApprovalWorkflows.ToArrayAsync());
        Assert.Null((await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        Assert.Empty(await verify.AuditLogs.Where(x => x.Action == "Delete").ToArrayAsync());
    }

    private static async Task<(Person Person, ExecutionQueueItem Task, SysUser Requester)> ApprovedPersonDeletionAsync(SataxisDbContext db)
    {
        var (requester, approver) = await ActorsAsync(db); var person = Assert.IsType<Person>(await DecisionDeletionTargetAsync(db, nameof(Person)));
        db.Add(Policy(nameof(Person), ExecutionOperationTypes.Delete, approver)); await db.SaveChangesAsync();
        Assert.Equal(UseCaseHttpStatus.Created, (await Deletions(db, new Actor(requester)).DeletePersonAsync(person.PublicId, operationReason: "Validar la baja gobernada de Identidad")).Status);
        var task = await db.ExecutionQueueItems.SingleAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await new AccessChangeTaskApplicationService(db, new Actor(approver)).ApproveAsync(task.PublicId)).Status);
        return (person, task, requester);
    }
}
