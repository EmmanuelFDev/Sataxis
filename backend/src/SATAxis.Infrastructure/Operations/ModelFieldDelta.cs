using System.Text.Json;
using System.Text.Json.Nodes;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Application.Common;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

// La marca está dentro del payload firmado. Los comandos anteriores siguen
// comparando su RowVersion completa. El cliente no puede elegir este modo.
internal static class ModelFieldDelta
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private static readonly HashSet<string> Labels = new(StringComparer.Ordinal) { "name", "description" };
    private static readonly HashSet<string> SquadLabels = new(StringComparer.Ordinal) { "name", "objective" };
    private static readonly HashSet<string> DraftLabels = new(StringComparer.Ordinal) { "campaignName", "description" };
    private static readonly HashSet<string> TemplateParts = new(StringComparer.Ordinal) { "name", "description", "fields" };

    internal static bool TemplateLabelsOnly(UpdateIntent? intent)
        => intent is { ChangedProperties.Count: > 0 } && intent.ChangedProperties.All(Labels.Contains);

    internal static bool IndependentTemplate(string pending, UpdateIntent? next)
    {
        using var document = JsonDocument.Parse(pending);
        // Los textos anteriores también congelaban la versión de cada Campo.
        var allowed = HasTemplateParts(document.RootElement) ? TemplateParts : Labels;
        return Independent(document.RootElement, next, allowed);
    }

    internal static bool HasTemplateParts(JsonElement payload)
        => Enabled(payload) && payload.TryGetProperty("templateParts", out var flag) && flag.ValueKind == JsonValueKind.True;

    internal static HashSet<string>? ProfileFields(string entity) => entity switch
    {
        nameof(CertificationCampaign) => DraftLabels,
        nameof(MatrixTemplate) => TemplateParts,
        nameof(ReportDefinition) or nameof(MatrixGroup) or nameof(SoDRule) => Labels,
        nameof(BusinessProcess) or nameof(OrganizationUnitType) or nameof(AgileTribe)
            or nameof(AgileChapter) or nameof(AgileGuild) or nameof(AgileRole) or nameof(Position) or nameof(LaborRole) => Labels,
        nameof(AgileSquad) => SquadLabels,
        nameof(Connector) or nameof(TechnicalConnection) or nameof(TechnicalPlatform)
            or nameof(TechnicalPermission) or nameof(TechnicalRole) or nameof(BusinessApplication) => Labels,
        _ => null
    };

    internal static T MergeProfile<T>(string beforeJson, T proposed, T current, UpdateIntent intent,
        JsonSerializerOptions options, string entity, bool templateParts = false)
    {
        var allowed = entity == nameof(MatrixTemplate) && !templateParts ? Labels
            : ProfileFields(entity) ?? throw new InvalidOperationException("La ficha exige versión íntegra.");
        var original = JsonNode.Parse(beforeJson)!.AsObject();
        var actual = JsonSerializer.SerializeToNode(current, options)!.AsObject();
        var after = JsonSerializer.SerializeToNode(proposed, options)!.AsObject();
        if (intent.ChangedProperties.Count == 0 || !intent.ChangedProperties.All(allowed.Contains)
            || !original.Select(x => x.Key).ToHashSet().SetEquals(actual.Select(x => x.Key))
            || !original.Select(x => x.Key).ToHashSet().SetEquals(after.Select(x => x.Key))
            || original.Any(pair => (!allowed.Contains(pair.Key) && !JsonNode.DeepEquals(pair.Value, actual[pair.Key]))
                || intent.ChangedProperties.Contains(pair.Key) == JsonNode.DeepEquals(pair.Value, after[pair.Key])))
            throw new ResourceVersionConflictException("Cambió la definición de la ficha o su alcance aprobado.");
        return Merge(original.Deserialize<T>(options)!, proposed, current, intent, options);
    }

    internal static bool IsContactOrNotes(UpdateIntent? intent)
        => intent?.ChangedProperties is ["notes"] || intent?.ChangedProperties is { Count: > 0 } fields
            && fields.All(x => x is "firstName" or "lastName" or "email");

    internal static bool IndependentPersonProfile(string payload, UpdateIntent? next)
    {
        if (!IsContactOrNotes(next)) return false;
        using var data = JsonDocument.Parse(payload);
        var root = data.RootElement;
        var prior = ReadIntent(root);
        return root.TryGetProperty("operationVariant", out var variant)
            && variant.GetString() == AccessChangeTaskApplicationService.LocalPersonProfileVariant
            && IsContactOrNotes(prior) && (prior!.ChangedProperties is ["notes"]) != (next!.ChangedProperties is ["notes"]);
    }

    // Nombre, apellido y correo sincronizan juntos el Usuario. Sólo Notas es
    // independiente del conjunto. Conservar la versión del formulario en la evidencia.
    internal static PersonUpdateSnapshot MergePerson(PersonUpdateSnapshot original, PersonUpdateSnapshot desired,
        PersonUpdateSnapshot current, UpdateIntent intent)
    {
        if (!IsContactOrNotes(intent)) throw new ResourceVersionConflictException("El perfil requiere revisión.");
        var notes = intent.ChangedProperties is ["notes"];
        var comparable = notes
            ? current with { FirstName = original.FirstName, LastName = original.LastName, Email = original.Email }
            : current with { Notes = original.Notes };
        if ((comparable with { RowVersion = original.RowVersion }) != original)
            throw new ResourceVersionConflictException("Cambió un dato del perfil necesario para aplicar esta edición.");
        GovernedModelUpdateIntent.RequireChangedProperties(intent,
            GovernedProfileUpdateIntent.Describe(original, desired, intent.RequestedProperties).ChangedProperties);
        return notes ? current with { Notes = desired.Notes }
            : current with { FirstName = desired.FirstName, LastName = desired.LastName, Email = desired.Email };
    }

    // La política y las reglas consumen la identidad técnica, el estado y el resto
    // de la definición. La descripción libre queda fuera de esta comparación.
    internal static string ReferenceVersion(SataxisDbContext db, SATAxis.Domain.Common.PublicEntity row, bool legacy = false)
    {
        // La versión anterior incluía al último editor. Reproducirla sólo para evidencia ya firmada.
        var values = db.Entry(row).Properties
            .Where(x => !x.Metadata.IsShadowProperty() && x.Metadata.Name is not ("Description" or "RowVersion" or "UpdatedAt"))
            .Where(x => legacy || x.Metadata.Name != nameof(row.UpdatedBySysUserId))
            .OrderBy(x => x.Metadata.Name, StringComparer.Ordinal)
            .ToDictionary(x => x.Metadata.Name, x => x.CurrentValue);
        return (legacy ? "reference-v1:" : "reference-v2:") + ExecutionQueueModelRegistration.ComputeCanonicalJsonHash(JsonSerializer.Serialize(values));
    }

    internal static bool Enabled(JsonElement payload)
        => payload.TryGetProperty("fieldDeltaVersion", out var version)
            && version.ValueKind == JsonValueKind.Number && version.TryGetInt32(out var n) && n == 1;

    // La foto descriptiva omite estado, destino y otras propiedades. Vincular
    // esos valores sin almacenarlos en claro antes de aceptar una versión nueva.
    internal static string ProfileContext(SataxisDbContext db, object entity, bool legacy = false)
    {
        var values = db.Entry(entity).Properties
            .Where(x => !x.Metadata.IsShadowProperty() && x.Metadata.Name is not
                ("Name" or "Description" or "RowVersion" or "UpdatedAt") && (entity is not CertificationCampaign || x.Metadata.Name != "ScopeJson"))
            .Where(x => legacy || x.Metadata.Name != nameof(SATAxis.Domain.Common.BaseEntity.UpdatedBySysUserId))
            .OrderBy(x => x.Metadata.Name, StringComparer.Ordinal)
            .ToDictionary(x => x.Metadata.Name, x => x.CurrentValue);
        return (legacy ? "" : "context-v2:") + ExecutionQueueModelRegistration.ComputeCanonicalJsonHash(JsonSerializer.Serialize(values));
    }

    internal static bool MatchesProfileContext(SataxisDbContext db, object entity, string? expected)
        => !string.IsNullOrEmpty(expected)
            && expected == ProfileContext(db, entity, legacy: !expected.StartsWith("context-v2:", StringComparison.Ordinal));

    // El serializador del registro local conserva ChangedProperties en PascalCase.
    // La lectura web también acepta la representación camelCase anterior.
    private static UpdateIntent? ReadIntent(JsonElement root)
    {
        if (!Enabled(root) || !root.TryGetProperty("updateIntent", out var node)
            || node.ValueKind != JsonValueKind.Object) return null;
        try { return node.Deserialize<UpdateIntent>(Web); }
        catch (JsonException) { return null; }
    }

    internal static bool AllowsProfileEdit(JsonElement root)
        => ReadIntent(root) is { ChangedProperties: [var field] } && !string.IsNullOrWhiteSpace(field);

    internal static bool Independent(string pending, UpdateIntent? next, HashSet<string> allowed)
    {
        using var document = JsonDocument.Parse(pending);
        return Independent(document.RootElement, next, allowed);
    }

    private static bool Independent(JsonElement pending, UpdateIntent? next, HashSet<string> allowed)
    {
        if (next is not { ChangedProperties.Count: > 0 } || !next.ChangedProperties.All(allowed.Contains)) return false;
        var previous = ReadIntent(pending);
        return previous is { ChangedProperties.Count: > 0 } && previous.ChangedProperties.All(allowed.Contains)
            && !previous.ChangedProperties.Intersect(next.ChangedProperties, StringComparer.Ordinal).Any();
    }

    // El adaptador valida previamente la intención y las dependencias. Sustituir
    // sólo los valores aprobados, sin copiar propiedades reenviadas por PUT.
    internal static T Merge<T>(T before, T after, T current, UpdateIntent intent, JsonSerializerOptions options)
    {
        var original = JsonSerializer.SerializeToNode(before, options)!.AsObject();
        var proposed = JsonSerializer.SerializeToNode(after, options)!.AsObject();
        var effective = JsonSerializer.SerializeToNode(current, options)!.AsObject();
        foreach (var name in intent.ChangedProperties)
        {
            if (!original.TryGetPropertyValue(name, out var expected)
                || !proposed.TryGetPropertyValue(name, out var desired)
                || !effective.TryGetPropertyValue(name, out var actual)
                || !JsonNode.DeepEquals(expected, actual))
                throw new ResourceVersionConflictException("Cambió un campo incluido en la propuesta. Revise la ficha vigente.");
            effective[name] = desired?.DeepClone();
        }
        return effective.Deserialize<T>(options) ?? throw new InvalidOperationException("No se pudo reconstruir la definición aprobada.");
    }
}
