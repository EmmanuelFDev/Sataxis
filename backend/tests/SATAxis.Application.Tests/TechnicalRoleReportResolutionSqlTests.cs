using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Access;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class TechnicalRoleReportResolutionSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task ReportProjectionKeepsTargetsPathsWarningsAndScopeErrorsWithoutReadingCatalogBodies()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext();
        var platform = new TechnicalPlatform { Code = "GRAPH-P", Name = "Plataforma" };
        var application = new BusinessApplication { Code = "GRAPH-A", Name = "Aplicación", Status = "Active" };
        var otherApplication = new BusinessApplication { Code = "GRAPH-O", Name = "Otra Aplicación", Status = "Active" };
        setup.AddRange(platform, application, otherApplication); await setup.SaveChangesAsync();
        var connectionDefinition = new TechnicalConnection { Code = "GRAPH-C", Name = "Conexión", TechnicalPlatformId = platform.Id };
        setup.Add(connectionDefinition); await setup.SaveChangesAsync();
        var connector = new Connector { Code = "GRAPH-C", Name = "Conector", TechnicalConnectionId = connectionDefinition.Id };
        var resource = new TechnicalAccessResource { Code = "GRAPH-R", TechnicalConnectionId = connectionDefinition.Id };
        var root = new TechnicalRole { Code = "GRAPH-ROOT", Name = "Contenedor", Status = "Active" };
        setup.AddRange(connector, resource, root); await setup.SaveChangesAsync();
        var physical = new TechnicalRole { Code = "GRAPH-PHYSICAL", Name = "Rol físico", Status = "Active",
            ConnectorId = connector.Id, BusinessApplicationId = application.Id,
            MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement,
            DefaultTargetScope = TechnicalRoleOperationTargetScopes.RoleOnly };
        var permissions = Enumerable.Range(0, 2000).Select(i => new TechnicalPermission
        {
            Code = $"GRAPH-{i:D4}", Name = $"Permiso {i:D4}", Description = new string('x', 900),
            ConnectorId = connector.Id, BusinessApplicationId = application.Id, TechnicalAccessResourceId = resource.Id,
            Status = i % 20 == 0 ? "Inactive" : "Active"
        }).ToArray();
        setup.Add(physical); setup.AddRange(permissions); await setup.SaveChangesAsync();
        setup.Add(new TechnicalRoleComposition { ReceivingTechnicalRoleId = root.Id, ContributingTechnicalRoleId = physical.Id });
        setup.AddRange(permissions.Select(permission => new TechnicalRolePermission
            { TechnicalRoleId = root.Id, TechnicalPermissionId = permission.Id }));
        await setup.SaveChangesAsync();
        await using var db = fixture.CreateContext(); await db.Database.OpenConnectionAsync();
        var connection = (SqlConnection)db.Database.GetDbConnection(); connection.StatisticsEnabled = true;
        var resolver = new TechnicalRoleGraphResolutionService(db);
        connection.ResetStatistics();
        var complete = await resolver.ResolveAsync([root.Id], TechnicalPermissionOperationTypes.Grant);
        var completeBytes = Assert.IsType<long>(connection.RetrieveStatistics()["BytesReceived"]);
        connection.ResetStatistics();
        using (ReportReadBudget.Begin())
        {
            var projected = await resolver.ResolveForReportAsync([root.Id], TechnicalPermissionOperationTypes.Grant, CancellationToken.None);
            Assert.Equal(JsonSerializer.Serialize(complete), JsonSerializer.Serialize(projected));
        }
        var projectedBytes = Assert.IsType<long>(connection.RetrieveStatistics()["BytesReceived"]);
        Assert.True(projectedBytes < 1_000_000 && projectedBytes * 2 < completeBytes,
            $"La resolución del reporte no necesita Descripción ni otros cuerpos: completa {completeBytes}, proyectada {projectedBytes} bytes.");
        connection.ResetStatistics();
        var destinations = await resolver.ResolveDestinationsAsync([root.Id]);
        Assert.Equal((application.Id, connector.Id), Assert.Single(destinations[root.Id]));
        Assert.Equal((application.Id, connector.Id), Assert.Single(destinations[physical.Id]));
        Assert.True(Assert.IsType<long>(connection.RetrieveStatistics()["BytesReceived"]) < 1_000_000,
            "Los destinos del catálogo no necesitan transferir las descripciones del grafo.");
        setup.Add(new TechnicalRoleOperation { TechnicalRoleId = physical.Id, OperationType = TechnicalPermissionOperationTypes.Grant,
            ConfigurationSource = TechnicalRoleOperationConfigurationSources.Disabled, Status = "Active" });
        await setup.SaveChangesAsync();
        complete = await resolver.ResolveAsync([root.Id], TechnicalPermissionOperationTypes.Grant);
        var disabled = await resolver.ResolveForReportAsync([root.Id], TechnicalPermissionOperationTypes.Grant, CancellationToken.None);
        Assert.Equal(JsonSerializer.Serialize(complete), JsonSerializer.Serialize(disabled));
        Assert.DoesNotContain(disabled.Targets, target => target.TargetKind == TechnicalRoleResolvedKinds.TechnicalRole && target.TargetId == physical.Id);
        Assert.NotEmpty(disabled.Warnings);
        physical.BusinessApplicationId = otherApplication.Id;
        setup.Add(new TechnicalRolePermission { TechnicalRoleId = physical.Id, TechnicalPermissionId = permissions[1].Id });
        await setup.SaveChangesAsync();
        var completeError = await Assert.ThrowsAsync<InvalidOperationException>(() => resolver.ResolveAsync([root.Id], TechnicalPermissionOperationTypes.Grant));
        var projectedError = await Assert.ThrowsAsync<InvalidOperationException>(() => resolver.ResolveForReportAsync([root.Id], TechnicalPermissionOperationTypes.Grant, CancellationToken.None));
        Assert.Equal(completeError.Message, projectedError.Message);
        Assert.Contains("misma Aplicación", projectedError.Message);
        Assert.Contains("misma Aplicación", (await Assert.ThrowsAsync<InvalidOperationException>(() => resolver.ResolveDestinationsAsync([root.Id]))).Message);
    }
}
