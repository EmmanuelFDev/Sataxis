using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Observación no bloqueante detectada durante una importación.
/// </summary>
public sealed class MatrixImportWarning : BaseEntity
{
    /// <summary>
    /// Identificador asociado a Batch.
    /// </summary>
    public long BatchId { get; set; }
    /// <summary>
    /// Código que identifica la entidad dentro de su ámbito funcional.
    /// </summary>
    public string Code { get; set; } = string.Empty;
    /// <summary>
    /// Valor almacenado en Message.
    /// </summary>
    public string Message { get; set; } = string.Empty;

    [JsonIgnore]
    public MatrixImportBatch? MatrixImportBatch { get; private set; }
}
