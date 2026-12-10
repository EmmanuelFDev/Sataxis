using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed partial class PersonOrganizationalAssignmentExpirationTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task FutureCreationSchedulesReconciliationAndCancellationCancelsIt()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var person = new Person { EmployeeNumber = "P-POA-FUT", FirstName = "Fabián", LastName = "Programado" };
        var type = new OrganizationUnitType { Code = "OU-FUT-TYPE", Name = "Tipo de unidad" };
        db.Add(type);
        await db.SaveChangesAsync();
        var unit = new OrganizationUnit { Code = "OU-FUT", Name = "Unidad futura", OrganizationUnitTypeId = type.Id };
        var position = new Position { Code = "POS-FUT", Name = "Posición futura" };
        db.AddRange(person, unit, position);
        await db.SaveChangesAsync();
        var pair = new OrganizationUnitPosition { OrganizationUnitId = unit.Id, PositionId = position.Id };
        db.OrganizationUnitPositions.Add(pair);
        await db.SaveChangesAsync();

        var validFrom = DateTimeOffset.UtcNow.AddHours(1);
        db.ActionGovernancePolicies.Add(new ActionGovernancePolicy
        {
            Code = "test-poa-delete-immediate",
            Name = "Baja inmediata de asignación organizativa para prueba",
            EntityType = ModelActionExecutionPolicies.PersonOrganizationalAssignmentEntityType,
            OperationType = ExecutionOperationTypes.Delete,
            ExecutionMode = ActionExecutionModes.Immediate,
            RequiredApprovalCount = 0,
            Status = GovernancePolicyStatuses.Active
        });
        await db.SaveChangesAsync();
        await ExplicitGovernanceTestPolicies.ImmediateAsync(db, nameof(PersonOrganizationalAssignment));
        var tasks = new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService());
        var service = new PersonOrganizationalAssignmentLifecycleService(db, new NoOpAuditWriter(), tasks);
        var creation = await service.CreateAsync(new CreatePersonOrganizationalAssignmentRequest(
            person.PublicId,
            pair.PublicId,
            true,
            validFrom,
            null));
        Assert.Equal(UseCaseHttpStatus.Created, creation.Status);
        Assert.Empty(await db.PersonOrganizationalAssignments.AsNoTracking().ToListAsync());
        var root = await db.ExecutionQueueItems.SingleAsync(x => x.JobType == ExecutionQueueTypes.FormalOrganizationLifecycle);
        root.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        await service.ApplyDefinitionByInternalTaskIdAsync(root.Id);
        var queue = new SATAxis.Infrastructure.Services.ExecutionQueueService(db);
        Assert.Equal(ExecutionQueueStatuses.Completed, (await queue.CompleteByInternalIdAsync(root.Id, new(true)))!.Status);

        var assignment = Assert.Single(await db.PersonOrganizationalAssignments.AsNoTracking().ToListAsync());
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.EntityId == assignment.Id && x.EntityType == nameof(PersonOrganizationalAssignment));
        Assert.Equal(ExecutionQueueStatuses.Scheduled, task.Status);
        Assert.Equal(validFrom, task.AvailableAt);
        Assert.Equal(assignment.Id, task.EntityId.GetValueOrDefault());
        var dispatch = Assert.IsType<WorkerDispatchDecisionDto>(WorkerDispatchMetadata.ReadFromResult(task.ResultJson));
        Assert.Equal(WorkerDispatchModes.AutomaticAfterApproval, dispatch.Mode);
        Assert.Equal(WorkerDispatchStatuses.Queued, dispatch.Status);
        Assert.Empty(dispatch.BlockReason);
        Assert.NotNull(dispatch.DecidedAt);

        Assert.Equal(root.Id, task.ParentExecutionQueueItemId);
        var scheduled = (task.Attempts, task.StartedAt);
        task.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<ResourceVersionConflictException>(
            () => service.CancelFutureAsync(assignment.PublicId, new("Cancelación durante reserva")));
        Assert.True(await db.PersonOrganizationalAssignments.AnyAsync(x => x.Id == assignment.Id));
        var transitionId = task.Id;
        task = await db.ExecutionQueueItems.SingleAsync(x => x.Id == transitionId);
        task.Status = ExecutionQueueStatuses.Scheduled;
        task.Attempts = scheduled.Attempts;
        task.StartedAt = scheduled.StartedAt;
        await db.SaveChangesAsync();

        Assert.Equal(UseCaseHttpStatus.Created, (await service.CancelFutureAsync(assignment.PublicId, new("Cancelación de prueba"))).Status);
        var cancel = await db.ExecutionQueueItems.SingleAsync(x => x.EntityId == assignment.Id && x.EntityType == nameof(PersonOrganizationalAssignment)
            && x.JobType == ExecutionQueueTypes.FormalOrganizationLifecycle);
        cancel.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        await service.ApplyCancelFutureByInternalIdAsync(assignment.Id, cancel.Id);
        await db.Entry(task).ReloadAsync();

        Assert.Empty(await db.PersonOrganizationalAssignments.IgnoreQueryFilters().ToListAsync());
        Assert.Equal(ExecutionQueueStatuses.Cancelled, task.Status);
        Assert.True(task.CancelRequested);
    }

    [Theory]
    [InlineData(WorkerDispatchModes.AutomaticAfterApproval, false)]
    [InlineData(WorkerDispatchModes.AutomaticAfterApproval, true)]
    [InlineData(WorkerDispatchModes.Manual, false)]
    [InlineData(WorkerDispatchModes.Manual, true)]
    public async Task GovernedCloseKeepsAssignmentOpenUntilWorkerAppliesIt(string mode, bool future)
    {
        await using var db = CreateDatabase();
        var person = new Person { EmployeeNumber = "P-POA-GOV", FirstName = "Gabriela", LastName = "Gobernada" };
        var unit = new OrganizationUnit { Code = "OU-GOV", Name = "Unidad gobernada", OrganizationUnitTypeId = 1 };
        var position = new Position { Code = "POS-GOV", Name = "Posición gobernada" };
        db.AddRange(person, unit, position);
        await db.SaveChangesAsync();
        var pair = new OrganizationUnitPosition { OrganizationUnitId = unit.Id, PositionId = position.Id };
        db.OrganizationUnitPositions.Add(pair);
        await db.SaveChangesAsync();
        var assignment = new PersonOrganizationalAssignment
        {
            PersonId = person.Id,
            OrganizationUnitPositionId = pair.Id,
            IsPrimary = true,
            ValidFrom = DateTimeOffset.UtcNow.AddDays(-30),
            RowVersion = new byte[8]
        };
        db.PersonOrganizationalAssignments.Add(assignment);
        db.SystemParameters.Add(new SystemParameter { Key = WorkerDispatchParameterKeys.AccessModelChange, Value = mode });
        await db.SaveChangesAsync();

        var tasks = new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService());
        var service = new PersonOrganizationalAssignmentLifecycleService(db, new NoOpAuditWriter(), tasks);
        var effectiveAt = future ? DateTimeOffset.UtcNow.AddHours(1) : DateTimeOffset.UtcNow;

        var response = await service.CloseAsync(
            assignment.PublicId,
            new ClosePersonOrganizationalAssignmentRequest(effectiveAt, "  Fin de la asignación solicitado  "));

        Assert.True(
            response.Status == UseCaseHttpStatus.Created,
            JsonSerializer.Serialize(response.Value));
        Assert.Null((await db.PersonOrganizationalAssignments.SingleAsync(x => x.Id == assignment.Id)).ValidTo);
        var lifecycleTask = await db.ExecutionQueueItems.SingleAsync(x =>
            x.JobType == ExecutionQueueTypes.FormalOrganizationLifecycle
            && x.EntityId == assignment.Id);

        lifecycleTask.Status = ExecutionQueueStatuses.Running;
        using var approvedPayload = JsonDocument.Parse(lifecycleTask.PayloadJson);
        Assert.Equal("Fin de la asignación solicitado", approvedPayload.RootElement.GetProperty("reason").GetString());
        await db.SaveChangesAsync();
        await service.ApplyCloseByInternalIdAsync(assignment.Id, effectiveAt, lifecycleTask.Id);

        Assert.Equal(
            effectiveAt,
            (await db.PersonOrganizationalAssignments.SingleAsync(x => x.Id == assignment.Id)).ValidTo);
        db.ChangeTracker.Clear();
        var child = await db.ExecutionQueueItems.SingleAsync(item =>
            item.JobType == ExecutionQueueTypes.AccessModelReconciliation
            && item.ParentExecutionQueueItemId == lifecycleTask.Id);
        Assert.Equal(assignment.Id, child.EntityId);
        Assert.Equal(future ? ExecutionQueueStatuses.Scheduled : ExecutionQueueStatuses.Queued, child.Status);
        var dispatch = Assert.IsType<WorkerDispatchDecisionDto>(WorkerDispatchMetadata.ReadFromResult(child.ResultJson));
        Assert.Equal(WorkerDispatchModes.AutomaticAfterApproval, dispatch.Mode);
        Assert.Equal(WorkerDispatchStatuses.Queued, dispatch.Status);
        Assert.Empty(dispatch.BlockReason);
        Assert.Equal(0, dispatch.RequiredApprovalCount);
        Assert.NotNull(dispatch.DecidedAt);
        Assert.NotNull(PolicyAccessReconciliationCheckpoint.Read(child.ResultJson));
        using var childPayload = JsonDocument.Parse(child.PayloadJson);
        Assert.Equal("Fin de la asignación solicitado", childPayload.RootElement.GetProperty("reason").GetString());
        Assert.Equal(dispatch, (await tasks.GetByIdAsync(child.PublicId))!.WorkerDispatch);
    }

    [Fact]
    public async Task GovernedFutureCancellationKeepsRowUntilWorkerAppliesPhysicalRemoval()
    {
        await using var db = CreateDatabase();
        var person = new Person { EmployeeNumber = "P-POA-CANCEL", FirstName = "Carla", LastName = "Cancelación" };
        var unit = new OrganizationUnit { Code = "OU-CANCEL", Name = "Unidad cancelación", OrganizationUnitTypeId = 1 };
        var position = new Position { Code = "POS-CANCEL", Name = "Posición cancelación" };
        db.AddRange(person, unit, position);
        await db.SaveChangesAsync();
        var pair = new OrganizationUnitPosition { OrganizationUnitId = unit.Id, PositionId = position.Id };
        db.OrganizationUnitPositions.Add(pair);
        await db.SaveChangesAsync();
        var assignment = new PersonOrganizationalAssignment
        {
            PersonId = person.Id,
            OrganizationUnitPositionId = pair.Id,
            IsPrimary = false,
            ValidFrom = DateTimeOffset.UtcNow.AddDays(10),
            ValidTo = DateTimeOffset.UtcNow.AddDays(20),
            AssignmentSource = "Manual",
            RowVersion = new byte[8]
        };
        db.PersonOrganizationalAssignments.Add(assignment);
        await db.SaveChangesAsync();

        var tasks = new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService());
        var service = new PersonOrganizationalAssignmentLifecycleService(db, new NoOpAuditWriter(), tasks);

        var response = await service.CancelFutureAsync(assignment.PublicId, new("Cancelación de prueba"));

        Assert.Equal(UseCaseHttpStatus.Created, response.Status);
        Assert.True(await db.PersonOrganizationalAssignments.IgnoreQueryFilters().AnyAsync(x => x.Id == assignment.Id));
        var lifecycleTask = await db.ExecutionQueueItems.SingleAsync(x =>
            x.JobType == ExecutionQueueTypes.FormalOrganizationLifecycle
            && x.EntityId == assignment.Id);
        using var payload = JsonDocument.Parse(lifecycleTask.PayloadJson);
        Assert.Equal(
            PersonOrganizationalAssignmentDeletionKinds.PhysicalFutureCancellation,
            payload.RootElement.GetProperty("operationVariant").GetString());
        var afterJson = payload.RootElement.GetProperty("afterJson").GetString();
        Assert.NotNull(afterJson);
        using var after = JsonDocument.Parse(afterJson);
        Assert.Equal(assignment.ValidTo, after.RootElement.GetProperty("ValidTo").GetDateTimeOffset());

        lifecycleTask.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        await service.ApplyCancelFutureByInternalIdAsync(assignment.Id, lifecycleTask.Id);

        Assert.False(await db.PersonOrganizationalAssignments.IgnoreQueryFilters().AnyAsync(x => x.Id == assignment.Id));
    }

    [Fact]
    public async Task DiscoveryQueuesOnlyUncoveredExpirationsAndDoesNotRepeatThem()
    {
        await using var db = CreateDatabase();
        var now = DateTimeOffset.UtcNow;
        var person = new Person { EmployeeNumber = "P-POA-EXP", FirstName = "Eva", LastName = "Período" };
        db.Persons.Add(person);
        await db.SaveChangesAsync();

        var covered = new PersonOrganizationalAssignment
        {
            PersonId = person.Id,
            OrganizationUnitPositionId = 10,
            IsPrimary = true,
            ValidFrom = now.AddDays(-10),
            ValidTo = now.AddMinutes(-2)
        };
        var uncovered = new PersonOrganizationalAssignment
        {
            PersonId = person.Id,
            OrganizationUnitPositionId = 20,
            ValidFrom = now.AddDays(-5),
            ValidTo = now.AddMinutes(-1)
        };
        var future = new PersonOrganizationalAssignment
        {
            PersonId = person.Id,
            OrganizationUnitPositionId = 30,
            ValidFrom = now,
            ValidTo = now.AddDays(1)
        };
        var demo = new PersonOrganizationalAssignment
        {
            PersonId = person.Id,
            OrganizationUnitPositionId = 40,
            ValidFrom = now.AddDays(-5),
            ValidTo = now.AddMinutes(-1),
            AssignmentSource = "TestData"
        };
        db.PersonOrganizationalAssignments.AddRange(covered, uncovered, future, demo);
        await db.SaveChangesAsync();

        db.ExecutionQueueItems.Add(new ExecutionQueueItem
        {
            QueueName = ExecutionQueueNames.IamAccess,
            JobType = ExecutionQueueTypes.AccessModelReconciliation,
            Status = ExecutionQueueStatuses.Completed,
            PayloadJson = JsonSerializer.Serialize(new { personIds = new[] { person.Id }, effectiveAt = covered.ValidTo!.Value }),
            RequestSource = "SATAxis.FormalOrganizationLifecycle",
            EntityType = nameof(PersonOrganizationalAssignment),
            EntityId = covered.Id,
            OperationType = ExecutionOperationTypes.RemoveRelation,
            CorrelationId = Guid.NewGuid().ToString("N"),
            AvailableAt = covered.ValidTo!.Value
        });
        await db.SaveChangesAsync();

        var service = new PersonOrganizationalAssignmentExpirationService(db);
        Assert.Equal(1, await service.DiscoverDueAsync(now));
        Assert.Equal(0, await service.DiscoverDueAsync(now));

        var tasks = await db.ExecutionQueueItems.AsNoTracking().OrderBy(x => x.Id).ToListAsync();
        Assert.Equal(2, tasks.Count);
        var expiration = tasks.Single(x => x.EntityId == uncovered.Id);
        Assert.Equal(ExecutionQueueTypes.AccessModelReconciliation, expiration.JobType);
        Assert.Equal(ExecutionQueueStatuses.Queued, expiration.Status);
        Assert.Equal(nameof(PersonOrganizationalAssignment), expiration.EntityType);
        Assert.Equal(ExecutionOperationTypes.RemoveRelation, expiration.OperationType);
        Assert.Equal(1, expiration.EntitySequence);
        Assert.DoesNotContain(tasks, x => x.EntityId == future.Id);
        Assert.DoesNotContain(tasks, x => x.EntityId == demo.Id);
    }

    private static SataxisDbContext CreateDatabase()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase("person-organizational-assignment-expiration-" + Guid.NewGuid().ToString("N"))
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        var db = new SataxisDbContext(options);
        db.Database.EnsureCreated();
        return db;
    }

    private sealed class NoOpAuditWriter : IAuditWriter
    {
        public object? LastNewValues { get; private set; }
        public Task WriteAsync(
            string action,
            string targetEntityType,
            Guid? targetEntityPublicId,
            object? oldValues = null,
            object? newValues = null,
            string result = "Success",
            string justification = "",
            CancellationToken cancellationToken = default,
            string? module = null,
            string? category = null,
            string? severity = null,
            string? eventType = null,
            string? message = null,
            string? errorCode = null,
            string? source = null,
            Guid? sysUserPublicIdOverride = null,
            string? usernameOverride = null
        )
        {
            LastNewValues = newValues;
            return Task.CompletedTask;
        }
    }

    private sealed class TestCurrentSysUserService : ICurrentSysUserService
    {
        public Guid? SysUserPublicId => null;
        public string Username => "prueba-vencimiento-asignacion";
        public IReadOnlyList<string> Roles => Array.Empty<string>();
        public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba automatizada";
        public string CorrelationId => "poa-expiration-test";
        public string RequestPath => "/tests/person-organizational-assignments";
        public string HttpMethod => "DELETE";
    }
}
