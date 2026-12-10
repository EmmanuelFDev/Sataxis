using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Compañía o razón organizativa principal a la que pertenecen personas y estructuras.
/// </summary>
public sealed class Company : PublicEntity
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
    /// Nombre asociado a Legal.
    /// </summary>
    public string LegalName { get; set; } = string.Empty;
    /// <summary>
    /// Identificador opcional asociado a Tax.
    /// </summary>
    public string? TaxId { get; set; }
    /// <summary>
    /// Descripción funcional de la entidad.
    /// </summary>
    public string Description { get; set; } = string.Empty;

    /// <summary>
    /// Tipos de unidad organizativa configurados para la empresa.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<OrganizationUnitType>? OrganizationUnitTypes { get; private set; }

    /// <summary>
    /// Procesos de negocio configurados para la empresa.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<BusinessProcess>? BusinessProcesses { get; private set; }

    /// <summary>
    /// Unidades organizativas pertenecientes a la empresa.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<OrganizationUnit>? OrganizationUnits { get; private set; }

    /// <summary>
    /// Centros de costo pertenecientes a la empresa.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<CostCenter>? CostCenters { get; private set; }

    /// <summary>
    /// Personas vinculadas directamente con la empresa.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<Person>? Persons { get; private set; }
}
