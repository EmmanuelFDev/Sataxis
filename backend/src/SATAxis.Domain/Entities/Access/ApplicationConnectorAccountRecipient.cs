using SATAxis.Domain.Common;
using System.Text.Json.Serialization;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Cuenta receptora elegida para una Persona y una vinculación Aplicación-Conector.
/// </summary>
public sealed class ApplicationConnectorAccountRecipient : BaseEntity
{
    public long PersonId { get; set; }
    public long BusinessApplicationConnectorId { get; set; }
    public long AccountTechnicalConnectionId { get; set; }
    public string Status { get; set; } = "Active";
    public string SelectionSource { get; set; } = ApplicationConnectorAccountRecipientSelectionSources.Manual;
    public string RetirementSnapshotJson { get; set; } = "{}";
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public BusinessApplicationConnector BusinessApplicationConnector { get; set; } = null!;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AccountTechnicalConnection AccountTechnicalConnection { get; set; } = null!;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Person? Person { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<AccountTechnicalPermissionAssignment>? TechnicalPermissionAssignments { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<AccountTechnicalRoleAssignment>? TechnicalRoleAssignments { get; private set; }
}
