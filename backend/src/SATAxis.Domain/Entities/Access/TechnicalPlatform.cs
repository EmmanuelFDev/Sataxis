using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Plataforma técnica administrada que agrupa aplicaciones, cuentas, accesos y conectores.
/// </summary>
public sealed class TechnicalPlatform : PublicEntity
{
    public bool CreationPending { get; set; }

    /// <summary>
    /// Código estable con el que SATAxis identifica la plataforma en relaciones, búsquedas e integraciones.
    /// </summary>
    public string Code { get; set; } = string.Empty;
    /// <summary>
    /// Nombre visible de la plataforma para administración y certificación.
    /// </summary>
    public string Name { get; set; } = string.Empty;
    /// <summary>
    /// Clasificación tecnológica de la plataforma, por ejemplo directorio, base de datos, aplicación o infraestructura.
    /// </summary>
    public string Type { get; set; } = "Application";
    /// <summary>
    /// Descripción del servicio tecnológico y del alcance de accesos gobernado por SATAxis.
    /// </summary>
    public string Description { get; set; } = string.Empty;
    /// <summary>
    /// Criticidad asignada a la plataforma para priorizar controles, certificaciones y remediaciones.
    /// </summary>
    public string Criticality { get; set; } = "Medium";
    /// <summary>
    /// Identificador de la Persona responsable técnica.
    /// </summary>
    public long? TechnicalOwnerPersonId { get; set; }
    /// <summary>
    /// Identificador de la Persona responsable funcional.
    /// </summary>
    public long? FunctionalOwnerPersonId { get; set; }
    /// <summary>
    /// Identificador de la Persona responsable de seguridad.
    /// </summary>
    public long? SecurityOwnerPersonId { get; set; }
    /// <summary>
    /// Entorno operativo de la plataforma, por ejemplo Producción o Prueba.
    /// </summary>
    public string Environment { get; set; } = "Production";
    /// <summary>
    /// Estado de disponibilidad de la plataforma dentro del catálogo de SATAxis.
    /// </summary>
    public string Status { get; set; } = "Active";

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Person? TechnicalOwnerPerson { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Person? FunctionalOwnerPerson { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Person? SecurityOwnerPerson { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<TechnicalConnection>? TechnicalConnections { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<Account>? Accounts { get; private set; }

}
