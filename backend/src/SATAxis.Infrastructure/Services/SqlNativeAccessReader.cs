using System.Data;
using Microsoft.Data.SqlClient;

namespace SATAxis.Infrastructure.Services;

/// <summary>Lectura de seguridad nativa SQL. Ausencia sólo después de comprobar la cobertura de metadatos.</summary>
internal static class SqlNativeAccessReader
{
    internal const string PrincipalIdentitySql = "CONCAT(principal_id, N':', CONVERT(varchar(256), sid, 1), N':', CONVERT(varchar(33), create_date, 126))";

    internal static async Task<SqlNativeAccessObservation> ReadAsync(SqlConnection connection, SqlTransaction? transaction,
        SqlNativeAccessTarget target, int timeout, CancellationToken cancellationToken)
    {
        if (target.Mechanism is not ("SqlDatabaseRole" or "SqlObjectGrant"))
            throw new InvalidOperationException("El mecanismo SQL nativo no es válido.");
        if (target.Mechanism == "SqlObjectGrant" && target.AccessRight is not ("SELECT" or "INSERT" or "UPDATE" or "DELETE" or "REFERENCES"))
            throw new InvalidOperationException("El derecho no está admitido sobre tablas completas.");
        await using (var visibility = Command(connection, transaction,
            "SELECT HAS_PERMS_BY_NAME(DB_NAME(), 'DATABASE', 'VIEW DEFINITION');", target, timeout))
        {
            var value = await visibility.ExecuteScalarAsync(cancellationToken);
            if (value is not int allowed || allowed != 1)
                throw new InvalidOperationException("La lectura nativa requiere VIEW DEFINITION en la base; no se pudo acreditar cobertura de metadatos.");
        }
        string accountName;
        string accountIdentity;
        int principalId;
        string principalType;
        await using (var account = Command(connection, transaction,
            $"SELECT principal_id, name, {PrincipalIdentitySql}, type FROM sys.database_principals WHERE name=@Account AND type IN ('S','U','G','E','X') AND principal_id>4;", target, timeout))
        await using (var reader = await account.ExecuteReaderAsync(cancellationToken))
        {
            if (!await reader.ReadAsync(cancellationToken))
                throw new InvalidOperationException("La Cuenta SQL ya no existe en el destino nativo.");
            principalId = reader.GetInt32(0); accountName = reader.GetString(1);
            accountIdentity = reader.GetString(2); principalType = reader.GetString(3);
            if (!string.Equals(accountIdentity, target.ExpectedAccountIdentity, StringComparison.Ordinal))
                throw new InvalidOperationException("La identidad SQL actual no coincide con la Cuenta verificada. No se operó por nombre.");
        }
        var role = target.Mechanism == "SqlDatabaseRole";
        int resourceId;
        string resourceName;
        string resourceIdentity;
        var resourceSql = role
            ? $"SELECT principal_id, name, {PrincipalIdentitySql} FROM sys.database_principals WHERE name=@Resource AND type='R';"
            : "SELECT object_id, QUOTENAME(SCHEMA_NAME(schema_id))+N'.'+QUOTENAME(name), CONCAT(object_id,N':',CONVERT(varchar(33),create_date,126)) FROM sys.tables WHERE object_id=OBJECT_ID(@Resource,N'U') AND is_ms_shipped=0;";
        await using (var resource = Command(connection, transaction, resourceSql, target, timeout))
        await using (var reader = await resource.ExecuteReaderAsync(cancellationToken))
        {
            if (!await reader.ReadAsync(cancellationToken))
                throw new InvalidOperationException(role ? "El rol de base no existe." : "La tabla no existe o no es una tabla de usuario.");
            resourceId = reader.GetInt32(0); resourceName = reader.GetString(1); resourceIdentity = reader.GetString(2);
            if (!string.IsNullOrEmpty(target.ExpectedResourceIdentity)
                && !string.Equals(resourceIdentity, target.ExpectedResourceIdentity, StringComparison.Ordinal))
                throw new InvalidOperationException("El recurso SQL fue reemplazado. Su identidad actual no coincide con la resuelta.");
        }
        const string rolesCte = """
            WITH Membership AS (
                SELECT rm.role_principal_id, CAST(N'/' + CONVERT(nvarchar(12), @PrincipalId) + N'/' + CONVERT(nvarchar(12), rm.role_principal_id) + N'/' AS nvarchar(max)) AS Path
                FROM sys.database_role_members rm WHERE rm.member_principal_id=@PrincipalId
                UNION ALL
                SELECT rm.role_principal_id, CAST(m.Path+CONVERT(nvarchar(12),rm.role_principal_id)+N'/' AS nvarchar(max))
                FROM Membership m JOIN sys.database_role_members rm ON rm.member_principal_id=m.role_principal_id
                WHERE CHARINDEX(N'/'+CONVERT(nvarchar(12),rm.role_principal_id)+N'/',m.Path)=0
            )
            """;
        var directState = "Absent";
        var hasColumns = false;
        await using (var direct = Command(connection, transaction, role
            ? "SELECT CASE WHEN EXISTS(SELECT 1 FROM sys.database_role_members WHERE member_principal_id=@PrincipalId AND role_principal_id=@ResourceId) THEN N'G' ELSE N'Absent' END;"
            : """
              SELECT CASE WHEN MAX(CASE WHEN minor_id=0 AND state='D' THEN 1 ELSE 0 END)=1 THEN N'D'
                          WHEN MAX(CASE WHEN minor_id=0 AND state='W' THEN 1 ELSE 0 END)=1 THEN N'W'
                          WHEN MAX(CASE WHEN minor_id=0 AND state='G' THEN 1 ELSE 0 END)=1 THEN N'G' ELSE N'Absent' END,
                     COALESCE(MAX(CASE WHEN minor_id<>0 THEN 1 ELSE 0 END),0)
              FROM sys.database_permissions
              WHERE class=1 AND major_id=@ResourceId AND grantee_principal_id=@PrincipalId AND permission_name=@Right;
              """, target, timeout, principalId, resourceId))
        await using (var reader = await direct.ExecuteReaderAsync(cancellationToken))
        {
            if (await reader.ReadAsync(cancellationToken))
            {
                directState = reader.GetString(0);
                if (!role) hasColumns = reader.GetInt32(1) == 1;
            }
        }
        var viaRoles = new List<string>();
        var inheritedSql = role
            ? rolesCte + " SELECT DISTINCT r.name FROM Membership m JOIN sys.database_principals r ON r.principal_id=m.role_principal_id WHERE m.role_principal_id=@ResourceId AND m.Path<>N'/'+CONVERT(nvarchar(12),@PrincipalId)+N'/'+CONVERT(nvarchar(12),@ResourceId)+N'/' OPTION (MAXRECURSION 64);"
            : rolesCte + """
                SELECT DISTINCT r.name FROM sys.database_principals r
                WHERE (r.principal_id IN (SELECT role_principal_id FROM Membership) OR r.name=N'public')
                  AND (r.name=N'db_owner' OR (r.name=N'db_datareader' AND @Right=N'SELECT')
                    OR (r.name=N'db_datawriter' AND @Right IN (N'INSERT',N'UPDATE',N'DELETE'))
                    OR EXISTS(SELECT 1 FROM sys.database_permissions p WHERE p.grantee_principal_id=r.principal_id
                      AND p.permission_name IN (@Right,N'CONTROL') AND p.state IN ('G','W')
                      AND ((p.class=1 AND p.major_id=@ResourceId AND p.minor_id=0) OR p.class=0
                        OR (p.class=3 AND p.major_id=(SELECT schema_id FROM sys.objects WHERE object_id=@ResourceId)))))
                OPTION (MAXRECURSION 64);
                """;
        await using (var inherited = Command(connection, transaction, inheritedSql, target, timeout, principalId, resourceId))
        await using (var reader = await inherited.ExecuteReaderAsync(cancellationToken))
            while (await reader.ReadAsync(cancellationToken)) viaRoles.Add(reader.GetString(0));
        bool? effective = null;
        var effectiveMessage = "El acceso efectivo requiere una consulta bajo el contexto de la Cuenta.";
        if (role)
        {
            await using var membership = Command(connection, transaction, "SELECT IS_ROLEMEMBER(@Resource,@Account);", target, timeout);
            var value = await membership.ExecuteScalarAsync(cancellationToken);
            effective = value is int number ? number == 1 : null;
            effectiveMessage = effective.HasValue ? "Membresía evaluada mediante IS_ROLEMEMBER." : "SQL no pudo resolver la membresía efectiva.";
        }
        else if (principalType is "G" or "X")
            effectiveMessage = "La Cuenta es un grupo; EXECUTE AS USER no permite evaluar grupos.";
        else
        {
            (effective, effectiveMessage) = await ReadEffectiveAsync(connection, transaction, target, timeout, cancellationToken);
        }
        return new(accountName, accountIdentity, resourceName, resourceIdentity, directState,
            directState is "G" or "W", viaRoles.Count > 0, effective, effectiveMessage, hasColumns, viaRoles.ToArray());
    }

