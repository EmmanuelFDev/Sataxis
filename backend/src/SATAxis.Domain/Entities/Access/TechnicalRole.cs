using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Rol técnico asignable que reúne permisos o requiere otros roles.
/// </summary>
public sealed class TechnicalRole : PublicEntity
{
    public string Action { get; set; } = string.Empty;
    public string AccessRight { get; set; } = string.Empty;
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
    /// Determina si el rol sólo agrupa contenidos o también representa un acceso físico de plataforma.
    /// </summary>
    public string MaterializationMode { get; set; } = TechnicalRoleMaterializationModes.LogicalContainer;
    /// <summary>
    /// Alcance predeterminado usado por las operaciones que no definen uno específico.
    /// </summary>
    public string DefaultTargetScope { get; set; } = TechnicalRoleOperationTargetScopes.ContentsOnly;
    /// <summary>
    /// Aplicación del destino físico. Los contenedores lógicos no tienen destino propio.
    /// </summary>
    public long? BusinessApplicationId { get; set; }
    /// <summary>
    /// Conector del destino físico. Los contenedores lógicos no tienen Conector propio.
    /// </summary>
    public long? ConnectorId { get; set; }
    /// <summary>
    /// Recurso externo opcional que identifica el acceso físico representado por el rol.
    /// </summary>
    public long? TechnicalAccessResourceId { get; set; }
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
    public ICollection<TechnicalRolePermission>? PermissionLinks { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<TechnicalRoleComposition>? ReceivingCompositions { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<TechnicalRoleComposition>? ContributingCompositions { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<TechnicalRoleOperation>? Operations { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<LaborRoleTechnicalRoleRequirement>? LaborRoleRequirements { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<AgileStructureRoleTechnicalRole>? AgileStructureRoleLinks { get; private set; }
}
