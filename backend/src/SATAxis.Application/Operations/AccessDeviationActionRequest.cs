using System.Text.Json.Serialization;
using System.ComponentModel.DataAnnotations;

namespace SATAxis.Application.Operations;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AccessDeviationActionRequest(
    Guid? AssignedSysUserPublicId = null,
    [param: Required(ErrorMessage = "El motivo de la operación es obligatorio.")]
    [param: MaxLength(OperationReasonRules.MaximumLength, ErrorMessage = "El motivo no puede superar los 4000 caracteres.")] string Comment = "",
    DateTimeOffset? DueDate = null
)
{
    [JsonRequired, Required(ErrorMessage = "La versión original es obligatoria.")]
    [MinLength(8, ErrorMessage = "La versión original debe tener ocho bytes."), MaxLength(8, ErrorMessage = "La versión original debe tener ocho bytes.")]
    public byte[] RowVersion { get; init; } = [];

    [JsonIgnore]
    public OperationReasonContext? InternalOperationReasonContext { get; init; }
}
