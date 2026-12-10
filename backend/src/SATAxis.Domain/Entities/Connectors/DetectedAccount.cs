using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Evidencia normalizada de una cuenta observada durante una ejecución de conector.
/// Registra su estado puntual y las correlaciones logradas con el catálogo de SATAxis.
/// </summary>
public sealed class DetectedAccount : BaseEntity
{
    /// <summary>
    /// Ejecución del conector que produjo esta observación.
    /// </summary>
    public long ConnectorRunId { get; set; }
    /// <summary>
    /// Cuenta gobernada de SATAxis con la que se pudo vincular la cuenta observada.
    /// </summary>
    public long? AccountId { get; set; }
    /// <summary>
    /// Persona propietaria o asociada a la cuenta cuando pudo determinarse durante la normalización.
    /// </summary>
    public long? PersonId { get; set; }
    /// <summary>
    /// Identificador de la cuenta en el sistema de origen.
    /// </summary>
    public string ExternalId { get; set; } = string.Empty;
    /// <summary>
    /// Nombre de usuario normalizado utilizado para mostrar y correlacionar la cuenta externa.
    /// </summary>
    public string Username { get; set; } = string.Empty;
    /// <summary>
    /// Dominio, tenant o ámbito externo al que pertenece el nombre de usuario.
    /// </summary>
    public string Domain { get; set; } = string.Empty;
    /// <summary>
    /// Estado de la cuenta según los datos obtenidos en esta ejecución.
    /// </summary>
    public string Status { get; set; } = "Active";
    /// <summary>
    /// Copia puntual de la clasificación privilegiada de la Cuenta gobernada al momento de la captura.
    /// </summary>
    public bool IsPrivileged { get; set; }
    /// <summary>
    /// Último inicio de sesión informado por el sistema externo al momento de la captura.
    /// </summary>
    public DateTimeOffset? LastLoginAt { get; set; }
    /// <summary>
    /// Fragmento original recibido del conector, conservado como evidencia técnica y trazabilidad.
    /// </summary>
    public string RawJson { get; set; } = "{}";

    [JsonIgnore]
    public ConnectorRun? ConnectorRun { get; private set; }

    [JsonIgnore]
    public Account? Account { get; private set; }

    [JsonIgnore]
    public Person? Person { get; private set; }

}
