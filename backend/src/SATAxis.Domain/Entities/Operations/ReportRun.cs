using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Ejecución concreta de un reporte con estado y resultado.
/// </summary>
public sealed class ReportRun : PublicEntity
{
    /// <summary>
    /// Número funcional único que identifica la ejecución del reporte.
    /// </summary>
    public string RunNumber { get; set; } = string.Empty;
    /// <summary>
    /// Identificador opcional asociado a ReportDefinition.
    /// </summary>
    public long? ReportDefinitionId { get; set; }
    /// <summary>
    /// Código asociado a Report.
    /// </summary>
    public string ReportCode { get; set; } = string.Empty;
    /// <summary>
    /// Fecha y hora asociada a Form.
    /// </summary>
    public string Format { get; set; } = "CSV";
    /// <summary>
    /// Estado actual de la entidad.
    /// </summary>
    public string Status { get; set; } = "Pending";
    /// <summary>
    /// Fecha y hora asociada a Requested.
    /// </summary>
    public DateTimeOffset RequestedAt { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>
    /// Fecha y hora asociada a Completed.
    /// </summary>
    public DateTimeOffset? CompletedAt { get; set; }
    /// <summary>
    /// Valor almacenado en DateFrom.
    /// </summary>
    public DateTimeOffset? DateFrom { get; set; }
    /// <summary>
    /// Valor almacenado en DateTo.
    /// </summary>
    public DateTimeOffset? DateTo { get; set; }
    /// <summary>
    /// Representación JSON de Filters.
    /// </summary>
    public string FiltersJson { get; set; } = "{}";
    /// <summary>
    /// Valor almacenado en Content.
    /// </summary>
    public string Content { get; set; } = string.Empty;
    /// <summary>
    /// Tipo asociado a Content.
    /// </summary>
    public string ContentType { get; set; } = "text/plain";
    /// <summary>
    /// Detalle del error de generación; vacío cuando la ejecución finaliza correctamente.
    /// </summary>
    public string Error { get; set; } = string.Empty;

    public Guid? CertificationRunPublicId { get; set; }
    public Guid? ExportRequestId { get; set; }
    public Guid? ExportQueueItemPublicId { get; set; }
    public Guid? ExportRequestedBySysUserPublicId { get; set; }
    public bool IncludesRestrictedSections { get; set; }
    /// <summary>Propósito validado por el productor; no se deduce del formato al enviar correo.</summary>
    public string ExportPurpose { get; set; } = ReportExportPurposes.Unspecified;

    /// <summary>Fotografía inmutable para generar y reintentar el PDF; no se expone en la API.</summary>
    [JsonIgnore]
    public string PdfSnapshotJson { get; set; } = string.Empty;

    [JsonIgnore]
    public ReportDefinition? ReportDefinition { get; private set; }
}
