using System.ComponentModel.DataAnnotations;
using System.Reflection;
using System.Text.Json;
using SATAxis.Application.Agile;
using SATAxis.Application.Operations;
using SATAxis.Application.TechnicalAccess;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class RecordRequestValidationMetadataTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Theory]
    [InlineData(typeof(SaveAgileStructureRequest))]
    [InlineData(typeof(SaveAgileRoleModelRequest))]
    [InlineData(typeof(SaveTechnicalRoleModelRequest))]
    [InlineData(typeof(SaveTechnicalPermissionModelRequest))]
    [InlineData(typeof(SaveBusinessApplicationRequest))]
    [InlineData(typeof(SaveTechnicalRoleRequest))]
    [InlineData(typeof(SaveTechnicalPermissionRequest))]
    public void PositionalStatusValidationBelongsToConstructorParameter(Type requestType)
    {
        var parameter = Assert.Single(requestType.GetConstructors()
            .SelectMany(constructor => constructor.GetParameters())
            .Where(candidate => candidate.Name == "Status"));
        var validation = Assert.Single(parameter.GetCustomAttributes<RegularExpressionAttribute>());
        Assert.True(validation.IsValid("Active"));
        Assert.False(validation.IsValid("Estado desconocido"));

        var property = requestType.GetProperty("Status")
            ?? throw new InvalidOperationException($"{requestType.Name} no expone Status.");
        Assert.Empty(property.GetCustomAttributes<ValidationAttribute>());
    }

    [Fact]
    public void ApplicationConnectorRequestOnlyExposesTheConnectorIdentifier()
    {
        var connectorId = Guid.NewGuid();
        var json = JsonSerializer.Serialize(new SaveBusinessApplicationConnectorRequest(connectorId), Json);
        using var document = JsonDocument.Parse(json);
        var properties = document.RootElement.EnumerateObject().ToArray();
        Assert.Equal(new[] { "connectorId", "operationReason" }, properties.Select(property => property.Name));
        Assert.Equal(connectorId, properties[0].Value.GetGuid());
        Assert.Equal(JsonValueKind.Null, properties[1].Value.ValueKind);
        Assert.Equal(connectorId, JsonSerializer.Deserialize<SaveBusinessApplicationConnectorRequest>(json, Json)!.ConnectorId);
    }

    [Theory]
    [InlineData("status")]
    [InlineData("isPrimaryConnector")]
    [InlineData("accessSource")]
    [InlineData("notes")]
    public void ApplicationConnectorRequestRejectsRetiredFields(string field)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["connectorId"] = Guid.NewGuid(),
            [field] = "Valor retirado"
        });

        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<SaveBusinessApplicationConnectorRequest>(json, Json));
    }
}
