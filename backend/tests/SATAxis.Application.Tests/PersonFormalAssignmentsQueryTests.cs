using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed partial class PersonFormalAssignmentsQueryTests
{
    [Fact]
    public async Task CombinedSnapshotPreservesEffectiveRowsAndExposesBothGovernedFamilies()
    {
        await using var db = CreateDatabase();
        var seeded = await SeedAsync(db);
        var organizationParent = new ExecutionQueueItem
        {
            QueueName = "iam-access",
            JobType = ExecutionQueueTypes.FormalOrganizationLifecycle,
            OperationType = ExecutionOperationTypes.Delete,
            EntityType = ModelActionExecutionPolicies.PersonOrganizationalAssignmentEntityType,
            EntityId = seeded.OrganizationalAssignment.Id,
            Status = ExecutionQueueStatuses.Completed
        };
        var laborRoleTask = new ExecutionQueueItem
        {
            QueueName = "iam-access",
            JobType = ExecutionQueueTypes.FormalOrganizationLifecycle,
            OperationType = ExecutionOperationTypes.Delete,
            EntityType = ModelActionExecutionPolicies.PersonAdditionalLaborRoleAssignmentEntityType,
            EntityId = seeded.LaborRoleAssignment.Id,
            Status = ExecutionQueueStatuses.Queued
        };
        db.ExecutionQueueItems.AddRange(organizationParent, laborRoleTask);
        await db.SaveChangesAsync();
        db.ExecutionQueueItems.Add(new ExecutionQueueItem
        {
            QueueName = "platform-remediation",
            JobType = ExecutionQueueTypes.RevokePermission,
            OperationType = ExecutionOperationTypes.Revoke,
            EntityType = nameof(AccessRemediationTask),
            EntityId = 9001,
            ParentExecutionQueueItemId = organizationParent.Id,
            Status = ExecutionQueueStatuses.Running
        });
        await db.SaveChangesAsync();

        var service = new PersonWorkspaceQueryService(db, null!);
        var response = await service.GetFormalAssignmentsAsync(seeded.Person.PublicId);

        Assert.Equal(UseCaseHttpStatus.Ok, response.Status);
        var snapshot = Assert.IsType<PersonFormalAssignmentsResponse>(response.Value);
        Assert.Equal(seeded.Person.PublicId, snapshot.PersonId);
        var organizational = Assert.Single(snapshot.OrganizationalAssignments);
        Assert.Equal(seeded.OrganizationalAssignment.PublicId, organizational.Id);
        Assert.Equal("Vigente", organizational.Status);
        Assert.Null(organizational.DeletionTaskId);
        var organizationalOperation = Assert.Single(organizational.GovernedOperations);
        Assert.True(organizationalOperation.Applied);
        Assert.Equal(1, organizationalOperation.ChildSummary.Active);

        var laborRole = Assert.Single(snapshot.LaborRoleAssignments);
        Assert.Equal(seeded.LaborRoleAssignment.PublicId, laborRole.Id);
        Assert.Equal(laborRoleTask.PublicId, laborRole.DeletionTaskId);
        Assert.Equal(laborRoleTask.PublicId, Assert.Single(laborRole.GovernedOperations).TaskId);
        Assert.DoesNotContain(snapshot.LaborRoleAssignments, item => item.Id == seeded.FutureLaborRoleAssignment.PublicId);

        var child = await db.ExecutionQueueItems.SingleAsync(item => item.ParentExecutionQueueItemId == organizationParent.Id);
        child.Status = ExecutionQueueStatuses.Failed;
        await db.SaveChangesAsync();
        var finished = Assert.IsType<PersonFormalAssignmentsResponse>((await service.GetFormalAssignmentsAsync(seeded.Person.PublicId)).Value);
        var assignment = Assert.Single(finished.OrganizationalAssignments);
        Assert.Empty(assignment.GovernedOperations);
        var history = Assert.IsType<GovernedOperationHistoryPage>((await service.GetOrganizationalAssignmentHistoryAsync(
            seeded.Person.PublicId, assignment.Id, new())).Value);
        var result = Assert.Single(history.Items);
        Assert.Equal(organizationParent.PublicId, result.TaskId);
        Assert.Equal(1, result.ChildSummary.Failed);
        Assert.Equal(ExecutionQueueStatuses.Failed, child.Status);
    }

    [Fact]
    public async Task ExistingDetailEndpointsReuseTheSameCommonGovernedContract()
    {
        await using var db = CreateDatabase();
        var seeded = await SeedAsync(db);
        var task = new ExecutionQueueItem
        {
            QueueName = "iam-access",
            JobType = ExecutionQueueTypes.AccessModelReconciliation,
            OperationType = ExecutionOperationTypes.AssignRelation,
            EntityType = ModelActionExecutionPolicies.PersonOrganizationalAssignmentEntityType,
            EntityId = seeded.OrganizationalAssignment.Id,
            Status = ExecutionQueueStatuses.Running
        };
        db.ExecutionQueueItems.Add(task);
        await db.SaveChangesAsync();

        var service = new PersonWorkspaceQueryService(db, null!);
        var organizationalResponse = await service.GetOrganizationalAssignmentDetailsAsync(seeded.Person.PublicId);
        var laborRoleResponse = await service.GetLaborRoleDetailsAsync(seeded.Person.PublicId);

        var organizational = Assert.Single(
            Assert.IsAssignableFrom<IReadOnlyList<PersonOrganizationalAssignmentDetailItem>>(
                organizationalResponse.Value));
        Assert.Equal(task.PublicId, Assert.Single(organizational.GovernedOperations).TaskId);
        Assert.Null(organizational.DeletionTaskId);
        var laborRole = Assert.Single(
            Assert.IsAssignableFrom<IReadOnlyList<PersonAdditionalLaborRoleAssignmentDetailItem>>(
                laborRoleResponse.Value));
        Assert.Null(laborRole.DeletionTaskId);
    }

    [Fact]
    public async Task AdditionalLaborRolePublicBoundaryExposesTheCommonSummaryWithoutInternalIds()
    {
        await using var db = CreateDatabase();
        var seeded = await SeedAsync(db);
        var task = new ExecutionQueueItem
        {
            QueueName = "iam-access",
            JobType = ExecutionQueueTypes.FormalOrganizationLifecycle,
            OperationType = ExecutionOperationTypes.Delete,
            EntityType = ModelActionExecutionPolicies.PersonAdditionalLaborRoleAssignmentEntityType,
            EntityId = seeded.LaborRoleAssignment.Id,
            Status = ExecutionQueueStatuses.Paused
        };
        db.ExecutionQueueItems.Add(task);
        await db.SaveChangesAsync();

        var response = await new RelationshipPublicBoundaryService(db)
            .ToResponseAsync(seeded.LaborRoleAssignment);

        Assert.Equal(seeded.LaborRoleAssignment.PublicId, response.Id);
        Assert.Equal(task.PublicId, response.DeletionTaskId);
        Assert.Equal(task.PublicId, Assert.Single(response.GovernedOperations).TaskId);
        Assert.DoesNotContain(response.GetType().GetProperties(), property =>
            property.Name.Contains("Internal", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task CombinedSnapshotHandlesLargeCollectionsWithoutPerRowGovernanceReads()
    {
        await using var db = CreateDatabase();
        var seeded = await SeedAsync(db);
        var assignments = Enumerable.Range(1, 120).Select(index => new PersonOrganizationalAssignment
        {
            PersonId = seeded.Person.Id,
            OrganizationUnitPositionId = seeded.Pair.Id,
            ValidFrom = DateTimeOffset.UtcNow.AddDays(-index - 1),
            ValidTo = DateTimeOffset.UtcNow.AddDays(-index),
            ClosureReason = PersonOrganizationalAssignmentClosureReasons.Movement,
            AssignmentSource = "Prueba de población"
        }).ToArray();
        db.PersonOrganizationalAssignments.AddRange(assignments);
        await db.SaveChangesAsync();
        var parents = assignments.Select(assignment => new ExecutionQueueItem
        {
            QueueName = "iam-access",
            JobType = ExecutionQueueTypes.FormalOrganizationLifecycle,
            OperationType = ExecutionOperationTypes.Delete,
            EntityType = ModelActionExecutionPolicies.PersonOrganizationalAssignmentEntityType,
            EntityId = assignment.Id,
            Status = ExecutionQueueStatuses.Completed
        }).ToArray();
        db.ExecutionQueueItems.AddRange(parents);
        await db.SaveChangesAsync();
        db.ExecutionQueueItems.AddRange(parents.Select(parent => new ExecutionQueueItem
        {
            JobType = ExecutionQueueTypes.RevokePermission,
            ParentExecutionQueueItemId = parent.Id,
            Status = ExecutionQueueStatuses.Failed,
            ErrorMessage = "Fallo de acceso terminal de prueba"
        }));
        await db.SaveChangesAsync();

        var response = await new PersonWorkspaceQueryService(db, null!)
            .GetFormalAssignmentsAsync(seeded.Person.PublicId);

        var snapshot = Assert.IsType<PersonFormalAssignmentsResponse>(response.Value);
        Assert.Equal(121, snapshot.OrganizationalAssignments.Count);
        Assert.All(snapshot.OrganizationalAssignments, item => Assert.Empty(item.GovernedOperations));
        var historical = snapshot.OrganizationalAssignments.First(item => item.Id != seeded.OrganizationalAssignment.PublicId);
        var history = Assert.IsType<GovernedOperationHistoryPage>((await new PersonWorkspaceQueryService(db, null!)
            .GetOrganizationalAssignmentHistoryAsync(seeded.Person.PublicId, historical.Id, new())).Value);
        var item = Assert.Single(history.Items);
        Assert.Equal(ExecutionQueueStatuses.Completed, item.Status); Assert.Equal(1, item.ChildSummary.Failed);
    }

    private static SataxisDbContext CreateDatabase()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase("person-formal-assignments-" + Guid.NewGuid().ToString("N"))
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        var db = new SataxisDbContext(options);
        db.Database.EnsureCreated();
        return db;
    }

    private static async Task<SeededFormalAssignments> SeedAsync(SataxisDbContext db)
    {
        var unitType = new OrganizationUnitType
        {
            Code = "TYPE-PERSON",
            Name = "Tipo de Persona",
            Status = "Active"
        };
        db.OrganizationUnitTypes.Add(unitType);
        await db.SaveChangesAsync();
        var unit = new OrganizationUnit
        {
            Code = "UNIT-PERSON",
            Name = "Unidad de Persona",
            OrganizationUnitTypeId = unitType.Id,
            Status = "Active"
        };
        var position = new Position
        {
            Code = "POSITION-PERSON",
            Name = "Posición de Persona",
            Criticality = "Media",
            Status = "Active"
        };
        var role = new LaborRole
        {
            Code = "ROLE-PERSON",
            Name = "Rol adicional",
            Criticality = "Media",
            Status = "Active"
        };
        var person = new Person
        {
            EmployeeNumber = "PERSON-FORMAL-001",
            FirstName = "Persona",
            LastName = "Formal",
            EmploymentStatus = "Active"
        };
        db.AddRange(unit, position, role, person);
        await db.SaveChangesAsync();
        var pair = new OrganizationUnitPosition
        {
            OrganizationUnitId = unit.Id,
            PositionId = position.Id
        };
        db.OrganizationUnitPositions.Add(pair);
        await db.SaveChangesAsync();
        var organizationalAssignment = new PersonOrganizationalAssignment
        {
            PersonId = person.Id,
            OrganizationUnitPositionId = pair.Id,
            IsPrimary = true,
            ValidFrom = DateTimeOffset.UtcNow.AddDays(-1),
            AssignmentSource = "Manual"
        };
        db.PersonOrganizationalAssignments.Add(organizationalAssignment);
        await db.SaveChangesAsync();
        var laborRoleAssignment = new PersonAdditionalLaborRoleAssignment
        {
            PersonId = person.Id,
            LaborRoleId = role.Id,
            PersonOrganizationalAssignmentId = organizationalAssignment.Id,
            ValidFrom = DateTimeOffset.UtcNow.AddHours(-1),
            Status = "Active",
            AssignmentSource = "Manual"
        };
        var futureLaborRoleAssignment = new PersonAdditionalLaborRoleAssignment
        {
            PersonId = person.Id,
            LaborRoleId = role.Id,
            ValidFrom = DateTimeOffset.UtcNow.AddDays(1),
            Status = "Active",
            AssignmentSource = "Programada"
        };
        db.PersonAdditionalLaborRoleAssignments.AddRange(laborRoleAssignment, futureLaborRoleAssignment);
        await db.SaveChangesAsync();
        return new SeededFormalAssignments(
            person,
            pair,
            organizationalAssignment,
            laborRoleAssignment,
            futureLaborRoleAssignment);
    }

    private sealed record SeededFormalAssignments(
        Person Person,
        OrganizationUnitPosition Pair,
        PersonOrganizationalAssignment OrganizationalAssignment,
        PersonAdditionalLaborRoleAssignment LaborRoleAssignment,
        PersonAdditionalLaborRoleAssignment FutureLaborRoleAssignment
    );
}
