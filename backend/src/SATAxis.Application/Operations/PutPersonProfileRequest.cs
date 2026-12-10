using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SATAxis.Application.Common;

namespace SATAxis.Application.Operations;

// El perfil del árbol sólo edita este subconjunto; asignaciones y movimientos son comandos separados.
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class PutPersonProfileRequest : PutRequest
{
    [MaxLength(256, ErrorMessage = "El campo admite hasta 256 caracteres.")] [JsonRequired, Required(ErrorMessage = "El nombre es obligatorio.")]
    public string FirstName { get; init; } = string.Empty;
    [MaxLength(256, ErrorMessage = "El campo admite hasta 256 caracteres.")] [JsonRequired, Required(ErrorMessage = "El apellido es obligatorio.")]
    public string LastName { get; init; } = string.Empty;
    [MaxLength(320, ErrorMessage = "El campo admite hasta 320 caracteres.")] [JsonRequired, Required(AllowEmptyStrings = true, ErrorMessage = "El correo no puede ser nulo.")]
    public string Email { get; init; } = string.Empty;
    [MaxLength(64, ErrorMessage = "El campo admite hasta 64 caracteres.")] [JsonRequired, Required(ErrorMessage = "El tipo de relación laboral es obligatorio.")]
    public string EmploymentType { get; init; } = string.Empty;
    [JsonRequired, Required(ErrorMessage = "El estado laboral es obligatorio.")]
    [MaxLength(64, ErrorMessage = "El estado laboral admite hasta 64 caracteres.")]
    public string EmploymentStatus { get; init; } = string.Empty;
    [JsonRequired] public Guid? CompanyId { get; init; }
    [JsonRequired] public Guid? CostCenterId { get; init; }
    [JsonRequired] public string? Notes { get; init; }
    public string? LinkedUserAction { get; init; }
    public DateTimeOffset? TerminationDate { get; init; }

    public IReadOnlyDictionary<string, object?> ToValues() => new Dictionary<string, object?>
    {
        ["rowVersion"] = Convert.ToBase64String(RowVersion), ["firstName"] = FirstName,
        ["lastName"] = LastName, ["email"] = Email, ["employmentType"] = EmploymentType,
        ["employmentStatus"] = EmploymentStatus, ["companyId"] = CompanyId,
        ["costCenterId"] = CostCenterId, ["notes"] = Notes,
        ["linkedUserAction"] = LinkedUserAction, ["terminationDate"] = TerminationDate,
        ["operationReason"] = OperationReason
    };
}
