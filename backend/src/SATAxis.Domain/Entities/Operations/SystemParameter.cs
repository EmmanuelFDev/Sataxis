using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Parámetro global de configuración persistido por clave.
/// </summary>
public sealed class SystemParameter : BaseEntity
{
    /// <summary>
    /// Valor almacenado en Key.
    /// </summary>
    public string Key { get; set; } = string.Empty;
    /// <summary>
    /// Valor almacenado en Value.
    /// </summary>
    public string Value { get; set; } = string.Empty;
    /// <summary>
    /// Tipo asociado a Value.
    /// </summary>
    public string ValueType { get; set; } = "String";
    /// <summary>
    /// Indica si se cumple la condición Sensitive.
    /// </summary>
    public bool IsSensitive { get; set; }
    /// <summary>
    /// Descripción funcional de la entidad.
    /// </summary>
    public string Description { get; set; } = string.Empty;
    /// <summary>
    /// Valor almacenado en Group.
    /// </summary>
    public string Group { get; set; } = "General";
    /// <summary>
    /// Indica si se cumple la condición Editable.
    /// </summary>
    public bool IsEditable { get; set; } = true;
}
