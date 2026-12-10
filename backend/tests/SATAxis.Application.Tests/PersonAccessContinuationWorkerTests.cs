using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

public sealed class PersonAccessContinuationWorkerTests
{
    // InMemory sólo acredita el despacho y la validación de la fotografía.
    // La reconciliación relacional del paquete se prueba en TemporaryPrimaryMovementSqlTests.
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PersonAccessContinuationUsesFrozenPopulationAndDoesNotApplyPayloadState()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var person = new Person { EmployeeNumber = "CONT-PROPIA", FirstName = "Persona", LastName = "Propia", EmploymentStatus = "Active" };
        var other = new Person { EmployeeNumber = "CONT-AJENA", FirstName = "Persona", LastName = "Ajena", EmploymentStatus = "Active" };
        db.AddRange(person, other);
        await db.SaveChangesAsync();
        var row = new ExecutionQueueItem
        {
            QueueName = ExecutionQueueNames.IamAccess, JobType = ExecutionQueueTypes.AccessModelReconciliation,
            OperationType = ExecutionOperationTypes.UpdateAttributes, EntityType = nameof(Person), EntityId = person.Id,
            Status = ExecutionQueueStatuses.Running,
            PayloadJson = JsonSerializer.Serialize(new { entityType = nameof(Person), entityId = person.Id,
                personIds = new[] { person.Id, other.Id }, afterJson = "{\"EmploymentStatus\":\"Inactive\"}" }),
            ResultJson = new PolicyAccessReconciliationCheckpoint(nameof(Person), person.Id,
                new Dictionary<long, PolicyAccessReconciliationScope> { [person.Id] = PolicyAccessReconciliationScope.Empty }).Write("{}")
        };
        db.Add(row);
        await db.SaveChangesAsync();
        var queue = new ExecutionQueueService(db);
        var item = (await queue.GetByInternalIdAsync(row.Id))!;
        var lifecycle = new FormalOrganizationLifecycleService(db, PartialUpdateSqlFixture.Audit(db), null!, null!);
        var handler = new AccessImpactQueueJobHandler(null!, null!, null!, lifecycle, null!, null!, null!, executionQueue: queue);
        await handler.HandleAsync(new(item, QueuePayload.Parse(item.PayloadJson), new Runtime()), default);
        var child = Assert.Single(await db.ExecutionQueueItems.AsNoTracking()
            .Where(candidate => candidate.ParentExecutionQueueItemId == row.Id).ToArrayAsync());
        var request = JsonSerializer.Deserialize<AccessModelPersonReconciliationRequest>(child.PayloadJson)!;
        Assert.Equal(person.Id, request.PersonId);
        Assert.Equal(AccessModelPersonReconciliationOperations.ReconcileAccess, request.Operation);
        Assert.NotNull(request.ReconciliationScope);
        Assert.False(request.ReconciliationScope.HasTechnicalTargets);
        Assert.Equal("Active", (await db.Persons.AsNoTracking().SingleAsync(candidate => candidate.Id == person.Id)).EmploymentStatus);
    }

    [Theory]
    [InlineData("Ausente")]
    [InlineData("OtraPersona")]
    [InlineData("PoblacionAmpliada")]
    [InlineData("OtraEntidad")]
    [InlineData("OtroId")]
    [InlineData("OtroJob")]
    [InlineData("PayloadAjeno")]
    public async Task PersonAccessContinuationRejectsMissingOrForeignScopeBeforeDispatch(string invalidScope)
    {
        await using var db = Database();
        var person = new Person { EmployeeNumber = "CONT-1", FirstName = "Persona", LastName = "Prueba" };
        db.Add(person);
        await db.SaveChangesAsync();
        var scopes = new Dictionary<long, PolicyAccessReconciliationScope> { [person.Id] = PolicyAccessReconciliationScope.Empty };
        if (invalidScope == "OtraPersona") scopes = new() { [person.Id + 1] = PolicyAccessReconciliationScope.Empty };
        if (invalidScope == "PoblacionAmpliada") scopes[person.Id + 1] = PolicyAccessReconciliationScope.Empty;
        var checkpoint = new PolicyAccessReconciliationCheckpoint(
            invalidScope == "OtraEntidad" ? nameof(Account) : nameof(Person),
            invalidScope == "OtroId" ? person.Id + 1 : person.Id, scopes);
        var row = new ExecutionQueueItem
        {
            QueueName = ExecutionQueueNames.IamAccess,
            JobType = invalidScope == "OtroJob" ? ExecutionQueueTypes.PermissionModelApplication : ExecutionQueueTypes.AccessModelReconciliation,
            OperationType = ExecutionOperationTypes.UpdateAttributes, EntityType = nameof(Person), EntityId = person.Id,
            Status = ExecutionQueueStatuses.Running,
            PayloadJson = JsonSerializer.Serialize(new { entityType = nameof(Person),
                entityId = invalidScope == "PayloadAjeno" ? person.Id + 1 : person.Id, personIds = new[] { person.Id } }),
            ResultJson = invalidScope == "Ausente" ? "{}" : checkpoint.Write("{}")
        };
        db.Add(row);
        await db.SaveChangesAsync();
        var queue = new ExecutionQueueService(db);
        var item = (await queue.GetByInternalIdAsync(row.Id))!;
        var handler = new AccessImpactQueueJobHandler(null!, null!, null!, null!, null!, null!, null!, executionQueue: queue);
        await Assert.ThrowsAsync<InvalidOperationException>(() => handler.HandleAsync(
            new(item, QueuePayload.Parse(item.PayloadJson), new Runtime()), default));
        Assert.False(await db.ExecutionQueueItems.AnyAsync(child => child.ParentExecutionQueueItemId == row.Id));
    }

    [Theory]
    [InlineData(ExecutionOperationTypes.Activate)]
    [InlineData(ExecutionOperationTypes.Deactivate)]
    public async Task PersonStateWorkKeepsItsStateAndActivationGuards(string operation)
    {
        await using var db = Database();
        var person = new Person { EmployeeNumber = "ESTADO-1", FirstName = "Persona", LastName = "Prueba" };
        db.Add(person);
        await db.SaveChangesAsync();
        var row = new ExecutionQueueItem
        {
            QueueName = ExecutionQueueNames.IamAccess, JobType = ExecutionQueueTypes.AccessModelReconciliation,
            OperationType = operation, EntityType = nameof(Person), EntityId = person.Id, Status = ExecutionQueueStatuses.Running,
            PayloadJson = JsonSerializer.Serialize(new { entityType = nameof(Person), entityId = person.Id,
                personIds = new[] { person.Id }, afterJson = "{}" }),
            ResultJson = new PolicyAccessReconciliationCheckpoint(nameof(Person), person.Id,
                new Dictionary<long, PolicyAccessReconciliationScope> { [person.Id] = PolicyAccessReconciliationScope.Empty }).Write("{}")
        };
        db.Add(row);
        await db.SaveChangesAsync();
        var queue = new ExecutionQueueService(db);
        var item = (await queue.GetByInternalIdAsync(row.Id))!;
        var lifecycle = new FormalOrganizationLifecycleService(db, PartialUpdateSqlFixture.Audit(db), null!, null!);
        var handler = new AccessImpactQueueJobHandler(null!, null!, null!, lifecycle, null!, null!, null!, executionQueue: queue);
        var context = new ExecutionQueueJobContext(item, QueuePayload.Parse(item.PayloadJson), new Runtime());
        if (operation == ExecutionOperationTypes.Activate)
        {
            var error = await Assert.ThrowsAsync<SataxisExecutionException>(() => handler.HandleAsync(context, default));
            Assert.Contains("La activación no puede ejecutarse porque la validación SoD no está disponible.", error.Message);
        }
        else
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => handler.HandleAsync(context, default));
            Assert.Contains("La propuesta de estado de la Identidad no es válida.", error.Message);
        }
        Assert.False(await db.ExecutionQueueItems.AnyAsync(child => child.ParentExecutionQueueItemId == row.Id));
    }

    private static SataxisDbContext Database() => new(new DbContextOptionsBuilder<SataxisDbContext>()
        .UseInMemoryDatabase("PersonContinuation_" + Guid.NewGuid().ToString("N")).Options);

    private sealed class Runtime : IExecutionQueueJobRuntime
    {
        public CancellationToken Token => CancellationToken.None;
        public Task EnsureCanContinueAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task UpdateProgressAsync(int? percent, long? current, long? total, string message,
            CancellationToken cancellationToken, string? checkpointToken = null) => Task.CompletedTask;
    }
}
