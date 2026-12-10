using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Proceso de negocio utilizado para clasificar Tribes y Aplicaciones.
/// </summary>
public sealed class BusinessProcess : PublicEntity
{
    public long? CompanyId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Status { get; set; } = "Active";
    /// <summary>Alta reservada sin definición efectiva hasta aplicar su propuesta.</summary>
    public bool CreationPending { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Company? Company { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<AgileTribeBusinessProcess>? AgileTribeLinks { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<BusinessApplicationBusinessProcess>? BusinessApplicationLinks { get; private set; }
}
