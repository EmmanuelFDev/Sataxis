using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class TestDataScenarioIntegrationTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task AgileDiscoveryPreservesOperationalPauseUntilExplicitResumeSql()
        => WithAccessImpactSqlFixtureAsync(async fixture =>
        {
            var db = fixture.Db;
            var now = DateTimeOffset.UtcNow;
            var person = new Person { EmployeeNumber = "EXP-PAUSE", FirstName = "Prueba", LastName = "Pausa", EmploymentStatus = "Active" };
            var tribe = new AgileTribe { Code = "EXP-PAUSE", Name = "Tribu de prueba", Status = "Activo" };
            var role = new AgileRole { Code = "EXP-PAUSE", Name = "Rol de prueba", Status = "Activo" };
            db.AddRange(person, tribe, role);
            await db.SaveChangesAsync();
            db.Add(new AgileStructureRoleConfiguration
            {
                StructureType = "Tribe", TribeId = tribe.Id, AgileRoleId = role.Id, Status = "Activo"
            });
            db.Add(new PersonAgileRoleAssignment { PersonId = person.Id, StructureType = "Tribe", TribeId = tribe.Id,
                AgileRoleId = role.Id, AssignmentMode = "Temporal", Status = "Activo", EndDate = now.AddMinutes(5) });
            await db.SaveChangesAsync();
            var discovery = new AgileExpirationService(db);
            await discovery.DiscoverDueAsync(now);
            db.ChangeTracker.Clear();
            var item = await db.ExecutionQueueItems.SingleAsync();
            var originalScope = item.ResultJson;
            Assert.Equal(person.Id, Assert.Single(PolicyAccessReconciliationCheckpoint.Read(originalScope)!.PersonScopes).Key);
            var originalDate = item.AvailableAt;
            var queue = new ExecutionQueueService(db, audit: PartialUpdateSqlFixture.Audit(db));
            await queue.PauseGlobalAsync("Prueba de pausa global");
            await discovery.DiscoverDueAsync(now);
            db.ChangeTracker.Clear();
            item = await db.ExecutionQueueItems.SingleAsync();
            Assert.Equal(ExecutionQueueStatuses.Paused, item.Status);
            Assert.True(item.PauseRequested);
            Assert.Contains("Pausa global", item.PauseReason);
            Assert.Equal(originalDate, item.AvailableAt);
            Assert.Equal(originalScope, item.ResultJson);
            await queue.ResumeGlobalAsync("Restaurar pausa global");
            db.ChangeTracker.Clear();
            item = await db.ExecutionQueueItems.SingleAsync();
            Assert.Equal(ExecutionQueueStatuses.Scheduled, item.Status);
            Assert.False(item.PauseRequested);

            await queue.PauseAsync(item.PublicId, "Pausa individual que se debe conservar");
            await discovery.DiscoverDueAsync(now);
            await queue.ResumeGlobalAsync("No retirar una pausa individual");
            db.ChangeTracker.Clear();
            item = await db.ExecutionQueueItems.SingleAsync();
            Assert.Equal(ExecutionQueueStatuses.Paused, item.Status);
            Assert.True(item.PauseRequested);
            Assert.Equal("Pausa individual que se debe conservar", item.PauseReason);
            await queue.ExecuteBulkActionAsync(new ExecutionQueueBulkActionRequest([item.PublicId], "resume", "Reanudar la pausa individual"));
            db.ChangeTracker.Clear();
            item = await db.ExecutionQueueItems.SingleAsync();
            Assert.Equal(ExecutionQueueStatuses.Scheduled, item.Status);
            Assert.False(item.PauseRequested);

            // Estado producido por la versión anterior: debe admitir una reanudación explícita.
            item.PauseRequested = true;
            item.PauseReason = "";
            await db.SaveChangesAsync();
            await queue.ExecuteBulkActionAsync(new ExecutionQueueBulkActionRequest([item.PublicId], "resume", "Recuperar orden de pausa pendiente"));
            db.ChangeTracker.Clear();
            item = await db.ExecutionQueueItems.SingleAsync();
            Assert.False(item.PauseRequested);
            Assert.Equal(originalDate, item.AvailableAt);

            // El fin ya autorizado no exige otro voto. Una pausa operativa sigue siendo independiente.
            var approver = new SysUser { Username = "expiration-reviewer", DisplayName = "Revisor de vencimientos", IsActive = true };
            db.Add(approver);
            await db.SaveChangesAsync();
            var approverRole = new SysRole { Code = SysRoleCodes.IamAdministrator, Name = "Administración IAM", IsActive = true };
            db.Add(approverRole);
            await db.SaveChangesAsync();
            db.Add(new SysUserRole { SysUserId = approver.Id, SysRoleId = approverRole.Id });
            await db.SaveChangesAsync();
            var payload = JsonNode.Parse(item.PayloadJson)!.AsObject();
            payload["requiredApprovalCount"] = 1;
            payload["approvalLevels"] = JsonSerializer.SerializeToNode(new[] { new ApprovalLevelDefinition { UserId = approver.PublicId } },
                new JsonSerializerOptions(JsonSerializerDefaults.Web));
            item.PayloadJson = payload.ToJsonString();
            item.ResultJson = PolicyAccessReconciliationCheckpoint.Read(item.ResultJson)!.Write("{\"approved\":false}");
            item.Status = ExecutionQueueStatuses.Paused;
            item.PauseReason = "Pendiente de aprobación de vencimiento Agile";
            await db.SaveChangesAsync();
            await discovery.DiscoverDueAsync(now);
            db.ChangeTracker.Clear();
            item = await db.ExecutionQueueItems.SingleAsync();
            Assert.Equal(ExecutionQueueStatuses.Scheduled, item.Status);
            Assert.False(item.PauseRequested);
            Assert.Equal(string.Empty, item.PauseReason);
            Assert.Equal(originalDate, item.AvailableAt);
            using var refreshedPayload = JsonDocument.Parse(item.PayloadJson);
            Assert.Equal(0, refreshedPayload.RootElement.GetProperty("requiredApprovalCount").GetInt32());
            Assert.Empty(refreshedPayload.RootElement.GetProperty("approvalLevels").EnumerateArray());
        });
}
