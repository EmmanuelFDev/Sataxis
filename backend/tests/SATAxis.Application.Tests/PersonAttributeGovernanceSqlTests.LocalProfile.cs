using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class PersonAttributeGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PersonProfileUpdatesCompanyCostCenterAndLinkedUserAfterApprovalWithoutWorker()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver, person) = await SeedAsync(db, activate: false);
        var company = new Company { Code = "PERSONA-LOCAL", Name = "Empresa" };
        db.Companies.Add(company);
        await db.SaveChangesAsync();
        var center = new CostCenter { Code = "LOCAL-COSTO", Name = "Centro", CompanyId = company.Id };
        db.CostCenters.Add(center);
        await db.SaveChangesAsync();
        var audit = PartialUpdateSqlFixture.Audit(db);
        var tasks = new AccessChangeTaskApplicationService(db, new LocalModelChangeTestActor(requester).ForSubmission(), audit: audit);
        var proposed = Copy(person);
        proposed.CompanyId = company.Id;
        proposed.CostCenterId = center.Id;
        proposed.FirstName = "Aprobada";
        proposed.Email = "aprobada@example.invalid";
        var result = await tasks.UpdatePersonByInternalIdAsync(person.Id, proposed, operationReason: "Cambiar datos de la Identidad");
        var receipt = Assert.IsType<GovernedUpdateReceipt>(result.Value);
        var task = Assert.IsType<AccessChangeTaskDto>(receipt.Task);
        Assert.Equal(ModelChangeRequestStatuses.PendingApproval, task.ApplicationStatus);
        Assert.Empty(await db.ExecutionQueueItems.AsNoTracking().ToArrayAsync());
        Assert.Null((await db.Persons.AsNoTracking().SingleAsync()).CostCenterId);

        var flow = await db.ApprovalWorkflows.AsNoTracking().SingleAsync(x => x.SourceId == task.Id);
        var approved = Assert.IsType<AccessChangeTaskDto>((await Tasks(db, approver).ApproveAsync(task.Id, new("Revisado", flow.PublicId))).Value);
        Assert.Equal(ModelChangeRequestStatuses.Applied, approved.ApplicationStatus);
        var effective = await db.Persons.AsNoTracking().SingleAsync();
        Assert.Equal(company.Id, effective.CompanyId);
        Assert.Equal(center.Id, effective.CostCenterId);
        var linked = await db.SysUsers.AsNoTracking().SingleAsync(row => row.PersonId == person.Id);
        Assert.Equal(proposed.Email, linked.Email);
        Assert.Equal(proposed.FullName, linked.DisplayName);
        Assert.Empty(await db.ExecutionQueueItems.AsNoTracking().ToArrayAsync());
    }
}
