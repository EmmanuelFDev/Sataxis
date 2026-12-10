using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class ExecutionQueueLogicalAccountWaitSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AccountPreparationsOfOnePersonWaitBeforeClaimWhileAnotherPersonCanRun()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        db.AddRange(new SystemParameter { Key = "ExecutionQueueWorkerThreads", Value = "4" },
            new SystemParameter { Key = "ExecutionQueueEnabledQueues", Value = ExecutionQueueNames.IamAccess },
            new SystemParameter { Key = "ExecutionQueuePaused", Value = "false" },
            new SystemParameter { Key = "ExecutionQueueSettingsSchemaVersion", Value = "1" },
            new SystemParameter { Key = "ExecutionQueue.InitialConfigurationCompleted", Value = "true" },
            new SystemParameter { Key = "ExecutionQueue.Queue.iam-access.MaxConcurrency", Value = "4" });
        var first = new Person { EmployeeNumber = "COORD-A", FirstName = "Primera", LastName = "Identidad" };
        var other = new Person { EmployeeNumber = "COORD-B", FirstName = "Otra", LastName = "Identidad" };
        db.AddRange(first, other); await db.SaveChangesAsync();
        var a = await CoordinationJobAsync(db, first);
        var b = await CoordinationJobAsync(db, first);
        var independent = await CoordinationJobAsync(db, other);
        var queue = new ExecutionQueueService(db);
        Assert.Equal(a.PublicId, (await queue.ClaimNextAsync("primero", TimeSpan.FromMinutes(5)))?.PublicId);
        var parallel = await queue.ClaimNextAsync("segundo", TimeSpan.FromMinutes(5));
        Assert.Equal(independent.PublicId, parallel?.PublicId);
        await db.Entry(b).ReloadAsync();
        Assert.Equal(0, b.Attempts); Assert.Equal(3, b.MaxAttempts);
        Assert.Equal(a.Id, b.WaitingForExecutionQueueItemId);

        // El primer handler terminó registrando una propuesta. El otro resolver
        // espera esa propuesta sin tomar otro intento ni reservar el modelo.
        await using (var writer = fixture.CreateContext())
        {
            var row = await writer.ExecutionQueueItems.SingleAsync(x => x.Id == a.Id);
            row.Status = ExecutionQueueStatuses.Completed; row.FinishedAt = DateTimeOffset.UtcNow;
            row.LockedUntil = null; row.LockedByWorkerName = "";
            var plan = new ExecutionQueueItem { EntityType = nameof(Person), EntityId = first.Id,
                JobType = ExecutionQueueTypes.AccessModelReconciliation, OperationType = ExecutionOperationTypes.UpdateConnectors,
                QueueName = ExecutionQueueNames.IamAccess, Status = ExecutionQueueStatuses.Paused,
                PayloadJson = CoordinationPlan(first.Id, null) };
            writer.Add(plan); await writer.SaveChangesAsync();
        }
        await using (var waiting = fixture.CreateContext())
        {
            Assert.Null(await new ExecutionQueueService(waiting).ClaimNextAsync("espera", TimeSpan.FromMinutes(5)));
            var row = await waiting.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.Id == b.Id);
            Assert.Equal(0, row.Attempts); Assert.Equal(3, row.MaxAttempts);
            Assert.Equal(ExecutionQueueWaitingReasonCodes.ModelDependencyPending, row.WaitingReasonCode);
        }
        await using (var finish = fixture.CreateContext())
        {
            var plan = await finish.ExecutionQueueItems.SingleAsync(x => x.EntityId == first.Id && x.Status == ExecutionQueueStatuses.Paused);
            plan.Status = ExecutionQueueStatuses.Completed; plan.FinishedAt = DateTimeOffset.UtcNow;
            await finish.SaveChangesAsync();
        }
        await using (var next = fixture.CreateContext())
        {
            var claimed = await new ExecutionQueueService(next).ClaimNextAsync("continúa", TimeSpan.FromMinutes(5));
            Assert.Equal(b.PublicId, claimed?.PublicId); Assert.Equal(1, claimed?.Attempts); Assert.Equal(3, claimed?.MaxAttempts);
        }
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(nameof(Person))]
    [InlineData(nameof(LaborRole))]
    [InlineData(nameof(AgileGuild))]
    [InlineData(nameof(TechnicalRole))]
    public async Task AccountPreparationResultsBelongToTheirCausalOperationAcrossFamilies(string family)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var person = new Person { EmployeeNumber = "AVISO-ÚNICO", FirstName = "Persona", LastName = "Asignada" };
        var requester = new SysUser { Username = "solicita", Email = "solicita@example.invalid", IsActive = true };
        var role = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administrador", IsActive = true };
        db.AddRange(person, requester, role); await db.SaveChangesAsync();
        db.Add(new SysUserRole { SysUserId = requester.Id, SysRoleId = role.Id }); await db.SaveChangesAsync();
        var root = new ExecutionQueueItem { EntityType = family, EntityId = person.Id,
            JobType = ExecutionQueueTypes.AccessModelReconciliation, OperationType = ExecutionOperationTypes.Activate,
            RequestedBySysUserId = requester.Id, Status = ExecutionQueueStatuses.Running, PayloadJson = "{}" };
        db.Add(root); await db.SaveChangesAsync();
        var registration = new ExecutionQueueItem { JobType = ExecutionQueueTypes.LogicalAccountRequirement,
            RequestSource = FormalLogicalAccountCause.RegistrationSource, EntityType = nameof(AccessDeviation),
            ParentExecutionQueueItemId = root.Id, Status = ExecutionQueueStatuses.Completed };
        db.Add(registration); await db.SaveChangesAsync();
        var plan = new ExecutionQueueItem { EntityType = nameof(Person), EntityId = person.Id,
            JobType = ExecutionQueueTypes.AccessModelReconciliation, OperationType = ExecutionOperationTypes.UpdateConnectors,
            RequestedBySysUserId = requester.Id, Status = ExecutionQueueStatuses.Running,
            PayloadJson = CoordinationPlan(person.Id, registration.PublicId) };
        db.Add(plan); await db.SaveChangesAsync();
        Assert.True(await OrganizationalNoticeService.IsIncludedAccountPreparationAsync(db, plan, default));
        plan.Status = ExecutionQueueStatuses.Completed; plan.FinishedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        Assert.Empty(await db.NotificationOccurrences.Where(x => x.ExecutionId == plan.PublicId).ToArrayAsync());
        Assert.Empty(await db.UserNotifications.ToArrayAsync());

        // Una operación de Cuenta expresamente independiente conserva su resultado.
        var own = new ExecutionQueueItem { EntityType = nameof(Person), EntityId = person.Id,
            JobType = ExecutionQueueTypes.AccessModelReconciliation, OperationType = ExecutionOperationTypes.UpdateConnectors,
            RequestedBySysUserId = requester.Id, Status = ExecutionQueueStatuses.Running,
            PayloadJson = CoordinationPlan(person.Id, null) };
        db.Add(own); await db.SaveChangesAsync();
        Assert.False(await OrganizationalNoticeService.IsIncludedAccountPreparationAsync(db, own, default));
        own.Status = ExecutionQueueStatuses.Completed; own.FinishedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        var notice = Assert.Single(await db.NotificationOccurrences.Where(x => x.ExecutionId == own.PublicId).ToArrayAsync());
        Assert.Equal("Success", notice.Severity);
        Assert.Equal(requester.Id, (await db.UserNotifications.SingleAsync(x => x.NotificationOccurrenceId == notice.Id)).RecipientSysUserId);
    }

    private static string CoordinationPlan(long personId, Guid? registrationId)
        => JsonSerializer.Serialize(new { operationVariant = "AccountCreationPlan", afterJson = JsonSerializer.Serialize(new
        {
            PersonInternalId = personId,
            Plan = new { Accounts = Array.Empty<object>(), AutomaticResolution = registrationId.HasValue
                ? new { RegistrationId = registrationId.Value, CauseIds = new[] { registrationId.Value } } : null }
        }) });

    private static async Task<ExecutionQueueItem> CoordinationJobAsync(SATAxis.Infrastructure.Data.SataxisDbContext db, Person person)
    {
        var root = new ExecutionQueueItem { EntityType = nameof(Person), EntityId = person.Id,
            JobType = "Origen de prueba", Status = ExecutionQueueStatuses.Completed };
        var incident = new AccessDeviation { PersonId = person.Id, DeviationNumber = Guid.NewGuid().ToString("N") };
        db.AddRange(root, incident); await db.SaveChangesAsync();
        var registration = new ExecutionQueueItem { JobType = ExecutionQueueTypes.LogicalAccountRequirement,
            RequestSource = FormalLogicalAccountCause.RegistrationSource, ParentExecutionQueueItemId = root.Id,
            EntityType = nameof(AccessDeviation), EntityId = incident.Id, Status = ExecutionQueueStatuses.Completed };
        db.Add(registration); await db.SaveChangesAsync();
        var job = new ExecutionQueueItem { JobType = ExecutionQueueTypes.ResolveLogicalAccountRequirement,
            EntityType = nameof(AccessDeviation), EntityId = incident.Id, OperationVersion = FormalLogicalAccountCause.Version,
            ParentExecutionQueueItemId = root.Id, QueueName = ExecutionQueueNames.IamAccess,
            Status = ExecutionQueueStatuses.Queued, MaxAttempts = 3,
            PayloadJson = JsonSerializer.Serialize(new { registrationId = registration.PublicId }) };
        db.Add(job); await db.SaveChangesAsync(); return job;
    }
}
