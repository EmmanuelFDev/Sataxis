using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class SoDActivationGuardSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ApplicationReactivationWithNewSoDConflictRollsBackAndKeepsTheApplicationInactive()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        long applicationId;
        long taskId;
        await using (var db = fixture.CreateContext())
        {
            var suffix = Guid.NewGuid().ToString("N")[..8];
            var person = new Person
            {
                EmployeeNumber = "SOD-ACT-" + suffix,
                FirstName = "Persona",
                LastName = "Conflicto SoD",
                EmploymentStatus = "Active"
            };
            var platform = new TechnicalPlatform
            {
                Code = "SOD-PLT-" + suffix,
                Name = "Plataforma de activación SoD",
                Status = "Active"
            };
            var application = new BusinessApplication
            {
                Code = "SOD-APP-" + suffix,
                Name = "Aplicación inactiva con conflicto",
                Status = "Inactive"
            };
            var laborRole = new LaborRole
            {
                Code = "SOD-LAB-" + suffix,
                Name = "Rol Laboral con conflicto",
                Status = "Active"
            };
            db.AddRange(
                person,
                platform,
                application,
                laborRole,
                new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" });
            await db.SaveChangesAsync();
            applicationId = application.Id;

            var technicalConnection = new TechnicalConnection
            {
                TechnicalPlatformId = platform.Id,
                Code = "SOD-CONNECTION-" + suffix,
                Name = "Conexión SoD",
                Type = TechnicalConnectionTypes.SqlServer,
                Status = "Active"
            };
            var resource = new TechnicalAccessResource
            {
                TechnicalConnectionId = technicalConnection.Id,
                BusinessApplicationId = application.Id,
                Code = "SOD-RESOURCE-" + suffix,
                ResourceType = TechnicalAccessResourceTypes.Function
            };
            db.TechnicalConnections.Add(technicalConnection);
            await db.SaveChangesAsync();
            resource.TechnicalConnectionId = technicalConnection.Id;
            db.TechnicalAccessResources.Add(resource);
            await db.SaveChangesAsync();
            var connector = new Connector
            {
                TechnicalConnectionId = technicalConnection.Id,
                Code = "SOD-CONNECTOR-" + suffix,
                Name = "Conector SoD",
                Status = "Active"
            };
            db.Add(connector);
            await db.SaveChangesAsync();
            var first = new TechnicalPermission
            {
                BusinessApplicationId = application.Id,
                ConnectorId = connector.Id,
                TechnicalAccessResourceId = resource.Id,
                Code = "SOD-FIRST-" + suffix,
                Name = "Crear proveedor",
                Status = "Active"
            };
            var second = new TechnicalPermission
            {
                BusinessApplicationId = application.Id,
                ConnectorId = connector.Id,
                TechnicalAccessResourceId = resource.Id,
                Code = "SOD-SECOND-" + suffix,
                Name = "Aprobar pago",
                Status = "Active"
            };
            db.AddRange(first, second);
            await db.SaveChangesAsync();
            db.AddRange(
                new PersonAdditionalLaborRoleAssignment
                {
                    PersonId = person.Id,
                    LaborRoleId = laborRole.Id,
                    Status = "Active"
                },
                new LaborRoleTechnicalPermissionRequirement
                {
                    LaborRoleId = laborRole.Id,
                    TechnicalPermissionId = first.Id
                },
                new LaborRoleTechnicalPermissionRequirement
                {
                    LaborRoleId = laborRole.Id,
                    TechnicalPermissionId = second.Id
                },
                new SoDRule
                {
                    Code = "SOD-ACTIVATION-" + suffix,
                    Name = "Alta y pago de proveedor",
                    TechnicalPlatformId = platform.Id,
                    BusinessApplicationId = application.Id,
                    FirstTechnicalPermissionId = first.Id,
                    SecondTechnicalPermissionId = second.Id,
                    IncompatibilityType = "MutuallyExclusivePermissions",
                    Status = "Active"
                });
            await db.SaveChangesAsync();

            var beforeJson = JsonSerializer.Serialize(new { application.Id, Status = "Inactive", IsDeleted = false });
            var afterJson = JsonSerializer.Serialize(new { application.Id, Status = "Active", IsDeleted = false });
            var scope = new PolicyAccessReconciliationScope(
                [],
                [],
                [first.Id, second.Id],
                GrantTechnicalRoleIds: [],
                GrantTechnicalPermissionIds: [first.Id, second.Id]);
            var task = new ExecutionQueueItem
            {
                QueueName = "iam-access",
                JobType = ExecutionQueueTypes.AccessModelReconciliation,
                EntityType = nameof(BusinessApplication),
                EntityId = application.Id,
                OperationType = ExecutionOperationTypes.Activate,
                Status = ExecutionQueueStatuses.Running,
                PayloadJson = JsonSerializer.Serialize(new
                {
                    entityType = nameof(BusinessApplication),
                    entityId = application.Id,
                    beforeJson,
                    afterJson,
                    baseRowVersion = Convert.ToBase64String(application.RowVersion)
                }),
                ResultJson = new PolicyAccessReconciliationCheckpoint(
                    nameof(BusinessApplication),
                    application.Id,
                    new Dictionary<long, PolicyAccessReconciliationScope> { [person.Id] = scope })
                    .Write("{}")
            };
            db.Add(task);
            await db.SaveChangesAsync();
            taskId = task.Id;
            db.Add(new AccessChangeEntitySnapshot
            {
                ExecutionQueueItemId = task.Id,
                EntityType = nameof(BusinessApplication),
                EntityId = application.Id,
                BeforeJson = beforeJson,
                AfterJson = afterJson
            });
            await db.SaveChangesAsync();
        }

        await using (var db = fixture.CreateContext())
        {
            var guard = new SoDActivationGuard(db);
            var applications = new BusinessApplicationManagementService(db, PartialUpdateSqlFixture.Audit(db));
            var snapshot = await db.AccessChangeEntitySnapshots.AsNoTracking()
                .SingleAsync(x => x.ExecutionQueueItemId == taskId);
            var conflict = await Assert.ThrowsAsync<SataxisExecutionException>(() => guard.ExecuteAsync(
                taskId,
                async ct =>
                {
                    await applications.ApplyStateChangeByInternalIdAsync(
                        applicationId,
                        snapshot.AfterJson,
                        taskId,
                        ct);
                    return true;
                }));
            Assert.Equal("SOD_ACTIVATION_CONFLICT", conflict.ErrorCode);
        }

        await using (var verify = fixture.CreateContext())
        {
            Assert.Equal("Inactive", (await verify.BusinessApplications.SingleAsync(x => x.Id == applicationId)).Status);
            Assert.Null((await verify.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == taskId)).AppliedAt);
            Assert.Empty(await verify.AuditLogs.ToListAsync());
        }
    }
}
