using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Application.Tests;

public sealed class CatalogUpdateContractTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Theory]
    [InlineData(typeof(PutCompanyRequest), typeof(Company))]
    [InlineData(typeof(PutCostCenterRequest), typeof(CostCenter))]
    [InlineData(typeof(PutOrganizationUnitTypeRequest), typeof(OrganizationUnitType))]
    [InlineData(typeof(PutBusinessProcessRequest), typeof(BusinessProcess))]
    [InlineData(typeof(PutBusinessApplicationRequest), typeof(BusinessApplication))]
    [InlineData(typeof(PutTechnicalPlatformRequest), typeof(TechnicalPlatform))]
    public void ContractLengthsDoNotExceedSqlModel(Type request, Type entity)
    {
        // Inspección del modelo, no evidencia de restricciones SQL; éstas se prueban en CatalogPartialUpdateSqlTests.
        using var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>().UseSqlServer("Server=localhost;Database=ModeloNoConectado;Integrated Security=true").Options);
        foreach (var property in request.GetProperties().Where(x => x.PropertyType == typeof(string)))
        {
            if (property.Name == nameof(PutRequest.OperationReason))
            {
                // Metadata del comando: no es una columna de la entidad.
                Assert.Null(db.Model.FindEntityType(entity)!.FindProperty(property.Name));
                Assert.Equal(4000, property.GetCustomAttribute<MaxLengthAttribute>()?.Length);
                continue;
            }
            if (property.GetCustomAttribute<RegularExpressionAttribute>() is not null) continue; // Estado: dos valores de longitud acotada.
            var length = property.GetCustomAttribute<MaxLengthAttribute>()?.Length;
            var sqlLength = db.Model.FindEntityType(entity)!.FindProperty(property.Name)!.GetMaxLength();
            if (sqlLength.HasValue) Assert.True(length.HasValue && length <= sqlLength, $"{request.Name}.{property.Name}: máximo DTO {length}, máximo SQL {sqlLength}.");
        }
    }

    [Theory]
    [InlineData(typeof(PutCostCenterRequest))]
    [InlineData(typeof(PutOrganizationUnitTypeRequest))]
    [InlineData(typeof(PutBusinessProcessRequest))]
    public void EveryPutMemberIsRequiredAndUnknownPropertiesAreRejected(Type type)
    {
        var body = Body(type);
        var value = body.Deserialize(type, Json)!;
        Validator.ValidateObject(value, new ValidationContext(value), true);
        foreach (var field in body.Select(x => x.Key).ToArray())
        {
            var incomplete = (JsonObject)body.DeepClone();
            incomplete.Remove(field);
            Assert.Throws<JsonException>(() => incomplete.Deserialize(type, Json));
        }
        body["isDeleted"] = true;
        Assert.Throws<JsonException>(() => body.Deserialize(type, Json));
    }

    [Theory]
    [InlineData(typeof(PutCostCenterRequest))]
    [InlineData(typeof(PutOrganizationUnitTypeRequest))]
    [InlineData(typeof(PutBusinessProcessRequest))]
    public void PatchOnlyAcceptsEditableMembersAndRejectsEmptyChanges(Type type)
    {
        var patchType = typeof(PatchRequest<>).MakeGenericType(type);
        foreach (var field in new[] { "id", "publicId", "isDeleted", "rowVersion", "createdBy", "persons", "organizationUnits", "businessApplications", "tribes" })
            Assert.Throws<JsonException>(() => JsonSerializer.Deserialize(JsonSerializer.Serialize(new
            { rowVersion = new byte[8], changes = new Dictionary<string, object?> { [field] = null } }), patchType, Json));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize("{\"rowVersion\":\"AAAAAAAAAAA=\",\"changes\":{}}", patchType, Json));
    }

    [Fact] public void CostCenterPatchPreservesOmittedFields() => VerifyMerge(new PutCostCenterRequest
        { Code = "CC", Name = "Original", CompanyId = Guid.NewGuid(), Status = "Active", RowVersion = new byte[8] });
    [Fact] public void UnitTypePatchPreservesOmittedFields() => VerifyMerge(new PutOrganizationUnitTypeRequest
        { Code = "UT", Name = "Original", CompanyId = Guid.NewGuid(), Description = "Conservar", Status = "Active", RowVersion = new byte[8] });
    [Fact] public void BusinessProcessPatchPreservesOmittedFields() => VerifyMerge(new PutBusinessProcessRequest
        { Code = "BP", Name = "Original", CompanyId = Guid.NewGuid(), Description = "Conservar", Status = "Active", RowVersion = new byte[8] });

    private static void VerifyMerge<T>(T current) where T : PutRequest
    {
        var patch = JsonSerializer.Deserialize<PatchRequest<T>>("{\"rowVersion\":\"AAAAAAAAAAA=\",\"changes\":{\"companyId\":null}}", Json)!;
        var actual = JsonSerializer.SerializeToNode(PartialUpdateContract<T>.Apply(current, patch, Json), Json)!.AsObject();
        var expected = JsonSerializer.SerializeToNode(current, Json)!.AsObject();
        expected["companyId"] = null;
        Assert.True(JsonNode.DeepEquals(expected, actual));
        foreach (var changes in new[] { "{\"name\":null}", "{\"name\":\" \"}", "{\"status\":\"Unknown\"}" })
        {
            var invalid = JsonSerializer.Deserialize<PatchRequest<T>>("{\"rowVersion\":\"AAAAAAAAAAA=\",\"changes\":" + changes + "}", Json)!;
            Assert.Throws<ValidationException>(() => PartialUpdateContract<T>.Apply(current, invalid, Json));
        }
    }

    private static JsonObject Body(Type type)
    {
        var body = new JsonObject { ["rowVersion"] = "AAAAAAAAAAA=", ["companyId"] = null, ["code"] = "CAT", ["name"] = "Catálogo", ["status"] = "Active" };
        if (type == typeof(PutCostCenterRequest)) body["personIds"] = new JsonArray();
        else body["description"] = "";
        return body;
    }
}
