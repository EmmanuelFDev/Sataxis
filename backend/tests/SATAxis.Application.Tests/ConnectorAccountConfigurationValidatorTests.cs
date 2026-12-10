using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

// Validación pura: no requiere un proveedor EF ni conexión a una base de datos.
public sealed class ConnectorAccountConfigurationValidatorTests
{
    private const string Inventory = "SELECT UserName, ExternalAccountId, AccessCode FROM dbo.Accesos;";
    private const string ScopedInventory = "SELECT UserName, ExternalAccountId, AccessCode FROM dbo.Accesos WHERE ExternalAccountId IN ({{SATAxisExternalAccountIdParameters}});";

    [Theory]
    [InlineData("Acceso")]
    [InlineData("ACCESO")]
    [InlineData(" acceso ")]
    public void MechanismNamesAreUniqueWithinConnectorIncludingDisabledConfigurations(string duplicate)
    {
        var first = new ConnectorAccessMechanismConfiguration { Id = Guid.NewGuid(), Name = "Acceso", Kind = "SqlDatabaseRole" };
        var second = first with { Id = Guid.NewGuid(), Name = duplicate, Kind = "SqlObjectGrant", Enabled = false };
        Assert.Contains("nombre único", ConnectorAccountConfigurationValidator.Validate("SqlServer", new() { Mechanisms = [first, second] }));
        Assert.Null(ConnectorAccountConfigurationValidator.Validate("SqlServer", new() { Mechanisms = [first] }));
        Assert.Null(ConnectorAccountConfigurationValidator.Validate("SqlServer", new() { Mechanisms = [second] }));
        Assert.Null(ConnectorAccountConfigurationValidator.Validate("SqlServer", new() { Mechanisms = [first, second with { Name = "Otro acceso" }] }));
    }

    [Fact]
    public void EmptyMechanismNameIsRejected()
    {
        Assert.Contains("nombre", ConnectorAccessMechanisms.Validate("SqlServer", [new() { Id = Guid.NewGuid(), Name = "  ", Kind = "SqlDatabaseRole" }]));
    }

    private static PutConnectorConfigurationRequest Custom(string inventory = Inventory, string scoped = ScopedInventory,
        string idType = "ExternalId", string mechanismKind = "SqlEntitlementTable") => new()
    {
        AccountSource = "Custom", Mechanisms = [new() { Id = Guid.NewGuid(), Name = "Accesos", Kind = mechanismKind,
            Table = "Accesos", AccountColumn = "UserName", AccessColumn = "AccessCode", AccessQuery = inventory, ScopedAccessQuery = scoped,
            Operations = mechanismKind == "SqlCustomCommand"
                ? [new() { OperationType = "Query", CommandTemplate = "SELECT CAST(0 AS bit)" }] : [] }],
        ExternalAccountIdType = idType,
        LookupByNameCommandTemplate = "SELECT Id AS ExternalAccountId, Usuario AS ResolvedAccountName FROM dbo.Usuarios WHERE Usuario = @UserName;",
        LookupByExternalIdCommandTemplate = "SELECT Id AS ExternalAccountId, Usuario AS ResolvedAccountName FROM dbo.Usuarios WHERE Id = @ExternalAccountId;",
    };

    [Fact]
    public void OdbcOnlyAcceptsCustomAccountQueriesAndItsCustomAccessMechanism()
    {
        const string type = TechnicalConnectionTypes.GenericOdbc;
        var configuration = Custom(mechanismKind: "SqlCustomCommand");
        Assert.Null(ConnectorAccountConfigurationValidator.Validate(type, configuration));
        Assert.Equal(new[] { "SqlCustomCommand" }, ConnectorOperationConfigurationService.SupportedActions(type));
        foreach (var source in new[] { "Native", "SqlTable" })
            Assert.Contains("consultas personalizadas", ConnectorAccountConfigurationValidator.Validate(type, new() { AccountSource = source }));
        Assert.Contains("no es compatible", ConnectorAccountConfigurationValidator.Validate(type, Custom()));

        var mechanism = Assert.Single(configuration.Mechanisms);
        Assert.Equal("Este Conector admite una sola configuración por tipo de mecanismo.",
            ConnectorAccessMechanisms.Validate(type,
                [mechanism, mechanism with { Id = Guid.NewGuid(), Name = "Otro acceso" }], configuration.AccountSource));
    }

