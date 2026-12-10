using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>Aparición inmutable de un desvío en una evaluación concreta.</summary>
public sealed class AccessDeviationDetection : PublicEntity
{
    public long AccessDeviationCaseId { get; set; }
    public long AccessDeviationId { get; set; }
    public string OriginKey { get; set; } = string.Empty;
    public long? CertificationCampaignRunId { get; set; }
    public long? AccessReconciliationRunId { get; set; }
    public DateTimeOffset DetectedAt { get; set; }
    public DateTimeOffset EvidenceAt { get; set; }
    public string ComparisonResult { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Severity { get; set; } = "Medium";
    [JsonIgnore] public AccessDeviationCase Case { get; set; } = null!;
    [JsonIgnore] public AccessDeviation Deviation { get; set; } = null!;
}
