using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Api.Controllers;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Agile;
using SATAxis.Application.Common;
using SATAxis.Application.Configuration;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed partial class AgileGovernedLifecycleRuntimeTests
{
    [Theory]
    [InlineData("Tribe", false)]
    [InlineData("Tribe", true)]
    [InlineData("Squad", false)]
    [InlineData("Squad", true)]
    [InlineData("Chapter", false)]
    [InlineData("Chapter", true)]
    [InlineData("Guild", false)]
    [InlineData("Guild", true)]
    public async Task ApiRespectsTheGlobalFlagForASecondRoleInEachStructure(string type, bool allowMultiple)
    {
        await using var db = CreateDatabase();
        var seeded = await SeedStructureRoleAggregateAsync(db, type);
        db.Add(new SystemParameter { Key = SATAxis.Domain.Common.PersonFunctionPolicyParameters.AllowMultiple, Value = allowMultiple ? "true" : "false" });
        var secondRole = new AgileRole { Code = "SECOND-AGILE-ROLE", Name = "Segundo Rol Agile", Status = "Activo" };
        db.Add(secondRole);
        await db.SaveChangesAsync();
        var configuration = new AgileStructureRoleConfiguration { StructureType = type, AgileRoleId = secondRole.Id, Status = "Activo" };
        SetConfigurationStructure(configuration, type, seeded.StructureId);
        db.Add(configuration);
        await db.SaveChangesAsync();
        var person = await db.Persons.SingleAsync();
        var structurePublicId = type switch
        {
            "Tribe" => (await db.AgileTribes.SingleAsync()).PublicId,
            "Squad" => (await db.AgileSquads.SingleAsync()).PublicId,
            "Chapter" => (await db.AgileChapters.SingleAsync()).PublicId,
            _ => (await db.AgileGuilds.SingleAsync()).PublicId
        };
        var service = new AgileEnterpriseService(db, new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService()));
        var request = new SavePersonAgileRoleAssignmentRequest(person.PublicId, type, structurePublicId, secondRole.PublicId, "Permanente", null, null, "Prueba de multiplicidad");
        if (allowMultiple)
        {
            var created = await service.CreatePersonAgileRoleAssignmentAsync(request);
            Assert.NotEqual(seeded.Assignment.PublicId, created.Id);
            Assert.NotNull(created.ExecutionQueueItemId);
            var duplicate = await Assert.ThrowsAsync<InvalidOperationException>(() => service.CreatePersonAgileRoleAssignmentAsync(request));
            Assert.Contains("mismo Rol Agile", duplicate.Message);
        }
        else
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.CreatePersonAgileRoleAssignmentAsync(request));
        db.ChangeTracker.Clear();
        Assert.Equal(allowMultiple ? 2 : 1, await db.PersonAgileRoleAssignments.CountAsync());
    }



    [Theory]
    [InlineData("Tribe")]
    [InlineData("Squad")]
    [InlineData("Chapter")]
    [InlineData("Guild")]
    public async Task WorkerTogglesStructureRoleConfigurationWithoutRemovingAssignmentOrComposition(string structureType)
    {
        await using var db = CreateDatabase();
        var seeded = await SeedStructureRoleAggregateAsync(db, structureType);
        SetStructureId(seeded.Configuration, seeded.StructureId);
        db.AddRange(
            new TechnicalRole { Id = 5101, Code = "AGILE-TOGGLE-ROLE", Name = "Rol técnico reversible", Status = "Active" },
            new TechnicalPermission { Id = 6101, Code = "AGILE-TOGGLE-PERMISSION", Name = "Permiso técnico reversible", Status = "Active" });
        await db.SaveChangesAsync();
        var service = CreateService(db);

        string Snapshot(string status) => JsonSerializer.Serialize(new
        {
            Id = seeded.Configuration.Id,
            StructureType = structureType,
            TribeId = structureType == "Tribe" ? seeded.StructureId : (long?)null,
            SquadId = structureType == "Squad" ? seeded.StructureId : (long?)null,
            ChapterId = structureType == "Chapter" ? seeded.StructureId : (long?)null,
            GuildId = structureType == "Guild" ? seeded.StructureId : (long?)null,
            AgileRoleId = seeded.Role.Id,
            Status = status,
            TechnicalRoleIds = new[] { 5101L },
            TechnicalPermissionIds = new[] { 6101L }
        });

        var deactivation = Snapshot("Inactivo");
        var deactivationCommandId = await PrepareConfigurationCommandAsync(
            db, seeded.Configuration, deactivation, ExecutionOperationTypes.Deactivate);
        var deactivatedPeople = await service.ApplyAgileStructureRoleConfigurationChangeByInternalIdAsync(
            seeded.Configuration.Id, deactivation, deactivationCommandId);
        db.ChangeTracker.Clear();

        Assert.Equal(new[] { seeded.Assignment.PersonId }, deactivatedPeople);
        var inactiveConfiguration = await db.AgileStructureRoleConfigurations.IgnoreQueryFilters()
            .SingleAsync(x => x.Id == seeded.Configuration.Id);
        Assert.False(inactiveConfiguration.IsDeleted);
        Assert.Equal("Inactivo", inactiveConfiguration.Status);
        Assert.False((await db.PersonAgileRoleAssignments.IgnoreQueryFilters()
            .SingleAsync(x => x.Id == seeded.Assignment.Id)).IsDeleted);
        Assert.Single(await db.AgileStructureRoleTechnicalRoles
            .Where(x => x.AgileStructureRoleConfigurationId == seeded.Configuration.Id).ToListAsync());
        Assert.Single(await db.AgileStructureRoleTechnicalPermissions
            .Where(x => x.AgileStructureRoleConfigurationId == seeded.Configuration.Id).ToListAsync());

        var activation = Snapshot("Activo");
        var activationCommandId = await PrepareConfigurationCommandAsync(
            db, inactiveConfiguration, activation, ExecutionOperationTypes.Activate);
        await service.PrepareAgileActivationCheckpointByInternalIdAsync(
            nameof(AgileStructureRoleConfiguration),
            seeded.Configuration.Id,
            activation,
            activationCommandId);
        db.ChangeTracker.Clear();
        var preparedTask = await db.ExecutionQueueItems.AsNoTracking()
            .SingleAsync(x => x.Id == activationCommandId);
        var preparedCheckpoint = JsonNode.Parse(preparedTask.ResultJson)!
            [PolicyAccessReconciliationCheckpoint.ResultProperty]!.ToJsonString();
        Assert.Equal("Inactivo", (await db.AgileStructureRoleConfigurations.IgnoreQueryFilters()
            .SingleAsync(x => x.Id == seeded.Configuration.Id)).Status);
        Assert.Contains(seeded.Assignment.PersonId,
            PolicyAccessReconciliationCheckpoint.Read(preparedTask.ResultJson)!.PersonScopes.Keys);

        var activatedPeople = await service.ApplyAgileStructureRoleConfigurationChangeByInternalIdAsync(
            seeded.Configuration.Id, activation, activationCommandId);
        db.ChangeTracker.Clear();

        Assert.Equal(new[] { seeded.Assignment.PersonId }, activatedPeople);
        var activeConfiguration = await db.AgileStructureRoleConfigurations.IgnoreQueryFilters()
            .SingleAsync(x => x.Id == seeded.Configuration.Id);
        Assert.False(activeConfiguration.IsDeleted);
        Assert.Equal("Activo", activeConfiguration.Status);
        var assignment = await db.PersonAgileRoleAssignments.IgnoreQueryFilters()
            .SingleAsync(x => x.Id == seeded.Assignment.Id);
        Assert.False(assignment.IsDeleted);
        Assert.Equal("Activo", assignment.Status);
        Assert.Single(await db.AgileStructureRoleTechnicalRoles
            .Where(x => x.AgileStructureRoleConfigurationId == seeded.Configuration.Id).ToListAsync());
        Assert.Single(await db.AgileStructureRoleTechnicalPermissions
            .Where(x => x.AgileStructureRoleConfigurationId == seeded.Configuration.Id).ToListAsync());
        var appliedTask = await db.ExecutionQueueItems.AsNoTracking()
            .SingleAsync(x => x.Id == activationCommandId);
        Assert.Equal(preparedCheckpoint, JsonNode.Parse(appliedTask.ResultJson)!
            [PolicyAccessReconciliationCheckpoint.ResultProperty]!.ToJsonString());
    }


    [Fact]
    public async Task AssignmentRemovalSimulationKeepsTheRowAndExecutionLogicallyDeletesIt()
    {
        await using var db = CreateDatabase();
        var seeded = await SeedStructureRoleAggregateAsync(db, "Chapter");
        var service = CreateService(db);

        var simulated = await service.RemovePersonAgileRoleAssignmentByInternalIdAsync(
            seeded.Assignment.Id,
            new AccessImpactRequest(Execute: false, DryRun: true, Reason: "Simulación de baja"));
        db.ChangeTracker.Clear();

        Assert.NotNull(simulated);
        Assert.True(simulated!.Success);
        var preserved = await db.PersonAgileRoleAssignments.IgnoreQueryFilters()
            .SingleAsync(x => x.Id == seeded.Assignment.Id);
        Assert.False(preserved.IsDeleted);
        Assert.Equal("Activo", preserved.Status);
        Assert.Null(preserved.RemovalCompletedAt);

        var executed = await ApplyAgileRemovalAsync(db, service, seeded.Assignment.Id, "Baja aprobada");
        db.ChangeTracker.Clear();

        Assert.NotNull(executed);
        Assert.True(executed!.Success);
        var removed = await db.PersonAgileRoleAssignments.IgnoreQueryFilters()
            .SingleAsync(x => x.Id == seeded.Assignment.Id);
        Assert.True(removed.IsDeleted);
        Assert.Equal("Removido", removed.Status);
        Assert.NotNull(removed.RemovalRequestedAt);
        Assert.NotNull(removed.RemovalCompletedAt);
        Assert.Equal("Baja aprobada", removed.RemovalReason);
        Assert.Null(removed.RemovalFailedAt);
        Assert.Null(removed.RemovalFailure);
    }

    [Fact]
    public async Task AssignmentApplicationSimulationKeepsTheSourcePending()
    {
        await using var db = CreateDatabase();
        var seeded = await SeedStructureRoleAggregateAsync(db, "Chapter");
        seeded.Assignment.Status = "Pendiente de alta";
        await db.SaveChangesAsync();
        var result = await CreateService(db).ApplyPersonAgileRoleAssignmentByInternalIdAsync(
            seeded.Assignment.Id, new AccessImpactRequest(Execute: false, DryRun: true, Reason: "Simulación de alta"));
        Assert.True(result!.Success);
        db.ChangeTracker.Clear();
        Assert.Equal("Pendiente de alta", await db.PersonAgileRoleAssignments.IgnoreQueryFilters()
            .Where(x => x.Id == seeded.Assignment.Id).Select(x => x.Status).SingleAsync());
        Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
    }

    [Fact]
    public async Task GovernedAssignmentRemovalKeepsTheRowUntilWorkerExecution()
    {
        await using var db = CreateDatabase();
        var seeded = await SeedStructureRoleAggregateAsync(db, "Chapter");
        await PrepareResolvableAssignmentCatalogAsync(db);
        var tasks = new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService());
        var agile = new AgileEnterpriseService(db, tasks);

        await agile.RemovePersonAgileRoleAssignmentAsync(
            seeded.Assignment.PublicId,
            "Baja gobernada de prueba", rowVersion: Convert.ToBase64String(seeded.Assignment.RowVersion));
        db.ChangeTracker.Clear();

        var pending = await db.PersonAgileRoleAssignments.IgnoreQueryFilters()
            .SingleAsync(x => x.Id == seeded.Assignment.Id);
        Assert.False(pending.IsDeleted);
        Assert.Equal("Pendiente de baja", pending.Status);
        Assert.NotNull(pending.RemovalRequestedAt);
        Assert.Null(pending.RemovalCompletedAt);
        Assert.Equal("Baja gobernada de prueba", pending.RemovalReason);
        Assert.NotNull(pending.ExecutionQueueItemId);
        Assert.True(await db.ExecutionQueueItems.IgnoreQueryFilters()
            .AnyAsync(x => x.Id == pending.ExecutionQueueItemId.Value));

        var repeated = agile.RemovePersonAgileRoleAssignmentAsync(
            seeded.Assignment.PublicId,
            "Solicitud repetida", rowVersion: Convert.ToBase64String(pending.RowVersion));
        var repeatedError = await Assert.ThrowsAsync<InvalidOperationException>(() => repeated);
        Assert.Contains("ya está pendiente", repeatedError.Message, StringComparison.OrdinalIgnoreCase);

        var impact = CreateService(db);
        var queue = await db.ExecutionQueueItems.SingleAsync(x => x.Id == pending.ExecutionQueueItemId);
        queue.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        var result = await impact.RemovePersonAgileRoleAssignmentByInternalIdAsync(
            seeded.Assignment.Id,
            new AccessImpactRequest(Execute: true, Reason: "Baja gobernada de prueba", InternalOriginExecutionQueueItemId: queue.Id));
        db.ChangeTracker.Clear();

        Assert.NotNull(result);
        Assert.True(result!.Success);
        var removed = await db.PersonAgileRoleAssignments.IgnoreQueryFilters()
            .SingleAsync(x => x.Id == seeded.Assignment.Id);
        Assert.True(removed.IsDeleted);
        Assert.Equal("Removido", removed.Status);
        Assert.NotNull(removed.RemovalCompletedAt);
    }

    [Fact]
    public async Task GovernedAssignmentRemovalRemainsEffectiveWhileApprovalIsPending()
    {
        await using var db = CreateDatabase();
        var seeded = await SeedStructureRoleAggregateAsync(db, "Chapter");
        SetStructureId(seeded.Configuration, seeded.StructureId);
        var technicalRole = new TechnicalRole
        {
            Id = 5101,
            Code = "AGILE-PENDING-ROLE",
            Name = "Rol técnico vigente mientras espera aprobación",
            Status = "Active"
        };
        db.TechnicalRoles.Add(technicalRole);
        await db.SaveChangesAsync();
        await PrepareResolvableAssignmentCatalogAsync(db);
        var calculation = new EffectiveAccessCalculationService(db);

        var beforeRequest = await calculation.CalculateAsync(
            seeded.Assignment.PersonId,
            DateTimeOffset.UtcNow);
        Assert.Contains(beforeRequest!.Roles, role => role.AccessId == technicalRole.Id && role.Expected);

        var tasks = new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService());
        var agile = new AgileEnterpriseService(db, tasks);
        await agile.RemovePersonAgileRoleAssignmentAsync(
            seeded.Assignment.PublicId,
            "Baja pendiente de aprobación", rowVersion: Convert.ToBase64String(seeded.Assignment.RowVersion));
        db.ChangeTracker.Clear();

        var whilePending = await calculation.CalculateAsync(
            seeded.Assignment.PersonId,
            DateTimeOffset.UtcNow);
        Assert.Contains(whilePending!.Roles, role => role.AccessId == technicalRole.Id && role.Expected);
        var pending = await db.PersonAgileRoleAssignments.IgnoreQueryFilters()
            .SingleAsync(x => x.Id == seeded.Assignment.Id);
        Assert.Equal("Pendiente de baja", pending.Status);
        Assert.False(pending.IsDeleted);
    }

    [Fact]
    public async Task ExpiredAssignmentStopsBeingEffectiveWithoutBecomingDeleted()
    {
        await using var db = CreateDatabase();
        var seeded = await SeedStructureRoleAggregateAsync(db, "Chapter");
        SetStructureId(seeded.Configuration, seeded.StructureId);
        seeded.Assignment.EndDate = new DateTimeOffset(2026, 1, 31, 12, 30, 45, TimeSpan.Zero);
        var technicalRole = new TechnicalRole
        {
            Id = 5101,
            Code = "AGILE-EXPIRATION-ROLE",
            Name = "Rol técnico con vigencia Agile",
            Status = "Active"
        };
        db.TechnicalRoles.Add(technicalRole);
        await db.SaveChangesAsync();
        var calculation = new EffectiveAccessCalculationService(db);

        var onLastValidDay = await calculation.CalculateAsync(
            seeded.Assignment.PersonId,
            new DateTimeOffset(2026, 1, 31, 12, 30, 45, TimeSpan.Zero).AddTicks(-1));
        Assert.Contains(onLastValidDay!.Roles, role => role.AccessId == technicalRole.Id && role.Expected);

        var afterExpiration = await calculation.CalculateAsync(
            seeded.Assignment.PersonId,
            new DateTimeOffset(2026, 1, 31, 12, 30, 45, TimeSpan.Zero));
        Assert.DoesNotContain(afterExpiration!.Roles, role => role.AccessId == technicalRole.Id && role.Expected);
        var expired = await db.PersonAgileRoleAssignments.IgnoreQueryFilters()
            .SingleAsync(x => x.Id == seeded.Assignment.Id);
        Assert.False(expired.IsDeleted);
        Assert.Equal("Activo", expired.Status);
        Assert.Null(expired.RemovalRequestedAt);
        Assert.Null(expired.RemovalCompletedAt);
        Assert.Null(expired.ExecutionQueueItemId);
        Assert.Empty(await db.ExecutionQueueItems.IgnoreQueryFilters().ToListAsync());
    }

    [Theory]
    [InlineData("AgileRole")]
    [InlineData("StructureRoleConfiguration")]
    public async Task RoleAndConfigurationEndInstantsAreExclusiveAndLimitExpectedAccess(string validitySource)
    {
        await using var db = CreateDatabase();
        var seeded = await SeedStructureRoleAggregateAsync(db, "Chapter");
        SetStructureId(seeded.Configuration, seeded.StructureId);
        var lastDay = new DateTimeOffset(2026, 1, 31, 12, 30, 45, TimeSpan.Zero);
        if (validitySource == "AgileRole")
        {
            seeded.Role.ValidTo = lastDay;
        }
        else
        {
            seeded.Configuration.ValidTo = lastDay;
        }
        db.TechnicalRoles.Add(new TechnicalRole
        {
            Id = 5101,
            Code = $"AGILE-{validitySource}",
            Name = "Rol técnico con vigencia de fuente",
            Status = "Active"
        });
        await db.SaveChangesAsync();
        var calculation = new EffectiveAccessCalculationService(db);

        var onLastDay = await calculation.CalculateAsync(
            seeded.Assignment.PersonId,
            new DateTimeOffset(2026, 1, 31, 12, 30, 45, TimeSpan.Zero).AddTicks(-1));
        var afterLastDay = await calculation.CalculateAsync(
            seeded.Assignment.PersonId,
            new DateTimeOffset(2026, 1, 31, 12, 30, 45, TimeSpan.Zero));

        Assert.Contains(onLastDay!.Roles, role => role.AccessId == 5101 && role.Expected);
        Assert.DoesNotContain(afterLastDay!.Roles, role => role.AccessId == 5101 && role.Expected);

    }

    [Fact]
    public async Task FutureConfigurationStartsAtTheExactInstantIndependentlyOfSystemTimeZone()
    {
        await using var db = CreateDatabase();
        var seeded = await SeedStructureRoleAggregateAsync(db, "Chapter");
        SetStructureId(seeded.Configuration, seeded.StructureId);
        seeded.Configuration.ValidFrom = new DateTimeOffset(2026, 9, 17, 9, 30, 45, TimeSpan.FromHours(-3));
        db.TechnicalRoles.Add(new TechnicalRole
        {
            Id = 5101,
            Code = "AGILE-LOCAL-DATE",
            Name = "Rol técnico con inicio local",
            Status = "Active"
        });
        var timeZone = FindTimeZone("Argentina Standard Time", "America/Argentina/Buenos_Aires");
        db.SystemParameters.Add(new SystemParameter
        {
            Key = SystemTimeZoneParameter.Key,
            Value = timeZone.Id,
            ValueType = "String",
            Group = "General"
        });
        await db.SaveChangesAsync();
        var calculation = new EffectiveAccessCalculationService(db);

        var stillSeptember16 = await calculation.CalculateAsync(
            seeded.Assignment.PersonId,
            new DateTimeOffset(2026, 9, 17, 12, 30, 45, TimeSpan.Zero).AddTicks(-1));
        var localSeptember17 = await calculation.CalculateAsync(
            seeded.Assignment.PersonId,
            new DateTimeOffset(2026, 9, 17, 12, 30, 45, TimeSpan.Zero));

        Assert.DoesNotContain(stillSeptember16!.Roles, role => role.AccessId == 5101 && role.Expected);
        Assert.Contains(localSeptember17!.Roles, role => role.AccessId == 5101 && role.Expected);
    }

    [Fact]
    public async Task ParentTribeValidityLimitsExpectedAccessFromASquad()
    {
        await using var db = CreateDatabase();
        var seeded = await SeedStructureRoleAggregateAsync(db, "Squad");
        SetStructureId(seeded.Configuration, seeded.StructureId);
        var squad = await db.AgileSquads.SingleAsync(x => x.Id == seeded.StructureId);
        var tribe = await db.AgileTribes.SingleAsync(x => x.Id == squad.TribeId);
        tribe.EndDate = new DateTimeOffset(2026, 1, 31, 12, 30, 45, TimeSpan.Zero);
        db.TechnicalRoles.Add(new TechnicalRole
        {
            Id = 5101,
            Code = "AGILE-SQUAD-PARENT",
            Name = "Rol técnico limitado por Tribe",
            Status = "Active"
        });
        await db.SaveChangesAsync();
        var calculation = new EffectiveAccessCalculationService(db);

        var onLastDay = await calculation.CalculateAsync(
            seeded.Assignment.PersonId,
            new DateTimeOffset(2026, 1, 31, 12, 30, 45, TimeSpan.Zero).AddTicks(-1));
        var afterLastDay = await calculation.CalculateAsync(
            seeded.Assignment.PersonId,
            new DateTimeOffset(2026, 1, 31, 12, 30, 45, TimeSpan.Zero));

        Assert.Contains(onLastDay!.Roles, role => role.AccessId == 5101 && role.Expected);
        Assert.DoesNotContain(afterLastDay!.Roles, role => role.AccessId == 5101 && role.Expected);

        var newTribe = new AgileTribe { Code = "TRIBE-ABIERTA", Name = "Tribe sin vencimiento", Status = "Activo" };
        db.AgileTribes.Add(newTribe);
        await db.SaveChangesAsync();
        squad.TribeId = newTribe.Id;
        await db.SaveChangesAsync();

        var afterChangingTribe = await calculation.CalculateAsync(seeded.Assignment.PersonId,
            new DateTimeOffset(2026, 1, 31, 12, 30, 45, TimeSpan.Zero));
        Assert.Contains(afterChangingTribe!.Roles, role => role.AccessId == 5101 && role.Expected);
    }

    [Fact]
    public async Task PersonDeactivationPreservesCurrentAndExpiredAgileAssignments()
    {
        await using var db = CreateDatabase();
        var seeded = await SeedStructureRoleAggregateAsync(db, "Chapter");
        var expired = new PersonAgileRoleAssignment
        {
            PersonId = seeded.Assignment.PersonId,
            EmployeeNumber = seeded.Assignment.EmployeeNumber,
            PersonDisplayName = seeded.Assignment.PersonDisplayName,
            AgileRoleId = seeded.Role.Id,
            AgileRoleCode = seeded.Role.Code,
            AgileRoleName = seeded.Role.Name,
            StructureType = "Chapter",
            AssignmentMode = "Permanente",
            Status = "Activo",
            StartDate = new DateTime(2025, 1, 1),
            EndDate = new DateTime(2025, 12, 31)
        };
        SetAssignmentStructure(expired, "Chapter", seeded.StructureId);
        var person = await db.Persons.SingleAsync(x => x.Id == seeded.Assignment.PersonId);
        var queueItem = new ExecutionQueueItem
        {
            QueueName = "iam-access",
            JobType = "AgilePersonLifecycle",
            EntityType = nameof(Person),
            EntityId = person.Id,
            OperationType = ExecutionOperationTypes.Deactivate,
            PayloadJson = JsonSerializer.Serialize(new
            {
                reason = "Se desactiva la Identidad del escenario aislado.",
                reasonContext = new OperationReasonContext("SystemGenerated", "System", null, "System", null, null, false)
            }),
            Status = "Running",
            AvailableAt = DateTimeOffset.UtcNow
        };
        db.AddRange(expired, queueItem);
        await db.SaveChangesAsync();
        var service = CreateService(db);

        await service.ApplyPersonAgileLifecycleByInternalIdAsync(
            person.Id,
            "Deactivate",
            queueItem.Id);
        db.ChangeTracker.Clear();

        var current = await db.PersonAgileRoleAssignments.IgnoreQueryFilters()
            .SingleAsync(x => x.Id == seeded.Assignment.Id);
        var deactivatedPerson = await db.Persons.SingleAsync(x => x.Id == person.Id);
        var preservedHistory = await db.PersonAgileRoleAssignments.IgnoreQueryFilters()
            .SingleAsync(x => x.Id == expired.Id);
        Assert.Equal("Inactive", deactivatedPerson.EmploymentStatus);
        Assert.False(current.IsDeleted);
        Assert.Equal("Activo", current.Status);
        Assert.Null(current.ExecutionQueueItemId);
        Assert.Null(current.RemovalReason);
        Assert.Null(current.RemovalCompletedAt);
        Assert.False(preservedHistory.IsDeleted);
        Assert.Equal("Activo", preservedHistory.Status);
        Assert.Null(preservedHistory.RemovalRequestedAt);
        Assert.Equal(2, await db.PersonAgileRoleAssignments.IgnoreQueryFilters().CountAsync());
    }

    [Fact]
    public async Task AssignmentProjectsRoleAndPermissionAndRemovalReconcilesBoth()
    {
        await using var db = CreateDatabase();
        var seeded = await SeedStructureRoleAggregateAsync(db, "Chapter");
        SetStructureId(seeded.Configuration, seeded.StructureId);
        var technicalRole = new TechnicalRole
        {
            Id = 5101,
            Code = "AGILE-PROJECTED-ROLE",
            Name = "Rol técnico derivado de la asignación Agile",
            Status = "Active"
        };
        var technicalPermission = new TechnicalPermission
        {
            Id = 6101,
            Code = "AGILE-PROJECTED-PERMISSION",
            Name = "Permiso técnico derivado de la asignación Agile",
            Status = "Active"
        };
        db.AddRange(technicalRole, technicalPermission);
        await db.SaveChangesAsync();
        var calculation = new EffectiveAccessCalculationService(db);

        var initial = await calculation.CalculateAsync(seeded.Assignment.PersonId, DateTimeOffset.UtcNow);
        var expectedRole = Assert.Single(initial!.Roles, role => role.AccessId == technicalRole.Id && role.Expected);
        var expectedPermission = Assert.Single(
            initial.Permissions,
            permission => permission.AccessId == technicalPermission.Id && permission.Expected);
        var roleOrigin = Assert.Single(expectedRole.ExpectedOrigins);
        var permissionOrigin = Assert.Single(expectedPermission.ExpectedOrigins);
        Assert.Equal(seeded.Assignment.Id, roleOrigin.PersonAgileRoleAssignmentId);
        Assert.Equal(seeded.Configuration.Id, roleOrigin.AgileStructureRoleConfigurationId);
        Assert.Equal(seeded.Assignment.Id, permissionOrigin.PersonAgileRoleAssignmentId);
        Assert.Equal(seeded.Configuration.Id, permissionOrigin.AgileStructureRoleConfigurationId);

        var impact = CreateService(db);
        await ApplyAgileRemovalAsync(db, impact, seeded.Assignment.Id, "Retiro de acceso esperado derivado");
        db.ChangeTracker.Clear();

        var afterRemoval = await calculation.CalculateAsync(seeded.Assignment.PersonId, DateTimeOffset.UtcNow);
        Assert.DoesNotContain(afterRemoval!.Roles, role => role.AccessId == technicalRole.Id && role.Expected);
        Assert.DoesNotContain(
            afterRemoval.Permissions,
            permission => permission.AccessId == technicalPermission.Id && permission.Expected);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SharedTechnicalRoleRemainsExpectedUntilTheLastAgileAssignmentIsRemoved(bool sameStructure)
    {
        await using var db = CreateDatabase();
        var seeded = await SeedStructureRoleAggregateAsync(db, "Chapter");
        SetStructureId(seeded.Configuration, seeded.StructureId);
        var secondChapter = new AgileChapter
        {
            Code = "CHAPTER-SHARED",
            Name = "Chapter con acceso compartido",
            Status = "Activo"
        };
        db.AgileChapters.Add(secondChapter);
        var secondRole = seeded.Role;
        if (sameStructure)
        {
            db.SystemParameters.Add(new SystemParameter { Key = PersonFunctionPolicyParameters.AllowMultiple, Value = "true" });
            secondRole = new AgileRole { Code = "SECOND-SHARED", Name = "Segundo rol compartido", Status = "Activo" };
            db.AgileRoles.Add(secondRole);
        }
        await db.SaveChangesAsync();
        var secondStructureId = sameStructure ? seeded.StructureId : secondChapter.Id;
        var secondConfiguration = new AgileStructureRoleConfiguration
        {
            StructureType = "Chapter",
            ChapterId = secondStructureId,
            AgileRoleId = secondRole.Id,
            Status = "Activo"
        };
        db.AgileStructureRoleConfigurations.Add(secondConfiguration);
        await db.SaveChangesAsync();
        SetStructureId(secondConfiguration, secondStructureId);
        var secondAssignment = new PersonAgileRoleAssignment
        {
            PersonId = seeded.Assignment.PersonId,
            EmployeeNumber = seeded.Assignment.EmployeeNumber,
            PersonDisplayName = seeded.Assignment.PersonDisplayName,
            AgileRoleId = secondRole.Id,
            AgileRoleCode = secondRole.Code,
            AgileRoleName = secondRole.Name,
            StructureType = "Chapter",
            ChapterId = secondStructureId,
            AssignmentMode = "Permanente",
            Status = "Activo",
            StartDate = new DateTime(2026, 1, 1)
        };
        var technicalRole = new TechnicalRole
        {
            Id = 5101,
            Code = "AGILE-SHARED-ROLE",
            Name = "Rol técnico compartido",
            Status = "Active"
        };
        var technicalPermission = new TechnicalPermission
        {
            Id = 6101, Code = "AGILE-SHARED-PERMISSION", Name = "Permiso técnico compartido", Status = "Active"
        };
        db.AddRange(
            secondAssignment,
            technicalRole,
            technicalPermission,
            new AgileStructureRoleTechnicalPermission
            {
                AgileStructureRoleConfigurationId = secondConfiguration.Id,
                TechnicalPermissionId = technicalPermission.Id
            },
            new AgileStructureRoleTechnicalRole
            {
                AgileStructureRoleConfigurationId = secondConfiguration.Id,
                TechnicalRoleId = technicalRole.Id
            });
        await db.SaveChangesAsync();
        var calculation = new EffectiveAccessCalculationService(db);

        var initial = await calculation.CalculateAsync(seeded.Assignment.PersonId, DateTimeOffset.UtcNow);
        var shared = Assert.Single(initial!.Roles, role => role.AccessId == technicalRole.Id && role.Expected);
        Assert.Equal(2, shared.ExpectedOrigins.Count(origin => origin.PersonAgileRoleAssignmentId.HasValue));
        var sharedPermission = Assert.Single(initial.Permissions, permission => permission.AccessId == technicalPermission.Id && permission.Expected);
        Assert.Equal(2, sharedPermission.ExpectedOrigins.Count(origin => origin.PersonAgileRoleAssignmentId.HasValue));

        var impact = CreateService(db);
        await ApplyAgileRemovalAsync(db, impact, seeded.Assignment.Id, "Retiro de una fuente compartida");
        db.ChangeTracker.Clear();

        var afterFirstRemoval = await calculation.CalculateAsync(seeded.Assignment.PersonId, DateTimeOffset.UtcNow);
        var stillExpected = Assert.Single(afterFirstRemoval!.Roles, role => role.AccessId == technicalRole.Id && role.Expected);
        var remainingOrigin = Assert.Single(stillExpected.ExpectedOrigins);
        Assert.Equal(secondAssignment.Id, remainingOrigin.PersonAgileRoleAssignmentId);
        var remainingPermission = Assert.Single(afterFirstRemoval.Permissions, permission => permission.AccessId == technicalPermission.Id && permission.Expected);
        Assert.Equal(secondAssignment.Id, Assert.Single(remainingPermission.ExpectedOrigins).PersonAgileRoleAssignmentId);

        await ApplyAgileRemovalAsync(db, impact, secondAssignment.Id, "Retiro de la última fuente compartida");
        db.ChangeTracker.Clear();

        var afterLastRemoval = await calculation.CalculateAsync(seeded.Assignment.PersonId, DateTimeOffset.UtcNow);
        Assert.DoesNotContain(afterLastRemoval!.Roles, role => role.AccessId == technicalRole.Id && role.Expected);
        Assert.DoesNotContain(afterLastRemoval.Permissions, permission => permission.AccessId == technicalPermission.Id && permission.Expected);
    }

    [Fact]
    public async Task ConfigurationChangePhysicallyReplacesCompositionAndRecalculatesExpectedAccess()
    {
        await using var db = CreateDatabase();
        var seeded = await SeedStructureRoleAggregateAsync(db, "Chapter");
        SetStructureId(seeded.Configuration, seeded.StructureId);
        var originalRole = new TechnicalRole
        {
            Id = 5101,
            Code = "AGILE-COMPOSITION-OLD",
            Name = "Rol técnico anterior",
            Status = "Active"
        };
        var replacementRole = new TechnicalRole
        {
            Id = 5102,
            Code = "AGILE-COMPOSITION-NEW",
            Name = "Rol técnico nuevo",
            Status = "Active"
        };
        db.AddRange(originalRole, replacementRole);
        await db.SaveChangesAsync();
        var calculation = new EffectiveAccessCalculationService(db);

        var beforeChange = await calculation.CalculateAsync(seeded.Assignment.PersonId, DateTimeOffset.UtcNow);
        Assert.Contains(beforeChange!.Roles, role => role.AccessId == originalRole.Id && role.Expected);
        Assert.DoesNotContain(beforeChange.Roles, role => role.AccessId == replacementRole.Id && role.Expected);

        var recipientAccess = new NoOpRecipientAccessService();
        var impact = CreateService(db, recipientAccess);
        var proposal = JsonSerializer.Serialize(new
            {
                Id = seeded.Configuration.Id,
                StructureType = "Chapter",
                ChapterId = seeded.StructureId,
                AgileRoleId = seeded.Role.Id,
                Status = "Activo",
                TechnicalRoleIds = new[] { replacementRole.Id },
                TechnicalPermissionIds = Array.Empty<long>()
            });
        var commandId = await PrepareConfigurationCommandAsync(db, seeded.Configuration, proposal, ExecutionOperationTypes.ChangeTechnicalComposition);
        var affectedPersonIds = await impact.ApplyAgileStructureRoleConfigurationChangeByInternalIdAsync(
            seeded.Configuration.Id, proposal, commandId);
        foreach (var personId in affectedPersonIds)
        {
            await impact.ReconcilePersonAccessByInternalIdAsync(
                personId,
                new AccessImpactRequest(
                    Execute: false,
                    DryRun: true,
                    Reason: "Cambiar composición técnica Agile",
                    IdempotencyKey: $"agile-composition-change:{personId}"));
        }
        db.ChangeTracker.Clear();

        Assert.Single(affectedPersonIds);
        Assert.Equal(1, recipientAccess.SynchronizationCalls);
        var mappings = await db.AgileStructureRoleTechnicalRoles
            .Where(x => x.AgileStructureRoleConfigurationId == seeded.Configuration.Id)
            .ToListAsync();
        Assert.Equal(replacementRole.Id, Assert.Single(mappings).TechnicalRoleId);
        var afterChange = await calculation.CalculateAsync(seeded.Assignment.PersonId, DateTimeOffset.UtcNow);
        Assert.DoesNotContain(afterChange!.Roles, role => role.AccessId == originalRole.Id && role.Expected);
        Assert.Contains(afterChange.Roles, role => role.AccessId == replacementRole.Id && role.Expected);
        Assert.False((await db.PersonAgileRoleAssignments.IgnoreQueryFilters()
            .SingleAsync(x => x.Id == seeded.Assignment.Id)).IsDeleted);
    }

    [Theory]
    [InlineData("Tribe")]
    [InlineData("Squad")]
    [InlineData("Chapter")]
    [InlineData("Guild")]
    public async Task CurrentAgilePopulationIncludesAssignmentsAddedAfterTheTaskSnapshot(string structureType)
    {
        await using var db = CreateDatabase();
        var seeded = await SeedStructureRoleAggregateAsync(db, structureType);
        var capturedPersonIds = new[] { seeded.Assignment.PersonId };
        var addedPerson = new Person
        {
            EmployeeNumber = $"AGILE-LATE-{structureType}",
            FirstName = "Persona",
            LastName = "Agregada después",
            Email = $"agile.late.{structureType.ToLowerInvariant()}@example.test",
            EmploymentStatus = "Active"
        };
        db.Add(addedPerson);
        await db.SaveChangesAsync();
        var addedAssignment = new PersonAgileRoleAssignment
        {
            PersonId = addedPerson.Id,
            EmployeeNumber = addedPerson.EmployeeNumber,
            PersonDisplayName = addedPerson.FullName,
            AgileRoleId = seeded.Role.Id,
            AgileRoleCode = seeded.Role.Code,
            AgileRoleName = seeded.Role.Name,
            StructureType = structureType,
            AssignmentMode = "Permanente",
            Status = "Activo",
            StartDate = new DateTime(2026, 1, 2)
        };
        SetAssignmentStructure(addedAssignment, structureType, seeded.StructureId);
        db.PersonAgileRoleAssignments.Add(addedAssignment);
        await db.SaveChangesAsync();

        var population = new SATAxis.Infrastructure.Batch.AccessImpactPopulationQuery(db);
        var rolePopulation = await population.GetForAgileRoleByInternalIdAsync(seeded.Role.Id);
        var structurePopulation = await population.GetForAgileStructureByInternalIdAsync(structureType, seeded.StructureId);

        Assert.DoesNotContain(addedPerson.Id, capturedPersonIds);
        Assert.Contains(addedPerson.Id, rolePopulation!.PersonIds);
        Assert.Contains(addedPerson.Id, structurePopulation!.PersonIds);
    }

    [Fact]
    public async Task GovernedAssignmentRemovalFailureKeepsTheRowAndRetryCompletesDeletion()
    {
        await using var db = CreateDatabase();
        var seeded = await SeedStructureRoleAggregateAsync(db, "Chapter");
        await PrepareResolvableAssignmentCatalogAsync(db);
        var tasks = new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService());
        var agile = new AgileEnterpriseService(db, tasks);
        await agile.RemovePersonAgileRoleAssignmentAsync(
            seeded.Assignment.PublicId,
            "Baja gobernada con reintento", rowVersion: Convert.ToBase64String(seeded.Assignment.RowVersion));
        db.ChangeTracker.Clear();

        var recipientAccess = new FailOnceRecipientAccessService();
        var impact = CreateService(db, recipientAccess);
        var queue = await db.ExecutionQueueItems.SingleAsync(); queue.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        var failed = await Assert.ThrowsAsync<SataxisExecutionException>(() => impact.RemovePersonAgileRoleAssignmentByInternalIdAsync(
            seeded.Assignment.Id,
            new AccessImpactRequest(Execute: true, Reason: "Baja gobernada con reintento", InternalOriginExecutionQueueItemId: queue.Id)));
        db.ChangeTracker.Clear();

        Assert.True(failed.Retryable);
        var preserved = await db.PersonAgileRoleAssignments.IgnoreQueryFilters()
            .SingleAsync(x => x.Id == seeded.Assignment.Id);
        Assert.False(preserved.IsDeleted);
        Assert.Equal("Baja fallida", preserved.Status);
        Assert.NotNull(preserved.RemovalFailedAt);
        Assert.Null(preserved.RemovalCompletedAt);
        Assert.Contains("sincronización", preserved.RemovalFailure, StringComparison.OrdinalIgnoreCase);

        var retried = await impact.RemovePersonAgileRoleAssignmentByInternalIdAsync(
            seeded.Assignment.Id,
            new AccessImpactRequest(Execute: true, Reason: "Baja gobernada con reintento", InternalOriginExecutionQueueItemId: queue.Id));
        db.ChangeTracker.Clear();

        Assert.NotNull(retried);
        Assert.True(retried!.Success);
        var removed = await db.PersonAgileRoleAssignments.IgnoreQueryFilters()
            .SingleAsync(x => x.Id == seeded.Assignment.Id);
        Assert.True(removed.IsDeleted);
        Assert.Equal("Removido", removed.Status);
        Assert.Null(removed.RemovalFailedAt);
        Assert.Null(removed.RemovalFailure);
        Assert.NotNull(removed.RemovalCompletedAt);
        Assert.Equal(2, recipientAccess.SynchronizationCalls);
    }

    [Fact]
    public async Task WorkerHandlerMarksSynchronizationFailureRetryableAndCompletesOnRetry()
    {
        await using var db = CreateDatabase();
        var seeded = await SeedStructureRoleAggregateAsync(db, "Chapter");
        seeded.Assignment.Status = "Pendiente de baja";
        seeded.Assignment.RemovalRequestedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        await PrepareResolvableAssignmentCatalogAsync(db);
        var prepared = await AgileAssignmentLifecycleRegistration.PrepareAsync(db,
            new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService()), seeded.Assignment, true, "Baja gobernada procesada por Worker", default);
        var queue = await db.ExecutionQueueItems.SingleAsync(x => x.Id == prepared.InternalId);
        queue.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        var recipientAccess = new FailOnceRecipientAccessService();
        var impact = CreateService(db, recipientAccess);
        var handler = new AccessImpactQueueJobHandler(impact, null!, null!, null!, null!, null!, null!);
        var payloadJson = queue.PayloadJson;
        var context = new ExecutionQueueJobContext(
            (await new ExecutionQueueService(db).GetByInternalIdAsync(queue.Id))!,
            QueuePayload.Parse(payloadJson),
            new TestQueueRuntime());

        var failure = await Assert.ThrowsAsync<SataxisExecutionException>(
            () => handler.HandleAsync(context, CancellationToken.None));
        Assert.Equal("AGILE_ASSIGNMENT_REMOVAL_FAILED", failure.ErrorCode);
        Assert.True(failure.Retryable);
        db.ChangeTracker.Clear();
        var failedAssignment = await db.PersonAgileRoleAssignments.IgnoreQueryFilters()
            .SingleAsync(x => x.Id == seeded.Assignment.Id);
        Assert.False(failedAssignment.IsDeleted);
        Assert.Equal("Baja fallida", failedAssignment.Status);

        var result = await handler.HandleAsync(context, CancellationToken.None);
        Assert.IsType<AccessImpactResultDto>(result);
        db.ChangeTracker.Clear();
        var removed = await db.PersonAgileRoleAssignments.IgnoreQueryFilters()
            .SingleAsync(x => x.Id == seeded.Assignment.Id);
        Assert.True(removed.IsDeleted);
        Assert.Equal("Removido", removed.Status);
        Assert.Equal(2, recipientAccess.SynchronizationCalls);
    }

    [Fact]
    public async Task PersonReconciliationChildUsesParentScopeAndKeepsItsOwnOrigin()
    {
        await using var db = CreateDatabase();
        await AssertPersonReconciliationChildUsesParentScopeAndKeepsItsOwnOriginAsync(db);
    }

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public async Task PersonReconciliationChildUsesParentScopeAndKeepsItsOwnOriginSql()
    {
        const string prefix = "SATAxisPersonScopeTest_";
        var databaseName = prefix + Guid.NewGuid().ToString("N");
        var connection = new SqlConnectionStringBuilder
        {
            DataSource = "localhost",
            InitialCatalog = databaseName,
            IntegratedSecurity = true,
            Encrypt = false,
            ConnectTimeout = 10
        }.ConnectionString;
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer(connection, sql => sql
                .CommandTimeout(120)
                .MigrationsHistoryTable("__EFMigrationsHistory", SataxisDbContext.DefaultSchema))
            .Options;
        try
        {
            await using var db = new SataxisDbContext(options);
            await db.Database.MigrateAsync();
            await AssertPersonReconciliationChildUsesParentScopeAndKeepsItsOwnOriginAsync(db);
        }
        finally
        {
            if (!databaseName.StartsWith(prefix, StringComparison.Ordinal)
                || !Guid.TryParseExact(databaseName[prefix.Length..], "N", out _))
            {
                throw new InvalidOperationException("El nombre de la base temporal de prueba no es seguro.");
            }
            SqlConnection.ClearAllPools();
            await using var cleanup = new SataxisDbContext(options);
            await cleanup.Database.EnsureDeletedAsync();
        }
    }

    [LiveSqlServerFact]
    [Trait("Category", "LiveSqlServer")]
    public async Task InitialMigrationOmitsRetiredAgileApprovalFlags()
    {
        const string prefix = "SATAxisAgileApprovalSchemaTest_";
        var databaseName = prefix + Guid.NewGuid().ToString("N");
        var connection = new SqlConnectionStringBuilder
        {
            DataSource = "localhost",
            InitialCatalog = databaseName,
            IntegratedSecurity = true,
            Encrypt = false,
            ConnectTimeout = 10
        }.ConnectionString;
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer(connection, sql => sql
                .CommandTimeout(120)
                .MigrationsHistoryTable("__EFMigrationsHistory", SataxisDbContext.DefaultSchema))
            .Options;

        try
        {
            await using var db = new SataxisDbContext(options);
            await db.Database.MigrateAsync();
            await db.Database.OpenConnectionAsync();
            await using var command = db.Database.GetDbConnection().CreateCommand();
            command.CommandText = """
                SELECT COUNT(*)
                FROM INFORMATION_SCHEMA.COLUMNS
                WHERE TABLE_SCHEMA = 'sataxis'
                  AND TABLE_NAME = 'AgileRole'
                  AND COLUMN_NAME IN ('RequiresApproval', 'RequiresAssignmentApproval', 'ApprovalBeforeRevocation');
                """;

            Assert.Equal(0, Convert.ToInt32(await command.ExecuteScalarAsync()));
        }
        finally
        {
            if (!databaseName.StartsWith(prefix, StringComparison.Ordinal)
                || !Guid.TryParseExact(databaseName[prefix.Length..], "N", out _))
            {
                throw new InvalidOperationException("El nombre de la base temporal de prueba no es seguro.");
            }
            SqlConnection.ClearAllPools();
            await using var cleanup = new SataxisDbContext(options);
            await cleanup.Database.EnsureDeletedAsync();
        }
    }

    private static async Task AssertPersonReconciliationChildUsesParentScopeAndKeepsItsOwnOriginAsync(
        SataxisDbContext db
    )
    {
        var person = new Person
        {
            EmployeeNumber = "PERSON-CHILD-SCOPE",
            FirstName = "Persona",
            LastName = "Alcance hijo",
            Email = "person.child.scope@example.test",
            EmploymentStatus = "Active"
        };
        db.Persons.Add(person);
        await db.SaveChangesAsync();

        var scope = new PolicyAccessReconciliationScope(
            RequestedTechnicalRoleIds: [7101],
            TechnicalRoleIds: [7102],
            TechnicalPermissionIds: [7103]);
        var parent = new ExecutionQueueItem
        {
            QueueName = ExecutionQueueNames.IamAccess,
            JobType = ExecutionQueueTypes.RoleModelApplication,
            OperationType = "Update",
            Status = ExecutionQueueStatuses.Completed,
            EntityType = nameof(TechnicalRole),
            EntityId = 7101,
            AvailableAt = DateTimeOffset.UtcNow,
            ResultJson = new PolicyAccessReconciliationCheckpoint(
                nameof(TechnicalRole),
                7101,
                new Dictionary<long, PolicyAccessReconciliationScope> { [person.Id] = scope })
                .Write(null)
        };
        db.ExecutionQueueItems.Add(parent);
        await db.SaveChangesAsync();

        var child = new ExecutionQueueItem
        {
            QueueName = ExecutionQueueNames.IamAccess,
            JobType = ExecutionQueueTypes.AccessModelPersonReconciliation,
            OperationType = "Reconcile",
            Status = ExecutionQueueStatuses.Running,
            EntityType = nameof(Person),
            EntityId = person.Id,
            ParentExecutionQueueItemId = parent.Id,
            AvailableAt = DateTimeOffset.UtcNow
        };
        db.ExecutionQueueItems.Add(child);
        await db.SaveChangesAsync();

        var recipientAccess = new NoOpRecipientAccessService();
        var result = await CreateService(db, recipientAccess).ReconcilePersonAccessByInternalIdAsync(
            person.Id,
            new AccessImpactRequest(
                Execute: true,
                Reason: "Reconciliación individual de prueba",
                InternalOriginExecutionQueueItemId: child.Id));

        Assert.NotNull(result);
        Assert.True(result!.Success);
        Assert.Equal(child.Id, recipientAccess.LastInternalOriginExecutionQueueItemId);
        Assert.NotNull(recipientAccess.LastReconciliationScope);
        Assert.Equal(scope.RequestedTechnicalRoleIds, recipientAccess.LastReconciliationScope!.RequestedTechnicalRoleIds);
        Assert.Equal(scope.TechnicalRoleIds, recipientAccess.LastReconciliationScope.TechnicalRoleIds);
        Assert.Equal(scope.TechnicalPermissionIds, recipientAccess.LastReconciliationScope.TechnicalPermissionIds);
    }

    [Fact]
    public async Task WorkerRejectsAnIncompatibleFunctionBeforeSynchronizingAccess()
    {
        await using var db = CreateDatabase();
        var seeded = await SeedStructureRoleAggregateAsync(db, "Squad");
        await PrepareResolvableAssignmentCatalogAsync(db);
        var prepared = await AgileAssignmentLifecycleRegistration.PrepareAsync(db,
            new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService()), seeded.Assignment, false, "Prueba de conflicto", default);
        var queue = await db.ExecutionQueueItems.SingleAsync(x => x.Id == prepared.InternalId);
        queue.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        var item = (await new ExecutionQueueService(db).GetByInternalIdAsync(queue.Id))!;
        var recipientAccess = new NoOpRecipientAccessService();
        var handler = new AccessImpactQueueJobHandler(CreateService(db, recipientAccess), null!, null!, null!, null!, null!, null!);
        // Borrador inválido en el contexto: este caso sólo prueba orden de validación y clasificación,
        // no persistencia ni carreras SQL (cubiertas por PersonFunctionPolicySqlTests).
        (await db.AgileTribes.SingleAsync()).TribeOwnerPersonId = seeded.Assignment.PersonId;
        var payloadJson = queue.PayloadJson;
        var context = new ExecutionQueueJobContext(
            item,
            QueuePayload.Parse(payloadJson), new TestQueueRuntime());
        var failure = await Assert.ThrowsAsync<SataxisExecutionException>(() => handler.HandleAsync(context, CancellationToken.None));
        Assert.Equal("PERSON_FUNCTION_CONFLICT", failure.ErrorCode);
        Assert.False(failure.Retryable);
        Assert.Equal(0, recipientAccess.SynchronizationCalls);
    }

    [Fact]
    public async Task ApiAssignmentUsesItsPersistedPayloadAndWorkerRetryProducesDerivedAccessAndAudit()
    {
        await using var db = CreateDatabase();
        var seeded = await SeedStructureRoleAggregateAsync(db, "Chapter");
        seeded.Assignment.IsDeleted = true;
        seeded.Assignment.Status = "Removido";
        seeded.Assignment.RemovalCompletedAt = DateTimeOffset.UtcNow;
        var technicalRole = new TechnicalRole
        {
            Id = 5101,
            Code = "AGILE-INTEGRAL-ROLE",
            Name = "Rol técnico de la asignación integral",
            Status = "Active"
        };
        var technicalPermission = new TechnicalPermission
        {
            Id = 6101,
            Code = "AGILE-INTEGRAL-PERMISSION",
            Name = "Permiso técnico de la asignación integral",
            Status = "Active"
        };
        db.AddRange(technicalRole, technicalPermission);
        await db.SaveChangesAsync();
        await PrepareResolvableAssignmentCatalogAsync(db);

        var person = await db.Persons.SingleAsync(x => x.Id == seeded.Assignment.PersonId);
        var chapter = await db.AgileChapters.SingleAsync(x => x.Id == seeded.StructureId);
        var tasks = new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService());
        var agile = new AgileEnterpriseService(db, tasks);
        var controller = new AgileEnterpriseController(agile);
        var request = new SavePersonAgileRoleAssignmentRequest(
            person.PublicId,
            "Chapter",
            chapter.PublicId,
            seeded.Role.PublicId,
            "Permanente",
            null,
            null,
            "Asignación integral con reintento");

        var response = await controller.CreatePersonAgileRoleAssignment(request, CancellationToken.None);
        var ok = Assert.IsType<OkObjectResult>(response.Result);
        var created = Assert.IsType<PersonAgileRoleAssignmentItem>(ok.Value);
        db.ChangeTracker.Clear();

        var assignment = await db.PersonAgileRoleAssignments.IgnoreQueryFilters()
            .SingleAsync(x => x.PublicId == created.Id);
        Assert.Equal("Pendiente de ejecución", assignment.Status);
        Assert.NotNull(assignment.ExecutionQueueItemId);
        var queue = await db.ExecutionQueueItems.IgnoreQueryFilters()
            .SingleAsync(x => x.Id == assignment.ExecutionQueueItemId!.Value);
        Assert.Equal(ExecutionQueueTypes.PersonAgileRoleAssignmentApplication, queue.JobType);
        Assert.Equal(ExecutionOperationTypes.AssignRelation, queue.OperationType);
        Assert.Equal(ExecutionQueueStatuses.Paused, queue.Status);
        using (var dispatchResult = JsonDocument.Parse(queue.ResultJson))
        {
            var dispatch = dispatchResult.RootElement.GetProperty("workerDispatch");
            Assert.Equal(WorkerDispatchGroups.AccessModelChange, dispatch.GetProperty("group").GetString());
            Assert.Equal(WorkerDispatchModes.Manual, dispatch.GetProperty("mode").GetString());
            Assert.Equal(WorkerDispatchStatuses.WaitingManual, dispatch.GetProperty("status").GetString());
        }
        using (var payload = JsonDocument.Parse(queue.PayloadJson))
        {
            Assert.Equal("PersonAgileRoleAssignment", payload.RootElement.GetProperty("entityType").GetString());
            Assert.Equal("AssignRelation", payload.RootElement.GetProperty("operationType").GetString());
            Assert.Equal(request.Reason, payload.RootElement.GetProperty("reason").GetString());
            Assert.Contains(
                $"\"Id\":{assignment.Id}",
                payload.RootElement.GetProperty("afterJson").GetString(),
                StringComparison.Ordinal);
        }

        var audit = new CapturingAuditWriter();
        var recipientAccess = new FailOnceRecipientAccessService();
        var impact = CreateService(db, recipientAccess, audit);
        var handler = new AccessImpactQueueJobHandler(impact, null!, null!, null!, null!, null!, null!);
        queue.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        var context = new ExecutionQueueJobContext(
            (await new ExecutionQueueService(db).GetByInternalIdAsync(queue.Id))!,
            QueuePayload.Parse(queue.PayloadJson),
            new TestQueueRuntime());

        var failure = await Assert.ThrowsAsync<SataxisExecutionException>(
            () => handler.HandleAsync(context, CancellationToken.None));
        Assert.Equal("AGILE_ASSIGNMENT_FAILED", failure.ErrorCode);
        Assert.True(failure.Retryable);
        db.ChangeTracker.Clear();
        var preserved = await db.PersonAgileRoleAssignments.IgnoreQueryFilters()
            .SingleAsync(x => x.Id == assignment.Id);
        Assert.False(preserved.IsDeleted);
        Assert.Equal(queue.Id, preserved.ExecutionQueueItemId);

        var result = await handler.HandleAsync(context, CancellationToken.None);
        var applied = Assert.IsType<AccessImpactResultDto>(result);
        Assert.True(applied.Success);
        db.ChangeTracker.Clear();

        var completed = await db.PersonAgileRoleAssignments.IgnoreQueryFilters()
            .SingleAsync(x => x.Id == assignment.Id);
        Assert.Equal("Activo", completed.Status);
        Assert.False(completed.IsDeleted);
        // Este doble acredita el reintento, pero no persiste fuentes de permisos.
        // El número de tareas devuelto por él no equivale a permisos derivados.
        Assert.Equal(0, completed.DerivedTechnicalPermissionCount);
        Assert.Equal(2, recipientAccess.SynchronizationCalls);
        Assert.Contains(
            audit.Entries,
            entry => entry.Action == "AgileRoleAppliedWithGovernedImpact"
                && entry.TargetEntityPublicId == completed.PublicId
                && entry.Result == "Success");
    }

    [Fact]
    public async Task AFinishedAssignmentDoesNotBlockANewNonOverlappingPeriodInTheSameStructure()
    {
        await using var db = CreateDatabase();
        var seeded = await SeedStructureRoleAggregateAsync(db, "Chapter");
        await PrepareResolvableAssignmentCatalogAsync(db);
        seeded.Assignment.EndDate = new DateTime(2026, 1, 31);
        await db.SaveChangesAsync();

        var personPublicId = await db.Persons.Where(x => x.Id == seeded.Assignment.PersonId).Select(x => x.PublicId).SingleAsync();
        var chapterPublicId = await db.AgileChapters.Where(x => x.Id == seeded.StructureId).Select(x => x.PublicId).SingleAsync();
        var agile = new AgileEnterpriseService(db, new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService()));

        var created = await agile.CreatePersonAgileRoleAssignmentAsync(new SavePersonAgileRoleAssignmentRequest(
            personPublicId,
            "Chapter",
            chapterPublicId,
            seeded.Role.PublicId,
            "Temporal",
            new DateTimeOffset(2026, 2, 1, 0, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 2, 28, 0, 0, 0, TimeSpan.Zero),
            "Nuevo período no superpuesto"));

        var row = await db.PersonAgileRoleAssignments.SingleAsync(x => x.Id == created.InternalId);
        Assert.Equal("Temporal", row.AssignmentMode);
        Assert.Equal(new DateTimeOffset(2026, 2, 1, 0, 0, 0, TimeSpan.Zero), row.StartDate);
        Assert.Equal(new DateTimeOffset(2026, 2, 28, 0, 0, 0, TimeSpan.Zero), row.EndDate);
        Assert.Equal(0, created.RequiredApprovalCount);
    }

    [Fact]
    public async Task AssignmentResponseExposesTheApprovalCountFrozenFromItsActionPolicy()
    {
        await using var db = CreateDatabase();
        var seeded = await SeedStructureRoleAggregateAsync(db, "Chapter");
        await PrepareResolvableAssignmentCatalogAsync(db);
        seeded.Assignment.EndDate = new DateTime(2026, 1, 31);

        var approverRole = new SysRole
        {
            Code = SysRoleCodes.SuperAdministrator,
            Name = "Administrador aprobador",
            IsActive = true
        };
        db.AddInitialRoleGrants(approverRole);
        var approver = new SysUser
        {
            Username = "aprobador-asignacion-agile",
            DisplayName = "Aprobador asignación Agile",
            IsActive = true
        };
        db.AddRange(approverRole, approver);
        await db.SaveChangesAsync();
        db.AddRange(
            new SysUserRole { SysUserId = approver.Id, SysRoleId = approverRole.Id },
            new ActionGovernancePolicy
            {
                Code = "PERSON_AGILE_ROLE_ASSIGN",
                Name = "Asignar Rol Agile a Persona",
                EntityType = nameof(Person),
                OperationType = ExecutionOperationTypes.AssignAgileRoleInChapter,
                ExecutionMode = ActionExecutionModes.Governed,
                RequiredApprovalCount = 1,
                ApprovalLevels = [new ApprovalLevelDefinition { UserId = approver.PublicId }],
                Status = GovernancePolicyStatuses.Active
            });
        await db.SaveChangesAsync();

        var personPublicId = await db.Persons.Where(x => x.Id == seeded.Assignment.PersonId).Select(x => x.PublicId).SingleAsync();
        var chapterPublicId = await db.AgileChapters.Where(x => x.Id == seeded.StructureId).Select(x => x.PublicId).SingleAsync();
        var agile = new AgileEnterpriseService(db, new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService()));

        var created = await agile.CreatePersonAgileRoleAssignmentAsync(new SavePersonAgileRoleAssignmentRequest(
            personPublicId,
            "Chapter",
            chapterPublicId,
            seeded.Role.PublicId,
            "Temporal",
            new DateTimeOffset(2026, 2, 1, 0, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 2, 28, 0, 0, 0, TimeSpan.Zero),
            "Asignación gobernada por política"));

        Assert.Equal(1, created.RequiredApprovalCount);
        Assert.Equal("Pendiente de aprobación", created.Status);
        var queue = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == created.ExecutionQueueItemId);
        using var payload = JsonDocument.Parse(queue.PayloadJson);
        Assert.Equal(1, payload.RootElement.GetProperty("requiredApprovalCount").GetInt32());
    }

    [Theory]
    [InlineData("Role", false)]
    [InlineData("Configuration", false)]
    [InlineData("ParentTribe", false)]
    [InlineData("Squad", false)]
    [InlineData("Squad", true)]
    public async Task AssignmentKeepsDeclaredValidityWhenAnAgileSourceClipsIt(string boundedSource, bool disjoint)
    {
        await using var db = CreateDatabase();
        var seeded = await SeedStructureRoleAggregateAsync(db, "Squad");
        await PrepareResolvableAssignmentCatalogAsync(db);
        var squad = await db.AgileSquads.SingleAsync(x => x.Id == seeded.StructureId);
        var tribe = await db.AgileTribes.SingleAsync(x => x.Id == squad.TribeId);
        var cutoff = DateTimeOffset.UtcNow.AddDays(10);
        if (boundedSource == "Role") seeded.Role.ValidTo = cutoff;
        if (boundedSource == "Configuration") seeded.Configuration.ValidTo = cutoff;
        if (boundedSource == "ParentTribe") tribe.EndDate = cutoff;
        if (boundedSource == "Squad") squad.EndDate = cutoff;
        seeded.Assignment.Status = "Cancelado";
        await db.SaveChangesAsync();

        var personPublicId = await db.Persons.Where(x => x.Id == seeded.Assignment.PersonId).Select(x => x.PublicId).SingleAsync();
        var agile = new AgileEnterpriseService(db, new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService()));
        var request = new SavePersonAgileRoleAssignmentRequest(
            personPublicId,
            "Squad",
            squad.PublicId,
            seeded.Role.PublicId,
            "Permanente",
            disjoint ? cutoff : cutoff.AddDays(-2),
            null,
            "Vigencia fuera del contexto");

        var preview = await agile.GetAssignmentContextValidityAsync("Squad", squad.PublicId, seeded.Role.PublicId);
        var created = await agile.CreatePersonAgileRoleAssignmentAsync(request);
        Assert.Equal(request.ValidFrom, created.ValidFrom);
        Assert.Null(created.ValidTo);
        var effective = Assert.IsType<AgileValidityPeriod>(created.EffectiveValidity);
        Assert.Equal(preview.EffectiveValidity!.Value.Intersect(new(request.ValidFrom, null)), effective);
        Assert.Equal(cutoff, effective.ValidTo);
        Assert.Equal(!disjoint, effective.HasOverlap);
        await Assert.ThrowsAsync<InvalidOperationException>(() => agile.CreatePersonAgileRoleAssignmentAsync(request));
    }

    [Fact]
    public async Task ReassigningADeletedPersonStructurePairCreatesANewRowAndRejectsAnActiveDuplicate()
    {
        await using var db = CreateDatabase();
        var seeded = await SeedStructureRoleAggregateAsync(db, "Chapter");
        await PrepareResolvableAssignmentCatalogAsync(db);
        var impact = CreateService(db);
        await ApplyAgileRemovalAsync(db, impact, seeded.Assignment.Id, "Retiro previo");
        db.ChangeTracker.Clear();

        var personPublicId = await db.Persons
            .Where(x => x.Id == seeded.Assignment.PersonId)
            .Select(x => x.PublicId)
            .SingleAsync();
        var chapterPublicId = await db.AgileChapters
            .Where(x => x.Id == seeded.StructureId)
            .Select(x => x.PublicId)
            .SingleAsync();
        var tasks = new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService());
        var agile = new AgileEnterpriseService(db, tasks);
        var request = new SavePersonAgileRoleAssignmentRequest(
            personPublicId,
            "Chapter",
            chapterPublicId,
            seeded.Role.PublicId,
            "Permanente",
            new DateTimeOffset(2026, 2, 1, 0, 0, 0, TimeSpan.Zero),
            null,
            "Reincorporación como fila nueva");

        var created = await agile.CreatePersonAgileRoleAssignmentAsync(request);
        db.ChangeTracker.Clear();

        Assert.NotEqual(seeded.Assignment.Id, created.InternalId);
        var rows = await db.PersonAgileRoleAssignments.IgnoreQueryFilters()
            .Where(x => x.PersonId == seeded.Assignment.PersonId && x.ChapterId == seeded.StructureId)
            .OrderBy(x => x.Id)
            .ToListAsync();
        Assert.Equal(2, rows.Count);
        Assert.True(rows[0].IsDeleted);
        Assert.False(rows[1].IsDeleted);
        Assert.Equal("Permanente", rows[1].AssignmentMode);
        Assert.Equal(request.ValidFrom, rows[1].StartDate);
        Assert.Null(rows[1].EndDate);
        Assert.Contains(rows[1].Status, new[] { "Pendiente de aprobación", "Pendiente de ejecución" });
        Assert.NotNull(rows[1].ExecutionQueueItemId);

        var duplicate = agile.CreatePersonAgileRoleAssignmentAsync(request with { Reason = "Duplicado" });
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => duplicate);
        Assert.Contains("ya tiene una asignación", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SamePersonCanHaveActiveAssignmentsInDifferentSquads()
    {
        await using var db = CreateDatabase();
        var person = new Person
        {
            EmployeeNumber = "AGILE-MULTI-SQUAD-PERSON",
            FirstName = "Persona",
            LastName = "Multisquad",
            Email = "persona.multisquad@example.test",
            EmploymentStatus = "Active"
        };
        var role = new AgileRole
        {
            Code = "AGILE-MULTI-SQUAD-ROLE",
            Name = "Rol para varios Squads",
            Status = "Activo"
        };
        var tribe = new AgileTribe
        {
            Code = "TRIBE-MULTI-SQUAD",
            Name = "Tribe multisquad",
            Status = "Activo"
        };
        db.AddRange(person, role, tribe);
        await db.SaveChangesAsync();

        var firstSquad = new AgileSquad
        {
            Code = "SQUAD-MULTI-1",
            Name = "Squad uno",
            TribeId = tribe.Id,
            TribeCode = tribe.Code,
            TribeName = tribe.Name,
            Status = "Activo"
        };
        var secondSquad = new AgileSquad
        {
            Code = "SQUAD-MULTI-2",
            Name = "Squad dos",
            TribeId = tribe.Id,
            TribeCode = tribe.Code,
            TribeName = tribe.Name,
            Status = "Activo"
        };
        db.AddRange(firstSquad, secondSquad);
        await db.SaveChangesAsync();
        db.AddRange(
            new AgileStructureRoleConfiguration
            {
                StructureType = "Squad",
                SquadId = firstSquad.Id,
                AgileRoleId = role.Id,
                Status = "Activo"
            },
            new AgileStructureRoleConfiguration
            {
                StructureType = "Squad",
                SquadId = secondSquad.Id,
                AgileRoleId = role.Id,
                Status = "Activo"
            });
        await db.SaveChangesAsync();

        var tasks = new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService());
        var agile = new AgileEnterpriseService(db, tasks);
        var first = await agile.CreatePersonAgileRoleAssignmentAsync(new SavePersonAgileRoleAssignmentRequest(
            person.PublicId,
            "Squad",
            firstSquad.PublicId,
            role.PublicId,
            "Permanente",
            null,
            null,
            "Asignación al primer Squad"));
        // Las dos funciones pueden estar activas, pero sus cambios sobre la
        // misma Identidad se registran y aplican de a uno.
        await ApplyCreatedAssignmentAsync(first.InternalId);
        var second = await agile.CreatePersonAgileRoleAssignmentAsync(new SavePersonAgileRoleAssignmentRequest(
            person.PublicId,
            "Squad",
            secondSquad.PublicId,
            role.PublicId,
            "Permanente",
            null,
            null,
            "Asignación al segundo Squad"));
        await ApplyCreatedAssignmentAsync(second.InternalId);
        db.ChangeTracker.Clear();

        Assert.NotEqual(first.InternalId, second.InternalId);
        var assignments = await db.PersonAgileRoleAssignments.IgnoreQueryFilters()
            .Where(x => x.PersonId == person.Id && !x.IsDeleted)
            .OrderBy(x => x.Id)
            .ToListAsync();
        Assert.Equal(2, assignments.Count);
        Assert.Equal(new[] { firstSquad.Id, secondSquad.Id }, assignments.Select(x => x.SquadId!.Value).OrderBy(x => x).ToArray());
        Assert.All(assignments, x => Assert.NotNull(x.ExecutionQueueItemId));
        Assert.All(assignments, x => Assert.Equal("Activo", x.Status));

        async Task ApplyCreatedAssignmentAsync(long assignmentId)
        {
            var command = await db.ExecutionQueueItems.SingleAsync(x =>
                x.EntityType == nameof(PersonAgileRoleAssignment) && x.EntityId == assignmentId);
            command.Status = ExecutionQueueStatuses.Running;
            await db.SaveChangesAsync();
            var result = await CreateService(db).ApplyPersonAgileRoleAssignmentByInternalIdAsync(assignmentId,
                new AccessImpactRequest(Execute: true, DryRun: false, Reason: "Aplicar asignación del fixture")
                { InternalOriginExecutionQueueItemId = command.Id });
            Assert.True(result!.Success);
            var completed = await new ExecutionQueueService(db).CompleteByInternalIdAsync(command.Id,
                new(true, ResultJson: JsonSerializer.Serialize(result)));
            Assert.Equal(ExecutionQueueStatuses.Completed, completed!.Status);
        }
    }

    [Theory]
    [InlineData("Squad", "Tribe")]
    [InlineData("Tribe", "Squad")]
    public async Task PersonCannotReceiveAgileRolesInSquadAndItsTribeRegardlessOfAssignmentOrder(
        string firstStructureType,
        string secondStructureType)
    {
        await using var db = CreateDatabase();
        var person = new Person
        {
            EmployeeNumber = "AGILE-SQUAD-TRIBE-CONFLICT-PERSON",
            FirstName = "Persona",
            LastName = "Conflicto Squad Tribe",
            Email = "persona.squad.tribe@example.test",
            EmploymentStatus = "Active"
        };
        var tribeRole = new AgileRole
        {
            Code = "AGILE-TRIBE-CONFLICT-ROLE",
            Name = "Rol de Tribe",
            Status = "Activo"
        };
        var squadRole = new AgileRole
        {
            Code = "AGILE-SQUAD-CONFLICT-ROLE",
            Name = "Rol de Squad",
            Status = "Activo"
        };
        var tribe = new AgileTribe
        {
            Code = "TRIBE-ASSIGNMENT-CONFLICT",
            Name = "Tribe con validación de asignaciones",
            Status = "Activo"
        };
        db.AddRange(person, tribeRole, squadRole, tribe);
        await db.SaveChangesAsync();

        var squad = new AgileSquad
        {
            Code = "SQUAD-ASSIGNMENT-CONFLICT",
            Name = "Squad con validación de asignaciones",
            TribeId = tribe.Id,
            TribeCode = tribe.Code,
            TribeName = tribe.Name,
            Status = "Activo"
        };
        db.Add(squad);
        await db.SaveChangesAsync();
        db.AddRange(
            new AgileStructureRoleConfiguration
            {
                StructureType = "Tribe",
                TribeId = tribe.Id,
                AgileRoleId = tribeRole.Id,
                Status = "Activo"
            },
            new AgileStructureRoleConfiguration
            {
                StructureType = "Squad",
                SquadId = squad.Id,
                AgileRoleId = squadRole.Id,
                Status = "Activo"
            });
        await db.SaveChangesAsync();

        var tasks = new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService());
        var agile = new AgileEnterpriseService(db, tasks);
        Guid StructureId(string type) => type == "Tribe" ? tribe.PublicId : squad.PublicId;
        Guid RoleId(string type) => type == "Tribe" ? tribeRole.PublicId : squadRole.PublicId;
        SavePersonAgileRoleAssignmentRequest Request(string type) => new(
            person.PublicId,
            type,
            StructureId(type),
            RoleId(type),
            "Permanente",
            null,
            null,
            $"Asignación inicial en {type}");

        await agile.CreatePersonAgileRoleAssignmentAsync(Request(firstStructureType));
        db.ChangeTracker.Clear();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => agile.CreatePersonAgileRoleAssignmentAsync(Request(secondStructureType)));

        Assert.Contains("una Tribe y en uno de sus Squads", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Single(await db.PersonAgileRoleAssignments.IgnoreQueryFilters()
            .Where(x => x.PersonId == person.Id && !x.IsDeleted)
            .ToListAsync());
    }


    [Fact]
    public async Task WorkerLogicallyDeletesAgileConfigurationAndAssignmentAndPhysicallyDeletesPureCompositions()
    {
        await using var db = CreateDatabase();
        var seeded = await SeedStructureRoleAggregateAsync(db, "Chapter");
        SetStructureId(seeded.Configuration, seeded.StructureId);
        var service = CreateService(db);

        var removal = JsonSerializer.Serialize(new { Id = seeded.Configuration.Id, IsDeleted = true });
        var commandId = await PrepareConfigurationCommandAsync(db, seeded.Configuration, removal, ExecutionOperationTypes.RemoveRelation);
        await service.ApplyAgileStructureRoleConfigurationChangeByInternalIdAsync(
            seeded.Configuration.Id,
            removal, commandId);
        db.ChangeTracker.Clear();

        var role = await db.AgileRoles.IgnoreQueryFilters().SingleAsync(x => x.Id == seeded.Role.Id);
        var configuration = await db.AgileStructureRoleConfigurations.IgnoreQueryFilters()
            .SingleAsync(x => x.Id == seeded.Configuration.Id);
        var assignment = await db.PersonAgileRoleAssignments.IgnoreQueryFilters()
            .SingleAsync(x => x.Id == seeded.Assignment.Id);

        Assert.False(role.IsDeleted);
        Assert.True(configuration.IsDeleted);
        Assert.Equal("Retirado", configuration.Status);
        Assert.NotNull(configuration.DeletedAt);
        Assert.True(assignment.IsDeleted);
        Assert.Equal("Removido", assignment.Status);
        Assert.NotNull(assignment.RemovalCompletedAt);
        Assert.Equal(
            "Cambio de configuración de prueba",
            assignment.RemovalReason);
        Assert.Empty(await db.AgileStructureRoleTechnicalRoles.ToListAsync());
        Assert.Empty(await db.AgileStructureRoleTechnicalPermissions.ToListAsync());

        var restoration = JsonSerializer.Serialize(new
        {
            Id = seeded.Configuration.Id, IsDeleted = false, Status = "Activo",
            StructureType = "Chapter", ChapterId = seeded.StructureId, AgileRoleId = seeded.Role.Id
        });
        var restoreId = await PrepareConfigurationCommandAsync(db, configuration, restoration, ExecutionOperationTypes.AssignRelation);
        var restore = service.ApplyAgileStructureRoleConfigurationChangeByInternalIdAsync(
            seeded.Configuration.Id,
            restoration, restoreId);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => restore);
        Assert.Contains("no puede restaurarse", error.Message, StringComparison.OrdinalIgnoreCase);
    }


    internal static IApplicationConnectorAccountRecipientAccessService RecipientAccessWithoutExternalEffects() =>
        new NoOpRecipientAccessService();

    private static AccessImpactService CreateService(
        SataxisDbContext db,
        IApplicationConnectorAccountRecipientAccessService? recipientAccess = null,
        IAuditWriter? audit = null
    )
    {
        // Estos casos aíslan la reconciliación directa. El gobierno por defecto y el Worker se prueban con SQL real.
        if (!db.ActionGovernancePolicies.Any(x => x.Code == "AGILE-REMOVAL-IMMEDIATE"))
        {
            db.Add(new ActionGovernancePolicy { Code = "AGILE-REMOVAL-IMMEDIATE", Name = "Baja inmediata del fixture",
                EntityType = nameof(PersonAgileRoleAssignment), OperationType = ExecutionOperationTypes.RemoveRelation,
                ExecutionMode = ActionExecutionModes.Immediate, Status = "Active" });
            db.SaveChanges();
        }
        var writer = audit ?? new NoOpAuditWriter();
        return new(db, writer, null!, null!, recipientAccess ?? new NoOpRecipientAccessService(),
            modelTasks: new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser(), audit: writer));
    }

    private static SataxisDbContext CreateDatabase()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase("agile-governed-lifecycle-" + Guid.NewGuid().ToString("N"))
            .AddInterceptors(new AssignmentFixtureVersion())
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        var db = new SataxisDbContext(options);
        db.Database.EnsureCreated();
        return db;
    }

    // InMemory no genera RowVersion. Esta versión ficticia sólo permite probar lógica;
    // la generación y los conflictos se verifican con SQL Server en AgileAuthority.
    private sealed class AssignmentFixtureVersion : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            foreach (var entry in eventData.Context!.ChangeTracker.Entries<PersonAgileRoleAssignment>())
                if (entry.State == EntityState.Added && entry.Entity.RowVersion.Length == 0)
                    entry.Entity.RowVersion = [0, 0, 0, 0, 0, 0, 0, 1];
            return ValueTask.FromResult(result);
        }
    }

    private static TimeZoneInfo FindTimeZone(params string[] ids)
    {
        foreach (var id in ids)
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(id);
            }
            catch (TimeZoneNotFoundException)
            {
            }
        }
        throw new InvalidOperationException($"No se encontró ninguna zona horaria de prueba: {string.Join(", ", ids)}.");
    }

    private static ExecutionQueueItemDto CreateQueueItemDto(
        long assignmentId,
        string payloadJson,
        string? jobType = null,
        string operationType = "Delete"
    )
    {
        return new(
            Id: 8101,
            PublicId: Guid.NewGuid(),
            QueueName: "iam-access",
            JobType: jobType ?? ExecutionQueueTypes.PersonAgileRoleAssignmentRemoval,
            OperationType: operationType,
            OperationVersion: 1,
            Status: "Running",
            Priority: "Normal",
            PriorityWeight: 0,
            PayloadJson: payloadJson,
            RequestSource: "Prueba automatizada",
            EntityType: "PersonAgileRoleAssignment",
            EntityId: assignmentId,
            EntitySequence: 1,
            PredecessorExecutionQueueItemId: null,
            ParentExecutionQueueItemId: null,
            CorrelationId: Guid.NewGuid().ToString("N"),
            AvailableAt: DateTimeOffset.UtcNow,
            StartedAt: DateTimeOffset.UtcNow,
            FinishedAt: null,
            LockedUntil: DateTimeOffset.UtcNow.AddMinutes(5),
            LockedByWorkerName: "worker-prueba",
            Attempts: 1,
            MaxAttempts: 3,
            LastHeartbeatAt: DateTimeOffset.UtcNow,
            ProgressPercent: 0,
            ProgressCurrent: 0,
            ProgressTotal: 1,
            ProgressMessage: string.Empty,
            WaitingForExecutionQueueItemId: null,
            WaitingForResource: string.Empty,
            WaitingReasonCode: string.Empty,
            LastProgressAt: null,
            PauseRequested: false,
            PausedAt: null,
            PauseReason: string.Empty,
            CancelRequested: false,
            CancelRequestedAt: null,
            CancelReason: string.Empty,
            ResultJson: string.Empty,
            ErrorMessage: string.Empty);
    }

    private static async Task<AccessImpactResultDto?> ApplyAgileRemovalAsync(SataxisDbContext db,
        AccessImpactService service, long assignmentId, string reason)
    {
        if (!await db.Connectors.AnyAsync(x => x.Code == "AGILE-FIXTURE"))
            await PrepareResolvableAssignmentCatalogAsync(db);
        var request = new AccessImpactRequest(Execute: true, DryRun: false, Reason: reason);
        var prepared = await service.RemovePersonAgileRoleAssignmentByInternalIdAsync(assignmentId, request);
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == prepared!.ModelChangeTask!.Id);
        Assert.False((await db.PersonAgileRoleAssignments.IgnoreQueryFilters().SingleAsync(x => x.Id == assignmentId)).IsDeleted);
        task.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        var applied = await service.RemovePersonAgileRoleAssignmentByInternalIdAsync(assignmentId,
            request with { InternalOriginExecutionQueueItemId = task.Id });
        Assert.Equal(ExecutionQueueStatuses.Completed, (await new ExecutionQueueService(db).CompleteByInternalIdAsync(task.Id, new(true)))!.Status);
        return applied;
    }

    private static async Task PrepareResolvableAssignmentCatalogAsync(SataxisDbContext db)
    {
        // Este fixture acredita lógica, no FK ni atomicidad. Sus destinos deben ser resolubles igualmente.
        var platform = new TechnicalPlatform { Code = "AGILE-FIXTURE", Name = "Plataforma del fixture" };
        var application = new BusinessApplication { Code = "AGILE-FIXTURE", Name = "Aplicación del fixture" };
        db.AddRange(platform, application);
        await db.SaveChangesAsync();
        var connection = new TechnicalConnection
        { Code = "AGILE-FIXTURE", Name = "Conexión del fixture", TechnicalPlatformId = platform.Id };
        db.Add(connection);
        await db.SaveChangesAsync();
        var connector = new Connector
        { Code = "AGILE-FIXTURE", Name = "Conector del fixture", TechnicalConnectionId = connection.Id };
        db.Add(connector);
        await db.SaveChangesAsync();
        var role = await db.TechnicalRoles.SingleOrDefaultAsync(x => x.Id == 5101);
        if (role is null)
        {
            role = new TechnicalRole { Id = 5101, Code = "AGILE-FIXTURE", Name = "Rol técnico del fixture" };
            db.Add(role);
        }
        role.BusinessApplicationId = application.Id;
        role.ConnectorId = connector.Id;
        role.MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement;
        role.DefaultTargetScope = TechnicalRoleOperationTargetScopes.RoleOnly;
        var permission = await db.TechnicalPermissions.SingleOrDefaultAsync(x => x.Id == 6101);
        if (permission is null)
        {
            permission = new TechnicalPermission { Id = 6101, Code = "AGILE-FIXTURE", Name = "Permiso técnico del fixture" };
            db.Add(permission);
        }
        permission.BusinessApplicationId = application.Id;
        permission.ConnectorId = connector.Id;
        await db.SaveChangesAsync();
    }

    // Fixture de lógica: la concurrencia y el rollback se acreditan en AgilePartialUpdateSqlTests.
    private static async Task<long> PrepareConfigurationCommandAsync(SataxisDbContext db,
        AgileStructureRoleConfiguration configuration, string afterJson, string operation)
    {
        configuration.RowVersion = [0, 0, 0, 0, 0, 0, 0, 1];
        var author = Guid.NewGuid();
        var payload = JsonSerializer.Serialize(new { beforeJson = "{}", afterJson,
            reason = "Cambio de configuración de prueba",
            reasonContext = new OperationReasonContext("HumanCaptured", "Human", author, "Human", author, null, false) });
        var task = new ExecutionQueueItem { EntityType = nameof(AgileStructureRoleConfiguration), EntityId = configuration.Id,
            JobType = ExecutionQueueTypes.AgileStructureModelApplication, OperationType = operation,
            Status = ExecutionQueueStatuses.Running, PayloadJson = payload, ResultJson = "{}" };
        db.Add(task); await db.SaveChangesAsync();
        db.Add(new AccessChangeEntitySnapshot { ExecutionQueueItemId = task.Id, EntityType = task.EntityType,
            EntityId = configuration.Id, BeforeJson = "{}", AfterJson = afterJson });
        await db.SaveChangesAsync();
        await GovernedCommandApplicationCheckpoint.CaptureAsync<AgileStructureRoleConfiguration>(
            db, task.Id, configuration.Id, CancellationToken.None);
        return task.Id;
    }

    private static async Task<SeededStructureRoleAggregate> SeedStructureRoleAggregateAsync(
        SataxisDbContext db,
        string structureType
    )
    {
        var role = new AgileRole
        {
            Code = "AGILE-RUNTIME-ROLE",
            Name = "Rol Agile de prueba",
            Status = "Activo"
        };
        var person = new Person
        {
            EmployeeNumber = "AGILE-RUNTIME-PERSON",
            FirstName = "Persona",
            LastName = "Agile",
            Email = "persona.agile@example.test",
            EmploymentStatus = "Active"
        };
        db.AddRange(role, person);
        await db.SaveChangesAsync();

        var structureId = await SeedStructureAsync(db, structureType);

        var configuration = new AgileStructureRoleConfiguration
        {
            StructureType = structureType,
            AgileRoleId = role.Id,
            Status = "Activo"
        };
        SetConfigurationStructure(configuration, structureType, structureId);
        db.AgileStructureRoleConfigurations.Add(configuration);
        await db.SaveChangesAsync();

        var assignment = new PersonAgileRoleAssignment
        {
            PersonId = person.Id,
            EmployeeNumber = person.EmployeeNumber,
            PersonDisplayName = person.FullName,
            AgileRoleId = role.Id,
            // Este fixture sólo valida lógica; la concurrencia se prueba con SQL Server.
            RowVersion = [0, 0, 0, 0, 0, 0, 0, 1],
            AgileRoleCode = role.Code,
            AgileRoleName = role.Name,
            StructureType = structureType,
            AssignmentMode = "Permanente",
            Status = "Activo",
            StartDate = new DateTime(2026, 1, 1)
        };
        SetAssignmentStructure(assignment, structureType, structureId);
        db.PersonAgileRoleAssignments.Add(assignment);
        db.AgileStructureRoleTechnicalRoles.Add(new AgileStructureRoleTechnicalRole
        {
            AgileStructureRoleConfigurationId = configuration.Id,
            TechnicalRoleId = 5101
        });
        db.AgileStructureRoleTechnicalPermissions.Add(new AgileStructureRoleTechnicalPermission
        {
            AgileStructureRoleConfigurationId = configuration.Id,
            TechnicalPermissionId = 6101
        });
        await db.SaveChangesAsync();

        return new SeededStructureRoleAggregate(role, configuration, assignment, structureId);
    }

    private static async Task<long> SeedStructureAsync(
        SataxisDbContext db,
        string structureType
    )
    {
        switch (structureType)
        {
            case "Tribe":
            {
                var tribe = new AgileTribe { Code = "TRIBE-RUNTIME", Name = "Tribe de prueba", Status = "Activo" };
                db.AgileTribes.Add(tribe);
                await db.SaveChangesAsync();
                return tribe.Id;
            }
            case "Squad":
            {
                var tribe = new AgileTribe { Code = "TRIBE-PARENT", Name = "Tribe padre", Status = "Activo" };
                db.AgileTribes.Add(tribe);
                await db.SaveChangesAsync();
                var squad = new AgileSquad
                {
                    Code = "SQUAD-RUNTIME",
                    Name = "Squad de prueba",
                    TribeId = tribe.Id,
                    TribeCode = tribe.Code,
                    TribeName = tribe.Name,
                    Status = "Activo"
                };
                db.AgileSquads.Add(squad);
                await db.SaveChangesAsync();
                return squad.Id;
            }
            case "Chapter":
            {
                var chapter = new AgileChapter { Code = "CHAPTER-RUNTIME", Name = "Chapter de prueba", Status = "Activo" };
                db.AgileChapters.Add(chapter);
                await db.SaveChangesAsync();
                return chapter.Id;
            }
            default:
            {
                var guild = new AgileGuild { Code = "GUILD-RUNTIME", Name = "Guild de prueba", Status = "Activo" };
                db.AgileGuilds.Add(guild);
                await db.SaveChangesAsync();
                return guild.Id;
            }
        }
    }

    private static void SetConfigurationStructure(
        AgileStructureRoleConfiguration configuration,
        string structureType,
        long structureId
    )
    {
        switch (structureType)
        {
            case "Tribe": configuration.TribeId = structureId; break;
            case "Squad": configuration.SquadId = structureId; break;
            case "Chapter": configuration.ChapterId = structureId; break;
            default: configuration.GuildId = structureId; break;
        }
    }

    private static void SetAssignmentStructure(
        PersonAgileRoleAssignment assignment,
        string structureType,
        long structureId
    )
    {
        switch (structureType)
        {
            case "Tribe": assignment.TribeId = structureId; break;
            case "Squad": assignment.SquadId = structureId; break;
            case "Chapter": assignment.ChapterId = structureId; break;
            default: assignment.GuildId = structureId; break;
        }
    }

    private static Task<bool> IsStructureDeletedAsync(
        SataxisDbContext db,
        string structureType,
        long structureId
    )
    {
        return structureType switch
        {
            "Tribe" => db.AgileTribes.IgnoreQueryFilters().Where(x => x.Id == structureId).Select(x => x.IsDeleted).SingleAsync(),
            "Squad" => db.AgileSquads.IgnoreQueryFilters().Where(x => x.Id == structureId).Select(x => x.IsDeleted).SingleAsync(),
            "Chapter" => db.AgileChapters.IgnoreQueryFilters().Where(x => x.Id == structureId).Select(x => x.IsDeleted).SingleAsync(),
            _ => db.AgileGuilds.IgnoreQueryFilters().Where(x => x.Id == structureId).Select(x => x.IsDeleted).SingleAsync()
        };
    }

    private static Task<string> StructureStatusAsync(
        SataxisDbContext db,
        string structureType,
        long structureId
    )
    {
        return structureType switch
        {
            "Tribe" => db.AgileTribes.IgnoreQueryFilters().Where(x => x.Id == structureId).Select(x => x.Status).SingleAsync(),
            "Squad" => db.AgileSquads.IgnoreQueryFilters().Where(x => x.Id == structureId).Select(x => x.Status).SingleAsync(),
            "Chapter" => db.AgileChapters.IgnoreQueryFilters().Where(x => x.Id == structureId).Select(x => x.Status).SingleAsync(),
            _ => db.AgileGuilds.IgnoreQueryFilters().Where(x => x.Id == structureId).Select(x => x.Status).SingleAsync()
        };
    }

    private static void SetStructureId(
        AgileStructureRoleConfiguration configuration,
        long structureId
    )
    {
        typeof(AgileStructureRoleConfiguration)
            .GetProperty(nameof(AgileStructureRoleConfiguration.StructureId), BindingFlags.Instance | BindingFlags.Public)!
            .SetValue(configuration, structureId);
    }

    private sealed record SeededStructureRoleAggregate(
        AgileRole Role,
        AgileStructureRoleConfiguration Configuration,
        PersonAgileRoleAssignment Assignment,
        long StructureId
    );

    private sealed class NoOpAuditWriter : IAuditWriter
    {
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
            return Task.CompletedTask;
        }
    }

    private sealed class CapturingAuditWriter : IAuditWriter
    {
        public List<CapturedAuditEntry> Entries { get; } = new();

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
            Entries.Add(new CapturedAuditEntry(action, targetEntityType, targetEntityPublicId, result));
            return Task.CompletedTask;
        }
    }

    private sealed record CapturedAuditEntry(
        string Action,
        string TargetEntityType,
        Guid? TargetEntityPublicId,
        string Result
    );

    private sealed class NoOpRecipientAccessService : IApplicationConnectorAccountRecipientAccessService
    {
        public Task<int> CompleteUnlinkedPlatformSynchronizationByInternalIdAsync(long internalSynchronizationTaskId,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task CompleteRetirementByInternalIdAsync(long internalRemediationTaskId, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
        public int SynchronizationCalls { get; private set; }
        public long? LastInternalOriginExecutionQueueItemId { get; private set; }
        public PolicyAccessReconciliationScope? LastReconciliationScope { get; private set; }

        public Task<UseCaseResponse> GetAsync(
            Guid personId,
            CancellationToken cancellationToken = default
        )
        {
            throw new NotSupportedException();
        }

        public Task<UseCaseResponse> CreateAccountsByConnectorAsync(
            Guid personId,
            CreatePersonAccountsByConnectorRequest request,
            CancellationToken cancellationToken = default
        )
        {
            throw new NotSupportedException();
        }

        public Task<UseCaseResponse> UpdateAccountAsync(
            Guid personId,
            Guid accountId,
            PutAccountRequest request,
            CancellationToken cancellationToken = default
        )
        {
            throw new NotSupportedException();
        }

        public Task<UseCaseResponse> PatchAccountAsync(Guid personId, Guid accountId, System.Text.Json.JsonElement payload, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<UseCaseResponse> AddConnectorAsync(
            Guid personId,
            Guid accountId,
            AddPersonAccountConnectorRequest request,
            CancellationToken cancellationToken = default
        )
        {
            throw new NotSupportedException();
        }

        public Task<UseCaseResponse> ResolveRecipientAccountDeviationAsync(
            Guid deviationId,
            ResolveRecipientAccountDeviationRequest request,
            CancellationToken cancellationToken = default
        )
        {
            throw new NotSupportedException();
        }

        public Task<UseCaseResponse> GetDeferredLogicalAccountRequirementAsync(
            Guid deviationId,
            CancellationToken cancellationToken = default
        ) => throw new NotSupportedException();

        public Task<UseCaseResponse> ResolveDeferredLogicalAccountRequirementAsync(
            Guid deviationId,
            ResolveDeferredLogicalAccountRequirementRequest request,
            CancellationToken cancellationToken = default
        ) => throw new NotSupportedException();

        public Task<UseCaseResponse> UnlinkAsync(
            Guid personId,
            Guid accountId,
            Guid businessApplicationId,
            Guid connectorId,
            SynchronizeApplicationConnectorAccountRecipientAccessRequest request,
            CancellationToken cancellationToken = default
        )
        {
            throw new NotSupportedException();
        }

        public Task<UseCaseResponse> SynchronizeAsync(
            Guid personId,
            Guid accountId,
            Guid businessApplicationId,
            Guid connectorId,
            SynchronizeApplicationConnectorAccountRecipientAccessRequest request,
            CancellationToken cancellationToken = default
        )
        {
            throw new NotSupportedException();
        }

        public Task<UseCaseResponse> ActivateAccountAsync(
            Guid personId,
            Guid accountId,
            ChangePersonAccountStatusRequest request,
            CancellationToken cancellationToken = default
        )
        {
            throw new NotSupportedException();
        }

        public Task<UseCaseResponse> DeactivateAccountAsync(
            Guid personId,
            Guid accountId,
            ChangePersonAccountStatusRequest request,
            CancellationToken cancellationToken = default
        )
        {
            throw new NotSupportedException();
        }

        public Task<UseCaseResponse> DeleteAccountAsync(
            Guid personId,
            Guid accountId,
            ChangePersonAccountStatusRequest request,
            CancellationToken cancellationToken = default
        )
        {
            throw new NotSupportedException();
        }

        public Task<UseCaseResponse> ApplyDeleteAccountByInternalIdAsync(
            long internalAccountId,
            long internalExecutionQueueItemId,
            CancellationToken cancellationToken = default
        )
        {
            throw new NotSupportedException();
        }

        public Task<PolicyAccessReconciliationScope> MaterializePolicyReconciliationScopeAsync(
            PolicyAccessReconciliationScope scope, CancellationToken cancellationToken = default) =>
            Task.FromResult(scope);

        public Task<int> SynchronizePolicyAccountsByInternalIdAsync(
            long internalPersonId,
            string reason,
            CancellationToken cancellationToken = default,
            IReadOnlyCollection<Guid>? removedTechnicalPermissionIds = null,
            long? internalOriginExecutionQueueItemId = null,
            IReadOnlyCollection<Guid>? affectedTechnicalPermissionIds = null,
            PolicyAccessReconciliationScope? reconciliationScope = null
        )
        {
            SynchronizationCalls++;
            LastInternalOriginExecutionQueueItemId = internalOriginExecutionQueueItemId;
            LastReconciliationScope = reconciliationScope;
            return Task.FromResult(0);
        }

        public async Task<PolicyAccessReconciliationResult> ReconcilePolicyAccountsByInternalIdAsync(
            long internalPersonId, string reason, CancellationToken cancellationToken = default,
            IReadOnlyCollection<Guid>? removedTechnicalPermissionIds = null,
            long? internalOriginExecutionQueueItemId = null,
            IReadOnlyCollection<Guid>? affectedTechnicalPermissionIds = null,
            PolicyAccessReconciliationScope? reconciliationScope = null, bool synchronizePhysicalState = false,
            AccountAccessSynchronizationSelection? synchronizationSelection = null, OperationReasonContext? operationReasonContext = null)
        {
            var generated = await SynchronizePolicyAccountsByInternalIdAsync(internalPersonId, reason,
                cancellationToken, removedTechnicalPermissionIds, internalOriginExecutionQueueItemId,
                affectedTechnicalPermissionIds, reconciliationScope);
            return new(Guid.Empty, "Persona de prueba", "NoNewTasks", "Evaluación simulada en fixture", 0,
                generated, 0, 0, "NotChecked", [], [], []);
        }

        public Task<ApplicationConnectorAccountRecipientPlatformSynchronizationResult?> CompletePlatformSynchronizationByInternalIdsAsync(
            long internalPersonId,
            long internalApplicationConnectorAccountRecipientId,
            string reason,
            int queriedRoleCount,
            int presentRoleCount,
            int absentRoleCount,
            int queriedPermissionCount,
            int presentPermissionCount,
            int absentPermissionCount,
            CancellationToken cancellationToken = default,
            PolicyAccessReconciliationScope? reconciliationScope = null,
            long? internalOriginExecutionQueueItemId = null,
            OperationReasonContext? operationReasonContext = null
        )
        {
            throw new NotSupportedException();
        }
    }

    private sealed class FailOnceRecipientAccessService : IApplicationConnectorAccountRecipientAccessService
    {
        public Task<int> CompleteUnlinkedPlatformSynchronizationByInternalIdAsync(long internalSynchronizationTaskId,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task CompleteRetirementByInternalIdAsync(long internalRemediationTaskId, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
        private readonly NoOpRecipientAccessService _fallback = new();
        private bool _mustFail = true;

        public int SynchronizationCalls { get; private set; }

        public Task<UseCaseResponse> GetAsync(
            Guid personId,
            CancellationToken cancellationToken = default
        )
        {
            return _fallback.GetAsync(personId, cancellationToken);
        }

        public Task<UseCaseResponse> CreateAccountsByConnectorAsync(
            Guid personId,
            CreatePersonAccountsByConnectorRequest request,
            CancellationToken cancellationToken = default
        )
        {
            return _fallback.CreateAccountsByConnectorAsync(personId, request, cancellationToken);
        }

        public Task<UseCaseResponse> UpdateAccountAsync(
            Guid personId,
            Guid accountId,
            PutAccountRequest request,
            CancellationToken cancellationToken = default
        )
        {
            return _fallback.UpdateAccountAsync(personId, accountId, request, cancellationToken);
        }

        public Task<UseCaseResponse> PatchAccountAsync(Guid personId, Guid accountId, System.Text.Json.JsonElement payload, CancellationToken cancellationToken = default)
            => _fallback.PatchAccountAsync(personId, accountId, payload, cancellationToken);

        public Task<UseCaseResponse> AddConnectorAsync(
            Guid personId,
            Guid accountId,
            AddPersonAccountConnectorRequest request,
            CancellationToken cancellationToken = default
        )
        {
            return _fallback.AddConnectorAsync(personId, accountId, request, cancellationToken);
        }

        public Task<UseCaseResponse> ResolveRecipientAccountDeviationAsync(
            Guid deviationId,
            ResolveRecipientAccountDeviationRequest request,
            CancellationToken cancellationToken = default
        )
        {
            return _fallback.ResolveRecipientAccountDeviationAsync(deviationId, request, cancellationToken);
        }

        public Task<UseCaseResponse> GetDeferredLogicalAccountRequirementAsync(
            Guid deviationId,
            CancellationToken cancellationToken = default
        ) => _fallback.GetDeferredLogicalAccountRequirementAsync(deviationId, cancellationToken);

        public Task<UseCaseResponse> ResolveDeferredLogicalAccountRequirementAsync(
            Guid deviationId,
            ResolveDeferredLogicalAccountRequirementRequest request,
            CancellationToken cancellationToken = default
        ) => _fallback.ResolveDeferredLogicalAccountRequirementAsync(deviationId, request, cancellationToken);

        public Task<UseCaseResponse> UnlinkAsync(
            Guid personId,
            Guid accountId,
            Guid businessApplicationId,
            Guid connectorId,
            SynchronizeApplicationConnectorAccountRecipientAccessRequest request,
            CancellationToken cancellationToken = default
        )
        {
            return _fallback.UnlinkAsync(personId, accountId, businessApplicationId, connectorId, request, cancellationToken);
        }

        public Task<UseCaseResponse> SynchronizeAsync(
            Guid personId,
            Guid accountId,
            Guid businessApplicationId,
            Guid connectorId,
            SynchronizeApplicationConnectorAccountRecipientAccessRequest request,
            CancellationToken cancellationToken = default
        )
        {
            return _fallback.SynchronizeAsync(personId, accountId, businessApplicationId, connectorId, request, cancellationToken);
        }

        public Task<UseCaseResponse> ActivateAccountAsync(
            Guid personId,
            Guid accountId,
            ChangePersonAccountStatusRequest request,
            CancellationToken cancellationToken = default
        )
        {
            return _fallback.ActivateAccountAsync(personId, accountId, request, cancellationToken);
        }

        public Task<UseCaseResponse> DeactivateAccountAsync(
            Guid personId,
            Guid accountId,
            ChangePersonAccountStatusRequest request,
            CancellationToken cancellationToken = default
        )
        {
            return _fallback.DeactivateAccountAsync(personId, accountId, request, cancellationToken);
        }

        public Task<UseCaseResponse> DeleteAccountAsync(
            Guid personId,
            Guid accountId,
            ChangePersonAccountStatusRequest request,
            CancellationToken cancellationToken = default
        )
        {
            return _fallback.DeleteAccountAsync(personId, accountId, request, cancellationToken);
        }

        public Task<UseCaseResponse> ApplyDeleteAccountByInternalIdAsync(
            long internalAccountId,
            long internalExecutionQueueItemId,
            CancellationToken cancellationToken = default
        )
        {
            return _fallback.ApplyDeleteAccountByInternalIdAsync(internalAccountId, internalExecutionQueueItemId, cancellationToken);
        }

        public Task<PolicyAccessReconciliationScope> MaterializePolicyReconciliationScopeAsync(
            PolicyAccessReconciliationScope scope, CancellationToken cancellationToken = default) =>
            Task.FromResult(scope);

        public Task<int> SynchronizePolicyAccountsByInternalIdAsync(
            long internalPersonId,
            string reason,
            CancellationToken cancellationToken = default,
            IReadOnlyCollection<Guid>? removedTechnicalPermissionIds = null,
            long? internalOriginExecutionQueueItemId = null,
            IReadOnlyCollection<Guid>? affectedTechnicalPermissionIds = null,
            PolicyAccessReconciliationScope? reconciliationScope = null
        )
        {
            SynchronizationCalls++;
            if (_mustFail)
            {
                _mustFail = false;
                throw new InvalidOperationException("Falla técnica simulada al sincronizar accesos.");
            }

            return Task.FromResult(1);
        }

        public async Task<PolicyAccessReconciliationResult> ReconcilePolicyAccountsByInternalIdAsync(
            long internalPersonId, string reason, CancellationToken cancellationToken = default,
            IReadOnlyCollection<Guid>? removedTechnicalPermissionIds = null,
            long? internalOriginExecutionQueueItemId = null,
            IReadOnlyCollection<Guid>? affectedTechnicalPermissionIds = null,
            PolicyAccessReconciliationScope? reconciliationScope = null, bool synchronizePhysicalState = false,
            AccountAccessSynchronizationSelection? synchronizationSelection = null, OperationReasonContext? operationReasonContext = null)
        {
            var generated = await SynchronizePolicyAccountsByInternalIdAsync(internalPersonId, reason,
                cancellationToken, removedTechnicalPermissionIds, internalOriginExecutionQueueItemId,
                affectedTechnicalPermissionIds, reconciliationScope);
            return new(Guid.Empty, "Persona de prueba", "NoNewTasks", "Evaluación simulada en fixture", 0,
                generated, 0, 0, "NotChecked", [], [], []);
        }

        public Task<ApplicationConnectorAccountRecipientPlatformSynchronizationResult?> CompletePlatformSynchronizationByInternalIdsAsync(
            long internalPersonId,
            long internalApplicationConnectorAccountRecipientId,
            string reason,
            int queriedRoleCount,
            int presentRoleCount,
            int absentRoleCount,
            int queriedPermissionCount,
            int presentPermissionCount,
            int absentPermissionCount,
            CancellationToken cancellationToken = default,
            PolicyAccessReconciliationScope? reconciliationScope = null,
            long? internalOriginExecutionQueueItemId = null,
            OperationReasonContext? operationReasonContext = null
        )
        {
            return _fallback.CompletePlatformSynchronizationByInternalIdsAsync(
                internalPersonId,
                internalApplicationConnectorAccountRecipientId,
                reason,
                queriedRoleCount,
                presentRoleCount,
                absentRoleCount,
                queriedPermissionCount,
                presentPermissionCount,
                absentPermissionCount,
                cancellationToken,
                reconciliationScope,
                internalOriginExecutionQueueItemId,
                operationReasonContext);
        }
    }

    private sealed class TestCurrentSysUserService : ICurrentSysUserService
    {
        public Guid? SysUserPublicId => null;
        public string Username => "prueba-ciclo-vida-agile";
        public IReadOnlyList<string> Roles => Array.Empty<string>();
        public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba automatizada";
        public string CorrelationId => "agile-lifecycle-test";
        public string RequestPath => "/tests/agile-lifecycle";
        public string HttpMethod => "DELETE";
    }

    private sealed class TestQueueRuntime : IExecutionQueueJobRuntime
    {
        public CancellationToken Token => CancellationToken.None;

        public Task UpdateProgressAsync(
            int? percent,
            long? current,
            long? total,
            string message,
            CancellationToken cancellationToken,
            string? checkpointToken = null
        )
        {
            return Task.CompletedTask;
        }

        public Task EnsureCanContinueAsync(CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }
    }
}
