using System.Data;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class ConnectorMechanismTests
{
    [Fact]
    public void SqlRoleCaptureDistinguishesEveryTableRightAndRejectsAmbiguousDefinitions()
    {
        var resource = new TechnicalAccessResource { Id = 7, ExternalReference = "dbo.Facturas", ExternalReferenceType = "SqlObjectGrant" };
        var rights = new[] { "SELECT", "INSERT", "UPDATE", "DELETE", "REFERENCES" };
        var roles = rights.Select((right, index) => new TechnicalRole { Id = index + 1,
            MaterializationMode = "PlatformEntitlement", Action = "SqlObjectGrant", AccessRight = right, TechnicalAccessResourceId = resource.Id }).ToArray();
        var resolve = typeof(ConnectorCaptureService).GetMethod("ResolveSqlTechnicalRole", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        foreach (var right in rights.Append("EXECUTE"))
        {
            var observation = new SATAxis.Application.Connectors.ExternalSqlAccessObservation("cuenta", "APP", "dbo.Facturas", "", "SqlObjectGrant") { AccessRight = right };
            object?[] arguments = [observation, roles, new[] { resource }, false];
            var matched = (TechnicalRole?)resolve.Invoke(null, arguments);
            Assert.Equal(right == "EXECUTE" ? null : right, matched?.AccessRight);
            Assert.False((bool)arguments[3]!);
        }
        roles[1].AccessRight = "SELECT";
        object?[] ambiguous = [new SATAxis.Application.Connectors.ExternalSqlAccessObservation("cuenta", "APP", "dbo.Facturas", "", "SqlObjectGrant") { AccessRight = "SELECT" }, roles, new[] { resource }, false];
        Assert.Null(resolve.Invoke(null, ambiguous));
        Assert.True((bool)ambiguous[3]!);
    }

    [Theory]
    [InlineData("SqlDatabaseRole")]
    [InlineData("SqlObjectGrant")]
    [InlineData("SqlEntitlementTable")]
    [InlineData("SqlCustomCommand")]
    public void RolesAndPermissionsResolveTheSameCommonDefaultsAndIndependentOverrides(string kind)
    {
        var mechanism = new ConnectorAccessMechanismConfiguration { Id = Guid.NewGuid(), Name = "Común", Kind = kind,
            Table = "Accesos", AccountColumn = "Cuenta", AccessColumn = "Acceso",
            Operations = [new() { OperationType = "Query", CommandTemplate = "SELECT 1;", TimeoutSeconds = 75, MaxRetries = 0 }] };
        var connector = Connector(mechanism);
        foreach (var operation in new[] { "Query", "Grant", "Revoke", "Verify", "Rollback" })
        {
            var permission = ConnectorOperationConfigurationService.Resolve(connector, null,
                new TechnicalPermissionOperation { OperationType = operation, ExecutionMode = "InheritConnector" }, mechanism.Id);
            var role = ConnectorOperationConfigurationService.Resolve(connector, null,
                new TechnicalRoleOperation { OperationType = operation, ConfigurationSource = "Inherited" }, mechanism.Id);
            Assert.Equal(permission, role);
        }
        var customizedRole = new TechnicalRoleOperation { OperationType = "Query", ConfigurationSource = "Override",
            ExecutionMode = "Automatic", CommandTemplate = "SELECT 0;", TimeoutSeconds = 120, MaxRetries = 0, IdempotencyMode = "None" };
        var customizedPermission = new TechnicalPermissionOperation { OperationType = "Query", ExecutionMode = "Automatic",
            CommandTemplate = "SELECT 0;", TimeoutSeconds = 120, MaxRetries = 0, IdempotencyMode = "None" };
        Assert.Equal(ConnectorOperationConfigurationService.Resolve(connector, null, customizedRole, mechanism.Id),
            ConnectorOperationConfigurationService.Resolve(connector, null, customizedPermission, mechanism.Id));
        connector = Connector(mechanism with { Operations = [mechanism.Operations[0] with { CommandTemplate = "SELECT 2;" }] });
        Assert.Equal("SELECT 0;", ConnectorOperationConfigurationService.Resolve(connector, null, customizedRole, mechanism.Id).CommandTemplate);
        Assert.Equal("SELECT 2;", ConnectorOperationConfigurationService.Resolve(connector, null,
            new TechnicalPermissionOperation { OperationType = "Query", ExecutionMode = "InheritConnector" }, mechanism.Id).CommandTemplate);
        connector = Connector(mechanism with { Operations = [] });
        Assert.Equal("Automatic", ConnectorOperationConfigurationService.Resolve(connector, null, customizedRole, mechanism.Id).ExecutionMode);
        connector = Connector(mechanism with { Enabled = false });
        Assert.Equal("Unavailable", ConnectorOperationConfigurationService.Resolve(connector, null, customizedRole, mechanism.Id).ExecutionMode);
        Assert.Equal("Unavailable", ConnectorOperationConfigurationService.Resolve(connector, null, customizedPermission, mechanism.Id).ExecutionMode);
    }

    [Theory]
    [InlineData("SqlDatabaseRole", "Grant", "Automatic", 1)]
    [InlineData("SqlEntitlementTable", "Grant", "Automatic", 1)]
    [InlineData("SqlEntitlementTable", "Rollback", "Unavailable", 0)]
    public void MechanismDefaultsDoNotInheritHiddenConnectorOverrides(string kind, string operationType, string mode, int retries)
    {
        var mechanism = new ConnectorAccessMechanismConfiguration { Id = Guid.NewGuid(), Name = "Estándar", Kind = kind };
        var connector = Connector(mechanism);
        var hidden = new ConnectorOperationConfiguration { TimeoutSeconds = 150, MaxRetries = 4, ExecutionMode = "Unavailable", CommandTemplate = "SELECT 99;" };
        var effective = ConnectorOperationConfigurationService.Resolve(connector, hidden,
            new TechnicalPermissionOperation { OperationType = operationType, ExecutionMode = "InheritConnector" }, mechanism.Id);
        Assert.Equal(mode, effective.ExecutionMode);
        Assert.Equal(60, effective.TimeoutSeconds);
        Assert.Equal(retries, effective.MaxRetries);
        Assert.Null(effective.CommandTemplate);
    }

    [Fact]
    public void SqlRespectsNonIdempotentSelectionEvenWithStandardCommands()
    {
        var mechanism = new ConnectorAccessMechanismConfiguration { Id = Guid.NewGuid(), Name = "Rol", Kind = "SqlDatabaseRole",
            Operations = [new() { OperationType = "Grant", TimeoutSeconds = 120, IdempotencyMode = "None", MaxRetries = 0 }] };
        var effective = ConnectorOperationConfigurationService.Resolve(Connector(mechanism), null,
            new TechnicalPermissionOperation { OperationType = "Grant", ExecutionMode = "InheritConnector" }, mechanism.Id);
        Assert.Equal(120, effective.TimeoutSeconds);
        Assert.Equal("None", effective.IdempotencyMode);
        Assert.Equal(0, effective.MaxRetries);
        Assert.Null(effective.CommandTemplate);
    }

    [Fact]
    public void CustomMutationRequiresReadAndVerifyButTimeoutOnlyDoesNotRequireACommand()
    {
        var mechanism = new ConnectorAccessMechanismConfiguration { Id = Guid.NewGuid(), Name = "Rol", Kind = "SqlDatabaseRole",
            Operations = [new() { OperationType = "Grant", TimeoutSeconds = 120, IdempotencyMode = "Executor", MaxRetries = 1 }] };
        Assert.Null(ConnectorAccessMechanisms.Validate("SqlServer", [mechanism]));
        Assert.NotNull(ConnectorAccessMechanisms.Validate("SqlServer", [mechanism with {
            Operations = [mechanism.Operations[0] with { CommandTemplate = "" }] }]));
        Assert.NotNull(ConnectorAccessMechanisms.Validate("SqlServer", [mechanism with {
            Operations = [mechanism.Operations[0] with { CommandTemplate = "EXEC dbo.Asignar;" },
                new() { OperationType = "Verify", ExecutionMode = "Unavailable" }] }]));
        Assert.NotNull(ConnectorAccessMechanisms.Validate("SqlServer", [mechanism with { Kind = "SqlCustomCommand",
            Operations = [mechanism.Operations[0] with { CommandTemplate = "EXEC dbo.Asignar;" }] }]));
        Assert.Null(ConnectorAccessMechanisms.Validate("SqlServer", [mechanism with { Kind = "SqlObjectGrant" }]));
    }

    [Fact]
    public void SqlAllowsOneConfigurationPerKindEvenWhenOneIsDisabled()
    {
        var first = new ConnectorAccessMechanismConfiguration { Id = Guid.NewGuid(), Name = "Tabla principal",
            Kind = "SqlEntitlementTable", Schema = "dbo", Table = "Accesos", AccountColumn = "Usuario", AccessColumn = "Permiso" };
        var second = first with { Id = Guid.NewGuid(), Name = "Tabla alternativa", Enabled = false };
        Assert.Contains("una sola configuración por tipo", ConnectorAccessMechanisms.Validate("SqlServer", [first, second]));
        Assert.Null(ConnectorAccessMechanisms.Validate("SqlServer", [first, second with { Kind = "SqlDatabaseRole" }]));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PresenceQueriesRequireAnExplicitSingleResult()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var context = fixture.CreateContext();
        await using var connection = new SqlConnection(context.Database.GetConnectionString()); await connection.OpenAsync();
        foreach (var sql in new[] { "SELECT CAST(NULL AS bit);", "SELECT 0 WHERE 1=0;", "SELECT 1 UNION ALL SELECT 0;", "SELECT 1,0;", "SELECT 1; SELECT 0;", "SELECT N'desconocido';" })
        {
            await using var invalid = new SqlCommand(sql, connection);
            await Assert.ThrowsAsync<InvalidOperationException>(() => SqlAccessPresenceReader.ReadAsync(invalid, "LEER", CancellationToken.None));
        }
        foreach (var pair in new[] { ("SELECT CAST(0 AS bit);", false), ("SELECT N'Present';", true), ("SELECT N'LEER';", true) })
        {
            await using var valid = new SqlCommand(pair.Item1, connection);
            Assert.Equal(pair.Item2, (await SqlAccessPresenceReader.ReadAsync(valid, "LEER", CancellationToken.None)).PermissionPresent);
        }
    }

    private static Connector Connector(params ConnectorAccessMechanismConfiguration[] mechanisms)
    {
        var connector = new Connector { OperationalConfigurationJson = JsonSerializer.Serialize(new { mechanisms }, new JsonSerializerOptions(JsonSerializerDefaults.Web)) };
        // Fixture de lógica: cargar una navegación sin modificar el contrato del dominio.
        typeof(Connector).GetProperty(nameof(SATAxis.Domain.Entities.Connector.TechnicalConnection))!
            .SetValue(connector, new TechnicalConnection { Type = TechnicalConnectionTypes.SqlServer });
        return connector;
    }

    [Fact]
    public void FrozenOperationChangesWhenSqlRightOrMechanismDestinationChanges()
    {
        var mechanism = new ConnectorAccessMechanismConfiguration { Id = Guid.NewGuid(), Name = "Tabla", Kind = "SqlEntitlementTable",
            Table = "Accesos", AccountColumn = "Usuario", AccessColumn = "Permiso" };
        var connector = Connector(mechanism);
        var permission = new TechnicalPermission { ConnectorId = connector.Id, TechnicalAccessResourceId = 7,
            Action = "SqlEntitlementTable", AccessMechanismId = mechanism.Id };
        var first = AccessImpactService.AccessDefinitionFingerprint(connector, permission, null);
        connector.OperationalConfigurationJson = JsonSerializer.Serialize(new { mechanisms = new[] { mechanism with { Table = "Otra" } } }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.NotEqual(first, AccessImpactService.AccessDefinitionFingerprint(connector, permission, null));
        permission.AccessMechanismId = null; permission.Action = "SqlObjectGrant"; permission.AccessRight = "SELECT";
        var select = AccessImpactService.AccessDefinitionFingerprint(connector, permission, null);
        var role = new TechnicalRole { ConnectorId = connector.Id, TechnicalAccessResourceId = 7,
            MaterializationMode = "PlatformEntitlement", Action = "SqlObjectGrant", AccessRight = "SELECT" };
        Assert.Equal(select, AccessImpactService.AccessDefinitionFingerprint(connector, null, role));
        role.AccessRight = "UPDATE";
        Assert.NotEqual(select, AccessImpactService.AccessDefinitionFingerprint(connector, null, role));
        permission.AccessRight = "DELETE";
        Assert.NotEqual(select, AccessImpactService.AccessDefinitionFingerprint(connector, permission, null));
        var command = new AccessImpactService.TechnicalAccessRuntimeCommand(1, "SQL", "TechnicalPermission", 1, 1,
            "", "", "", "", "", "Automatic", 60, 0, "None") { AccessDefinitionFingerprint = select };
        var initial = AccessImpactService.BuildEffectiveOperationSnapshot(command, "Grant");
        Assert.NotEqual(initial.Hash, AccessImpactService.BuildEffectiveOperationSnapshot(command with {
            AccessDefinitionFingerprint = AccessImpactService.AccessDefinitionFingerprint(connector, permission, null) }, "Grant").Hash);
    }

    [Theory]
    [InlineData("Query")]
    [InlineData("Grant")]
    [InlineData("Revoke")]
    [InlineData("Verify")]
    [InlineData("Rollback")]
    public void SqlWithoutAdditionalMechanismsKeepsNativeAutomaticOperations(string operationType)
    {
        var connector = Connector();
        Assert.Null(ConnectorAccountConfigurationValidator.Validate("SqlServer", new() { AccountSource = "Native" }));
        Assert.Null(ConnectorAccessMechanisms.Resolve(connector, null, "SqlDatabaseRole"));
        Assert.Null(ConnectorAccessMechanisms.Resolve(connector, null, "SqlObjectGrant"));
        var permission = ConnectorOperationConfigurationService.Resolve(connector, null,
            new TechnicalPermissionOperation { OperationType = operationType, ExecutionMode = "InheritConnector" });
        var role = ConnectorOperationConfigurationService.Resolve(connector, null,
            new TechnicalRoleOperation { OperationType = operationType, ConfigurationSource = "Inherited" });
        Assert.Equal("Automatic", permission.ExecutionMode);
        Assert.Equal("Automatic", role.ExecutionMode);
        Assert.Null(permission.CommandTemplate);
        Assert.Null(role.CommandTemplate);
    }

    [Fact]
    public void CommonCommandsApplyToRolesAndPermissionsAndDisabledMechanismsCannotBeOverridden()
    {
        var first = new ConnectorAccessMechanismConfiguration { Id = Guid.NewGuid(), Name = "Primera", Kind = "SqlCustomCommand",
            Operations = [new() { OperationType = "Query", CommandTemplate = "SELECT 1;" }] };
        var second = first with { Id = Guid.NewGuid(), Name = "Segunda", Operations = [] };
        var connector = Connector(first, second);
        var operation = new TechnicalPermissionOperation { OperationType = "Query", ExecutionMode = "InheritConnector" };
        var inherited = new ConnectorOperationConfiguration { CommandTemplate = "SELECT 'ajena';", ExecutionMode = "Automatic" };
        Assert.Equal("SELECT 1;", ConnectorOperationConfigurationService.Resolve(connector, inherited, operation, first.Id).CommandTemplate);
        var absent = ConnectorOperationConfigurationService.Resolve(connector, inherited, operation, second.Id);
        Assert.Equal("Unavailable", absent.ExecutionMode);
        Assert.Null(absent.CommandTemplate);
        Assert.Equal("SELECT 1;", ConnectorOperationConfigurationService.Resolve(connector, inherited,
            new TechnicalRoleOperation { OperationType = "Query", ConfigurationSource = "Inherited" }, first.Id).CommandTemplate);
        connector = Connector(first with { Enabled = false });
        Assert.Equal("Unavailable", ConnectorOperationConfigurationService.Resolve(connector, inherited,
            withOverride(), first.Id).ExecutionMode);
        TechnicalPermissionOperation withOverride() => new() { OperationType = "Query", ExecutionMode = "Automatic", CommandTemplate = "SELECT 1;" };
    }

    [Fact]
    public void MechanismSelectionUsesItsIdentifierAndKind()
    {
        var first = new ConnectorAccessMechanismConfiguration { Id = Guid.NewGuid(), Name = "Primera", Kind = "SqlEntitlementTable",
            Table = "AccesosA", AccountColumn = "Usuario", AccessColumn = "Permiso" };
        Assert.Equal(first.Id, ConnectorAccessMechanisms.Resolve(Connector(first), first.Id, first.Kind)?.Id);
        Assert.Throws<InvalidOperationException>(() => ConnectorAccessMechanisms.Resolve(Connector(first), Guid.NewGuid(), null));
        Assert.Throws<InvalidOperationException>(() => ConnectorAccessMechanisms.Resolve(Connector(first), first.Id, "SqlDatabaseRole"));
    }

    [Fact]
    public void IncompleteCustomCommandsAndDuplicatedOperationsAreRejected()
    {
        var profile = new ConnectorAccessMechanismConfiguration { Id = Guid.NewGuid(), Name = "SQL", Kind = "SqlCustomCommand",
            Operations = [new() { OperationType = "Query", CommandTemplate = "DELETE FROM Tabla;" }] };
        Assert.NotNull(ConnectorAccessMechanisms.Validate("SqlServer", [profile]));
        Assert.NotNull(ConnectorAccessMechanisms.Validate("SqlServer", [profile with { Operations = [new() { OperationType = "Grant" }] }]));
        Assert.NotNull(ConnectorAccessMechanisms.Validate("SqlServer", [profile with { Operations = [new() { OperationType = "Query" }, new() { OperationType = "Query" }] }]));
        Assert.NotNull(ConnectorAccessMechanisms.Validate("SqlServer", null));
        Assert.NotNull(ConnectorAccessMechanisms.Validate("SqlServer", [profile, profile]));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task GeneratedTableOperationsUseExactIdentifiersTypedValuesAndPreserveOtherAccesses()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var context = fixture.CreateContext();
        await using var connection = new SqlConnection(context.Database.GetConnectionString()); await connection.OpenAsync();
        await using (var setup = new SqlCommand("CREATE TABLE dbo.[Accesos]]A]([Cuenta] nvarchar(100), [Clave] nvarchar(100), [Estado] nvarchar(100), Nota nvarchar(50) NULL, UNIQUE(Cuenta, Clave)); CREATE TABLE dbo.AccesosB(Cuenta nvarchar(100), Clave nvarchar(100));", connection))
            await setup.ExecuteNonQueryAsync();
        var profile = new ConnectorAccessMechanismConfiguration { Id = Guid.NewGuid(), Name = "Accesos", Kind = "SqlEntitlementTable",
            Table = "Accesos]A", AccountColumn = "Cuenta", AccessColumn = "Clave", StatusColumn = "Estado", ActiveValue = "Vigente", RevokedValue = "Retirado" };
        var statements = SqlEntitlementTableCommands.Build(profile);
        var payload = new Dictionary<string, string> { ["resolvedAccountName"] = "usuario';--", ["resourceExternalReference"] = "LEER",
            ["mechanismActiveValue"] = "Vigente", ["mechanismRevokedValue"] = "Retirado" };
        async Task<object?> Execute(string sql, string permission = "LEER")
        {
            payload["resourceExternalReference"] = permission;
            await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(IsolationLevel.Serializable);
            await using var command = new SqlCommand(sql, connection, transaction);
            AccessImpactService.AddSqlParameters(command, payload, "usuario';--", permission, "");
            var result = await command.ExecuteScalarAsync(); await transaction.CommitAsync(); return result;
        }
        Assert.Equal(false, await Execute(statements.Query));
        await Execute(statements.Grant); await Execute(statements.Grant); await Execute(statements.Grant, "OTRO");
        Assert.Equal(true, await Execute(statements.Query));
        await Execute(statements.Revoke);
        Assert.Equal(false, await Execute(statements.Query));
        Assert.Equal(true, await Execute(statements.Query, "OTRO"));
        await using var count = new SqlCommand("SELECT COUNT(*) FROM dbo.[Accesos]]A];", connection);
        Assert.Equal(2, await count.ExecuteScalarAsync());
        var physicalDelete = SqlEntitlementTableCommands.Build(profile with { Table = "AccesosB", StatusColumn = "" });
        await Execute(physicalDelete.Grant); await Execute(physicalDelete.Revoke);
        Assert.Equal(false, await Execute(physicalDelete.Query));
        Assert.Equal(true, await Execute(statements.Query, "OTRO"));
    }
}
