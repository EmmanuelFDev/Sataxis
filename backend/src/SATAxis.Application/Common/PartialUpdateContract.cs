using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace SATAxis.Application.Common;

/// <summary>
/// Valida estructura y presencia contra el contrato JSON público, sin tocar entidades.
/// El caso de uso conserva la autoridad sobre permisos, concurrencia y efectos.
/// </summary>
public static class PartialUpdateContract<TPut> where TPut : PutRequest
{
    /// <summary>Expone sólo nombres públicos editables, sin crear DTOs ni leer valores de negocio.</summary>
    public static IReadOnlyList<string> EditablePropertyNames(JsonSerializerOptions options) =>
        WritableProperties(GetContract(options)).Select(property => property.Name).ToArray();

    public static PatchRequest<TPut> Read(JsonElement payload, JsonSerializerOptions options)
    {
        RequireObject(payload, "La solicitud PATCH debe ser un objeto JSON.");
        var comparer = options.PropertyNameCaseInsensitive ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var envelope = new HashSet<string>(comparer);
        byte[]? version = null;
        string? operationReason = null;
        JsonElement changes = default;
        foreach (var property in payload.EnumerateObject())
        {
            if (!envelope.Add(property.Name))
                throw new JsonException("La solicitud contiene propiedades duplicadas.");
            if (comparer.Equals(property.Name, "rowVersion"))
            {
                if (property.Value.ValueKind != JsonValueKind.String || !property.Value.TryGetBytesFromBase64(out version) || version.Length != 8)
                    throw new JsonException("Debe indicar una versión válida del recurso.");
            }
            else if (comparer.Equals(property.Name, "changes"))
                changes = property.Value;
            else if (comparer.Equals(property.Name, "operationReason"))
            {
                if (property.Value.ValueKind is not (JsonValueKind.String or JsonValueKind.Null))
                    throw new JsonException("El motivo debe ser un texto o un valor nulo.");
                operationReason = property.Value.GetString();
                if (operationReason?.Length > 4000)
                    throw new JsonException("El motivo no puede superar los 4000 caracteres.");
            }
            else
                throw new JsonException("La solicitud contiene una propiedad no admitida.");
        }
        if (version is null)
            throw new JsonException("Debe indicar la versión leída del recurso.");
        RequireObject(changes, "Debe indicar los campos a modificar en changes.");

        var contract = GetContract(options);
        var fields = WritableProperties(contract).ToDictionary(property => property.Name, comparer);
        var requested = new List<string>();
        var seen = new HashSet<string>(comparer);
        foreach (var property in changes.EnumerateObject())
        {
            if (!fields.TryGetValue(property.Name, out var field))
                throw new JsonException("El cambio contiene una propiedad no editable.");
            if (!seen.Add(field.Name))
                throw new JsonException("El cambio contiene propiedades duplicadas.");
            UpdateJsonMembers.RejectDuplicates(property.Value, comparer);
            requested.Add(field.Name);
        }
        if (requested.Count == 0)
            throw new JsonException("Debe indicar al menos un campo a modificar.");
        return new PatchRequest<TPut>(version, changes, requested.AsReadOnly(), operationReason);
    }

    public static TPut Apply(TPut current, PatchRequest<TPut> patch, JsonSerializerOptions options)
    {
        // Se construye otro DTO. Nunca se asigna mediante reflexión sobre entidades EF.
        var contract = GetContract(options);
        var comparer = options.PropertyNameCaseInsensitive ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var fields = WritableProperties(contract).ToDictionary(property => property.Name, comparer);
        var merged = JsonSerializer.SerializeToNode(current, options)!.AsObject();
        foreach (var property in patch.Changes.EnumerateObject())
        {
            var field = fields[property.Name];
            merged[field.Name] = MergeMember(merged[field.Name], property.Value, field.PropertyType, options);
        }
        merged[VersionProperty(contract).Name] = JsonSerializer.SerializeToNode(patch.RowVersion, options);
        merged[ReasonProperty(contract).Name] = JsonSerializer.SerializeToNode(patch.OperationReason, options);
        var result = merged.Deserialize<TPut>(options)
            ?? throw new JsonException("El estado resultante no es válido.");
        Validator.ValidateObject(result, new ValidationContext(result), validateAllProperties: true);
        result.RequestedProperties = patch.RequestedProperties;
        return result;
    }

