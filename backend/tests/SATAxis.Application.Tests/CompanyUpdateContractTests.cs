using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.OpenApi.Models;
using SATAxis.Api.Controllers;
using SATAxis.Api.OpenApi;
using SATAxis.Application.Common;
using SATAxis.Application.Agile;
using SATAxis.Application.Operations;
using Swashbuckle.AspNetCore.SwaggerGen;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class CompanyUpdateContractTests
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);
    private const string Complete = """
        {"rowVersion":"AQIDBAUGBwg=","code":"NOVA","name":"Nova","legalName":"","taxId":null,"description":""}
        """;

    [Theory]
    [InlineData("rowVersion")]
    [InlineData("code")]
    [InlineData("name")]
    [InlineData("legalName")]
    [InlineData("taxId")]
    [InlineData("description")]
    public void PutRequiresEveryEditableMemberIncludingNullableValues(string field)
    {
        var fields = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(Complete)!;
        fields.Remove(field);
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<PutCompanyRequest>(JsonSerializer.Serialize(fields), Options));
    }

    [Theory]
    [InlineData("id")]
    [InlineData("publicId")]
    [InlineData("isDeleted")]
    [InlineData("createdAt")]
    [InlineData("persons")]
    public void PutRejectsPropertiesOutsideItsExplicitContract(string field)
    {
        var fields = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(Complete)!;
        fields.Add(field, JsonSerializer.SerializeToElement("unexpected"));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<PutCompanyRequest>(JsonSerializer.Serialize(fields), Options));
    }

    [Fact]
    public void OnlyExplicitControllerEnablesPatchAndOldEntityUpdateIsNotAnAction()
    {
        Assert.Null(typeof(CrudController<>).GetMethod("Patch"));
        Assert.Null(typeof(PublicDtoCrudController<,,>).GetMethod("Patch"));
        Assert.NotNull(typeof(CompaniesController).GetMethod("Update")!.GetCustomAttribute<NonActionAttribute>());
        Assert.NotNull(typeof(CompaniesController).GetMethod("UpdateViaPost")!.GetCustomAttribute<NonActionAttribute>());
        Assert.Equal(typeof(PutCompanyRequest), typeof(CompaniesController).GetMethod("Replace")!.GetParameters()[1].ParameterType);
        Assert.Equal(typeof(PutCompanyRequest), typeof(CompaniesController).GetMethod("ReplaceViaPost")!.GetParameters()[1].ParameterType);
        Assert.Equal(typeof(PatchRequest<PutCompanyRequest>), typeof(CompaniesController).GetMethod("Patch")!.GetParameters()[1].ParameterType);
    }

    [Fact]
    public void OpenApiDescribesPartialWritableFieldsAndRequiredEnvelope()
    {
        var generator = new SchemaGenerator(new SchemaGeneratorOptions(), new JsonSerializerDataContractResolver(Options));
        var repository = new SchemaRepository();
        var schema = new OpenApiSchema();
        new PartialUpdateOpenApiSchemaFilter().Apply(schema,
            new SchemaFilterContext(typeof(PatchRequest<PutCompanyRequest>), generator, repository));

        Assert.Equal(new[] { "changes", "rowVersion" }, schema.Required.OrderBy(value => value));
        Assert.False(schema.AdditionalPropertiesAllowed);
        var changes = schema.Properties["changes"];
        Assert.Equal(new[] { "code", "description", "legalName", "name", "taxId" }, changes.Properties.Keys.OrderBy(value => value));
        Assert.Equal(4000, schema.Properties["operationReason"].MaxLength);
        Assert.DoesNotContain("operationReason", changes.Properties.Keys);
        Assert.Empty(changes.Required);
        Assert.Equal(1, changes.MinProperties);
        Assert.False(changes.AdditionalPropertiesAllowed);
        Assert.DoesNotContain("requestedProperties", schema.Properties.Keys);
    }

    [Fact]
    public void GeneratedPatchSchemaHasAValidComponentIdAndUsesTheSamePutContract()
    {
        var settings = new SchemaGeneratorOptions { SchemaIdSelector = PartialUpdateOpenApiSchemaFilter.SchemaId };
        settings.SchemaFilters.Add(new PartialUpdateOpenApiSchemaFilter());
        var generator = new SchemaGenerator(settings, new JsonSerializerDataContractResolver(Options));
        var repository = new SchemaRepository();
        var reference = generator.GenerateSchema(typeof(PatchRequest<PutCompanyRequest>), repository);

        Assert.NotNull(reference.Reference);
        Assert.Matches("^[A-Za-z0-9._-]+$", reference.Reference.Id);
        var schema = repository.Schemas[reference.Reference.Id];
        Assert.Equal(new[] { "changes", "rowVersion" }, schema.Required.OrderBy(value => value));
        Assert.DoesNotContain("operationReason", schema.Properties["changes"].Properties.Keys);
        Assert.DoesNotContain("rowVersion", schema.Properties["changes"].Properties.Keys);
        Assert.Equal(typeof(PutCompanyRequest).FullName, PartialUpdateOpenApiSchemaFilter.SchemaId(typeof(PutCompanyRequest)));
    }

    [Fact]
    public void PatchSchemaAcceptsNullCollectionsAtEveryDepthWithoutChangingPutSchema()
    {
        var generator = new SchemaGenerator(new SchemaGeneratorOptions(), new JsonSerializerDataContractResolver(Options));
        var repository = new SchemaRepository();
        var put = generator.GenerateSchema(typeof(PutAgileTribeRequest), repository);
        var putSchema = repository.Schemas[put.Reference.Id];
        var originalNullable = putSchema.Properties["businessProcessIds"].Nullable;
        var patch = new OpenApiSchema();
        new PartialUpdateOpenApiSchemaFilter().Apply(patch,
            new SchemaFilterContext(typeof(PatchRequest<PutAgileTribeRequest>), generator, repository));
        Assert.True(patch.Properties["changes"].Properties["businessProcessIds"].Nullable);
        Assert.Equal(originalNullable, putSchema.Properties["businessProcessIds"].Nullable);

        var unitPatch = new OpenApiSchema();
        new PartialUpdateOpenApiSchemaFilter().Apply(unitPatch,
            new SchemaFilterContext(typeof(PatchRequest<PutOrganizationUnitRequest>), generator, repository));
        var positions = unitPatch.Properties["changes"].Properties["positions"];
        Assert.True(positions.Nullable);
        Assert.True(positions.Items.Properties["laborRoleIds"].Nullable);
    }
}
