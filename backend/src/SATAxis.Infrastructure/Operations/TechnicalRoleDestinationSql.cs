using Microsoft.EntityFrameworkCore;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

internal static class TechnicalRoleDestinationSql
{
    // El conjunto visitado y su PK evitan ciclos y expansión repetida de caminos.
    // No depende del límite de 100 niveles de una CTE recursiva.
    internal const string CreateFunctionSql = """
        CREATE FUNCTION [sataxis].[TechnicalRolesByDestination]
        (@application uniqueidentifier, @connector uniqueidentifier)
        RETURNS @matches TABLE ([Id] bigint NOT NULL PRIMARY KEY)
        AS
        BEGIN
            INSERT INTO @matches(Id)
            SELECT r.Id FROM sataxis.TechnicalRole r
            JOIN sataxis.BusinessApplication a ON a.Id=r.BusinessApplicationId
            JOIN sataxis.Connector c ON c.Id=r.ConnectorId
            WHERE r.IsDeleted=0 AND r.MaterializationMode=N'PlatformEntitlement'
              AND (@application IS NULL OR a.PublicId=@application)
              AND (@connector IS NULL OR c.PublicId=@connector)
            UNION
            SELECT l.TechnicalRoleId FROM sataxis.TechnicalRolePermission l
            JOIN sataxis.TechnicalPermission p ON p.Id=l.TechnicalPermissionId
            JOIN sataxis.BusinessApplication a ON a.Id=p.BusinessApplicationId
            JOIN sataxis.Connector c ON c.Id=p.ConnectorId
            WHERE p.IsDeleted=0 AND (@application IS NULL OR a.PublicId=@application)
              AND (@connector IS NULL OR c.PublicId=@connector);
            DECLARE @frontier TABLE(Id bigint NOT NULL PRIMARY KEY);
            DECLARE @next TABLE(Id bigint NOT NULL PRIMARY KEY);
            INSERT INTO @frontier SELECT Id FROM @matches;
            WHILE EXISTS(SELECT 1 FROM @frontier)
            BEGIN
                INSERT INTO @next(Id)
                SELECT DISTINCT l.ReceivingTechnicalRoleId
                FROM sataxis.TechnicalRoleComposition l
                JOIN @frontier child ON child.Id=l.ContributingTechnicalRoleId
                JOIN sataxis.TechnicalRole r ON r.Id=l.ReceivingTechnicalRoleId AND r.IsDeleted=0
                WHERE NOT EXISTS(SELECT 1 FROM @matches existing WHERE existing.Id=l.ReceivingTechnicalRoleId);
                INSERT INTO @matches SELECT Id FROM @next;
                DELETE FROM @frontier;
                INSERT INTO @frontier SELECT Id FROM @next;
                DELETE FROM @next;
            END;
            RETURN;
        END;
        """;

    internal static string? Predicate(string id, IReadOnlyDictionary<string, string> filters, IDictionary<string, object?> parameters)
    {
        foreach (var key in new[] { "businessApplicationId", "connectorId" })
            if (filters.TryGetValue(key, out var raw) && !string.IsNullOrWhiteSpace(raw)
                && (!Guid.TryParse(raw, out var value) || value == Guid.Empty)) return "1=0";
        Guid? application = Guid.TryParse(filters.GetValueOrDefault("businessApplicationId"), out var a) ? a : null;
        Guid? connector = Guid.TryParse(filters.GetValueOrDefault("connectorId"), out var c) ? c : null;
        if (application is null && connector is null) return null;
        parameters["@destinationApplication"] = application;
        parameters["@destinationConnector"] = connector;
        return $"EXISTS(SELECT 1 FROM sataxis.TechnicalRolesByDestination(CAST(@destinationApplication AS uniqueidentifier),CAST(@destinationConnector AS uniqueidentifier)) d WHERE d.Id={id})";
    }

    internal static IQueryable<long> MatchingIds(SataxisDbContext db, Guid? application, Guid? connector)
        => db.Database.SqlQuery<long>($"SELECT Id AS [Value] FROM sataxis.TechnicalRolesByDestination({application}, {connector})");
}
