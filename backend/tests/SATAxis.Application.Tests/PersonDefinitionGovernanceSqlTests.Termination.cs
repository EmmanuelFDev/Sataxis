using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class PersonDefinitionGovernanceSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false)] [InlineData(true)]
    public async Task DefinitiveDepartureCancelsTheCanonicalFutureAssignmentContinuation(bool deleteIdentity)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (pair, _, _) = await CatalogAsync(db); var person = Existing("PROGRAMADA");
        db.Add(person); await db.SaveChangesAsync();
        var requestedAssignment = await Assignments(db).CreateAsync(new(person.PublicId, pair.PublicId, true,
            DateTimeOffset.UtcNow.AddDays(2), null, OperationReason: "Asignación futura de prueba"));
        Assert.True((int)requestedAssignment.Status < 400);
        var creation = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == nameof(Person));
        await RunHandlerAsync(db, creation.Id);
        await new ExecutionQueueService(db).CompleteByInternalIdAsync(creation.Id, new(true, "{}"));
        var assignment = await db.PersonOrganizationalAssignments.SingleAsync();
        var continuation = await db.ExecutionQueueItems.SingleAsync(x => x.ParentExecutionQueueItemId == creation.Id);
        Assert.Equal(ExecutionQueueStatuses.Scheduled, continuation.Status);
        var lifecycle = new FormalOrganizationLifecycleService(db, PartialUpdateSqlFixture.Audit(db), null!, Tasks(db));
        if (deleteIdentity)
        {
            var deletion = await lifecycle.DeletePersonAsync(person.PublicId, operationReason: "Eliminar la Identidad programada");
            Assert.True((int)deletion.Status < 400, System.Text.Json.JsonSerializer.Serialize(deletion.Value));
            var task = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == nameof(Person) && x.OperationType == ExecutionOperationTypes.Delete);
            Assert.Equal(UseCaseHttpStatus.Ok, (await Tasks(db).ApplyNowAsync(new([task.PublicId]))).Status);
            var claimed = await new ExecutionQueueService(db).ClaimNextAsync("worker-cierre-programado", TimeSpan.FromMinutes(5));
            Assert.True(claimed is not null, System.Text.Json.JsonSerializer.Serialize(await db.ExecutionQueueItems.AsNoTracking()
                .Select(x => new { x.Id, x.Status, x.JobType, x.EntityType, x.EntityId, x.WaitingForExecutionQueueItemId, x.WaitingReasonCode, x.ProgressMessage }).ToArrayAsync()));
            Assert.Equal(task.Id, claimed.Id);
            Assert.Equal(UseCaseHttpStatus.Ok, (await lifecycle.ApplyDeletePersonByInternalIdAsync(person.Id, task.Id)).Status);
        }
        else
        {
            var proposal = await db.Persons.AsNoTracking().SingleAsync(x => x.Id == person.Id);
            proposal.EmploymentStatus = "Terminated"; proposal.TerminationDate = DateTimeOffset.UtcNow.AddDays(-1);
            var termination = await Tasks(db).UpdatePersonByInternalIdAsync(person.Id, proposal, operationReason: "Baja de la Identidad programada");
            Assert.True((int)termination.Status < 400, System.Text.Json.JsonSerializer.Serialize(termination.Value));
            var task = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == nameof(Person) && x.OperationType == ExecutionOperationTypes.Deactivate);
            Assert.Equal(UseCaseHttpStatus.Ok, (await Tasks(db).ApplyNowAsync(new([task.PublicId]))).Status);
            var claimed = await new ExecutionQueueService(db).ClaimNextAsync("worker-cierre-programado", TimeSpan.FromMinutes(5));
            Assert.NotNull(claimed); Assert.Equal(task.Id, claimed.Id);
            await Impact(db).ApplyPersonAgileLifecycleByInternalIdAsync(person.Id, ExecutionOperationTypes.Deactivate, task.Id);
        }
        db.ChangeTracker.Clear();
        Assert.True((await db.PersonOrganizationalAssignments.IgnoreQueryFilters().SingleAsync(x => x.Id == assignment.Id)).IsDeleted);
        var cancelled = await db.ExecutionQueueItems.SingleAsync(x => x.Id == continuation.Id);
        Assert.Equal(ExecutionQueueStatuses.Cancelled, cancelled.Status);
        Assert.Equal(continuation.PayloadJson, cancelled.PayloadJson);
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("started")] [InlineData("unknown")] [InlineData("profile")]
    public async Task TerminalContinuationExceptionDoesNotAuthorizeOtherEditsOrStartedAndUnknownWork(string kind)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (pair, _, _) = await CatalogAsync(db); var person = Existing("NO-OMITIR"); db.Add(person); await db.SaveChangesAsync();
        await Assignments(db).CreateAsync(new(person.PublicId, pair.PublicId, true,
            DateTimeOffset.UtcNow.AddDays(2), null, OperationReason: "Preparar una asignación futura"));
        var creation = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == nameof(Person));
        await RunHandlerAsync(db, creation.Id);
        await new ExecutionQueueService(db).CompleteByInternalIdAsync(creation.Id, new(true, "{}"));
        var continuation = await db.ExecutionQueueItems.SingleAsync(x => x.ParentExecutionQueueItemId == creation.Id);
        if (kind == "started") { continuation.Attempts = 1; continuation.StartedAt = DateTimeOffset.UtcNow; }
        if (kind == "unknown") continuation.RequestSource = "Origen sin contrato";
        await db.SaveChangesAsync();
        if (kind == "profile")
        {
            var input = await db.Persons.AsNoTracking().SingleAsync(x => x.Id == person.Id); input.Notes = "No aplicar";
            await Assert.ThrowsAsync<ResourceVersionConflictException>(() => Tasks(db).UpdatePersonByInternalIdAsync(person.Id, input));
        }
        else
        {
            var lifecycle = new FormalOrganizationLifecycleService(db, PartialUpdateSqlFixture.Audit(db), null!, Tasks(db));
            await Assert.ThrowsAsync<ResourceVersionConflictException>(() => lifecycle.DeletePersonAsync(person.PublicId));
        }
        db.ChangeTracker.Clear();
        Assert.False((await db.PersonOrganizationalAssignments.SingleAsync()).IsDeleted);
        Assert.Equal(ExecutionQueueStatuses.Scheduled, (await db.ExecutionQueueItems.SingleAsync(x => x.Id == continuation.Id)).Status);
        Assert.Equal(2, await db.ExecutionQueueItems.CountAsync());
    }
}
