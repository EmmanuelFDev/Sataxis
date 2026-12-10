namespace SATAxis.Infrastructure.Services;

internal static class SqlNativeInventoryQuery
{
    internal static string Build(int maximumRows, IReadOnlyList<string>? accountParameters, string? kind = null)
    {
        if (kind is not (null or "SqlDatabaseRole" or "SqlObjectGrant"))
            throw new ArgumentException("El tipo de inventario SQL nativo no es válido.", nameof(kind));
        var filter = accountParameters is null ? "" : $" AND {SqlNativeAccessReader.PrincipalIdentitySql} IN ({string.Join(",", accountParameters)})";
        var kindFilter = kind is null ? "" : $" WHERE x.ExternalReferenceType=N'{kind}'";
        return $$"""
            WITH Accounts AS (
                SELECT principal_id, name,
                    CONCAT(principal_id,N':',CONVERT(varchar(256),sid,1),N':',CONVERT(varchar(33),create_date,126)) AS ExternalAccountId
                FROM sys.database_principals
                WHERE principal_id>4 AND type IN ('S','U','G','E','X'){{filter}}
            ), Membership AS (
                SELECT a.principal_id AS account_id, rm.role_principal_id,
                       CAST(N'/'+CONVERT(nvarchar(12),a.principal_id)+N'/'+CONVERT(nvarchar(12),rm.role_principal_id)+N'/' AS nvarchar(max)) AS path,
                       1 AS depth
                FROM Accounts a JOIN sys.database_role_members rm ON rm.member_principal_id=a.principal_id
                UNION ALL
                SELECT m.account_id, rm.role_principal_id,
                       CAST(m.path+CONVERT(nvarchar(12),rm.role_principal_id)+N'/' AS nvarchar(max)), m.depth+1
                FROM Membership m JOIN sys.database_role_members rm ON rm.member_principal_id=m.role_principal_id
                WHERE CHARINDEX(N'/'+CONVERT(nvarchar(12),rm.role_principal_id)+N'/',m.path)=0
            ), Grantees AS (
                SELECT principal_id AS account_id, principal_id AS grantee_id, 1 AS direct FROM Accounts
                UNION SELECT account_id, role_principal_id, 0 FROM Membership
                UNION SELECT principal_id, DATABASE_PRINCIPAL_ID(N'public'), 0 FROM Accounts
            ), Rights AS (
                SELECT value AS name FROM (VALUES(N'SELECT'),(N'INSERT'),(N'UPDATE'),(N'DELETE'),(N'REFERENCES')) v(value)
            ), TableGrants AS (
                SELECT g.account_id,t.object_id,r.name AS right_name,CASE WHEN p.class=1 AND p.permission_name=r.name THEN g.direct ELSE 0 END AS direct
                FROM Grantees g JOIN sys.database_permissions p ON p.grantee_principal_id=g.grantee_id
                JOIN sys.tables t ON (p.class=1 AND p.major_id=t.object_id AND p.minor_id=0)
                    OR (p.class=3 AND p.major_id=t.schema_id) OR p.class=0
                JOIN Rights r ON p.permission_name=r.name OR p.permission_name=N'CONTROL'
                WHERE t.is_ms_shipped=0 AND p.state IN ('G','W')
                UNION ALL
                SELECT m.account_id,t.object_id,r.name,0
                FROM Membership m JOIN sys.database_principals p ON p.principal_id=m.role_principal_id
                CROSS JOIN sys.tables t CROSS JOIN Rights r
                WHERE t.is_ms_shipped=0 AND (p.name=N'db_owner'
                    OR (p.name=N'db_datareader' AND r.name=N'SELECT')
                    OR (p.name=N'db_datawriter' AND r.name IN (N'INSERT',N'UPDATE',N'DELETE')))
            ), Accesses AS (
                SELECT account_id,r.name AS AccessCode,N'SqlDatabaseRole' AS ExternalReferenceType,
                       CAST(N'' AS nvarchar(32)) AS AccessRight,
                       MAX(CASE WHEN depth=1 THEN 1 ELSE 0 END) AS DirectPresent,
                       MAX(CASE WHEN depth>1 THEN 1 ELSE 0 END) AS InheritedPresent
                FROM Membership m JOIN sys.database_principals r ON r.principal_id=m.role_principal_id
                GROUP BY account_id,r.name
                UNION ALL
                SELECT g.account_id,QUOTENAME(SCHEMA_NAME(t.schema_id))+N'.'+QUOTENAME(t.name),N'SqlObjectGrant',g.right_name,
                       MAX(g.direct),MAX(1-g.direct)
                FROM TableGrants g JOIN sys.tables t ON t.object_id=g.object_id
                GROUP BY g.account_id,t.schema_id,t.name,g.right_name
            )
            SELECT TOP ({{Math.Clamp(maximumRows, 1, 50000)}}) a.name AS UserName,a.ExternalAccountId,N'' AS ApplicationCode,
                   x.AccessCode,
                   COALESCE(x.AccessRight,N'') AS AccessRight,
                   COALESCE(x.DirectPresent,0) AS DirectPresent,COALESCE(x.InheritedPresent,0) AS InheritedPresent
            FROM Accounts a JOIN Accesses x ON x.account_id=a.principal_id{{kindFilter}}
            ORDER BY a.name,x.ExternalReferenceType,x.AccessCode,x.AccessRight OPTION (MAXRECURSION 64);
            """;
    }
}
