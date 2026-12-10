using System.Text.Json;
using SATAxis.Application.Operations;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed class SapRoleConnectionTests
{
    private static readonly Dictionary<string, string> Direct = new()
    {
        ["sapConnectionMode"] = "Direct", ["host"] = "sap.example.invalid", ["systemNumber"] = "00",
        ["client"] = "001", ["language"] = "ES", ["credentialSource"] = "Manual"
    };

    [Theory]
    [InlineData("SapRoles")]
    [InlineData("SapHana")]
    public void BothRoleTypesAcceptDirectAndBalancedConnectionsAndRetainZeroes(string type)
    {
        var direct = JsonSerializer.SerializeToElement(Direct);
        Assert.Empty(TechnicalConnectionUpdateConfiguration.Validate(type, direct));
        var projected = TechnicalConnectionUpdateConfiguration.Project(type, direct.GetRawText());
        Assert.Equal("00", projected.GetProperty("systemNumber").GetString());
        Assert.Equal("001", projected.GetProperty("client").GetString());
        var balanced = JsonSerializer.SerializeToElement(new
        {
            sapConnectionMode = "LoadBalanced", sapMessageServer = "message.example.invalid", sapSystemId = "PRD",
            sapLogonGroup = "PUBLIC", sapMessageServerService = "3600", client = "001", language = "ES"
        });
        Assert.Empty(TechnicalConnectionUpdateConfiguration.Validate(type, balanced));
        Assert.Equal("PUBLIC", TechnicalConnectionUpdateConfiguration.Project(type, balanced.GetRawText()).GetProperty("sapLogonGroup").GetString());
        Assert.Equal("3600", TechnicalConnectionUpdateConfiguration.Project(type, balanced.GetRawText()).GetProperty("sapMessageServerService").GetString());
    }

    [Theory]
    [InlineData("host", "", "servidor")]
    [InlineData("client", "1", "tres dígitos")]
    [InlineData("client", "１２３", "tres dígitos")]
    [InlineData("mandante", "999", "contradictorios")]
    [InlineData("systemNumber", "0", "dos dígitos")]
    [InlineData("language", "ESP", "una o dos letras")]
    [InlineData("sapLanguage", "DE", "contradictorios")]
    [InlineData("destination", "other.example.invalid", "contradictorios")]
    [InlineData("sapMessageServer", "message.example.invalid", "balanceo")]
    [InlineData("sapMessageServerService", "3600", "balanceo")]
    [InlineData("sapConnectionMode", "Unknown", "modo RFC")]
    [InlineData("credentialSource", "PamWebService", "PAM no está habilitado")]
    public void RejectsInvalidOrConflictingConfiguration(string key, string value, string message)
    {
        var config = new Dictionary<string, string>(Direct) { [key] = value };
        var errors = TechnicalConnectionUpdateConfiguration.Validate("SapRoles", JsonSerializer.SerializeToElement(config));
        Assert.Contains(errors, x => x.ErrorMessage!.Contains(message, StringComparison.Ordinal));
    }

    [Fact]
    public void BalancedConnectionRequiresItsFieldsAndRejectsDirectDestination()
    {
        var config = new Dictionary<string, string>(Direct) { ["sapConnectionMode"] = "LoadBalanced" };
        var errors = SapRoleConnectionConfiguration.Validate(JsonSerializer.SerializeToElement(config)).Select(x => x.ErrorMessage).ToArray();
        Assert.Contains(errors, x => x!.Contains("servidor de mensajes"));
        Assert.Contains(errors, x => x!.Contains("identificador del sistema"));
        Assert.Contains(errors, x => x!.Contains("grupo de acceso"));
        Assert.Contains(errors, x => x!.Contains("no admite servidor"));
    }

    [Theory]
    [InlineData("SapHr")]
    [InlineData("SapSuccessFactors")]
    public void HrDoesNotAcquireRoleConfiguration(string type)
    {
        Assert.False(SapRoleConnectionConfiguration.AppliesTo(type));
        Assert.False(TechnicalConnectionUpdateConfiguration.IsEditable(type, "sapMessageServer"));
        Assert.False(TechnicalConnectionUpdateConfiguration.IsEditable(type, "sapMessageServerService"));
        Assert.Empty(TechnicalConnectionUpdateConfiguration.Validate(type, JsonSerializer.SerializeToElement(new { host = "hr.example.invalid" })));
        var configuration = new Dictionary<string, object?> { ["endpoint"] = "https://hr.example.invalid", ["mapping"] = "original" };
        var normalized = ConnectorConsoleApplicationService.NormalizeConnectorConfigForKind(type, configuration);
        configuration["connectorKind"] = type;
        Assert.Equal(configuration, normalized);
    }

    [Fact]
    public void RoleNormalizationNeverInventsDestinationOrArbitraryBapiCommands()
    {
        var result = ConnectorConsoleApplicationService.NormalizeConnectorConfigForKind("SapRoles", new());
        Assert.False(result.ContainsKey("host"));
        Assert.False(result.ContainsKey("client"));
        Assert.False(result.ContainsKey("systemNumber"));
        Assert.False(result.ContainsKey("accessQuery"));
        Assert.Equal(new[] { "cuentas", "roles", "vigencias" }, Assert.IsType<string[]>(result["readScopes"]));
    }

    [Theory]
    [InlineData("sapMessageServer")]
    [InlineData("sapMessageServerService")]
    [InlineData("sapSystemId")]
    [InlineData("sapLogonGroup")]
    [InlineData("sapConnectionMode")]
    [InlineData("client")]
    public void DestinationChangesInvalidateRoleAccountIdentityWithoutIncludingSecrets(string key)
    {
        var before = AccountIdentitySourceConfiguration.Project(Direct, "SapRoles", false);
        var afterConfig = new Dictionary<string, string>(Direct) { [key] = "changed", ["password"] = "test-secret" };
        var after = AccountIdentitySourceConfiguration.Project(afterConfig, "SapRoles", false);
        Assert.True(AccountIdentitySourceConfiguration.CouldAffectIdentity(key));
        Assert.NotEqual(JsonSerializer.Serialize(before), JsonSerializer.Serialize(after));
        Assert.DoesNotContain("test-secret", JsonSerializer.Serialize(after));
    }

    [Theory]
    [InlineData("SapRoles")]
    [InlineData("SapHana")]
    public async Task CreationRejectsInvalidSapDestinationBeforeReadingDatabaseOrSecrets(string type)
    {
        var service = new TechnicalConnectionConsoleApplicationService(null!, null!, null!);
        var result = await service.CreateAsync(JsonSerializer.SerializeToElement(new
        {
            code = "SAP", name = "Roles SAP", type, configurationJson = "{}"
        }));
        Assert.Equal(UseCaseHttpStatus.BadRequest, result.Status);
        Assert.Contains("mandante", JsonSerializer.Serialize(result.Value));
    }

    [Theory]
    [InlineData("", true)]
    [InlineData(" sapmsR01 ", true)]
    [InlineData("sap-ms_R01", true)]
    [InlineData("3600", true)]
    [InlineData("1", true)]
    [InlineData("65535", true)]
    [InlineData("0", false)]
    [InlineData("65536", false)]
    [InlineData("9999999999999", false)]
    [InlineData("-1", false)]
    [InlineData("+3600", false)]
    [InlineData("host:3600", false)]
    [InlineData("sap ms", false)]
    [InlineData("３６００", false)]
    [InlineData("3600abc", false)]
    public void MessageServiceAcceptsOnlyAnOptionalNameOrTcpPort(string service, bool valid)
    {
        var configuration = JsonSerializer.SerializeToElement(new
        {
            sapConnectionMode = "LoadBalanced", sapMessageServer = "message.example.invalid", sapSystemId = "R01",
            sapLogonGroup = "PUBLIC", sapMessageServerService = service, client = "001", language = "ES"
        });
        Assert.Equal(valid, !TechnicalConnectionUpdateConfiguration.Validate("SapRoles", configuration).Any());
    }
}
