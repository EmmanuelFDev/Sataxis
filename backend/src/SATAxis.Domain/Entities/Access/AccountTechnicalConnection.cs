using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Identidad externa de una Cuenta resuelta por un Conector concreto.
/// </summary>
public sealed class AccountTechnicalConnection : BaseEntity
{
    public long AccountId { get; set; }
    public long TechnicalConnectionId { get; set; }
    public long ConnectorId { get; set; }
    public string? ExternalAccountId { get; set; }
    public string? ExternalAccountIdType { get; set; }
    public string? ExternalScope { get; set; }
    public string? ObservedAccountName { get; set; }
    public string? ObservedStatus { get; set; }
    public string ResolutionStatus { get; set; } = AccountTechnicalConnectionResolutionStatuses.PendingResolution;
    public string Source { get; set; } = "Manual";
    public DateTimeOffset? DiscoveredAt { get; set; }
    public DateTimeOffset? LastReconciledAt { get; set; }
    public string? LastOperationStatus { get; set; }
    [JsonIgnore]
    public string ResolutionEvidenceJson { get; set; } = "{}";

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Account? Account { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TechnicalConnection? TechnicalConnection { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Connector? Connector { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<ApplicationConnectorAccountRecipient>? AccountRecipients { get; private set; }
}
