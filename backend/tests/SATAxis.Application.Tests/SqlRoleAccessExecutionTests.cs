using System.Reflection;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class SqlRoleAccessExecutionTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PhysicalRoleExecutesEveryTableRightAndSharesItsEffectWithPermission()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var platform = new TechnicalPlatform { Code = "SQL", Name = "SQL" };
        var app = new BusinessApplication { Code = "APP", Name = "Aplicación" };
        db.AddRange(platform, app); await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = "SQL", Name = "SQL", TechnicalPlatformId = platform.Id, Type = "SqlServer" };
        db.Add(connection); await db.SaveChangesAsync();
        var connector = new Connector { Code = "SQL", Name = "SQL", TechnicalConnectionId = connection.Id };
        var resource = new TechnicalAccessResource { Code = "TABLA", BusinessApplicationId = app.Id,
            TechnicalConnectionId = connection.Id, ResourceType = "Object", ExternalReference = "dbo.Facturas", ExternalReferenceType = "SqlObjectGrant" };
        db.AddRange(connector, resource); await db.SaveChangesAsync();
        var role = new TechnicalRole { Code = "ROL", Name = "Rol", ConnectorId = connector.Id, BusinessApplicationId = app.Id,
            TechnicalAccessResourceId = resource.Id, MaterializationMode = "PlatformEntitlement", Action = "SqlObjectGrant", AccessRight = "SELECT" };
        var permission = new TechnicalPermission { Code = "PERM", Name = "Permiso", ConnectorId = connector.Id, BusinessApplicationId = app.Id,
            TechnicalAccessResourceId = resource.Id, Action = "SqlObjectGrant", AccessRight = "SELECT" };
        db.AddRange(role, permission); await db.SaveChangesAsync();
        await db.Database.ExecuteSqlRawAsync("CREATE TABLE dbo.Facturas(Id int); CREATE USER [cuenta_prueba] WITHOUT LOGIN;");
        await using var sql = new SqlConnection(db.Database.GetConnectionString()); await sql.OpenAsync();
        await using var identityQuery = new SqlCommand($"SELECT {SqlNativeAccessReader.PrincipalIdentitySql} FROM sys.database_principals WHERE name=N'cuenta_prueba';", sql);
        var identity = (string)(await identityQuery.ExecuteScalarAsync())!;
        var service = new AccessImpactService(db, null!, null!, null!);
        var method = typeof(AccessImpactService).GetMethod("ExecuteNativeSqlAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var payload = new Dictionary<string, string>();
        var mutations = 0;
        foreach (var right in new[] { "SELECT", "INSERT", "UPDATE", "DELETE", "REFERENCES" })
        {
            role.AccessRight = permission.AccessRight = right; await db.SaveChangesAsync();
            payload.Clear();
            Assert.Null(await SqlAccessDefinitionConsistency.FindConflictAsync(db, connector, role, null, default));
            var granted = await Execute(true, "Grant", "Present");
            Assert.True(granted.Verified, granted.Message); Assert.True(granted.Executed);
            mutations++;
            var repeated = await Execute(false, "Grant", "Present");
            Assert.True(repeated.Verified, repeated.Message); Assert.False(repeated.Executed);
            Assert.True((await Execute(true, "Verify", "Present")).Verified);
            Assert.True((await Execute(true, "Revoke", "Absent")).Verified);
            Assert.True((await Execute(true, "Rollback", "Present")).Verified);
            Assert.True((await Execute(true, "Revoke", "Absent")).Verified);
            Assert.True((await Execute(true, "Grant", "Present")).Verified);
            Assert.True((await Execute(true, "Rollback", "Absent")).Verified);
            Assert.True((await Execute(true, "Verify", "Absent")).Verified);
        }
        Assert.Equal(5, mutations);
        await using var count = new SqlCommand("SELECT COUNT(*) FROM sys.database_permissions WHERE grantee_principal_id=USER_ID(N'cuenta_prueba') AND major_id=OBJECT_ID(N'dbo.Facturas');", sql);
        Assert.Equal(0, await count.ExecuteScalarAsync());
        // Una excepción para el mismo destino debe bloquearse antes de enviar SQL.
        db.Add(new TechnicalRoleOperation { TechnicalRoleId = role.Id, OperationType = "Grant", ConfigurationSource = "Override",
            ExecutionMode = "Automatic", CommandTemplate = "GRANT SELECT ON dbo.Facturas TO [cuenta_prueba];", MaxRetries = 0, IdempotencyMode = "None" });
        await db.SaveChangesAsync();
        await using var fresh = fixture.CreateContext();
        var freshConnector = await fresh.Connectors.Include(x => x.TechnicalConnection).SingleAsync();
        Assert.Contains("incompatibles", await SqlAccessDefinitionConsistency.FindConflictAsync(fresh, freshConnector,
            await fresh.TechnicalRoles.SingleAsync(), null, default));
        // Una baja pendiente del Rol tampoco puede elegir su comando antiguo contra el Permiso activo.
        role.Status = "Inactive"; await db.SaveChangesAsync();
        Assert.Contains("incompatibles", await SqlAccessDefinitionConsistency.FindConflictAsync(db, connector, role, null, default));
        permission.AccessRight = "UPDATE"; await db.SaveChangesAsync();
        Assert.Null(await SqlAccessDefinitionConsistency.FindConflictAsync(db, connector, role, null, default));

        async Task<AccessImpactService.PlatformExecutionResult> Execute(bool asRole, string operation, string expected)
        {
            var command = asRole ? AccessImpactService.BuildRuntimeCommand(role, [], operation, connector, [])
                : AccessImpactService.BuildRuntimeCommand(permission, [new TechnicalPermissionOperation { OperationType = operation, ExecutionMode = "InheritConnector" }], operation, connector, [])!;
            payload["resolvedAccountName"] = "cuenta_prueba"; payload["externalAccountId"] = identity;
            payload["expectedPermissionState"] = expected;
            return await (Task<AccessImpactService.PlatformExecutionResult>)method.Invoke(service,
                [connector, asRole ? role : null, asRole ? null : permission, command, db.Database.GetConnectionString(), operation, payload, CancellationToken.None, null])!;
        }
    }
}
