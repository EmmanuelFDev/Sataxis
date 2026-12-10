using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Permiso técnico granular otorgable a cuentas o roles.
/// </summary>
public sealed class TechnicalPermission : PublicEntity
{
    public Guid? AccessMechanismId { get; set; }
    /// <summary>
    /// Código que identifica la entidad dentro de su ámbito funcional.
    /// </summary>
    public string Code { get; set; } = string.Empty;
    /// <summary>
    /// Nombre de la entidad.
    /// </summary>
    public string Name { get; set; } = string.Empty;
    /// <summary>
    /// Identificador asociado a la aplicación propietaria del permiso técnico.
    /// </summary>
    public long BusinessApplicationId { get; set; }
    /// <summary>
    /// Identificador asociado al conector que implementa el permiso técnico.
    /// </summary>
    public long ConnectorId { get; set; }
    /// <summary>
    /// Identificador del recurso técnico de acceso sobre el cual actúa el permiso.
    /// </summary>
    public long TechnicalAccessResourceId { get; set; }
    /// <summary>
    /// Acción semántica realizada sobre el recurso técnico.
    /// </summary>
    public string Action { get; set; } = string.Empty;
    /// <summary>Derecho solicitado sobre el recurso; separado del mecanismo y de su identidad.</summary>
    public string AccessRight { get; set; } = string.Empty;
    /// <summary>
    /// Descripción funcional de la entidad.
    /// </summary>
    public string Description { get; set; } = string.Empty;
    /// <summary>
    /// Valor almacenado en Criticality.
    /// </summary>
    public string Criticality { get; set; } = "Medium";
    /// <summary>
    /// Estado actual de la entidad.
    /// </summary>
    public string Status { get; set; } = "Active";

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public BusinessApplication? BusinessApplication { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Connector? Connector { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TechnicalAccessResource? TechnicalAccessResource { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<TechnicalRolePermission>? RoleLinks { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<TechnicalPermissionOperation>? Operations { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<LaborRoleTechnicalPermissionRequirement>? LaborRoleRequirements { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<AgileStructureRoleTechnicalPermission>? AgileStructureRoleLinks { get; private set; }
}
