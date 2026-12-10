using System.Text.Json;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class OrganizationPendingOperationsTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SqlRelatedListsUseRelationshipIdsWithoutChangingTheEntityCatalogs()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var data = await Seed(db);
        var pair = (await db.OrganizationUnitPositions.FindAsync(data.Assignment.OrganizationUnitPositionId))!;
        var assignmentTask = Pending(nameof(PersonOrganizationalAssignment), data.Assignment.Id);
        var profileTask = Pending(nameof(Person), data.Person.Id);
        var pairTask = Pending(nameof(OrganizationUnitPosition), pair.Id);
        db.AddRange(assignmentTask, profileTask, pairTask); await db.SaveChangesAsync();
        var before = UnitModel(data, data.Position, data.Role, data.UnitType.PublicId, null);
        var unitTask = await Proposal(db, nameof(OrganizationUnit), data.Unit.Id, before,
            before with { Positions = [] }, "OrganizationUnitModel");
        var state = Assert.Single(await States(db, data.Assignment));
        Assert.Equal(assignmentTask.PublicId, Assert.Single(state.PendingOperations).TaskId);
        var pairState = Assert.Single(await States(db, pair));
        Assert.Equal(new[] { pairTask.PublicId, unitTask.PublicId }.Order(), pairState.PendingOperations.Select(operation => operation.TaskId).Order());
        Assert.DoesNotContain(Assert.Single(await States(db, data.Unit)).PendingOperations, operation => operation.TaskId == assignmentTask.PublicId);
        Assert.Contains((await new PersonPublicBoundaryService(db).ToResponseAsync(data.Person)).PendingOperations,
            operation => operation.TaskId == profileTask.PublicId);
    }

    [Fact]
    public async Task RelatedIdentityListsUseTheExactAssignmentAndKeepOtherIdentityWorkOut()
    {
        await using var db = Database(); var data = await Seed(db);
        var secondary = new PersonOrganizationalAssignment { PersonId = data.Person.Id,
            OrganizationUnitPositionId = data.TargetPair.Id, IsPrimary = false, ValidFrom = data.Assignment.ValidFrom };
        db.Add(secondary); await db.SaveChangesAsync();
        var first = Pending(nameof(PersonOrganizationalAssignment), data.Assignment.Id);
        var second = Pending(nameof(PersonOrganizationalAssignment), secondary.Id);
        var profile = Pending(nameof(Person), data.Person.Id);
        db.AddRange(first, second, profile); await db.SaveChangesAsync();
        var states = await GovernedOperationSummaryQuery.LatestStatesByEntityAsync<PersonOrganizationalAssignment>(db,
            nameof(PersonOrganizationalAssignment), [data.Assignment.PublicId, secondary.PublicId]);
        Assert.Equal(first.PublicId, Assert.Single(states.Single(state => state.EntityId == data.Assignment.PublicId).PendingOperations).TaskId);
        Assert.Equal(second.PublicId, Assert.Single(states.Single(state => state.EntityId == secondary.PublicId).PendingOperations).TaskId);
        Assert.Contains((await new PersonPublicBoundaryService(db).ToResponseAsync(data.Person)).PendingOperations,
            operation => operation.TaskId == profile.PublicId);
    }

    [Fact]
    public async Task PositionUnitsKeepTheirOwnLinkAndOnlyTheUnitProposalChangingThatPair()
    {
        await using var db = Database(); var data = await Seed(db);
        var pair = data.Assignment.OrganizationUnitPositionId;
        var pairEntity = await db.OrganizationUnitPositions.FindAsync(pair);
        var link = Pending(nameof(OrganizationUnitPosition), pair);
        var unrelatedUnitEdit = Pending(nameof(OrganizationUnit), data.Unit.Id);
        db.AddRange(link, unrelatedUnitEdit); await db.SaveChangesAsync();
        var before = UnitModel(data, data.Position, data.Role, data.UnitType.PublicId, null);
        var definition = await Proposal(db, nameof(OrganizationUnit), data.Unit.Id, before,
            before with { Positions = [] }, "OrganizationUnitModel");
        var mixed = await Proposal(db, nameof(OrganizationUnit), data.Unit.Id, before,
            before with { Positions = [], Name = "Otro nombre" }, "OrganizationUnitModel");
        var state = Assert.Single(await States(db, pairEntity!));
        Assert.Equal(new[] { link.PublicId, definition.PublicId }.Order(), state.PendingOperations.Select(operation => operation.TaskId).Order());
        Assert.Equal(link.PublicId, Assert.Single(state.GovernedOperations).TaskId);
        Assert.DoesNotContain(state.PendingOperations, operation => operation.TaskId == unrelatedUnitEdit.PublicId);
        Assert.DoesNotContain(state.PendingOperations, operation => operation.TaskId == mixed.PublicId);
        Assert.Contains(Assert.Single(await States(db, data.Position)).PendingOperations, operation => operation.TaskId == definition.PublicId);
        Assert.DoesNotContain(Assert.Single(await States(db, data.Position)).PendingOperations, operation => operation.TaskId == mixed.PublicId);
        Assert.Empty(await States(db, data.TargetPair));
    }

    [Fact]
    public async Task PrimaryAssignmentProposalAppearsOnlyInThePeriodsItChanges()
    {
        await using var db = Database(); var data = await Seed(db);
        var pair = (await db.OrganizationUnitPositions.FindAsync(data.Assignment.OrganizationUnitPositionId))!;
        var period = new OrganizationalAssignmentPeriod(data.Assignment.PublicId, pair.PublicId, true,
            data.Assignment.ValidFrom, data.Assignment.ValidTo, null, null);
        var before = new OrganizationalAssignmentPrimaryDefinition(data.Assignment.PublicId, null!, [period]);
        var after = before with { Periods = [period with { IsPrimary = false }] };
        var task = await Proposal(db, nameof(Person), data.Person.Id, before, after, PersonDefinitionModelCommand.PrimaryAssignment);
        var operation = Assert.Single(Assert.Single(await States(db, data.Assignment)).PendingOperations);
        Assert.Equal(task.PublicId, operation.TaskId);
        Assert.Empty((await new RelationshipPublicBoundaryService(db).ToResponseAsync(data.Position)).PendingOperations);
    }

    [Fact]
    public async Task DeletedSquadDoesNotCreatePendingWorkOnItsTribe()
    {
        await using var db = Database(); var data = await Seed(db);
        var squad = new AgileSquad { Code = "REMOVED-SQUAD", Name = "Squad", TribeId = data.Tribe.Id };
        db.Add(squad); await db.SaveChangesAsync();
        var task = await Proposal(db, nameof(AgileSquad), squad.Id,
            new { TribeId = data.Tribe.Id, IsDeleted = false }, new { TribeId = data.Tribe.Id, IsDeleted = true });
        task.OperationType = ExecutionOperationTypes.Delete; await db.SaveChangesAsync();
        Assert.Empty(await States(db, data.Tribe));
        Assert.Equal(task.PublicId, Assert.Single(Assert.Single(await States(db, squad)).PendingOperations).TaskId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SecurityRelatedListsHideJointChangesWithoutRemovingTheirOriginalTasks(bool mixed)
    {
        await using var db = Database();
        var user = new SysUser { Username = "visibility-user", Email = "visibility@example.test" };
        var group = new SysGroup { Code = "VISIBILITY", Name = "Grupo", GroupSource = SysGroupSources.Internal };
        db.AddRange(user, group); await db.SaveChangesAsync();
        var task = await Proposal(db, nameof(SysGroup), group.Id,
            new { SysUserIds = Array.Empty<Guid>() }, new { SysUserIds = new[] { user.PublicId } });
        task.OperationType = ExecutionOperationTypes.UpdateSystemAssignments;
        task.PayloadJson = JsonSerializer.Serialize(new { entityType = nameof(SysGroup),
            operationTypes = new[] { ExecutionOperationTypes.UpdateSystemAssignments, mixed ? ExecutionOperationTypes.Deactivate : ExecutionOperationTypes.UpdateSystemRoles },
            approvalRequirements = new[] {
            new ModelChangeApprovalRequirement(ExecutionOperationTypes.UpdateSystemAssignments, null, "", null, "Governed", 0, false, []),
            new ModelChangeApprovalRequirement(mixed ? ExecutionOperationTypes.Deactivate : ExecutionOperationTypes.UpdateSystemRoles,
                null, "", null, "Governed", 0, false, []) } }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        await db.SaveChangesAsync();
        var states = await States(db, user);
        if (mixed) Assert.Empty(states);
        else Assert.Equal(task.PublicId, Assert.Single(Assert.Single(states).PendingOperations).TaskId);
        Assert.Equal(task.PublicId, Assert.Single(Assert.Single(await States(db, group)).PendingOperations).TaskId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ProcessOnlyShowsTheLinkChangeWhenTheApplicationProfileDoesNotChange(bool mixed)
    {
        await using var db = Database(); var data = await Seed(db);
        var application = new BusinessApplication { Code = "PROCESS-APP", Name = "Aplicación" };
        db.Add(application); await db.SaveChangesAsync();
        var task = await Proposal(db, nameof(BusinessApplication), application.Id, new { },
            ApplicationProcessesProposal(application, data.Process.PublicId, data.OtherProcess.PublicId, mixed), "BusinessApplicationModel");
        foreach (var process in new[] { data.Process, data.OtherProcess })
        {
            var states = await States(db, process);
            if (mixed) Assert.Empty(states);
            else Assert.Equal(task.PublicId, Assert.Single(Assert.Single(states).PendingOperations).TaskId);
        }
        Assert.Contains(Assert.Single(await States(db, application)).PendingOperations, operation => operation.TaskId == task.PublicId);
    }

    private static object ApplicationProcessesProposal(BusinessApplication application, Guid beforeId, Guid afterId, bool mixed = false)
    {
        var before = new SaveBusinessApplicationRequest(application.Code, application.Name, "", "Medium", null, null,
            "Active", "Annual", [beforeId], []);
        var after = before with { BusinessProcessIds = [afterId], Name = mixed ? "Otro nombre" : before.Name };
        return new
        {
            Baseline = new { Profile = Infrastructure.Operations.ModelDefinitions.BusinessApplicationProfileDefinition.From(before), Connectors = Array.Empty<object>() },
            Definition = Infrastructure.Operations.ModelDefinitions.BusinessApplicationDefinition.From(new(after, null, [], [], null))
        };
    }
}
