using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class CostCenterGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AnEmptyCenterSelectedByAPendingPersonCannotBeDeletedImmediately()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db, approvals: false);
        await ExplicitGovernanceTestPolicies.ImmediateAsync(db, nameof(CostCenter));
        var person = data.Person;
        var input = new Person { RowVersion = person.RowVersion, EmployeeNumber = person.EmployeeNumber,
            FirstName = person.FirstName, LastName = person.LastName, Email = person.Email, DocumentNumber = person.DocumentNumber,
            EmploymentType = person.EmploymentType, EmploymentStatus = person.EmploymentStatus, HireDate = person.HireDate,
            TerminationDate = person.TerminationDate, CompanyId = person.CompanyId, CostCenterId = data.Type.Id, Notes = person.Notes };
        var tasks = new AccessChangeTaskApplicationService(db, new Actor(data.Requester));
        Assert.Equal(UseCaseHttpStatus.Accepted, (await tasks.UpdatePersonByInternalIdAsync(person.Id, input,
            requestedProperties: ["costCenterId"], operationReason: "Seleccionar Centro de Costo.")).Status);
        var deletion = new FormalOrganizationLifecycleService(db, PartialUpdateSqlFixture.Audit(db), null!, tasks);
        await Assert.ThrowsAsync<ResourceVersionConflictException>(() => deletion.DeleteCostCenterAsync(data.Type.PublicId, operationReason: "Eliminar Centro todavía vacío."));
        Assert.False((await db.CostCenters.IgnoreQueryFilters().AsNoTracking().SingleAsync()).IsDeleted);
        Assert.Null((await db.Persons.AsNoTracking().SingleAsync()).CostCenterId);
        Assert.Single(await db.ExecutionQueueItems.ToArrayAsync());
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false)] [InlineData(true)]
    public async Task CenterSelectionAndPersonProfileCannotFreezeIncompatibleVersions(bool centerFirst)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db, approvals: false);
        var person = data.Person;
        var input = new Person { RowVersion = person.RowVersion, EmployeeNumber = person.EmployeeNumber,
            FirstName = person.FirstName, LastName = person.LastName, Email = person.Email, DocumentNumber = person.DocumentNumber,
            EmploymentType = person.EmploymentType, EmploymentStatus = person.EmploymentStatus, HireDate = person.HireDate,
            TerminationDate = person.TerminationDate, CompanyId = person.CompanyId, CostCenterId = person.CostCenterId, Notes = "Notas propuestas" };
        var tasks = new AccessChangeTaskApplicationService(db, new Actor(data.Requester));
        Task<UseCaseResponse> Center() => SaveAsync(Service(db, data), data, Request(data, "personIds"));
        Task<UseCaseResponse> Profile() => tasks.UpdatePersonByInternalIdAsync(person.Id, input, requestedProperties: ["notes"], operationReason: "Modificar Notas.");
        var accepted = centerFirst ? await Center() : await Profile(); Assert.True((int)accepted.Status < 300);
        var task = await db.ExecutionQueueItems.SingleAsync(); var notices = await db.NotificationOccurrences.CountAsync();
        if (centerFirst) await Assert.ThrowsAsync<ResourceVersionConflictException>(Profile);
        else await Assert.ThrowsAsync<ResourceVersionConflictException>(Center);
        Assert.Equal(task.PublicId, (await db.ExecutionQueueItems.AsNoTracking().SingleAsync()).PublicId);
        Assert.Equal(notices, await db.NotificationOccurrences.CountAsync());
        Assert.Null((await db.Persons.AsNoTracking().SingleAsync()).CostCenterId);
    }
}
