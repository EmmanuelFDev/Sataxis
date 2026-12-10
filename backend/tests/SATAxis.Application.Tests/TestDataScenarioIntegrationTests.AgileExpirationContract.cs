using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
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
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task DiscoveredAgileExpirationExecutesItsOriginalPayloadAndRejectsTamperingSql()
        => WithAccessImpactSqlFixtureAsync(async fixture =>
        {
            var db = fixture.Db;
            var now = DateTimeOffset.UtcNow;
            var person = new Person { EmployeeNumber = "EXP-CONTRACT", FirstName = "Prueba", LastName = "Vencimiento", EmploymentStatus = "Active" };
            var tribe = new AgileTribe { Code = "EXP-CONTRACT", Name = "Tribu de prueba", Status = "Activo" };
            var role = new AgileRole { Code = "EXP-CONTRACT", Name = "Rol de prueba", Status = "Activo" };
            db.AddRange(person, tribe, role);
            await db.SaveChangesAsync();
            var assignment = new PersonAgileRoleAssignment
            {
                PersonId = person.Id, StructureType = "Tribe", TribeId = tribe.Id, AgileRoleId = role.Id,
                AssignmentMode = "Temporal", Status = "Activo", StartDate = now.AddMinutes(-5).UtcDateTime,
                EndDate = now.AddMinutes(-1).UtcDateTime
            };
            var configuration = new AgileStructureRoleConfiguration
            {
                StructureType = "Tribe", TribeId = tribe.Id, AgileRoleId = role.Id
            };
            db.AddRange(assignment, configuration);
            await db.SaveChangesAsync();
            await db.PersonAgileRoleAssignments.Where(x => x.Id == assignment.Id)
                .ExecuteUpdateAsync(set => set.SetProperty(x => x.CreatedAt, now.AddMinutes(-6)));
            await db.AgileStructureRoleConfigurations.Where(x => x.Id == configuration.Id)
                .ExecuteUpdateAsync(set => set.SetProperty(x => x.CreatedAt, now.AddMinutes(-6)));
            await new AgileExpirationService(db).DiscoverDueAsync(now);
            db.ChangeTracker.Clear();
            var item = await db.ExecutionQueueItems.SingleAsync(x => x.OperationType == ExecutionOperationTypes.Expire);
            var originalPayload = item.PayloadJson;
            var checkpoint = PolicyAccessReconciliationCheckpoint.Read(item.ResultJson)!;
            Assert.Equal(item.EntityType, checkpoint.EntityType);
            Assert.Equal(assignment.Id, checkpoint.EntityId);
            Assert.Equal(person.Id, Assert.Single(checkpoint.PersonScopes).Key);
            Assert.Empty(checkpoint.PersonScopes[person.Id].GrantTechnicalPermissionIds!);
            item.Status = ExecutionQueueStatuses.Running;
            item.Attempts = 1;
            item.LockedByWorkerName = "ContratoVencimiento";
            item.LockedUntil = now.AddMinutes(10);
            await db.SaveChangesAsync();
            var options = new DbContextOptionsBuilder<SataxisDbContext>()
                .UseSqlServer(db.Database.GetConnectionString()).Options;
            await using var services = CreateReconciliationRuntimeServices(options);
            await using var runtime = CreateReconciliationRuntime(services, item.Id, item.LockedByWorkerName);
            var queue = new ExecutionQueueService(db);
            var calculator = new EffectiveAccessCalculationService(db);
            var recipients = new ApplicationConnectorAccountRecipientAccessService(db, calculator,
                new AccessGovernancePolicyService(db), new NullAuditWriter(), queue);
            var impact = new AccessImpactService(db, new NullAuditWriter(), calculator, new PassThroughSecretProtector(), recipients);
            var handler = new AccessImpactQueueJobHandler(impact, new AccessImpactPopulationQuery(db), null!, null!, null!, null!, null!);
            var context = new ExecutionQueueJobContext((await queue.GetByInternalIdAsync(item.Id))!, QueuePayload.Parse(originalPayload), runtime);
            var result = JsonSerializer.SerializeToElement(await handler.HandleAsync(context, default));
            Assert.Equal(0, result.GetProperty("failed").GetInt32());
            Assert.Equal(1, result.GetProperty("reconciledPersons").GetInt32());
            Assert.Empty(await db.AccessRemediationTasks.ToListAsync());

            foreach (var payload in new[]
            {
                JsonSerializer.Serialize(new { entityType = nameof(PersonAgileRoleAssignment), entityId = assignment.Id, sourceType = nameof(PersonAgileRoleAssignment) }),
                JsonSerializer.Serialize(new { entityType = "AgileExpiration", entityId = assignment.Id + 1, sourceType = nameof(PersonAgileRoleAssignment) }),
                JsonSerializer.Serialize(new { entityType = "AgileExpiration", entityId = assignment.Id, sourceType = nameof(AgileTribe) })
            })
            {
                var invalid = new ExecutionQueueJobContext((await queue.GetByInternalIdAsync(item.Id))!, QueuePayload.Parse(payload), runtime);
                var error = await Assert.ThrowsAsync<InvalidOperationException>(() => handler.HandleAsync(invalid, default));
                Assert.Contains("no corresponde", error.Message);
            }
        });
}