    private static JsonNode? MergeMember(JsonNode? current, JsonElement change, Type type, JsonSerializerOptions options)
    {
        if (change.ValueKind == JsonValueKind.Null)
        {
            // Una colección presente en PATCH siempre reemplaza la selección.
            // null y [] solicitan la misma selección vacía; la omisión se conserva.
            if (current is JsonArray || JsonContract(type, options).Kind == JsonTypeInfoKind.Enumerable)
                return new JsonArray();
            return null;
        }
        if (change.ValueKind == JsonValueKind.Array)
        {
            // Una lista enviada se sustituye completa, nunca se fusiona por índice.
            return NormalizeCompleteReplacement(change, type, options);
        }
        if (change.ValueKind != JsonValueKind.Object)
            return JsonNode.Parse(change.GetRawText());

        var contract = JsonContract(type, options);
        var fields = contract.Kind == JsonTypeInfoKind.Object
            ? contract.Properties.Where(property => property.Get is not null && property.Set is not null && !property.IsExtensionData)
                .ToDictionary(property => property.Name, options.PropertyNameCaseInsensitive ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal)
            : null;
        var dictionaryValueType = contract.Kind == JsonTypeInfoKind.Dictionary ? DictionaryValueType(type) : null;
        var merged = current is JsonObject value ? value.DeepClone().AsObject() : new JsonObject();
        foreach (var property in change.EnumerateObject())
        {
            JsonPropertyInfo? field = null;
            if (fields is not null && !fields.TryGetValue(property.Name, out field))
                throw new JsonException("El cambio contiene una propiedad anidada no editable.");
            var name = field?.Name ?? property.Name;
            // Los escalares JSON conservan null; su esquema decide si significa retirar una clave.
            merged[name] = MergeMember(merged[name], property.Value, field?.PropertyType ?? dictionaryValueType ?? typeof(JsonElement), options);
        }
        return merged;
    }

