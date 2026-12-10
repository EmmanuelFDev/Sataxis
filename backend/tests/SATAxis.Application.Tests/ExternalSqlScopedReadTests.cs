using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Infrastructure.Services;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Tests;

public sealed class ExternalSqlScopedReadTests
{
    [Fact]
    public async Task EmptyOrInvalidIdentityScopeNeverOpensAnInventory()
    {
        var service = new ExternalSqlReadService();
        foreach (var ids in new[] { Array.Empty<string>(), new[] { " " }, new[] { new string('x', 513) } })
            await Assert.ThrowsAsync<ArgumentException>(() => service.ReadAccessesForExternalAccountIdsAsync("{}", ids));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CustomScopeRejectsMissingOrUnrequestedExternalIdentity()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        foreach (var projection in new[] { "N'usuario' AS UserName", "N'usuario' AS UserName, N'99' AS ExternalAccountId" })
        {
            var configuration = JsonSerializer.Serialize(new
            {
                connectionString = db.Database.GetConnectionString(), accountSource = "Custom",
                mechanisms = new[] { new ConnectorAccessMechanismConfiguration { Id = Guid.NewGuid(), Name = "Accesos", Kind = "SqlEntitlementTable",
                    AccessQuery = $"SELECT {projection}",
                    ScopedAccessQuery = $"SELECT {projection} WHERE N'1' IN ({{{{SATAxisExternalAccountIdParameters}}}})" } }
            });
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                new ExternalSqlReadService().ReadAccessesForExternalAccountIdsAsync(configuration, ["1"]));
            Assert.Contains("ID", error.Message);
        }
        var placeholder = JsonSerializer.Serialize(new
        {
            connectionString = db.Database.GetConnectionString(), accountSource = "Custom",
            mechanisms = new[] { new ConnectorAccessMechanismConfiguration { Id = Guid.NewGuid(), Name = "Accesos", Kind = "SqlEntitlementTable",
                AccessQuery = "SELECT N'usuario' AS UserName, N'1' AS ExternalAccountId",
                ScopedAccessQuery = "SELECT N'usuario' AS UserName, N'1' AS ExternalAccountId WHERE N'1' IN ({{SATAxisExternalAccountIdParameters}})" } }
        });
        var missingAccess = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new ExternalSqlReadService().ReadAccessesForExternalAccountIdsAsync(placeholder, ["1"]));
        Assert.Contains("AccessCode", missingAccess.Message);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task LimitedInventoryAndCustomTopCannotProveAbsence()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE dbo.CoverageAccounts(Id int PRIMARY KEY, UserName nvarchar(100) NOT NULL);
            CREATE TABLE dbo.CoverageAccess(UserName nvarchar(100) NOT NULL, RoleCode nvarchar(100) NOT NULL);
            INSERT dbo.CoverageAccounts VALUES(42,N'cuenta');
            INSERT dbo.CoverageAccess
            SELECT TOP (50001) N'cuenta', CONVERT(nvarchar(100),ROW_NUMBER() OVER(ORDER BY a.object_id,b.object_id))
            FROM sys.all_objects a CROSS JOIN sys.all_objects b;
            """);
        var profile = new ConnectorAccessMechanismConfiguration { Id = Guid.NewGuid(), Name = "Cobertura",
            Kind = "SqlEntitlementTable", Table = "CoverageAccess", AccountColumn = "UserName", AccessColumn = "RoleCode" };
        var configuration = JsonSerializer.Serialize(new { connectionString = db.Database.GetConnectionString(),
            accountSource = "SqlTable", accountTable = "CoverageAccounts", accountIdColumn = "Id", accountNameColumn = "UserName",
            mechanisms = new[] { profile } }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var service = new ExternalSqlReadService();
        var limited = await service.ReadAccessesForExternalAccountIdsAsync(configuration, ["42"]);
        Assert.Equal(50000, limited.Count);
        Assert.All(limited, row => Assert.False(row.CoverageComplete));
        var custom = JsonSerializer.Serialize(new { connectionString = db.Database.GetConnectionString(), accountSource = "Custom",
            mechanisms = new[] { profile with {
                AccessQuery = "SELECT TOP (1) UserName, UserName AS ExternalAccountId, RoleCode AS AccessCode FROM dbo.CoverageAccess",
                ScopedAccessQuery = "SELECT TOP (1) UserName, UserName AS ExternalAccountId, RoleCode AS AccessCode FROM dbo.CoverageAccess WHERE UserName IN ({{SATAxisExternalAccountIdParameters}})" } } });
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.ReadAccessesForExternalAccountIdsAsync(custom, ["cuenta"]));
        Assert.Contains("TOP", error.Message);
    }

    [LiveSqlServerTimeoutFact, Trait("Category", "LiveConnector"), Trait("Category", "SqlTimeout")]
    public async Task SqlTimeoutCannotReturnInventoryEvidence()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE dbo.TimeoutAccounts(Id int PRIMARY KEY, UserName nvarchar(100) NOT NULL);
            CREATE TABLE dbo.TimeoutAccess(UserName nvarchar(100) NOT NULL, RoleCode nvarchar(100) NOT NULL);
            INSERT dbo.TimeoutAccounts VALUES(42,N'cuenta');
            INSERT dbo.TimeoutAccess VALUES(N'cuenta',N'LECTURA');
            """);
        var profile = new ConnectorAccessMechanismConfiguration
        {
            Id = Guid.NewGuid(), Name = "Timeout", Kind = "SqlEntitlementTable", Table = "TimeoutAccess",
            AccountColumn = "UserName", AccessColumn = "RoleCode"
        };
        var configuration = JsonSerializer.Serialize(new
        {
            connectionString = db.Database.GetConnectionString(), accountSource = "SqlTable",
            accountTable = "TimeoutAccounts", accountIdColumn = "Id", accountNameColumn = "UserName",
            mechanisms = new[] { profile }
        }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var service = new ExternalSqlReadService();
        // El timeout real del lector se comprueba bajo un lock exclusivo en esta
        // base temporal. Ningún resultado parcial sale como inventario completo.
        await using var blocker = new Microsoft.Data.SqlClient.SqlConnection(db.Database.GetConnectionString());
        await blocker.OpenAsync();
        await using var transaction = (Microsoft.Data.SqlClient.SqlTransaction)await blocker.BeginTransactionAsync();
        try
        {
            await using var block = new Microsoft.Data.SqlClient.SqlCommand(
                "UPDATE dbo.TimeoutAccess WITH (TABLOCKX) SET RoleCode=RoleCode;", blocker, transaction);
            await block.ExecuteNonQueryAsync();
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(145));
            var failure = await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() =>
                service.ReadAccessesForExternalAccountIdsAsync(configuration, ["42"], deadline.Token));
            Assert.Equal(-2, failure.Number);
        }
        finally { await transaction.RollbackAsync(); }
        // Con el bloqueo liberado sigue disponible la misma evidencia positiva.
        var observed = Assert.Single(await service.ReadAccessesForExternalAccountIdsAsync(configuration, ["42"]));
        Assert.True(observed.CoverageComplete);
        Assert.Equal("LECTURA", observed.AccessCode);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task TwoTablesAndCaseSensitiveAccountNamesKeepSeparateEvidence()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE dbo.InventoryAccounts(Id int PRIMARY KEY, UserName nvarchar(100) COLLATE Latin1_General_100_CS_AS NOT NULL UNIQUE);
            CREATE TABLE dbo.InventoryA(Cuenta nvarchar(100) COLLATE Latin1_General_100_CS_AS, Permiso nvarchar(100));
            CREATE TABLE dbo.InventoryB(Cuenta nvarchar(100) COLLATE Latin1_General_100_CS_AS, Permiso nvarchar(100));
            INSERT dbo.InventoryAccounts VALUES (1,N'cuenta'),(2,N'CUENTA'),(3,N'sinacceso');
            INSERT dbo.InventoryA VALUES(N'cuenta',N'LEER');
            INSERT dbo.InventoryB VALUES(N'CUENTA',N'LEER');
            """);
        var first = new ConnectorAccessMechanismConfiguration { Id = Guid.NewGuid(), Name = "Primera", Kind = "SqlEntitlementTable",
            Table = "InventoryA", AccountColumn = "Cuenta", AccessColumn = "Permiso" };
        var second = first with { Id = Guid.NewGuid(), Name = "Segunda", Kind = "SqlCustomCommand", Table = "InventoryB",
            AccessQuery = "SELECT u.UserName, CONVERT(nvarchar(max),u.Id) AS ExternalAccountId, a.Permiso AS AccessCode FROM dbo.InventoryAccounts u JOIN dbo.InventoryB a ON a.Cuenta=u.UserName",
            ScopedAccessQuery = "SELECT u.UserName, CONVERT(nvarchar(max),u.Id) AS ExternalAccountId, a.Permiso AS AccessCode FROM dbo.InventoryAccounts u JOIN dbo.InventoryB a ON a.Cuenta=u.UserName WHERE CONVERT(nvarchar(max),u.Id) IN ({{SATAxisExternalAccountIdParameters}})" };
        var configuration = JsonSerializer.Serialize(new { connectionString = db.Database.GetConnectionString(),
            accountSource = "SqlTable", accountTable = "InventoryAccounts", accountIdColumn = "Id", accountNameColumn = "UserName",
            mechanisms = new[] { first, second } }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var rows = await new ExternalSqlReadService().ReadAccessesForExternalAccountIdsAsync(configuration, ["1", "2", "3"]);
        Assert.Equal(2, rows.Count); Assert.All(rows, row => Assert.True(row.CoverageComplete));
        Assert.Contains(rows, row => row.UserName == "cuenta" && row.ExternalAccountId == "1" && row.AccessCode == "LEER" && row.AccessMechanismId == first.Id);
        Assert.Contains(rows, row => row.UserName == "CUENTA" && row.ExternalAccountId == "2" && row.AccessCode == "LEER" && row.AccessMechanismId == second.Id);
        Assert.DoesNotContain(rows, row => row.UserName == "cuenta" && row.AccessMechanismId == second.Id && row.AccessCode == "LEER");
        Assert.DoesNotContain(rows, row => row.UserName == "sinacceso");
        Assert.All(rows, row => Assert.Null(row.ExternalScope));
    }

    [Fact]
    public void GeneratedScopedQueryLimitsUsersAndReturnsOnlyAccesses()
    {
        var configuration = Configuration();
        configuration["accountIdColumn"] = "Id";
        var query = ExternalSqlReadService.BuildReadOnlyAccessQuery(
            configuration, 50000, ["@SataxisExternalAccountId0", "@SataxisExternalAccountId1"]);

        Assert.Contains("JOIN [dbo].[ApplicationUserRoles]", query);
        Assert.Contains("CONVERT(nvarchar(max),[Id]) IN (@SataxisExternalAccountId0,@SataxisExternalAccountId1)", query);
        Assert.Contains("AS AccessCode", query);
    }

    [Fact]
    public void CustomQueryWithoutScopedContractFailsClosed()
    {
        var config = new Dictionary<string, string> { ["accountSource"] = "Custom",
            ["mechanisms"] = JsonSerializer.Serialize(new[] { new ConnectorAccessMechanismConfiguration {
                Id = Guid.NewGuid(), Name = "Accesos", Kind = "SqlEntitlementTable",
                AccessQuery = "SELECT UserName, UserName AS ExternalAccountId, AccessCode FROM dbo.Accesses" } },
                new JsonSerializerOptions(JsonSerializerDefaults.Web)) };

        var error = Assert.Throws<InvalidOperationException>(() =>
            ExternalSqlReadService.BuildReadOnlyAccessQuery(config, 50000, ["@SataxisExternalAccountId0"]));

        Assert.Contains("consulta de inventario acotada", error.Message);
    }

    [Fact]
    public void CustomScopedQueryReceivesParameterNames()
    {
        var config = new Dictionary<string, string> { ["accountSource"] = "Custom",
            ["mechanisms"] = JsonSerializer.Serialize(new[] { new ConnectorAccessMechanismConfiguration {
                Id = Guid.NewGuid(), Name = "Accesos", Kind = "SqlEntitlementTable",
                AccessQuery = "SELECT UserName, UserName AS ExternalAccountId, ApplicationRoleCode AS AccessCode FROM dbo.Accesses",
                ScopedAccessQuery = "SELECT UserName, UserName AS ExternalAccountId, ApplicationRoleCode AS AccessCode FROM dbo.Accesses WHERE UserName IN ({{SATAxisExternalAccountIdParameters}})" } },
                new JsonSerializerOptions(JsonSerializerDefaults.Web)) };

        var query = ExternalSqlReadService.BuildReadOnlyAccessQuery(config, 50000, ["@SataxisExternalAccountId0"]);

        Assert.Contains("WHERE UserName IN (@SataxisExternalAccountId0)", query);
        Assert.Contains("ApplicationRoleCode AS AccessCode", query);
        Assert.DoesNotContain("{{SATAxisExternalAccountIdParameters}}", query);
    }

    [Fact]
    public void MultipleMechanismsNeedTheirOwnCompleteAndScopedInventories()
    {
        var first = new ConnectorAccessMechanismConfiguration { Id = Guid.NewGuid(), Name = "Tabla", Kind = "SqlEntitlementTable",
            AccessQuery = "SELECT UserName, ExternalAccountId, AccessCode FROM dbo.Tabla",
            ScopedAccessQuery = "SELECT UserName, ExternalAccountId, AccessCode FROM dbo.Tabla WHERE ExternalAccountId IN ({{SATAxisExternalAccountIdParameters}})" };
        var second = first with { Id = Guid.NewGuid(), Name = "Especial", Kind = "SqlCustomCommand" };
        Dictionary<string, string> Config(params ConnectorAccessMechanismConfiguration[] mechanisms) => new() {
            ["accountSource"] = "Custom",
            ["mechanisms"] = JsonSerializer.Serialize(mechanisms, new JsonSerializerOptions(JsonSerializerDefaults.Web)) };
        Assert.True(ExternalSqlReadService.HasExhaustiveInventory(Config(first, second)));
        Assert.False(ExternalSqlReadService.HasExhaustiveInventory(Config(first, second with { ScopedAccessQuery = "" })));
        Assert.Throws<InvalidOperationException>(() => ExternalSqlReadService.BuildReadOnlyAccessQuery(Config(first, first with { Id = Guid.NewGuid(), Name = "Otra tabla" }), 10));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PreviewShowsRowsFromEveryConfiguredMechanism()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var first = new ConnectorAccessMechanismConfiguration { Id = Guid.NewGuid(), Name = "Primero", Kind = "SqlEntitlementTable",
            AccessQuery = "SELECT N'usuario' AS UserName, N'usuario' AS ExternalAccountId, N'LEER' AS AccessCode",
            ScopedAccessQuery = "SELECT N'usuario' AS UserName, N'usuario' AS ExternalAccountId, N'LEER' AS AccessCode WHERE N'usuario' IN ({{SATAxisExternalAccountIdParameters}})" };
        var second = first with { Id = Guid.NewGuid(), Name = "Segundo", Kind = "SqlCustomCommand", AccessQuery = first.AccessQuery.Replace("LEER", "EDITAR"),
            ScopedAccessQuery = first.ScopedAccessQuery.Replace("LEER", "EDITAR") };
        var preview = await new ExternalSqlReadService().PreviewAsync(new Dictionary<string, object?> {
            ["connectionString"] = db.Database.GetConnectionString(), ["accountSource"] = "Custom",
            ["mechanisms"] = JsonSerializer.Serialize(new[] { first, second }, new JsonSerializerOptions(JsonSerializerDefaults.Web)) });
        Assert.Equal(2, preview.Rows.Count);
        Assert.Null(preview.UserCount);
        Assert.Equal(2, preview.AccessCount);
        Assert.Contains(preview.Rows, row => Equals(row["Mecanismo"], "Primero") && Equals(row["AccessCode"], "LEER"));
        Assert.Contains(preview.Rows, row => Equals(row["Mecanismo"], "Segundo") && Equals(row["AccessCode"], "EDITAR"));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ChangingAccessTableKeepsTheSameMechanismAndAccessIdentity()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        await db.Database.ExecuteSqlRawAsync("CREATE TABLE dbo.IdentityAccounts(Id int PRIMARY KEY, UserName nvarchar(100) NOT NULL); "
            + "CREATE TABLE dbo.AccessOld(UserName nvarchar(100) NOT NULL, Code nvarchar(100) NOT NULL); "
            + "CREATE TABLE dbo.AccessNew(UserName nvarchar(100) NOT NULL, Code nvarchar(100) NOT NULL); "
            + "INSERT dbo.IdentityAccounts VALUES(1,N'usuario'); "
            + "INSERT dbo.AccessOld VALUES(N'usuario',N'LEER'); INSERT dbo.AccessNew VALUES(N'usuario',N'LEER');");
        var mechanism = new ConnectorAccessMechanismConfiguration { Id = Guid.NewGuid(), Name = "Accesos", Kind = "SqlEntitlementTable",
            Table = "AccessOld", AccountColumn = "UserName", AccessColumn = "Code" };
        string Config(ConnectorAccessMechanismConfiguration current) => JsonSerializer.Serialize(new {
            connectionString = db.Database.GetConnectionString(), accountSource = "SqlTable", accountTable = "IdentityAccounts",
            accountIdColumn = "Id", accountNameColumn = "UserName", mechanisms = new[] { current }
        }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var service = new ExternalSqlReadService();
        var original = Assert.Single(await service.ReadAccessesForExternalAccountIdsAsync(Config(mechanism), ["1"]));
        var changed = Assert.Single(await service.ReadAccessesForExternalAccountIdsAsync(Config(mechanism with { Table = "AccessNew" }), ["1"]));
        Assert.Equal((original.ExternalAccountId, original.AccessCode, original.AccessMechanismId, original.ExternalReferenceType, original.ExternalScope),
            (changed.ExternalAccountId, changed.AccessCode, changed.AccessMechanismId, changed.ExternalReferenceType, changed.ExternalScope));
        Assert.True(original.CoverageComplete && changed.CoverageComplete);
        Assert.Null(changed.ExternalScope);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ScopedReadReturnsOnlyTargetsIncludingAccountWithoutAssignments()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE dbo.ApplicationUsers (
                UserName nvarchar(450) NOT NULL,
                EmployeeNumber nvarchar(80) NULL,
                DisplayName nvarchar(200) NULL,
                ApplicationCode nvarchar(80) NOT NULL,
                Status nvarchar(40) NULL
            );
            CREATE TABLE dbo.ApplicationUserRoles (
                UserName nvarchar(450) NOT NULL,
                ApplicationCode nvarchar(80) NOT NULL,
                RoleCode nvarchar(80) NOT NULL,
                Status nvarchar(40) NULL
            );
            INSERT INTO dbo.ApplicationUsers (UserName, ApplicationCode, Status) VALUES
                (N'julian', N'APP', N'Active'), (N'sinroles', N'APP', N'Active'), (N'maria', N'APP', N'Active');
            INSERT INTO dbo.ApplicationUserRoles (UserName, ApplicationCode, RoleCode, Status) VALUES
                (N'julian', N'APP', N'LECTURA', N'Active'), (N'maria', N'APP', N'ADMIN', N'Active');
            """);
        var configuration = Configuration();
        configuration["connectionString"] = db.Database.GetConnectionString()!;
        var config = JsonSerializer.Serialize(configuration);

        var rows = await new ExternalSqlReadService().ReadAccessesForExternalAccountIdsAsync(config, ["julian", "sinroles"]);

        Assert.Single(rows);
        Assert.All(rows, row => Assert.True(row.CoverageComplete));
        Assert.All(rows, row => Assert.False(string.IsNullOrEmpty(row.ExternalAccountId)));
        Assert.Contains(rows, x => x.UserName == "julian" && x.AccessCode == "LECTURA");
        Assert.DoesNotContain(rows, x => x.UserName == "sinroles");
        Assert.DoesNotContain(rows, x => x.UserName == "maria");

        var moreThanOneBatch = Enumerable.Range(0, 500).Select(index => $"sin-cuenta-{index}")
            .Append("julian").ToArray();
        var lastBatchRows = await new ExternalSqlReadService().ReadAccessesForExternalAccountIdsAsync(config, moreThanOneBatch);
        Assert.Single(lastBatchRows);
        Assert.Equal("julian", lastBatchRows[0].UserName);

        var customConfig = JsonSerializer.Serialize(new
        {
            connectionString = db.Database.GetConnectionString(), accountSource = "Custom",
            mechanisms = new[] { new ConnectorAccessMechanismConfiguration { Id = Guid.NewGuid(), Name = "Accesos", Kind = "SqlEntitlementTable",
                AccessQuery = "SELECT UserName, UserName AS ExternalAccountId, ApplicationCode, RoleCode AS AccessCode FROM dbo.ApplicationUserRoles",
                ScopedAccessQuery = "SELECT UserName, UserName AS ExternalAccountId, ApplicationCode, RoleCode AS AccessCode FROM dbo.ApplicationUserRoles WHERE UserName IN ({{SATAxisExternalAccountIdParameters}})" } }
        });
        var customRows = await new ExternalSqlReadService().ReadAccessesForExternalAccountIdsAsync(customConfig, ["julian"]);
        Assert.Single(customRows);
        Assert.Equal("julian", customRows[0].UserName);
        Assert.True(customRows[0].CoverageComplete);
        Assert.Empty(await new ExternalSqlReadService().ReadAccessesForExternalAccountIdsAsync(customConfig, ["sinroles"]));
    }
    private static Dictionary<string, string> Configuration() => new()
    {
        ["accountSource"] = "SqlTable", ["accountTable"] = "ApplicationUsers", ["accountNameColumn"] = "UserName", ["accountIdColumn"] = "UserName",
        ["mechanisms"] = JsonSerializer.Serialize(new[] { new ConnectorAccessMechanismConfiguration {
            Id = Guid.Parse("13774674-e51c-4eaa-8b1d-04761d8b9d5c"), Name = "Accesos", Kind = "SqlEntitlementTable",
            Table = "ApplicationUserRoles", AccountColumn = "UserName", AccessColumn = "RoleCode", ApplicationColumn = "ApplicationCode", StatusColumn = "Status"
        } }, new JsonSerializerOptions(JsonSerializerDefaults.Web))
    };
}
