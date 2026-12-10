using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SATAxis.Application.Common;

namespace SATAxis.Application.Operations;

/// <summary>Reemplaza únicamente las credenciales nombradas; no admite borrado ni marcadores.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class ReplaceTechnicalConnectionCredentialsRequest : PutRequest, IValidatableObject
{
    [JsonRequired, Required, MinLength(1)] public Dictionary<string, string> Values { get; init; } = [];

    public IEnumerable<ValidationResult> Validate(ValidationContext context)
    {
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (Values is null) yield break;
        foreach (var pair in Values)
            if (!keys.Add(pair.Key) || !TechnicalConnectionUpdateConfiguration.IsCredential(pair.Key)
                || string.IsNullOrWhiteSpace(pair.Value) || pair.Value.Length > 16000
                || pair.Value.Equals("[CONFIGURED]", StringComparison.OrdinalIgnoreCase)
                || pair.Value.Equals("[REDACTED]", StringComparison.OrdinalIgnoreCase)
                || pair.Value.Equals("[REPLACEMENT_PENDING]", StringComparison.OrdinalIgnoreCase)
                || pair.Value.All(character => character is '*' or '•'))
                yield return new("La credencial debe indicar un nombre admitido y un valor explícito válido.");
    }
}
