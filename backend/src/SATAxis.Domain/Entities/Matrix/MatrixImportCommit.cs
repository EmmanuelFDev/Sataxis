using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Confirmación que materializa una importación validada en el modelo de matrices.
/// </summary>
public sealed class MatrixImportCommit : BaseEntity
{
    /// <summary>
    /// Identificador asociado a Batch.
    /// </summary>
    public long BatchId { get; set; }
    /// <summary>
    /// Identificador asociado a SecurityMatrix.
    /// </summary>
    public long SecurityMatrixId { get; set; }
    /// <summary>
    /// Identificador asociado a SecurityMatrixVersion.
    /// </summary>
    public long SecurityMatrixVersionId { get; set; }
    /// <summary>
    /// Valor almacenado en RowsCommitted.
    /// </summary>
    public int RowsCommitted { get; set; }
    /// <summary>
    /// Valor almacenado en ChangeSummary.
    /// </summary>
    public string ChangeSummary { get; set; } = string.Empty;

    [JsonIgnore]
    public MatrixImportBatch? MatrixImportBatch { get; private set; }

    [JsonIgnore]
    public SecurityMatrix? SecurityMatrix { get; private set; }

    [JsonIgnore]
    public SecurityMatrixVersion? SecurityMatrixVersion { get; private set; }
}
