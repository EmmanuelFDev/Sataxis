using System.Data;
using Microsoft.Data.SqlClient;
using SATAxis.Application.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class ApplicationConnectorIdentifierTests
{
    [Theory]
    [InlineData("VENTAS-01", "Text", "VENTAS-01", SqlDbType.NVarChar)]
    [InlineData(" 00012 ", "Int32", "12", SqlDbType.Int)]
    [InlineData("9223372036854775807", "Int64", "9223372036854775807", SqlDbType.BigInt)]
    public void UsesExplicitTypedIdentifierWithoutChangingApplicationCode(string value, string type, string expected, SqlDbType sqlType)
    {
        using var command = new SqlCommand();
        AccessImpactService.AddSqlParameters(command, new Dictionary<string, string> {
            ["externalApplicationIdentifier"] = value, ["applicationIdentifierType"] = type }, "usuario", "rol", "APP-INTERNA");
        Assert.Equal("APP-INTERNA", command.Parameters["@ApplicationCode"].Value);
        Assert.Equal(sqlType, command.Parameters["@ExternalApplicationIdentifier"].SqlDbType);
        Assert.Equal(expected, Convert.ToString(command.Parameters["@ExternalApplicationIdentifier"].Value));
    }

    [Theory]
    [InlineData("", "Int32")]
    [InlineData("APP", "Int32")]
    [InlineData("1.5", "Int32")]
    [InlineData("2147483648", "Int32")]
    [InlineData("9223372036854775808", "Int64")]
    [InlineData("1", "Decimal")]
    public void RejectsMissingInvalidOrOverflowingIdentifiers(string value, string type)
        => Assert.Throws<InvalidOperationException>(() => SqlTableApplicationIdentifier.Normalize(value, type));

    [Fact]
    public void PhysicalIdentitySeparatesApplicationsAndTables()
    {
        var mechanism = new ConnectorAccessMechanismConfiguration { Schema = "dbo", Table = "Accesos", AccessColumn = "RolID",
            ApplicationColumn = "SisID", ApplicationIdentifierType = "Int32" };
        var first = SqlTableApplicationIdentifier.Scope(mechanism, "12");
        Assert.Equal(first, SqlTableApplicationIdentifier.Scope(mechanism, "0012"));
        Assert.NotEqual(first, SqlTableApplicationIdentifier.Scope(mechanism, "13"));
        Assert.NotEqual(first, SqlTableApplicationIdentifier.Scope(mechanism with { Table = "OtrosAccesos" }, "12"));
        Assert.Equal("", SqlTableApplicationIdentifier.Scope(mechanism with { ApplicationColumn = "" }, null));
    }

    [Fact]
    public void EveryGeneratedOperationUsesTheExternalIdentifier()
    {
        var commands = SqlEntitlementTableCommands.Build(new() { Schema = "dbo", Table = "Accesos",
            AccountColumn = "UserID", AccessColumn = "RolID", ApplicationColumn = "SisID" });
        foreach (var sql in new[] { commands.Query, commands.Grant, commands.Revoke })
        {
            Assert.Contains("[SisID] = @ExternalApplicationIdentifier", sql);
            Assert.DoesNotContain("@ApplicationCode", sql);
        }
        Assert.NotNull(SqlAccessScopeCommandValidator.Validate("SELECT 1 -- @ExternalApplicationIdentifier", "@ExternalApplicationIdentifier"));
        Assert.Null(SqlAccessScopeCommandValidator.Validate(commands.Query, "@ExternalApplicationIdentifier"));
    }
}
