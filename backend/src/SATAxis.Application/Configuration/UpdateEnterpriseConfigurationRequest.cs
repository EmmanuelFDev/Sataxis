using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SATAxis.Application.Common;

namespace SATAxis.Application.Configuration;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class UpdateEnterpriseConfigurationRequest : PutRequest, IValidatableObject
{
    [JsonRequired, Required(ErrorMessage = "Debe indicar los parámetros que desea modificar.")]
    public IReadOnlyDictionary<string, string?> Values { get; init; } = new Dictionary<string, string?>();
    public string? Comment { get; init; }
    public bool ReviewExistingRecipients { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Values is null) yield break;
        if (Values.Count == 0) yield return new ValidationResult("Debe indicar al menos un parámetro.");
        if (Values.Any(pair => string.IsNullOrWhiteSpace(pair.Key) || pair.Value is null))
            yield return new ValidationResult("Los nombres y valores de los parámetros no pueden ser nulos.");
        if (Values.Keys.Distinct(StringComparer.OrdinalIgnoreCase).Count() != Values.Count)
            yield return new ValidationResult("No puede repetir un parámetro con distintas mayúsculas.");
    }
}
