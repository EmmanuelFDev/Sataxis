using System.Data.Odbc;
using System.Reflection;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed class SqlCustomAccessScopeSqlTests
{
    private const string Predicate = "Cuenta=@ResolvedAccountName AND Codigo=@ResourceExternalReference AND ISNULL(Ambito,N'')=@ResourceExternalScope";
    private static readonly string Query = $"SELECT CASE WHEN EXISTS(SELECT 1 FROM dbo.ScopedAccess WHERE {Predicate}) THEN 1 ELSE 0 END";
    private static readonly string Grant = $"INSERT dbo.ScopedAccess(Cuenta,Codigo,Ambito) SELECT @ResolvedAccountName,@ResourceExternalReference,@ResourceExternalScope WHERE NOT EXISTS(SELECT 1 FROM dbo.ScopedAccess WHERE {Predicate})";
    private static readonly string Revoke = $"DELETE dbo.ScopedAccess WHERE {Predicate}";
    private static readonly string Rollback = $"IF @ExpectedPermissionPresent=1 BEGIN {Grant}; END ELSE BEGIN {Revoke}; END";

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false)]
    [InlineData(true)]
    public Task PermissionInheritedCommandsKeepScopesSeparate(bool odbc) => ExecuteScopeScenarioAsync(false, false, odbc);
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false)]
    [InlineData(true)]
    public Task RoleInheritedCommandsKeepScopesSeparate(bool odbc) => ExecuteScopeScenarioAsync(true, false, odbc);
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task PermissionOwnCommandsKeepScopesSeparate() => ExecuteScopeScenarioAsync(false, true);
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task RoleOwnCommandsKeepScopesSeparate() => ExecuteScopeScenarioAsync(true, true);

    private async Task ExecuteScopeScenarioAsync(bool asRole, bool ownCommands, bool odbc = false)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var platform = new TechnicalPlatform { Code = "SQL", Name = "Plataforma SQL" };
        var app = new BusinessApplication { Code = "APP", Name = "Aplicación" };
        db.AddRange(platform, app); await db.SaveChangesAsync();
        var sqlConnection = new SqlConnectionStringBuilder(db.Database.GetConnectionString());
        var odbcConnectionString = $"Driver={{ODBC Driver 17 for SQL Server}};Server={sqlConnection.DataSource};"
            + $"Database={sqlConnection.InitialCatalog};Trusted_Connection=Yes;TrustServerCertificate=Yes;";
        string? destination = null;
        if (odbc)
        {
            await using var physical = new OdbcConnection(odbcConnectionString);
            await physical.OpenAsync();
            destination = OdbcConnectorTransport.ReadDestination(physical);
            Assert.NotEmpty(destination);
        }
        var connection = new TechnicalConnection { Code = "SQL", Name = "Conexión SQL", TechnicalPlatformId = platform.Id,
            Type = odbc ? TechnicalConnectionTypes.GenericOdbc : TechnicalConnectionTypes.SqlServer,
            ConfigurationJson = odbc
                ? JsonSerializer.Serialize(new { odbcConnectionString })
                : JsonSerializer.Serialize(new { connectionString = sqlConnection.ConnectionString }) };
        db.Add(connection); await db.SaveChangesAsync();
        var common = new[] { "Query", "Grant", "Revoke", "Verify", "Rollback" }.Select(type => new ConnectorAccessMechanismOperation
            { OperationType = type, CommandTemplate = Template(type), ExecutionMode = "Automatic" }).ToArray();
        var mechanism = new ConnectorAccessMechanismConfiguration { Id = Guid.NewGuid(), Name = "Personalizado", Kind = "SqlCustomCommand", Operations = common };
        var connector = new Connector { Code = "SQL", Name = "Conector SQL", TechnicalConnectionId = connection.Id,
            OperationalConfigurationJson = JsonSerializer.Serialize(new { accountSource = "Custom", mechanisms = new[] { mechanism } }, new JsonSerializerOptions(JsonSerializerDefaults.Web)) };
        var resources = new[] { "A", "B", "" }.Select(scope => new TechnicalAccessResource { Code = "RES-" + scope,
            BusinessApplicationId = app.Id, TechnicalConnectionId = connection.Id, ResourceType = "Object",
            ExternalReference = "VENTAS", ExternalReferenceType = "SqlCustomCommand", ExternalScope = scope }).ToArray();
        db.Add(connector); db.AddRange(resources); await db.SaveChangesAsync();
        var roles = resources.Select((resource, index) => new TechnicalRole { Code = "ROL" + index, Name = "Rol " + index,
            ConnectorId = connector.Id, BusinessApplicationId = app.Id, TechnicalAccessResourceId = resource.Id,
            MaterializationMode = "PlatformEntitlement", Action = "SqlCustomCommand", AccessMechanismId = mechanism.Id }).ToArray();
        var permissions = resources.Select((resource, index) => new TechnicalPermission { Code = "PERM" + index, Name = "Permiso " + index,
            ConnectorId = connector.Id, BusinessApplicationId = app.Id, TechnicalAccessResourceId = resource.Id,
            Action = "SqlCustomCommand", AccessMechanismId = mechanism.Id }).ToArray();
        db.AddRange(roles); db.AddRange(permissions); await db.SaveChangesAsync();
        await db.Database.ExecuteSqlRawAsync("CREATE TABLE dbo.ScopedAccess(Cuenta nvarchar(128),Codigo nvarchar(128),Ambito nvarchar(256)); INSERT dbo.ScopedAccess VALUES(N'cuenta',N'VENTAS',N'B');");
        var service = new AccessImpactService(db, null!, null!, null!);
        var execute = typeof(AccessImpactService).GetMethod("ExecuteSqlAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        foreach (var target in new[] { 0, 2 })
        {
            Assert.True((await Run(target, "Verify", "Absent")).Verified);
            Assert.True((await Run(target, "Grant", "Present")).Verified);
            Assert.False((await Run(target, "Grant", "Present")).Executed);
            Assert.True((await Run(target, "Query", "Present")).Verified);
            Assert.True((await Run(target, "Verify", "Present")).Verified);
            Assert.True((await Run(1, "Verify", "Present")).Verified);
            Assert.True((await Run(target, "Revoke", "Absent")).Verified);
            Assert.True((await Run(1, "Verify", "Present")).Verified);
            Assert.True((await Run(target, "Rollback", "Present")).Verified);
            Assert.True((await Run(target, "Rollback", "Absent")).Verified);
        }
        // Un Verify fallido revierte sólo la mutación solicitada.
        var failed = await Run(0, "Grant", "Present", Query.Replace("THEN 1 ELSE 0", "THEN 0 ELSE 0"));
        Assert.False(failed.Verified);
        Assert.True((await Run(0, "Verify", "Absent")).Verified);
        Assert.True((await Run(1, "Verify", "Present")).Verified);
        var ignoredScope = await Run(0, "Grant", "Present", "SELECT 1");
        Assert.False(ignoredScope.Verified); Assert.Contains("@ResourceExternalScope", ignoredScope.Message);
        await using var fresh = fixture.CreateContext();
        var persisted = await fresh.TechnicalAccessResources.OrderBy(value => value.Id).ToArrayAsync();
        Assert.Equal(3, persisted.Select(value => value.ResolvedExternalReference).Distinct().Count());
        await using var sql = new SqlConnection(db.Database.GetConnectionString()); await sql.OpenAsync();
        await using var count = new SqlCommand("SELECT COUNT(*) FROM dbo.ScopedAccess WHERE Ambito=N'B'", sql);
        Assert.Equal(1, await count.ExecuteScalarAsync());

        async Task<AccessImpactService.PlatformExecutionResult> Run(int index, string type, string expected, string? verify = null)
        {
            var roleOperations = common.Select(value => new TechnicalRoleOperation { OperationType = value.OperationType,
                ConfigurationSource = ownCommands ? "Override" : "Inherited", ExecutionMode = "Automatic",
                CommandTemplate = ownCommands ? value.CommandTemplate + ";" : null }).ToArray();
            var permissionOperations = common.Select(value => new TechnicalPermissionOperation { OperationType = value.OperationType,
                ExecutionMode = ownCommands ? "Automatic" : "InheritConnector", CommandTemplate = ownCommands ? value.CommandTemplate + ";" : null }).ToArray();
            var command = asRole ? AccessImpactService.BuildRuntimeCommand(roles[index], roleOperations, type, connector, [])
                : AccessImpactService.BuildRuntimeCommand(permissions[index], permissionOperations, type, connector, [])!;
            if (verify is not null) command = command! with { VerificationCommandTemplate = verify };
            var payload = new Dictionary<string, string> { ["resolvedAccountName"] = "cuenta", ["externalAccountId"] = "42",
                ["applicationCode"] = "APP", ["expectedPermissionState"] = expected };
            if (destination is not null)
            {
                payload["odbcResolvedDestination"] = destination;
                payload[OdbcOperationDestination.PayloadKey] = OdbcOperationDestination.Fingerprint(destination);
            }
            var result = await (Task<AccessImpactService.PlatformExecutionResult>)execute.Invoke(service,
                [connector, asRole ? roles[index] : null, asRole ? null : permissions[index], new Account(), command, type, payload, CancellationToken.None, null])!;
            if (verify is null) Assert.True(result.Verified, result.Message);
            return result;
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task InventoryPreservesScopeInFullAndAccountBoundedReadsAndValidatesEmptySchemas()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        await db.Database.ExecuteSqlRawAsync("CREATE TABLE dbo.ScopedAccess(Cuenta nvarchar(128),Codigo nvarchar(128),Ambito nvarchar(256)); INSERT dbo.ScopedAccess VALUES(N'cuenta',N'VENTAS',N'A'),(N'cuenta',N'VENTAS',N'B'),(N'cuenta',N'VENTAS',NULL);");
        var query = "SELECT Cuenta AS UserName,N'42' AS ExternalAccountId,Codigo AS AccessCode,Ambito AS ExternalScope FROM dbo.ScopedAccess";
        var service = new ExternalSqlReadService();
        var full = await service.ReadAccessesAsync(Config(query));
        var bounded = await service.ReadAccessesForExternalAccountIdsAsync(Config(query), ["42"]);
        Assert.Equal(3, full.Count); Assert.Equal(3, bounded.Count);
        Assert.Equal(3, full.Select(value => value.Evidence).Distinct().Count());
        Assert.Equal(full.Select(value => value.ExternalScope), bounded.Select(value => value.ExternalScope));
        Assert.All(bounded, value => { Assert.True(value.CoverageComplete); Assert.Equal("42", value.ExternalAccountId); });
        Assert.Empty(await service.ReadAccessesAsync(Config(query + " WHERE 1=0")));
        var missing = query.Replace(",Ambito AS ExternalScope", "") + " WHERE 1=0";
        Assert.Contains("ExternalScope", (await Assert.ThrowsAsync<InvalidOperationException>(() => service.ReadAccessesAsync(Config(missing)))).Message);
        Assert.Contains("ExternalScope", (await Assert.ThrowsAsync<InvalidOperationException>(() => service.ReadAccessesForExternalAccountIdsAsync(Config(missing), ["42"]))).Message);
        string Config(string inventory) => JsonSerializer.Serialize(new Dictionary<string, object> {
            ["connectionString"] = db.Database.GetConnectionString()!, ["accountSource"] = "Custom", ["_sataxisRequireCustomAccessScope"] = "true",
            ["mechanisms"] = new[] { new ConnectorAccessMechanismConfiguration { Id = Guid.NewGuid(), Name = "Ámbitos", Kind = "SqlCustomCommand",
                AccessQuery = inventory, ScopedAccessQuery = inventory + (inventory.Contains(" WHERE ") ? " AND " : " WHERE ") + "N'42' IN ({{SATAxisExternalAccountIdParameters}})" } }
        }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ScopeUniquenessAndIdentityPersistenceRejectConcurrentRetargeting()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var platform = new TechnicalPlatform { Code = "SQL", Name = "SQL" }; db.Add(platform); await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = "SQL", Name = "SQL", Type = "SqlServer", TechnicalPlatformId = platform.Id };
        db.Add(connection); await db.SaveChangesAsync();
        TechnicalAccessResource Resource(string code, string? scope) => new() { Code = code, TechnicalConnectionId = connection.Id,
            ExternalReference = "VENTAS", ExternalReferenceType = "SqlCustomCommand", ExternalScope = scope };
        var first = Resource("A", " A "); db.AddRange(first, Resource("B", "B"), Resource("VACIO", " ")); await db.SaveChangesAsync();
        await using (var duplicate = fixture.CreateContext())
        {
            duplicate.Add(Resource("OTRO", "a")); await Assert.ThrowsAsync<DbUpdateException>(() => duplicate.SaveChangesAsync());
        }
        await using (var duplicate = fixture.CreateContext())
        {
            duplicate.Add(Resource("OTROVACIO", null)); await Assert.ThrowsAsync<DbUpdateException>(() => duplicate.SaveChangesAsync());
        }
        await using (var left = fixture.CreateContext())
        await using (var right = fixture.CreateContext())
        {
            left.Add(Resource("CONCURRENTE-1", "D")); right.Add(Resource("CONCURRENTE-2", "D"));
            var outcomes = await Task.WhenAll(SaveAsync(left), SaveAsync(right));
            Assert.Single(outcomes.Where(value => value)); Assert.Single(outcomes.Where(value => !value));
        }
        await using var delayed = fixture.CreateContext();
        var stale = await delayed.TechnicalAccessResources.SingleAsync(value => value.Id == first.Id);
        first.ExternalScope = "C"; await db.SaveChangesAsync();
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => TechnicalAccessResourceIdentityPersistence.PersistAsync(delayed, stale,
            SqlCustomAccessIdentity.Resolve("base", "VENTAS", "A"), "SqlCustomCommand", null));
        await using var verify = fixture.CreateContext();
        var current = await verify.TechnicalAccessResources.SingleAsync(value => value.Id == first.Id);
        Assert.Equal("C", current.ExternalScope); Assert.Empty(current.ResolvedExternalReference);
        Assert.Equal(4, await verify.TechnicalAccessResources.CountAsync());
        // El esquema inicial ya no conserva metadatos visibles del recurso.
        await using var sql = new SqlConnection(db.Database.GetConnectionString()); await sql.OpenAsync();
        await using var columns = new SqlCommand("SELECT COUNT(*) FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME='TechnicalAccessResource' AND COLUMN_NAME IN ('Name','Description')", sql);
        Assert.Equal(0, await columns.ExecuteScalarAsync());

        static async Task<bool> SaveAsync(SATAxis.Infrastructure.Data.SataxisDbContext context)
        {
            try { await context.SaveChangesAsync(); return true; }
            catch (DbUpdateException error) when (error.InnerException is SqlException { Number: 2601 or 2627 }) { return false; }
        }
    }

    private static string Template(string type) => type switch { "Grant" => Grant, "Revoke" => Revoke, "Rollback" => Rollback, _ => Query };
}
