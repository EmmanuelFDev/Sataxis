using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class TestDataScenarioIntegrationTests
{
    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public Task OrganizationalPeriodsFreezeOnlyTheirChangedDestinationsSql()
        => WithAccessImpactSqlFixtureAsync(async fixture =>
        {
            await fixture.TestData.LoadAsync("Períodos organizativos acotados, SQL aislado");
            var db = fixture.Db;
            var permissions = await db.TechnicalPermissions.AsNoTracking()
                .Where(x => !x.IsDeleted && x.Status == "Active").Take(3).ToArrayAsync();
            Assert.Equal(3, permissions.Length);
            var person = new Person { EmployeeNumber = "PRUEBA-PERIODOS-ACOTADOS", FirstName = "Persona", LastName = "Períodos" };
            var oldRole = new LaborRole { Code = "PRUEBA-PERIODOS-ANTERIOR", Name = "Rol anterior" };
            var newRole = new LaborRole { Code = "PRUEBA-PERIODOS-NUEVO", Name = "Rol nuevo" };
            var oldPosition = new Position { Code = "PRUEBA-PERIODOS-ANTERIOR", Name = "Posición anterior" };
            var newPosition = new Position { Code = "PRUEBA-PERIODOS-NUEVO", Name = "Posición nueva" };
            db.AddRange(person, oldRole, newRole, oldPosition, newPosition);
            await db.SaveChangesAsync();
            var unitId = await db.OrganizationUnits.Where(x => !x.IsDeleted).Select(x => x.Id).FirstAsync();
            var oldPair = new OrganizationUnitPosition { OrganizationUnitId = unitId, PositionId = oldPosition.Id };
            var newPair = new OrganizationUnitPosition { OrganizationUnitId = unitId, PositionId = newPosition.Id };
            db.AddRange(oldPair, newPair,
                new PositionLaborRole { PositionId = oldPosition.Id, LaborRoleId = oldRole.Id },
                new PositionLaborRole { PositionId = newPosition.Id, LaborRoleId = newRole.Id });
            await db.SaveChangesAsync();
            db.AddRange(
                new LaborRoleTechnicalPermissionRequirement { LaborRoleId = oldRole.Id, TechnicalPermissionId = permissions[0].Id },
                new LaborRoleTechnicalPermissionRequirement { LaborRoleId = oldRole.Id, TechnicalPermissionId = permissions[2].Id },
                new LaborRoleTechnicalPermissionRequirement { LaborRoleId = newRole.Id, TechnicalPermissionId = permissions[1].Id },
                new LaborRoleTechnicalPermissionRequirement { LaborRoleId = newRole.Id, TechnicalPermissionId = permissions[2].Id });
            await db.SaveChangesAsync();
            db.Add(new ActionGovernancePolicy { Code = "POA_SCOPE_CREATION_IMMEDIATE", Name = "Alta directa explícita del fixture de alcance",
                EntityType = nameof(Person), OperationType = "AssignOrganizationalPosition",
                ExecutionMode = ActionExecutionModes.Immediate, Status = GovernancePolicyStatuses.Active, RequiredApprovalCount = 0 });
            await db.SaveChangesAsync();
            var tasks = new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService());
            var clock = new OrganizationalScopeClock(DateTimeOffset.UtcNow);
            var lifecycle = new PersonOrganizationalAssignmentLifecycleService(db, new NullAuditWriter(), tasks, clock);
            var created = await lifecycle.CreateAsync(new(person.PublicId, oldPair.PublicId, true,
                DateTimeOffset.UtcNow.AddDays(-10), null));
            Assert.True((int)created.Status < 400);
            db.ChangeTracker.Clear();
            var oldAssignment = await db.PersonOrganizationalAssignments.SingleAsync(x => x.PersonId == person.Id);
            var creation = await db.ExecutionQueueItems.AsNoTracking().SingleAsync(x =>
                x.EntityType == nameof(PersonOrganizationalAssignment) && x.EntityId == oldAssignment.Id);
            var creationScope = PolicyAccessReconciliationCheckpoint.Read(creation.ResultJson)!.PersonScopes[person.Id];
            Assert.Equal(new[] { permissions[0].Id, permissions[2].Id }.Order(), creationScope.GrantTechnicalPermissionIds!.Order());
            Assert.Empty(creationScope.RemovedTechnicalPermissionIds!);
            var moveAt = DateTimeOffset.UtcNow.AddMinutes(1);
            var moved = await lifecycle.MoveAsync(oldAssignment.PublicId, new(newPair.PublicId, moveAt,
                RowVersion: Convert.ToBase64String(oldAssignment.RowVersion), Reason: "Movimiento de prueba"));
            Assert.True((int)moved.Status < 400);
            var preparation = await db.ExecutionQueueItems.SingleAsync(x => x.EntityId == oldAssignment.Id
                && x.JobType == ExecutionQueueTypes.FormalOrganizationLifecycle && x.OperationType == ExecutionOperationTypes.Move);
            preparation.Status = ExecutionQueueStatuses.Running;
            await db.SaveChangesAsync();
            Assert.True((int)(await lifecycle.ApplyMovementByInternalIdAsync(oldAssignment.Id, preparation.Id)).Status < 400);
            preparation.Status = ExecutionQueueStatuses.Completed;
            await db.SaveChangesAsync();
            clock.Now = moveAt.AddSeconds(1);
            db.ChangeTracker.Clear();
            var current = await db.PersonOrganizationalAssignments.SingleAsync(x => x.PersonId == person.Id && x.Id != oldAssignment.Id);
            var movement = await db.ExecutionQueueItems.AsNoTracking().SingleAsync(x =>
                x.EntityType == nameof(PersonOrganizationalAssignment) && x.EntityId == current.Id);
            var movementScope = PolicyAccessReconciliationCheckpoint.Read(movement.ResultJson)!.PersonScopes[person.Id];
            Assert.Equal(new[] { permissions[1].Id }, movementScope.GrantTechnicalPermissionIds);
            Assert.Equal(new[] { permissions[0].Id }, movementScope.RemovedTechnicalPermissionIds);
            Assert.DoesNotContain(permissions[2].Id, movementScope.TechnicalPermissionIds);
            var closedAt = moveAt.AddMinutes(1);
            var closed = await lifecycle.CloseAsync(current.PublicId, new(closedAt, "Finalización de prueba"));
            Assert.True((int)closed.Status < 400);
            db.ChangeTracker.Clear();
            var closure = await db.ExecutionQueueItems.AsNoTracking().SingleAsync(x =>
                x.EntityType == nameof(PersonOrganizationalAssignment) && x.EntityId == current.Id
                && x.JobType == ExecutionQueueTypes.FormalOrganizationLifecycle);
            var closureScope = PolicyAccessReconciliationCheckpoint.Read(closure.ResultJson)!.PersonScopes[person.Id];
            Assert.Empty(closureScope.GrantTechnicalPermissionIds!);
            Assert.Equal(new[] { permissions[1].Id, permissions[2].Id }.Order(), closureScope.RemovedTechnicalPermissionIds!.Order());
            db.Add(new LaborRoleTechnicalPermissionRequirement { LaborRoleId = newRole.Id, TechnicalPermissionId = permissions[0].Id });
            await db.SaveChangesAsync();
            var closureTask = await db.ExecutionQueueItems.SingleAsync(x => x.Id == closure.Id);
            closureTask.Status = ExecutionQueueStatuses.Running;
            await db.SaveChangesAsync();
            await lifecycle.ApplyCloseByInternalIdAsync(current.Id, closedAt, closure.Id);
            db.ChangeTracker.Clear();
            var continuation = await db.ExecutionQueueItems.AsNoTracking().SingleAsync(x =>
                x.ParentExecutionQueueItemId == closure.Id);
            var inherited = PolicyAccessReconciliationCheckpoint.Read(continuation.ResultJson)!.PersonScopes[person.Id];
            Assert.Equal(closureScope.TechnicalPermissionIds.Order(), inherited.TechnicalPermissionIds.Order());
            Assert.DoesNotContain(permissions[0].Id, inherited.TechnicalPermissionIds);
            Assert.Empty(inherited.GrantTechnicalPermissionIds!);

            var expired = new PersonAdditionalLaborRoleAssignment
            { PersonId = person.Id, LaborRoleId = oldRole.Id, ValidFrom = DateTimeOffset.UtcNow.AddDays(-2), ValidTo = DateTimeOffset.UtcNow.AddDays(-1) };
            db.Add(expired);
            await db.SaveChangesAsync();
            await new PersonAdditionalLaborRoleExpirationService(db).DiscoverDueAsync(DateTimeOffset.UtcNow);
            db.ChangeTracker.Clear();
            var expiry = await db.ExecutionQueueItems.AsNoTracking().SingleAsync(x =>
                x.EntityType == nameof(PersonAdditionalLaborRoleAssignment) && x.EntityId == expired.Id);
            var expiryScope = PolicyAccessReconciliationCheckpoint.Read(expiry.ResultJson)!.PersonScopes[person.Id];
            Assert.Empty(expiryScope.GrantTechnicalPermissionIds!);
            Assert.Equal(new[] { permissions[0].Id, permissions[2].Id }.Order(), expiryScope.TechnicalPermissionIds.Order());
            var queued = await new ExecutionQueueService(db, new TestCurrentSysUserService(), new NullAuditWriter()).EnqueueAsync(new(
                ExecutionQueueTypes.LaborRoleAssignment, PayloadJson: System.Text.Json.JsonSerializer.Serialize(
                    new { personId = person.Id, laborRoleId = oldRole.Id }),
                EntityType: nameof(Person), InternalEntityId: person.Id));
            db.ChangeTracker.Clear();
            var additional = await db.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.PublicId == queued.PublicId);
            var additionalScope = PolicyAccessReconciliationCheckpoint.Read(additional.ResultJson)!.PersonScopes[person.Id];
            Assert.Equal(new[] { permissions[0].Id, permissions[2].Id }.Order(), additionalScope.GrantTechnicalPermissionIds!.Order());
            Assert.Empty(additionalScope.RemovedTechnicalPermissionIds!);
            var queueCount = await db.ExecutionQueueItems.CountAsync();
            await Assert.ThrowsAsync<InvalidOperationException>(() => new ExecutionQueueService(db, new TestCurrentSysUserService(), new NullAuditWriter()).EnqueueAsync(new(
                " " + ExecutionQueueTypes.LaborRoleAssignment + " ", EntityType: nameof(Person), InternalEntityId: person.Id,
                PayloadJson: System.Text.Json.JsonSerializer.Serialize(new { personId = person.Id, laborRoleId = Guid.NewGuid().ToString() }))));
            db.ChangeTracker.Clear();
            Assert.Equal(queueCount, await db.ExecutionQueueItems.CountAsync());
            var expiredPeriod = new PersonOrganizationalAssignment
            { PersonId = person.Id, OrganizationUnitPositionId = oldPair.Id, ValidFrom = DateTimeOffset.UtcNow.AddDays(-20), ValidTo = DateTimeOffset.UtcNow.AddDays(-15) };
            db.Add(expiredPeriod);
            await db.SaveChangesAsync();
            await new PersonOrganizationalAssignmentExpirationService(db).DiscoverDueAsync(DateTimeOffset.UtcNow);
            db.ChangeTracker.Clear();
            var periodExpiry = await db.ExecutionQueueItems.AsNoTracking().SingleAsync(x =>
                x.EntityType == nameof(PersonOrganizationalAssignment) && x.EntityId == expiredPeriod.Id);
            var periodScope = PolicyAccessReconciliationCheckpoint.Read(periodExpiry.ResultJson)!.PersonScopes[person.Id];
            Assert.Empty(periodScope.GrantTechnicalPermissionIds!);
            Assert.Equal(new[] { permissions[0].Id, permissions[2].Id }.Order(), periodScope.RemovedTechnicalPermissionIds!.Order());
            var inactivePosition = new Position { Code = "PRUEBA-POS-INACTIVA", Name = "Posición inactiva", Status = "Inactive" };
            var foreignRole = new LaborRole { Code = "PRUEBA-ROL-AJENO", Name = "Rol de posición inactiva" };
            db.AddRange(inactivePosition, foreignRole);
            await db.SaveChangesAsync();
            var inactivePair = new OrganizationUnitPosition { OrganizationUnitId = unitId, PositionId = inactivePosition.Id };
            db.AddRange(inactivePair, new PositionLaborRole { PositionId = inactivePosition.Id, LaborRoleId = foreignRole.Id });
            await db.SaveChangesAsync();
            var usedPermissions = permissions.Select(x => x.Id).ToArray();
            var foreignId = await db.TechnicalPermissions.Where(x => !x.IsDeleted && x.Status == "Active" && !usedPermissions.Contains(x.Id))
                .Select(x => x.Id).FirstAsync();
            db.AddRange(new LaborRoleTechnicalPermissionRequirement { LaborRoleId = foreignRole.Id, TechnicalPermissionId = foreignId },
                new PersonOrganizationalAssignment { PersonId = person.Id, OrganizationUnitPositionId = inactivePair.Id, ValidFrom = DateTimeOffset.UtcNow.AddDays(-1) });
            await db.SaveChangesAsync();
            foreach (var status in new[] { "Inactive", "Active" })
            {
                var request = new PrepareEntityAccessChangeTaskRequest(nameof(OrganizationUnit), unitId,
                    ExecutionQueueTypes.AccessModelReconciliation,
                    status == "Active" ? ExecutionOperationTypes.Activate : ExecutionOperationTypes.Deactivate,
                    "Estado formal " + status, "Prueba de caminos efectivos en SQL",
                    System.Text.Json.JsonSerializer.Serialize(new { Status = status == "Active" ? "Inactive" : "Active" }),
                    System.Text.Json.JsonSerializer.Serialize(new { Status = status }), [person.Id]);
                var result = await tasks.PrepareEntityAsync(request);
                Assert.True((int)result.Status < 400);
                db.ChangeTracker.Clear();
                var state = await db.ExecutionQueueItems.AsNoTracking().Where(x => x.EntityType == nameof(OrganizationUnit) && x.EntityId == unitId)
                    .OrderByDescending(x => x.Id).FirstAsync();
                var stateScope = PolicyAccessReconciliationCheckpoint.Read(state.ResultJson)!.PersonScopes[person.Id];
                Assert.DoesNotContain(foreignId, stateScope.TechnicalPermissionIds);
                if (status == "Inactive") Assert.Empty(stateScope.GrantTechnicalPermissionIds!);
                else Assert.Empty(stateScope.RemovedTechnicalPermissionIds!);
            }
        });
    private sealed class OrganizationalScopeClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
