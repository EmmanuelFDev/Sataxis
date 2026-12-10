using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class PersonAttributeGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task InactivePersonCanEditProfileWithoutReactivatingExistingCostCenter()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var company = new Company { Code = "COMP", Name = "Empresa" };
        db.Add(company); await db.SaveChangesAsync();
        var center = new CostCenter { Code = "RET", Name = "Asignado", CompanyId = company.Id, Status = "Inactive" };
        var other = new CostCenter { Code = "NEW", Name = "No asignado", CompanyId = company.Id, Status = "Inactive" };
        db.AddRange(center, other); await db.SaveChangesAsync();
        var person = NewPerson("RETENIDO");
        person.CompanyId = company.Id; person.CostCenterId = center.Id; person.EmploymentStatus = "Inactive";
        db.Add(person); await db.SaveChangesAsync();

        var original = Copy(person);
        var otherCenter = Copy(person); otherCenter.CostCenterId = other.Id;
        Assert.Equal(UseCaseHttpStatus.Conflict, (await Tasks(db).UpdatePersonByInternalIdAsync(person.Id,
            otherCenter)).Status);
        var activate = Copy(person); activate.EmploymentStatus = "Active";
        Assert.Equal(UseCaseHttpStatus.Conflict, (await Tasks(db).UpdatePersonByInternalIdAsync(person.Id,
            activate)).Status);
        var changed = Copy(person); changed.Notes = "Descripción corregida";
        var result = await Tasks(db).UpdatePersonByInternalIdAsync(person.Id, changed, requestedProperties: ["notes"]);
        Assert.Equal(UseCaseHttpStatus.Accepted, result.Status);
        var task = await db.ExecutionQueueItems.SingleAsync();
        task.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        await Formal(db).ApplyPersonProfileByInternalTaskIdAsync(task.Id);
        await using var verify = fixture.CreateContext();
        var saved = await verify.Persons.SingleAsync();
        Assert.Equal("Descripción corregida", saved.Notes);
        Assert.Equal(original.CostCenterId, saved.CostCenterId);
    }
}
