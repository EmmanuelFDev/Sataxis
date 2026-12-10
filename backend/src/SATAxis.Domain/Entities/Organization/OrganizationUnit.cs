using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Única unidad jerárquica de la organización, con tipo configurable, posible unidad padre y responsable.
/// </summary>
public sealed class OrganizationUnit : PublicEntity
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
    /// Identificador asociado a OrganizationUnitType.
    /// </summary>
    public long OrganizationUnitTypeId { get; set; }
    /// <summary>
    /// Identificador opcional de la Unidad Organizativa padre.
    /// </summary>
    public long? ParentOrganizationUnitId { get; set; }
    /// <summary>
    /// Identificador opcional asociado a Company.
    /// </summary>
    public long? CompanyId { get; set; }
    /// <summary>
    /// Identificador opcional de la persona responsable.
    /// </summary>
    public long? ResponsiblePersonId { get; set; }
    /// <summary>
    /// Estado actual de la entidad.
    /// </summary>
    public string Status { get; set; } = "Active";
    public bool CreationPending { get; set; }
    /// <summary>
    /// Descripción funcional de la entidad.
    /// </summary>
    public string Description { get; set; } = string.Empty;

    /// <summary>
    /// Tipo configurado para la unidad organizativa.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public OrganizationUnitType? OrganizationUnitType { get; private set; }

    /// <summary>
    /// Unidad organizativa padre, cuando existe.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public OrganizationUnit? ParentOrganizationUnit { get; private set; }

    /// <summary>
    /// Unidades organizativas hijas directas.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<OrganizationUnit>? ChildOrganizationUnits { get; private set; }

    /// <summary>
    /// Empresa a la que pertenece la unidad organizativa, cuando existe.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Company? Company { get; private set; }

    /// <summary>
    /// Persona responsable de la unidad organizativa, cuando existe.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Person? ResponsiblePerson { get; private set; }

    /// <summary>
    /// Pares que habilitan posiciones dentro de la unidad organizativa.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<OrganizationUnitPosition>? OrganizationUnitPositions { get; private set; }
}
