using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed class CostCenterCompanyScopeTests
{
    [Fact]
    public async Task PublicBoundaryAcceptsAndProjectsCostCenterWithoutCompany()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase($"CostCenterWithoutCompany-{Guid.NewGuid():N}")
            .Options;
        await using var db = new SataxisDbContext(options);
        var boundary = new RelationshipPublicBoundaryService(db);

        var resolution = await boundary.ResolveAsync(new SaveCostCenterRequest(
            "CC-GLOBAL",
            "Centro global",
            null,
            "Active"));

        Assert.Equal(OperationStatus.Success, resolution.Status);
        var entity = Assert.IsType<CostCenter>(resolution.Value);
        Assert.Null(entity.CompanyId);
        db.CostCenters.Add(entity);
        await db.SaveChangesAsync();

        var response = await boundary.ToResponseAsync(entity);
        Assert.Null(response.CompanyId);
    }

    [Fact]
    public async Task PersonCanUseActiveCostCenterRegardlessOfStoredCompany()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase($"CostCenterRelationshipWithoutCompany-{Guid.NewGuid():N}")
            .Options;
        await using var db = new SataxisDbContext(options);
        var company = new Company { Code = "EMP-LEGACY", Name = "Empresa histórica" };
        db.Companies.Add(company);
        await db.SaveChangesAsync();
        var costCenter = new CostCenter
        {
            Code = "CC-LEGACY",
            Name = "Centro histórico",
            CompanyId = company.Id,
            Status = "Active"
        };
        db.CostCenters.Add(costCenter);
        await db.SaveChangesAsync();

        var validation = await FormalOrganizationValidation.ValidatePersonCostCenterAsync(
            db,
            companyId: null,
            costCenter.Id,
            CancellationToken.None);

        Assert.Null(validation);
    }
}
