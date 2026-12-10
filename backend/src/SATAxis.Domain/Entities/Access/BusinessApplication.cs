using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Aplicación de negocio administrada por SATAxis y cuyo alcance técnico se deriva de sus Conectores.
/// </summary>
public sealed class BusinessApplication : PublicEntity
{
    public bool CreationPending { get; set; }
    [NotMapped]
    public Guid? ModelChangeTaskId { get; set; }
    [NotMapped]
    public string? ModelChangeStatus { get; set; }
    /// <summary>
    /// Código estable con el que SATAxis identifica la aplicación en relaciones, búsquedas y reportes.
    /// </summary>
    public string Code { get; set; } = string.Empty;
    /// <summary>
    /// Nombre visible de la aplicación de negocio.
    /// </summary>
    public string Name { get; set; } = string.Empty;
    /// <summary>
    /// Plataformas derivadas de los Conectores asociados; no son editables.
    /// </summary>
    [NotMapped]
    [JsonPropertyName("technicalPlatformIds")]
    public IReadOnlyList<Guid> TechnicalPlatformPublicIds { get; set; } = [];
    /// <summary>
    /// Procesos de Negocio seleccionados al crear o modificar la Aplicación.
    /// La relación persistente BusinessApplicationBusinessProcess es la autoridad.
    /// </summary>
    [NotMapped]
    [JsonIgnore]
    public IReadOnlyList<long> BusinessProcessIds { get; set; } = [];
    [NotMapped]
    [JsonPropertyName("businessProcessIds")]
    public IReadOnlyList<Guid> BusinessProcessPublicIds { get; set; } = [];
    /// <summary>
    /// Descripción del proceso o capacidad de negocio soportado por la aplicación.
    /// </summary>
    public string Description { get; set; } = string.Empty;
    /// <summary>
    /// Criticidad de negocio utilizada para priorizar certificaciones, hallazgos y remediaciones.
    /// </summary>
    public string Criticality { get; set; } = "Medium";
    /// <summary>
    /// Identificador de la Persona responsable funcional.
    /// </summary>
    [JsonIgnore]
    public long? FunctionalOwnerPersonId { get; set; }
    [NotMapped]
    [JsonPropertyName("functionalOwnerPersonId")]
    public Guid? FunctionalOwnerPersonPublicId { get; set; }
    /// <summary>
    /// Identificador de la Persona responsable técnica.
    /// </summary>
    [JsonIgnore]
    public long? TechnicalOwnerPersonId { get; set; }
    [NotMapped]
    [JsonPropertyName("technicalOwnerPersonId")]
    public Guid? TechnicalOwnerPersonPublicId { get; set; }
    [NotMapped]
    [JsonPropertyName("deletionPending")]
    public bool DeletionPending { get; set; }
    [NotMapped]
    [JsonPropertyName("deletionTaskId")]
    public Guid? DeletionTaskId { get; set; }
    [NotMapped]
    [JsonPropertyName("stateChangePending")]
    public bool StateChangePending { get; set; }
    [NotMapped]
    [JsonPropertyName("stateChangeTaskId")]
    public Guid? StateChangeTaskId { get; set; }
    [NotMapped]
    [JsonPropertyName("pendingStateOperation")]
    public string? PendingStateOperation { get; set; }
    [NotMapped]
    [JsonPropertyName("effectiveState")]
    public ConfiguredEffectiveState EffectiveState { get; set; } = new(
        "Inactive",
        "Inactive",
        [new("ConfiguredInactive", "La Aplicación está configurada como inactiva.")]);
    /// <summary>
    /// Estado de disponibilidad de la aplicación dentro del catálogo de SATAxis.
    /// </summary>
    public string Status { get; set; } = "Active";
    /// <summary>
    /// Frecuencia recomendada o exigida para certificar los accesos de la aplicación.
    /// </summary>
    public string CertificationFrequency { get; set; } = "Quarterly";

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Person? FunctionalOwnerPerson { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Person? TechnicalOwnerPerson { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<BusinessApplicationBusinessProcess>? BusinessProcessLinks { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<BusinessApplicationConnector>? ConnectorLinks { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<TechnicalAccessResource>? TechnicalAccessResources { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<TechnicalRole>? TechnicalRoles { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<TechnicalPermission>? TechnicalPermissions { get; private set; }
}
