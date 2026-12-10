using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class OrganizationPendingOperationsTests
{
    [Fact]
    public async Task OrganizationTreeShowsCompanyOwnTasksWithoutCollectingItsUnitTasks()
    {
        await using var db = Database();
        var data = await Seed(db);
        var companyTask = Pending(nameof(Company), data.Company.Id);
        var unitTask = Pending(nameof(OrganizationUnit), data.Unit.Id);
        var assignmentTask = Pending(nameof(PersonOrganizationalAssignment), data.Assignment.Id);
        db.AddRange(companyTask, unitTask, assignmentTask);
        await db.SaveChangesAsync();

        var response = await new OrganizationTreeApplicationService(db, null!).TreeAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, response.Status);
        var tree = JsonSerializer.SerializeToElement(response.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web))
            .GetProperty("tree");
        var company = Assert.Single(tree.EnumerateArray());
        Assert.Equal(companyTask.PublicId, Assert.Single(company.GetProperty("pendingOperations").EnumerateArray())
            .GetProperty("taskId").GetGuid());
        Assert.Equal(companyTask.PublicId, Assert.Single(company.GetProperty("governedOperations").EnumerateArray())
            .GetProperty("taskId").GetGuid());
        var unit = company.GetProperty("children").EnumerateArray()
            .Single(x => x.GetProperty("id").GetGuid() == data.Unit.PublicId);
        Assert.Equal(unitTask.PublicId, Assert.Single(unit.GetProperty("governedOperations").EnumerateArray())
            .GetProperty("taskId").GetGuid());
        Assert.Equal(new[] { unitTask.PublicId }.Order(),
            unit.GetProperty("pendingOperations").EnumerateArray().Select(x => x.GetProperty("taskId").GetGuid()).Order());
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        Assert.Equal(JsonSerializer.Serialize(Assert.Single(await States(db, data.Company)).PendingOperations, options),
            company.GetProperty("pendingOperations").GetRawText());
        Assert.Equal(JsonSerializer.Serialize(Assert.Single(await States(db, data.Unit)).PendingOperations, options),
            unit.GetProperty("pendingOperations").GetRawText());
    }

    [Fact]
    public async Task MovementRemainsInIdentityAndAssignmentButNotUnitOrPositionCatalogs()
    {
        await using var db = Database(); var data = await Seed(db);
        var task = await Proposal(db, nameof(PersonOrganizationalAssignment), data.Assignment.Id,
            new { }, new { }, OrganizationalPlanOperations.Move,
            new OrganizationalMovementProposal(data.TargetPair.Id, DateTimeOffset.UtcNow.AddDays(1), null, "Prueba"));
        foreach (var unit in new[] { data.Unit, data.TargetUnit }) Assert.Empty(await States(db, unit));
        foreach (var position in new[] { data.Position, data.TargetPosition })
        {
            Assert.Empty(await States(db, position));
            Assert.Empty((await new RelationshipPublicBoundaryService(db).ToResponseAsync(position)).PendingOperations);
        }
        Assert.Equal(task.PublicId, Assert.Single(Assert.Single(await States(db, data.Assignment)).PendingOperations).TaskId);
        Assert.Contains((await new PersonPublicBoundaryService(db).ToResponseAsync(data.Person)).PendingOperations,
            operation => operation.TaskId == task.PublicId);
        Assert.Empty(await db.PersonOrganizationalMovements.ToArrayAsync());
    }

    [Fact]
    public async Task UnitModelShowsChangedRelationsOnlyAndKeepsUnrelatedTasksOutOfTheDestination()
    {
        await using var db = Database();
        var data = await Seed(db);
        var before = UnitModel(data, data.Position, data.Role, data.UnitType.PublicId, null);
        var after = UnitModel(data, data.TargetPosition, data.OtherRole, data.OtherUnitType.PublicId, data.TargetUnit.PublicId);
        var task = await Proposal(db, nameof(OrganizationUnit), data.Unit.Id, before, after, "OrganizationUnitModel");
        var unrelated = Pending(nameof(OrganizationUnit), data.Unit.Id);
        db.Add(unrelated); await db.SaveChangesAsync();
        foreach (var position in new[] { data.Position, data.TargetPosition })
            Assert.Empty(await States(db, position));
        foreach (var role in new[] { data.Role, data.OtherRole })
            Assert.Empty(await States(db, role));
        foreach (var type in new[] { data.UnitType, data.OtherUnitType })
            Assert.Empty(await States(db, type));
        Assert.Empty(await States(db, data.TargetUnit));
        Assert.Equal(2, Assert.Single(await States(db, data.Unit)).GovernedOperations.Count);
    }

    [Fact]
    public async Task RenamingUnitDoesNotPropagateToTypePositionOrParent()
    {
        await using var db = Database(); var data = await Seed(db);
        var before = UnitModel(data, data.Position, data.Role, data.UnitType.PublicId, data.TargetUnit.PublicId);
        await Proposal(db, nameof(OrganizationUnit), data.Unit.Id, before, before with { Name = "Otro nombre" }, "OrganizationUnitModel");
        Assert.Empty(await States(db, data.UnitType));
        Assert.Empty(await States(db, data.Position));
        Assert.Empty(await States(db, data.TargetUnit));
    }

    [Fact]
    public async Task CenterTransferStaysInIdentityAndDoesNotPropagateToCenters()
    {
        await using var db = Database(); var data = await Seed(db);
        var task = await Proposal(db, nameof(Person), data.Person.Id, new { CostCenterId = data.Center.Id },
            new { CostCenterId = data.OtherCenter.Id }, "PersonProfileModel");
        await Proposal(db, nameof(Person), data.Person.Id, new { CostCenterId = data.Center.Id, FirstName = "Ana" },
            new { CostCenterId = data.Center.Id, FirstName = "Otro" }, "PersonProfileModel");
        foreach (var center in new[] { data.Center, data.OtherCenter })
            Assert.Empty(await States(db, center));
        Assert.Contains((await new PersonPublicBoundaryService(db).ToResponseAsync(data.Person)).PendingOperations, operation => operation.TaskId == task.PublicId);
    }

    [Fact]
    public async Task ProcessesShowApplicationAndTribeLinkChangesRatherThanEveryEdit()
    {
        await using var db = Database(); var data = await Seed(db);
        var application = new BusinessApplication { Code = "APP", Name = "Aplicación" };
        db.Add(application); await db.SaveChangesAsync();
        var applicationTask = await Proposal(db, nameof(BusinessApplication), application.Id, new { },
            ApplicationProcessesProposal(application, data.Process.PublicId, data.OtherProcess.PublicId), "BusinessApplicationModel");
        var tribeTask = await Proposal(db, nameof(AgileTribe), data.Tribe.Id,
            new { BusinessProcessIds = new[] { data.Process.Id } }, new { BusinessProcessIds = new[] { data.OtherProcess.Id } });
        await Proposal(db, nameof(AgileTribe), data.Tribe.Id,
            new { BusinessProcessIds = new[] { data.Process.Id }, Name = "Antes" },
            new { BusinessProcessIds = new[] { data.Process.Id }, Name = "Después" });
        foreach (var process in new[] { data.Process, data.OtherProcess })
            Assert.Equal(new[] { applicationTask.PublicId, tribeTask.PublicId }.Order(),
                Assert.Single(await States(db, process)).PendingOperations.Select(operation => operation.TaskId).Order());
    }

    [Theory]
    [InlineData("Tribe")]
    [InlineData("Squad")]
    [InlineData("Chapter")]
    [InlineData("Guild")]
    public async Task ContextualConfigurationAndAssignmentsAppearOnTheirExactStructureAndRole(string kind)
    {
        await using var db = Database(); var data = await Seed(db);
        PublicEntity structure = kind switch { "Tribe" => data.Tribe,
            "Squad" => new AgileSquad { Code = "SQ", Name = "Squad", TribeId = data.Tribe.Id },
            "Chapter" => new AgileChapter { Code = "CH", Name = "Chapter" },
            _ => new AgileGuild { Code = "GU", Name = "Guild" } };
        if (kind != "Tribe") { db.Add(structure); await db.SaveChangesAsync(); }
        var configuration = new AgileStructureRoleConfiguration { StructureType = kind, AgileRoleId = data.AgileRole.Id,
            TribeId = kind == "Tribe" ? structure.Id : null, SquadId = kind == "Squad" ? structure.Id : null,
            ChapterId = kind == "Chapter" ? structure.Id : null, GuildId = kind == "Guild" ? structure.Id : null };
        db.Add(configuration);
        db.Entry(configuration).Property(item => item.StructureId).CurrentValue = structure.Id;
        var assignment = new PersonAgileRoleAssignment { PersonId = data.Person.Id, AgileRoleId = data.AgileRole.Id, StructureType = kind,
            TribeId = configuration.TribeId, SquadId = configuration.SquadId, ChapterId = configuration.ChapterId, GuildId = configuration.GuildId };
        db.Add(assignment); await db.SaveChangesAsync();
        var configurationTask = Pending(nameof(AgileStructureRoleConfiguration), configuration.Id);
        var assignmentTask = Pending(nameof(PersonAgileRoleAssignment), assignment.Id);
        var roleTask = Pending(nameof(AgileRole), data.AgileRole.Id);
        db.AddRange(configurationTask, assignmentTask, roleTask); await db.SaveChangesAsync();
        var states = kind switch { "Tribe" => await States(db, (AgileTribe)structure), "Squad" => await States(db, (AgileSquad)structure),
            "Chapter" => await States(db, (AgileChapter)structure), _ => await States(db, (AgileGuild)structure) };
        var state = Assert.Single(states);
        Assert.Empty(state.GovernedOperations);
        Assert.Equal(2, state.PendingOperations.Count);
        Assert.All(state.PendingOperations, operation =>
        {
            Assert.False(string.IsNullOrWhiteSpace(operation.CompactElementLabel));
            Assert.False(string.IsNullOrWhiteSpace(operation.CompactSummary));
            Assert.Contains(operation.CompactElementLabel!, operation.CompactSummary!);
        });
        Assert.DoesNotContain(state.PendingOperations, operation => operation.TaskId == roleTask.PublicId);
        var roleState = Assert.Single(await States(db, data.AgileRole));
        Assert.Equal(roleTask.PublicId, Assert.Single(roleState.GovernedOperations).TaskId);
        Assert.Equal(2, roleState.PendingOperations.Count);
        Assert.DoesNotContain(roleState.PendingOperations, operation => operation.TaskId == assignmentTask.PublicId);
        var configState = Assert.Single(await States(db, configuration));
        Assert.Single(configState.GovernedOperations);
        Assert.Equal(2, configState.PendingOperations.Count);
        // Una tarea del Squad no se propaga recursivamente a su Tribe.
        if (kind == "Squad") Assert.Empty(await States(db, data.Tribe));
    }

    [Fact]
    public async Task SquadReparentingShowsOriginAndDestinationButRenameDoesNot()
    {
        await using var db = Database(); var data = await Seed(db);
        var destination = new AgileTribe { Code = "OTHER", Name = "Otra Tribe" };
        var squad = new AgileSquad { Code = "SQ", Name = "Squad", TribeId = data.Tribe.Id };
        db.AddRange(destination, squad); await db.SaveChangesAsync();
        var task = await Proposal(db, nameof(AgileSquad), squad.Id, new { TribeId = data.Tribe.Id }, new { TribeId = destination.Id });
        await Proposal(db, nameof(AgileSquad), squad.Id, new { TribeId = data.Tribe.Id, Name = "Antes" }, new { TribeId = data.Tribe.Id, Name = "Después" });
        foreach (var tribe in new[] { data.Tribe, destination })
            Assert.Equal(task.PublicId, Assert.Single(Assert.Single(await States(db, tribe)).PendingOperations).TaskId);
    }

    [Fact]
    public async Task MultipleRequestsKeepTheirIdentityAndDerivedTasksCollapseOnlyIntoTheirRealParent()
    {
        await using var db = Database(); var data = await Seed(db);
        var first = Pending(nameof(PersonOrganizationalAssignment), data.Assignment.Id);
        var second = Pending(nameof(PersonOrganizationalAssignment), data.Assignment.Id);
        var root = Pending(nameof(OrganizationUnit), data.Unit.Id); root.Status = ExecutionQueueStatuses.Completed;
        db.AddRange(first, second, root); await db.SaveChangesAsync();
        var child = Pending(nameof(PersonOrganizationalAssignment), data.Assignment.Id); child.ParentExecutionQueueItemId = root.Id;
        db.Add(child); await db.SaveChangesAsync();
        var state = Assert.Single(await States(db, data.Unit));
        Assert.Single(state.PendingOperations);
        Assert.DoesNotContain(state.PendingOperations, operation => operation.TaskId == child.PublicId);
        Assert.Equal(root.PublicId, Assert.Single(state.GovernedOperations).TaskId);
        Assert.Empty(await States(db, data.Position));
        Assert.Contains((await new PersonPublicBoundaryService(db).ToResponseAsync(data.Person)).PendingOperations, operation => operation.TaskId == first.PublicId);
        first.Status = second.Status = child.Status = ExecutionQueueStatuses.Completed;
        await db.SaveChangesAsync();
        Assert.Empty(await States(db, data.Unit));
    }

    private static OrganizationUnitModelDefinition UnitModel(Data data, Position position, LaborRole role, Guid typeId, Guid? parent)
        => new("UNIT", "Unidad", "", "Active", typeId, parent, data.Company.PublicId, null,
            [new(position.PublicId, [role.PublicId])]);
    private static SataxisDbContext Database() => new(new DbContextOptionsBuilder<SataxisDbContext>()
        .UseInMemoryDatabase("OrganizationPending_" + Guid.NewGuid().ToString("N")).Options);
    private static Task<IReadOnlyList<GovernedEntityStateDto>> States<T>(SataxisDbContext db, T entity) where T : PublicEntity
        => GovernedOperationSummaryQuery.LatestStatesByEntityAsync<T>(db, typeof(T).Name, [entity.PublicId]);
    private static ExecutionQueueItem Pending(string type, long id) => new() { EntityType = type, EntityId = id,
        JobType = ExecutionQueueTypes.FormalOrganizationLifecycle, OperationType = ExecutionOperationTypes.UpdateAttributes,
        Status = ExecutionQueueStatuses.Paused, ResultJson = "{\"approved\":false,\"requiredApprovalCount\":1,\"approvalCount\":0}" };
    private static async Task<ExecutionQueueItem> Proposal(SataxisDbContext db, string type, long id, object before, object after,
        string? variant = null, object? definition = null)
    {
        var task = Pending(type, id);
        task.PayloadJson = JsonSerializer.Serialize(new { operationVariant = variant,
            modelDefinitionJson = definition is null ? null : JsonSerializer.Serialize(definition) });
        db.Add(task); await db.SaveChangesAsync();
        db.Add(new AccessChangeEntitySnapshot { ExecutionQueueItemId = task.Id, EntityType = type, EntityId = id,
            BeforeJson = JsonSerializer.Serialize(before), AfterJson = JsonSerializer.Serialize(after) });
        await db.SaveChangesAsync(); return task;
    }
    private sealed record Data(Company Company, OrganizationUnitType UnitType, OrganizationUnitType OtherUnitType,
        OrganizationUnit Unit, OrganizationUnit TargetUnit, Position Position, Position TargetPosition, LaborRole Role,
        LaborRole OtherRole, OrganizationUnitPosition TargetPair, Person Person, PersonOrganizationalAssignment Assignment,
        CostCenter Center, CostCenter OtherCenter, BusinessProcess Process, BusinessProcess OtherProcess, AgileTribe Tribe, AgileRole AgileRole);
    private static async Task<Data> Seed(SataxisDbContext db)
    {
        var company = new Company { Code = "CO", Name = "Empresa", LegalName = "Empresa" };
        var type = new OrganizationUnitType { Code = "TY", Name = "Tipo" };
        var otherType = new OrganizationUnitType { Code = "TY2", Name = "Otro tipo" };
        var position = new Position { Code = "PO", Name = "Posición" };
        var targetPosition = new Position { Code = "PO2", Name = "Destino" };
        var role = new LaborRole { Code = "LR", Name = "Rol" }; var otherRole = new LaborRole { Code = "LR2", Name = "Otro Rol" };
        var person = new Person { EmployeeNumber = "100", FirstName = "Ana", LastName = "Prueba", Email = "ana@example.test" };
        var center = new CostCenter { Code = "CC", Name = "Centro" }; var otherCenter = new CostCenter { Code = "CC2", Name = "Otro Centro" };
        var process = new BusinessProcess { Code = "BP", Name = "Proceso" }; var otherProcess = new BusinessProcess { Code = "BP2", Name = "Otro Proceso" };
        var tribe = new AgileTribe { Code = "TR", Name = "Tribe" }; var agileRole = new AgileRole { Code = "AR", Name = "Rol Agile" };
        db.AddRange(company, type, otherType, position, targetPosition, role, otherRole, person, center, otherCenter, process, otherProcess, tribe, agileRole);
        await db.SaveChangesAsync();
        var unit = new OrganizationUnit { Code = "UN", Name = "Unidad", OrganizationUnitTypeId = type.Id, CompanyId = company.Id };
        var targetUnit = new OrganizationUnit { Code = "UN2", Name = "Otra Unidad", OrganizationUnitTypeId = type.Id, CompanyId = company.Id };
        db.AddRange(unit, targetUnit); await db.SaveChangesAsync();
        var pair = new OrganizationUnitPosition { OrganizationUnitId = unit.Id, PositionId = position.Id };
        var targetPair = new OrganizationUnitPosition { OrganizationUnitId = targetUnit.Id, PositionId = targetPosition.Id };
        db.AddRange(pair, targetPair); await db.SaveChangesAsync();
        var assignment = new PersonOrganizationalAssignment { PersonId = person.Id, OrganizationUnitPositionId = pair.Id,
            IsPrimary = true, ValidFrom = DateTimeOffset.UtcNow.AddMonths(-1) };
        db.Add(assignment); await db.SaveChangesAsync();
        return new(company, type, otherType, unit, targetUnit, position, targetPosition, role, otherRole, targetPair, person, assignment,
            center, otherCenter, process, otherProcess, tribe, agileRole);
    }
}
