using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SATAxis.Application.Common;

namespace SATAxis.Application.Operations;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class PutConnectorOperationsRequest : PutRequest, IValidatableObject
{
    [JsonRequired, Required, MaxLength(5)] public PutConnectorOperationRequest[] Operations { get; init; } = [];
    [MaxLength(OperationReasonRules.MaximumLength)] public string? Reason { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext context)
    {
        if (Operations is null) yield break;
        if (Operations.Length is not (0 or 5))
            yield return new("Envíe las cinco operaciones o una lista vacía para volver a los valores estándar.");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var operation in Operations)
        {
            if (operation is null) { yield return new("Las operaciones no pueden contener valores nulos."); continue; }
            if (!seen.Add(operation.OperationType)) yield return new("Las operaciones no pueden estar duplicadas.");
            var errors = new List<ValidationResult>();
            Validator.TryValidateObject(operation, new ValidationContext(operation), errors, true);
            foreach (var error in errors) yield return error;
        }
    }
}
