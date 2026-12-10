using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>Evidencia inmutable de descubrimiento de un Conector dentro de una ejecución de certificación.</summary>
public sealed class AccountDiscoveryExecution : PublicEntity
{
    public CertificationCampaignRun? CertificationCampaignRun { get; set; }
    public Connector? Connector { get; set; }
    public long CertificationCampaignRunId { get; set; }
    public long ConnectorId { get; set; }
    public Guid? InheritedExecutionId { get; set; }
    public string PolicySnapshotJson { get; set; } = "{}";
    public string PersonInputsJson { get; set; } = "[]";
    public string PersonCoverageJson { get; set; } = "[]";
    public string ApplicationIdsJson { get; set; } = "[]";
    public string SourceRevision { get; set; } = "";
    public string ExternalScope { get; set; } = "";
    public string ExternalAccountIdType { get; set; } = "";
    public string Status { get; set; } = "Preparing";
    public string Error { get; set; } = "";
    public long EnumeratedCount { get; set; }
    public long ComparedCount { get; set; }
    public long BatchCount { get; set; }
    public long ElapsedMilliseconds { get; set; }
    public bool EnumerationComplete { get; set; }
    public DateTimeOffset StartedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? FinishedAt { get; set; }
}
