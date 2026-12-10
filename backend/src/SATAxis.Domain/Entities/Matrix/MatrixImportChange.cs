using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Alta, modificación o baja producida por un commit de importación.
/// </summary>
public sealed class MatrixImportChange : BaseEntity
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
    /// Identificador opcional asociado a PreviousVersion.
    /// </summary>
    public long? PreviousVersionId { get; set; }
    /// <summary>
    /// Identificador asociado a la nueva versión creada por la importación.
    /// </summary>
    public long NewVersionId { get; set; }
    /// <summary>
    /// Valor almacenado en BusinessKey.
    /// </summary>
    public string BusinessKey { get; set; } = string.Empty;
    /// <summary>
    /// Representación JSON de NewValues.
    /// </summary>
    public string NewValuesJson { get; set; } = "{}";

    [JsonIgnore]
    public MatrixImportBatch? MatrixImportBatch { get; private set; }

    [JsonIgnore]
    public SecurityMatrix? SecurityMatrix { get; private set; }

    [JsonIgnore]
    public SecurityMatrixVersion? PreviousVersion { get; private set; }

    [JsonIgnore]
    public SecurityMatrixVersion? NewVersion { get; private set; }
}
