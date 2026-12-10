using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Configuration;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class PersonAdditionalLaborRoleAssignmentLifecycleTests
{
    [Theory]
    [InlineData(nameof(PersonAdditionalLaborRoleAssignment), ExecutionOperationTypes.RemoveRelation)]
    [InlineData(nameof(PersonAdditionalLaborRoleAssignment), ExecutionOperationTypes.Delete)]
    [InlineData(nameof(PositionLaborRole), ExecutionOperationTypes.Delete)]
    [InlineData(nameof(OrganizationUnitPositionLaborRole), ExecutionOperationTypes.Delete)]
    public async Task NotificationShowsRemovedRoleOnlyWhenTheWorkerCheckpointWasApplied(string entityType, string operation)
    {
        await using var db = CreateDatabase();
        var role = new LaborRole { Code = "ROL-AVISO", Name = "Rol adicional de prueba" };
        var task = new ExecutionQueueItem
        {
            JobType = operation == ExecutionOperationTypes.Delete ? ExecutionQueueTypes.FormalOrganizationLifecycle : ExecutionQueueTypes.LaborRoleRemoval,
            OperationType = operation, EntityType = entityType, EntityId = 10, Status = ExecutionQueueStatuses.Queued
        };
        db.AddRange(role, task);
        await db.SaveChangesAsync();
        var state = JsonSerializer.Serialize(new { LaborRoleId = role.Id, Notes = "Nota privada de prueba" });
        var evidence = new AccessChangeEntitySnapshot
        {
            ExecutionQueueItemId = task.Id, EntityType = entityType, EntityId = 10,
            BeforeJson = state, AfterJson = state
        };
        db.AccessChangeEntitySnapshots.Add(evidence);
        await db.SaveChangesAsync();

        var pending = await NotificationContextQuery.ForExecutionAsync(db, task, "", default);
        Assert.DoesNotContain(pending.Changes, change => change.Field == "Rol Laboral" || !change.AfterHasValue);

        evidence.AppliedAt = DateTimeOffset.UtcNow;
        task.Status = ExecutionQueueStatuses.Completed;
        await db.SaveChangesAsync();
        var completed = await NotificationContextQuery.ForExecutionAsync(db, task, "", default);
        var change = Assert.Single(completed.Changes);
        Assert.Equal("Rol Laboral", change.Field);
        Assert.Contains("Rol adicional de prueba", change.Before);
        Assert.Equal("Sin valor", change.After);
        Assert.False(change.AfterHasValue);
        Assert.Equal(state, evidence.AfterJson);
    }

    [Fact]
    public async Task WorkspaceReturnsAndCountsOnlyCurrentAssignments()
    {
        await using var db = CreateDatabase();
        var person = new Person { EmployeeNumber = "P-001", FirstName = "Ana", LastName = "Actual" };
        var currentRole = new LaborRole { Code = "LR-CURRENT", Name = "Rol vigente" };
        var expiredRole = new LaborRole { Code = "LR-EXPIRED", Name = "Rol vencido" };
        var removedRole = new LaborRole { Code = "LR-REMOVED", Name = "Rol removido" };
        db.AddRange(person, currentRole, expiredRole, removedRole);
        await db.SaveChangesAsync();

        var now = DateTimeOffset.UtcNow;
        db.PersonAdditionalLaborRoleAssignments.AddRange(
            new PersonAdditionalLaborRoleAssignment
            {
                PersonId = person.Id,
                LaborRoleId = currentRole.Id,
                Status = "Active",
                ValidFrom = now.AddDays(-10)
            },
            new PersonAdditionalLaborRoleAssignment
            {
                PersonId = person.Id,
                LaborRoleId = expiredRole.Id,
                Status = "Active",
                ValidFrom = now.AddDays(-10),
                ValidTo = now.AddDays(-1)
            },
            new PersonAdditionalLaborRoleAssignment
            {
                PersonId = person.Id,
                LaborRoleId = removedRole.Id,
                Status = "Removed",
                ValidFrom = now.AddDays(-10)
            });
        await db.SaveChangesAsync();

        var service = new PersonWorkspaceQueryService(db, null!);
        var details = await service.GetLaborRoleDetailsAsync(person.PublicId);
        var detailsJson = JsonSerializer.Serialize(details.Value);
        Assert.Contains("LR-CURRENT", detailsJson, StringComparison.Ordinal);
        Assert.DoesNotContain("LR-EXPIRED", detailsJson, StringComparison.Ordinal);
        Assert.DoesNotContain("LR-REMOVED", detailsJson, StringComparison.Ordinal);

        var metrics = await service.GetPageMetricsAsync(new[] { person.PublicId });
        using var metricsJson = JsonDocument.Parse(JsonSerializer.Serialize(metrics));
        var roleCount = metricsJson.RootElement
            .GetProperty("laborRoleCounts")
            .GetProperty(person.PublicId.ToString())
            .GetInt32();
        Assert.Equal(1, roleCount);
    }

    [Fact]
    public async Task InternalCrudDeletePhysicallyRemovesAssignment()
    {
        await using var db = CreateDatabase();
        var assignment = new PersonAdditionalLaborRoleAssignment
        {
            PersonId = 10,
            LaborRoleId = 20,
            Status = "Active",
            AssignmentReason = "Prueba"
        };
        db.PersonAdditionalLaborRoleAssignments.Add(assignment);
        await db.SaveChangesAsync();

        var service = new CrudService<PersonAdditionalLaborRoleAssignment>(db, new RecordingAuditWriter());
        Assert.True(await service.DeleteByInternalIdAsync(assignment.Id));
        Assert.Equal(0, await db.PersonAdditionalLaborRoleAssignments.IgnoreQueryFilters().CountAsync());
    }

    [Fact]
    public async Task ImpactRemovalPhysicallyDeletesAndAuditsPreviousState()
    {
        await using var db = CreateDatabase();
        var person = new Person { EmployeeNumber = "P-002", FirstName = "Beto", LastName = "Baja" };
        var laborRole = new LaborRole { Code = "LR-DELETE", Name = "Rol a eliminar" };
        db.AddRange(person, laborRole);
        await db.SaveChangesAsync();
        var assignment = new PersonAdditionalLaborRoleAssignment
        {
            PersonId = person.Id,
            LaborRoleId = laborRole.Id,
            Status = "Active",
            AssignmentReason = "Asignación temporal",
            RowVersion = new byte[8]
        };
        db.PersonAdditionalLaborRoleAssignments.Add(assignment);
        await db.SaveChangesAsync();

        var audit = new RecordingAuditWriter();
        var calculation = new EffectiveAccessCalculationService(db);
        var recipients = new ApplicationConnectorAccountRecipientAccessService(db, calculation, new AccessGovernancePolicyService(db), audit);
        await ExplicitGovernanceTestPolicies.ImmediateAsync(db, nameof(PersonAdditionalLaborRoleAssignment));
        var service = new AccessImpactService(db, audit, calculation, new PassThroughSecretProtector(), recipients,
            modelTasks: new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser(), audit: audit));
        var result = await service.RemoveLaborRoleAssignmentByInternalIdAsync(
            person.Id,
            assignment.Id,
            new AccessImpactRequest(Reason: "Fin de necesidad"));

        Assert.NotNull(result);
        var root = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == result.ModelChangeTask!.Id);
        Assert.Single(await db.PersonAdditionalLaborRoleAssignments.IgnoreQueryFilters().ToListAsync());
        root.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        await service.RemoveLaborRoleAssignmentByInternalIdAsync(person.Id, assignment.Id,
            new AccessImpactRequest(Reason: "Fin de necesidad", InternalOriginExecutionQueueItemId: root.Id));
        Assert.Equal(0, await db.PersonAdditionalLaborRoleAssignments.IgnoreQueryFilters().CountAsync());
        var auditEvent = Assert.Single(audit.Events.Where(x => x.Action == "LaborRoleRemovedWithGovernedImpact"));
        Assert.NotNull(auditEvent.OldValues);
    }

    [Fact]
    public async Task SimulatedRemovalKeepsAssignmentAndAuditsThatItWasNotDeleted()
    {
        await using var db = CreateDatabase();
        var person = new Person { EmployeeNumber = "P-003", FirstName = "Cata", LastName = "Simulación" };
        var laborRole = new LaborRole { Code = "LR-SIMULATE", Name = "Rol simulado" };
        db.AddRange(person, laborRole);
        await db.SaveChangesAsync();
        var assignment = new PersonAdditionalLaborRoleAssignment
        {
            PersonId = person.Id,
            LaborRoleId = laborRole.Id,
            Status = "Active"
        };
        db.PersonAdditionalLaborRoleAssignments.Add(assignment);
        await db.SaveChangesAsync();

        var audit = new RecordingAuditWriter();
        var calculation = new EffectiveAccessCalculationService(db);
        var recipients = new ApplicationConnectorAccountRecipientAccessService(db, calculation, new AccessGovernancePolicyService(db), audit);
        var service = new AccessImpactService(db, audit, calculation, new PassThroughSecretProtector(), recipients);
        var result = await service.RemoveLaborRoleAssignmentByInternalIdAsync(
            person.Id,
            assignment.Id,
            new AccessImpactRequest(Execute: false, DryRun: true, Reason: "Sólo calcular"));

        Assert.NotNull(result);
        Assert.True(result.Success);
        Assert.Equal(1, await db.PersonAdditionalLaborRoleAssignments.IgnoreQueryFilters().CountAsync());
        Assert.Contains(audit.Events, x => x.Action == "LaborRoleRemovalSimulatedWithGovernedImpact");
    }

    [Theory]
    [InlineData("AssignLabor")]
    [InlineData("RemoveLabor")]
    [InlineData("AssignAgile")]
    [InlineData("RemoveAgile")]
    public async Task AssignmentsRejectExecutionWithoutRecipientAuthority(string operation)
    {
        await using var db = CreateDatabase();
        var service = new AccessImpactService(db, new RecordingAuditWriter(), null!, new PassThroughSecretProtector());
        var request = new AccessImpactRequest(Reason: "Conservar autoridad de Cuenta receptora");
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => operation switch
        {
            "AssignLabor" => service.AssignLaborRoleByInternalIdAsync(1, 1, request),
            "RemoveLabor" => service.RemoveLaborRoleAssignmentByInternalIdAsync(1, 1, request),
            "AssignAgile" => service.ApplyPersonAgileRoleAssignmentByInternalIdAsync(1, request),
            _ => service.RemovePersonAgileRoleAssignmentByInternalIdAsync(1, request)
        });
        Assert.Contains(operation == "AssignLabor" ? "gobierno de asignaciones" : "Cuentas receptoras", error.Message, StringComparison.Ordinal);
        Assert.False(db.ChangeTracker.HasChanges());
    }

    [Fact]
    public async Task SimulatedAssignmentDoesNotCreateAnEffectiveLaborSource()
    {
        await using var db = CreateDatabase();
        var person = new Person { EmployeeNumber = "SIM-ASSIGN", FirstName = "Persona", LastName = "Simulación" };
        var role = new LaborRole { Code = "SIM-ASSIGN", Name = "Rol simulado" };
        db.AddRange(person, role);
        await db.SaveChangesAsync();
        var audit = new RecordingAuditWriter();
        var calculation = new EffectiveAccessCalculationService(db);
        var recipients = new ApplicationConnectorAccountRecipientAccessService(db, calculation, new AccessGovernancePolicyService(db), audit);
        var service = new AccessImpactService(db, audit, calculation, new PassThroughSecretProtector(), recipients);
        var result = await service.AssignLaborRoleByInternalIdAsync(person.Id, role.Id, new AccessImpactRequest(DryRun: true));
        Assert.True(result!.Success);
        db.ChangeTracker.Clear();
        Assert.Empty(await db.PersonAdditionalLaborRoleAssignments.IgnoreQueryFilters().ToArrayAsync());
        Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
    }

    [Fact]
    public async Task ExpirationQueuesGovernedRemovalOnceAndKeepsAssignmentUntilWorkerSucceeds()
    {
        await using var db = CreateDatabase();
        var now = DateTimeOffset.UtcNow;
        var person = new Person { EmployeeNumber = "P-004", FirstName = "Damián", LastName = "Vencimiento" };
        var laborRole = new LaborRole { Code = "LR-EXPIRE", Name = "Rol temporal" };
        db.AddRange(person, laborRole);
        await db.SaveChangesAsync();
        var expired = new PersonAdditionalLaborRoleAssignment
        {
            PersonId = person.Id,
            LaborRoleId = laborRole.Id,
            Status = "Active",
            ValidFrom = now.AddDays(-10),
            ValidTo = now.AddMinutes(-1)
        };
        var future = new PersonAdditionalLaborRoleAssignment
        {
            PersonId = person.Id,
            LaborRoleId = laborRole.Id,
            Status = "Active",
            ValidFrom = now,
            ValidTo = now.AddDays(1)
        };
        db.PersonAdditionalLaborRoleAssignments.AddRange(expired, future);
        await db.SaveChangesAsync();

        var service = new PersonAdditionalLaborRoleExpirationService(db);
        Assert.Equal(1, await service.DiscoverDueAsync(now));
        Assert.Equal(0, await service.DiscoverDueAsync(now));

        var queued = Assert.Single(await db.ExecutionQueueItems.AsNoTracking().ToListAsync());
        Assert.Equal(ExecutionQueueTypes.LaborRoleRemoval, queued.JobType);
        Assert.Equal(nameof(PersonAdditionalLaborRoleAssignment), queued.EntityType);
        Assert.Equal(expired.Id, queued.EntityId.GetValueOrDefault());
        Assert.Equal(ExecutionQueueStatuses.Queued, queued.Status);
        using var payload = JsonDocument.Parse(queued.PayloadJson);
        Assert.Equal(person.Id, payload.RootElement.GetProperty("personId").GetInt64());
        Assert.Equal(expired.Id, payload.RootElement.GetProperty("assignmentId").GetInt64());
        Assert.True(payload.RootElement.GetProperty("execute").GetBoolean());
        Assert.False(payload.RootElement.GetProperty("dryRun").GetBoolean());
        Assert.Equal(2, await db.PersonAdditionalLaborRoleAssignments.IgnoreQueryFilters().CountAsync());
    }

    private static SataxisDbContext CreateDatabase()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase("person-additional-labor-role-lifecycle-" + Guid.NewGuid().ToString("N"))
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        var db = new SataxisDbContext(options);
        db.Database.EnsureCreated();
        return db;
    }

    private sealed class RecordingAuditWriter : IAuditWriter
    {
        public List<(string Action, object? OldValues)> Events { get; } = new();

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
            Events.Add((action, oldValues));
            return Task.CompletedTask;
        }
    }

    private sealed class PassThroughSecretProtector : IConfigurationSecretProtector
    {
        public bool IsProtected(string? value)
        {
            return false;
        }
        public string Protect(string? plainText)
        {
            return plainText ?? string.Empty;
        }
        public string Unprotect(string? protectedOrPlainText)
        {
            return protectedOrPlainText ?? string.Empty;
        }
    }
}
