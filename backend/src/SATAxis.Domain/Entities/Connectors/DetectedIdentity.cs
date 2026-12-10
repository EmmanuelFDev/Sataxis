using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Evidencia normalizada de una identidad observada durante una ejecución de conector.
/// Conserva los datos recibidos aunque no puedan vincularse con una Persona de SATAxis.
/// </summary>
public sealed class DetectedIdentity : BaseEntity
{
    /// <summary>
    /// Ejecución del conector que produjo esta observación.
    /// </summary>
    public long ConnectorRunId { get; set; }
    /// <summary>
    /// Persona de SATAxis con la que se pudo vincular la identidad; es nulo cuando no hubo coincidencia.
    /// </summary>
    public long? PersonId { get; set; }
    /// <summary>
    /// Identificador de la identidad en el sistema de origen.
    /// </summary>
    public string ExternalId { get; set; } = string.Empty;
    /// <summary>
    /// Número de empleado informado por el origen y utilizado como posible criterio de correlación.
    /// </summary>
    public string EmployeeNumber { get; set; } = string.Empty;
    /// <summary>
    /// Nombre visible informado por el sistema externo.
    /// </summary>
    public string DisplayName { get; set; } = string.Empty;
    /// <summary>
    /// Correo electrónico informado por el origen y utilizable para correlacionar la identidad.
    /// </summary>
    public string Email { get; set; } = string.Empty;
    /// <summary>
    /// Estado de la identidad según los datos obtenidos en esta ejecución.
    /// </summary>
    public string Status { get; set; } = "Active";
    /// <summary>
    /// Fragmento original recibido del conector, conservado como evidencia técnica y trazabilidad.
    /// </summary>
    public string RawJson { get; set; } = "{}";

    [JsonIgnore]
    public ConnectorRun? ConnectorRun { get; private set; }

    [JsonIgnore]
    public Person? Person { get; private set; }
}
