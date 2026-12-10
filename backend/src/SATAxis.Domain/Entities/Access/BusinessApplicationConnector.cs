using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Relación entre una Aplicación y uno de sus Conectores. Su identidad conserva
/// las referencias de Cuentas receptoras y la historia incluso después de retirarla.
/// </summary>
public sealed class BusinessApplicationConnector : BaseEntity
{
    /// <summary>
    /// Identificador de la Aplicación de negocio que utiliza el Conector.
    /// </summary>
    public long BusinessApplicationId { get; set; }
    /// <summary>
    /// Identificador del Conector utilizado por la Aplicación.
    /// </summary>
    public long ConnectorId { get; set; }

    /// <summary>Identificador de la Aplicación en el sistema externo de este Conector.</summary>
    public string ExternalApplicationIdentifier { get; set; } = string.Empty;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public BusinessApplication BusinessApplication { get; private set; } = null!;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Connector Connector { get; private set; } = null!;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<ApplicationConnectorAccountRecipient>? AccountRecipients { get; private set; }
}
