using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class PositionCatalogFilterTests
{
    [Fact]
    public async Task ListFiltersPositionsByLaborRoleAndOrganizationUnitPublicIds()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase($"position-catalog-filters-{Guid.NewGuid():N}")
            .Options;

        await using var db = new SataxisDbContext(options);
        var positions = new[]
        {
            new Position { Code = "POS-A", Name = "Posición A", Status = "Active" },
            new Position { Code = "POS-B", Name = "Posición B", Status = "Active" },
            new Position { Code = "POS-C", Name = "Posición C", Status = "Active" },
        };
        var laborRoles = new[]
        {
            new LaborRole { Code = "ROL-A", Name = "Rol A", Status = "Active" },
            new LaborRole { Code = "ROL-B", Name = "Rol B", Status = "Active" },
        };
        var unitType = new OrganizationUnitType { Code = "TIPO", Name = "Tipo" };
        db.AddRange(positions);
        db.AddRange(laborRoles);
        db.Add(unitType);
        await db.SaveChangesAsync();

        var units = new[]
        {
            new OrganizationUnit { Code = "UNI-A", Name = "Unidad A", OrganizationUnitTypeId = unitType.Id },
            new OrganizationUnit { Code = "UNI-B", Name = "Unidad B", OrganizationUnitTypeId = unitType.Id },
        };
        db.AddRange(units);
        db.AddRange(
            new PositionLaborRole { PositionId = positions[0].Id, LaborRoleId = laborRoles[0].Id, Status = "Active" },
            new PositionLaborRole { PositionId = positions[1].Id, LaborRoleId = laborRoles[0].Id, Status = "Inactive" },
            new PositionLaborRole { PositionId = positions[2].Id, LaborRoleId = laborRoles[1].Id, Status = "Active" });
        await db.SaveChangesAsync();
        db.AddRange(
            new OrganizationUnitPosition { PositionId = positions[0].Id, OrganizationUnitId = units[0].Id },
            new OrganizationUnitPosition { PositionId = positions[1].Id, OrganizationUnitId = units[0].Id },
            new OrganizationUnitPosition { PositionId = positions[2].Id, OrganizationUnitId = units[1].Id });
        await db.SaveChangesAsync();

        var service = new CrudService<Position>(db, null!);
        var byRole = await service.ListAsync(new PagedRequest(
            PageSize: 10,
            Filters: new Dictionary<string, string>
            {
                [PositionCatalogQueries.LaborRoleFilterName] = laborRoles[0].PublicId.ToString(),
            }));
        var byUnit = await service.ListAsync(new PagedRequest(
            PageSize: 10,
            Filters: new Dictionary<string, string>
            {
                [PositionCatalogQueries.OrganizationUnitFilterName] = units[0].PublicId.ToString(),
            }));
        var combined = await service.ListAsync(new PagedRequest(
            PageSize: 10,
            Filters: new Dictionary<string, string>
            {
                [PositionCatalogQueries.LaborRoleFilterName] = laborRoles[0].PublicId.ToString(),
                [PositionCatalogQueries.OrganizationUnitFilterName] = units[0].PublicId.ToString(),
            }));

        Assert.Equal(positions[0].PublicId, Assert.Single(byRole.Items).PublicId);
        Assert.Equal(
            new[] { positions[0].PublicId, positions[1].PublicId }.Order(),
            byUnit.Items.Select(position => position.PublicId).Order());
        Assert.Equal(positions[0].PublicId, Assert.Single(combined.Items).PublicId);
    }
}
