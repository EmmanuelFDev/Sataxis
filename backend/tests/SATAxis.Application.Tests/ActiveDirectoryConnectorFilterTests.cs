using SATAxis.Infrastructure.Services;
using SATAxis.Domain.Entities;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Tests;

public sealed class ActiveDirectoryConnectorFilterTests
{
    [Theory]
    [InlineData("{}", "DC=anterior", "DC=anterior")]
    [InlineData("{\"baseDn\":\"OU=Nueva,DC=empresa\"}", "DC=anterior", "OU=Nueva,DC=empresa")]
    [InlineData("{\"searchBaseDn\":\"OU=Nueva,DC=empresa\"}", "DC=anterior", "OU=Nueva,DC=empresa")]
    [InlineData("{\"baseDn\":\"\"}", "DC=anterior", "")]
    public void ConnectorDnOverridesLegacyConnectionParametersWithoutBroadeningAnEmptyScope(string json, string legacyDn, string expectedDn)
    {
        var connector = new Connector { OperationalConfigurationJson = json };
        typeof(Connector).GetProperty(nameof(Connector.TechnicalConnection))!.SetValue(connector,
            new TechnicalConnection { Type = TechnicalConnectionTypes.ActiveDirectoryLdap });
        var configuration = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["baseDn"] = legacyDn, ["searchBaseDn"] = "DC=otro", ["userFilter"] = "(objectClass=*)"
        };
        ConnectorLdapSearchConfiguration.Apply(connector, configuration);
        Assert.Equal(expectedDn, configuration["baseDn"]);
        Assert.False(configuration.ContainsKey("searchBaseDn"));
        Assert.Equal("(&(objectCategory=person)(objectClass=user))", configuration["userFilter"]);
    }

    [Fact]
    public void LegacyConnectionDnRemainsAvailableForExistingConnectors()
    {
        var connector = new Connector();
        typeof(Connector).GetProperty(nameof(Connector.TechnicalConnection))!.SetValue(connector,
            new TechnicalConnection { ConfigurationJson = "{\"baseDn\":\"DC=anterior\"}" });
        Assert.Equal("DC=anterior", ConnectorLdapSearchConfiguration.ResolveBaseDn(connector));
        var editable = TechnicalConnectionUpdateConfiguration.Project(TechnicalConnectionTypes.ActiveDirectoryLdap,
            "{\"host\":\"dc01\",\"baseDn\":\"DC=anterior\",\"userFilter\":\"(objectClass=*)\"}");
        Assert.True(editable.TryGetProperty("host", out _));
        Assert.False(editable.TryGetProperty("baseDn", out _));
        Assert.False(editable.TryGetProperty("userFilter", out _));
    }

    [Fact]
    public void LdapDefaultsDoNotAlterSqlConfiguration()
    {
        var connector = new Connector();
        typeof(Connector).GetProperty(nameof(Connector.TechnicalConnection))!.SetValue(connector,
            new TechnicalConnection { Type = TechnicalConnectionTypes.SqlServer });
        var configuration = new Dictionary<string, string> { ["sqlServer"] = "sql01" };
        ConnectorLdapSearchConfiguration.Apply(connector, configuration);
        Assert.Single(configuration);
        Assert.Equal("sql01", configuration["sqlServer"]);
    }
    [Fact]
    public void ConfiguredUserFilterCannotReplaceTheFixedUserFilter()
    {
        var configuration = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["userFilter"] = "(&(objectCategory=person)(sAMAccountName=usuario.prueba))"
        };

        var filter = ConnectorCaptureService.ResolveActiveDirectoryUserFilter(configuration);

        Assert.Equal("(&(objectCategory=person)(objectClass=user))", filter);
    }

    [Fact]
    public void LegacyCaptureFiltersCannotReplaceTheFixedUserFilter()
    {
        var configuration = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["captureFilter"] = "(sAMAccountName=captura.especifica)",
            ["userCaptureFilter"] = "(sAMAccountName=captura.compatible)",
            ["userFilter"] = "(sAMAccountName=filtro.visible)"
        };

        var filter = ConnectorCaptureService.ResolveActiveDirectoryUserFilter(configuration);

        Assert.Equal("(&(objectCategory=person)(objectClass=user))", filter);
    }

    [Fact]
    public void EmptyConfiguredFiltersUseSafeUserDefault()
    {
        var configuration = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["captureFilter"] = " ",
            ["userFilter"] = ""
        };

        var filter = ConnectorCaptureService.ResolveActiveDirectoryUserFilter(configuration);

        Assert.Equal("(&(objectCategory=person)(objectClass=user))", filter);
    }

    [Fact]
    public void ScopedFilterIntersectsBaseFilterWithExactBinarySid()
    {
        var filter = ConnectorCaptureService.ComposeActiveDirectoryTargetFilter(
            "(&(objectCategory=person)(objectClass=user))", ["S-1-5-32-544"]);

        Assert.Equal(
            "(&(&(objectCategory=person)(objectClass=user))(|(objectSid=\\01\\02\\00\\00\\00\\00\\00\\05\\20\\00\\00\\00\\20\\02\\00\\00)))",
            filter);
    }

    [Fact]
    public void UnresolvedNameIsEscapedBeforeExactSearch()
    {
        Assert.Equal("usuario\\2a\\28test\\29\\5c\\00",
            ConnectorCaptureService.EscapeLdapFilterValue("usuario*(test)\\\0"));
    }

    [Fact]
    public void InvalidStableIdentityCannotBroadenLdapSearch()
    {
        Assert.Throws<InvalidOperationException>(() =>
            ConnectorCaptureService.BuildActiveDirectoryStableFilter("S-1-5-21-invalid", "SID"));
    }

    [Fact]
    public void GuidFilterUsesActiveDirectoryBinaryByteOrder()
    {
        var filter = ConnectorCaptureService.BuildActiveDirectoryStableFilter(
            "00112233-4455-6677-8899-aabbccddeeff", "GUID");

        Assert.Equal("(objectGUID=\\33\\22\\11\\00\\55\\44\\77\\66\\88\\99\\AA\\BB\\CC\\DD\\EE\\FF)", filter);
    }

    [Fact]
    public void UnlinkedTargetNeedsThePersonsEmployeeNumberBeforeBindingSid()
    {
        var person = new Person { Id = 12, EmployeeNumber = "EMP-12" };
        var account = new Account { PersonId = 12, Username = "jacosta" };

        Assert.True(ConnectorCaptureService.IsVerifiedUnlinkedTarget(account, person, "EMP-12"));
        Assert.False(ConnectorCaptureService.IsVerifiedUnlinkedTarget(account, person, "EMP-99"));
        Assert.False(ConnectorCaptureService.IsVerifiedUnlinkedTarget(account, person, ""));
        Assert.False(ConnectorCaptureService.IsVerifiedUnlinkedTarget(account,
            new Person { Id = 99, EmployeeNumber = "EMP-12" }, "EMP-12"));
    }
}
