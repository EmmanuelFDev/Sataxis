using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Parámetro tipado o sensible perteneciente a una conexión técnica.
/// </summary>
public sealed class TechnicalConnectionParameter : BaseEntity
{
    public long TechnicalConnectionId { get; set; }
    public string Key { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
    public bool IsSensitive { get; set; }
    public string ValueType { get; set; } = "String";
    public string Description { get; set; } = string.Empty;

    [JsonIgnore]
    public TechnicalConnection? TechnicalConnection { get; private set; }
}
