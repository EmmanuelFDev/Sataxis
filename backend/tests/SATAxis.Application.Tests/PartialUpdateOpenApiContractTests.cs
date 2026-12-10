using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.OpenApi.Models;
using SATAxis.Api.Controllers;
using SATAxis.Api.OpenApi;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace SATAxis.Application.Tests;

public sealed class PartialUpdateOpenApiContractTests
{
    private static MethodInfo[] PatchMethods() => typeof(CompaniesController).Assembly.GetTypes()
        .Where(type => typeof(ControllerBase).IsAssignableFrom(type))
        .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
        .Where(method => method.IsDefined(typeof(HttpPatchAttribute))).ToArray();

    [Fact]
    public void EveryPatchBodyDeclaresTheConcretePutContract()
    {
        var methods = PatchMethods();
        Assert.NotEmpty(methods);
        foreach (var method in methods)
        {
            var body = Assert.Single(method.GetParameters().Where(parameter => parameter.IsDefined(typeof(FromBodyAttribute))));
            var metadata = method.GetCustomAttribute<PartialUpdateBodyAttribute>();
            if (body.ParameterType == typeof(JsonElement))
            {
                Assert.NotNull(metadata);
                Assert.True(typeof(PutRequest).IsAssignableFrom(metadata.PutType));
            }
            else
            {
                Assert.True(body.ParameterType.IsGenericType, method.Name);
                Assert.Equal(typeof(PatchRequest<>), body.ParameterType.GetGenericTypeDefinition());
                Assert.Null(metadata);
            }
        }
    }

    [Fact]
    public void JsonElementEndpointsGenerateTheSharedPatchSchemaAndKeepTheirMediaTypes()
    {
        var methods = PatchMethods().Where(method => method.GetCustomAttribute<PartialUpdateBodyAttribute>() is not null).ToArray();
        Assert.NotEmpty(methods);
        var settings = new SchemaGeneratorOptions { SchemaIdSelector = PartialUpdateOpenApiSchemaFilter.SchemaId };
        settings.SchemaFilters.Add(new PartialUpdateOpenApiSchemaFilter());
        var generator = new SchemaGenerator(settings, new JsonSerializerDataContractResolver(new(JsonSerializerDefaults.Web)));
        foreach (var method in methods)
        {
            var repository = new SchemaRepository();
            var operation = new OpenApiOperation
            {
                RequestBody = new OpenApiRequestBody
                {
                    Description = "Descripción conservada",
                    Content = new Dictionary<string, OpenApiMediaType>
                    {
                        ["application/json"] = new(), ["application/*+json"] = new()
                    }
                }
            };
            new PartialUpdateOpenApiOperationFilter().Apply(operation,
                new OperationFilterContext(new ApiDescription { HttpMethod = "PATCH" }, generator, repository, method));
            Assert.True(operation.RequestBody.Required);
            Assert.Equal("Descripción conservada", operation.RequestBody.Description);
            Assert.Equal(new[] { "application/*+json", "application/json" }, operation.RequestBody.Content.Keys.Order());
            foreach (var content in operation.RequestBody.Content.Values)
            {
                var contract = method.GetCustomAttribute<PartialUpdateBodyAttribute>()!;
                Assert.Equal(PartialUpdateOpenApiSchemaFilter.SchemaId(typeof(PatchRequest<>).MakeGenericType(contract.PutType)), content.Schema.Reference.Id);
                var schema = repository.Schemas[content.Schema.Reference.Id];
                Assert.Equal(new[] { "changes", "rowVersion" }, schema.Required.Order());
                Assert.False(schema.AdditionalPropertiesAllowed);
                Assert.Equal(4000, schema.Properties["operationReason"].MaxLength);
                var changes = schema.Properties["changes"];
                Assert.Empty(changes.Required);
                Assert.Equal(1, changes.MinProperties);
                Assert.False(changes.AdditionalPropertiesAllowed);
                Assert.DoesNotContain("rowVersion", changes.Properties.Keys);
                Assert.DoesNotContain("operationReason", changes.Properties.Keys);
                Assert.DoesNotContain("requestedProperties", changes.Properties.Keys);
                if (contract.PutType == typeof(PutConnectorRequest))
                    Assert.DoesNotContain("nativeOperationsReason", changes.Properties["configuration"].Properties.Keys);
            }
        }
    }
}
