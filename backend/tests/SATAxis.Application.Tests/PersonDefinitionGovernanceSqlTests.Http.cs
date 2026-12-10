using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class PersonDefinitionGovernanceSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false)] [InlineData(true)]
    public async Task PublicSimpleAndIntegralCreationKeepTheWholeDefinitionPendingAndTheReceiptCarriesItsTask(bool integral)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (requester, approver) = await ActorsAsync(db); await PoliciesAsync(db, approver);
        var (pair, _, role) = await CatalogAsync(db);
        await fixture.StartAsync(provider =>
        {
            var scoped = provider.GetRequiredService<Infrastructure.Data.SataxisDbContext>();
            return new PersonsController(new CrudService<Person>(scoped, PartialUpdateSqlFixture.Audit(scoped)), null!,
                new Infrastructure.Operations.PersonPublicBoundaryService(scoped), null!, null!, null!, Tasks(scoped, requester),
                null!, Creation(scoped, requester), null!);
        });
        var input = Input(integral ? "HTTP_INTEGRAL" : "HTTP_SIMPLE");
        var body = integral ? JsonSerializer.Serialize(new CreateIntegralPersonRequest(input,
            [new(pair.PublicId, true, DateTimeOffset.UtcNow, null)], [role.PublicId], [], "Alta integral por HTTP."), new JsonSerializerOptions(JsonSerializerDefaults.Web))
            : JsonSerializer.Serialize(input, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var route = integral ? "/api/persons/integral" : "/api/persons";
        fixture.SetRole(SysRoleCodes.ReadOnlyUser);
        Assert.Equal(HttpStatusCode.Forbidden, await fixture.SendAsync(HttpMethod.Post, route, body));
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        Assert.Equal(HttpStatusCode.Created, await fixture.SendAsync(HttpMethod.Post, route, body));
        using var receipt = JsonDocument.Parse(fixture.LastResponseBody);
        Assert.False(receipt.RootElement.GetProperty("saved").GetBoolean());
        var personId = receipt.RootElement.GetProperty("id").GetGuid();
        Assert.Equal(receipt.RootElement.GetProperty("reconciliationTaskId").GetGuid(),
            receipt.RootElement.GetProperty("task").GetProperty("id").GetGuid());
        Assert.Empty(await db.Persons.ToArrayAsync()); Assert.Empty(await db.PersonOrganizationalAssignments.ToArrayAsync());
        Assert.Empty(await db.PersonAdditionalLaborRoleAssignments.ToArrayAsync());
        Assert.Equal(HttpStatusCode.NotFound, await fixture.SendAsync(HttpMethod.Get, $"/api/persons/{personId}", "{}"));
        var task = await db.ExecutionQueueItems.SingleAsync();
        db.ChangeTracker.Clear();
        foreach (var flow in await db.ApprovalWorkflows.ToArrayAsync())
            Assert.Equal(UseCaseHttpStatus.Ok, (await Tasks(db, approver).ApproveAsync(task.PublicId, new("Apruebo alcance HTTP", flow.PublicId))).Status);
        await RunHandlerAsync(db, task.Id, requester);
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Get, $"/api/persons/{personId}", "{}"));
        Assert.Equal(integral ? 1 : 0, await db.PersonOrganizationalAssignments.CountAsync());
        Assert.Equal(integral ? 1 : 0, await db.PersonAdditionalLaborRoleAssignments.CountAsync());
    }
}
