using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Proceso de negocio soportado directamente por una Aplicación.
/// </summary>
public sealed class BusinessApplicationBusinessProcess : BaseEntity
{
    public long BusinessApplicationId { get; set; }
    public long BusinessProcessId { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public BusinessApplication? BusinessApplication { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public BusinessProcess? BusinessProcess { get; private set; }
}
