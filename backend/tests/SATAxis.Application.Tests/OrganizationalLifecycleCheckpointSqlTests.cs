using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class OrganizationalLifecycleCheckpointSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task ClosePreservesTheApprovedDateAndIsAtomicAndRetrySafe() => VerifyAsync(Command.Close);

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task FutureCancellationRequiresItsOwnProposalAndIsAtomicAndRetrySafe() => VerifyAsync(Command.Cancel);

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task PairDeletionPreservesItsApprovedRelationshipsAndIsAtomicAndRetrySafe() => VerifyAsync(Command.DeletePair);

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task AdditionalRoleRemovalRequiresItsApprovedVersionAndIsAtomicAndRetrySafe() => VerifyAsync(Command.RemoveAdditional);

    private static async Task VerifyAsync(Command command)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using (var db = fixture.CreateContext())
        {
            db.Add(new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" });
            await db.SaveChangesAsync();
        }
        var seed = await SeedAsync(fixture, command);
        var taskId = await PrepareAsync(fixture, command, seed);
        // Cada prueba llega al servicio real sobre SQL Server; no simula FK, versiones ni rollback.
        await using (var db = fixture.CreateContext())
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => ApplyAsync(db, command, seed, taskId, new FailingAudit()));
        }
        await AssertUnappliedAsync(fixture, command, seed, taskId);

        foreach (var field in new[] { "entityType", "entityId", "operationType", "operationVariant", "beforeJson", "afterJson", "baseRowVersion", "dryRun" })
        {
            string original;
            await using (var db = fixture.CreateContext())
            {
                var task = await db.ExecutionQueueItems.SingleAsync(x => x.Id == taskId);
                original = task.PayloadJson;
                var payload = JsonNode.Parse(original)!;
                payload[field] = field switch
                {
                    "entityId" => JsonValue.Create(seed.Id + 1000),
                    "dryRun" => JsonValue.Create(true),
                    "beforeJson" or "afterJson" => JsonValue.Create("{}"),
                    "baseRowVersion" => JsonValue.Create(Convert.ToBase64String(new byte[8])),
                    _ => JsonValue.Create("Otra operación")
                };
                task.PayloadJson = payload.ToJsonString();
                await db.SaveChangesAsync();
            }
            await using (var db = fixture.CreateContext())
                await Assert.ThrowsAnyAsync<Exception>(() => ApplyAsync(db, command, seed, taskId));
            await AssertUnappliedAsync(fixture, command, seed, taskId);
            await using (var db = fixture.CreateContext())
            {
                var task = await db.ExecutionQueueItems.SingleAsync(x => x.Id == taskId);
                task.PayloadJson = original;
                await db.SaveChangesAsync();
            }
        }
        await using (var db = fixture.CreateContext())
        {
            if (command == Command.Close)
                await Assert.ThrowsAnyAsync<Exception>(() => Assignments(db).ApplyCloseByInternalIdAsync(seed.Id, seed.EffectiveAt.AddSeconds(1), taskId));
            else if (command == Command.Cancel)
                await Assert.ThrowsAnyAsync<Exception>(() => Assignments(db).ApplyCloseByInternalIdAsync(seed.Id, seed.EffectiveAt, taskId));
            Assert.Equal(UseCaseHttpStatus.Ok, (await ApplyAsync(db, command, seed, taskId)).Status);
        }
        int auditCount;
        int queueCount;
        DateTimeOffset appliedAt;
        await using (var db = fixture.CreateContext())
        {
            var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == taskId);
            appliedAt = Assert.IsType<DateTimeOffset>(snapshot.AppliedAt);
            auditCount = await db.AuditLogs.CountAsync();
            queueCount = await db.ExecutionQueueItems.CountAsync();
            Assert.True(auditCount > 0);
            if (command == Command.DeletePair)
            {
                Assert.True((await db.OrganizationUnitPositions.IgnoreQueryFilters().SingleAsync(x => x.Id == seed.Id)).IsDeleted);
                Assert.True((await db.OrganizationUnitPositionLaborRoles.IgnoreQueryFilters().SingleAsync()).IsDeleted);
            }
            else if (command == Command.Cancel)
            {
                Assert.False(await db.PersonOrganizationalAssignments.IgnoreQueryFilters().AnyAsync(x => x.Id == seed.Id));
                var exclusion = Assert.Single(await db.PersonAccessExclusions.IgnoreQueryFilters()
                    .Where(x => x.LaborRoleId != null).ToArrayAsync());
                Assert.True(exclusion.IsDeleted);
                Assert.Null(exclusion.PendingPositionAssignmentId);
                var scheduled = await db.ExecutionQueueItems.SingleAsync(x => x.EntityId == seed.Id
                    && x.JobType == ExecutionQueueTypes.AccessModelReconciliation);
                Assert.Equal(ExecutionQueueStatuses.Cancelled, scheduled.Status);
                Assert.True(scheduled.CancelRequested);
                Assert.Equal(ExecutionQueueStatuses.Scheduled, (await db.ExecutionQueueItems.SingleAsync(x => x.EntityId == seed.Id + 100000)).Status);
            }
            else if (command == Command.RemoveAdditional)
                Assert.False(await db.PersonAdditionalLaborRoleAssignments.IgnoreQueryFilters().AnyAsync(x => x.Id == seed.Id));
            else
            {
                var assignment = await db.PersonOrganizationalAssignments.SingleAsync(x => x.Id == seed.Id);
                Assert.Equal(seed.EffectiveAt, assignment.ValidTo);
                var child = await db.ExecutionQueueItems.SingleAsync(x => x.ParentExecutionQueueItemId == taskId);
                var parent = await db.ExecutionQueueItems.SingleAsync(x => x.Id == taskId);
                var originalScope = PolicyAccessReconciliationCheckpoint.Read(parent.ResultJson)!;
                var childScope = PolicyAccessReconciliationCheckpoint.Read(child.ResultJson)!;
                // D09 congela también las Cuentas autorizadas. Este escenario no tiene ninguna:
                // el hijo restringe el alcance a [], aunque el padre todavía lo conserve como null.
                var authorized = originalScope.PersonScopes.ToDictionary(x => x.Key, x => x.Value with { AccountIds = [] });
                Assert.Equal(JsonSerializer.Serialize(authorized), JsonSerializer.Serialize(childScope.PersonScopes));
                var dispatch = Assert.IsType<WorkerDispatchDecisionDto>(WorkerDispatchMetadata.ReadFromResult(child.ResultJson));
                Assert.Equal(WorkerDispatchModes.AutomaticAfterApproval, dispatch.Mode);
                Assert.Equal(WorkerDispatchStatuses.Queued, dispatch.Status);
                Assert.Empty(dispatch.BlockReason);
                Assert.NotNull(dispatch.DecidedAt);
                Assert.Equal(dispatch, (await new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser())
                    .GetByIdAsync(child.PublicId))!.WorkerDispatch);
                // El reintento no puede volver a escribir una edición posterior.
                assignment.ValidTo = seed.EffectiveAt.AddHours(1);
                await db.SaveChangesAsync();
            }
        }
        await using (var db = fixture.CreateContext())
            Assert.Equal(UseCaseHttpStatus.Ok, (await ApplyAsync(db, command, seed, taskId)).Status);
        await using (var db = fixture.CreateContext())
        {
            Assert.Equal(appliedAt, (await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == taskId)).AppliedAt);
            Assert.Equal(auditCount, await db.AuditLogs.CountAsync());
            Assert.Equal(queueCount, await db.ExecutionQueueItems.CountAsync());
            if (command == Command.Close)
                Assert.Equal(seed.EffectiveAt.AddHours(1), (await db.PersonOrganizationalAssignments.SingleAsync(x => x.Id == seed.Id)).ValidTo);
            var task = await db.ExecutionQueueItems.SingleAsync(x => x.Id == taskId);
            task.EntityId = seed.Id + 1000;
            await db.SaveChangesAsync();
        }
        await using (var db = fixture.CreateContext())
            await Assert.ThrowsAnyAsync<Exception>(() => ApplyAsync(db, command, seed, taskId));

        // La alteración de la tarea anterior sólo prueba el rechazo del aplicador.
        await using (var db = fixture.CreateContext())
        {
            var priorTask = await db.ExecutionQueueItems.SingleAsync(x => x.Id == taskId);
            priorTask.EntityId = seed.Id;
            priorTask.Status = ExecutionQueueStatuses.Completed;
            await db.SaveChangesAsync();
        }

        var stale = await SeedAsync(fixture, command);
        var staleTaskId = await PrepareAsync(fixture, command, stale);
        await using var staleContext = fixture.CreateContext();
        if (command == Command.DeletePair) await staleContext.OrganizationUnitPositions.SingleAsync(x => x.Id == stale.Id);
        else if (command == Command.RemoveAdditional) await staleContext.PersonAdditionalLaborRoleAssignments.SingleAsync(x => x.Id == stale.Id);
        else await staleContext.PersonOrganizationalAssignments.SingleAsync(x => x.Id == stale.Id);
        await using (var db = fixture.CreateContext())
        {
            if (command == Command.DeletePair)
                (await db.OrganizationUnitPositionLaborRoles.SingleAsync(x => x.OrganizationUnitPositionId == stale.Id)).Status = "Inactive";
            else if (command == Command.RemoveAdditional)
                (await db.PersonAdditionalLaborRoleAssignments.SingleAsync(x => x.Id == stale.Id)).Notes = "Edición posterior";
            else
                (await db.PersonOrganizationalAssignments.SingleAsync(x => x.Id == stale.Id)).IsPrimary = true;
            await db.SaveChangesAsync();
        }
        await Assert.ThrowsAsync<ResourceVersionConflictException>(() => ApplyAsync(staleContext, command, stale, staleTaskId));
        await using (var db = fixture.CreateContext())
            Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == staleTaskId)).AppliedAt);
    }

    private static async Task AssertUnappliedAsync(PartialUpdateSqlFixture fixture, Command command, Seed seed, long taskId)
    {
        await using var db = fixture.CreateContext();
        Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == taskId)).AppliedAt);
        Assert.Empty(await db.ExecutionQueueItems.Where(x => x.ParentExecutionQueueItemId == taskId).ToListAsync());
        Assert.Empty(await db.AuditLogs.ToListAsync());
        if (command == Command.DeletePair)
        {
            Assert.Equal(seed.Version, (await db.OrganizationUnitPositions.SingleAsync(x => x.Id == seed.Id)).RowVersion);
            Assert.Single(await db.OrganizationUnitPositionLaborRoles.ToListAsync());
        }
        else if (command == Command.RemoveAdditional)
            Assert.Equal(seed.Version, (await db.PersonAdditionalLaborRoleAssignments.SingleAsync(x => x.Id == seed.Id)).RowVersion);
        else
        {
            var assignment = await db.PersonOrganizationalAssignments.SingleAsync(x => x.Id == seed.Id);
            Assert.Equal(seed.Version, assignment.RowVersion);
            Assert.Null(assignment.ValidTo);
            if (command == Command.Cancel)
            {
                var scheduled = await db.ExecutionQueueItems.SingleAsync(x => x.EntityId == seed.Id
                    && x.JobType == ExecutionQueueTypes.AccessModelReconciliation);
                Assert.Equal(ExecutionQueueStatuses.Scheduled, scheduled.Status);
                Assert.False(scheduled.CancelRequested);
                Assert.Single(await db.PersonAccessExclusions.Where(x => x.PendingPositionAssignmentId == seed.Id).ToArrayAsync());
            }
        }
    }

    private static async Task<long> PrepareAsync(PartialUpdateSqlFixture fixture, Command command, Seed seed)
    {
        await using var db = fixture.CreateContext();
        var response = command switch
        {
            Command.Close => await Assignments(db).CloseAsync(seed.PublicId, new(seed.EffectiveAt, "Finalización de prueba")),
            Command.Cancel => await Assignments(db).CancelFutureAsync(seed.PublicId, new("Cancelación de prueba")),
            Command.RemoveAdditional => await Additional(db).DeletePersonAdditionalLaborRoleAssignmentByInternalIdAsync(seed.Id),
            _ => await Pairs(db).DeleteAsync(seed.PublicId)
        };
        Assert.Equal(UseCaseHttpStatus.Created, response.Status);
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.EntityId == seed.Id && x.OperationType == ExecutionOperationTypes.Delete
            && x.EntityType == (command == Command.DeletePair ? nameof(OrganizationUnitPosition)
                : command == Command.RemoveAdditional ? nameof(PersonAdditionalLaborRoleAssignment) : nameof(PersonOrganizationalAssignment)));
        task.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        return task.Id;
    }

    private static async Task<Seed> SeedAsync(PartialUpdateSqlFixture fixture, Command command)
    {
        await using var db = fixture.CreateContext();
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var type = new OrganizationUnitType { Code = "T" + suffix, Name = "Tipo" };
        db.Add(type);
        await db.SaveChangesAsync();
        var unit = new OrganizationUnit { Code = "U" + suffix, Name = "Unidad", OrganizationUnitTypeId = type.Id };
        var position = new Position { Code = "P" + suffix, Name = "Posición" };
        var role = new LaborRole { Code = "R" + suffix, Name = "Rol contextual" };
        var person = new Person { EmployeeNumber = suffix, FirstName = "Prueba", LastName = "Organizativa" };
        db.AddRange(unit, position, role, person);
        await db.SaveChangesAsync();
        var pair = new OrganizationUnitPosition { OrganizationUnitId = unit.Id, PositionId = position.Id };
        db.Add(pair);
        await db.SaveChangesAsync();
        db.Add(new OrganizationUnitPositionLaborRole { OrganizationUnitPositionId = pair.Id, LaborRoleId = role.Id });
        await db.SaveChangesAsync();
        var effectiveAt = DateTimeOffset.UtcNow.AddDays(1);
        if (command == Command.DeletePair) return new(pair.Id, pair.PublicId, pair.RowVersion.ToArray(), effectiveAt);
        if (command == Command.RemoveAdditional)
        {
            var additional = new PersonAdditionalLaborRoleAssignment { PersonId = person.Id, LaborRoleId = role.Id,
                ValidFrom = DateTimeOffset.UtcNow.AddDays(-10) };
            db.Add(additional);
            await db.SaveChangesAsync();
            return new(additional.Id, additional.PublicId, additional.RowVersion.ToArray(), effectiveAt);
        }
        var assignment = new PersonOrganizationalAssignment
        {
            PersonId = person.Id, OrganizationUnitPositionId = pair.Id,
            ValidFrom = DateTimeOffset.UtcNow.AddDays(command == Command.Cancel ? 10 : -10)
        };
        db.Add(assignment);
        await db.SaveChangesAsync();
        if (command == Command.Cancel)
        {
            db.PersonAccessExclusions.Add(new PersonAccessExclusion { PersonId = person.Id, PositionId = position.Id,
                OrganizationUnitId = unit.Id, LaborRoleId = role.Id, PendingPositionAssignmentId = assignment.Id,
                Reason = "Exclusión preparada de prueba" });
            foreach (var entityId in new[] { assignment.Id, assignment.Id + 100000 })
                db.Add(new ExecutionQueueItem
                {
                    QueueName = ExecutionQueueNames.IamAccess, JobType = ExecutionQueueTypes.AccessModelReconciliation,
                    EntityType = nameof(PersonOrganizationalAssignment), EntityId = entityId,
                    OperationType = ExecutionOperationTypes.Create, Status = ExecutionQueueStatuses.Scheduled,
                    AvailableAt = assignment.ValidFrom, PayloadJson = "{}"
                });
            await db.SaveChangesAsync();
        }
        return new(assignment.Id, assignment.PublicId, assignment.RowVersion.ToArray(), effectiveAt);
    }

    private enum Command { Close, Cancel, DeletePair, RemoveAdditional }
    private sealed record Seed(long Id, Guid PublicId, byte[] Version, DateTimeOffset EffectiveAt);
    private static PersonOrganizationalAssignmentLifecycleService Assignments(SataxisDbContext db, IAuditWriter? audit = null) =>
        new(db, audit ?? PartialUpdateSqlFixture.Audit(db), new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser()));
    private static OrganizationUnitPositionLifecycleService Pairs(SataxisDbContext db, IAuditWriter? audit = null) =>
        new(db, audit ?? PartialUpdateSqlFixture.Audit(db), new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser()), null!);
    private static FormalOrganizationRelationshipLifecycleService Additional(SataxisDbContext db, IAuditWriter? audit = null)
    {
        audit ??= PartialUpdateSqlFixture.Audit(db);
        var calculation = new EffectiveAccessCalculationService(db);
        var recipients = new ApplicationConnectorAccountRecipientAccessService(db, calculation, new AccessGovernancePolicyService(db), audit);
        return new(db, audit, new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser()),
            new AccessImpactPopulationQuery(db), new AccessImpactService(db, audit, calculation, null!, recipients), recipients);
    }
    private static Task<UseCaseResponse> ApplyAsync(SataxisDbContext db, Command command, Seed seed, long taskId, IAuditWriter? audit = null) => command switch
    {
        Command.Close => Assignments(db, audit).ApplyCloseByInternalIdAsync(seed.Id, seed.EffectiveAt, taskId),
        Command.Cancel => Assignments(db, audit).ApplyCancelFutureByInternalIdAsync(seed.Id, taskId),
        Command.RemoveAdditional => Additional(db, audit).ApplyDeletePersonAdditionalLaborRoleAssignmentByInternalIdAsync(seed.Id, taskId),
        _ => Pairs(db, audit).ApplyDeleteByInternalIdAsync(seed.Id, taskId)
    };

    private sealed class FailingAudit : IAuditWriter
    {
        public Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId,
            object? oldValues = null, object? newValues = null, string result = "Success", string justification = "",
            CancellationToken cancellationToken = default, string? module = null, string? category = null,
            string? severity = null, string? eventType = null, string? message = null, string? errorCode = null,
            string? source = null, Guid? sysUserPublicIdOverride = null, string? usernameOverride = null)
            => throw new InvalidOperationException("Fallo de auditoría simulado.");
    }
}
