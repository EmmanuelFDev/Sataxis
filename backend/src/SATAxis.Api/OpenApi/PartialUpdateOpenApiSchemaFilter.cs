using Microsoft.OpenApi.Models;
using SATAxis.Application.Common;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace SATAxis.Api.OpenApi;

public sealed class PartialUpdateOpenApiSchemaFilter : ISchemaFilter
{
    public static string SchemaId(Type type)
    {
        // FullName de un genérico incluye comas, corchetes y datos del ensamblado;
        // esos caracteres no son válidos en una clave de components/schemas.
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(PatchRequest<>))
            return $"{type.GetGenericArguments()[0].FullName?.Replace('+', '.')}.Patch";
        return type.FullName?.Replace('+', '.') ?? type.Name;
    }

    public void Apply(OpenApiSchema schema, SchemaFilterContext context)
    {
        if (!context.Type.IsGenericType || context.Type.GetGenericTypeDefinition() != typeof(PatchRequest<>)) return;

        var putType = context.Type.GetGenericArguments()[0];
        var generated = context.SchemaGenerator.GenerateSchema(putType, context.SchemaRepository);
        var putSchema = generated.Reference is null ? generated : context.SchemaRepository.Schemas[generated.Reference.Id];
        var metadataNames = putType.GetProperties()
            .Where(property => Attribute.IsDefined(property, typeof(UpdateRequestMetadataAttribute)))
            .Select(property => System.Text.Json.JsonNamingPolicy.CamelCase.ConvertName(property.Name)).ToHashSet();
        schema.Properties.Clear();
        schema.Type = "object";
        schema.ReadOnly = false;
        schema.AdditionalPropertiesAllowed = false;
        schema.Required = new HashSet<string> { "rowVersion", "changes" };
        schema.Properties["rowVersion"] = new OpenApiSchema
        {
            Type = "string", Format = "byte", Description = "Versión original leída del recurso (8 bytes en base64)."
        };
        schema.Properties["operationReason"] = new OpenApiSchema
        {
            Type = "string", Nullable = true, MaxLength = 4000,
            Description = "Motivo opcional del comando; la regla vigente puede exigirlo."
        };
        foreach (var name in metadataNames)
            if (putSchema.Properties.TryGetValue(name, out var metadata)) schema.Properties[name] = metadata;
        schema.Properties["changes"] = new OpenApiSchema
        {
            Type = "object", MinProperties = 1, AdditionalPropertiesAllowed = false,
            Description = "Sólo campos solicitados. Los omitidos se conservan; en colecciones, null y [] solicitan vaciarlas. Las colecciones se reemplazan completas.",
            Properties = putSchema.Properties.Where(property => property.Key != "rowVersion" && property.Key != "operationReason"
                    && !metadataNames.Contains(property.Key) && !property.Value.ReadOnly)
                .ToDictionary(property => property.Key, property => PatchProperty(property.Value, context.SchemaRepository, true, new HashSet<string>())),
            Required = new HashSet<string>()
        };
    }

    private static OpenApiSchema PatchProperty(OpenApiSchema source, SchemaRepository repository, bool partialObject, HashSet<string> path)
    {
        var reference = source.Reference?.Id;
        if (reference is not null)
        {
            if (!path.Add(reference) || !repository.Schemas.TryGetValue(reference, out var target)) return source;
            try
            {
                var resolved = PatchProperty(target, repository, partialObject, path);
                if (source.Nullable && !resolved.Nullable) resolved = new OpenApiSchema(resolved) { Nullable = true };
                return resolved;
            }
            finally { path.Remove(reference); }
        }

        var projected = new OpenApiSchema(source);
        if (source.Type == "array")
        {
            projected.Nullable = true;
            if (source.Items is not null) projected.Items = PatchProperty(source.Items, repository, false, path);
        }
        else if (source.Properties.Count > 0)
        {
            projected.Properties = source.Properties.ToDictionary(property => property.Key,
                property => PatchProperty(property.Value, repository, partialObject, path));
            if (partialObject) projected.Required = new HashSet<string>();
        }
        if (source.AdditionalProperties is not null)
            projected.AdditionalProperties = PatchProperty(source.AdditionalProperties, repository, partialObject, path);
        return projected;
    }
}
