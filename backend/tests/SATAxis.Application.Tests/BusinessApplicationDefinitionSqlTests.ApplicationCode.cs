using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class BusinessApplicationDefinitionSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ApplicationCodeChangesOnlyWithAProvenStableSqlDestination()
    {
        await using var fixture = Fixture();
        await fixture.InitializeAsync();
        var connectorId = await SeedConnectorAsync(fixture);
        await using var db = fixture.CreateContext();
        var connector = await db.Connectors.SingleAsync();
        var mechanism = new ConnectorAccessMechanismConfiguration
        {
            Id = MechanismId, Name = "Tabla de accesos", Kind = "SqlEntitlementTable", Schema = "dbo", Table = "Accesos",
            AccountColumn = "Cuenta", AccessColumn = "Acceso", ApplicationColumn = "Aplicacion", ApplicationIdentifierType = "Text"
        };
        connector.OperationalConfigurationJson = JsonSerializer.Serialize(new { mechanisms = new[] { mechanism } }, Json);
        await db.SaveChangesAsync();
        var initial = Request(connectorId);
        var permission = Assert.Single(initial.Permissions);
        var physical = permission.Definition! with
        {
            Action = mechanism.Kind,
            Resource = new() { Code = "", ResourceType = "Object", ExternalReference = "AUTORIZACION", ExternalReferenceType = mechanism.Kind }
        };
        await Definitions(db).SaveAsync(null, initial with
        {
            Permissions = [permission with { Definition = physical }], Roles = [],
            ConnectorConfigurations = [new(connectorId, "COMERCIAL", null)]
        });
        foreach (var taskId in await db.ExecutionQueueItems.Select(x => x.Id).ToArrayAsync()) await ApplyAsync(fixture, taskId);
        db.ChangeTracker.Clear();
        var actor = await LocalModelChangeTestActor.CreateAsync(db);
        var catalog = await db.BusinessApplications.AsNoTracking().SingleAsync();
        var link = await db.BusinessApplicationConnectors.AsNoTracking().SingleAsync();
        var resource = await db.TechnicalAccessResources.AsNoTracking().SingleAsync();
        Assert.Equal(SqlTableApplicationIdentifier.Scope(mechanism, "COMERCIAL"), resource.ExternalScope);

        var rename = new SaveBusinessApplicationDefinitionRequest(
            PutBusinessApplicationRequest.From(catalog).ToSaveRequest() with { Code = "GESTION-COMERCIAL" },
            Convert.ToBase64String(catalog.RowVersion), [], [], "Actualizar el código del catálogo");
        var queueCount = await db.ExecutionQueueItems.CountAsync();
        var result = await LocalDefinitions(db, actor).SaveAsync(catalog.PublicId, rename);
        Assert.Equal(ModelChangeRequestStatuses.Applied, result.GovernedTask?.ApplicationStatus);
        Assert.Equal("GESTION-COMERCIAL", result.Application.Code);
        Assert.Equal("COMERCIAL", (await db.BusinessApplicationConnectors.AsNoTracking().SingleAsync()).ExternalApplicationIdentifier);
        Assert.Equal(resource.RowVersion, (await db.TechnicalAccessResources.AsNoTracking().SingleAsync()).RowVersion);
        Assert.Equal(queueCount, await db.ExecutionQueueItems.CountAsync());

        var updated = await db.BusinessApplications.AsNoTracking().SingleAsync();
        var another = rename with
        {
            Application = rename.Application with { Code = "OTRO-CODIGO" },
            RowVersion = Convert.ToBase64String(updated.RowVersion)
        };
        await Assert.ThrowsAsync<ResourceVersionConflictException>(() => LocalDefinitions(db, actor).SaveAsync(catalog.PublicId,
            another with { ConnectorConfigurations = [new(connectorId, "OTRA-CLAVE", Convert.ToBase64String(link.RowVersion))] }));

        db.Add(new ConnectorOperationConfiguration { ConnectorId = connector.Id, OperationType = "Grant",
            ExecutionMode = "Automatic", CommandTemplate = "SELECT @ApplicationCode" });
        await db.SaveChangesAsync();
        var blocked = await Assert.ThrowsAsync<ResourceVersionConflictException>(
            () => LocalDefinitions(db, actor).SaveAsync(catalog.PublicId, another));
        Assert.Contains("usa el código de la Aplicación", blocked.Message);
        Assert.Equal(updated.Code, (await db.BusinessApplications.AsNoTracking().SingleAsync()).Code);
        Assert.Equal(queueCount, await db.ExecutionQueueItems.CountAsync());
        Assert.Single(await db.ModelChangeRequests.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ApplicationCodeRejectsSqlWithoutAnIndependentIdentifier()
    {
        await using var fixture = Fixture();
        await fixture.InitializeAsync();
        var connectorId = await SeedConnectorAsync(fixture);
        await using var db = fixture.CreateContext();
        var actor = await LocalModelChangeTestActor.CreateAsync(db);
        var connector = await db.Connectors.SingleAsync(x => x.PublicId == connectorId);
        var app = new BusinessApplication { Code = "COMERCIAL", Name = "Comercial" };
        db.Add(app);
        await db.SaveChangesAsync();
        db.Add(new BusinessApplicationConnector { BusinessApplicationId = app.Id, ConnectorId = connector.Id });
        await db.SaveChangesAsync();
        var proposal = PutBusinessApplicationRequest.From(app).ToSaveRequest() with { Code = "GESTION-COMERCIAL" };
        var result = await Assert.ThrowsAsync<ResourceVersionConflictException>(
            () => LocalDefinitions(db, actor).SaveAsync(app.PublicId, new(proposal,
                Convert.ToBase64String(app.RowVersion), [], [], "Actualizar el código")));
        Assert.Contains("identificador externo", result.Message);
        Assert.Equal("COMERCIAL", (await db.BusinessApplications.AsNoTracking().SingleAsync()).Code);
        Assert.Empty(await db.ModelChangeRequests.ToArrayAsync());
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
    }
}
