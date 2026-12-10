using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class PersonDefinitionGovernanceSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false)] [InlineData(true)]
    public async Task ImpactHttpPreservesTheGovernedReceiptWithoutApplyingAssignmentOrRemoval(bool remove)
    {
        await using var fixture = new PartialUpdateSqlFixture { ApplyPublicIdentifierResponseFilter = true };
        await fixture.InitializeAsync(); await using var db = fixture.CreateContext();
        var (requester, approver) = await ActorsAsync(db); var source = await RemovalSourceAsync(db);
        var person = await db.Persons.SingleAsync(); var role = await db.LaborRoles.SingleAsync();
        if (remove) await RemovalPolicyAsync(db, approver);
        else
        {
            db.Remove(source); await db.SaveChangesAsync();
            db.Add(new ActionGovernancePolicy { Code = "ASSIGN", Name = "Alta adicional", EntityType = nameof(Person),
                OperationType = ExecutionOperationTypes.AddAdditionalLaborRole, ExecutionMode = ActionExecutionModes.Governed, Status = "Active",
                RequiredApprovalCount = 1, ApprovalLevels = [new() { UserId = approver.PublicId }] }); await db.SaveChangesAsync();
        }
        await fixture.StartAsync(provider =>
        {
            var requestDb = provider.GetRequiredService<SataxisDbContext>();
            return new PersonsController(new CrudService<Person>(requestDb, PartialUpdateSqlFixture.Audit(requestDb)), null!,
                new PersonPublicBoundaryService(requestDb), null!, RemovalImpact(requestDb, requester), null!, Tasks(requestDb, requester),
                null!, null!, new AccessCatalogPublicBoundaryService(requestDb));
        });
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        var route = remove ? $"/api/persons/{person.PublicId}/laborroleassignments/{source.PublicId}/removeimpact"
            : $"/api/persons/{person.PublicId}/laborroles/{role.PublicId}/assignimpact";
        var status = await fixture.SendAsync(HttpMethod.Post, route, "{\"reason\":\"Cambio solicitado desde HTTP\"}");
        Assert.True(status == HttpStatusCode.OK, $"HTTP {(int)status}: {fixture.LastResponseBody}");
        var response = JsonSerializer.Deserialize<AccessImpactResultResponse>(fixture.LastResponseBody, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.True(response!.Success); Assert.NotNull(response.ModelChangeTask);
        await using var check = fixture.CreateContext(); var task = await check.ExecutionQueueItems.SingleAsync();
        Assert.Equal(task.PublicId, response.ModelChangeTask.Id); Assert.Single(await check.ApprovalWorkflows.ToArrayAsync());
        Assert.Equal(remove ? 1 : 0, await check.PersonAdditionalLaborRoleAssignments.CountAsync());
        Assert.Empty(await check.AccessRemediationTasks.ToArrayAsync());
    }

    [Fact]
    public void ImpactResponseKeepsItsPreviousJsonShapeWhenThereIsNoModelProposal()
    {
        var response = new AccessImpactResultResponse(true, "Operación aplicada", [], new Dictionary<string, object?>());
        var json = JsonSerializer.Serialize(response, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.DoesNotContain("modelChangeTask", json, StringComparison.Ordinal);
    }
}
