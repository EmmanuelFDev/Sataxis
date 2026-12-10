using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class OrganizationPendingOperationsTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RelatedJointProposalRequiresItsEntireScopeToBelongToTheAdministrationContext(bool includesPersonOperation)
    {
        await using var db = Database();
        var user = new SysUser { Username = "context-user", Email = "context@example.test", DisplayName = "Usuario de prueba" };
        var role = new SysRole { Code = "CONTEXT", Name = "Rol del Sistema" };
        var group = new SysGroup { Code = "GROUP", Name = "Grupo", GroupSource = SysGroupSources.Internal };
        db.AddRange(user, role, group); await db.SaveChangesAsync();
        var scopes = new[] { new ModelChangePolicyScope(nameof(SysUser), ExecutionOperationTypes.UpdateSystemRoles),
            new ModelChangePolicyScope(nameof(SysUser), includesPersonOperation ? ExecutionOperationTypes.Deactivate : ExecutionOperationTypes.UpdateSystemGroups) };
        var task = await Proposal(db, nameof(SysUser), user.Id,
            new { SysRoleIds = Array.Empty<Guid>(), SysGroupIds = Array.Empty<Guid>(), Status = "Active" },
            new { SysRoleIds = new[] { role.PublicId }, SysGroupIds = includesPersonOperation ? [] : new[] { group.PublicId },
                Status = includesPersonOperation ? "Inactive" : "Active" });
        task.JobType = ExecutionQueueTypes.OperationalCatalogLifecycle;
        task.OperationType = ExecutionOperationTypes.UpdateSystemRoles;
        task.PayloadJson = JsonSerializer.Serialize(new { entityType = nameof(SysUser),
            operationTypes = scopes.Select(scope => scope.OperationType).ToArray(),
            approvalRequirements = scopes.Select(scope => new ModelChangeApprovalRequirement(scope.OperationType,
                Guid.NewGuid(), "Política", null, "Governed", 1, false, [new() { UserId = Guid.NewGuid() }])).ToArray() },
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();

        var operation = Assert.Single(Assert.Single(await States(db, role)).PendingOperations);
        Assert.Equal(task.PublicId, operation.TaskId);
        Assert.Equal(scopes.Length, operation.OperationApprovals.Count);
        Assert.Equal(!includesPersonOperation, operation.CanManageFromContext);
        Assert.True(Assert.Single(Assert.Single(await States(db, user)).PendingOperations).CanManageFromContext);
    }

    [Theory]
    [InlineData("AgileTribe")]
    [InlineData("AgileSquad")]
    [InlineData("AgileChapter")]
    [InlineData("AgileGuild")]
    public void AgileContextRecognizesCanonicalBusinessScopesWithoutAllowingTheRoleLifecycle(string context)
    {
        var root = Pending(nameof(AgileStructureRoleConfiguration), 11);
        ModelChangeApprovalRequirement Requirement(string operation) => new(operation, Guid.NewGuid(), "Política", null,
            "Governed", 0, false, [], nameof(AgileRole));
        Assert.True(PendingOperationContextPolicy.CanManageRelated(context, 12, root,
            [Requirement("ActivateStructureRole")]));
        Assert.True(PendingOperationContextPolicy.CanManageRelated(context, 12, root,
            [Requirement("ActivateStructureRole"), Requirement("UpdateStructureRoleValidity")]));
        Assert.False(PendingOperationContextPolicy.CanManageRelated(context, 12, root,
            [Requirement("ActivateStructureRole"), Requirement(ExecutionOperationTypes.Deactivate)]));
        var assignmentScope = ModelBusinessActionCatalog.CanonicalScope(context, "AssignIdentity");
        var assignment = Pending(nameof(PersonAgileRoleAssignment), 13);
        var assignmentRequirement = new ModelChangeApprovalRequirement(assignmentScope.OperationType, Guid.NewGuid(), "Política", null,
            "Governed", 0, false, [], assignmentScope.EntityType);
        Assert.True(PendingOperationContextPolicy.CanManageRelated(context, 12, assignment, [assignmentRequirement]));
        Assert.True(PendingOperationContextPolicy.CanManageRelated(nameof(AgileStructureRoleConfiguration), 11, assignment, [assignmentRequirement]));
    }

    [Fact]
    public async Task LaborRoleCatalogKeepsDefinitionAndCompositionButNotPersonalOrPositionAssignments()
    {
        await using var db = Database();
        var data = await Seed(db);
        var technical = new TechnicalRole { Code = "TECH", Name = "Rol técnico" };
        var assignment = new PersonAdditionalLaborRoleAssignment { PersonId = data.Person.Id, LaborRoleId = data.Role.Id };
        var positionLink = new PositionLaborRole { PositionId = data.Position.Id, LaborRoleId = data.Role.Id };
        db.AddRange(technical, assignment, positionLink);
        await db.SaveChangesAsync();
        var composition = new LaborRoleTechnicalRoleRequirement { LaborRoleId = data.Role.Id, TechnicalRoleId = technical.Id };
        db.Add(composition); await db.SaveChangesAsync();
        var own = Pending(nameof(LaborRole), data.Role.Id);
        own.OperationType = ExecutionOperationTypes.Activate;
        var personal = Pending(nameof(PersonAdditionalLaborRoleAssignment), assignment.Id);
        var linkTask = Pending(nameof(PositionLaborRole), positionLink.Id);
        var compositionTask = Pending(nameof(LaborRoleTechnicalRoleRequirement), composition.Id);
        db.AddRange(own, personal, linkTask, compositionTask); await db.SaveChangesAsync();
        var proposedAssignment = await Proposal(db, nameof(Person), data.Person.Id, new { },
            new { LaborRoleIds = new[] { data.Role.PublicId } }, PersonDefinitionModelCommand.Creation);
        db.ChangeTracker.Clear();

        var roleState = Assert.Single(await States(db, data.Role));
        Assert.Equal(new[] { own.PublicId, compositionTask.PublicId }.Order(), roleState.PendingOperations.Select(item => item.TaskId).Order());
        Assert.All(roleState.PendingOperations, item => Assert.True(item.CanManageFromContext));
        var person = await new PersonPublicBoundaryService(db).ToResponseAsync(data.Person);
        Assert.Contains(person.PendingOperations, item => item.TaskId == personal.PublicId && item.CanManageFromContext);
        Assert.Contains(person.PendingOperations, item => item.TaskId == proposedAssignment.PublicId);
        Assert.DoesNotContain(person.PendingOperations, item => item.TaskId == own.PublicId);
        var position = Assert.Single(await States(db, data.Position));
        Assert.Contains(position.PendingOperations, item => item.TaskId == linkTask.PublicId && item.CanManageFromContext);
    }

    [Fact]
    public async Task MovementIsVisibleInIdentityAndItsAssignmentWithoutPropagatingToUnitOrPosition()
    {
        await using var db = Database();
        var data = await Seed(db);
        var move = Pending(nameof(PersonOrganizationalAssignment), data.Assignment.Id);
        move.OperationType = ExecutionOperationTypes.Move;
        db.Add(move); await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var person = await new PersonPublicBoundaryService(db).ToResponseAsync(data.Person);
        Assert.True(Assert.Single(person.PendingOperations).CanManageFromContext);
        Assert.Empty(await States(db, data.Unit));
        Assert.Empty(await States(db, data.Position));
        var assignment = Assert.Single(Assert.Single(await States(db, data.Assignment)).PendingOperations);
        Assert.Equal(move.PublicId, assignment.TaskId);

    }

    [Fact]
    public async Task ParentAndTypeDoNotCollectAnotherUnitsProposal()
    {
        await using var db = Database();
        var data = await Seed(db);
        var task = await Proposal(db, nameof(OrganizationUnit), data.Unit.Id,
            UnitModel(data, data.Position, data.Role, data.UnitType.PublicId, null),
            UnitModel(data, data.Position, data.Role, data.OtherUnitType.PublicId, data.TargetUnit.PublicId), "OrganizationUnitModel");
        db.ChangeTracker.Clear();
        Assert.True(Assert.Single(Assert.Single(await States(db, data.Unit)).PendingOperations).CanManageFromContext);
        Assert.Empty(await States(db, data.TargetUnit));
        foreach (var type in new[] { data.UnitType, data.OtherUnitType }) Assert.Empty(await States(db, type));
    }
}
