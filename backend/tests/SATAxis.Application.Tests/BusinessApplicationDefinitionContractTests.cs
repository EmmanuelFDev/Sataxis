using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Tests;

public sealed class BusinessApplicationDefinitionContractTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Fact]
    public void EditRequiresEveryBusinessFieldAndRejectsUnknownMembers()
    {
        var request = new PutBusinessApplicationDefinitionRequest {
            Code = "APP", Name = "Aplicación", Description = "", Criticality = "Medium", Status = "Active",
            CertificationFrequency = "OnDemand", FunctionalOwnerPersonId = null, TechnicalOwnerPersonId = null,
            BusinessProcessIds = [], RowVersion = new byte[8], ConnectorIds = null,
            Permissions = [], Roles = [], OperationReason = null, OriginalConnectorIds = null
        };
        var body = JsonSerializer.SerializeToNode(request, Json)!.AsObject();
        var accepted = body.Deserialize<PutBusinessApplicationDefinitionRequest>(Json)!;
        Validator.ValidateObject(accepted, new ValidationContext(accepted), true);
        var withoutOperationReason = body.DeepClone().AsObject();
        withoutOperationReason.Remove("operationReason");
        Assert.NotNull(withoutOperationReason.Deserialize<PutBusinessApplicationDefinitionRequest>(Json));
        foreach (var field in body.Select(property => property.Key).Where(name => name != "operationReason").ToArray())
        {
            var incomplete = body.DeepClone().AsObject(); incomplete.Remove(field);
            Assert.Throws<JsonException>(() => incomplete.Deserialize<PutBusinessApplicationDefinitionRequest>(Json));
        }
        body["isDeleted"] = true;
        Assert.Throws<JsonException>(() => body.Deserialize<PutBusinessApplicationDefinitionRequest>(Json));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(7)]
    [InlineData(9)]
    public void EditRejectsVersionsOutsideTheSqlRowVersionLength(int length)
    {
        var request = new PutBusinessApplicationDefinitionRequest {
            Code = "APP", Name = "Aplicación", Description = "", Criticality = "Medium", Status = "Active",
            CertificationFrequency = "OnDemand", BusinessProcessIds = [], RowVersion = new byte[length]
        };
        Assert.Throws<ValidationException>(() => Validator.ValidateObject(request, new ValidationContext(request), true));
    }
}
