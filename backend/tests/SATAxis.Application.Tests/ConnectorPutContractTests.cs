using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Tests;

public sealed class ConnectorPutContractTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Fact]
    public void EntityContractsOnlyShareRequestAndTechnicalMetadata()
    {
        Assert.Equal(typeof(PutRequest), typeof(PutConnectorRequest).BaseType);
        Assert.Equal(typeof(PutRequest), typeof(PutTechnicalConnectionRequest).BaseType);
        Assert.Null(typeof(PutConnectorRequest).GetProperty("Type"));
        Assert.Null(typeof(PutTechnicalConnectionRequest).GetProperty("TechnicalConnectionId"));
        Assert.Null(typeof(PutTechnicalConnectionRequest).GetProperty("Password"));
        Assert.All(typeof(PutRequest).GetProperties(), property => Assert.Contains(property.Name, new[] { "RowVersion", "RequestedProperties", "OperationReason" }));
    }

    [Theory]
    [InlineData(typeof(PutConnectorRequest))]
    [InlineData(typeof(PutTechnicalConnectionRequest))]
    public void EntityStatusContractsOnlyAcceptActiveAndInactive(Type type)
    {
        var attribute = type.GetProperty("Status")!.GetCustomAttributes(typeof(RegularExpressionAttribute), false)
            .Cast<RegularExpressionAttribute>()
            .Single();

        Assert.True(attribute.IsValid("Active"));
        Assert.True(attribute.IsValid("Inactive"));
        Assert.False(attribute.IsValid("Draft"));
        Assert.False(attribute.IsValid("Archived"));
        Assert.False(attribute.IsValid("Activo"));
        Assert.False(attribute.IsValid("Inactivo"));
    }

    [Theory]
    [InlineData("ActiveDirectoryLdap", "{\"password\":\"ficticia\"}")]
    [InlineData("ActiveDirectoryLdap", "{\"host\":{\"token\":\"ficticio\"}}")]
    [InlineData("ActiveDirectoryLdap", "{\"sqlServer\":\"ajeno\"}")]
    [InlineData("ActiveDirectoryLdap", "{\"host\":\"a\",\"HOST\":\"b\"}")]
    [InlineData("ActiveDirectoryLdap", "{\"authenticationType\":\"Basic\",\"useSsl\":false}")]
    [InlineData("ActiveDirectoryLdap", "{\"ldapAuthentication\":\"Basic\",\"useSsl\":true}")]
    [InlineData("ActiveDirectoryLdap", "{\"ldapAuthentication\":\"Kerberos\",\"username\":\"prueba\"}")]
    [InlineData("SqlServer", "{\"baseDn\":\"ajeno\"}")]
    [InlineData("SqlServer", "{\"sqlEncrypt\":\"true\"}")]
    [InlineData("GenericRestApi", "{\"requestTimeoutSeconds\":0}")]
    [InlineData("GenericRestApi", "{\"restAuthentication\":\"Desconocida\"}")]
    [InlineData("Desconocido", "{}")]
    public void ConfigurationRejectsUnknownNestedForeignAndContradictoryValues(string type, string configuration)
    {
        using var document = JsonDocument.Parse(configuration);
        Assert.NotEmpty(TechnicalConnectionUpdateConfiguration.Validate(type, document.RootElement));
    }

    [Theory]
    [InlineData("ActiveDirectoryLdap", "{\"host\":\"example.invalid\",\"port\":\"636\",\"useSsl\":true,\"ldapAuthentication\":\"Basic\",\"username\":\"prueba\"}")]
    [InlineData("SqlServer", "{\"sqlServer\":\"example.invalid\",\"sqlIntegratedSecurity\":true,\"sqlEncrypt\":false}")]
    [InlineData("SapRoles", "{\"destination\":\"example.invalid\",\"systemNumber\":\"00\",\"client\":\"001\",\"language\":\"ES\"}")]
    [InlineData("AS400Adapter", "{\"host\":\"example.invalid\",\"port\":446,\"library\":\"TEST\"}")]
    [InlineData("GenericRestApi", "{\"endpoint\":\"https://example.invalid\",\"restAuthentication\":\"Bearer\",\"requestTimeoutSeconds\":30}")]
    public void EachConnectionTechnologyAcceptsItsOwnEditorConfiguration(string type, string configuration)
    {
        using var document = JsonDocument.Parse(configuration);
        Assert.Empty(TechnicalConnectionUpdateConfiguration.Validate(type, document.RootElement));
    }

    [Fact]
    public void CredentialCommandRejectsNullEmptyUnknownAndMaskedValues()
    {
        foreach (var value in new[] { "", "[CONFIGURED]", "[REDACTED]", "********", null })
        {
            var request = new ReplaceTechnicalConnectionCredentialsRequest { RowVersion = new byte[8], Values = new() { ["password"] = value! } };
            Assert.Throws<ValidationException>(() => Validator.ValidateObject(request, new(request), true));
        }
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<ReplaceTechnicalConnectionCredentialsRequest>("{\"rowVersion\":\"AAAAAAAAAAE=\",\"values\":{\"password\":\"ficticia\"},\"isDeleted\":false}", Json));
    }
}
