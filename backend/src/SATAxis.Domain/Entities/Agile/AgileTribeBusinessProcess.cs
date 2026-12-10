using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Proceso de negocio asociado directamente con una Tribe.
/// </summary>
public sealed class AgileTribeBusinessProcess : BaseEntity
{
    public long AgileTribeId { get; set; }
    public long BusinessProcessId { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AgileTribe? AgileTribe { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public BusinessProcess? BusinessProcess { get; private set; }
}
