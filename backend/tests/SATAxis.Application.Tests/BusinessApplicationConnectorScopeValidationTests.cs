using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class BusinessApplicationConnectorScopeValidationTests
{
    [Fact]
    public async Task CandidateScopeAllowsCreatingTheFirstApplicationConnector()
    {
        await using var db = CreateDb();
        var platform = new TechnicalPlatform
        {
            Code = "PLT-SQL",
            Name = "Plataforma SQL",
            Status = "Active"
        };
        var application = new BusinessApplication
        {
            Code = "APP-SQL",
            Name = "Aplicación SQL",
            Status = "Active"
        };
        db.AddRange(platform, application);
        await db.SaveChangesAsync();

        var technicalConnection = new TechnicalConnection
        {
            Code = "TECH-SQL",
            Name = "Acceso SQL",
            Type = TechnicalConnectionTypes.SqlServer,
            TechnicalPlatformId = platform.Id,
            Status = "Active"
        };
        db.TechnicalConnections.Add(technicalConnection);
        await db.SaveChangesAsync();
        var connector = new Connector
        {
            Code = "CON-SQL",
            Name = "Conector SQL",
            TechnicalConnectionId = technicalConnection.Id,
            Status = "Active"
        };
        db.AddRange(
            connector);
        await db.SaveChangesAsync();

        var service = new TechnicalAccessCatalogService(db);

        var candidate = await service.ValidateApplicationConnectorCandidateScopeByInternalIdsAsync(application.Id, connector.Id);

        Assert.Equal(platform.Id, candidate.TechnicalPlatformId);
        Assert.Equal(application.Id, candidate.BusinessApplicationId);
        Assert.Equal(connector.Id, candidate.ConnectorId);
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.ValidateScopeByInternalIdsAsync(application.Id, connector.Id));
    }

    [Fact]
    public async Task CandidateScopeUsesTheConnectorPlatformWithoutPriorApplicationConfiguration()
    {
        await using var db = CreateDb();
        var applicationPlatform = new TechnicalPlatform { Code = "PLT-APP", Name = "Plataforma aplicación", Status = "Active" };
        var connectorPlatform = new TechnicalPlatform { Code = "PLT-CON", Name = "Plataforma conector", Status = "Active" };
        var application = new BusinessApplication { Code = "APP", Name = "Aplicación", Status = "Active" };
        db.AddRange(applicationPlatform, connectorPlatform, application);
        await db.SaveChangesAsync();

        var technicalConnection = new TechnicalConnection
        {
            Code = "TECH-CON",
            Name = "Acceso conector",
            Type = TechnicalConnectionTypes.SqlServer,
            TechnicalPlatformId = connectorPlatform.Id,
            Status = "Active"
        };
        db.TechnicalConnections.Add(technicalConnection);
        await db.SaveChangesAsync();
        var connector = new Connector
        {
            Code = "CON",
            Name = "Conector",
            TechnicalConnectionId = technicalConnection.Id,
            Status = "Active"
        };
        db.AddRange(
            connector);
        await db.SaveChangesAsync();

        var service = new TechnicalAccessCatalogService(db);

        var scope = await service.ValidateApplicationConnectorCandidateScopeByInternalIdsAsync(application.Id, connector.Id);
        Assert.Equal(connectorPlatform.Id, scope.TechnicalPlatformId);
    }

    private static SataxisDbContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase("application-connector-scope-" + Guid.NewGuid().ToString("N"))
            .Options;
        return new SataxisDbContext(options);
    }
}
