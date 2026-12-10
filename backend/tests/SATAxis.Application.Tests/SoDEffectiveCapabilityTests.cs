using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class SoDEffectiveCapabilityTests
{
    [Fact]
    public async Task ActivationGuardRejectsANewExpectedPermissionConflict()
    {
        await using var db = CreateDb();
        var person = new Person
        {
            EmployeeNumber = "SOD-EXPECTED",
            FirstName = "Persona",
            LastName = "Acceso esperado",
            EmploymentStatus = "Active"
        };
        var platform = new TechnicalPlatform { Code = "SOD-EXPECTED-PLT", Name = "Plataforma", Status = "Active" };
        var application = new BusinessApplication { Code = "SOD-EXPECTED-APP", Name = "Aplicación", Status = "Inactive" };
        var laborRole = new LaborRole { Code = "SOD-EXPECTED-LAB", Name = "Rol Laboral", Status = "Active" };
        db.AddRange(person, platform, application, laborRole);
        await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = "SOD-EXPECTED-CONN", Name = "Conexión", TechnicalPlatformId = platform.Id };
        db.Add(connection);
        await db.SaveChangesAsync();
        var resource = new TechnicalAccessResource
        {
            Code = "SOD-EXPECTED-RESOURCE",
            TechnicalConnectionId = connection.Id,
            BusinessApplicationId = application.Id,
            ResourceType = TechnicalAccessResourceTypes.Function
        };
        db.Add(resource);
        await db.SaveChangesAsync();
        var first = new TechnicalPermission
        {
            Code = "SOD-EXPECTED-FIRST",
            Name = "Crear proveedor",
            BusinessApplicationId = application.Id,
            TechnicalAccessResourceId = resource.Id,
            Status = "Active"
        };
        var second = new TechnicalPermission
        {
            Code = "SOD-EXPECTED-SECOND",
            Name = "Aprobar pago",
            BusinessApplicationId = application.Id,
            TechnicalAccessResourceId = resource.Id,
            Status = "Active"
        };
        db.AddRange(first, second);
        await db.SaveChangesAsync();
        var account = new Account
        {
            PersonId = person.Id,
            TechnicalPlatformId = platform.Id,
            Username = "sod.expected",
            Status = "Inactive"
        };
        db.Add(account);
        db.AddRange(
            new PersonAdditionalLaborRoleAssignment { PersonId = person.Id, LaborRoleId = laborRole.Id, Status = "Active" },
            new LaborRoleTechnicalPermissionRequirement { LaborRoleId = laborRole.Id, TechnicalPermissionId = first.Id },
            new LaborRoleTechnicalPermissionRequirement { LaborRoleId = laborRole.Id, TechnicalPermissionId = second.Id });
        db.Add(new SoDRule
        {
            Code = "SOD-EXPECTED-RULE",
            Name = "Alta y pago de proveedor",
            TechnicalPlatformId = platform.Id,
            BusinessApplicationId = application.Id,
            FirstTechnicalPermissionId = first.Id,
            SecondTechnicalPermissionId = second.Id,
            Status = "Active"
        });
        await db.SaveChangesAsync();
        var guard = new SoDActivationGuard(db);
        var accountConflict = await Assert.ThrowsAsync<SataxisExecutionException>(() =>
            guard.EnsureAccountActivationAllowedAsync(person.Id, account.Id, [], [first.Id, second.Id]));
        Assert.Equal("SOD_ACTIVATION_CONFLICT", accountConflict.ErrorCode);
        var task = new ExecutionQueueItem
        {
            JobType = ExecutionQueueTypes.AccessModelReconciliation,
            EntityType = nameof(BusinessApplication),
            EntityId = application.Id,
            OperationType = ExecutionOperationTypes.Activate,
            Status = ExecutionQueueStatuses.Running,
            ResultJson = new PolicyActivationPopulationCheckpoint(
                nameof(BusinessApplication), application.Id, [person.Id]).Write("{}")
        };
        db.Add(task);
        await db.SaveChangesAsync();

        var conflict = await Assert.ThrowsAsync<SataxisExecutionException>(() => guard.ExecuteAsync(
            task.Id,
            async ct =>
            {
                application.Status = "Active";
                await db.SaveChangesAsync(ct);
                return true;
            }));

        Assert.Equal("SOD_ACTIVATION_CONFLICT", conflict.ErrorCode);
        using var detail = JsonDocument.Parse(conflict.ResultJson);
        Assert.Equal(person.PublicId, detail.RootElement.GetProperty("personId").GetGuid());

        // Un reintento puede conservar además un checkpoint físico vacío. SoD debe
        // seguir usando la población capturada antes de la primera activación.
        db.ChangeTracker.Clear();
        var retryApplication = await db.BusinessApplications.SingleAsync(x => x.Id == application.Id);
        retryApplication.Status = "Inactive";
        var retryTask = await db.ExecutionQueueItems.SingleAsync(x => x.Id == task.Id);
        retryTask.ResultJson = new PolicyAccessReconciliationCheckpoint(
            nameof(BusinessApplication),
            application.Id,
            new Dictionary<long, PolicyAccessReconciliationScope>()).Write(retryTask.ResultJson);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var retryConflict = await Assert.ThrowsAsync<SataxisExecutionException>(() => guard.ExecuteAsync(
            task.Id,
            async ct =>
            {
                var applyingApplication = await db.BusinessApplications.SingleAsync(
                    x => x.Id == application.Id, ct);
                applyingApplication.Status = "Active";
                await db.SaveChangesAsync(ct);
                return true;
            }));

        Assert.Equal("SOD_ACTIVATION_CONFLICT", retryConflict.ErrorCode);
    }

    [Fact]
    public async Task PhysicalRoleCapabilitiesCreateOneCausalViolationAndCloseWhenRoleIsAbsent()
    {
        await using var db = CreateDb();
        var platform = new TechnicalPlatform { Code = "PLT", Name = "Plataforma" };
        var application = new BusinessApplication { Code = "APP", Name = "Aplicación" };
        db.AddRange(platform, application);
        await db.SaveChangesAsync();
        var technicalConnection = new TechnicalConnection
        {
            Code = "TECH",
            Name = "Acceso técnico",
            Type = TechnicalConnectionTypes.SqlServer,
            TechnicalPlatformId = platform.Id,
            Status = "Active"
        };
        db.TechnicalConnections.Add(technicalConnection);
        await db.SaveChangesAsync();
        var connector = new Connector
        {
            Code = "CON",
            Name = "Conector",
            TechnicalConnectionId = technicalConnection.Id,
            Status = "Active"
        };
        var resource = new TechnicalAccessResource
        {
            Code = "ROLE_PARENT",
            TechnicalConnectionId = technicalConnection.Id,
            BusinessApplicationId = application.Id,
            ResourceType = TechnicalAccessResourceTypes.PlatformRole
        };
        db.AddRange(connector, resource);
        await db.SaveChangesAsync();
        var parentRole = new TechnicalRole
        {
            Code = "PARENT",
            Name = "Rol Padre",
            BusinessApplicationId = application.Id,
            ConnectorId = connector.Id,
            TechnicalAccessResourceId = resource.Id,
            MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement,
            DefaultTargetScope = TechnicalRoleOperationTargetScopes.RoleOnly
        };
        var createSupplier = new TechnicalPermission
        {
            Code = "CREATE_SUPPLIER",
            Name = "Crear proveedor",
            BusinessApplicationId = application.Id,
            ConnectorId = connector.Id,
            TechnicalAccessResourceId = resource.Id,
            Action = "Create"
        };
        var approvePayment = new TechnicalPermission
        {
            Code = "APPROVE_PAYMENT",
            Name = "Aprobar pago",
            BusinessApplicationId = application.Id,
            ConnectorId = connector.Id,
            TechnicalAccessResourceId = resource.Id,
            Action = "Approve"
        };
        var account = new Account
        {
            TechnicalPlatformId = platform.Id,
            Username = "mauro",
            NormalizedUsername = "MAURO"
        };
        db.AddRange(parentRole, createSupplier, approvePayment, account);
        await db.SaveChangesAsync();
        db.TechnicalRolePermissions.AddRange(
            new TechnicalRolePermission
            {
                TechnicalRoleId = parentRole.Id,
                TechnicalPermissionId = createSupplier.Id
            },
            new TechnicalRolePermission
            {
                TechnicalRoleId = parentRole.Id,
                TechnicalPermissionId = approvePayment.Id
            });
        var assignment = new AccountTechnicalRoleAssignment
        {
            AccountId = account.Id,
            TechnicalRoleId = parentRole.Id,
            DesiredState = TechnicalAccessAssignmentStates.Present,
            ObservedState = TechnicalAccessAssignmentStates.Present
        };
        db.AccountTechnicalRoleAssignments.Add(assignment);
        db.SoDRules.Add(new SoDRule
        {
            Code = "SOD-SUPPLIER-PAYMENT",
            Name = "Alta y pago de proveedor",
            TechnicalPlatformId = platform.Id,
            BusinessApplicationId = application.Id,
            FirstTechnicalPermissionId = createSupplier.Id,
            SecondTechnicalPermissionId = approvePayment.Id,
            IncompatibilityType = "MutuallyExclusivePermissions",
            Status = "Active"
        });
        await db.SaveChangesAsync();

        var service = new SoDService(db);
        var firstScan = await service.RunScanAsync(new RunSoDScanRequest());

        Assert.Equal(1, firstScan.RulesEvaluated);
        Assert.Equal(1, firstScan.ViolationsCreated);
        Assert.Equal(1, firstScan.DeviationsCreated);
        var violation = await db.SoDViolations.SingleAsync();
        var deviation = await db.AccessDeviations.SingleAsync();
        Assert.Contains("Crear proveedor", violation.Details, StringComparison.Ordinal);
        Assert.Contains("Aprobar pago", violation.Details, StringComparison.Ordinal);
        Assert.Contains("Rol Padre", violation.Details, StringComparison.Ordinal);
        Assert.Equal(parentRole.Id, deviation.TechnicalRoleId);
        Assert.Null(deviation.TechnicalPermissionId);

        var secondScan = await service.RunScanAsync(new RunSoDScanRequest());
        Assert.Equal(0, secondScan.ViolationsCreated);
        Assert.Equal(0, secondScan.DeviationsCreated);
        Assert.Single(await db.SoDViolations.ToListAsync());
        Assert.Single(await db.AccessDeviations.ToListAsync());

        assignment.ObservedState = TechnicalAccessAssignmentStates.Absent;
        await db.SaveChangesAsync();
        await service.RunScanAsync(new RunSoDScanRequest());

        Assert.Equal(AccessDeviationStatuses.Closed, violation.Status);
        Assert.Equal(AccessDeviationStatuses.Closed, deviation.Status);
    }

    private static SataxisDbContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase($"sod-effective-capabilities-{Guid.NewGuid():N}")
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new SataxisDbContext(options);
    }
}
