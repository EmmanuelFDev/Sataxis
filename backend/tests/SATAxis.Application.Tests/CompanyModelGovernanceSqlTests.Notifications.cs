using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class CompanyModelGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CompanyHttpCommandNotifiesBothRequestsAndAppliesOnlyTheApprovedRetry()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext();
        var (requester, approver, company) = await SeedAsync(setup);
        await fixture.StartAsync(provider =>
        {
            var db = provider.GetRequiredService<SataxisDbContext>();
            return new CompaniesController(new CrudService<Company>(db, PartialUpdateSqlFixture.Audit(db)),
                null!, Service(db, requester));
        });
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        await CatalogCommandApprovalSqlAssertions.VerifyRejectedRetryAsync(fixture,
            () => fixture.Client.PatchAsJsonAsync($"/api/companies/{company.PublicId}",
                new { rowVersion = company.RowVersion, operationReason = "Corrección institucional", changes = new { name = "Nombre revisado" } }),
            db => db.Companies.AsNoTracking().Where(x => x.PublicId == company.PublicId).Select(x => x.Name).SingleAsync(),
            async (db, id) => { await Service(db, requester).ApplyByInternalTaskIdAsync(id); },
            new Actor(approver), approver.Id, "Nombre revisado");
    }
}
