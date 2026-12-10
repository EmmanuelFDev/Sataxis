using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Regla de segregación de funciones que define combinaciones de acceso conflictivas.
/// </summary>
public sealed class SoDRule : PublicEntity
{
    public bool CreationPending { get; set; }

    /// <summary>
    /// Código funcional único de la regla.
    /// </summary>
    public string Code { get; set; } = string.Empty;
    /// <summary>
    /// Nombre visible de la incompatibilidad definida.
    /// </summary>
    public string Name { get; set; } = string.Empty;
    /// <summary>
    /// Explicación del conflicto y del riesgo que busca evitar.
    /// </summary>
    public string Description { get; set; } = string.Empty;
    /// <summary>
    /// Plataforma Técnica a la que se limita la regla, cuando corresponde.
    /// </summary>
    public long? TechnicalPlatformId { get; set; }
    /// <summary>
    /// Aplicación de negocio a la que se limita la regla, cuando corresponde.
    /// </summary>
    public long? BusinessApplicationId { get; set; }
    /// <summary>
    /// Rol técnico que ocupa el primer lado de la incompatibilidad.
    /// </summary>
    public long? FirstTechnicalRoleId { get; set; }
    /// <summary>
    /// Rol técnico que ocupa el segundo lado de la incompatibilidad.
    /// </summary>
    public long? SecondTechnicalRoleId { get; set; }
    /// <summary>
    /// Permiso técnico que ocupa el primer lado de la incompatibilidad.
    /// </summary>
    public long? FirstTechnicalPermissionId { get; set; }
    /// <summary>
    /// Permiso técnico que ocupa el segundo lado de la incompatibilidad.
    /// </summary>
    public long? SecondTechnicalPermissionId { get; set; }
    /// <summary>
    /// Tipo de combinación incompatible definida por la regla.
    /// </summary>
    public string IncompatibilityType { get; set; } = "MutuallyExclusiveRoles";
    /// <summary>
    /// Origen de la definición: manual, importada o sugerida.
    /// </summary>
    public string DefinitionSource { get; set; } = "Manual";
    /// <summary>
    /// Versión de matriz que sugirió la regla, cuando fue generada desde una matriz.
    /// </summary>
    public long? SuggestedBySecurityMatrixVersionId { get; set; }
    /// <summary>
    /// Severidad operativa del incumplimiento.
    /// </summary>
    public string Severity { get; set; } = "High";
    /// <summary>
    /// Indica si conservar la combinación exige una excepción de acceso aprobada.
    /// </summary>
    public bool RequiresAccessException { get; set; } = true;
    /// <summary>
    /// Inicio opcional de vigencia de la regla.
    /// </summary>
    public DateTimeOffset? ValidFrom { get; set; }
    /// <summary>
    /// Fin opcional de vigencia de la regla.
    /// </summary>
    public DateTimeOffset? ValidTo { get; set; }
    /// <summary>
    /// Estado del ciclo de vida de la regla.
    /// </summary>
    public string Status { get; set; } = "Active";

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TechnicalPlatform? TechnicalPlatform { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public BusinessApplication? BusinessApplication { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TechnicalRole? FirstTechnicalRole { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TechnicalRole? SecondTechnicalRole { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TechnicalPermission? FirstTechnicalPermission { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TechnicalPermission? SecondTechnicalPermission { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SecurityMatrixVersion? SuggestedBySecurityMatrixVersion { get; private set; }
}
