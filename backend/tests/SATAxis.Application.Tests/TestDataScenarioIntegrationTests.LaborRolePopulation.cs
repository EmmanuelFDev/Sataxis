using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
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
    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public Task LaborRoleFirstApplicationResolvesCurrentPopulationThenFreezesChildrenAndRetriesSql()
        => WithAccessImpactSqlFixtureAsync(async fixture =>
        {
            await fixture.TestData.LoadAsync("Población vigente de Rol Laboral; base SQL aislada");
            var db = fixture.Db;
            var permissions = await db.TechnicalPermissions.AsNoTracking().Where(x => !x.IsDeleted && x.Status == "Active")
                .OrderBy(x => x.Id).Take(3).ToArrayAsync();
            var queueService = new ExecutionQueueService(db, audit: PartialUpdateSqlFixture.Audit(db));
            var tasks = new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService(), executionQueue: queueService);
            var population = new AccessImpactPopulationQuery(db);
            var models = new LaborRoleModelService(db, new TechnicalAccessCatalogService(db), new NullAuditWriter(), tasks, population, null!);
            var options = new DbContextOptionsBuilder<SataxisDbContext>().UseSqlServer(db.Database.GetConnectionString(),
                sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", SataxisDbContext.DefaultSchema)).Options;
            await using var services = CreateReconciliationRuntimeServices(options);
            foreach (var initialCount in new[] { 1, 0 })
            {
                var role = new LaborRole { Code = "POPULATION-" + initialCount, Name = "Rol de población vigente", Status = "Active" };
                var people = Enumerable.Range(1, 3).Select(index => new Person { EmployeeNumber = $"POP-{initialCount}-{index}",
                    FirstName = "Persona", LastName = index.ToString(), EmploymentStatus = "Active" }).ToArray();
                db.Add(role);
                db.AddRange(people);
                await db.SaveChangesAsync();
                db.Add(new LaborRoleTechnicalPermissionRequirement { LaborRoleId = role.Id, TechnicalPermissionId = permissions[0].Id });
                if (initialCount == 1) db.Add(new PersonAdditionalLaborRoleAssignment { PersonId = people[0].Id, LaborRoleId = role.Id });
                await db.SaveChangesAsync();
                var original = (await models.GetAsync(role.PublicId))!;
                await models.SaveAsync(role.PublicId, new SaveLaborRoleModelRequest(original.Code, original.Name, original.Description,
                    original.Criticality, original.Status, [], [permissions[0].PublicId, permissions[1].PublicId], original.RowVersion));
                db.ChangeTracker.Clear();
                var parent = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == nameof(LaborRole) && x.EntityId == role.Id);
                var initialScope = PolicyAccessReconciliationCheckpoint.Read(parent.ResultJson)!;
                Assert.False(initialScope.PopulationResolved);
                Assert.Equal(initialCount, initialScope.PersonScopes.Count);
                Assert.Equal(new[] { permissions[1].Id }, initialScope.PopulationScope!.TechnicalPermissionIds);
                var requestPayload = parent.PayloadJson;
                for (var index = initialCount; index < 2; index++)
                    db.Add(new PersonAdditionalLaborRoleAssignment { PersonId = people[index].Id, LaborRoleId = role.Id });
                parent.Status = ExecutionQueueStatuses.Queued;
                parent.AvailableAt = DateTimeOffset.UtcNow.AddMinutes(-1);
                parent.PauseRequested = false;
                parent.CancelRequested = false;
                var competingJobs = await db.ExecutionQueueItems
                    .Where(x => x.Id != parent.Id
                                && (x.Status == ExecutionQueueStatuses.Queued
                                    || x.Status == ExecutionQueueStatuses.Scheduled
                                    || x.Status == ExecutionQueueStatuses.Retry
                                    || x.Status == ExecutionQueueStatuses.Running
                                    || x.Status == ExecutionQueueStatuses.Paused))
                    .ToArrayAsync();
                foreach (var competingJob in competingJobs)
                {
                    competingJob.Status = ExecutionQueueStatuses.Completed;
                    competingJob.FinishedAt = DateTimeOffset.UtcNow;
                    competingJob.LockedByWorkerName = string.Empty;
                    competingJob.LockedUntil = null;
                }
                await db.SaveChangesAsync();
                await queueService.ResumeGlobalAsync("Preparar reclamo real del Worker en la prueba SQL");
                db.ChangeTracker.Clear();
                var claimed = await queueService.ClaimNextAsync(
                    "population-sql-worker",
                    TimeSpan.FromMinutes(10));
                Assert.NotNull(claimed);
                Assert.Equal(parent.Id, claimed.Id);
                parent = await db.ExecutionQueueItems.SingleAsync(x => x.Id == parent.Id);
                // Perder el alcance bloquea antes de aplicar el modelo, no recién al ejecutar sus hijos.
                var preparedResult = parent.ResultJson;
                parent.ResultJson = "{}";
                await db.SaveChangesAsync();
                var missingScopeImpact = new AccessImpactService(db, new NullAuditWriter(),
                    new EffectiveAccessCalculationService(db), new PassThroughSecretProtector());
                using var requestDocument = JsonDocument.Parse(requestPayload);
                var afterJson = requestDocument.RootElement.GetProperty("afterJson").GetString()!;
                var missingScopeError = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                    missingScopeImpact.ApplyLaborRoleModelChangeByInternalIdAsync(role.Id, afterJson, parent.Id));
                Assert.Contains("alcance técnico", missingScopeError.Message, StringComparison.Ordinal);
                db.ChangeTracker.Clear();
                parent = await db.ExecutionQueueItems.SingleAsync(x => x.Id == parent.Id);
                Assert.Equal("{}", parent.ResultJson);
                Assert.False(await db.ExecutionQueueItems.AnyAsync(x => x.ParentExecutionQueueItemId == parent.Id));
                Assert.Equal(new[] { permissions[0].Id }, await db.LaborRoleTechnicalPermissionRequirements
                    .Where(x => x.LaborRoleId == role.Id).Select(x => x.TechnicalPermissionId).ToArrayAsync());
                parent.ResultJson = preparedResult;
                await db.SaveChangesAsync();
                // Un fallo posterior a confirmar la población debe revertir población y modelo juntos.
                var failingImpact = new AccessImpactService(db, new FailingLaborRolePopulationAudit(),
                    new EffectiveAccessCalculationService(db), new PassThroughSecretProtector());
                await Assert.ThrowsAsync<InvalidOperationException>(() =>
                    failingImpact.ApplyLaborRoleModelChangeByInternalIdAsync(role.Id, afterJson, parent.Id));
                db.ChangeTracker.Clear();
                parent = await db.ExecutionQueueItems.SingleAsync(x => x.Id == parent.Id);
                Assert.False(PolicyAccessReconciliationCheckpoint.Read(parent.ResultJson)!.PopulationResolved);
                Assert.Equal(initialCount, PolicyAccessReconciliationCheckpoint.Read(parent.ResultJson)!.PersonScopes.Count);
                Assert.Equal(new[] { permissions[0].Id }, await db.LaborRoleTechnicalPermissionRequirements
                    .Where(x => x.LaborRoleId == role.Id).Select(x => x.TechnicalPermissionId).ToArrayAsync());
                var impact = new AccessImpactService(db, new NullAuditWriter(), new EffectiveAccessCalculationService(db), new PassThroughSecretProtector());
                var handler = new AccessImpactQueueJobHandler(impact, population, null!, null!, null!, null!, null!, executionQueue: queueService);
                await using var runtime = CreateReconciliationRuntime(services, parent.Id, parent.LockedByWorkerName);
                var context = new ExecutionQueueJobContext((await queueService.GetByInternalIdAsync(parent.Id))!, QueuePayload.Parse(requestPayload), runtime);
                var result = JsonSerializer.SerializeToElement(await handler.HandleAsync(context, default));
                Assert.Equal(initialCount, result.GetProperty("affectedPersons").GetInt32());
                Assert.Equal(2, result.GetProperty("reconciledPersons").GetInt32());
                Assert.Equal(2, result.GetProperty("queued").GetInt32());
                db.ChangeTracker.Clear();
                parent = await db.ExecutionQueueItems.SingleAsync(x => x.Id == parent.Id);
                var frozen = PolicyAccessReconciliationCheckpoint.Read((await queueService.GetByInternalIdAsync(parent.Id))!.ResultJson)!;
                Assert.True(frozen.PopulationResolved);
                Assert.Equal(people.Take(2).Select(x => x.Id).Order(), frozen.PersonScopes.Keys.Order());
                var children = await db.ExecutionQueueItems.AsNoTracking().Where(x => x.ParentExecutionQueueItemId == parent.Id).ToArrayAsync();
                Assert.Equal(2, children.Length);
                Assert.All(children, child => {
                    var request = JsonSerializer.Deserialize<AccessModelPersonReconciliationRequest>(child.PayloadJson)!;
                    Assert.Contains(request.PersonId, people.Take(2).Select(x => x.Id));
                    Assert.Equal(new[] { permissions[1].Id }, request.ReconciliationScope!.TechnicalPermissionIds);
                    Assert.DoesNotContain(permissions[0].Id, request.ReconciliationScope.TechnicalPermissionIds);
                    Assert.DoesNotContain(permissions[2].Id, request.ReconciliationScope.TechnicalPermissionIds);
                });
                var frozenJson = JsonSerializer.Serialize(frozen);
                db.Add(new PersonAdditionalLaborRoleAssignment { PersonId = people[2].Id, LaborRoleId = role.Id });
                parent.Attempts = 2;
                await db.SaveChangesAsync();
                db.ChangeTracker.Clear();
                var retry = new ExecutionQueueJobContext((await queueService.GetByInternalIdAsync(parent.Id))!, QueuePayload.Parse(requestPayload), runtime);
                var retryResult = JsonSerializer.SerializeToElement(await handler.HandleAsync(retry, default));
                Assert.Equal(2, retryResult.GetProperty("reconciledPersons").GetInt32());
                db.ChangeTracker.Clear();
                Assert.Equal(2, await db.ExecutionQueueItems.CountAsync(x => x.ParentExecutionQueueItemId == parent.Id));
                Assert.Equal(frozenJson, JsonSerializer.Serialize(PolicyAccessReconciliationCheckpoint.Read(
                    (await queueService.GetByInternalIdAsync(parent.Id))!.ResultJson)));
                Assert.Equal(requestPayload, (await db.ExecutionQueueItems.SingleAsync(x => x.Id == parent.Id)).PayloadJson);

                // Un cambio descriptivo usa gobierno, pero no vuelve a reconciliar la población del Rol.
                parent = await db.ExecutionQueueItems.SingleAsync(x => x.Id == parent.Id);
                parent.Status = ExecutionQueueStatuses.Completed;
                foreach (var child in await db.ExecutionQueueItems.Where(x => x.ParentExecutionQueueItemId == parent.Id).ToListAsync())
                    child.Status = ExecutionQueueStatuses.Completed;
                await db.SaveChangesAsync();
                var effective = (await models.GetAsync(role.PublicId))!;
                var pendingMetadata = await models.SaveAsync(role.PublicId,
                    PutLaborRoleModelRequest.From(effective).ToSaveRequest() with { Name = "Nombre gobernado" });
                Assert.Equal(effective.Name, pendingMetadata.Name);
                Assert.Empty(pendingMetadata.TechnicalRoleRemovalPendingIds);
                Assert.Empty(pendingMetadata.TechnicalPermissionRemovalPendingIds);
                db.ChangeTracker.Clear();
                var metadataTask = await db.ExecutionQueueItems
                    .Where(x => x.EntityType == nameof(LaborRole) && x.EntityId == role.Id)
                    .OrderByDescending(x => x.Id).FirstAsync();
                Assert.Equal(ExecutionOperationTypes.UpdateAttributes, metadataTask.OperationType);
                metadataTask.Status = ExecutionQueueStatuses.Running;
                await db.SaveChangesAsync();
                using var metadataPayload = JsonDocument.Parse(metadataTask.PayloadJson);
                Assert.Empty(metadataPayload.RootElement.GetProperty("personIds").EnumerateArray());
                await impact.ApplyLaborRoleModelChangeByInternalIdAsync(role.Id,
                    metadataPayload.RootElement.GetProperty("afterJson").GetString()!, metadataTask.Id);
                db.ChangeTracker.Clear();
                metadataTask = await db.ExecutionQueueItems.SingleAsync(x => x.Id == metadataTask.Id);
                var metadataScope = PolicyAccessReconciliationCheckpoint.Read((await queueService.GetByInternalIdAsync(metadataTask.Id))!.ResultJson)!;
                Assert.True(metadataScope.PopulationResolved);
                Assert.Empty(metadataScope.PersonScopes);
                Assert.Equal("Nombre gobernado", (await db.LaborRoles.SingleAsync(x => x.Id == role.Id)).Name);
                Assert.Equal(new[] { permissions[0].Id, permissions[1].Id }.Order(),
                    (await db.LaborRoleTechnicalPermissionRequirements.Where(x => x.LaborRoleId == role.Id)
                        .Select(x => x.TechnicalPermissionId).ToArrayAsync()).Order());
            }
        });

    private sealed class FailingLaborRolePopulationAudit : IAuditWriter
    {
        public Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId,
            object? oldValues = null, object? newValues = null, string result = "Success", string justification = "",
            CancellationToken cancellationToken = default, string? module = null, string? category = null,
            string? severity = null, string? eventType = null, string? message = null, string? errorCode = null,
            string? source = null, Guid? sysUserPublicIdOverride = null, string? usernameOverride = null)
            => throw new InvalidOperationException("Fallo de auditoría posterior a resolver la población.");
    }
}
