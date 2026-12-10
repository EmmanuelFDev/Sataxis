using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Tests;

public sealed partial class BusinessProcessGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ProcessHttpCommandNotifiesBothRequestsAndAppliesOnlyTheApprovedRetry()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext();
        var data = await SeedAsync(setup);
        await StartHttpAsync(fixture, data);
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        await CatalogCommandApprovalSqlAssertions.VerifyRejectedRetryAsync(fixture,
            () => fixture.Client.PatchAsJsonAsync($"/api/businessprocesses/{data.Type.PublicId}",
                new { rowVersion = data.Type.RowVersion, operationReason = "Actualización solicitada", changes = new { name = "Nombre revisado" } }),
            db => db.BusinessProcesses.AsNoTracking().Where(x => x.PublicId == data.Type.PublicId).Select(x => x.Name).SingleAsync(),
            async (db, id) => { await Service(db, data).ApplyByInternalTaskIdAsync(id); },
            new Actor(data.Approver), data.Approver.Id, "Nombre revisado");
    }
}
