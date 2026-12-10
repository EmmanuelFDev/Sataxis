using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Proceso completo de importación de una o varias fuentes de matriz.
/// </summary>
public sealed class MatrixImportBatch : PublicEntity
{
    /// <summary>
    /// Valor almacenado en ImportNumber.
    /// </summary>
    public string ImportNumber { get; set; } = string.Empty;
    /// <summary>
    /// Identificador interno del Grupo de Matrices heredado de la Matriz.
    /// </summary>
    public long MatrixGroupId { get; set; }
    /// <summary>
    /// Identificador asociado a Matrix.
    /// </summary>
    public long MatrixId { get; set; }
    /// <summary>
    /// Identificador opcional asociado a Template.
    /// </summary>
    public long? TemplateId { get; set; }
    /// <summary>
    /// Nombre asociado a File.
    /// </summary>
    public string FileName { get; set; } = string.Empty;
    /// Valor almacenado en Delimiter.
    /// </summary>
    public string Delimiter { get; set; } = ",";
    /// <summary>
    /// Estado actual de la entidad.
    /// </summary>
    public string Status { get; set; } = MatrixImportStatuses.Uploaded;
    /// <summary>
    /// Valor almacenado en TotalRows.
    /// </summary>
    public int TotalRows { get; set; }
    /// <summary>
    /// Valor almacenado en ValidRows.
    /// </summary>
    public int ValidRows { get; set; }
    /// <summary>
    /// Valor almacenado en ErrorRows.
    /// </summary>
    public int ErrorRows { get; set; }
    /// <summary>
    /// Valor almacenado en WarningRows.
    /// </summary>
    public int WarningRows { get; set; }
    /// <summary>
    /// Identificador opcional asociado a CreatedVersion.
    /// </summary>
    public long? CreatedVersionId { get; set; }
    /// <summary>
    /// Fecha y hora asociada a Committed.
    /// </summary>
    public DateTimeOffset? CommittedAt { get; set; }
    /// Valor almacenado en Summary.
    /// </summary>
    public string Summary { get; set; } = string.Empty;

    [JsonIgnore]
    public MatrixGroup? MatrixGroup { get; private set; }

    [JsonIgnore]
    public SecurityMatrix? SecurityMatrix { get; private set; }

    [JsonIgnore]
    public MatrixTemplate? MatrixTemplate { get; private set; }

    [JsonIgnore]
    public SecurityMatrixVersion? CreatedVersion { get; private set; }

    [JsonIgnore]
    public ICollection<MatrixImportFile>? Files { get; private set; }

    [JsonIgnore]
    public ICollection<MatrixImportRow>? Rows { get; private set; }

    [JsonIgnore]
    public ICollection<MatrixImportWarning>? Warnings { get; private set; }

    [JsonIgnore]
    public MatrixImportCommit? Commit { get; private set; }

    [JsonIgnore]
    public ICollection<MatrixImportChange>? Changes { get; private set; }
}
