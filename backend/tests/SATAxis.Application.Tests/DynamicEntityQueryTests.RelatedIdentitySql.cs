using Microsoft.EntityFrameworkCore;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Application.Tests;

public sealed partial class DynamicEntityQueryTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task RelatedIdentitySearchFiltersPeopleAndScopeInSqlBeforeCountAndPage()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var type = new OrganizationUnitType { Code = "REL-T", Name = "Tipo" };
        db.Add(type); await db.SaveChangesAsync();
        var unit = new OrganizationUnit { Code = "REL-U", Name = "Unidad", OrganizationUnitTypeId = type.Id };
        var position = new Position { Code = "REL-P", Name = "Posición" };
        var other = new Position { Code = "REL-OTRA", Name = "Otra posición" };
        db.AddRange(unit, position, other); await db.SaveChangesAsync();
        var link = new OrganizationUnitPosition { OrganizationUnitId = unit.Id, PositionId = position.Id };
        var outside = new OrganizationUnitPosition { OrganizationUnitId = unit.Id, PositionId = other.Id };
        db.AddRange(link, outside);
        var people = Enumerable.Range(1, 168).Select(i => new Person
        {
            EmployeeNumber = $"REL-{i:D4}", FirstName = i <= 138 ? "Ana María" : "Beatriz", LastName = $"Rojas {i:D4}",
            Email = $"rel-{i}@example.test", IsDeleted = i == 138
        }).ToArray();
        db.AddRange(people); await db.SaveChangesAsync();
        var now = DateTimeOffset.UtcNow;
        db.AddRange(people.Select(person => new PersonOrganizationalAssignment
        { PersonId = person.Id, OrganizationUnitPositionId = link.Id, ValidFrom = now.AddDays(-1) }));
        db.AddRange(people.Take(10).Select(person => new PersonOrganizationalAssignment
        { PersonId = person.Id, OrganizationUnitPositionId = outside.Id, ValidFrom = now.AddDays(-1) }));
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var service = CreateService<PersonOrganizationalAssignment>(db);
        async Task<DynamicEntitySearchResult> Page(int page) => await service.SearchAsync<PersonOrganizationalAssignmentDynamicQueryDto>(new EntityGetManyDto
        {
            Filter = new QueryFilterGroupDto
            {
                Operator = QueryLogicalOperator.AND,
                Filters = [Filter("OrganizationUnitPosition.PositionId", QueryFilterOperator.EQUAL, position.PublicId),
                    Filter("ValidFrom", QueryFilterOperator.LESSEQ, now)],
                Groups = [new QueryFilterGroupDto
                {
                    Operator = QueryLogicalOperator.OR,
                    Groups = [Group(Filter("Person.FirstName", QueryFilterOperator.CONTAINS, "Ana María"), Filter("Person.LastName", QueryFilterOperator.CONTAINS, "Rojas")),
                        Group(Filter("Person.LastName", QueryFilterOperator.CONTAINS, "Ana María"), Filter("Person.FirstName", QueryFilterOperator.CONTAINS, "Rojas"))]
                }]
            },
            Pagination = new() { Page = page, Size = 100 },
            Order = [new() { Field = "Person.LastName", Direction = QueryOrderDirection.ASC }],
            Fields = ["Id", "PersonId", "OrganizationUnitPositionId", "IsPrimary", "ValidFrom", "ValidTo", "AssignmentSource",
                "Person.Id", "Person.EmployeeNumber", "Person.FirstName", "Person.LastName", "Person.Email",
                "OrganizationUnitPosition.Id", "OrganizationUnitPosition.OrganizationUnitId", "OrganizationUnitPosition.PositionId",
                "OrganizationUnitPosition.Position.Id", "OrganizationUnitPosition.Position.Code", "OrganizationUnitPosition.Position.Name",
                "OrganizationUnitPosition.OrganizationUnit.Id", "OrganizationUnitPosition.OrganizationUnit.Code", "OrganizationUnitPosition.OrganizationUnit.Name"],
            GetPaginationInfo = true
        });
        var first = await Page(1); var second = await Page(2);
        Assert.Equal(137, first.PaginationInfo!.RecordCount);
        Assert.Equal(137, second.PaginationInfo!.RecordCount);
        Assert.Equal(100, first.Records.Count); Assert.Equal(37, second.Records.Count);
        var ids = first.Records.Concat(second.Records).Select(row => Assert.IsType<Guid>(row["id"])).ToArray();
        Assert.Equal(137, ids.Distinct().Count());
        var expected = await db.PersonOrganizationalAssignments.Where(row => row.OrganizationUnitPositionId == link.Id && row.PersonId < people[137].Id)
            .OrderBy(row => row.PersonId).Select(row => row.PublicId).ToArrayAsync();
        Assert.Equal(expected, ids);
        Assert.All(first.Records, row =>
        {
            var person = Assert.IsAssignableFrom<IDictionary<string, object?>>(row["person"]);
            Assert.Equal("Ana María", person["firstName"]);
            var context = Assert.IsAssignableFrom<IDictionary<string, object?>>(row["organizationUnitPosition"]);
            Assert.Equal(unit.PublicId, context["organizationUnitId"]);
            Assert.Equal(position.PublicId, context["positionId"]);
        });
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => service.SearchAsync<PersonOrganizationalAssignmentDynamicQueryDto>(new()
        {
            Pagination = new() { Page = 1, Size = 20 }, Fields = ["*"],
            Expand = ["Person", "OrganizationUnitPosition", "OrganizationUnitPosition.Position", "OrganizationUnitPosition.OrganizationUnit"]
        }));
        Assert.Equal(ReportReadBudget.Capacity().Message, error.Message);
    }
}
