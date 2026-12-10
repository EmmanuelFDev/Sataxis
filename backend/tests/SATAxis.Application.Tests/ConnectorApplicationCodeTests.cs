using System.Reflection;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class ConnectorApplicationCodeTests
{
    public static IEnumerable<object[]> ConnectionTypes => typeof(TechnicalConnectionTypes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Where(field => field.IsLiteral && field.FieldType == typeof(string))
        .Select(field => new object[] { (string)field.GetRawConstantValue()! });

    [Theory]
    [MemberData(nameof(ConnectionTypes))]
    public void ManualCodeIsUsedOnlyBySupportedExecutorsAndCatalogApplicationTakesPriority(string type)
    {
        var connector = ConnectorForType(type);
        var account = new Account { Username = "usuario-prueba" };
        var configuration = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["applicationCode"] = "APP_MANUAL" };
        var supportsManualCode = type is TechnicalConnectionTypes.SqlServer or TechnicalConnectionTypes.PowerShell or TechnicalConnectionTypes.CommandLine;

        var fallback = AccessImpactPayloadBuilder.Build(null, account, null, null, connector, null, null,
            configuration, "Grant", "", "correlacion-prueba");
        var catalog = AccessImpactPayloadBuilder.Build(null, account, null, null, connector,
            new BusinessApplication { Code = "APP_CATALOGO" }, null, configuration, "Grant", "", "correlacion-prueba");
        var empty = AccessImpactPayloadBuilder.Build(null, account, null, null, connector, null, null,
            new Dictionary<string, string>(), "Grant", "", "correlacion-prueba");

        Assert.Equal(supportsManualCode ? "APP_MANUAL" : "", fallback["applicationCode"]);
        Assert.Equal("APP_CATALOGO", catalog["applicationCode"]);
        Assert.Equal("", empty["applicationCode"]);
    }

    [Theory]
    [InlineData("PowerShell", "APP_MANUAL")]
    [InlineData("CommandLine", "APP_MANUAL")]
    [InlineData("powershell", "APP_MANUAL")]
    [InlineData("OraclePowerShell", "")]
    [InlineData("", "")]
    public void ExecutorSelectionUsesAnExactType(string type, string expected)
    {
        var payload = AccessImpactPayloadBuilder.Build(null, new Account(), null, null,
            ConnectorForType(type), null, null,
            new Dictionary<string, string> { ["applicationCode"] = "APP_MANUAL" }, "Grant", "", "");

        Assert.Equal(expected, payload["applicationCode"]);
    }

    private static Connector ConnectorForType(string type)
    {
        var connector = new Connector();
        typeof(Connector).GetProperty(nameof(Connector.TechnicalConnection))!
            .SetValue(connector, new TechnicalConnection { Type = type });
        return connector;
    }
}
