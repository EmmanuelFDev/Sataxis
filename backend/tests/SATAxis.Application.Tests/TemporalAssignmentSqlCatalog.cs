using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Application.Tests;

internal static class TemporalAssignmentSqlCatalog
{
    public static async Task<TechnicalPermission[]> AddPermissionsAsync(SataxisDbContext db, int count)
    {
        var platform = new TechnicalPlatform { Code = "TEMP-PLATFORM", Name = "Plataforma temporal" };
        var application = new BusinessApplication { Code = "TEMP-APP", Name = "Aplicación temporal" };
        db.AddRange(platform, application);
        await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = "TEMP-CONN", Name = "Conexión sin ejecución", TechnicalPlatformId = platform.Id };
        db.Add(connection);
        await db.SaveChangesAsync();
        var connector = new Connector { Code = "TEMP-CONNECTOR", Name = "Conector sin ejecución", TechnicalConnectionId = connection.Id };
        var resource = new TechnicalAccessResource { Code = "TEMP-RESOURCE", TechnicalConnectionId = connection.Id };
        db.AddRange(connector, resource);
        await db.SaveChangesAsync();
        var permissions = Enumerable.Range(0, count).Select(i => new TechnicalPermission { Code = $"TEMP-P{i}", Name = $"Permiso {i}",
            ConnectorId = connector.Id, TechnicalAccessResourceId = resource.Id, BusinessApplicationId = application.Id }).ToArray();
        db.AddRange(permissions);
        await db.SaveChangesAsync();
        return permissions;
    }
}
