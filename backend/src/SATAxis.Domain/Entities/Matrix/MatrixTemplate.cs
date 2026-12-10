using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Plantilla reutilizable que define cómo recibir una matriz.
/// </summary>
public sealed class MatrixTemplate : PublicEntity
{
    public bool CreationPending { get; set; }

    /// <summary>
    /// Código que identifica la entidad dentro de su ámbito funcional.
    /// </summary>
    public string Code { get; set; } = string.Empty;
    /// <summary>
    /// Nombre de la entidad.
    /// </summary>
    public string Name { get; set; } = string.Empty;
    /// <summary>
    /// Descripción funcional de la entidad.
    /// </summary>
    public string Description { get; set; } = string.Empty;
    /// <summary>
    /// Tipo asociado a Matrix.
    /// </summary>
    public string MatrixType { get; set; } = "ByUser";
    /// <summary>
    /// Identificador opcional de la Plataforma Técnica asociada.
    /// </summary>
    public long? TechnicalPlatformId { get; set; }
    /// <summary>
    /// Identificador opcional asociado a Application.
    /// </summary>
    public long? BusinessApplicationId { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TechnicalPlatform? TechnicalPlatform { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public BusinessApplication? BusinessApplication { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<MatrixTemplateField>? Fields { get; private set; }

    [NotMapped]
    public bool DeletionPending { get; set; }

    [NotMapped]
    public Guid? DeletionTaskId { get; set; }
}
