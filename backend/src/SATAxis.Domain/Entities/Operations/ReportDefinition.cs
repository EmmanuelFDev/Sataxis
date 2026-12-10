using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Definición parametrizable de un reporte disponible en el sistema.
/// </summary>
public sealed class ReportDefinition : PublicEntity
{
    [NotMapped]
    [JsonPropertyName("deletionPending")]
    public bool DeletionPending { get; set; }

    [NotMapped]
    [JsonPropertyName("deletionTaskId")]
    public Guid? DeletionTaskId { get; set; }

    /// <summary>
    /// Código que identifica la entidad dentro de su ámbito funcional.
    /// </summary>
    public string Code { get; set; } = string.Empty;
    public bool CreationPending { get; set; }
    /// <summary>
    /// Nombre de la entidad.
    /// </summary>
    public string Name { get; set; } = string.Empty;
    /// <summary>
    /// Descripción funcional de la entidad.
    /// </summary>
    public string Description { get; set; } = string.Empty;
    /// <summary>
    /// Valor almacenado en Category.
    /// </summary>
    public string Category { get; set; } = "General";
    /// <summary>
    /// Fecha y hora asociada a DefaultForm.
    /// </summary>
    public string DefaultFormat { get; set; } = "CSV";
    /// <summary>
    /// Tipo asociado a Query.
    /// </summary>
    public string QueryType { get; set; } = string.Empty;
    /// <summary>
    /// Indica si se cumple la condición Active.
    /// </summary>
    public bool IsActive { get; set; } = true;
}
