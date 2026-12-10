using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Tests;

public sealed partial class TechnicalPartialUpdateSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CustomScopeModelGeneratesStableCodeReusesIdentityAndPreservesHiddenPath()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var connection = await db.TechnicalConnections.SingleAsync(); connection.Type = "SqlServer";
        var connector = await db.Connectors.SingleAsync();
        var mechanism = new ConnectorAccessMechanismConfiguration { Id = Guid.NewGuid(), Name = "Personalizado", Kind = "SqlCustomCommand",
            Operations = new[] { "Query", "Grant", "Revoke", "Verify", "Rollback" }.Select(type => new ConnectorAccessMechanismOperation
                { OperationType = type, CommandTemplate = "SELECT CASE WHEN @ResourceExternalScope=N'A' THEN 1 ELSE 0 END" }).ToArray() };
        connector.OperationalConfigurationJson = JsonSerializer.Serialize(new { accountSource = "Custom", mechanisms = new[] { mechanism } }, Json);
        await db.SaveChangesAsync();
        var application = await db.BusinessApplications.SingleAsync();
        var service = Service(db);
        SaveTechnicalPermissionModelRequest Request(string code, string? scope) => new(code, "Nombre del permiso " + code,
            application.PublicId, connector.PublicId, null, new PutTechnicalPermissionResourceRequest { Code = "", ResourceType = "Object",
                ExternalReference = "VENTAS", ExternalReferenceType = "SqlCustomCommand", ExternalScope = scope, ResourcePath = "Ruta oculta conservada" },
            "SqlCustomCommand", "Descripción del permiso", "Medium", "Active", Operations: new[] { "Query", "Grant", "Revoke", "Verify", "Rollback" }.Select(type => new TechnicalPermissionOperationModel(null, type, "InheritConnector", null, null, null, null, "Active")).ToArray()) { AccessMechanismId = mechanism.Id };
        var first = await service.SaveTechnicalPermissionAsync(null, Request("A", " A "));
        var duplicate = await Assert.ThrowsAsync<InvalidOperationException>(() => service.SaveTechnicalPermissionAsync(null, Request("MISMO", "a")));
        Assert.Contains("Reutilizar recurso existente", duplicate.Message, StringComparison.Ordinal);
        var same = await service.SaveTechnicalPermissionAsync(null, Request("MISMO", "a") with
            { TechnicalAccessResourceId = first.TechnicalAccessResourceId, Resource = null });
        var second = await service.SaveTechnicalPermissionAsync(null, Request("B", "B"));
        Assert.StartsWith("RES-", first.Resource!.Code);
        Assert.Equal(first.TechnicalAccessResourceId, same.TechnicalAccessResourceId);
        Assert.Equal(first.Resource.Code, same.Resource!.Code);
        Assert.NotEqual(first.TechnicalAccessResourceId, second.TechnicalAccessResourceId);
        Assert.Equal("A", first.Resource.ExternalScope);
        Assert.Equal("Nombre del permiso A", first.Name); Assert.Equal("Descripción del permiso", first.Description);
        var creation = await db.ExecutionQueueItems.SingleAsync(value => value.PublicId == first.ModelChangeTaskId);
        creation.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await service.ApplyProposedModelByInternalTaskIdAsync(creation.Id);
        creation.Status = ExecutionQueueStatuses.Completed; await db.SaveChangesAsync();
        var before = (await service.GetTechnicalPermissionAsync(first.Id))!;
        var proposed = await service.SaveTechnicalPermissionAsync(first.Id,
            PutTechnicalPermissionRequest.From(before).ToSaveRequest() with { Name = "Nombre modificado", Status = "Active" });
        var task = await db.ExecutionQueueItems.SingleAsync(value => value.PublicId == proposed.ModelChangeTaskId);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await service.ApplyProposedModelByInternalTaskIdAsync(task.Id);
        await using var fresh = fixture.CreateContext();
        var after = (await Service(fresh).GetTechnicalPermissionAsync(first.Id))!;
        Assert.Equal("Nombre modificado", after.Name); Assert.Equal(first.Resource.Code, after.Resource!.Code);
        Assert.Equal("Ruta oculta conservada", after.Resource.ResourcePath);
        Assert.Equal(first.TechnicalAccessResourceId, after.TechnicalAccessResourceId);
        Assert.Equal("Nombre del permiso MISMO", (await Service(fresh).GetTechnicalPermissionAsync(same.Id))!.Name);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ScopedModelRejectsIncompatibleMechanismAndCommandsThatIgnoreScope()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var connection = await db.TechnicalConnections.SingleAsync(); connection.Type = "SqlServer";
        var connector = await db.Connectors.SingleAsync();
        var mechanism = new ConnectorAccessMechanismConfiguration { Id = Guid.NewGuid(), Name = "Personalizado", Kind = "SqlCustomCommand",
            Operations = new[] { "Query", "Grant", "Revoke", "Verify", "Rollback" }.Select(type => new ConnectorAccessMechanismOperation
                { OperationType = type, CommandTemplate = "SELECT 1" }).ToArray() };
        connector.OperationalConfigurationJson = JsonSerializer.Serialize(new { accountSource = "Native", mechanisms = new[] { mechanism } }, Json);
        await db.SaveChangesAsync();
        var app = await db.BusinessApplications.SingleAsync(); var service = Service(db);
        var request = new SaveTechnicalPermissionModelRequest("SCOPED", "Permiso", app.PublicId, connector.PublicId, null,
            new PutTechnicalPermissionResourceRequest { ResourceType = "Object", ExternalReference = "VENTAS",
                ExternalReferenceType = "SqlCustomCommand", ExternalScope = "A" }, "SqlCustomCommand", "", "Medium", "Active")
            { AccessMechanismId = mechanism.Id };
        Assert.Contains("@ResourceExternalScope", (await Assert.ThrowsAsync<InvalidOperationException>(() => service.SaveTechnicalPermissionAsync(null, request))).Message);
        Assert.Equal("El ámbito del Recurso Técnico no coincide con el destino SQL de la Aplicación.", (await Assert.ThrowsAsync<InvalidOperationException>(() => service.SaveTechnicalPermissionAsync(null,
            request with { Action = "SqlDatabaseRole", AccessMechanismId = null }))).Message);
        Assert.Equal(1, await db.TechnicalPermissions.CountAsync());
        Assert.Equal(1, await db.TechnicalAccessResources.CountAsync());
    }
}
