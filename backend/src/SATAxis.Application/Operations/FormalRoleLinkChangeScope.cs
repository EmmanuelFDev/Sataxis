using System.Text.Json;

namespace SATAxis.Application.Operations;

/// <summary>Lee las Posiciones anteriores y posteriores de la fotografía interna de un vínculo formal.</summary>
public static class FormalRoleLinkChangeScope
{
    public static IReadOnlyList<long> ReadPositionIds(string beforeJson, string afterJson)
    {
        var ids = new HashSet<long>();
        foreach (var json in new[] { beforeJson, afterJson })
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                throw new InvalidOperationException("La fotografía del vínculo formal no es válida.");
            if (document.RootElement.TryGetProperty("PositionId", out var value))
            {
                if (!value.TryGetInt64(out var id) || id <= 0)
                    throw new InvalidOperationException("La fotografía del vínculo no identifica una Posición válida.");
                ids.Add(id);
            }
        }
        if (ids.Count == 0)
            throw new InvalidOperationException("No se conservaron las Posiciones afectadas por el cambio del vínculo formal.");
        return ids.Order().ToArray();
    }
}
