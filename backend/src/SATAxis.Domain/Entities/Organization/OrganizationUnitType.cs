using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Catálogo configurable y sin orden manual de tipos como Dirección, Gerencia, Área, Departamento, Sucursal o Sección; se presenta alfabéticamente.
/// </summary>
public sealed class OrganizationUnitType : PublicEntity
{
    /// <summary>
    /// Identificador opcional asociado a Company.
    /// </summary>
    public long? CompanyId { get; set; }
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
    /// Estado actual de la entidad.
    /// </summary>
    public string Status { get; set; } = "Active";

    /// <summary>Reserva de un alta que todavía no tiene una definición efectiva aprobada.</summary>
    public bool CreationPending { get; set; }

    /// <summary>
    /// Unidades organizativas que utilizan este tipo.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<OrganizationUnit>? OrganizationUnits { get; private set; }

    /// <summary>
    /// Empresa a la que pertenece este tipo, cuando su alcance no es global.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Company? Company { get; private set; }
}
