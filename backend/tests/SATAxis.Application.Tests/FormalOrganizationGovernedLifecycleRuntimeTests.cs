using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class FormalOrganizationGovernedLifecycleRuntimeTests
{
    [Fact]
    public void PersonForeignKeysKeepExactNoActionCardinalityAndIndexes()
    {
        using var db = CreateDatabase();
        var incomingForeignKeys = db.Model.GetEntityTypes()
            .SelectMany(entityType => entityType.GetForeignKeys())
            .Where(foreignKey => foreignKey.PrincipalEntityType.ClrType == typeof(Person))
            .Select(foreignKey => $"{foreignKey.DeclaringEntityType.ClrType.Name}.{string.Join("+", foreignKey.Properties.Select(property => property.Name))}|{foreignKey.DeleteBehavior}|required:{foreignKey.IsRequired}|unique:{foreignKey.IsUnique}")
            .OrderBy(value => value, StringComparer.Ordinal)
            .ToArray();
        var expectedIncomingForeignKeys = new[]
        {
            "AccessDeviation.PersonId|NoAction|required:False|unique:False",
            "AccessReconciliationResult.PersonId|NoAction|required:False|unique:False",
            "AccessRemediationTask.PersonId|NoAction|required:False|unique:False",
            "Account.PersonId|NoAction|required:False|unique:False",
            "AccountDiscoveryObservation.PersonId|NoAction|required:False|unique:False",
            "AccountOwnershipResolution.PersonId|NoAction|required:True|unique:False",
            "AgileChapter.ChapterLeadPersonId|NoAction|required:False|unique:False",
            "AgileGuild.CommunityLeadPersonId|NoAction|required:False|unique:False",
            "AgileSquad.FunctionalOwnerPersonId|NoAction|required:False|unique:False",
            "AgileSquad.ProductOwnerPersonId|NoAction|required:False|unique:False",
            "AgileSquad.TechnicalLeadPersonId|NoAction|required:False|unique:False",
            "AgileTribe.TribeOwnerPersonId|NoAction|required:False|unique:False",
            "ApplicationConnectorAccountRecipient.PersonId|NoAction|required:True|unique:False",
            "BusinessApplication.FunctionalOwnerPersonId|NoAction|required:False|unique:False",
            "BusinessApplication.TechnicalOwnerPersonId|NoAction|required:False|unique:False",
            "CertificationCampaign.OwnerPersonId|NoAction|required:False|unique:False",
            "CertificationItem.PersonId|NoAction|required:False|unique:False",
            "Connector.TechnicalOwnerPersonId|NoAction|required:False|unique:False",
            "DetectedAccount.PersonId|NoAction|required:False|unique:False",
            "DetectedIdentity.PersonId|NoAction|required:False|unique:False",
            "DetectedTechnicalAccess.PersonId|NoAction|required:False|unique:False",
            "Notification.RecipientPersonId|NoAction|required:False|unique:False",
            "OrganizationUnit.ResponsiblePersonId|NoAction|required:False|unique:False",
            "PersonAccessExclusion.PersonId|NoAction|required:True|unique:False",
            "PersonAdditionalLaborRoleAssignment.PersonId|NoAction|required:True|unique:False",
            "PersonAgileRoleAssignment.PersonId|NoAction|required:True|unique:False",
            "PersonOrganizationalAssignment.PersonId|NoAction|required:True|unique:False",
            "PersonOrganizationalMovement.PersonId|NoAction|required:True|unique:False",
            "PlatformAccessChangeEvidence.PersonId|NoAction|required:False|unique:False",
            "Position.ResponsiblePersonId|NoAction|required:False|unique:False",
            "SecurityMatrix.OwnerPersonId|NoAction|required:False|unique:False",
            "SecurityMatrixRow.PersonId|NoAction|required:False|unique:False",
            "SoDViolation.PersonId|NoAction|required:False|unique:False",
            "SysUser.PersonId|NoAction|required:False|unique:False",
            "TechnicalPlatform.FunctionalOwnerPersonId|NoAction|required:False|unique:False",
            "TechnicalPlatform.SecurityOwnerPersonId|NoAction|required:False|unique:False",
            "TechnicalPlatform.TechnicalOwnerPersonId|NoAction|required:False|unique:False"
        };
        Assert.Equal(expectedIncomingForeignKeys, incomingForeignKeys);

        var personEntityType = db.Model.FindEntityType(typeof(Person))!;
        var outgoingForeignKeys = personEntityType.GetForeignKeys()
            .Select(foreignKey => $"{string.Join("+", foreignKey.Properties.Select(property => property.Name))}|{foreignKey.PrincipalEntityType.ClrType.Name}|{foreignKey.DeleteBehavior}|required:{foreignKey.IsRequired}")
            .OrderBy(value => value, StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(new[]
        {
            "CompanyId|Company|NoAction|required:False",
            "CostCenterId|CostCenter|NoAction|required:False",
            "CreatedBySysUserId|SysUser|NoAction|required:False",
            "DeletedBySysUserId|SysUser|NoAction|required:False",
            "UpdatedBySysUserId|SysUser|NoAction|required:False"
        }, outgoingForeignKeys);

        var incomingModels = db.Model.GetEntityTypes()
            .SelectMany(entityType => entityType.GetForeignKeys())
            .Where(foreignKey => foreignKey.PrincipalEntityType.ClrType == typeof(Person));
        Assert.All(incomingModels, foreignKey => Assert.Contains(
            foreignKey.DeclaringEntityType.GetIndexes(),
            index => index.Properties.Take(foreignKey.Properties.Count).SequenceEqual(foreignKey.Properties)));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task GovernedDeletesCreateTasksAndKeepCatalogsVisibleAndEffectiveUntilWorker()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (type, costCenter, unit, position, laborRole, positionLaborRole) = await SeedCatalogsAsync(db);
        var person = await SeedPersonAsync(db);
        var tasks = new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService());
        var boundary = new RelationshipPublicBoundaryService(db);
        var service = new FormalOrganizationLifecycleService(db, new NoOpAuditWriter(), boundary, tasks);
        var realtime = new ExecutionQueueService(db);
        var initialRealtime = await realtime.RealtimeChangesAsync(null);

        var typeResponse = await service.DeleteOrganizationUnitTypeAsync(type.PublicId, operationReason: "Baja solicitada");
        var costCenterResponse = await service.DeleteCostCenterAsync(costCenter.PublicId, operationReason: "Baja solicitada");
        var tree = new OrganizationTreeApplicationService(db,
            new OrganizationTreeAdministrationService(db, service, tasks, new NoOpAuditWriter()));
        var unitResponse = await tree.DeleteNodeAsync("area", unit.PublicId, operationReason: "Baja solicitada");
        var positionResponse = await service.DeletePositionAsync(position.PublicId, operationReason: "Baja solicitada");
        var laborRoleResponse = await service.DeleteLaborRoleAsync(laborRole.PublicId);
        var personResponse = await service.DeletePersonAsync(person.PublicId);
        db.ChangeTracker.Clear();

        Assert.Equal(UseCaseHttpStatus.Created, typeResponse.Status);
        Assert.Equal(UseCaseHttpStatus.Created, costCenterResponse.Status);
        Assert.Equal(UseCaseHttpStatus.Created, unitResponse.Status);
        Assert.Equal(UseCaseHttpStatus.Created, positionResponse.Status);
        Assert.Equal(UseCaseHttpStatus.Created, laborRoleResponse.Status);
        Assert.Equal(UseCaseHttpStatus.Created, personResponse.Status);
        Assert.False((await db.OrganizationUnitTypes.IgnoreQueryFilters().SingleAsync(x => x.Id == type.Id)).IsDeleted);
        Assert.False((await db.CostCenters.IgnoreQueryFilters().SingleAsync(x => x.Id == costCenter.Id)).IsDeleted);
        Assert.False((await db.OrganizationUnits.IgnoreQueryFilters().SingleAsync(x => x.Id == unit.Id)).IsDeleted);
        Assert.False((await db.Positions.IgnoreQueryFilters().SingleAsync(x => x.Id == position.Id)).IsDeleted);
        Assert.False((await db.LaborRoles.IgnoreQueryFilters().SingleAsync(x => x.Id == laborRole.Id)).IsDeleted);
        Assert.False((await db.Persons.IgnoreQueryFilters().SingleAsync(x => x.Id == person.Id)).IsDeleted);
        Assert.False((await db.PositionLaborRoles.IgnoreQueryFilters().SingleAsync(x => x.Id == positionLaborRole.Id)).IsDeleted);

        var queued = await db.ExecutionQueueItems.IgnoreQueryFilters().OrderBy(x => x.Id).ToListAsync();
        Assert.Equal(6, queued.Count);
        Assert.All(queued, task =>
        {
            Assert.Equal(ExecutionQueueTypes.FormalOrganizationLifecycle, task.JobType);
            Assert.Equal(ExecutionOperationTypes.Delete, task.OperationType);
            Assert.Equal(ExecutionQueueStatuses.Paused, task.Status);
        });
        Assert.Contains(queued, task => task.EntityType == ModelActionExecutionPolicies.OrganizationUnitTypeEntityType && task.EntityId == type.Id);
        Assert.Contains(queued, task => task.EntityType == ModelActionExecutionPolicies.CostCenterEntityType && task.EntityId == costCenter.Id);
        Assert.Contains(queued, task => task.EntityType == ModelActionExecutionPolicies.OrganizationUnitEntityType && task.EntityId == unit.Id);
        Assert.Contains(queued, task => task.EntityType == ModelActionExecutionPolicies.PositionEntityType && task.EntityId == position.Id);
        Assert.Contains(queued, task => task.EntityType == ModelActionExecutionPolicies.LaborRoleEntityType && task.EntityId == laborRole.Id);
        Assert.Contains(queued, task => task.EntityType == ModelActionExecutionPolicies.PersonEntityType && task.EntityId == person.Id);

        var realtimeChanges = await realtime.RealtimeChangesAsync(initialRealtime.Cursor);
        Assert.False(realtimeChanges.HasMore);
        Assert.Equal(
            queued.Select(task => task.PublicId).OrderBy(id => id),
            realtimeChanges.Items.Select(task => task.PublicId).OrderBy(id => id));
        Assert.Equal(queued.Count, realtimeChanges.Logs.Count);
        Assert.All(realtimeChanges.Logs, log => Assert.Equal("Information", log.Level));

        var snapshots = await db.AccessChangeEntitySnapshots.IgnoreQueryFilters().OrderBy(x => x.Id).ToListAsync();
        Assert.Equal(6, snapshots.Count);
        Assert.All(snapshots, snapshot =>
        {
            using var before = JsonDocument.Parse(snapshot.BeforeJson);
            using var after = JsonDocument.Parse(snapshot.AfterJson);
            Assert.False(before.RootElement.GetProperty("IsDeleted").GetBoolean());
            Assert.True(after.RootElement.GetProperty("IsDeleted").GetBoolean());
        });
        var positionSnapshot = Assert.Single(snapshots, x => x.EntityType == ModelActionExecutionPolicies.PositionEntityType);
        using (var before = JsonDocument.Parse(positionSnapshot.BeforeJson))
        using (var after = JsonDocument.Parse(positionSnapshot.AfterJson))
        {
            Assert.False(before.RootElement.GetProperty("LaborRoles")[0].GetProperty("IsDeleted").GetBoolean());
            Assert.True(after.RootElement.GetProperty("LaborRoles")[0].GetProperty("IsDeleted").GetBoolean());
        }

        var storedType = await db.OrganizationUnitTypes.IgnoreQueryFilters().SingleAsync(x => x.Id == type.Id);
        var storedCostCenter = await db.CostCenters.IgnoreQueryFilters().SingleAsync(x => x.Id == costCenter.Id);
        var publicType = await boundary.ToResponseAsync(storedType);
        var publicCostCenter = await boundary.ToResponseAsync(storedCostCenter);
        var storedPosition = await db.Positions.IgnoreQueryFilters().SingleAsync(x => x.Id == position.Id);
        var publicPosition = await boundary.ToResponseAsync(storedPosition);
        var storedLaborRole = await db.LaborRoles.IgnoreQueryFilters().SingleAsync(x => x.Id == laborRole.Id);
        var publicLaborRole = await boundary.ToResponseAsync(storedLaborRole);
        var personBoundary = new PersonPublicBoundaryService(db);
        var storedPerson = await db.Persons.IgnoreQueryFilters().SingleAsync(x => x.Id == person.Id);
        var publicPerson = await personBoundary.ToResponseAsync(storedPerson);
        Assert.True(publicType.DeletionPending);
        Assert.NotNull(publicType.DeletionTaskId);
        var typeOperation = Assert.Single(publicType.GovernedOperations);
        Assert.Equal(publicType.DeletionTaskId, typeOperation.TaskId);
        Assert.Equal(ExecutionOperationTypes.Delete, typeOperation.OperationType);
        Assert.True(typeOperation.IsPending);
        Assert.True(publicCostCenter.DeletionPending);
        Assert.NotNull(publicCostCenter.DeletionTaskId);
        var costCenterOperation = Assert.Single(publicCostCenter.GovernedOperations);
        Assert.Equal(publicCostCenter.DeletionTaskId, costCenterOperation.TaskId);
        Assert.Equal(ExecutionOperationTypes.Delete, costCenterOperation.OperationType);
        Assert.True(costCenterOperation.IsPending);
        Assert.True(publicPosition.DeletionPending);
        Assert.NotNull(publicPosition.DeletionTaskId);
        Assert.True(publicLaborRole.DeletionPending);
        Assert.NotNull(publicLaborRole.DeletionTaskId);
        Assert.True(publicPerson.DeletionPending);
        Assert.NotNull(publicPerson.DeletionTaskId);

        var blockedPersonUpdate = await tasks.UpdatePersonByInternalIdAsync(person.Id, new Person
        {
            EmployeeNumber = person.EmployeeNumber,
            FirstName = "Nombre modificado",
            LastName = person.LastName,
            Email = person.Email,
            DocumentNumber = storedPerson.DocumentNumber,
            EmploymentType = person.EmploymentType,
            EmploymentStatus = person.EmploymentStatus,
            HireDate = person.HireDate,
            TerminationDate = person.TerminationDate,
            Notes = person.Notes,
            CompanyId = storedPerson.CompanyId,
            CostCenterId = storedPerson.CostCenterId,
            RowVersion = storedPerson.RowVersion.ToArray()
        }, operationReason: "Comprobar el bloqueo de un perfil con eliminación pendiente");
        Assert.Equal(UseCaseHttpStatus.Conflict, blockedPersonUpdate.Status);

        var organizationTree = new OrganizationTreeAdministrationService(db, service, tasks);
        var table = await organizationTree.GetTableAsync(new(PageSize:100));
        var publicUnit = Assert.Single(table.Items,item => item.Id == unit.PublicId);
        Assert.True(publicUnit.DeletionPending);
        var unitTaskId = queued.Single(task => task.EntityType == ModelActionExecutionPolicies.OrganizationUnitEntityType).PublicId;
        Assert.Equal(unitTaskId,publicUnit.DeletionTaskId);
        var catalogOperation = Assert.Single(publicUnit.GovernedOperations);
        Assert.Equal(unitTaskId,catalogOperation.TaskId);
        Assert.True(catalogOperation.IsPending);

        var item = await organizationTree.GetItemAsync(unit.PublicId);
        Assert.NotNull(item);
        var itemOperation = Assert.Single(item.GovernedOperations);
        Assert.Equal(unitTaskId, itemOperation.TaskId);
        Assert.True(itemOperation.IsPending);

        var treeResult = await new OrganizationTreeApplicationService(db, organizationTree).TreeAsync();
        using var treeJson = JsonSerializer.SerializeToDocument(treeResult.Value);
        Assert.Contains(unitTaskId.ToString(), treeJson.RootElement.GetRawText(), StringComparison.OrdinalIgnoreCase);
        var unitTypePublicId = await db.OrganizationUnitTypes
            .Where(x => x.Id == unit.OrganizationUnitTypeId)
            .Select(x => x.PublicId)
            .SingleAsync();
        var blockedUpdate = await organizationTree.UpdateAsync(
            "unit",
            unit.PublicId,
            new OrganizationTreeNodeCommand(
                unit.Code,
                unit.Name,
                unit.Description,
                unit.Status,
                unitTypePublicId,
                null,
                await db.Companies.Where(x => x.Id == unit.CompanyId).Select(x => (Guid?)x.PublicId).SingleAsync(),
                null, (await db.OrganizationUnits.AsNoTracking().SingleAsync(x => x.Id == unit.Id)).RowVersion,
                OperationReason: "Comprobar el bloqueo de una Unidad con eliminación pendiente"));
        Assert.Equal(UseCaseHttpStatus.Conflict, blockedUpdate.Status);
    }

    [Fact]
    public async Task OrganizationUnitTypeDeleteQueuesAutomaticallyAndKeepsTheCatalogVisibleUntilWorker()
    {
        await using var db = CreateDatabase();
        db.SystemParameters.Add(new SystemParameter
        {
            Key = WorkerDispatchParameterKeys.AccessModelChange,
            Value = WorkerDispatchModes.AutomaticAfterApproval
        });
        await db.SaveChangesAsync();
        var (type, _, _, _, _, _) = await SeedCatalogsAsync(db);
        var boundary = new RelationshipPublicBoundaryService(db);
        var tasks = new AccessChangeTaskApplicationService(
            db,
            new TestCurrentSysUserService());
        var service = new FormalOrganizationLifecycleService(db, new NoOpAuditWriter(), boundary, tasks);

        var response = await service.DeleteOrganizationUnitTypeAsync(type.PublicId, operationReason: "Baja solicitada");
        db.ChangeTracker.Clear();

        Assert.Equal(UseCaseHttpStatus.Created, response.Status);
        var task = await db.ExecutionQueueItems.IgnoreQueryFilters().SingleAsync(x =>
            x.JobType == ExecutionQueueTypes.FormalOrganizationLifecycle
            && x.EntityType == ModelActionExecutionPolicies.OrganizationUnitTypeEntityType
            && x.EntityId == type.Id);
        Assert.Equal(ExecutionQueueStatuses.Queued, task.Status);
        using var result = JsonDocument.Parse(task.ResultJson);
        var dispatch = result.RootElement.GetProperty("workerDispatch")
            .Deserialize<WorkerDispatchDecisionDto>();
        Assert.NotNull(dispatch);
        Assert.Equal(WorkerDispatchModes.AutomaticAfterApproval, dispatch!.Mode);
        Assert.Equal(WorkerDispatchStatuses.Queued, dispatch.Status);

        var storedType = await db.OrganizationUnitTypes.IgnoreQueryFilters().SingleAsync(x => x.Id == type.Id);
        Assert.False(storedType.IsDeleted);
        var publicType = await boundary.ToResponseAsync(storedType);
        Assert.True(publicType.DeletionPending);
        Assert.Equal(task.PublicId, publicType.DeletionTaskId);
    }

    [Fact]
    public async Task BusinessProcessDeleteQueuesAutomaticallyAndKeepsTheCatalogVisibleUntilWorker()
    {
        await using var db = CreateDatabase();
        db.SystemParameters.Add(new SystemParameter
        {
            Key = WorkerDispatchParameterKeys.AccessModelChange,
            Value = WorkerDispatchModes.AutomaticAfterApproval
        });
        var businessProcess = new BusinessProcess
        {
            Code = "PROCESS-AUTO-DISPATCH",
            Name = "Proceso con despacho automático",
            Status = "Active"
        };
        db.BusinessProcesses.Add(businessProcess);
        await db.SaveChangesAsync();
        var tasks = new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService());
        var service = CreateService(db, tasks);

        var response = await service.DeleteBusinessProcessAsync(businessProcess.PublicId);
        db.ChangeTracker.Clear();

        Assert.Equal(UseCaseHttpStatus.Created, response.Status);
        var task = await db.ExecutionQueueItems.IgnoreQueryFilters().SingleAsync(x =>
            x.JobType == ExecutionQueueTypes.FormalOrganizationLifecycle
            && x.EntityType == ModelActionExecutionPolicies.BusinessProcessEntityType
            && x.EntityId == businessProcess.Id);
        Assert.Equal(ExecutionQueueStatuses.Queued, task.Status);
        using var result = JsonDocument.Parse(task.ResultJson);
        Assert.Equal(
            WorkerDispatchModes.AutomaticAfterApproval,
            result.RootElement.GetProperty("workerDispatch").GetProperty("mode").GetString());
        Assert.Equal(
            WorkerDispatchStatuses.Queued,
            result.RootElement.GetProperty("workerDispatch").GetProperty("status").GetString());
        Assert.False((await db.BusinessProcesses.IgnoreQueryFilters()
            .SingleAsync(x => x.Id == businessProcess.Id)).IsDeleted);
        var publicProcess = await new RelationshipPublicBoundaryService(db)
            .ToResponseAsync(await db.BusinessProcesses.IgnoreQueryFilters()
                .SingleAsync(x => x.Id == businessProcess.Id));
        Assert.True(publicProcess.DeletionPending);
        Assert.Equal(task.PublicId, publicProcess.DeletionTaskId);
        var operation = Assert.Single(publicProcess.GovernedOperations);
        Assert.Equal(task.PublicId, operation.TaskId);
        Assert.Equal(ExecutionOperationTypes.Delete, operation.OperationType);
        Assert.True(operation.IsPending);
    }

    [Fact]
    public async Task ImmediateDeletesApplyTheSameLogicalDeletionWithoutCreatingTasks()
    {
        await using var db = CreateDatabase();
        var (type, costCenter, unit, position, laborRole, positionLaborRole) = await SeedCatalogsAsync(db);
        var businessProcess = new BusinessProcess { Code = "PROC", Name = "Proceso", Status = "Active" };
        db.BusinessProcesses.Add(businessProcess);
        await db.SaveChangesAsync();
        var service = CreateService(db, new StubAccessChangeTaskService(ActionExecutionModes.Immediate));

        var typeResponse = await service.DeleteOrganizationUnitTypeAsync(type.PublicId, operationReason: "Baja solicitada");
        var costCenterResponse = await service.DeleteCostCenterAsync(costCenter.PublicId, operationReason: "Baja solicitada");
        var unitResponse = await service.DeleteOrganizationUnitAsync(unit.PublicId, operationReason: "Baja solicitada");
        var positionResponse = await service.DeletePositionAsync(position.PublicId, operationReason: "Baja solicitada");
        var laborRoleResponse = await service.DeleteLaborRoleAsync(laborRole.PublicId);
        var businessProcessResponse = await service.DeleteBusinessProcessAsync(businessProcess.PublicId);
        db.ChangeTracker.Clear();

        Assert.Equal(UseCaseHttpStatus.Ok, typeResponse.Status);
        Assert.Equal(UseCaseHttpStatus.Ok, costCenterResponse.Status);
        Assert.Equal(UseCaseHttpStatus.Ok, unitResponse.Status);
        Assert.Equal(UseCaseHttpStatus.Ok, positionResponse.Status);
        Assert.Equal(UseCaseHttpStatus.Ok, laborRoleResponse.Status);
        Assert.Equal(UseCaseHttpStatus.Ok, businessProcessResponse.Status);
        Assert.True((await db.OrganizationUnitTypes.IgnoreQueryFilters().SingleAsync(x => x.Id == type.Id)).IsDeleted);
        Assert.True((await db.CostCenters.IgnoreQueryFilters().SingleAsync(x => x.Id == costCenter.Id)).IsDeleted);
        Assert.True((await db.OrganizationUnits.IgnoreQueryFilters().SingleAsync(x => x.Id == unit.Id)).IsDeleted);
        Assert.True((await db.Positions.IgnoreQueryFilters().SingleAsync(x => x.Id == position.Id)).IsDeleted);
        Assert.True((await db.LaborRoles.IgnoreQueryFilters().SingleAsync(x => x.Id == laborRole.Id)).IsDeleted);
        Assert.True((await db.PositionLaborRoles.IgnoreQueryFilters().SingleAsync(x => x.Id == positionLaborRole.Id)).IsDeleted);
        Assert.True((await db.BusinessProcesses.IgnoreQueryFilters().SingleAsync(x => x.Id == businessProcess.Id)).IsDeleted);
        Assert.Empty(await db.ExecutionQueueItems.IgnoreQueryFilters().ToListAsync());
    }

    [Fact]
    public async Task BusinessProcessDeleteReportsTribeAndApplicationBlockersAndWorkerRevalidatesThem()
    {
        await using var db = CreateDatabase();
        var process = new BusinessProcess { Code = "VENTAS", Name = "Ventas", Status = "Active" };
        var tribe = new AgileTribe { Code = "TRIBE", Name = "Tribe", Status = "Active" };
        var application = new BusinessApplication { Code = "CRM", Name = "CRM", Status = "Active" };
        db.AddRange(process, tribe, application);
        await db.SaveChangesAsync();
        db.AddRange(
            new AgileTribeBusinessProcess { AgileTribeId = tribe.Id, BusinessProcessId = process.Id },
            new BusinessApplicationBusinessProcess { BusinessApplicationId = application.Id, BusinessProcessId = process.Id });
        await db.SaveChangesAsync();
        var service = CreateService(db, new StubAccessChangeTaskService(ActionExecutionModes.Immediate));

        var immediate = await service.DeleteBusinessProcessAsync(process.PublicId);
        var worker = await service.ApplyDeleteBusinessProcessByInternalIdAsync(process.Id, 77);
        db.ChangeTracker.Clear();

        Assert.Equal(UseCaseHttpStatus.Conflict, immediate.Status);
        Assert.Equal(UseCaseHttpStatus.Conflict, worker.Status);
        var blockersJson = JsonSerializer.Serialize(immediate.Value);
        Assert.Contains(nameof(AgileTribeBusinessProcess), blockersJson);
        Assert.Contains(nameof(BusinessApplicationBusinessProcess), blockersJson);
        Assert.False((await db.BusinessProcesses.IgnoreQueryFilters().SingleAsync(x => x.Id == process.Id)).IsDeleted);
    }

    [Fact]
    public async Task InactiveButNotDeletedDependentsBlockBothImmediateAndWorkerDeletes()
    {
        await using var db = CreateDatabase();
        var (type, costCenter, unit, position, _, positionLaborRole) = await SeedCatalogsAsync(db);
        var typeDependent = new OrganizationUnit
        {
            Code = "OU-INACTIVE",
            Name = "Unidad inactiva",
            OrganizationUnitTypeId = type.Id,
            Status = "Inactive"
        };
        db.OrganizationUnits.Add(typeDependent);
        db.Persons.Add(new Person
        {
            EmployeeNumber = "PERSON-INACTIVE",
            FirstName = "Persona",
            LastName = "Inactiva",
            EmploymentStatus = "Inactive",
            CostCenterId = costCenter.Id
        });
        await db.SaveChangesAsync();
        db.OrganizationUnitPositions.Add(new OrganizationUnitPosition
        {
            OrganizationUnitId = unit.Id,
            PositionId = position.Id
        });
        db.SecurityMatrixRows.Add(new SecurityMatrixRow
        {
            SecurityMatrixVersionId = 1,
            RowNumber = 1,
            PositionId = position.Id,
            Status = "Inactive"
        });
        await db.SaveChangesAsync();

        var immediate = CreateService(db, new StubAccessChangeTaskService(ActionExecutionModes.Immediate));
        Assert.Equal(UseCaseHttpStatus.Conflict, (await immediate.DeleteOrganizationUnitTypeAsync(type.PublicId, operationReason: "Baja solicitada")).Status);
        Assert.Equal(UseCaseHttpStatus.Conflict, (await immediate.DeleteCostCenterAsync(costCenter.PublicId, operationReason: "Baja solicitada")).Status);
        Assert.Equal(UseCaseHttpStatus.Conflict, (await immediate.DeleteOrganizationUnitAsync(unit.PublicId, operationReason: "Baja solicitada")).Status);
        Assert.Equal(UseCaseHttpStatus.Conflict, (await immediate.DeletePositionAsync(position.PublicId, operationReason: "Baja solicitada")).Status);
        Assert.Equal(UseCaseHttpStatus.Conflict, (await immediate.ApplyDeleteOrganizationUnitTypeByInternalIdAsync(type.Id, 101)).Status);
        Assert.Equal(UseCaseHttpStatus.Conflict, (await immediate.ApplyDeleteCostCenterByInternalIdAsync(costCenter.Id, 102)).Status);
        Assert.Equal(UseCaseHttpStatus.Conflict, (await immediate.ApplyDeleteOrganizationUnitByInternalIdAsync(unit.Id, 103)).Status);
        Assert.Equal(UseCaseHttpStatus.Conflict, (await immediate.ApplyDeletePositionByInternalIdAsync(position.Id, 104)).Status);
        db.ChangeTracker.Clear();

        Assert.False((await db.OrganizationUnitTypes.IgnoreQueryFilters().SingleAsync(x => x.Id == type.Id)).IsDeleted);
        Assert.False((await db.CostCenters.IgnoreQueryFilters().SingleAsync(x => x.Id == costCenter.Id)).IsDeleted);
        Assert.False((await db.OrganizationUnits.IgnoreQueryFilters().SingleAsync(x => x.Id == unit.Id)).IsDeleted);
        Assert.False((await db.Positions.IgnoreQueryFilters().SingleAsync(x => x.Id == position.Id)).IsDeleted);
        Assert.False((await db.PositionLaborRoles.IgnoreQueryFilters().SingleAsync(x => x.Id == positionLaborRole.Id)).IsDeleted);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task WorkerApplyRevalidatesAndLogicallyDeletesPositionAndItsLaborRoleLinks()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (_, _, _, position, _, positionLaborRole) = await SeedCatalogsAsync(db);
        var tasks = new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService());
        var service = CreateService(db, tasks);

        var request = await service.DeletePositionAsync(position.PublicId, operationReason: "Baja solicitada");
        Assert.Equal(UseCaseHttpStatus.Created, request.Status);
        var queueItem = await db.ExecutionQueueItems.IgnoreQueryFilters()
            .SingleAsync(x => x.EntityType == ModelActionExecutionPolicies.PositionEntityType);

        queueItem.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        var applied = await service.ApplyDeletePositionByInternalIdAsync(position.Id, queueItem.Id);
        db.ChangeTracker.Clear();

        Assert.Equal(UseCaseHttpStatus.Ok, applied.Status);
        Assert.True((await db.Positions.IgnoreQueryFilters().SingleAsync(x => x.Id == position.Id)).IsDeleted);
        Assert.True((await db.PositionLaborRoles.IgnoreQueryFilters().SingleAsync(x => x.Id == positionLaborRole.Id)).IsDeleted);
    }

    [Fact]
    public async Task WorkerApplyRevalidatesAndLogicallyDeletesOrganizationUnit()
    {
        await using var db = CreateDatabase();
        var (_, _, unit, _, _, _) = await SeedCatalogsAsync(db);
        var tasks = new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService());
        var service = CreateService(db, tasks);

        var request = await service.DeleteOrganizationUnitAsync(unit.PublicId, operationReason: "Baja solicitada");
        Assert.Equal(UseCaseHttpStatus.Created, request.Status);
        var queueItem = await db.ExecutionQueueItems.IgnoreQueryFilters()
            .SingleAsync(x => x.EntityType == ModelActionExecutionPolicies.OrganizationUnitEntityType);

        queueItem.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        var applied = await service.ApplyDeleteOrganizationUnitByInternalIdAsync(unit.Id, queueItem.Id);
        db.ChangeTracker.Clear();

        Assert.Equal(UseCaseHttpStatus.Ok, applied.Status);
        Assert.True((await db.OrganizationUnits.IgnoreQueryFilters().SingleAsync(x => x.Id == unit.Id)).IsDeleted);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task WorkerApplyRevalidatesAndLogicallyDeletesLaborRoleWithoutChangingTechnicalComposition()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (_, _, _, _, laborRole, _) = await SeedCatalogsAsync(db);
        var tasks = new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService());
        var service = CreateService(db, tasks);
        var platform = new TechnicalPlatform { Code = "PLAT", Name = "Plataforma" };
        var application = new BusinessApplication { Code = "APP", Name = "Aplicación" };
        var technicalRole = new TechnicalRole { Code = "TECNICO", Name = "Rol técnico" };
        db.AddRange(platform, application, technicalRole); await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = "CON", Name = "Conexión", TechnicalPlatformId = platform.Id, Type = TechnicalConnectionTypes.SqlServer };
        db.Add(connection); await db.SaveChangesAsync();
        var connector = new Connector { Code = "CONECTOR", Name = "Conector", TechnicalConnectionId = connection.Id };
        var resource = new TechnicalAccessResource { Code = "RECURSO", BusinessApplicationId = application.Id, TechnicalConnectionId = connection.Id };
        db.AddRange(connector, resource); await db.SaveChangesAsync();
        var permission = new TechnicalPermission { Code = "PERMISO", Name = "Permiso", BusinessApplicationId = application.Id,
            ConnectorId = connector.Id, TechnicalAccessResourceId = resource.Id };
        db.Add(permission); await db.SaveChangesAsync();
        var technicalRoleRequirement = new LaborRoleTechnicalRoleRequirement
        {
            LaborRoleId = laborRole.Id,
            TechnicalRoleId = technicalRole.Id
        };
        var technicalPermissionRequirement = new LaborRoleTechnicalPermissionRequirement
        {
            LaborRoleId = laborRole.Id,
            TechnicalPermissionId = permission.Id
        };
        db.AddRange(technicalRoleRequirement, technicalPermissionRequirement);
        await db.SaveChangesAsync();
        // Agregar requisitos cambia la versión del agregado antes de solicitar su baja.
        var updatedBeforeDeletion = laborRole.UpdatedAt;
        Assert.NotNull(updatedBeforeDeletion);

        var request = await service.DeleteLaborRoleAsync(laborRole.PublicId);
        Assert.Equal(UseCaseHttpStatus.Created, request.Status);
        var queueItem = await db.ExecutionQueueItems.IgnoreQueryFilters()
            .SingleAsync(x => x.EntityType == ModelActionExecutionPolicies.LaborRoleEntityType);

        queueItem.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        var applied = await service.ApplyDeleteLaborRoleByInternalIdAsync(laborRole.Id, queueItem.Id);
        db.ChangeTracker.Clear();

        Assert.Equal(UseCaseHttpStatus.Ok, applied.Status);
        var deletedLaborRole = await db.LaborRoles.IgnoreQueryFilters().SingleAsync(x => x.Id == laborRole.Id);
        Assert.True(deletedLaborRole.IsDeleted);
        Assert.NotNull(deletedLaborRole.DeletedAt);
        Assert.Equal(updatedBeforeDeletion, deletedLaborRole.UpdatedAt);
        Assert.False((await db.LaborRoleTechnicalRoleRequirements.IgnoreQueryFilters().SingleAsync(x => x.Id == technicalRoleRequirement.Id)).IsDeleted);
        Assert.False((await db.LaborRoleTechnicalPermissionRequirements.IgnoreQueryFilters().SingleAsync(x => x.Id == technicalPermissionRequirement.Id)).IsDeleted);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task WorkerApplyRevalidatesAndLogicallyDeletesPersonWithoutChangingIdentityData()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var person = await SeedPersonAsync(db);
        var tasks = new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService());
        var service = CreateService(db, tasks);

        var request = await service.DeletePersonAsync(person.PublicId);
        Assert.Equal(UseCaseHttpStatus.Created, request.Status);
        var queueItem = await db.ExecutionQueueItems.IgnoreQueryFilters()
            .SingleAsync(x => x.EntityType == ModelActionExecutionPolicies.PersonEntityType);
        queueItem.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        var applied = await service.ApplyDeletePersonByInternalIdAsync(person.Id, queueItem.Id);
        db.ChangeTracker.Clear();

        Assert.Equal(UseCaseHttpStatus.Ok, applied.Status);
        var deletedPerson = await db.Persons.IgnoreQueryFilters().SingleAsync(x => x.Id == person.Id);
        Assert.True(deletedPerson.IsDeleted);
        Assert.NotNull(deletedPerson.DeletedAt);
        Assert.Equal("PERSON-DELETE-TEST", deletedPerson.EmployeeNumber);
        Assert.Equal("Active", deletedPerson.EmploymentStatus);
        Assert.Null(deletedPerson.TerminationDate);
        Assert.Equal("Persona para pruebas", deletedPerson.Notes);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task WorkerDeletesPersonWhenAResponsibilityAppearsAfterTheRequest()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var person = await SeedPersonAsync(db);
        var (_, _, unit, _, _, _) = await SeedCatalogsAsync(db);
        var tasks = new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService());
        var service = CreateService(db, tasks);

        var request = await service.DeletePersonAsync(person.PublicId);
        Assert.Equal(UseCaseHttpStatus.Created, request.Status);
        var queueItem = await db.ExecutionQueueItems.IgnoreQueryFilters()
            .SingleAsync(x => x.EntityType == ModelActionExecutionPolicies.PersonEntityType);
        unit.ResponsiblePersonId = person.Id;
        queueItem.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();

        var applied = await service.ApplyDeletePersonByInternalIdAsync(person.Id, queueItem.Id);
        db.ChangeTracker.Clear();

        Assert.Equal(UseCaseHttpStatus.Ok, applied.Status);
        Assert.True((await db.Persons.IgnoreQueryFilters().SingleAsync(x => x.Id == person.Id)).IsDeleted);
    }

    [Theory]
    [InlineData("Inactive")]
    [InlineData("Terminated")]
    public async Task PersonWithAnAssignedResponsibilityCanRequestAStatusChange(string status)
    {
        await using var db = CreateDatabase();
        var person = await SeedPersonAsync(db);
        var (_, _, unit, _, _, _) = await SeedCatalogsAsync(db);
        unit.ResponsiblePersonId = person.Id;
        await db.SaveChangesAsync();

        var input = (Person)db.Entry(person).CurrentValues.ToObject();
        input.EmploymentStatus = status;
        input.TerminationDate = status == "Terminated" ? DateTimeOffset.UtcNow.AddDays(-1) : null;
        var tasks = new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService());
        var request = await tasks.UpdatePersonByInternalIdAsync(person.Id, input);
        Assert.Equal(UseCaseHttpStatus.Accepted, request.Status);
        var work = await db.ExecutionQueueItems.SingleAsync();
        Assert.Equal(ExecutionOperationTypes.Deactivate, work.OperationType);
        Assert.Equal("Active", (await db.Persons.SingleAsync(x => x.Id == person.Id)).EmploymentStatus);
    }

    [Fact]
    public async Task PersonDeletionQueuesWithAnImpactWarningForADirectDesignation()
    {
        await using var db = CreateDatabase();
        var person = await SeedPersonAsync(db);
        var user = new SysUser { PersonId = person.Id, Username = "autorizador", Email = person.Email, IsActive = true };
        db.SysUsers.Add(user);
        await db.SaveChangesAsync();
        var policy = new AccessGovernancePolicy
        {
            Code = "PA-AUTORIZADOR", Name = "Autorización directa", Status = "Inactive",
            ApprovalLevels = [new() { UserId = user.PublicId }]
        };
        db.AccessGovernancePolicies.AddRange(policy, new AccessGovernancePolicy
        {
            Code = "PA-AUTORIZADOR-OTRA", Name = "Otra autorización directa", Status = "Inactive",
            ApprovalLevels = [new() { UserId = user.PublicId }]
        });
        db.ActionGovernancePolicies.Add(new ActionGovernancePolicy
        {
            Code = "PC-AUTORIZADOR", Name = "Autorización de cambios", Status = "Inactive",
            EntityType = nameof(Person), OperationType = ExecutionOperationTypes.Deactivate,
            ApprovalLevels = [new() { UserId = user.PublicId }]
        });
        await db.SaveChangesAsync();
        user.IsActive = false;
        await db.SaveChangesAsync();
        var service = CreateService(db, new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService()));

        var impact = await service.ReadPersonLifecycleImpactAsync(person.PublicId);
        var assignments = JsonSerializer.SerializeToElement(impact.Value).GetProperty("assignments").GetString();
        Assert.Equal("La Identidad tiene responsabilidades o designaciones en Políticas de cambios, Políticas de accesos.", assignments);
        var request = await service.DeletePersonAsync(person.PublicId, linkedUserAction: ExecutionOperationTypes.Deactivate);
        Assert.Equal(UseCaseHttpStatus.Created, request.Status);
        Assert.False((await db.Persons.IgnoreQueryFilters().SingleAsync(x => x.Id == person.Id)).IsDeleted);
    }

    [Fact]
    public async Task PersonStatePersistencePreservesExistingResponsibilities()
    {
        await using var db = CreateDatabase();
        var person = await SeedPersonAsync(db);
        var (_, _, unit, _, _, _) = await SeedCatalogsAsync(db);
        unit.ResponsiblePersonId = person.Id;
        await db.SaveChangesAsync();

        person.EmploymentStatus = "Inactive";
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        Assert.Equal("Inactive", (await db.Persons.SingleAsync(x => x.Id == person.Id)).EmploymentStatus);
        Assert.Equal(person.Id, (await db.OrganizationUnits.SingleAsync(x => x.Id == unit.Id)).ResponsiblePersonId);
    }

    [Fact]
    public async Task PersonDeleteCapturesOwnedDependenciesInsteadOfRejectingTheirExistence()
    {
        await using var db = CreateDatabase();
        // Este caso necesita acumular todas las autoridades para comprobar cada bloqueo de baja.
        db.SystemParameters.Add(new SystemParameter
        {
            Key = SATAxis.Domain.Common.PersonFunctionPolicyParameters.AllowMultiple, Value = "true"
        });
        var person = await SeedPersonAsync(db);
        var (_, _, unit, position, laborRole, _) = await SeedCatalogsAsync(db);
        unit.ResponsiblePersonId = person.Id;
        var matrixGroup = new MatrixGroup
        {
            Code = "MATRIX-GROUP-PERSON-BLOCKER",
            Name = "Grupo de matriz bloqueante"
        };
        db.Add(matrixGroup);
        await db.SaveChangesAsync();

        var platform = new TechnicalPlatform
        {
            Code = "PLATFORM-PERSON-BLOCKER",
            Name = "Plataforma bloqueante",
            Status = "Active",
            TechnicalOwnerPersonId = person.Id,
            FunctionalOwnerPersonId = person.Id,
            SecurityOwnerPersonId = person.Id
        };
        var application = new BusinessApplication
        {
            Code = "APPLICATION-PERSON-BLOCKER",
            Name = "Aplicación bloqueante",
            Status = "Active",
            FunctionalOwnerPersonId = person.Id,
            TechnicalOwnerPersonId = person.Id
        };
        var tribe = new AgileTribe
        {
            Code = "TRIBE-PERSON-BLOCKER",
            Name = "Tribe bloqueante",
            Status = "Activo",
            TribeOwnerPersonId = person.Id
        };
        var chapter = new AgileChapter
        {
            Code = "CHAPTER-PERSON-BLOCKER",
            Name = "Chapter bloqueante",
            Status = "Activo",
            ChapterLeadPersonId = person.Id
        };
        var guild = new AgileGuild
        {
            Code = "GUILD-PERSON-BLOCKER",
            Name = "Guild bloqueante",
            Status = "Activo",
            CommunityLeadPersonId = person.Id
        };
        var campaign = new CertificationCampaign
        {
            Code = "CAMPAIGN-PERSON-BLOCKER",
            Name = "Campaña bloqueante",
            Status = CertificationCampaignStatuses.Draft,
            OwnerPersonId = person.Id
        };
        var matrix = new SecurityMatrix
        {
            Code = "MATRIX-PERSON-BLOCKER",
            Name = "Matriz bloqueante",
            MatrixGroupId = matrixGroup.Id,
            Status = SecurityMatrixStatuses.Obsolete,
            OwnerPersonId = person.Id
        };
        var agileRole = new AgileRole
        {
            Code = "AGILE-ROLE-PERSON-BLOCKER",
            Name = "Rol Agile bloqueante",
            Status = "Activo"
        };
        var technicalConnection = new TechnicalConnection
        {
            Code = "TECH-CONNECTION-PERSON-BLOCKER",
            Name = "Conexión técnica bloqueante",
            Status = "Active"
        };
        db.AddRange(platform, application, tribe, chapter, guild, campaign, matrix, agileRole);
        await db.SaveChangesAsync();
        technicalConnection.TechnicalPlatformId = platform.Id;
        db.Add(technicalConnection);
        await db.SaveChangesAsync();
        var connector = new Connector
        {
            Code = "CONNECTOR-PERSON-BLOCKER",
            Name = "Conector bloqueante",
            TechnicalConnectionId = technicalConnection.Id,
            Status = "Active"
        };

        var squad = new AgileSquad
        {
            Code = "SQUAD-PERSON-BLOCKER",
            Name = "Squad bloqueante",
            TribeId = tribe.Id,
            Status = "Activo",
            ProductOwnerPersonId = person.Id,
            TechnicalLeadPersonId = person.Id,
            FunctionalOwnerPersonId = person.Id
        };
        var account = new Account
        {
            PersonId = person.Id,
            TechnicalPlatformId = platform.Id,
            Username = "person.blocker",
            NormalizedUsername = "PERSON.BLOCKER",
            Status = "Active"
        };
        var sysUser = new SysUser
        {
            Username = "person-blocker",
            Email = "person.blocker@example.test",
            DisplayName = "Persona bloqueante",
            PersonId = person.Id,
            IsActive = true
        };
        var unitPosition = new OrganizationUnitPosition
        {
            OrganizationUnitId = unit.Id,
            PositionId = position.Id
        };
        db.AddRange(connector, squad, account, sysUser, unitPosition);
        await db.SaveChangesAsync();

        var organizationalAssignment = new PersonOrganizationalAssignment
        {
            PersonId = person.Id,
            OrganizationUnitPositionId = unitPosition.Id,
            ValidFrom = DateTimeOffset.UtcNow.AddDays(-1)
        };
        var additionalLaborRoleAssignment = new PersonAdditionalLaborRoleAssignment
        {
            PersonId = person.Id,
            LaborRoleId = laborRole.Id,
            Status = "Active",
            ValidFrom = DateTimeOffset.UtcNow.AddDays(-1)
        };
        var agileAssignment = new PersonAgileRoleAssignment
        {
            PersonId = person.Id,
            EmployeeNumber = person.EmployeeNumber,
            PersonDisplayName = person.FullName,
            TribeId = tribe.Id,
            AgileRoleId = agileRole.Id,
            StructureType = "Tribe",
            Status = "Activo",
            StartDate = DateTime.UtcNow.Date.AddDays(-1)
        };
        var accountTechnicalConnection = new AccountTechnicalConnection
        { ConnectorId = connector.Id,
            AccountId = account.Id,
            TechnicalConnectionId = technicalConnection.Id
        };
        var applicationConnector = new BusinessApplicationConnector
        {
            BusinessApplicationId = application.Id,
            ConnectorId = connector.Id,
        };
        db.AddRange(organizationalAssignment, additionalLaborRoleAssignment, agileAssignment, accountTechnicalConnection, applicationConnector);
        await db.SaveChangesAsync();
        db.Add(new ApplicationConnectorAccountRecipient
        {
            PersonId = person.Id,
            BusinessApplicationConnectorId = applicationConnector.Id,
            AccountTechnicalConnectionId = accountTechnicalConnection.Id,
            Status = "Active"
        });
        await db.SaveChangesAsync();

        var service = CreateService(db, new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser(), audit: PartialUpdateSqlFixture.Audit(db)));
        var response = await service.DeletePersonAsync(person.PublicId, linkedUserAction: ExecutionOperationTypes.Deactivate, canManageLinkedUser: true);
        Assert.True((int)response.Status < 400, JsonSerializer.Serialize(response.Value));
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == nameof(Person));
        using var payload = JsonDocument.Parse(task.PayloadJson);
        Assert.Equal("PersonDeletionModel", payload.RootElement.GetProperty("operationVariant").GetString());
        using var definition = JsonDocument.Parse(payload.RootElement.GetProperty("modelDefinitionJson").GetString()!);
        Assert.Single(definition.RootElement.GetProperty("Accounts").EnumerateArray());
        Assert.Single(definition.RootElement.GetProperty("Recipients").EnumerateArray());
        using var assignments = JsonDocument.Parse(definition.RootElement.GetProperty("AssignmentsJson").GetString()!);
        foreach (var kind in new[] { "Organizational", "Additional", "Agile" })
            Assert.Single(assignments.RootElement.GetProperty(kind).EnumerateArray());
        Assert.False(person.IsDeleted); Assert.Equal("Active", account.Status);
    }

    [Fact]
    public async Task WorkerApplyBlocksLaborRoleWhenADependencyAppearsAfterTheRequest()
    {
        await using var db = CreateDatabase();
        var (_, _, _, position, laborRole, _) = await SeedCatalogsAsync(db);
        var tasks = new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService());
        var service = CreateService(db, tasks);

        var request = await service.DeleteLaborRoleAsync(laborRole.PublicId);
        Assert.Equal(UseCaseHttpStatus.Created, request.Status);
        var queueItem = await db.ExecutionQueueItems.IgnoreQueryFilters()
            .SingleAsync(x => x.EntityType == ModelActionExecutionPolicies.LaborRoleEntityType);
        db.PositionLaborRoles.Add(new PositionLaborRole
        {
            PositionId = position.Id,
            LaborRoleId = laborRole.Id,
            Status = "Inactive"
        });
        await db.SaveChangesAsync();

        var applied = await service.ApplyDeleteLaborRoleByInternalIdAsync(laborRole.Id, queueItem.Id);
        db.ChangeTracker.Clear();

        Assert.Equal(UseCaseHttpStatus.Conflict, applied.Status);
        Assert.False((await db.LaborRoles.IgnoreQueryFilters().SingleAsync(x => x.Id == laborRole.Id)).IsDeleted);
    }

    [Fact]
    public async Task LaborRoleBoundaryExposesPendingModelChangeInListProjection()
    {
        await using var db = CreateDatabase();
        var (_, _, _, _, laborRole, _) = await SeedCatalogsAsync(db);
        var task = new ExecutionQueueItem
        {
            QueueName = "AccessImpact",
            JobType = ExecutionQueueTypes.LaborRoleModelApplication,
            OperationType = ExecutionOperationTypes.Deactivate,
            EntityType = ModelActionExecutionPolicies.LaborRoleEntityType,
            EntityId = laborRole.Id,
            Status = ExecutionQueueStatuses.Running
        };
        db.ExecutionQueueItems.Add(task);
        await db.SaveChangesAsync();

        var response = await new RelationshipPublicBoundaryService(db).ToResponseAsync(laborRole);

        Assert.True(response.ModelChangePending);
        Assert.Equal(task.PublicId, response.ModelChangeTaskId);
        Assert.False(response.DeletionPending);
        var operation = Assert.Single(response.GovernedOperations);
        Assert.Equal(task.PublicId, operation.TaskId);
        Assert.Equal("Running", operation.PresentationState);
        Assert.True(operation.IsPending);
        Assert.Equal("Pending", operation.EffectiveState);
    }

    [Fact]
    public async Task LaborRoleBoundaryPreservesEffectiveStateAndExposesTheFailedProposalRequiringAttention()
    {
        await using var db = CreateDatabase();
        var (_, _, _, _, laborRole, _) = await SeedCatalogsAsync(db);
        var task = new ExecutionQueueItem
        {
            QueueName = "AccessImpact",
            JobType = ExecutionQueueTypes.LaborRoleModelApplication,
            OperationType = ExecutionOperationTypes.Deactivate,
            EntityType = ModelActionExecutionPolicies.LaborRoleEntityType,
            EntityId = laborRole.Id,
            Status = ExecutionQueueStatuses.Failed,
            ErrorMessage = "El Worker no pudo aplicar la desactivación."
        };
        db.ExecutionQueueItems.Add(task);
        await db.SaveChangesAsync();

        var response = await new RelationshipPublicBoundaryService(db).ToResponseAsync(laborRole);

        Assert.False(response.ModelChangePending);
        Assert.Null(response.ModelChangeTaskId);
        var operation = Assert.Single(response.GovernedOperations);
        Assert.Equal("RequiresAttention", operation.PresentationState);
        Assert.Equal(ExecutionQueueStatuses.Failed, operation.Status);
        Assert.True(GovernedOperationPresentation.RequiresResolution(operation));
        Assert.False(operation.IsPending);
        Assert.True(operation.IsTerminal);
        Assert.Equal("Unchanged", operation.EffectiveState);
        Assert.Contains("no pudo aplicar", operation.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task LaborRoleBoundaryDistinguishesPendingApprovalFromManualDispatch()
    {
        await using var db = CreateDatabase();
        var (_, _, _, _, laborRole, _) = await SeedCatalogsAsync(db);
        var task = new ExecutionQueueItem
        {
            QueueName = "AccessImpact",
            JobType = ExecutionQueueTypes.LaborRoleModelApplication,
            OperationType = ExecutionOperationTypes.Deactivate,
            EntityType = ModelActionExecutionPolicies.LaborRoleEntityType,
            EntityId = laborRole.Id,
            Status = ExecutionQueueStatuses.Paused,
            ResultJson = JsonSerializer.Serialize(new
            {
                approved = false,
                approvalCount = 0,
                requiredApprovalCount = 1
            })
        };
        db.ExecutionQueueItems.Add(task);
        await db.SaveChangesAsync();

        var response = await new RelationshipPublicBoundaryService(db).ToResponseAsync(laborRole);

        var operation = Assert.Single(response.GovernedOperations);
        Assert.Equal("PendingApproval", operation.PresentationState);
        Assert.Equal(WorkerDispatchStatuses.PendingApproval, operation.WorkerDispatch?.Status);
        Assert.Equal(0, operation.WorkerDispatch?.ApprovalCount);
        Assert.Equal(1, operation.WorkerDispatch?.RequiredApprovalCount);
    }

    [Fact]
    public async Task LaborRoleBoundaryKeepsAppliedParentVisibleOnlyWhileChildrenNeedAttention()
    {
        await using var db = CreateDatabase();
        var (_, _, _, _, laborRole, _) = await SeedCatalogsAsync(db);
        var parent = new ExecutionQueueItem
        {
            QueueName = "AccessImpact",
            JobType = ExecutionQueueTypes.LaborRoleModelApplication,
            OperationType = ExecutionOperationTypes.Deactivate,
            EntityType = ModelActionExecutionPolicies.LaborRoleEntityType,
            EntityId = laborRole.Id,
            Status = ExecutionQueueStatuses.Completed
        };
        db.ExecutionQueueItems.Add(parent);
        await db.SaveChangesAsync();
        var child = new ExecutionQueueItem
        {
            QueueName = "PlatformRemediation",
            JobType = ExecutionQueueTypes.RevokePermission,
            OperationType = ExecutionOperationTypes.Revoke,
            EntityType = nameof(Person),
            EntityId = 1,
            ParentExecutionQueueItemId = parent.Id,
            Status = ExecutionQueueStatuses.Running
        };
        db.ExecutionQueueItems.Add(child);
        await db.SaveChangesAsync();

        var boundary = new RelationshipPublicBoundaryService(db);
        var withActiveChild = await boundary.ToResponseAsync(laborRole);
        var operation = Assert.Single(withActiveChild.GovernedOperations);
        Assert.Equal("AppliedWithChildren", operation.PresentationState);
        Assert.True(operation.Applied);
        Assert.Equal(1, operation.ChildSummary.Active);

        child.Status = ExecutionQueueStatuses.Completed;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var fullyApplied = await boundary.ToResponseAsync(laborRole);
        Assert.Empty(fullyApplied.GovernedOperations);
    }

    [Fact]
    public async Task PersonAndPositionBoundariesExposeTheirLatestGovernedOperation()
    {
        await using var db = CreateDatabase();
        var (_, _, _, position, _, _) = await SeedCatalogsAsync(db);
        var person = await SeedPersonAsync(db);
        var personTask = new ExecutionQueueItem
        {
            QueueName = "AccessImpact",
            JobType = ExecutionQueueTypes.FormalOrganizationLifecycle,
            OperationType = ExecutionOperationTypes.Deactivate,
            EntityType = ModelActionExecutionPolicies.PersonEntityType,
            EntityId = person.Id,
            Status = ExecutionQueueStatuses.Running
        };
        var positionTask = new ExecutionQueueItem
        {
            QueueName = "AccessImpact",
            JobType = ExecutionQueueTypes.PositionModelApplication,
            OperationType = ExecutionOperationTypes.UpdateAttributes,
            EntityType = ModelActionExecutionPolicies.PositionEntityType,
            EntityId = position.Id,
            Status = ExecutionQueueStatuses.Paused,
            ResultJson = JsonSerializer.Serialize(new
            {
                approved = false,
                approvalCount = 0,
                requiredApprovalCount = 1
            })
        };
        db.ExecutionQueueItems.AddRange(personTask, positionTask);
        await db.SaveChangesAsync();

        var publicPerson = await new PersonPublicBoundaryService(db).ToResponseAsync(person);
        var publicPosition = await new RelationshipPublicBoundaryService(db).ToResponseAsync(position);

        var personOperation = Assert.Single(publicPerson.GovernedOperations);
        Assert.Equal(personTask.PublicId, personOperation.TaskId);
        Assert.Equal("Running", personOperation.PresentationState);
        var positionOperation = Assert.Single(publicPosition.GovernedOperations);
        Assert.Equal(positionTask.PublicId, positionOperation.TaskId);
        Assert.Equal("PendingApproval", positionOperation.PresentationState);
    }

    [Fact]
    public async Task PositionDetailExposesEffectiveAndStillInertRelationshipOperationsInBatch()
    {
        await using var db = CreateDatabase();
        var (_, _, _, position, laborRole, effectiveLink) = await SeedCatalogsAsync(db);
        var pendingLink = new PositionLaborRole
        {
            PositionId = position.Id,
            LaborRoleId = laborRole.Id,
            Status = "Pending"
        };
        db.PositionLaborRoles.Add(pendingLink);
        await db.SaveChangesAsync();
        var positionTask = new ExecutionQueueItem
        {
            QueueName = "AccessImpact",
            JobType = ExecutionQueueTypes.PositionModelApplication,
            OperationType = ExecutionOperationTypes.UpdateAttributes,
            EntityType = ModelActionExecutionPolicies.PositionEntityType,
            EntityId = position.Id,
            Status = ExecutionQueueStatuses.Running
        };
        var deleteLinkTask = new ExecutionQueueItem
        {
            QueueName = "AccessImpact",
            JobType = ExecutionQueueTypes.AccessModelReconciliation,
            OperationType = ExecutionOperationTypes.Delete,
            EntityType = ModelActionExecutionPolicies.PositionLaborRoleEntityType,
            EntityId = effectiveLink.Id,
            Status = ExecutionQueueStatuses.Running
        };
        var createLinkTask = new ExecutionQueueItem
        {
            QueueName = "AccessImpact",
            JobType = ExecutionQueueTypes.AccessModelReconciliation,
            OperationType = ExecutionOperationTypes.Create,
            EntityType = ModelActionExecutionPolicies.PositionLaborRoleEntityType,
            EntityId = pendingLink.Id,
            Status = ExecutionQueueStatuses.Paused
        };
        db.ExecutionQueueItems.AddRange(positionTask, deleteLinkTask, createLinkTask);
        await db.SaveChangesAsync();
        var tasks = new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService());
        var service = new PositionLaborRoleModelService(
            db,
            new NoOpAuditWriter(),
            tasks,
            new AccessImpactPopulationQuery(db),
            null!);

        var detail = await service.GetAsync(position.PublicId);

        Assert.NotNull(detail);
        Assert.Equal(3, detail!.PendingChanges);
        Assert.Equal(positionTask.PublicId, Assert.Single(detail.GovernedOperations).TaskId);
        Assert.Equal(2, detail.RelationshipGovernedOperations.Count);
        Assert.Contains(
            detail.RelationshipGovernedOperations,
            operation => operation.TaskId == createLinkTask.PublicId
                         && operation.OperationType == ExecutionOperationTypes.Create);
        var effectiveRole = Assert.Single(detail.LaborRoles);
        Assert.Equal(effectiveLink.PublicId, effectiveRole.RelationId);
        Assert.Equal(deleteLinkTask.PublicId, Assert.Single(effectiveRole.GovernedOperations).TaskId);
        Assert.DoesNotContain(detail.LaborRoles, role => role.RelationId == pendingLink.PublicId);
    }

    [Fact]
    public async Task LaborRoleDeleteReportsEveryLiveUseAndPendingModelTask()
    {
        await using var db = CreateDatabase();
        var (_, _, unit, position, laborRole, _) = await SeedCatalogsAsync(db);
        var person = new Person
        {
            EmployeeNumber = "PERSON-LABOR-ROLE-BLOCKER",
            FirstName = "Persona",
            LastName = "Bloqueante"
        };
        var pair = new OrganizationUnitPosition
        {
            OrganizationUnitId = unit.Id,
            PositionId = position.Id
        };
        db.AddRange(person, pair);
        await db.SaveChangesAsync();
        db.AddRange(
            new PositionLaborRole
            {
                PositionId = position.Id,
                LaborRoleId = laborRole.Id,
                Status = "Inactive"
            },
            new OrganizationUnitPositionLaborRole
            {
                OrganizationUnitPositionId = pair.Id,
                LaborRoleId = laborRole.Id,
                Status = "Inactive"
            },
            new PersonAdditionalLaborRoleAssignment
            {
                PersonId = person.Id,
                LaborRoleId = laborRole.Id,
                Status = "Inactive"
            },
            new ExecutionQueueItem
            {
                QueueName = "AccessImpact",
                JobType = ExecutionQueueTypes.LaborRoleModelApplication,
                OperationType = ExecutionOperationTypes.UpdateAttributes,
                EntityType = ModelActionExecutionPolicies.LaborRoleEntityType,
                EntityId = laborRole.Id,
                Status = ExecutionQueueStatuses.Paused
            });
        await db.SaveChangesAsync();
        var service = CreateService(db, new StubAccessChangeTaskService(ActionExecutionModes.Immediate));

        var response = await service.DeleteLaborRoleAsync(laborRole.PublicId);

        Assert.Equal(UseCaseHttpStatus.Conflict, response.Status);
        using var json = JsonSerializer.SerializeToDocument(response.Value);
        var blockers = json.RootElement.GetProperty("blockers").EnumerateArray().ToArray();
        Assert.Equal(4, blockers.Length);
        Assert.Contains(blockers, blocker => blocker.GetProperty("Entity").GetString() == nameof(PositionLaborRole));
        Assert.Contains(blockers, blocker => blocker.GetProperty("Entity").GetString() == nameof(OrganizationUnitPositionLaborRole));
        Assert.Contains(blockers, blocker => blocker.GetProperty("Entity").GetString() == nameof(PersonAdditionalLaborRoleAssignment));
        Assert.Contains(blockers, blocker => blocker.GetProperty("Entity").GetString() == nameof(ExecutionQueueItem));
    }

    [Fact]
    public async Task DeletedLaborRoleUsesDoNotBlockImmediateDeletion()
    {
        await using var db = CreateDatabase();
        var (_, _, unit, position, laborRole, _) = await SeedCatalogsAsync(db);
        var person = new Person
        {
            EmployeeNumber = "PERSON-DELETED-LABOR-ROLE-USE",
            FirstName = "Persona",
            LastName = "Histórica"
        };
        var pair = new OrganizationUnitPosition
        {
            OrganizationUnitId = unit.Id,
            PositionId = position.Id
        };
        db.AddRange(person, pair);
        await db.SaveChangesAsync();
        db.AddRange(
            new PositionLaborRole
            {
                PositionId = position.Id,
                LaborRoleId = laborRole.Id,
                Status = "Inactive",
                IsDeleted = true
            },
            new OrganizationUnitPositionLaborRole
            {
                OrganizationUnitPositionId = pair.Id,
                LaborRoleId = laborRole.Id,
                Status = "Inactive",
                IsDeleted = true
            },
            new PersonAdditionalLaborRoleAssignment
            {
                PersonId = person.Id,
                LaborRoleId = laborRole.Id,
                Status = "Inactive",
                IsDeleted = true
            });
        await db.SaveChangesAsync();
        var service = CreateService(db, new StubAccessChangeTaskService(ActionExecutionModes.Immediate));

        var response = await service.DeleteLaborRoleAsync(laborRole.PublicId);
        db.ChangeTracker.Clear();

        Assert.Equal(UseCaseHttpStatus.Ok, response.Status);
        Assert.True((await db.LaborRoles.IgnoreQueryFilters().SingleAsync(x => x.Id == laborRole.Id)).IsDeleted);
    }

    [Fact]
    public async Task WorkerApplyBlocksOrganizationUnitWhenADependencyAppearsAfterTheRequest()
    {
        await using var db = CreateDatabase();
        var (_, _, unit, _, _, _) = await SeedCatalogsAsync(db);
        var tasks = new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService());
        var service = CreateService(db, tasks);

        var request = await service.DeleteOrganizationUnitAsync(unit.PublicId, operationReason: "Baja solicitada");
        Assert.Equal(UseCaseHttpStatus.Created, request.Status);
        var queueItem = await db.ExecutionQueueItems.IgnoreQueryFilters()
            .SingleAsync(x => x.EntityType == ModelActionExecutionPolicies.OrganizationUnitEntityType);
        db.OrganizationUnits.Add(new OrganizationUnit
        {
            Code = "OU-CHILD-AFTER-REQUEST",
            Name = "Unidad hija posterior",
            OrganizationUnitTypeId = unit.OrganizationUnitTypeId,
            ParentOrganizationUnitId = unit.Id,
            Status = "Inactive"
        });
        await db.SaveChangesAsync();

        var applied = await service.ApplyDeleteOrganizationUnitByInternalIdAsync(unit.Id, queueItem.Id);
        db.ChangeTracker.Clear();

        Assert.Equal(UseCaseHttpStatus.Conflict, applied.Status);
        Assert.False((await db.OrganizationUnits.IgnoreQueryFilters().SingleAsync(x => x.Id == unit.Id)).IsDeleted);
    }

    [Fact]
    public async Task OrganizationUnitDeleteReportsEveryDirectLiveBlocker()
    {
        await using var db = CreateDatabase();
        var (_, _, unit, position, _, _) = await SeedCatalogsAsync(db);
        var matrixGroup = new MatrixGroup
        {
            Code = "MATRIX-GROUP-OU-BLOCKER",
            Name = "Grupo de matriz bloqueante"
        };
        db.Add(matrixGroup);
        await db.SaveChangesAsync();
        var matrix = new SecurityMatrix
        {
            Id = 10001,
            Code = "MATRIX-OU-BLOCKER",
            Name = "Matriz bloqueante",
            MatrixGroupId = matrixGroup.Id,
            OrganizationUnitId = unit.Id,
            Status = SecurityMatrixStatuses.Obsolete
        };
        db.Add(matrix);
        await db.SaveChangesAsync();
        var matrixVersion = new SecurityMatrixVersion
        {
            SecurityMatrixId = matrix.Id,
            VersionNumber = 1,
            Status = SecurityMatrixVersionStatuses.Published,
            Hash = "HASH-OU-BLOCKER"
        };
        db.Add(matrixVersion);
        await db.SaveChangesAsync();
        db.AddRange(
            new OrganizationUnit
            {
                Code = "OU-CHILD-BLOCKER",
                Name = "Unidad hija bloqueante",
                OrganizationUnitTypeId = unit.OrganizationUnitTypeId,
                ParentOrganizationUnitId = unit.Id,
                Status = "Inactive"
            },
            new OrganizationUnitPosition
            {
                OrganizationUnitId = unit.Id,
                PositionId = position.Id
            },
            new SecurityMatrixRow
            {
                SecurityMatrixVersionId = matrixVersion.Id,
                RowNumber = 2,
                OrganizationUnitId = unit.Id,
                Status = "Inactive"
            },
            new AgileTribe
            {
                Code = "TRIBE-OU-BLOCKER",
                Name = "Tribe bloqueante",
                SponsorOrganizationUnitId = unit.Id,
                Status = "Inactive"
            });
        await db.SaveChangesAsync();
        var service = CreateService(db, new StubAccessChangeTaskService(ActionExecutionModes.Immediate));

        var response = await service.DeleteOrganizationUnitAsync(unit.PublicId, operationReason: "Baja solicitada");

        Assert.Equal(UseCaseHttpStatus.Conflict, response.Status);
        using var json = JsonSerializer.SerializeToDocument(response.Value);
        var blockers = json.RootElement.GetProperty("blockers").EnumerateArray().ToArray();
        Assert.Equal(5, blockers.Length);
        Assert.Contains(blockers, blocker => blocker.GetProperty("Entity").GetString() == nameof(OrganizationUnit));
        Assert.Contains(blockers, blocker => blocker.GetProperty("Entity").GetString() == nameof(OrganizationUnitPosition));
        Assert.Contains(blockers, blocker => blocker.GetProperty("Entity").GetString() == nameof(SecurityMatrix));
        Assert.Contains(blockers, blocker => blocker.GetProperty("Entity").GetString() == nameof(SecurityMatrixRow));
        Assert.Contains(blockers, blocker => blocker.GetProperty("Entity").GetString() == nameof(AgileTribe));
    }

    [LargePopulationFact]
    public async Task WorkerReportsDurableCheckpointsForFiftyThreeAffectedPeople()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var catalogs = await SeedCatalogsAsync(db);
        var pair = new OrganizationUnitPosition
        {
            OrganizationUnitId = catalogs.Unit.Id,
            PositionId = catalogs.Position.Id
        };
        db.OrganizationUnitPositions.Add(pair);
        await db.SaveChangesAsync();

        var people = Enumerable.Range(1, 53)
            .Select(index => new Person
            {
                EmployeeNumber = $"PERSON-LARGE-{index:D3}",
                FirstName = "Persona",
                LastName = $"Grande {index:D3}",
                EmploymentStatus = "Active"
            })
            .ToArray();
        db.Persons.AddRange(people);
        await db.SaveChangesAsync();
        db.PersonOrganizationalAssignments.AddRange(people.Select(person => new PersonOrganizationalAssignment
        {
            PersonId = person.Id,
            OrganizationUnitPositionId = pair.Id,
            ValidFrom = DateTimeOffset.UtcNow.AddDays(-1)
        }));
        await db.SaveChangesAsync();

        var tasks = new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService());
        var impact = new RecordingAccessImpactService(db);
        var relationships = new FormalOrganizationRelationshipLifecycleService(
            db,
            new NoOpAuditWriter(),
            tasks,
            new AccessImpactPopulationQuery(db),
            impact);
        var requested = await relationships.DeletePositionLaborRoleByInternalIdAsync(
            catalogs.PositionLaborRole.Id);
        Assert.Equal(UseCaseHttpStatus.Created, requested.Status);
        var task = await db.ExecutionQueueItems.SingleAsync(x =>
            x.EntityType == ModelActionExecutionPolicies.PositionLaborRoleEntityType
            && x.EntityId == catalogs.PositionLaborRole.Id);
        task.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        var runtime = new RecordingQueueRuntime();
        var handler = new AccessImpactQueueJobHandler(
            impact,
            null!,
            null!,
            null!,
            relationships,
            null!,
            null!);
        var context = new ExecutionQueueJobContext(
            CreateQueueItemDto(task),
            QueuePayload.Parse(task.PayloadJson),
            runtime);

        var result = await handler.HandleAsync(context, CancellationToken.None);

        using var resultJson = JsonSerializer.SerializeToDocument(result);
        Assert.Equal(53, resultJson.RootElement.GetProperty("affectedPersons").GetInt32());
        Assert.Equal(53, resultJson.RootElement.GetProperty("reconciledPersons").GetInt32());
        Assert.Equal(people.Select(person => person.Id).OrderBy(id => id), impact.ReconciledPersonIds);
        Assert.Contains(runtime.Progress, update =>
            update.Current == 53
            && update.Total == 53
            && update.Message.Contains("53/53", StringComparison.Ordinal));
        Assert.All(
            runtime.Progress.Where(update => update.Total == 53 && update.Current > 0),
            update => Assert.False(string.IsNullOrWhiteSpace(update.CheckpointToken)));
        Assert.False(await db.PositionLaborRoles.IgnoreQueryFilters()
            .AnyAsync(x => x.Id == catalogs.PositionLaborRole.Id));

        var snapshot = await db.AccessChangeEntitySnapshots.AsNoTracking()
            .SingleAsync(x => x.ExecutionQueueItemId == task.Id);
        var persistedCheckpoint = PolicyAccessReconciliationCheckpoint.Read(snapshot.ApplicationCheckpointJson);
        Assert.NotNull(persistedCheckpoint);
        Assert.True(persistedCheckpoint.PopulationResolved);
        Assert.Equal(people.Select(person => person.Id).OrderBy(id => id),
            persistedCheckpoint.PersonScopes.Keys.OrderBy(id => id));
    }

    [Fact]
    public async Task WorkerRetryUsesPersistedPopulationAndContinuesAfterTheLastConfirmedPerson()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var catalogs = await SeedCatalogsAsync(db);
        var pair = new OrganizationUnitPosition
        {
            OrganizationUnitId = catalogs.Unit.Id,
            PositionId = catalogs.Position.Id
        };
        db.OrganizationUnitPositions.Add(pair);
        await db.SaveChangesAsync();
        var people = Enumerable.Range(1, 3)
            .Select(index => new Person
            {
                EmployeeNumber = $"PERSON-RETRY-{index:D3}",
                FirstName = "Persona",
                LastName = $"Retry {index:D3}",
                EmploymentStatus = "Active"
            })
            .ToArray();
        db.Persons.AddRange(people);
        await db.SaveChangesAsync();
        db.PersonOrganizationalAssignments.AddRange(people.Select(person => new PersonOrganizationalAssignment
        {
            PersonId = person.Id,
            OrganizationUnitPositionId = pair.Id,
            ValidFrom = DateTimeOffset.UtcNow.AddDays(-1)
        }));
        await db.SaveChangesAsync();

        var tasks = new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService());
        var impact = new RecordingAccessImpactService(db)
        {
            FailOncePersonId = people.OrderBy(person => person.Id).ElementAt(1).Id
        };
        var relationships = new FormalOrganizationRelationshipLifecycleService(
            db,
            new NoOpAuditWriter(),
            tasks,
            new AccessImpactPopulationQuery(db),
            impact);
        await relationships.DeletePositionLaborRoleByInternalIdAsync(catalogs.PositionLaborRole.Id);
        var task = await db.ExecutionQueueItems.SingleAsync(x =>
            x.EntityType == ModelActionExecutionPolicies.PositionLaborRoleEntityType
            && x.EntityId == catalogs.PositionLaborRole.Id);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        var handler = new AccessImpactQueueJobHandler(
            impact,
            null!,
            null!,
            null!,
            relationships,
            null!,
            null!);
        var firstRuntime = new RecordingQueueRuntime();
        var firstContext = new ExecutionQueueJobContext(
            CreateQueueItemDto(task, progressTotal: 3),
            QueuePayload.Parse(task.PayloadJson),
            firstRuntime);

        var failure = await Assert.ThrowsAsync<SataxisExecutionException>(
            () => handler.HandleAsync(firstContext, CancellationToken.None));
        Assert.Equal("FORMAL_ORGANIZATION_RELATIONSHIP_RECONCILIATION_FAILED", failure.ErrorCode);
        Assert.False(await db.PositionLaborRoles.IgnoreQueryFilters()
            .AnyAsync(x => x.Id == catalogs.PositionLaborRole.Id));
        var confirmedCheckpoint = firstRuntime.Progress
            .Last(update => update.Current == 1 && !string.IsNullOrWhiteSpace(update.CheckpointToken));
        var retryResult = JsonNode.Parse(task.ResultJson)!.AsObject();
        retryResult["workerCheckpointToken"] = confirmedCheckpoint.CheckpointToken;
        var retryRuntime = new RecordingQueueRuntime();
        var retryContext = new ExecutionQueueJobContext(
            CreateQueueItemDto(
                task,
                attempts: 2,
                progressCurrent: 1,
                progressTotal: 3,
                resultJson: retryResult.ToJsonString()),
            QueuePayload.Parse(task.PayloadJson),
            retryRuntime);

        var result = await handler.HandleAsync(retryContext, CancellationToken.None);

        using var resultJson = JsonSerializer.SerializeToDocument(result);
        Assert.Equal(3, resultJson.RootElement.GetProperty("reconciledPersons").GetInt32());
        var orderedPeople = people.Select(person => person.Id).OrderBy(id => id).ToArray();
        Assert.Equal(
            new[] { orderedPeople[0], orderedPeople[1], orderedPeople[1], orderedPeople[2] },
            impact.ReconciledPersonIds);
        Assert.DoesNotContain(
            retryRuntime.Progress,
            update => update.Message.Contains("identidad 1/3", StringComparison.Ordinal));
        Assert.Contains(
            retryRuntime.Progress,
            update => update.Current == 3 && update.Total == 3);
    }

    [Theory, InlineData(false), InlineData(true)]
    public async Task FormalRelationshipDeleteFreezesARealContinuationWithoutReconcilingInline(bool contextual)
    {
        await using var db = CreateDatabase();
        var catalogs = await SeedCatalogsAsync(db);
        var person = await SeedPersonAsync(db);
        var pair = new OrganizationUnitPosition
        {
            OrganizationUnitId = catalogs.Unit.Id,
            PositionId = catalogs.Position.Id
        };
        db.OrganizationUnitPositions.Add(pair);
        await db.SaveChangesAsync();
        var contextualRole = new OrganizationUnitPositionLaborRole
        {
            OrganizationUnitPositionId = pair.Id,
            LaborRoleId = catalogs.LaborRole.Id
        };
        db.AddRange(
            contextualRole,
            new PersonOrganizationalAssignment
            {
                PersonId = person.Id,
                OrganizationUnitPositionId = pair.Id,
                ValidFrom = DateTimeOffset.UtcNow.AddDays(-1)
            });
        await db.SaveChangesAsync();

        contextualRole.RowVersion = new byte[8];
        catalogs.PositionLaborRole.RowVersion = new byte[8];
        var impact = new RecordingAccessImpactService(db);
        var entityType = contextual ? nameof(OrganizationUnitPositionLaborRole) : nameof(PositionLaborRole);
        var policy = ModelBusinessActionScopes.Resolve(new(entityType, ExecutionOperationTypes.Delete));
        db.Add(new ActionGovernancePolicy { Code = "BAJA_INMEDIATA", Name = "Baja inmediata de prueba", EntityType = policy.EntityType,
            OperationType = policy.OperationType, ExecutionMode = ActionExecutionModes.Immediate, Status = GovernancePolicyStatuses.Active,
            RequiredApprovalCount = 0 });
        await db.SaveChangesAsync();
        var service = new FormalOrganizationRelationshipLifecycleService(
            db,
            new NoOpAuditWriter(),
            new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService()),
            new AccessImpactPopulationQuery(db),
            impact);

        var response = contextual ? await service.DeleteOrganizationUnitPositionLaborRoleByInternalIdAsync(contextualRole.Id)
            : await service.DeletePositionLaborRoleByInternalIdAsync(catalogs.PositionLaborRole.Id);

        Assert.Equal(UseCaseHttpStatus.Created, response.Status);
        var root = Assert.Single(await db.ExecutionQueueItems.IgnoreQueryFilters().ToListAsync());
        Assert.Equal(entityType, root.EntityType); Assert.Equal(ExecutionQueueTypes.FormalOrganizationLifecycle, root.JobType);
        root.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        if (contextual) await service.ApplyDeleteOrganizationUnitPositionLaborRoleByInternalIdAsync(contextualRole.Id, root.Id);
        else await service.ApplyDeletePositionLaborRoleByInternalIdAsync(catalogs.PositionLaborRole.Id, root.Id);
        Assert.Empty(impact.ReconciledPersonIds);
        Assert.False(contextual ? await db.OrganizationUnitPositionLaborRoles.IgnoreQueryFilters().AnyAsync(x => x.Id == contextualRole.Id)
            : await db.PositionLaborRoles.IgnoreQueryFilters().AnyAsync(x => x.Id == catalogs.PositionLaborRole.Id));
        var snapshot = Assert.Single(await db.AccessChangeEntitySnapshots.ToListAsync());
        Assert.Equal(root.Id, snapshot.ExecutionQueueItemId); Assert.NotNull(snapshot.AppliedAt);
        Assert.Equal(new[] { person.Id }, PolicyAccessReconciliationCheckpoint.Read(snapshot.ApplicationCheckpointJson)!.PersonScopes.Keys);
    }

    [Fact]
    public async Task ImmediateRelationshipDeleteKeepsTheRelationshipWhenItsRealContinuationCannotBeRegistered()
    {
        await using var db = CreateDatabase();
        var catalogs = await SeedCatalogsAsync(db);
        var person = await SeedPersonAsync(db);
        var pair = new OrganizationUnitPosition
        {
            OrganizationUnitId = catalogs.Unit.Id,
            PositionId = catalogs.Position.Id
        };
        db.OrganizationUnitPositions.Add(pair);
        await db.SaveChangesAsync();
        db.PersonOrganizationalAssignments.Add(new PersonOrganizationalAssignment
        {
            PersonId = person.Id,
            OrganizationUnitPositionId = pair.Id,
            ValidFrom = DateTimeOffset.UtcNow.AddDays(-1)
        });
        await db.SaveChangesAsync();

        var impact = new RecordingAccessImpactService(db) { FailReconciliation = true };
        var service = new FormalOrganizationRelationshipLifecycleService(
            db,
            new NoOpAuditWriter(),
            new StubAccessChangeTaskService(ActionExecutionModes.Immediate),
            new AccessImpactPopulationQuery(db),
            impact);

        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => service.DeletePositionLaborRoleByInternalIdAsync(catalogs.PositionLaborRole.Id));

        Assert.Contains("No se pudo registrar la reconciliación", failure.Message);
        Assert.Empty(impact.ReconciledPersonIds);
        Assert.True(await db.PositionLaborRoles.IgnoreQueryFilters()
            .AnyAsync(x => x.Id == catalogs.PositionLaborRole.Id && !x.IsDeleted));
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
        Assert.Empty(await db.AccessChangeEntitySnapshots.ToArrayAsync());
    }

    [Fact]
    public async Task GovernedAdditionalLaborRoleRemovalKeepsAccessUntilWorkerAppliesRevocation()
    {
        await using var db = CreateDatabase();
        var catalogs = await SeedCatalogsAsync(db);
        var person = await SeedPersonAsync(db);
        var assignment = new PersonAdditionalLaborRoleAssignment
        {
            PersonId = person.Id,
            LaborRoleId = catalogs.LaborRole.Id,
            ValidFrom = DateTimeOffset.UtcNow.AddDays(-10),
            AssignmentReason = "Prueba de baja gobernada",
            RowVersion = new byte[8]
        };
        db.PersonAdditionalLaborRoleAssignments.Add(assignment);
        await db.SaveChangesAsync();

        var tasks = new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService());
        var impact = new RecordingAccessImpactService(db);
        var service = new FormalOrganizationRelationshipLifecycleService(
            db,
            new NoOpAuditWriter(),
            tasks,
            new AccessImpactPopulationQuery(db),
            impact);

        var response = await service.DeletePersonAdditionalLaborRoleAssignmentByInternalIdAsync(assignment.Id);

        Assert.Equal(UseCaseHttpStatus.Created, response.Status);
        Assert.True(await db.PersonAdditionalLaborRoleAssignments.AnyAsync(x => x.Id == assignment.Id));
        Assert.Equal(0, impact.RemovalCount);
        var lifecycleTask = await db.ExecutionQueueItems.SingleAsync(x =>
            x.JobType == ExecutionQueueTypes.FormalOrganizationLifecycle
            && x.EntityType == ModelActionExecutionPolicies.PersonAdditionalLaborRoleAssignmentEntityType
            && x.EntityId == assignment.Id);

        var approvedScope = PolicyAccessReconciliationCheckpoint.Read(lifecycleTask.ResultJson)!.PersonScopes[person.Id];
        Assert.Empty(approvedScope.TechnicalPermissionIds);
        // Prueba de lógica del alcance: una composición posterior no amplía la baja ya aprobada.
        var application = new BusinessApplication { Code = "APP-ADDITIONAL", Name = "Aplicación posterior" };
        var platform = new TechnicalPlatform { Code = "PLATFORM-ADDITIONAL", Name = "Plataforma posterior" };
        db.AddRange(application, platform);
        await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = "CONNECTION-ADDITIONAL", Name = "Conexión", TechnicalPlatformId = platform.Id };
        db.Add(connection);
        await db.SaveChangesAsync();
        var connector = new Connector { Code = "CONNECTOR-ADDITIONAL", Name = "Conector", TechnicalConnectionId = connection.Id };
        var resource = new TechnicalAccessResource { Code = "RESOURCE-ADDITIONAL",};
        db.AddRange(connector, resource);
        await db.SaveChangesAsync();
        var permission = new TechnicalPermission { Code = "PERMISSION-ADDITIONAL", Name = "Permiso posterior",
            BusinessApplicationId = application.Id, ConnectorId = connector.Id, TechnicalAccessResourceId = resource.Id, Action = "Use" };
        db.Add(permission);
        await db.SaveChangesAsync();
        db.Add(new LaborRoleTechnicalPermissionRequirement { LaborRoleId = catalogs.LaborRole.Id, TechnicalPermissionId = permission.Id });
        await db.SaveChangesAsync();
        lifecycleTask.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        await service.ApplyDeletePersonAdditionalLaborRoleAssignmentByInternalIdAsync(
            assignment.Id,
            lifecycleTask.Id);

        Assert.Equal(1, impact.RemovalCount);
        Assert.NotNull(impact.RemovalScope);
        Assert.Equal(JsonSerializer.Serialize(approvedScope), JsonSerializer.Serialize(impact.RemovalScope));
        Assert.DoesNotContain(permission.Id, impact.RemovalScope.TechnicalPermissionIds);
        Assert.False(await db.PersonAdditionalLaborRoleAssignments.IgnoreQueryFilters().AnyAsync(x => x.Id == assignment.Id));
        await service.ApplyDeletePersonAdditionalLaborRoleAssignmentByInternalIdAsync(assignment.Id, lifecycleTask.Id);
        Assert.Equal(1, impact.RemovalCount);
    }

    private static FormalOrganizationLifecycleService CreateService(
        SataxisDbContext db,
        IAccessChangeTaskApplicationService tasks
    )
    {
        return new(db, new NoOpAuditWriter(), new RelationshipPublicBoundaryService(db), tasks);
    }

    private static SataxisDbContext CreateDatabase()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase("formal-organization-catalog-lifecycle-" + Guid.NewGuid().ToString("N"))
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        var db = new SataxisDbContext(options);
        db.Database.EnsureCreated();
        return db;
    }

    private static ExecutionQueueItemDto CreateQueueItemDto(
        ExecutionQueueItem item,
        int attempts = 1,
        long progressCurrent = 0,
        long progressTotal = 53,
        string? resultJson = null
    )
    {
        return new(
            item.Id,
            item.PublicId,
            item.QueueName,
            item.JobType,
            item.OperationType,
            item.OperationVersion,
            ExecutionQueueStatuses.Running,
            item.Priority,
            item.PriorityWeight,
            item.PayloadJson,
            item.RequestSource,
            item.EntityType,
            item.EntityId,
            item.EntitySequence,
            item.PredecessorExecutionQueueItemId,
            item.ParentExecutionQueueItemId,
            item.CorrelationId,
            item.AvailableAt,
            DateTimeOffset.UtcNow,
            null,
            DateTimeOffset.UtcNow.AddMinutes(10),
            "worker-prueba-poblacion",
            attempts,
            item.MaxAttempts,
            DateTimeOffset.UtcNow,
            0,
            progressCurrent,
            progressTotal,
            string.Empty,
            null,
            string.Empty,
            string.Empty,
            null,
            false,
            null,
            string.Empty,
            false,
            null,
            string.Empty,
            resultJson ?? item.ResultJson,
            string.Empty);
    }

    private static async Task<Person> SeedPersonAsync(SataxisDbContext db)
    {
        var person = new Person
        {
            EmployeeNumber = "PERSON-DELETE-TEST",
            FirstName = "Persona",
            LastName = "Eliminable",
            Email = "persona.eliminable@example.test",
            EmploymentType = "Employee",
            EmploymentStatus = "Active",
            HireDate = new DateTimeOffset(2024, 1, 15, 0, 0, 0, TimeSpan.Zero),
            Notes = "Persona para pruebas"
        };
        db.Persons.Add(person);
        await db.SaveChangesAsync();
        return person;
    }

    private static async Task<(OrganizationUnitType Type, CostCenter CostCenter, OrganizationUnit Unit, Position Position, LaborRole LaborRole, PositionLaborRole PositionLaborRole)> SeedCatalogsAsync(SataxisDbContext db)
    {
        var company = new Company
        {
            Code = "COMPANY-TEST",
            Name = "Empresa de prueba",
            LegalName = "Empresa de prueba"
        };
        db.Companies.Add(company);
        await db.SaveChangesAsync();

        var type = new OrganizationUnitType
        {
            CompanyId = company.Id,
            Code = "TYPE-TEST",
            Name = "Tipo de prueba",
            Description = "Tipo para pruebas",
            Status = "Active"
        };
        var unitType = new OrganizationUnitType
        {
            CompanyId = company.Id,
            Code = "UNIT-TYPE-TEST",
            Name = "Tipo para unidad",
            Description = "Tipo independiente para la unidad de prueba",
            Status = "Active"
        };
        var costCenter = new CostCenter
        {
            CompanyId = company.Id,
            Code = "CC-TEST",
            Name = "Centro de prueba",
            Status = "Active"
        };
        var position = new Position
        {
            Code = "POSITION-TEST",
            Name = "Posición de prueba",
            Description = "Posición para pruebas",
            Status = "Active"
        };
        var laborRole = new LaborRole
        {
            Code = "LABOR-ROLE-TEST",
            Name = "Rol laboral de prueba",
            Description = "Rol para pruebas",
            Status = "Active"
        };
        var linkedLaborRole = new LaborRole
        {
            Code = "LINKED-LABOR-ROLE-TEST",
            Name = "Rol laboral relacionado",
            Description = "Rol usado por la posición de prueba",
            Status = "Active"
        };
        db.AddRange(type, unitType, costCenter, position, laborRole, linkedLaborRole);
        await db.SaveChangesAsync();
        var unit = new OrganizationUnit
        {
            CompanyId = company.Id,
            OrganizationUnitTypeId = unitType.Id,
            Code = "UNIT-TEST",
            RowVersion = new byte[8],
            Name = "Unidad de prueba",
            Description = "Unidad para pruebas",
            Status = "Active"
        };
        var positionLaborRole = new PositionLaborRole
        {
            PositionId = position.Id,
            LaborRoleId = linkedLaborRole.Id,
            Status = "Active"
        };
        db.AddRange(unit, positionLaborRole);
        await db.SaveChangesAsync();
        return (type, costCenter, unit, position, laborRole, positionLaborRole);
    }

    private sealed class StubAccessChangeTaskService(string mode) : IAccessChangeTaskApplicationService
    {
        public List<PrepareEntityAccessChangeTaskRequest> Requests { get; } = new();

        public Task<string> ResolveActionExecutionModeAsync(
            string entityType,
            string operationType,
            CancellationToken cancellationToken = default
        )
        {
            return Task.FromResult(mode);
        }
        public Task<UseCaseResponse> PrepareEntityAsync(
            PrepareEntityAccessChangeTaskRequest request,
            CancellationToken cancellationToken = default
        )
        {
            Requests.Add(request);
            return Task.FromResult(UseCaseResponse.Created(new { queued = true }));
        }
        public Task<AccessChangeOperationalPage> ListAsync(
            int page,
            int pageSize,
            string? search,
            string? status,
            CancellationToken cancellationToken = default,
            string? sortBy = null,
            string? sortDir = null
        )
        {
            throw new NotSupportedException();
        }

        public Task<AccessChangeOperationalPage> ListAsync(
            int page,
            int pageSize,
            string? search,
            string? status,
            string? entityType,
            CancellationToken cancellationToken = default,
            string? sortBy = null,
            string? sortDir = null,
            long[]? reportEntityIds = null
        )
        {
            return ListAsync(page, pageSize, search, status, cancellationToken, sortBy, sortDir);
        }

        public Task<AccessChangeTaskDto?> GetByIdAsync(
            Guid id,
            CancellationToken cancellationToken = default
        )
        {
            throw new NotSupportedException();
        }
        public Task<OperationReasonMode> GetGeneralOperationReasonModeAsync(CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<ActionGovernanceSettingsDto> GetActionGovernanceSettingsAsync(CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException();
        }
        public Task<UseCaseResponse> UpdateActionGovernanceSettingsAsync(
            PutActionGovernanceSettingsRequest request,
            CancellationToken cancellationToken = default
        )
        {
            throw new NotSupportedException();
        }
        public Task<UseCaseResponse> PatchActionGovernanceSettingsAsync(System.Text.Json.JsonElement payload, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<ActionGovernancePolicyDto> CreateActionGovernancePolicyAsync(
            SaveActionGovernancePolicyRequest request,
            CancellationToken cancellationToken = default
        )
        {
            throw new NotSupportedException();
        }
        public Task<UseCaseResponse> UpdateActionGovernancePolicyAsync(
            Guid policyId,
            PutActionGovernancePolicyRequest request,
            CancellationToken cancellationToken = default
        )
        {
            throw new NotSupportedException();
        }
        public Task<UseCaseResponse> PatchActionGovernancePolicyAsync(Guid policyId, System.Text.Json.JsonElement payload, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<ActionGovernancePolicyDto> ActivateActionGovernancePolicyAsync(
            Guid policyId,
            CancellationToken cancellationToken = default
        )
        {
            throw new NotSupportedException();
        }
        public Task<ActionGovernancePolicyDto> DeactivateActionGovernancePolicyAsync(
            Guid policyId,
            CancellationToken cancellationToken = default
        )
        {
            throw new NotSupportedException();
        }
        public Task DeleteActionGovernancePolicyAsync(
            Guid policyId,
            CancellationToken cancellationToken = default,
            string? operationReason = null
        )
        {
            throw new NotSupportedException();
        }
        public Task<UseCaseResponse> ApproveAsync(
            Guid taskId,
            AccessChangeApprovalDecisionRequest? request = null,
            CancellationToken cancellationToken = default
        )
        {
            throw new NotSupportedException();
        }
        public Task<UseCaseResponse> RejectAsync(
            Guid taskId,
            AccessChangeApprovalDecisionRequest request,
            CancellationToken cancellationToken = default
        )
        {
            throw new NotSupportedException();
        }
        public Task<UseCaseResponse> UpdatePersonByInternalIdAsync(
            long internalPersonId,
            Person person,
            CancellationToken cancellationToken = default,
            IReadOnlyList<string>? requestedProperties = null,
            string? operationReason = null,
            string? linkedUserAction = null,
            bool canManageLinkedUser = false
        )
        {
            throw new NotSupportedException();
        }
        public Task<UseCaseResponse> RevertAsync(
            Guid taskId,
            CancellationToken cancellationToken = default
        )
        {
            throw new NotSupportedException();
        }
        public Task<UseCaseResponse> ApplyNowAsync(
            AccessChangeTaskSelectionRequest request,
            CancellationToken cancellationToken = default
        )
        {
            throw new NotSupportedException();
        }
        public Task<UseCaseResponse> ScheduleAsync(
            ScheduleAccessChangeTaskRequest request,
            CancellationToken cancellationToken = default
        )
        {
            throw new NotSupportedException();
        }
        public Task<UseCaseResponse> RetryDispatchAsync(
            Guid taskId,
            CancellationToken cancellationToken = default, string? operationReason = null
        )
        {
            throw new NotSupportedException();
        }
    }

    private sealed class RecordingQueueRuntime : IExecutionQueueJobRuntime
    {
        public List<QueueProgressUpdate> Progress { get; } = new();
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
            Progress.Add(new QueueProgressUpdate(percent, current, total, message, checkpointToken));
            return Task.CompletedTask;
        }

        public Task EnsureCanContinueAsync(CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }
    }

    private sealed record QueueProgressUpdate(
        int? Percent,
        long? Current,
        long? Total,
        string Message,
        string? CheckpointToken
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

    private sealed class RecordingAccessImpactService(SataxisDbContext db) : IAccessImpactService
    {
        private bool _failedConfiguredPerson;
        public int RemovalCount { get; private set; }
        public PolicyAccessReconciliationScope? RemovalScope { get; private set; }
        public List<long> ReconciledPersonIds { get; } = new();
        public bool FailReconciliation { get; init; }
        public long? FailOncePersonId { get; init; }

        public Task<AccessImpactResultDto?> AssignLaborRoleAsync(
            Guid personId,
            Guid laborRoleId,
            AccessImpactRequest request,
            CancellationToken cancellationToken = default
        )
        {
            throw new NotSupportedException();
        }
        public Task<AccessImpactResultDto?> AssignLaborRoleByInternalIdAsync(
            long internalPersonId,
            long internalLaborRoleId,
            AccessImpactRequest request,
            CancellationToken cancellationToken = default
        )
        {
            throw new NotSupportedException();
        }
        public Task<AccessImpactResultDto?> RemoveLaborRoleAssignmentAsync(
            Guid personId,
            Guid assignmentId,
            AccessImpactRequest request,
            CancellationToken cancellationToken = default
        )
        {
            throw new NotSupportedException();
        }
        public async Task<AccessImpactResultDto?> RemoveLaborRoleAssignmentByInternalIdAsync(
            long internalPersonId,
            long internalAssignmentId,
            AccessImpactRequest request,
            CancellationToken cancellationToken = default
        )
        {
            RemovalCount++;
            RemovalScope = request.ReconciliationScope;
            Assert.True(await db.PersonAdditionalLaborRoleAssignments.IgnoreQueryFilters()
                .AnyAsync(x => x.Id == internalAssignmentId && x.PersonId == internalPersonId, cancellationToken));
            await db.HardDeleteAsync<PersonAdditionalLaborRoleAssignment>(new[] { internalAssignmentId }, cancellationToken);
            return new AccessImpactResultDto(
                true,
                "Baja aplicada.",
                Array.Empty<AccessImpactOperationDto>(),
                new Dictionary<string, object?>());
        }
        public Task<AccessImpactResultDto?> ApplyPositionModelAsync(
            Guid personId,
            Guid? positionId,
            AccessImpactRequest request,
            CancellationToken cancellationToken = default
        )
        {
            throw new NotSupportedException();
        }
        public Task<AccessImpactResultDto?> ApplyPositionModelByInternalIdAsync(
            long internalPersonId,
            long? internalPositionId,
            AccessImpactRequest request,
            CancellationToken cancellationToken = default
        )
        {
            throw new NotSupportedException();
        }
        public async Task<AccessImpactResultDto?> ReconcilePersonAccessByInternalIdAsync(
            long internalPersonId,
            AccessImpactRequest request,
            CancellationToken cancellationToken = default
        )
        {
            ReconciledPersonIds.Add(internalPersonId);
            Assert.True(request.Execute);
            Assert.False(request.DryRun);
            Assert.False(
                await db.PositionLaborRoles.IgnoreQueryFilters().AnyAsync(cancellationToken)
                && await db.OrganizationUnitPositionLaborRoles.IgnoreQueryFilters().AnyAsync(cancellationToken),
                "La reconciliación debe ver fuera del modelo al menos la relación que se está retirando.");
            var shouldFail = FailReconciliation
                || (!_failedConfiguredPerson && FailOncePersonId == internalPersonId);
            if (FailOncePersonId == internalPersonId)
            {
                _failedConfiguredPerson = true;
            }
            return new AccessImpactResultDto(
                !shouldFail,
                shouldFail ? "Falló la reconciliación simulada." : "Reconciliación aplicada.",
                Array.Empty<AccessImpactOperationDto>(),
                new Dictionary<string, object?>());
        }
        public Task ApplyLaborRoleModelChangeByInternalIdAsync(
            long internalLaborRoleId,
            string afterJson,
            long? internalExecutionQueueItemId,
            CancellationToken cancellationToken = default
        )
        {
            throw new NotSupportedException();
        }
        public Task<IReadOnlyList<long>> ApplyAgileStructureRoleConfigurationChangeByInternalIdAsync(
            long internalAgileStructureRoleConfigurationId,
            string afterJson,
            long? internalExecutionQueueItemId,
            CancellationToken cancellationToken = default
        )
        {
            throw new NotSupportedException();
        }
        public Task ApplyAgileRoleChangeByInternalIdAsync(
            long internalAgileRoleId,
            string afterJson,
            long? internalExecutionQueueItemId,
            CancellationToken cancellationToken = default
        )
        {
            throw new NotSupportedException();
        }
        public Task ApplyAgileStructureChangeByInternalIdAsync(
            string structureType,
            long internalStructureId,
            string afterJson,
            long? internalExecutionQueueItemId,
            CancellationToken cancellationToken = default
        )
        {
            throw new NotSupportedException();
        }
        public Task ApplyPersonAgileLifecycleByInternalIdAsync(
            long internalPersonId,
            string action,
            long? internalExecutionQueueItemId,
            CancellationToken cancellationToken = default
        )
        {
            throw new NotSupportedException();
        }
        public Task<AccessImpactResultDto?> ApplyPersonAgileRoleAssignmentByInternalIdAsync(
            long internalAssignmentId,
            AccessImpactRequest request,
            CancellationToken cancellationToken = default
        )
        {
            throw new NotSupportedException();
        }
        public Task<AccessImpactResultDto?> RemovePersonAgileRoleAssignmentByInternalIdAsync(
            long internalAssignmentId,
            AccessImpactRequest request,
            CancellationToken cancellationToken = default
        )
        {
            throw new NotSupportedException();
        }
        public Task<AutomatedRemediationResultDto?> ExecuteAccessRemediationTaskByInternalIdAsync(
            long internalAccessRemediationTaskId,
            AutomatedRemediationRequest request,
            CancellationToken cancellationToken = default
        )
        {
            throw new NotSupportedException();
        }
    }

    private sealed class TestCurrentSysUserService : ICurrentSysUserService
    {
        public Guid? SysUserPublicId => null;
        public string Username => "prueba-ciclo-vida-catalogos";
        public IReadOnlyList<string> Roles => Array.Empty<string>();
        public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba automatizada";
        public string CorrelationId => "formal-catalog-lifecycle-test";
        public string RequestPath => "/tests/formal-catalog-lifecycle";
        public string HttpMethod => "DELETE";
    }
}
