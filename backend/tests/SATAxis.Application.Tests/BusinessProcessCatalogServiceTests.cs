using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed class BusinessProcessCatalogServiceTests
{
    [Theory]
    [InlineData("", "Proceso", "Active", "Código")]
    [InlineData("PROC", "", "Active", "Nombre")]
    [InlineData("PROC", "Proceso", "Unknown", "Estado")]
    public async Task PublicBoundaryRejectsInvalidCatalogValues(
        string code,
        string name,
        string status,
        string expectedField)
    {
        await using var db = CreateDatabase();
        var boundary = new RelationshipPublicBoundaryService(db);

        var result = await boundary.ResolveAsync(new SaveBusinessProcessRequest(
            null,
            code,
            name,
            string.Empty,
            status));

        Assert.Equal(OperationStatus.ValidationError, result.Status);
        Assert.Contains(expectedField, result.Error);
    }

    [Fact]
    public async Task PublicBoundaryTrimsValuesAndNormalizesStatus()
    {
        await using var db = CreateDatabase();
        var boundary = new RelationshipPublicBoundaryService(db);

        var result = await boundary.ResolveAsync(new SaveBusinessProcessRequest(
            null,
            " PROC ",
            " Proceso ",
            " Descripción ",
            "inactive"));

        Assert.Equal(OperationStatus.Success, result.Status);
        Assert.Equal("PROC", result.Value!.Code);
        Assert.Equal("Proceso", result.Value.Name);
        Assert.Equal("Descripción", result.Value.Description);
        Assert.Equal("Inactive", result.Value.Status);
    }

    [Fact]
    public async Task ListAsyncAppliesSearchStatusAndCompanyScopeBeforePagination()
    {
        await using var db = CreateDatabase();
        var company = new Company { Code = "NOV", Name = "Novasys", LegalName = "Novasys", TaxId = "1" };
        db.Companies.Add(company);
        await db.SaveChangesAsync();
        db.BusinessProcesses.AddRange(
            new BusinessProcess { Code = "GLOBAL", Name = "Proceso global", Description = "Común", Status = "Active" },
            new BusinessProcess { CompanyId = company.Id, Code = "CLI", Name = "Gestión de clientes", Description = "Clientes", Status = "Active" },
            new BusinessProcess { CompanyId = company.Id, Code = "OLD", Name = "Proceso anterior", Description = "Legado", Status = "Inactive" });
        await db.SaveChangesAsync();

        var service = new BusinessProcessCatalogService(db);
        var companyResult = await service.ListAsync(new PagedRequest(
            1,
            10,
            "clientes",
            "name",
            "asc",
            new Dictionary<string, string> { ["status"] = "Active", ["companyId"] = company.PublicId.ToString() }));
        var globalResult = await service.ListAsync(new PagedRequest(
            1,
            10,
            null,
            "name",
            "asc",
            new Dictionary<string, string> { ["companyScope"] = "global" }));

        Assert.Equal(1, companyResult.Total);
        Assert.Equal("CLI", Assert.Single(companyResult.Items).Code);
        Assert.Equal(1, globalResult.Total);
        Assert.Equal("GLOBAL", Assert.Single(globalResult.Items).Code);
    }

    private static SataxisDbContext CreateDatabase()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase($"business-process-catalog-{Guid.NewGuid():N}")
            .Options;
        return new SataxisDbContext(options);
    }
}
