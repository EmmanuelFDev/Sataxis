using System.Text.Json;
using SATAxis.Application.Common;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class BusinessApplicationManagementService
{
    internal static bool ReadsApplicationForLocalTechnicalEdit(string metadataJson)
        => JsonSerializer.Deserialize<ModelMetadata>(metadataJson, ModelJson) is
            { LocalTechnicalEdits.Length: > 0, Scopes.Length: > 0 } metadata
            && metadata.Scopes.All(x => x.EntityType is nameof(TechnicalRole) or nameof(TechnicalPermission)
                && x.OperationType == ExecutionOperationTypes.UpdateAttributes);

    internal static IEnumerable<(string EntityType, long EntityId)> ReadIndependentTechnicalDescriptions(string metadataJson)
        => (JsonSerializer.Deserialize<ModelMetadata>(metadataJson, ModelJson)?.LocalTechnicalEdits ?? [])
            .Where(x => x.EntityId > 0 && IsTechnicalDescriptionOnly(x.Intent))
            .Select(x => (x.EntityType, x.EntityId));

    internal static bool IsTechnicalDescriptionOnly(UpdateIntent? intent) =>
        intent?.ChangedProperties.SequenceEqual(["description"]) == true;

    // Código global de Aplicación e identificador por Conector. El valor SQL ya
    // está normalizado según el mecanismo. En texto se conserva la comparación binaria.
    internal static HashSet<(Guid Connector, string Value)> ReadUniqueClaims(string? variant, string? beforeJson, string? afterJson)
    {
        var claims = new HashSet<(Guid, string)>();
        if (variant is not (ModelVariant or LocalProfileVariant)) return claims;
        try
        {
            if (variant == LocalProfileVariant)
            {
                var before = JsonSerializer.Deserialize<ModelDefinitions.BusinessApplicationProfileDefinition>(beforeJson ?? "null", ModelJson);
                var after = JsonSerializer.Deserialize<ModelDefinitions.BusinessApplicationProfileDefinition>(afterJson ?? "null", ModelJson);
                if (before is null || after is null) throw new JsonException();
                AddCode(before.Code, after.Code);
                return claims;
            }
            var model = JsonSerializer.Deserialize<ModelEnvelope>(afterJson ?? "null", ModelJson);
            if (model?.Definition is not { } definition || model.Baseline is null) throw new JsonException();
            AddCode(model.Baseline.Profile.Code, definition.Application.Code);
            foreach (var change in definition.ConnectorConfigurations ?? [])
            {
                if (change.ExternalApplicationIdentifier is not { Length: > 0 } value) continue;
                if (!model.Baseline.Connectors.Any(x => x.ConnectorId == change.ConnectorId && x.ExternalApplicationIdentifier == value))
                    claims.Add((change.ConnectorId, value));
            }
            return claims;
        }
        catch (JsonException)
        {
            throw new ResourceVersionConflictException("La propuesta de Aplicación no conserva su definición. Revise la tarea.");
        }

        void AddCode(string previous, string next)
        {
            if (!string.Equals(previous, next, StringComparison.OrdinalIgnoreCase))
                claims.Add((Guid.Empty, next.ToUpperInvariant()));
        }
    }

    internal static (Guid[] Existing, HashSet<Guid> Written) ReadLocalConnectorAdmission(string afterJson)
    {
        var model = JsonSerializer.Deserialize<ModelEnvelope>(afterJson, ModelJson)
            ?? throw new JsonException("Falta la definición de Aplicación.");
        var definition = model.Definition ?? throw new JsonException("Falta la propuesta de Aplicación.");
        var selected = definition.Application.ConnectorIds!.ToHashSet();
        var identifiers = (definition.ConnectorConfigurations ?? []).ToDictionary(x => x.ConnectorId, x => x.ExternalApplicationIdentifier);
        var written = model.Baseline.Connectors.Where(x => !selected.Contains(x.ConnectorId)
            || (identifiers.TryGetValue(x.ConnectorId, out var identifier) && identifier != x.ExternalApplicationIdentifier))
            .Select(x => x.ConnectorId).ToHashSet();
        return (model.Baseline.Connectors.Select(x => x.ConnectorId).ToArray(), written);
    }

    // El alcance usa los mismos contratos privados que el aplicador del agregado.
    internal static IReadOnlyList<ModelChangeAdmissionReference> ReadAdmissionReferences(string afterJson, string metadataJson, bool freeze)
    {
        var model = JsonSerializer.Deserialize<ModelEnvelope>(afterJson, ModelJson)
            ?? throw new JsonException("Falta la definición de Aplicación.");
        var definition = model.Definition ?? throw new JsonException("Falta la propuesta de Aplicación.");
        var references = new List<ModelChangeAdmissionReference>();
        if (freeze)
        {
            var metadata = JsonSerializer.Deserialize<ModelMetadata>(metadataJson, ModelJson)
                ?? throw new JsonException("Falta el alcance de la Aplicación.");
            var dependencies = metadata.Dependencies.AsEnumerable();
            if (IsApplicationAttributesOnly(metadata.Scopes))
            {
                var changes = ApplicationProfileIntent(model.Baseline.Profile, definition.Application.ToRequest()).ChangedProperties;
                var owners = new[] { changes.Contains("functionalOwnerPersonId") ? definition.Application.FunctionalOwnerPersonId : null,
                    changes.Contains("technicalOwnerPersonId") ? definition.Application.TechnicalOwnerPersonId : null };
                dependencies = dependencies.Where(x => x.Type != nameof(Person) || owners.Contains(x.Id));
            }
            references.AddRange(dependencies.Select(x => new ModelChangeAdmissionReference(x.Type switch
            {
                "TechnicalRoleDefinition" => nameof(TechnicalRole),
                "TechnicalPermissionDefinition" => nameof(TechnicalPermission),
                _ => x.Type
            }, x.Id)));
            references.AddRange(model.Baseline.Roles.Select(x => new ModelChangeAdmissionReference(nameof(TechnicalRole), x.Id)));
            references.AddRange(model.Baseline.Permissions.Select(x => new ModelChangeAdmissionReference(nameof(TechnicalPermission), x.Id)));
        }
        references.AddRange(definition.Roles.Where(x => x.Id.HasValue)
            .Select(x => new ModelChangeAdmissionReference(nameof(TechnicalRole), x.Id!.Value, true)));
        references.AddRange(definition.Permissions.Where(x => x.Id.HasValue)
            .Select(x => new ModelChangeAdmissionReference(nameof(TechnicalPermission), x.Id!.Value, true)));
        return references;
    }
}