    private static async Task<(bool?, string)> ReadEffectiveAsync(SqlConnection connection, SqlTransaction? transaction,
        SqlNativeAccessTarget target, int timeout, CancellationToken token)
    {
        const string unavailable = "No se pudo evaluar el acceso efectivo bajo la Cuenta; se conservó la lectura de asignaciones directas y por roles.";
        // Un EXECUTE AS rechazado puede terminar la transacción en SQL Server.
        // La lectura efectiva es opcional: no intentar la suplantación sin permiso.
        await using (var permission = Command(connection, transaction,
            "SELECT HAS_PERMS_BY_NAME(QUOTENAME(@Account), N'USER', N'IMPERSONATE');", target, timeout))
        {
            if (await permission.ExecuteScalarAsync(token) is not int allowed || allowed != 1)
                return (null, unavailable);
        }
        // SqlClient envía comandos parametrizados mediante sp_executesql. EXECUTE AS y
        // REVERT se ejecutan en el mismo lote; el resultado sólo sale después de revertir.
        const string sql = """
            DECLARE @Entered bit=0, @Result int;
            BEGIN TRY
                EXECUTE AS USER=@Account;
                SET @Entered=1;
                SET @Result=HAS_PERMS_BY_NAME(@Resource,N'OBJECT',@Right);
                REVERT;
                SET @Entered=0;
                SELECT @Result;
            END TRY
            BEGIN CATCH
                IF @Entered=1 REVERT;
                THROW;
            END CATCH;
            """;
        try
        {
            await using var command = Command(connection, transaction, sql, target, timeout);
            var value = await command.ExecuteScalarAsync(token);
            return (value is int number ? number == 1 : null,
                value is int ? "Acceso efectivo evaluado mediante HAS_PERMS_BY_NAME como usuario de esta base. El contexto no incluye roles de servidor ni la sesión completa del login." : "SQL devolvió un resultado efectivo indeterminado.");
        }
        catch (SqlException ex) when (transaction is null && ex.Number is (15517 or 15151 or 15406 or 229))
        {
            return (null, unavailable);
        }
        catch
        {
            // Un lote cancelado o una conexión dañada no se devuelve al pool.
            SqlConnection.ClearPool(connection);
            await connection.CloseAsync();
            token.ThrowIfCancellationRequested();
            throw;
        }
    }
    internal static SqlCommand Command(SqlConnection connection, SqlTransaction? transaction, string sql,
        SqlNativeAccessTarget target, int timeout, int principalId = 0, int resourceId = 0)
    {
        var command = new SqlCommand(sql, connection, transaction) { CommandTimeout = Math.Clamp(timeout, 5, 3600) };
        command.Parameters.Add("@Account", SqlDbType.NVarChar, 128).Value = target.AccountName;
        command.Parameters.Add("@Resource", SqlDbType.NVarChar, 512).Value = target.ResourceReference;
        command.Parameters.Add("@Right", SqlDbType.NVarChar, 32).Value = target.AccessRight;
        command.Parameters.Add("@PrincipalId", SqlDbType.Int).Value = principalId;
        command.Parameters.Add("@ResourceId", SqlDbType.Int).Value = resourceId;
        return command;
    }
}