    [Fact]
    public void CustomAccountSourceRequiresBothExplicitInventories()
    {
        Assert.Contains("consultas de inventario", ConnectorAccountConfigurationValidator.Validate("SqlServer", Custom("", "")));
        Assert.Contains("consulta acotada", ConnectorAccountConfigurationValidator.Validate("SqlServer", Custom(scoped: "")));
        Assert.Contains("consulta acotada", ConnectorAccountConfigurationValidator.Validate("SqlServer", Custom(scoped: Inventory)));
        Assert.Null(ConnectorAccountConfigurationValidator.Validate("SqlServer", Custom()));
    }

    [Fact]
    public void CustomSqlIdentifierTypeIsNoLongerConfiguredByTheInventory()
    {
        Assert.Null(ConnectorAccountConfigurationValidator.Validate("SqlServer", Custom(idType: "Login")));
        Assert.Null(ConnectorAccountConfigurationValidator.Validate("SqlServer", Custom(idType: "ExternalId")));
    }

    [Theory]
    [InlineData("Native")]
    [InlineData("SqlTable")]
    public void StandardInventoriesDoNotRequireCustomQueries(string source)
    {
        Assert.Null(ConnectorAccountConfigurationValidator.Validate("SqlServer", new()
        {
            AccountSource = source, AccountTable = "Usuarios", AccountIdColumn = "Id", AccountNameColumn = "Usuario",
            Mechanisms = source == "SqlTable" ? [new() { Id = Guid.NewGuid(), Name = "Accesos", Kind = "SqlEntitlementTable", Table = "Accesos", AccountColumn = "Usuario", AccessColumn = "Permiso" }] : [],
        }));
    }

    [Fact]
    public void ApplicationTableRequiresAnEnabledTableMechanism()
    {
        var configuration = new PutConnectorConfigurationRequest { AccountSource = "SqlTable", AccountTable = "Usuarios" };
        Assert.Contains("Tabla de accesos", ConnectorAccountConfigurationValidator.Validate("SqlServer", configuration));
        Assert.Contains("Tabla de accesos", ConnectorAccountConfigurationValidator.Validate("SqlServer", new() {
            AccountSource = "SqlTable", AccountTable = "Usuarios",
            Mechanisms = [new() { Id = Guid.NewGuid(), Name = "Tabla", Kind = "SqlEntitlementTable", Enabled = false }] }));
        Assert.Contains("dentro de cada mecanismo", ConnectorAccountConfigurationValidator.Validate("SqlServer", new() {
            AccountSource = "SqlTable", AccountTable = "Usuarios", AccessQuery = Inventory, ScopedAccessQuery = ScopedInventory }));
    }

    [Theory]
    [InlineData("SqlDatabaseRole")]
    [InlineData("SqlObjectGrant")]
    public void ApplicationAccountsRejectNativeMechanisms(string kind)
    {
        Assert.Contains("usuarios nativos", ConnectorAccountConfigurationValidator.Validate("SqlServer", new()
        {
            AccountSource = "SqlTable", AccountTable = "Usuarios",
            Mechanisms = [new() { Id = Guid.NewGuid(), Name = "Acceso", Kind = kind }],
        }));
    }

    [Fact]
    public void CustomInventoriesRemainReadOnly()
    {
        Assert.NotNull(ConnectorAccountConfigurationValidator.Validate("SqlServer", Custom(inventory: "DELETE FROM dbo.Accesos;")));
        Assert.NotNull(ConnectorAccountConfigurationValidator.Validate("SqlServer", Custom(scoped: "DELETE FROM dbo.Accesos WHERE ExternalAccountId IN ({{SATAxisExternalAccountIdParameters}});")));
    }

