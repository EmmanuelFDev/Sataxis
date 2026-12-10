using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Application.Tests;

public sealed partial class TechnicalPartialUpdateSqlTests
{
    [LiveSqlServerTheory, InlineData(true), InlineData(false), Trait("Category", "LiveConnector")]
    public async Task TechnicalRetirementKeepsItsApprovalTargetsAndQueueProgressAcrossRollbackAndRetry(bool role)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture); await using var db = fixture.CreateContext();
        var (requester, approver) = await SeedGovernanceActorsAsync(db);
        var person = new Person { EmployeeNumber = "PERSONA", FirstName = "Persona", LastName = "Prueba" };
        var labor = new LaborRole { Code = "LABOR", Name = "Rol de prueba" };
        db.AddRange(person, labor); await db.SaveChangesAsync();
        var technicalRole = await db.TechnicalRoles.SingleAsync();
        var permission = await db.TechnicalPermissions.SingleAsync();
        db.Add(new PersonAdditionalLaborRoleAssignment { PersonId = person.Id, LaborRoleId = labor.Id,
            ValidFrom = DateTimeOffset.UtcNow.AddDays(-1) });
        if (role)
        {
            db.Add(new TechnicalRolePermission { TechnicalRoleId = technicalRole.Id, TechnicalPermissionId = permission.Id });
            db.Add(new LaborRoleTechnicalRoleRequirement { LaborRoleId = labor.Id, TechnicalRoleId = technicalRole.Id });
        }
        else db.Add(new LaborRoleTechnicalPermissionRequirement { LaborRoleId = labor.Id, TechnicalPermissionId = permission.Id });
        db.Add(TechnicalPolicy(role ? nameof(TechnicalRole) : nameof(TechnicalPermission),
            role ? ExecutionOperationTypes.ChangeTechnicalComposition : ExecutionOperationTypes.Deactivate, approver));
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var service = GovernanceService(db, requester);
        var taskPublicId = role
            ? (await service.SaveTechnicalRoleAsync(seed.Role,
                PutTechnicalRoleRequest.From((await service.GetTechnicalRoleAsync(seed.Role))!).ToSaveRequest() with { TechnicalPermissionIds = [], Reason = "Retirar la composición técnica" })).ModelChangeTaskId!.Value
            : (await service.SaveTechnicalPermissionAsync(seed.Permission,
                PutTechnicalPermissionRequest.From((await service.GetTechnicalPermissionAsync(seed.Permission))!).ToSaveRequest() with { Status = "Inactive", Reason = "Desactivar el Permiso Técnico" })).ModelChangeTaskId!.Value;
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == taskPublicId);
        Assert.Equal(role ? ExecutionOperationTypes.ChangeTechnicalComposition : ExecutionOperationTypes.Deactivate, task.OperationType);
        Assert.Equal(ExecutionQueueStatuses.Paused, task.Status);
        task.Status = ExecutionQueueStatuses.Running; task.LockedByWorkerName = "worker-modelo-tecnico";
        task.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10); await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ApplyProposedModelByInternalTaskIdAsync(task.Id));
        task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == taskPublicId);
        task.Status = ExecutionQueueStatuses.Paused; await db.SaveChangesAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await new AccessChangeTaskApplicationService(db, new GovernanceActor(approver))
            .ApproveAsync(taskPublicId, new("Retiro aprobado"))).Status);
        task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == taskPublicId);
        task.Status = ExecutionQueueStatuses.Running; task.LockedByWorkerName = "worker-modelo-tecnico";
        task.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10); await db.SaveChangesAsync();
        var flows = JsonSerializer.Serialize(await db.ApprovalWorkflows.AsNoTracking().ToArrayAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(() => Service(db, new FailingAudit()).ApplyProposedModelByInternalTaskIdAsync(task.Id));
        await using (var rollback = fixture.CreateContext())
        {
            var snapshot = await rollback.AccessChangeEntitySnapshots.SingleAsync();
            Assert.Null(snapshot.AppliedAt); Assert.Null(snapshot.ApplicationCheckpointJson);
            Assert.Equal(role ? 1 : 0, await rollback.TechnicalRolePermissions.CountAsync());
            Assert.Equal("Active", (await rollback.TechnicalPermissions.SingleAsync()).Status);
        }
        var people = await SataxisEfTransaction.ExecuteAsync(db, async ct =>
        {
            var affected = await Service(db).ApplyProposedModelByInternalTaskIdAsync(task.Id, ct);
            await AssertTechnicalQueueProgressAsync(fixture, task.Id);
            var scope = await new PolicyAccessReconciliationExecutionScopeService(db).ReadOriginScopeAsync(task.Id, person.Id, ct);
            Assert.Equal(new[] { permission.Id }, scope!.RemovedTechnicalPermissionIds);
            Assert.Empty(scope.GrantTechnicalPermissionIds!);
            return affected;
        }, isolationLevel: IsolationLevel.Serializable);
        Assert.Equal(new[] { person.Id }, people);
        await using var verify = fixture.CreateContext();
        Assert.Equal(flows, JsonSerializer.Serialize(await verify.ApprovalWorkflows.AsNoTracking().ToArrayAsync()));
        var persistedTask = await verify.ExecutionQueueItems.SingleAsync();
        Assert.Null(PolicyAccessReconciliationCheckpoint.Read(persistedTask.ResultJson));
        // El mantenimiento autorizado de la misma Conexión no obliga a volver a aprobar el retiro.
        (await verify.TechnicalConnections.SingleAsync()).ConfigurationJson = "{\"server\":\"corregido.example.invalid\"}";
        persistedTask.ResultJson = "{}"; await verify.SaveChangesAsync();
        Assert.Equal(people, await Service(verify).ApplyProposedModelByInternalTaskIdAsync(task.Id));
        Assert.Single(await verify.AuditLogs.Where(x => x.Action == "ApplyTechnicalModelProposal").ToArrayAsync());
    }
}
