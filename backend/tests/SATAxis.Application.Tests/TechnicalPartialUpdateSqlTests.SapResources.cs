using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Tests;

public sealed partial class TechnicalPartialUpdateSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SapRoleAndPermissionHttpModelsPreserveThePfcgReferenceAndOfferItForReuse()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await SeedAsync(fixture);
        Guid applicationId;
        Guid connectorId;
        var mechanismId = Guid.NewGuid();
        await using (var db = fixture.CreateContext())
        {
            applicationId = (await db.BusinessApplications.SingleAsync()).PublicId;
            var connector = await db.Connectors.SingleAsync();
            connectorId = connector.PublicId;
            (await db.TechnicalConnections.SingleAsync()).Type = TechnicalConnectionTypes.SapRoles;
            connector.OperationalConfigurationJson = JsonSerializer.Serialize(new { mechanisms = new[]
            {
                new ConnectorAccessMechanismConfiguration { Id = mechanismId, Name = "Roles SAP", Kind = "SapRoleProfile" }
            } }, Json);
            await db.SaveChangesAsync();
        }
        await StartTechnicalHttpAsync(fixture);
        var roleRequest = new SaveTechnicalRoleModelRequest("SAP_PARENT", "Compuesto SAP", applicationId, connectorId,
            "Prueba de contrato HTTP", "Low", "Active", [], MaterializationMode: "PlatformEntitlement", DefaultTargetScope: "RoleOnly",
            Resource: new PutTechnicalRoleResourceRequest { Code = "SAP_RESOURCE", ResourceType = "PlatformRole",
                ExternalReference = "ZSAX_PARENT", ExternalReferenceType = "SapRole" }, Operations: [])
            { Action = "SapRoleProfile", AccessMechanismId = mechanismId };
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Post, "/api/technicalaccessmodels/technicalroles", JsonSerializer.Serialize(roleRequest, Json)));
        var proposed = JsonSerializer.Deserialize<TechnicalRoleModelReadModel>(fixture.LastResponseBody, Json)!;
        await using (var db = fixture.CreateContext())
        {
            var task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == proposed.ModelChangeTaskId);
            task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
            await Service(db).ApplyProposedModelByInternalTaskIdAsync(task.Id);
            task.Status = ExecutionQueueStatuses.Completed; await db.SaveChangesAsync();
        }
        await using (var db = fixture.CreateContext())
        {
            var saved = (await Service(db).GetTechnicalRoleAsync(proposed.Id))!;
            Assert.Equal("SapRole", saved.Resource!.ExternalReferenceType);
            Assert.Equal("PlatformRole", saved.Resource.ResourceType);
            Assert.Equal("ZSAX_PARENT", saved.Resource.ExternalReference);
            Assert.Equal("RoleOnly", saved.DefaultTargetScope);
            var eligible = Assert.Single(await Service(db).GetEligibleResourcesAsync(connectorId, applicationId, "SapRoleProfile"));
            Assert.Equal(saved.TechnicalAccessResourceId, eligible.Id);
        }
        var permissionRequest = new SaveTechnicalPermissionModelRequest("SAP_PERMISSION", "Acceso al mismo rol", applicationId, connectorId,
            proposed.TechnicalAccessResourceId, null, "SapRoleProfile", "Reutilización del destino PFCG", "Low", "Active",
            Operations: new[] { "Query", "Grant", "Revoke", "Verify", "Rollback" }.Select(operation =>
                new TechnicalPermissionOperationModel(null, operation, "InheritConnector", null, null, null, null, "Active")).ToArray())
            { AccessMechanismId = mechanismId };
        var permissionStatus = await fixture.SendAsync(HttpMethod.Post, "/api/technicalaccessmodels/technicalpermissions", JsonSerializer.Serialize(permissionRequest, Json));
        Assert.True(permissionStatus == HttpStatusCode.OK, fixture.LastResponseBody);
        var permission = JsonNode.Parse(fixture.LastResponseBody)!;
        Assert.Equal("SapRole", permission["resource"]!["externalReferenceType"]!.GetValue<string>());
        Assert.Equal(proposed.TechnicalAccessResourceId, permission["technicalAccessResourceId"]!.GetValue<Guid>());
        await using var final = fixture.CreateContext();
        Assert.Equal(1, await final.TechnicalAccessResources.CountAsync(x => x.ExternalReference == "ZSAX_PARENT"));
    }
}
