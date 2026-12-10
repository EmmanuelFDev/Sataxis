using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class PersonPrimaryPositionListTests
{
    [Fact]
    public async Task ListFiltersSortsAndProjectsTheCurrentPrimaryPosition()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase($"person-primary-position-{Guid.NewGuid():N}")
            .Options;
        var people = new[]
        {
            new Person { FirstName = "Ana", LastName = "Contabilidad", EmployeeNumber = "PRIMARY-POS-1" },
            new Person { FirstName = "Bruno", LastName = "Soporte", EmployeeNumber = "PRIMARY-POS-2" },
            new Person { FirstName = "Carla", LastName = "Sin puesto", EmployeeNumber = "PRIMARY-POS-3" },
        };
        var unitType = new OrganizationUnitType { Code = "PRIMARY-POS-TYPE", Name = "Tipo" };
        var accounting = new Position { Code = "PRIMARY-POS-ACCOUNTING", Name = "Analista contable" };
        var support = new Position { Code = "PRIMARY-POS-SUPPORT", Name = "Soporte técnico" };

        await using (var setup = new SataxisDbContext(options))
        {
            setup.AddRange(people);
            setup.Add(unitType);
            setup.AddRange(accounting, support);
            await setup.SaveChangesAsync();

            var unit = new OrganizationUnit
            {
                Code = "PRIMARY-POS-UNIT",
                Name = "Unidad",
                OrganizationUnitTypeId = unitType.Id
            };
            setup.Add(unit);
            await setup.SaveChangesAsync();

            var accountingPair = new OrganizationUnitPosition
            {
                OrganizationUnitId = unit.Id,
                PositionId = accounting.Id
            };
            var supportPair = new OrganizationUnitPosition
            {
                OrganizationUnitId = unit.Id,
                PositionId = support.Id
            };
            setup.AddRange(accountingPair, supportPair);
            await setup.SaveChangesAsync();

            var yesterday = DateTimeOffset.UtcNow.AddDays(-1);
            setup.AddRange(
                new PersonOrganizationalAssignment
                {
                    PersonId = people[0].Id,
                    OrganizationUnitPositionId = accountingPair.Id,
                    IsPrimary = true,
                    ValidFrom = yesterday
                },
                new PersonOrganizationalAssignment
                {
                    PersonId = people[0].Id,
                    OrganizationUnitPositionId = supportPair.Id,
                    IsPrimary = false,
                    ValidFrom = yesterday
                },
                new PersonOrganizationalAssignment
                {
                    PersonId = people[1].Id,
                    OrganizationUnitPositionId = supportPair.Id,
                    IsPrimary = true,
                    ValidFrom = yesterday
                },
                new PersonOrganizationalAssignment
                {
                    PersonId = people[2].Id,
                    OrganizationUnitPositionId = supportPair.Id,
                    IsPrimary = true,
                    ValidFrom = DateTimeOffset.UtcNow.AddDays(1)
                });
            await setup.SaveChangesAsync();
        }

        await using var db = new SataxisDbContext(options);
        var service = new CrudService<Person>(db, null!);
        foreach (var direction in new[] { "asc", "desc" })
        {
            var first = await service.ListAsync(new PagedRequest(
                1, 2, "PRIMARY-POS", "primaryPosition", direction));
            var second = await service.ListAsync(new PagedRequest(
                2, 2, "PRIMARY-POS", "primaryPosition", direction));
            var expected = direction == "asc"
                ? new[] { people[0], people[1], people[2] }
                : new[] { people[1], people[0], people[2] };
            Assert.Equal(expected.Select(person => person.PublicId),
                first.Items.Concat(second.Items).Select(person => person.PublicId));
        }

        var filtered = await service.ListAsync(new PagedRequest(
            1,
            10,
            "PRIMARY-POS",
            Filters: new Dictionary<string, string>
            {
                ["primaryPositionId"] = support.PublicId.ToString()
            }));
        Assert.Equal(people[1].PublicId, Assert.Single(filtered.Items).PublicId);

        var response = Assert.Single(await new PersonPublicBoundaryService(db)
            .ToResponsesAsync(filtered.Items));
        Assert.NotNull(response.PrimaryPosition);
        Assert.Equal(support.PublicId, response.PrimaryPosition!.Id);
        Assert.Equal(support.Name, response.PrimaryPosition.Name);
    }
}
