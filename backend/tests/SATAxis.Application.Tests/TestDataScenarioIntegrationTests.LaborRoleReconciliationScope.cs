using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.LaborRoles;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

public sealed partial class TestDataScenarioIntegrationTests
{
    private static async Task AssertLaborRoleDeltaIncludesPhysicalRolesAsync(SataxisDbContext db,
        IApplicationConnectorAccountRecipientAccessService recipients, long personId, long technicalRoleId, Guid technicalRolePublicId)
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new PolicyAccessReconciliationScopeService(db).ForLaborRoleChangeAsync(personId, "{}", default));
        var laborRole = new LaborRole { Code = "SCOPE-LABOR-MODEL", Name = "Cambio de composición de Rol Laboral", Status = "Active" };
        db.Add(laborRole);
        await db.SaveChangesAsync();
        db.Add(new PersonAdditionalLaborRoleAssignment { PersonId = personId, LaborRoleId = laborRole.Id });
        await db.SaveChangesAsync();
        var audit = new NullAuditWriter();
        var actor = new TestCurrentSysUserService
        { SysUserPublicId = await db.SysUsers.Where(x => x.Username == "admin").Select(x => x.PublicId).SingleAsync() };
        var modelTasks = new AccessChangeTaskApplicationService(db, actor);
        var population = new AccessImpactPopulationQuery(db);
        var queueService = new ExecutionQueueService(db);
        var impact = new AccessImpactService(db, audit, new EffectiveAccessCalculationService(db),
            new PassThroughSecretProtector(), recipients, modelTasks: modelTasks);
        var models = new LaborRoleModelService(db, new TechnicalAccessCatalogService(db), audit, modelTasks, population, null!);
        var handler = new AccessImpactQueueJobHandler(impact, population, null!, null!, null!, null!, null!, executionQueue: queueService);
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer(db.Database.GetConnectionString(), sql => sql.CommandTimeout(120)
                .MigrationsHistoryTable("__EFMigrationsHistory", SataxisDbContext.DefaultSchema)).Options;
        await using var runtimeServices = CreateReconciliationRuntimeServices(options);
        var granted = JsonSerializer.Serialize(new { Status = "Active", TechnicalRoleIds = new[] { technicalRolePublicId }, TechnicalPermissionIds = Array.Empty<Guid>() });
        foreach (var phase in new[] { "Grant", "Rename", "Revoke" })
        {
            var current = (await models.GetAsync(laborRole.PublicId))!;
            var saved = await models.SaveAsync(laborRole.PublicId, new SaveLaborRoleModelRequest(
                current.Code, phase == "Rename" ? "Sólo cambió el nombre" : current.Name,
                current.Description, current.Criticality, current.Status,
                phase == "Revoke" ? [] : [technicalRolePublicId], [], current.RowVersion,
                "Cambio de Rol Laboral sin permisos directos"));
            Assert.NotNull(saved.ModelChangeTaskId);
            db.ChangeTracker.Clear();
            var queue = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == saved.ModelChangeTaskId);
            var operationType = phase == "Rename" ? ExecutionOperationTypes.UpdateAttributes : ExecutionOperationTypes.ChangeTechnicalComposition;
            Assert.Equal(operationType, queue.OperationType);
            Assert.Equal(ExecutionQueueTypes.LaborRoleModelApplication, queue.JobType);
            if (queue.Status == ExecutionQueueStatuses.Paused)
            {
                Assert.Equal(UseCaseHttpStatus.Ok, (await modelTasks.ApplyNowAsync(new AccessChangeTaskSelectionRequest(
                    [queue.PublicId], "Despachar el cambio de Rol Laboral de la prueba"))).Status);
                db.ChangeTracker.Clear();
                queue = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == saved.ModelChangeTaskId);
            }
            Assert.Equal(ExecutionQueueStatuses.Queued, queue.Status);
            queue.Status = ExecutionQueueStatuses.Running;
            queue.Attempts = 1;
            queue.LockedByWorkerName = "PruebaAlcanceRol";
            queue.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10);
            await db.SaveChangesAsync();
            var existingIds = await db.AccessRemediationTasks.Select(x => x.Id).ToArrayAsync();
            await using (var runtime = CreateReconciliationRuntime(runtimeServices, queue.Id, queue.LockedByWorkerName))
            {
                var result = JsonSerializer.SerializeToElement(await handler.HandleAsync(new ExecutionQueueJobContext(
                    (await queueService.GetByInternalIdAsync(queue.Id))!, QueuePayload.Parse(queue.PayloadJson), runtime), default));
                Assert.Equal(0, result.GetProperty("failed").GetInt32());
            }
            db.ChangeTracker.Clear();
            var children = await db.ExecutionQueueItems.Where(x => x.ParentExecutionQueueItemId == queue.Id
                && x.JobType == ExecutionQueueTypes.AccessModelPersonReconciliation).ToArrayAsync();
            if (phase == "Rename") Assert.InRange(children.Length, 0, 1);
            else Assert.Single(children);
            var personChild = children.SingleOrDefault();
            if (personChild is not null)
            {
                Assert.Equal(personId, personChild.EntityId);
                var operation = JsonSerializer.Deserialize<AccessModelPersonReconciliationRequest>(personChild.PayloadJson,
                    new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
                Assert.NotNull(operation.ReasonContext);
                Assert.Empty(operation.AffectedTechnicalPermissionIds!);
                Assert.NotNull(operation.ReconciliationScope);
                if (phase == "Rename") Assert.Empty(operation.ReconciliationScope.TechnicalRoleIds);
                else Assert.Equal(new[] { technicalRoleId }, operation.ReconciliationScope.TechnicalRoleIds);
                Assert.Empty(operation.ReconciliationScope.TechnicalPermissionIds);
                personChild.Status = ExecutionQueueStatuses.Running;
                personChild.Attempts = 1;
                personChild.LockedByWorkerName = "PruebaAlcanceRol";
                personChild.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10);
                await db.SaveChangesAsync();
                await using var runtime = CreateReconciliationRuntime(runtimeServices, personChild.Id, personChild.LockedByWorkerName);
                await handler.HandleAsync(new ExecutionQueueJobContext((await queueService.GetByInternalIdAsync(personChild.Id))!,
                    QueuePayload.Parse(personChild.PayloadJson), runtime), default);
            }
            db.ChangeTracker.Clear();
            var tasks = await db.AccessRemediationTasks.Where(x => !existingIds.Contains(x.Id)).ToArrayAsync();
            if (phase == "Rename") Assert.Empty(tasks);
            else
            {
                var causedTaskIds = db.Set<AccessRemediationTaskOrigin>().Where(x => !x.IsDeleted
                    && x.ExecutionQueueItemId == personChild!.Id).Select(x => x.AccessRemediationTaskId);
                var causedTasks = await db.AccessRemediationTasks.Where(x => causedTaskIds.Contains(x.Id)).ToArrayAsync();
                Assert.Contains(causedTasks, x => x.TechnicalRoleId == technicalRoleId && x.RemediationType == "GovernedRole" + phase);
                Assert.All(tasks.Where(x => x.TechnicalPermissionId.HasValue || x.TechnicalRoleId.HasValue),
                    x => { Assert.Equal(technicalRoleId, x.TechnicalRoleId); Assert.Null(x.TechnicalPermissionId); });
            }
            if (personChild is not null)
            {
                var childId = personChild.Id;
                var storedChild = await db.ExecutionQueueItems.SingleAsync(x => x.Id == childId);
                storedChild.Status = ExecutionQueueStatuses.Completed;
                storedChild.FinishedAt = DateTimeOffset.UtcNow;
            }
            queue = await db.ExecutionQueueItems.SingleAsync(x => x.Id == queue.Id);
            queue.Status = ExecutionQueueStatuses.Completed;
            queue.FinishedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
        }
        var statusPayload = JsonSerializer.Serialize(new { beforeJson = granted,
            afterJson = JsonSerializer.Serialize(new { Status = "Inactive", TechnicalRoleIds = new[] { technicalRolePublicId }, TechnicalPermissionIds = Array.Empty<Guid>() }) });
        var statusScope = await new PolicyAccessReconciliationScopeService(db).ForLaborRoleChangeAsync(personId, statusPayload, default);
        Assert.Empty(statusScope.RequestedTechnicalRoleIds);
        Assert.Contains(technicalRoleId, statusScope.TechnicalRoleIds);
        Assert.Contains(technicalRoleId, statusScope.RemovedTechnicalRoleIds!);
        Assert.Empty(statusScope.GrantTechnicalRoleIds!);
        await AssertAdditionalRemovalKeepsApprovedScopeAsync(db, recipients, personId, technicalRoleId);
    }

    private static async Task AssertAdditionalRemovalKeepsApprovedScopeAsync(SataxisDbContext db,
        IApplicationConnectorAccountRecipientAccessService recipients, long personId, long technicalRoleId)
    {
        var removedRole = new LaborRole { Code = "SCOPE-ADDITIONAL-REMOVE", Name = "Rol adicional a retirar" };
        var retainedRole = new LaborRole { Code = "SCOPE-ADDITIONAL-KEEP", Name = "Otro origen vigente" };
        db.AddRange(removedRole, retainedRole);
        await db.SaveChangesAsync();
        db.AddRange(new LaborRoleTechnicalRoleRequirement { LaborRoleId = removedRole.Id, TechnicalRoleId = technicalRoleId },
            new LaborRoleTechnicalRoleRequirement { LaborRoleId = retainedRole.Id, TechnicalRoleId = technicalRoleId });
        var assignment = new PersonAdditionalLaborRoleAssignment { PersonId = personId, LaborRoleId = removedRole.Id,
            ValidFrom = DateTimeOffset.UtcNow.AddDays(-1) };
        var retained = new PersonAdditionalLaborRoleAssignment { PersonId = personId, LaborRoleId = retainedRole.Id,
            ValidFrom = DateTimeOffset.UtcNow.AddDays(-1) };
        db.AddRange(assignment, retained);
        await db.SaveChangesAsync();
        var audit = new NullAuditWriter();
        var actor = new TestCurrentSysUserService
        { SysUserPublicId = await db.SysUsers.Where(x => x.Username == "admin").Select(x => x.PublicId).SingleAsync() };
        var modelTasks = new AccessChangeTaskApplicationService(db, actor);
        var service = new FormalOrganizationRelationshipLifecycleService(db, audit,
            modelTasks, new AccessImpactPopulationQuery(db),
            new AccessImpactService(db, audit, new EffectiveAccessCalculationService(db), new PassThroughSecretProtector(), recipients, modelTasks: modelTasks), recipients);
        Assert.Equal(UseCaseHttpStatus.Created, (await service.DeletePersonAdditionalLaborRoleAssignmentByInternalIdAsync(
            assignment.Id, operationReason: "Retirar una causa conservando la otra justificación vigente")).Status);
        db.ChangeTracker.Clear();
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == nameof(PersonAdditionalLaborRoleAssignment)
            && x.EntityId == assignment.Id && x.JobType == ExecutionQueueTypes.FormalOrganizationLifecycle);
        var approved = PolicyAccessReconciliationCheckpoint.Read(task.ResultJson)!.PersonScopes[personId];
        Assert.Contains(technicalRoleId, approved.TechnicalRoleIds);
        Assert.Empty(approved.GrantTechnicalRoleIds!);
        if (task.Status == ExecutionQueueStatuses.Paused)
        {
            var taskId = task.Id;
            Assert.Equal(UseCaseHttpStatus.Ok, (await modelTasks.ApplyNowAsync(new AccessChangeTaskSelectionRequest(
                [task.PublicId], "Despachar la baja adicional conservando su alcance aprobado"))).Status);
            db.ChangeTracker.Clear();
            task = await db.ExecutionQueueItems.SingleAsync(x => x.Id == taskId);
        }
        Assert.Equal(ExecutionQueueStatuses.Queued, task.Status);
        var excluded = approved.TechnicalPermissionIds.ToArray();
        var foreignPermission = await db.TechnicalPermissions.Where(x => !x.IsDeleted && x.Status == "Active" && !excluded.Contains(x.Id))
            .OrderBy(x => x.Id).FirstAsync();
        db.Add(new LaborRoleTechnicalPermissionRequirement { LaborRoleId = removedRole.Id, TechnicalPermissionId = foreignPermission.Id });
        task.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        var existing = await db.AccessRemediationTasks.Select(x => x.Id).ToArrayAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await service.ApplyDeletePersonAdditionalLaborRoleAssignmentByInternalIdAsync(assignment.Id, task.Id)).Status);
        db.ChangeTracker.Clear();
        Assert.False(await db.PersonAdditionalLaborRoleAssignments.AnyAsync(x => x.Id == assignment.Id));
        Assert.True(await db.PersonAdditionalLaborRoleAssignments.AnyAsync(x => x.Id == retained.Id));
        var causedIds = db.Set<AccessRemediationTaskOrigin>().Where(x => !x.IsDeleted && x.ExecutionQueueItemId == task.Id)
            .Select(x => x.AccessRemediationTaskId);
        var caused = await db.AccessRemediationTasks.Where(x => !existing.Contains(x.Id) || causedIds.Contains(x.Id)).ToArrayAsync();
        Assert.DoesNotContain(caused, x => x.TechnicalPermissionId == foreignPermission.Id);
        Assert.All(caused.Where(x => x.TechnicalRoleId == technicalRoleId && x.RemediationType == "GovernedRoleRevoke"), x =>
        {
            Assert.Contains(x.Id, existing);
            Assert.Equal(AccessRemediationStatuses.Cancelled, x.Status);
        });
        var count = await db.AccessRemediationTasks.CountAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await service.ApplyDeletePersonAdditionalLaborRoleAssignmentByInternalIdAsync(assignment.Id, task.Id)).Status);
        db.ChangeTracker.Clear();
        Assert.Equal(count, await db.AccessRemediationTasks.CountAsync());
        Assert.NotNull((await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == task.Id)).AppliedAt);
        task = await db.ExecutionQueueItems.SingleAsync(x => x.Id == task.Id);
        task.Status = ExecutionQueueStatuses.Completed;
        task.FinishedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
    }
}
