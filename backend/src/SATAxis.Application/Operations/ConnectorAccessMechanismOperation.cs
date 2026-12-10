using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace SATAxis.Application.Operations;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ConnectorAccessMechanismOperation
{
    [Required(ErrorMessage = "El campo {0} es obligatorio."), RegularExpression("Query|Grant|Revoke|Verify|Rollback", ErrorMessage = "El valor de {0} no está admitido.")] public string OperationType { get; init; } = "Query";
    [RegularExpression("Automatic|Unavailable", ErrorMessage = "El valor de {0} no está admitido.")] public string ExecutionMode { get; init; } = "Automatic";
    [MaxLength(32000, ErrorMessage = "El comando admite hasta 32000 caracteres.")] public string? CommandTemplate { get; init; }
    [Range(5, 3600, ErrorMessage = "El tiempo debe estar entre 5 y 3600 segundos.")] public int TimeoutSeconds { get; init; } = 60;
    [Range(0, 10, ErrorMessage = "Los reintentos deben estar entre 0 y 10.")] public int MaxRetries { get; init; }
    [RegularExpression("None|Executor", ErrorMessage = "El valor de {0} no está admitido.")] public string IdempotencyMode { get; init; } = "None";
}
