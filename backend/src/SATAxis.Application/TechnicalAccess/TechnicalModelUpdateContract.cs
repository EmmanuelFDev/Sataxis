using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using SATAxis.Application.Common;

namespace SATAxis.Application.TechnicalAccess;

/// <summary>Reutiliza comparación y validación; cada entidad mantiene sus campos en su propio contrato.</summary>
public static class TechnicalModelUpdateContract
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    public static string? Optional(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    public static IEnumerable<ValidationResult> ValidateMembers(IEnumerable<object?> members)
    {
        foreach (var member in members.Where(x => x is not null))
        {
            if (!Validator.TryValidateObject(member!, new ValidationContext(member!), [], true))
                yield return new ValidationResult("La configuración contiene un campo obligatorio ausente o un valor no permitido.");
        }
    }
    public static UpdateIntent Describe(TechnicalRoleModelReadModel before, TechnicalRoleModelReadModel after, IReadOnlyList<string>? requested) =>
        // No contar las operaciones implícitas ni la proyección del Recurso seleccionado como ediciones de su definición.
        PartialUpdateContract<PutTechnicalRoleRequest>.Describe(PutTechnicalRoleRequest.From(before, forComparison: true),
            PutTechnicalRoleRequest.From(after, forComparison: true), JsonOptions, requested);
    public static UpdateIntent Describe(TechnicalPermissionModelReadModel before, TechnicalPermissionModelReadModel after, IReadOnlyList<string>? requested) =>
        PartialUpdateContract<PutTechnicalPermissionRequest>.Describe(PutTechnicalPermissionRequest.From(before, forComparison: true),
            PutTechnicalPermissionRequest.From(after, forComparison: true), JsonOptions, requested);
}
