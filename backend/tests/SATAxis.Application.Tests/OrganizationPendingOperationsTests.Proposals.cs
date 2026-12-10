using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class OrganizationPendingOperationsTests
{
    [Fact]
    public async Task ProposedRelationsAndFrozenApprovalsRemainVisibleInTheirExactOwners()
    {
        await using var db = Database();
        await VerifyProposalScope(db);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SqlProposalFilteringPreservesBothEndpointsAndExactAgileContext()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        await VerifyProposalScope(db);
    }

    private static async Task VerifyProposalScope(SataxisDbContext db)
    {
        var data = await Seed(db);
        var sourcePair = await db.OrganizationUnitPositions.AsNoTracking().SingleAsync(item => item.OrganizationUnitId == data.Unit.Id);
        var move = await Proposal(db, nameof(PersonOrganizationalAssignment), data.Assignment.Id, new { }, new { },
            "PrimaryMovement", new OrganizationalMovementProposal(data.TargetPair.Id, DateTimeOffset.UtcNow.AddDays(1), null, "Traslado"));
        var model = await Proposal(db, nameof(OrganizationUnit), data.Unit.Id,
            UnitModel(data, data.Position, data.Role, data.UnitType.PublicId, null),
            UnitModel(data, data.TargetPosition, data.OtherRole, data.OtherUnitType.PublicId, data.TargetUnit.PublicId), "OrganizationUnitModel");
        var position = await Proposal(db, nameof(Position), data.Position.Id,
            new { LaborRoleIds = new[] { data.Role.PublicId } }, new { LaborRoleIds = new[] { data.OtherRole.PublicId } });
        var secondary = new PersonOrganizationalAssignment { PersonId = data.Person.Id,
            OrganizationUnitPositionId = data.TargetPair.Id, IsPrimary = false, ValidFrom = data.Assignment.ValidFrom };
        db.Add(secondary); await db.SaveChangesAsync();
        var primary = await Proposal(db, nameof(PersonOrganizationalAssignment), secondary.Id,
            new { Periods = new[] { Period(data.Assignment, sourcePair.PublicId, true), Period(secondary, data.TargetPair.PublicId, false) } },
            new { Periods = new[] { Period(data.Assignment, sourcePair.PublicId, false), Period(secondary, data.TargetPair.PublicId, true) } },
            "PersonOrganizationalAssignmentPrimary");
        Assert.Equal(model.PublicId, Assert.Single(Assert.Single(await States(db, data.Unit)).PendingOperations).TaskId);
        Assert.Empty(await States(db, data.TargetUnit));
        foreach (var item in new[] { data.Position, data.TargetPosition })
        {
            var operations = (await States(db, item)).SelectMany(state => state.PendingOperations).ToArray();
            Assert.DoesNotContain(operations, operation => operation.TaskId == model.PublicId);
            Assert.DoesNotContain(operations, operation => operation.TaskId == move.PublicId || operation.TaskId == primary.PublicId);
        }
        foreach (var role in new[] { data.Role, data.OtherRole })
            Assert.Empty(await States(db, role));
        foreach (var type in new[] { data.UnitType, data.OtherUnitType })
            Assert.Empty(await States(db, type));

        var personTask = await Proposal(db, nameof(Person), data.Person.Id,
            new { CostCenterId = data.Center.Id, EmploymentStatus = "Active" },
            new { CostCenterId = data.OtherCenter.Id, EmploymentStatus = "Inactive" }, "PersonAgileLifecycle");
        var requirements = new[] {
            new ModelChangeApprovalRequirement("Deactivate", Guid.NewGuid(), "Desactivar", null, "Governed", 1, false,
                [new() { UserId = Guid.NewGuid() }], "Person"),
            new ModelChangeApprovalRequirement("UpdateAttributes", Guid.NewGuid(), "Atributos", null, "Governed", 0, false, [], "Person") };
        personTask.PayloadJson = JsonSerializer.Serialize(new { entityType = "Person", governanceEntityType = "Person",
            operationVariant = "PersonAgileLifecycle", operationTypes = new[] { "Deactivate", "UpdateAttributes" },
            requiredApprovalCount = 1, approvalRequirements = requirements,
            businessPolicyScopes = new[] { new ModelChangePolicyScope("Person", "Deactivate"), new ModelChangePolicyScope("Person", "UpdateAttributes") } },
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        db.Add(new ApprovalWorkflow { SourceType = "Model", SourceId = personTask.PublicId, OperationType = "Person/Deactivate",
            ProposalHash = AccessChangeTaskApprovalState.ComputePayloadHash(personTask.PayloadJson), Levels = requirements[0].ApprovalLevels.ToList() });
        await db.SaveChangesAsync();
        foreach (var center in new[] { data.Center, data.OtherCenter }) Assert.Empty(await States(db, center));
        var personOperation = Assert.Single((await new PersonPublicBoundaryService(db).ToResponseAsync(data.Person)).PendingOperations,
            operation => operation.TaskId == personTask.PublicId);
        Assert.Equal("Desactivación y edición", personOperation.ActionLabel);
        Assert.Equal(new[] { "Pending", "NotRequired" }, personOperation.OperationApprovals.Select(item => item.Status));

        var application = new BusinessApplication { Code = "APP", Name = "Aplicación" };
        db.Add(application); await db.SaveChangesAsync();
        var processLink = new BusinessApplicationBusinessProcess { BusinessApplicationId = application.Id, BusinessProcessId = data.Process.Id };
        db.Add(processLink); await db.SaveChangesAsync();
        var applicationModel = await Proposal(db, nameof(BusinessApplication), application.Id, new { },
            ApplicationProcessesProposal(application, data.Process.PublicId, data.OtherProcess.PublicId), "BusinessApplicationModel");
        var deletion = await Proposal(db, nameof(BusinessApplication), application.Id,
            new { BusinessProcessLinkIds = new[] { processLink.Id }, IsDeleted = false }, new { IsDeleted = true });
        deletion.OperationType = "Delete"; await db.SaveChangesAsync();
        foreach (var process in new[] { data.Process, data.OtherProcess })
            Assert.Contains(Assert.Single(await States(db, process)).PendingOperations, item => item.TaskId == applicationModel.PublicId);
        Assert.DoesNotContain(Assert.Single(await States(db, data.Process)).PendingOperations, item => item.TaskId == deletion.PublicId);
        Assert.DoesNotContain(Assert.Single(await States(db, data.OtherProcess)).PendingOperations, item => item.TaskId == deletion.PublicId);

        await VerifyAgileContexts(db, data);
        Assert.Empty(await States(db, data.Company));
    }

    private static async Task VerifyAgileContexts(SataxisDbContext db, Data data)
    {
        var squad = new AgileSquad { Code = "SQL-SQ", Name = "Squad", TribeId = data.Tribe.Id };
        var chapter = new AgileChapter { Code = "SQL-CH", Name = "Chapter" };
        var guild = new AgileGuild { Code = "SQL-GU", Name = "Guild" };
        var otherTribe = new AgileTribe { Code = "SQL-TR2", Name = "Otra Tribe" };
        db.AddRange(squad, chapter, guild, otherTribe); await db.SaveChangesAsync();
        var structures = new[] { (Kind: "Tribe", Id: data.Tribe.Id, PublicId: data.Tribe.PublicId),
            (Kind: "Squad", squad.Id, squad.PublicId), (Kind: "Chapter", chapter.Id, chapter.PublicId), (Kind: "Guild", guild.Id, guild.PublicId) };
        foreach (var structure in structures)
        {
            var configuration = new AgileStructureRoleConfiguration { AgileRoleId = data.AgileRole.Id, StructureType = structure.Kind,
                TribeId = structure.Kind == "Tribe" ? structure.Id : null, SquadId = structure.Kind == "Squad" ? structure.Id : null,
                ChapterId = structure.Kind == "Chapter" ? structure.Id : null, GuildId = structure.Kind == "Guild" ? structure.Id : null };
            db.Add(configuration);
            if (!db.Database.IsSqlServer()) db.Entry(configuration).Property(item => item.StructureId).CurrentValue = structure.Id;
            await db.SaveChangesAsync();
            var member = new Person { EmployeeNumber = "MEMBER-" + structure.Kind, FirstName = "Miembro", LastName = structure.Kind,
                Email = structure.Kind.ToLowerInvariant() + "@example.test" };
            db.Add(member); await db.SaveChangesAsync();
            var assignment = new PersonAgileRoleAssignment { PersonId = member.Id, AgileRoleId = data.AgileRole.Id, StructureType = structure.Kind,
                TribeId = configuration.TribeId, SquadId = configuration.SquadId, ChapterId = configuration.ChapterId, GuildId = configuration.GuildId };
            db.Add(assignment); await db.SaveChangesAsync();
            var configTask = await Proposal(db, nameof(AgileStructureRoleConfiguration), configuration.Id, new { },
                new { structure.Kind, StructureType = structure.Kind, StructureId = structure.Id, configuration.TribeId,
                    configuration.SquadId, configuration.ChapterId, configuration.GuildId, configuration.AgileRoleId });
            var assignmentTask = Pending(nameof(PersonAgileRoleAssignment), assignment.Id);
            db.Add(assignmentTask); await db.SaveChangesAsync();
            var configState = Assert.Single(await States(db, configuration));
            Assert.Equal(configTask.PublicId, Assert.Single(configState.GovernedOperations).TaskId);
            Assert.Contains(configState.PendingOperations, item => item.TaskId == assignmentTask.PublicId);
            var root = new Person { EmployeeNumber = "DRAFT-" + structure.Kind, FirstName = "Nueva", LastName = structure.Kind };
            db.Add(root); await db.SaveChangesAsync();
            var draft = await Proposal(db, nameof(Person), root.Id, new { }, new {
                Person = new { CostCenterId = data.Center.PublicId },
                AgileRoleAssignments = new[] { new { StructureType = structure.Kind, StructureId = structure.PublicId, AgileRoleId = data.AgileRole.PublicId } }
            }, "PersonCreationModel");
            Assert.Contains(Assert.Single(await States(db, configuration)).PendingOperations, item => item.TaskId == draft.PublicId);
            var role = Assert.Single(await States(db, data.AgileRole));
            Assert.Contains(role.PendingOperations, item => item.TaskId == configTask.PublicId);
            Assert.DoesNotContain(role.PendingOperations, item => item.TaskId == draft.PublicId);
            var group = structure.Kind switch {
                "Tribe" => Assert.Single(await States(db, data.Tribe)), "Squad" => Assert.Single(await States(db, squad)),
                "Chapter" => Assert.Single(await States(db, chapter)), _ => Assert.Single(await States(db, guild)) };
            Assert.Contains(group.PendingOperations, item => item.TaskId == configTask.PublicId);
            Assert.Contains(group.PendingOperations, item => item.TaskId == draft.PublicId);
            Assert.DoesNotContain(Assert.Single(await States(db, configuration)).PendingOperations,
                item => item.TaskId == configTask.PublicId && item.ElementTypeLabel is not null);
        }
        var reparent = await Proposal(db, nameof(AgileSquad), squad.Id,
            new { TribeId = data.Tribe.Id }, new { TribeId = otherTribe.Id });
        Assert.Contains(Assert.Single(await States(db, data.Tribe)).PendingOperations, item => item.TaskId == reparent.PublicId);
        Assert.Contains(Assert.Single(await States(db, otherTribe)).PendingOperations, item => item.TaskId == reparent.PublicId);
    }

    private static object Period(PersonOrganizationalAssignment assignment, Guid pairId, bool primary)
        => new { Id = assignment.PublicId, OrganizationUnitPositionId = pairId, IsPrimary = primary, assignment.ValidFrom, assignment.ValidTo };
}
