using System.Text.Json;

namespace SATAxis.Application.Certification;

public static class CertificationScopeSelectionSummaryBuilder
{
    private static readonly JsonSerializerOptions SerializerOptions = new() { PropertyNameCaseInsensitive = true };

    public static async Task<CertificationScopeSelectionSummary?> ReadAsync(
        string snapshotJson,
        ICertificationScopeResolver? resolver,
        CancellationToken cancellationToken = default)
    {
        using var snapshot = JsonDocument.Parse(snapshotJson);
        var root = snapshot.RootElement;
        if (root.TryGetProperty("selectionSummary", out var summary))
        {
            return summary.Deserialize<CertificationScopeSelectionSummary>(SerializerOptions);
        }
        if (!root.TryGetProperty("scopeDefinition", out var definition))
        {
            return null;
        }

        return await BuildAsync(CertificationScopeDefinitionParser.Parse(definition.GetRawText()),
            resolver, namesCapturedAtExecution: false, cancellationToken);
    }

    public static async Task<CertificationScopeSelectionSummary> BuildAsync(
        CertificationScopeDefinition definition,
        ICertificationScopeResolver? resolver,
        bool namesCapturedAtExecution,
        CancellationToken cancellationToken = default)
    {
        var population = new List<string>();
        var boundary = new List<string>();
        var usesCurrentNames = false;
        if (definition.OrganizationalSelection.All) population.Add("Todas las identidades activas");
        if (definition.TechnicalSelection.All) boundary.Add("Todo el catálogo técnico activo");

        foreach (var dimension in definition.OrganizationalSelection.Dimensions ?? [])
        {
            await AddDimensionAsync(population, dimension.Type, dimension.IncludedIds, dimension.ExcludedIds,
                dimension.IncludeDescendants);
        }
        foreach (var dimension in definition.TechnicalSelection.Dimensions ?? [])
        {
            await AddDimensionAsync(boundary, dimension.Type, dimension.IncludedIds, dimension.ExcludedIds, false);
        }

        return new(population, boundary, usesCurrentNames);

        async Task AddDimensionAsync(List<string> lines, string type, IReadOnlyList<Guid>? included,
            IReadOnlyList<Guid>? excluded, bool includeDescendants)
        {
            var includedIds = (included ?? []).Distinct().ToArray();
            var excludedIds = (excluded ?? []).Distinct().ToArray();
            var ids = includedIds.Concat(excludedIds).Distinct().ToArray();
            if (ids.Length == 0) return;
            var items = resolver is null
                ? []
                : await resolver.GetOptionsByIdsAsync(type, ids, cancellationToken);
            var names = items.ToDictionary(item => item.Id, item => item.Name);
            usesCurrentNames |= !namesCapturedAtExecution && names.Count > 0;
            var descendants = includeDescendants ? " (incluye descendientes)" : string.Empty;
            if (includedIds.Length > 0)
                lines.Add($"{Label(type)}: {SelectedNames(includedIds)}{descendants}");
            if (excludedIds.Length > 0)
                lines.Add($"Excluir {Label(type).ToLowerInvariant()}: {SelectedNames(excludedIds)}{descendants}");

            string SelectedNames(IReadOnlyList<Guid> selected)
            {
                var selectedNames = selected.Where(names.ContainsKey).Select(id => names[id]).ToList();
                var unavailable = selected.Count - selectedNames.Count;
                if (unavailable > 0)
                    selectedNames.Add(unavailable == 1
                        ? "1 elemento seleccionado sin nombre disponible"
                        : $"{unavailable} elementos seleccionados sin nombre disponible");
                return string.Join(", ", selectedNames);
            }
        }
    }

    private static string Label(string type) => type switch
    {
        "Company" => "Empresas",
        "OrganizationUnit" => "Unidades organizativas",
        "Position" => "Posiciones laborales",
        "LaborRole" => "Roles laborales",
        "Person" => "Identidades",
        "Tribe" => "Tribes",
        "Squad" => "Squads",
        "Chapter" => "Chapters",
        "Guild" => "Guilds",
        "AgileRole" => "Roles Agile",
        "TechnicalPlatform" => "Plataformas",
        "Application" => "Aplicaciones",
        "Connector" => "Conectores",
        "TechnicalRole" => "Roles técnicos",
        "TechnicalPermission" => "Permisos técnicos",
        _ => throw new ArgumentException($"La dimensión de certificación '{type}' no está soportada.")
    };
}
