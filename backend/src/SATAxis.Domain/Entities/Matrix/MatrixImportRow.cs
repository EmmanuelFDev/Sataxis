using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Fila cruda leída desde un archivo de importación.
/// </summary>
public sealed class MatrixImportRow : BaseEntity
{
    /// <summary>
    /// Identificador asociado a Batch.
    /// </summary>
    public long BatchId { get; set; }
    /// <summary>
    /// Valor almacenado en RowNumber.
    /// </summary>
    public int RowNumber { get; set; }
    /// <summary>
    /// Representación JSON de Raw.
    /// </summary>
    public string RawJson { get; set; } = "{}";

    [JsonIgnore]
    public MatrixImportBatch? MatrixImportBatch { get; private set; }
}
