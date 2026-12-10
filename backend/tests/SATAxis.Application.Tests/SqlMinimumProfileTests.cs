using System.Reflection;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class SqlMinimumProfileTests
{
    [Fact]
    public void AutomaticModeWithoutOwnCommandPreservesTheMechanismCommand()
    {
        var mechanism = Mechanism(custom: true);
        var connector = new Connector { OperationalConfigurationJson = Configuration(mechanism) };
        typeof(Connector).GetProperty(nameof(Connector.TechnicalConnection))!.SetValue(connector, new TechnicalConnection { Type = "SqlServer" });
        var effective = ConnectorOperationConfigurationService.Resolve(connector, null,
            new TechnicalPermissionOperation { OperationType = "Revoke", ExecutionMode = "Automatic" }, mechanism.Id);
        Assert.Equal("Automatic", effective.ExecutionMode);
        Assert.Equal(mechanism.Operations.Single(x => x.OperationType == "Revoke").CommandTemplate, effective.CommandTemplate);
        var own = ConnectorOperationConfigurationService.Resolve(connector, null,
            new TechnicalPermissionOperation { OperationType = "Revoke", ExecutionMode = "Automatic", CommandTemplate = "UPDATE dbo.Otra SET Perfil=5" }, mechanism.Id);
        Assert.Equal("UPDATE dbo.Otra SET Perfil=5", own.CommandTemplate);
        Assert.Null(ConnectorAccessMechanisms.Validate("SqlServer", [mechanism], "SqlTable"));
        Assert.NotNull(ConnectorAccessMechanisms.Validate("SqlServer", [mechanism with { StatusColumn = "Estado" }], "SqlTable"));
        Assert.NotNull(ConnectorAccessMechanisms.Validate("SqlServer", [mechanism with { Kind = "SqlCustomCommand" }], "Custom"));
        var permission = new TechnicalPermission { AccessMechanismId = mechanism.Id, Action = "SqlEntitlementTable" };
        var frozen = AccessImpactService.AccessDefinitionFingerprint(connector, permission, null);
        connector.OperationalConfigurationJson = Configuration(mechanism with { MinimumAccessReference = "4" });
        Assert.NotEqual(frozen, AccessImpactService.AccessDefinitionFingerprint(connector, permission, null));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task MinimumProfileRevokePreservesAccountsAndRollsBackDestructiveCommands()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var platform = new TechnicalPlatform { Code = "SQL", Name = "SQL" };
        var application = new BusinessApplication { Code = "APP", Name = "Aplicación" };
        db.AddRange(platform, application); await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = "SQL", Name = "SQL", Type = "SqlServer", TechnicalPlatformId = platform.Id,
            ConfigurationJson = JsonSerializer.Serialize(new { connectionString = db.Database.GetConnectionString() }) };
        db.Add(connection); await db.SaveChangesAsync();
        var mechanism = Mechanism(custom: true);
        var connector = new Connector { Code = "SQL", Name = "SQL", TechnicalConnectionId = connection.Id, OperationalConfigurationJson = Configuration(mechanism) };
        db.Add(connector); await db.SaveChangesAsync();
        var resources = new[] { "5", "2" }.Select(reference => new TechnicalAccessResource { Code = "R" + reference,
            TechnicalConnectionId = connection.Id, BusinessApplicationId = application.Id, ResourceType = "Object",
            ExternalReference = reference, ExternalReferenceType = "SqlEntitlementTable" }).ToArray();
        db.AddRange(resources); await db.SaveChangesAsync();
        var permissions = resources.Select(resource => new TechnicalPermission { Code = resource.Code, Name = resource.Code,
            BusinessApplicationId = application.Id, ConnectorId = connector.Id, TechnicalAccessResourceId = resource.Id,
            AccessMechanismId = mechanism.Id, Action = "SqlEntitlementTable" }).ToArray();
        var roles = resources.Select(resource => new TechnicalRole { Code = resource.Code, Name = resource.Code,
            BusinessApplicationId = application.Id, ConnectorId = connector.Id, TechnicalAccessResourceId = resource.Id,
            AccessMechanismId = mechanism.Id, Action = "SqlEntitlementTable", MaterializationMode = "PlatformEntitlement" }).ToArray();
        db.AddRange(permissions); db.AddRange(roles); await db.SaveChangesAsync();
        await db.Database.ExecuteSqlRawAsync("CREATE TABLE dbo.ProfileAccounts(Id int PRIMARY KEY, Perfil int NOT NULL); INSERT dbo.ProfileAccounts VALUES(42,5),(43,2);");
        var service = new AccessImpactService(db, null!, null!, null!);
        var execute = typeof(AccessImpactService).GetMethod("ExecuteSqlAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        foreach (var custom in new[] { true, false })
        foreach (var asRole in new[] { false, true })
        {
            mechanism = Mechanism(custom) with { Id = mechanism.Id };
            connector.OperationalConfigurationJson = Configuration(mechanism);
            await db.SaveChangesAsync();
            await db.Database.ExecuteSqlRawAsync("UPDATE dbo.ProfileAccounts SET Perfil=5 WHERE Id=42;");
            var retained = await Run(0, asRole);
            Assert.True(retained.Verified, retained.Message);
            Assert.False(retained.Executed);
            Assert.True(retained.RequestedAccessRetained);
            using (var evidence = JsonDocument.Parse(retained.StructuredOutputJson))
            {
                Assert.True(evidence.RootElement.GetProperty("permissionPresent").GetBoolean());
                Assert.True(evidence.RootElement.GetProperty("expectedPresent").GetBoolean());
                Assert.True(evidence.RootElement.GetProperty("minimumAccessRetained").GetBoolean());
            }
            var granted = await Run(1, asRole, operation: "Grant");
            Assert.True(granted.Verified, granted.Message);
            Assert.Equal(2, await Profile(42));
            Assert.Equal(2, await Profile(43));
            var absentMinimum = await Run(0, asRole);
            Assert.True(absentMinimum.Verified, absentMinimum.Message);
            Assert.False(absentMinimum.RequestedAccessRetained);
            Assert.False(absentMinimum.Executed);
            Assert.Equal(2, await Profile(42));
            var revoked = await Run(1, asRole);
            Assert.True(revoked.Verified, revoked.Message);
            Assert.True(revoked.Executed);
            Assert.False(revoked.RequestedAccessRetained);
            Assert.Equal(5, await Profile(42));
            Assert.Equal(2, await Profile(43));
        }
        // Una sentencia propia destructiva nunca puede acreditar éxito borrando la Cuenta.
        await db.Database.ExecuteSqlRawAsync("UPDATE dbo.ProfileAccounts SET Perfil=2 WHERE Id=42;");
        var destructive = await Run(1, false, destructive: true);
        Assert.False(destructive.Verified);
        Assert.True(destructive.TransactionRolledBack);
        Assert.Equal(2, await Profile(42));
        Assert.Equal(2, await Profile(43));

        async Task<int> Profile(int id) => await db.Database.SqlQuery<int>($"SELECT Perfil AS Value FROM dbo.ProfileAccounts WHERE Id={id}").SingleAsync();
        async Task<AccessImpactService.PlatformExecutionResult> Run(int index, bool asRole, bool destructive = false, string operation = "Revoke")
        {
            var permissionOperations = new[] { "Query", "Revoke", "Verify" }.Select(type => new TechnicalPermissionOperation
                { OperationType = type, ExecutionMode = type == "Revoke" ? "Automatic" : "InheritConnector" }).ToArray();
            var command = asRole
                ? AccessImpactService.BuildRuntimeCommand(roles[index], [], operation, connector, [])
                : AccessImpactService.BuildRuntimeCommand(permissions[index], permissionOperations, operation, connector, [])!;
            if (destructive) command = command with { RevokeCommandTemplate = "DELETE dbo.ProfileAccounts WHERE Id=@ExternalAccountId", VerificationCommandTemplate = "SELECT CAST(0 AS bit)" };
            var payload = new Dictionary<string, string> { ["externalAccountId"] = "42", ["resolvedAccountName"] = "cuenta", ["applicationCode"] = "APP" };
            return await (Task<AccessImpactService.PlatformExecutionResult>)execute.Invoke(service,
                [connector, asRole ? roles[index] : null, asRole ? null : permissions[index], new Account(), command, operation, payload, CancellationToken.None, null])!;
        }
    }

    private static string Configuration(ConnectorAccessMechanismConfiguration mechanism) => JsonSerializer.Serialize(
        new { accountSource = "SqlTable", accountTableSchema = "dbo", accountTable = "ProfileAccounts", accountIdColumn = "Id", accountNameColumn = "UserName", mechanisms = new[] { mechanism } }, new JsonSerializerOptions(JsonSerializerDefaults.Web));

    private static ConnectorAccessMechanismConfiguration Mechanism(bool custom) => new()
    {
        Id = Guid.NewGuid(), Name = "Perfil único", Kind = "SqlEntitlementTable", Schema = "dbo", Table = "ProfileAccounts",
        AccountColumn = "Id", AccessColumn = "Perfil", AccountKey = "ExternalId", MinimumAccessReference = "5",
        Operations = custom ? [
            new() { OperationType = "Query", CommandTemplate = "SELECT CAST(CASE WHEN Perfil=@ResourceExternalReference THEN 1 ELSE 0 END AS bit) FROM dbo.ProfileAccounts WHERE Id=@ExternalAccountId" },
            new() { OperationType = "Verify", CommandTemplate = "SELECT CAST(CASE WHEN Perfil=@ResourceExternalReference THEN 1 ELSE 0 END AS bit) FROM dbo.ProfileAccounts WHERE Id=@ExternalAccountId" },
            new() { OperationType = "Revoke", CommandTemplate = "UPDATE dbo.ProfileAccounts SET Perfil=5 WHERE Id=@ExternalAccountId AND Perfil=@ResourceExternalReference" }
        ] : []
    };
}
