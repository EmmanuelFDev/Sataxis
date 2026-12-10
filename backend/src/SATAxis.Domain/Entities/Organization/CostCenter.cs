using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Centro de costo utilizado para clasificar personas.
/// </summary>
public sealed class CostCenter : PublicEntity
{
    /// <summary>
    /// Código que identifica la entidad dentro de su ámbito funcional.
    /// </summary>
    public string Code { get; set; } = string.Empty;
    /// <summary>
    /// Nombre de la entidad.
    /// </summary>
    public string Name { get; set; } = string.Empty;
    /// <summary>
    /// Identificador opcional de la Company propietaria del centro de costo.
    /// </summary>
    public long? CompanyId { get; set; }
    /// <summary>
    /// Estado actual de la entidad.
    /// </summary>
    public string Status { get; set; } = "Active";
    /// <summary>Alta reservada que todavía no puede recibir relaciones efectivas.</summary>
    public bool CreationPending { get; set; }

    /// <summary>
    /// Empresa propietaria opcional del centro de costo.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Company? Company { get; private set; }

    /// <summary>
    /// Personas vinculadas directamente con el centro de costo.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<Person>? Persons { get; private set; }
}
