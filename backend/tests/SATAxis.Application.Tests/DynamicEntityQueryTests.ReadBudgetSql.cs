using Microsoft.EntityFrameworkCore;
using SATAxis.Application.DynamicQueries;
using SATAxis.Application.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Application.Tests;

public sealed partial class DynamicEntityQueryTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task PagedCrudAndDynamicSearchBoundWideRowsAndStillReturnOneHundredNormalRows()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext();
        var wide = new ExecutionQueueItem { JobType = "Fila ancha de prueba", PayloadJson = new string('x', 6_100_000) };
        setup.Add(wide); await setup.SaveChangesAsync();
        await using var db = fixture.CreateContext();
        var crud = CreateCrudService<ExecutionQueueItem>(db);
        var dynamic = CreateService<ExecutionQueueItem>(db);
        var crudCapacity = await Assert.ThrowsAnyAsync<InvalidOperationException>(() => crud.ListAsync(new PagedRequest(1, 100)));
        Assert.Equal(ReportReadBudget.Capacity().Message, crudCapacity.Message);
        var dynamicCapacity = await Assert.ThrowsAnyAsync<InvalidOperationException>(() => dynamic.SearchAsync<ExecutionQueueItemDynamicQueryDto>(
            new EntityGetManyDto { Pagination = new() { Page = 1, Size = 100 }, Fields = ["Id"] }));
        Assert.Equal(ReportReadBudget.Capacity().Message, dynamicCapacity.Message);
        wide.IsDeleted = true;
        setup.AddRange(Enumerable.Range(0, 100).Select(index => new ExecutionQueueItem { JobType = $"Normal-{index:D3}" }));
        await setup.SaveChangesAsync();
        var normal = await crud.ListAsync(new PagedRequest(1, 100));
        Assert.Equal(100, normal.Total); Assert.Equal(100, normal.Items.Count);
        var page = await dynamic.SearchAsync<ExecutionQueueItemDynamicQueryDto>(new EntityGetManyDto
        { Pagination = new() { Page = 1, Size = 100 }, Fields = ["Id"], GetPaginationInfo = true });
        Assert.Equal(100, page.PaginationInfo!.RecordCount); Assert.Equal(100, page.Records.Count);
        Assert.Empty(db.ChangeTracker.Entries());
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task DynamicPageBudgetAlsoCoversTheRelatedDataLoadedForItsRows()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext();
        var company = new Company { Code = "PRESUPUESTO", Name = "Empresa con texto largo",
            Description = new string('x', 1_000_000) };
        setup.Add(company); await setup.SaveChangesAsync();
        setup.AddRange(Enumerable.Range(0, 20).Select(index => new Person { CompanyId = company.Id,
            EmployeeNumber = $"BUDGET-{index:D3}", FirstName = "Persona", LastName = "Prueba" }));
        await setup.SaveChangesAsync();
        await using var db = fixture.CreateContext(); var service = CreateService<Person>(db);
        EntityGetManyDto Query(int size) => new() { Pagination = new() { Page = 1, Size = size },
            Fields = ["Id", "Company.Description"], Expand = ["Company"], GetPaginationInfo = true };
        var one = await service.SearchAsync<PersonDynamicQueryDto>(Query(1));
        Assert.Single(one.Records); Assert.Equal(20, one.PaginationInfo!.RecordCount);
        var capacity = await Assert.ThrowsAnyAsync<InvalidOperationException>(() => service.SearchAsync<PersonDynamicQueryDto>(Query(100)));
        Assert.Equal(ReportReadBudget.Capacity().Message, capacity.Message);
        Assert.Single((await service.SearchAsync<PersonDynamicQueryDto>(Query(1))).Records);
        Assert.Empty(db.ChangeTracker.Entries());
    }
}