    private static JsonNode? NormalizeCompleteReplacement(JsonElement value, Type type, JsonSerializerOptions options)
    {
        if (value.ValueKind == JsonValueKind.Null)
            return JsonContract(type, options).Kind == JsonTypeInfoKind.Enumerable ? new JsonArray() : null;
        if (value.ValueKind == JsonValueKind.Array)
        {
            var elementType = type.IsArray ? type.GetElementType()
                : type.GetInterfaces().Append(type).FirstOrDefault(candidate => candidate.IsGenericType
                    && candidate.GetGenericTypeDefinition() == typeof(IEnumerable<>))?.GetGenericArguments()[0];
            var items = new JsonArray();
            foreach (var item in value.EnumerateArray())
                items.Add(elementType is null ? JsonNode.Parse(item.GetRawText()) : NormalizeCompleteReplacement(item, elementType, options));
            return items;
        }
        else if (value.ValueKind == JsonValueKind.Object && JsonContract(type, options) is { Kind: JsonTypeInfoKind.Object } contract)
        {
            var members = value.EnumerateObject().ToDictionary(property => property.Name, property => property.Value,
                options.PropertyNameCaseInsensitive ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
            var fields = contract.Properties.Where(property => property.Get is not null && property.Set is not null && !property.IsExtensionData).ToArray();
            if (members.Keys.Any(name => !fields.Any(field => members.Comparer.Equals(field.Name, name))))
                throw new JsonException("Un elemento de la colección contiene una propiedad no editable.");
            var result = new JsonObject();
            foreach (var field in fields)
            {
                if (!members.TryGetValue(field.Name, out var member))
                {
                    // Una propiedad cuyo contrato omite nulos al serializar puede faltar en el objeto completo.
                    if (field.AttributeProvider?.GetCustomAttributes(typeof(JsonIgnoreAttribute), true)
                        .OfType<JsonIgnoreAttribute>().Any(attribute => attribute.Condition == JsonIgnoreCondition.WhenWritingNull) == true)
                        continue;
                    throw new JsonException("Cada elemento de una colección reemplazada debe indicar todos sus campos editables, incluidos los valores nulos.");
                }
                result[field.Name] = NormalizeCompleteReplacement(member, field.PropertyType, options);
            }
            return result;
        }
        else if (value.ValueKind == JsonValueKind.Object && DictionaryValueType(type) is { } valueType)
        {
            var result = new JsonObject();
            foreach (var property in value.EnumerateObject())
                result[property.Name] = NormalizeCompleteReplacement(property.Value, valueType, options);
            return result;
        }
        return JsonNode.Parse(value.GetRawText());
    }

    private static Type? DictionaryValueType(Type type) => type.GetInterfaces().Append(type)
        .FirstOrDefault(candidate => candidate.IsGenericType
            && (candidate.GetGenericTypeDefinition() == typeof(IDictionary<,>)
                || candidate.GetGenericTypeDefinition() == typeof(IReadOnlyDictionary<,>))
            && candidate.GetGenericArguments()[0] == typeof(string))?.GetGenericArguments()[1];

    private static JsonTypeInfo JsonContract(Type type, JsonSerializerOptions options) =>
        (options.TypeInfoResolver is null
            ? new JsonSerializerOptions(options) { TypeInfoResolver = new DefaultJsonTypeInfoResolver() }
            : options).GetTypeInfo(type);

    /// <summary>Compara DTOs normalizados, nunca entidades ni valores que deban auditarse como secretos.</summary>
    public static UpdateIntent Describe(TPut before, TPut after, JsonSerializerOptions options,
        IReadOnlyList<string>? requestedProperties = null)
    {
        var fields = WritableProperties(GetContract(options)).ToArray();
        var requested = requestedProperties ?? after.RequestedProperties ?? fields.Select(field => field.Name).ToArray();
        var comparison = new JsonSerializerOptions(options);
        comparison.Converters.Insert(0, new UtcInstantComparisonConverter());
        var changed = fields.Where(field => !JsonNode.DeepEquals(
                JsonSerializer.SerializeToNode(field.Get!(before), field.PropertyType, comparison),
                JsonSerializer.SerializeToNode(field.Get!(after), field.PropertyType, comparison)))
            .Select(field => field.Name).ToArray();
        return new UpdateIntent(requested.ToArray(), changed);
    }

    private static JsonTypeInfo GetContract(JsonSerializerOptions options)
    {
        var effective = options.TypeInfoResolver is null
            ? new JsonSerializerOptions(options) { TypeInfoResolver = new DefaultJsonTypeInfoResolver() }
            : options;
        var contract = effective.GetTypeInfo(typeof(TPut));
        if (contract.Kind != JsonTypeInfoKind.Object)
            throw new InvalidOperationException("El contrato de edición debe ser un objeto JSON.");
        return contract;
    }

    private static JsonPropertyInfo VersionProperty(JsonTypeInfo contract) => contract.Properties.Single(property =>
        property.AttributeProvider is System.Reflection.PropertyInfo member && member.Name == nameof(PutRequest.RowVersion));

    private static JsonPropertyInfo ReasonProperty(JsonTypeInfo contract) => contract.Properties.Single(property =>
        property.AttributeProvider is System.Reflection.PropertyInfo member && member.Name == nameof(PutRequest.OperationReason));

    private static IEnumerable<JsonPropertyInfo> WritableProperties(JsonTypeInfo contract)
    {
        var version = VersionProperty(contract);
        var reason = ReasonProperty(contract);
        return contract.Properties.Where(property => property != version && property != reason && property.Get is not null
            && property.Set is not null && !property.IsExtensionData
            && !(property.AttributeProvider is System.Reflection.PropertyInfo member
                && Attribute.IsDefined(member, typeof(UpdateRequestMetadataAttribute))));
    }

    private static void RequireObject(JsonElement value, string message)
    {
        if (value.ValueKind != JsonValueKind.Object) throw new JsonException(message);
    }

}
