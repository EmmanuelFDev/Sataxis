using System.Reflection;
using Microsoft.OpenApi.Models;
using SATAxis.Application.Common;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace SATAxis.Api.OpenApi;

/// <summary>Reutiliza el esquema PATCH tipado sin cambiar el transporte de los servicios.</summary>
public sealed class PartialUpdateOpenApiOperationFilter : IOperationFilter
{
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        var contract = context.MethodInfo.GetCustomAttribute<PartialUpdateBodyAttribute>();
        if (contract is null) return;
        var schema = context.SchemaGenerator.GenerateSchema(typeof(PatchRequest<>).MakeGenericType(contract.PutType), context.SchemaRepository);
        operation.RequestBody ??= new OpenApiRequestBody();
        operation.RequestBody.Required = true;
        if (operation.RequestBody.Content.Count == 0)
            operation.RequestBody.Content.Add("application/json", new OpenApiMediaType());
        foreach (var content in operation.RequestBody.Content.Values) content.Schema = schema;
    }
}
