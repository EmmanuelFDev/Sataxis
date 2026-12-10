using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Evidencia normalizada de un acceso técnico observado para una cuenta durante una
/// ejecución de conector. Puede corresponderse con un Permiso Técnico, con un Rol
/// Técnico gobernado o permanecer sólo como acceso externo detectado.
/// </summary>
public sealed class DetectedTechnicalAccess : BaseEntity
{
    /// <summary>
    /// Ejecución del conector que produjo esta observación.
    /// </summary>
    public long ConnectorRunId { get; set; }
    /// <summary>
    /// Persona relacionada con la cuenta observada cuando pudo determinarse.
    /// </summary>
    public long? PersonId { get; set; }
    /// <summary>
    /// Cuenta gobernada de SATAxis con la que se vinculó el acceso observado.
    /// </summary>
    public long? AccountId { get; set; }
    /// <summary>
    /// Sistema externo en el que fue observado el acceso.
    /// </summary>
    public long? TechnicalPlatformId { get; set; }
    /// <summary>
    /// Aplicación concreta en la que fue observado el acceso, cuando el origen permite determinarla.
    /// </summary>
    public long? BusinessApplicationId { get; set; }
    /// <summary>
    /// Rol Técnico de SATAxis reconocido como equivalente al acceso detectado.
    /// </summary>
    public long? TechnicalRoleId { get; set; }
    /// <summary>
    /// Permiso Técnico de SATAxis reconocido como equivalente al acceso detectado.
    /// </summary>
    public long? TechnicalPermissionId { get; set; }
    /// <summary>
    /// Identificador del acceso técnico en el sistema externo.
    /// </summary>
    public string ExternalTechnicalAccessId { get; set; } = string.Empty;
    /// <summary>
    /// Código normalizado del permiso, rol, perfil u otro acceso informado por el origen.
    /// </summary>
    public string TechnicalAccessCode { get; set; } = string.Empty;
    /// <summary>
    /// Nombre descriptivo del acceso técnico informado por el origen.
    /// </summary>
    public string TechnicalAccessName { get; set; } = string.Empty;
    /// <summary>
    /// Mecanismo o regla que produjo la observación normalizada.
    /// </summary>
    public string Source { get; set; } = string.Empty;
    /// <summary>
    /// Fragmento original recibido del conector, conservado como evidencia técnica y trazabilidad.
    /// </summary>
    public string RawJson { get; set; } = "{}";

    [JsonIgnore]
    public ConnectorRun? ConnectorRun { get; private set; }

    [JsonIgnore]
    public Person? Person { get; private set; }

    [JsonIgnore]
    public Account? Account { get; private set; }

    [JsonIgnore]
    public TechnicalPlatform? TechnicalPlatform { get; private set; }

    [JsonIgnore]
    public BusinessApplication? BusinessApplication { get; private set; }

    [JsonIgnore]
    public TechnicalRole? TechnicalRole { get; private set; }

    [JsonIgnore]
    public TechnicalPermission? TechnicalPermission { get; private set; }
}
