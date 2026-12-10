using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace SATAxis.Application.Matrices;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SaveMatrixTemplateFieldRequest(
    Guid MatrixTemplateId,
    [Required(ErrorMessage = "El nombre interno es obligatorio.")] string InternalName,
    [Required(ErrorMessage = "El nombre visible es obligatorio.")] [MaxLength(200, ErrorMessage = "El nombre admite hasta 200 caracteres.")] string DisplayName,
    [MaxLength(80, ErrorMessage = "El campo admite hasta 80 caracteres.")] [Required(ErrorMessage = "El tipo de Campo es obligatorio.")] string FieldType,
    bool IsRequired,
    int SortOrder,
    string Description
)
{
    [MaxLength(4000, ErrorMessage = "El motivo no puede superar los 4000 caracteres.")]
    public string? OperationReason { get; init; }
    [JsonRequired, Required(ErrorMessage = "La versión original es obligatoria.")]
    [MinLength(8, ErrorMessage = "La versión original debe tener ocho bytes."), MaxLength(8, ErrorMessage = "La versión original debe tener ocho bytes.")]
    public byte[] RowVersion { get; init; } = [];
}
