using System.Text.Json;
using System.Text.Json.Nodes;
using SATAxis.Application.Common;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Compara fotografías propias de cada entidad; sólo comparte el cálculo de metadatos de edición.</summary>
internal static class GovernedProfileUpdateIntent
{
    public static UpdateIntent Describe<T>(T before, T after, IReadOnlyList<string>? requestedProperties,
        Func<string, string>? publicName = null) => Describe(
            JsonSerializer.SerializeToNode(before)!.AsObject(), JsonSerializer.SerializeToNode(after)!.AsObject(),
            requestedProperties, publicName);

    public static UpdateIntent Describe(JsonObject before, JsonObject after, IReadOnlyList<string>? requestedProperties,
        Func<string, string>? publicName = null)
    {
        publicName ??= JsonNamingPolicy.CamelCase.ConvertName;
        var fields = after.Where(x => x.Key is not ("Contract" or "RowVersion" or "UpdateIntent"))
            .Select(x => (Stored: x.Key, Public: publicName(x.Key))).ToArray();
        var allowed = fields.Select(x => x.Public).ToHashSet(StringComparer.Ordinal);
        var requested = requestedProperties?.ToArray() ?? fields.Select(x => x.Public).ToArray();
        var changed = fields.Where(x => !JsonNode.DeepEquals(before[x.Stored], after[x.Stored]))
            .Select(x => x.Public).ToArray();
        if (requested.Length == 0 || requested.Distinct(StringComparer.Ordinal).Count() != requested.Length
            || requested.Any(x => !allowed.Contains(x)) || changed.Any(x => !requested.Contains(x, StringComparer.Ordinal)))
            throw new InvalidOperationException("La intención de edición no corresponde a los campos de la propuesta.");
        return new UpdateIntent(requested, changed);
    }
}
