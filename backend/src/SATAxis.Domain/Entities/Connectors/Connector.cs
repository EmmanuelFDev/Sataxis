using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Perfil operativo que extrae o modifica accesos mediante una conexión técnica.
/// </summary>
public sealed class Connector : PublicEntity
{
    public bool CreationPending { get; set; }

    [JsonIgnore]
    public Guid AccountSourceRevision { get; set; } = Guid.NewGuid();
    /// <summary>
    /// Código que identifica la entidad dentro de su ámbito funcional.
    /// </summary>
    public string Code { get; set; } = string.Empty;
    /// <summary>
    /// Nombre de la entidad.
    /// </summary>
    public string Name { get; set; } = string.Empty;
    /// <summary>
    /// Identificador obligatorio de la conexión técnica utilizada por el perfil.
    /// </summary>
    public long TechnicalConnectionId { get; set; }
    /// <summary>Responsable técnico propio, independiente del responsable de Plataforma.</summary>
    [JsonIgnore]
    public long? TechnicalOwnerPersonId { get; set; }
    [JsonIgnore]
    public Person? TechnicalOwnerPerson { get; set; }
    /// <summary>
    /// Estado actual de la entidad.
    /// </summary>
    public string Status { get; set; } = "Active";
    /// <summary>
    /// Valor almacenado en ReadOnlyMode.
    /// </summary>
    public bool ReadOnlyMode { get; set; } = true;
    /// <summary>
    /// Fecha y hora asociada a SupportsRemediati.
    /// </summary>
    public bool SupportsRemediation { get; set; }
    /// <summary>
    /// Configuración no sensible de captura, mapeo y defaults operativos.
    /// </summary>
    [JsonIgnore]
    public string OperationalConfigurationJson { get; set; } = "{}";
    /// <summary>
    /// Descripción funcional de la entidad.
    /// </summary>
    public string Description { get; set; } = string.Empty;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TechnicalConnection TechnicalConnection { get; private set; } = null!;

    [JsonIgnore]
    public ICollection<ConnectorOperationConfiguration>? OperationConfigurations { get; private set; }

    [JsonIgnore]
    public ICollection<ConnectorRun>? Runs { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<BusinessApplicationConnector>? BusinessApplicationConnectors { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<TechnicalRole>? TechnicalRoles { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<TechnicalPermission>? TechnicalPermissions { get; private set; }
}
