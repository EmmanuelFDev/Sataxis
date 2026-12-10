using System.Text.Json;
using System.Text.Json.Nodes;
using SATAxis.Infrastructure.Operations.ModelDefinitions;

namespace SATAxis.Infrastructure.Operations;

internal static class RelatedProposalVisibility
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private sealed record ApplicationBaseline(BusinessApplicationProfileDefinition? Profile, ConnectorReference[]? Connectors);
    private sealed record ConnectorReference(Guid ConnectorId);
    private sealed record ApplicationEnvelope(ApplicationBaseline? Baseline, BusinessApplicationDefinition? Definition);

    internal static bool OnlyApplicationProcesses(string after)
    {
        try
        {
            var envelope = JsonSerializer.Deserialize<ApplicationEnvelope>(after, Json);
            if (envelope?.Baseline?.Profile is not { } before || envelope.Definition is not { } definition) return false;
            if (definition.Application is not { } proposed) return false;
            return definition.Roles is { Length: 0 } && definition.Permissions is { Length: 0 }
                && (definition.ConnectorConfigurations?.Length ?? 0) == 0
                && SameAttributes(before, proposed)
                && (envelope.Baseline.Connectors ?? []).Select(item => item.ConnectorId).Order()
                    .SequenceEqual((proposed.ConnectorIds ?? []).Order());
        }
        catch (JsonException) { return false; }
    }

    internal static bool OnlyApplicationTechnicalDefinition(string after, string type, Guid id)
    {
        try
        {
            var envelope = JsonSerializer.Deserialize<ApplicationEnvelope>(after, Json);
            if (envelope?.Baseline?.Profile is not { } before || envelope.Definition is not { } definition
                || definition.Application is not { } proposed) return false;
            if (definition.Roles is null || definition.Permissions is null || !SameAttributes(before, proposed)
                || !(before.BusinessProcessIds ?? []).Order().SequenceEqual((proposed.BusinessProcessIds ?? []).Order())
                || (definition.ConnectorConfigurations?.Length ?? 0) != 0
                || !(envelope.Baseline.Connectors ?? []).Select(item => item.ConnectorId).Order().SequenceEqual((proposed.ConnectorIds ?? []).Order())) return false;
            return type == nameof(SATAxis.Domain.Entities.TechnicalRole)
                ? definition.Roles is { Length: 1 } && definition.Roles[0].Id == id && definition.Permissions.Length == 0
                : definition.Permissions is { Length: 1 } && definition.Permissions[0].Id == id && definition.Roles.Length == 0;
        }
        catch (JsonException) { return false; }
    }

    private static bool SameAttributes(BusinessApplicationProfileDefinition before, BusinessApplicationProfileDefinition proposed)
        => before.Code == proposed.Code && before.Name == proposed.Name && before.Description == proposed.Description
            && before.Criticality == proposed.Criticality && before.Status == proposed.Status
            && before.FunctionalOwnerPersonId == proposed.FunctionalOwnerPersonId
            && before.TechnicalOwnerPersonId == proposed.TechnicalOwnerPersonId
            && before.CertificationFrequency == proposed.CertificationFrequency;

    // Compara el documento congelado completo: ningún atributo ajeno al vínculo puede cambiar.
    internal static bool OnlyProperty(string before, string after, string property)
        => OnlyProperties(before, after, property);

    internal static bool OnlyProperties(string before, string after, params string[] properties)
    {
        try
        {
            var original = WithoutProperties(before, properties);
            var proposed = WithoutProperties(after, properties);
            return original is not null && proposed is not null && JsonNode.DeepEquals(original, proposed);
        }
        catch (JsonException) { return false; }
    }

    private static JsonObject? WithoutProperties(string json, string[] properties)
    {
        if (JsonNode.Parse(json) is not JsonObject value) return null;
        var normalized = new JsonObject();
        foreach (var pair in value)
            if (!properties.Contains(pair.Key, StringComparer.OrdinalIgnoreCase))
                normalized.Add(JsonNamingPolicy.CamelCase.ConvertName(pair.Key), pair.Value?.DeepClone());
        return normalized;
    }
}
