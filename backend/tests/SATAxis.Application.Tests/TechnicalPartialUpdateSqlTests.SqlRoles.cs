using System.Net;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Tests;

public sealed partial class TechnicalPartialUpdateSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SqlRoleRightsSurviveGovernedPatchApplicationRollbackAndRetry()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        Guid applicationId;
        Guid connectorId;
        await using (var db = fixture.CreateContext())
        {
            applicationId = (await db.BusinessApplications.SingleAsync()).PublicId;
            connectorId = (await db.Connectors.SingleAsync()).PublicId;
            (await db.TechnicalConnections.SingleAsync()).Type = TechnicalConnectionTypes.SqlServer;
            await db.SaveChangesAsync();
        }
        await StartTechnicalHttpAsync(fixture);
        var resource = NewResourceJson("SQL_TABLE", "dbo.Facturas");
        resource["resourceType"] = "Object"; resource["externalReferenceType"] = "SqlObjectGrant";
        var task = await ProposeTechnicalPatchAsync(fixture, true, seed.Role, new()
        {
            ["materializationMode"] = "PlatformEntitlement", ["defaultTargetScope"] = "RoleOnly",
            ["businessApplicationId"] = applicationId, ["connectorId"] = connectorId,
            ["action"] = "SqlObjectGrant", ["accessRight"] = "SELECT", ["resource"] = resource
        });
        await ApplyTechnicalAndVerifyRetryAsync(fixture, true, seed.Role, task, verifyRollback: true);
        foreach (var right in new[] { "SELECT", "INSERT", "UPDATE", "DELETE", "REFERENCES" })
        {
            if (right != "SELECT")
            {
                task = await ProposeTechnicalPatchAsync(fixture, true, seed.Role, new() { ["accessRight"] = right });
                await ApplyTechnicalAndVerifyRetryAsync(fixture, true, seed.Role, task, verifyRollback: true);
            }
            await using var verify = fixture.CreateContext();
            var saved = (await Service(verify).GetTechnicalRoleAsync(seed.Role))!;
            Assert.Equal("SqlObjectGrant", saved.Action); Assert.Equal(right, saved.AccessRight);
            Assert.Contains("SqlObjectGrant", saved.AllowedActions);
            Assert.Equal("SqlObjectGrant", saved.Resource!.ExternalReferenceType);
            Assert.All(saved.Operations!, operation => Assert.Equal("Automatic", operation.EffectiveExecutionMode));
            Assert.Equal(right, (await ReadPutAsync(verify, true, seed.Role))["accessRight"]!.GetValue<string>());
            var snapshot = await verify.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == task);
            Assert.Equal(right, JsonNode.Parse(snapshot.AfterJson)!["AccessRight"]!.GetValue<string>());
        }
        await using (var verify = fixture.CreateContext())
        {
            var version = (await ReadPutAsync(verify, true, seed.Role))["rowVersion"]!.GetValue<string>();
            Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Patch, TechnicalRoute(true, seed.Role),
                Patch(version, new() { ["accessRight"] = "EXECUTE" })));
        }
        task = await ProposeTechnicalPatchAsync(fixture, true, seed.Role, new()
        {
            ["materializationMode"] = "LogicalContainer", ["defaultTargetScope"] = "ContentsOnly",
            ["businessApplicationId"] = null, ["connectorId"] = null,
            ["action"] = "", ["accessRight"] = "", ["resource"] = null, ["technicalAccessResourceId"] = null,
            ["operations"] = new JsonArray()
        });
        await ApplyTechnicalAndVerifyRetryAsync(fixture, true, seed.Role, task, verifyRollback: true);
        await using var final = fixture.CreateContext();
        var logical = (await Service(final).GetTechnicalRoleAsync(seed.Role))!;
        Assert.Equal("", logical.Action); Assert.Equal("", logical.AccessRight); Assert.Null(logical.Resource);
    }
}
