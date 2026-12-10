using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Archivo físico o lógico recibido dentro de una importación.
/// </summary>
public sealed class MatrixImportFile : BaseEntity
{
    /// <summary>
    /// Identificador asociado a Batch.
    /// </summary>
    public long BatchId { get; set; }
    /// <summary>
    /// Nombre asociado a File.
    /// </summary>
    public string FileName { get; set; } = string.Empty;
    /// <summary>
    /// Tipo asociado a Content.
    /// </summary>
    public string ContentType { get; set; } = string.Empty;
    /// <summary>
    /// Valor almacenado en SizeBytes.
    /// </summary>
    public long SizeBytes { get; set; }
    /// <summary>
    /// Valor almacenado en Sha256.
    /// </summary>
    public string Sha256 { get; set; } = string.Empty;
    /// Valor almacenado en ContentBase64.
    /// </summary>
    public string ContentBase64 { get; set; } = string.Empty;
    /// <summary>
    /// Fecha y hora asociada a Uploaded.
    /// </summary>
    public DateTimeOffset UploadedAt { get; set; } = DateTimeOffset.UtcNow;

    [JsonIgnore]
    public MatrixImportBatch? MatrixImportBatch { get; private set; }
}
