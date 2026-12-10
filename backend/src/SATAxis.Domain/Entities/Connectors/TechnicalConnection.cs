using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Acceso técnico reutilizable a un sistema o repositorio externo.
/// </summary>
public sealed class TechnicalConnection : PublicEntity
{
    public bool CreationPending { get; set; }

    [JsonIgnore]
    public Guid AccountSourceRevision { get; set; } = Guid.NewGuid();
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Type { get; set; } = TechnicalConnectionTypes.ActiveDirectoryLdap;

    [JsonIgnore]
    public long TechnicalPlatformId { get; set; }
    public string Status { get; set; } = "Active";

    [JsonIgnore]
    public string ConfigurationJson { get; set; } = "{}";

    public string Description { get; set; } = string.Empty;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TechnicalPlatform? TechnicalPlatform { get; private set; }

    [JsonIgnore]
    public ICollection<TechnicalConnectionParameter>? Parameters { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<Connector>? Connectors { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<AccountTechnicalConnection>? AccountTechnicalConnections { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<TechnicalAccessResource>? TechnicalAccessResources { get; private set; }

    [JsonIgnore]
    public ICollection<ConnectorRun>? Runs { get; private set; }
}