    [Fact]
    public void LegacyNameScopeCannotBeReinterpretedAsExternalIds()
    {
        Assert.Contains("SATAxisExternalAccountIdParameters", ConnectorAccountConfigurationValidator.Validate("SqlServer",
            Custom(scoped: "SELECT UserName, ExternalAccountId FROM dbo.Accesos WHERE UserName IN ({{SATAxisAccountParameters}});")));
    }

    [Fact]
    public void EnabledCustomMechanismRequiresAnExplicitOperationSet()
    {
        var profile = new ConnectorAccessMechanismConfiguration { Id = Guid.NewGuid(), Name = "Personalizado", Kind = "SqlCustomCommand",
            AccessQuery = Inventory, ScopedAccessQuery = ScopedInventory };
        Assert.Contains("configurar las operaciones", ConnectorAccessMechanisms.Validate("SqlServer", [profile]));
        Assert.Null(ConnectorAccessMechanisms.Validate("SqlServer", [profile with { Enabled = false }]));
    }

    [Theory]
    [InlineData("Query")]
    [InlineData("Grant")]
    [InlineData("Revoke")]
    [InlineData("Verify")]
    [InlineData("Rollback")]
    public void EachAutomaticCustomOperationRequiresItsOwnCommand(string operationType)
    {
        var operation = new ConnectorAccessMechanismOperation { OperationType = operationType, ExecutionMode = "Automatic" };
        var profile = new ConnectorAccessMechanismConfiguration { Id = Guid.NewGuid(), Name = "Personalizado", Kind = "SqlCustomCommand",
            AccessQuery = Inventory, ScopedAccessQuery = ScopedInventory, Operations = [operation] };
        Assert.Contains("requiere su comando", ConnectorAccessMechanisms.Validate("SqlServer", [profile]));
        var complete = new[] { operation with { CommandTemplate = "SELECT CAST(1 AS bit);" } }
            .Concat(new[] { "Query", "Verify" }.Where(dependency => dependency != operationType)
                .Select(dependency => new ConnectorAccessMechanismOperation { OperationType = dependency, CommandTemplate = "SELECT CAST(1 AS bit);" })).ToArray();
        Assert.Null(ConnectorAccessMechanisms.Validate("SqlServer", [profile with { Operations = complete }]));
        Assert.Null(ConnectorAccessMechanisms.Validate("SqlServer", [profile with { Operations = [operation with { ExecutionMode = "Unavailable" }] }]));
        Assert.NotNull(ConnectorAccessMechanisms.Validate("SqlServer", [profile with { Operations = [operation with { ExecutionMode = "TaskOnly" }] }]));
    }

    [Fact]
    public void TableRollbackRequiresCustomSqlButGeneratedOperationsDoNot()
    {
        var profile = new ConnectorAccessMechanismConfiguration { Id = Guid.NewGuid(), Name = "Tabla", Kind = "SqlEntitlementTable",
            Table = "Accesos", AccountColumn = "Usuario", AccessColumn = "Permiso",
            Operations = [new() { OperationType = "Query" }, new() { OperationType = "Grant" }, new() { OperationType = "Revoke" }, new() { OperationType = "Verify" }],
        };
        Assert.Null(ConnectorAccessMechanisms.Validate("SqlServer", [profile]));
        Assert.Contains("requiere su comando", ConnectorAccessMechanisms.Validate("SqlServer", [profile with { Operations = [.. profile.Operations, new() { OperationType = "Rollback" }] }]));
        Assert.Null(ConnectorAccessMechanisms.Validate("SqlServer", [profile with { Operations = [.. profile.Operations, new() { OperationType = "Rollback", ExecutionMode = "Unavailable" }] }]));
    }
}
