using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Campo esperado, tipo y reglas de una plantilla de matriz.
/// </summary>
public sealed class MatrixTemplateField : BaseEntity
{
    /// <summary>
    /// Identificador asociado a MatrixTemplate.
    /// </summary>
    public long MatrixTemplateId { get; set; }
    /// <summary>
    /// Nombre asociado a Internal.
    /// </summary>
    public string InternalName { get; set; } = string.Empty;
    /// <summary>
    /// Nombre asociado a Display.
    /// </summary>
    public string DisplayName { get; set; } = string.Empty;
    /// <summary>
    /// Tipo asociado a Field.
    /// </summary>
    public string FieldType { get; set; } = "Text";
    /// <summary>
    /// Indica si se cumple la condición Required.
    /// </summary>
    public bool IsRequired { get; set; }
    /// <summary>
    /// Valor almacenado en SortOrder.
    /// </summary>
    public int SortOrder { get; set; }
    /// <summary>
    /// Descripción funcional de la entidad.
    /// </summary>
    public string Description { get; set; } = string.Empty;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public MatrixTemplate? MatrixTemplate { get; private set; }
}
