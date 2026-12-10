using Microsoft.EntityFrameworkCore;

namespace SATAxis.Infrastructure.Data;

internal static class OrganizationUnitDescendantSql
{
    // Un árbol profundo o corrupto no debe depender de MAXRECURSION ni repetir nodos.
    internal const string CreateFunctionSql = """
        CREATE FUNCTION [sataxis].[OrganizationUnitDescendants] (@root uniqueidentifier)
        RETURNS @matches TABLE (Id bigint NOT NULL PRIMARY KEY)
        AS
        BEGIN
            INSERT INTO @matches SELECT Id FROM sataxis.OrganizationUnit WHERE PublicId=@root AND IsDeleted=0;
            DECLARE @frontier TABLE(Id bigint NOT NULL PRIMARY KEY);
            DECLARE @next TABLE(Id bigint NOT NULL PRIMARY KEY);
            INSERT INTO @frontier SELECT Id FROM @matches;
            WHILE EXISTS(SELECT 1 FROM @frontier)
            BEGIN
                INSERT INTO @next SELECT child.Id FROM sataxis.OrganizationUnit child
                JOIN @frontier parent ON child.ParentOrganizationUnitId=parent.Id
                WHERE child.IsDeleted=0 AND NOT EXISTS(SELECT 1 FROM @matches m WHERE m.Id=child.Id);
                INSERT INTO @matches SELECT Id FROM @next;
                DELETE FROM @frontier;
                INSERT INTO @frontier SELECT Id FROM @next;
                DELETE FROM @next;
            END;
            RETURN;
        END;
        """;

    internal static IQueryable<long> MatchingIds(SataxisDbContext db, Guid root)
        => db.Database.SqlQuery<long>($"SELECT Id AS [Value] FROM sataxis.OrganizationUnitDescendants({root})");
}
