using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace SATAxis.Api.OpenApi;

public sealed class PublicIdentifierOpenApiSchemaFilter : ISchemaFilter
{
    public void Apply(
        OpenApiSchema schema,
        SchemaFilterContext context
    )
    {
        var internalIdentifierProperties = schema.Properties
            .Where(property => IsIdentifierName(property.Key) && IsInteger(property.Value))
            .Select(property => property.Key)
            .ToArray();

        foreach (var propertyName in internalIdentifierProperties)
        {
            schema.Properties.Remove(propertyName);
            schema.Required.Remove(propertyName);
        }

        var canonicalIdPropertyName = schema.Properties.Keys.FirstOrDefault(propertyName =>
            string.Equals(propertyName, "id", StringComparison.OrdinalIgnoreCase));
        var legacyPublicIdProperties = schema.Properties.Keys
            .Where(propertyName => string.Equals(propertyName, "publicId", StringComparison.OrdinalIgnoreCase))
            .ToArray();

        foreach (var propertyName in legacyPublicIdProperties)
        {
            var propertySchema = schema.Properties[propertyName];
            var wasRequired = schema.Required.Remove(propertyName);
            schema.Properties.Remove(propertyName);

            if (canonicalIdPropertyName is null)
            {
                canonicalIdPropertyName = "id";
                schema.Properties[canonicalIdPropertyName] = propertySchema;
            }

            if (wasRequired)
            {
                schema.Required.Add(canonicalIdPropertyName);
            }
        }
    }

    private static bool IsIdentifierName(
        string propertyName
    )
    {
        return string.Equals(propertyName, "id", StringComparison.Ordinal)
               || propertyName.EndsWith("Id", StringComparison.Ordinal)
               || propertyName.EndsWith("Ids", StringComparison.Ordinal);
    }

    private static bool IsInteger(
        OpenApiSchema schema
    )
    {
        return string.Equals(schema.Type, "integer", StringComparison.Ordinal)
               || string.Equals(schema.Items?.Type, "integer", StringComparison.Ordinal);
    }
}
