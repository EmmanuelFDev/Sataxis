using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace SATAxis.Application.Common;

/// <summary>Metadatos de una edición; no forman parte de los campos modificables.</summary>
public abstract class PutRequest
{
    // Sólo el parser del contrato parcial fija esta intención. Nunca proviene de otro campo del JSON.
    [JsonIgnore]
    public IReadOnlyList<string>? RequestedProperties { get; internal set; }

    [MaxLength(4000, ErrorMessage = "El motivo no puede superar los 4000 caracteres.")]
    public string? OperationReason { get; init; }

    [JsonRequired]
    [Required(ErrorMessage = "Debe indicar la versión leída del recurso.")]
    [MinLength(8, ErrorMessage = "La versión del recurso no es válida.")]
    [MaxLength(8, ErrorMessage = "La versión del recurso no es válida.")]
    public byte[] RowVersion { get; init; } = [];
}
