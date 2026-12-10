using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>Seguimiento operativo único; las detecciones conservan su evidencia de origen.</summary>
public sealed class AccessDeviationCase : PublicEntity
{
    public string IdentityKey { get; set; } = string.Empty;
    public string TargetKey { get; set; } = string.Empty;
    public string CaseNumber { get; set; } = string.Empty;
    public long? CompanyId { get; set; }
    public string Category { get; set; } = "Other";
    public string ComparisonResult { get; set; } = string.Empty;
    public string Status { get; set; } = AccessDeviationStatuses.Open;
    public string Severity { get; set; } = "Medium";
    public long? AssignedSysUserId { get; set; }
    public DateTimeOffset? DueDate { get; set; }
    public string ResolutionNotes { get; set; } = string.Empty;
    public DateTimeOffset FirstDetectedAt { get; set; }
    public DateTimeOffset LastDetectedAt { get; set; }
    public DateTimeOffset LastEvidenceAt { get; set; }
    public DateTimeOffset? ResolvedAt { get; set; }
    public int DetectionCount { get; set; }
    [JsonIgnore] public string StateHistoryJson { get; set; } = "[]";
    [JsonIgnore] public ICollection<AccessDeviation> Deviations { get; set; } = new List<AccessDeviation>();
    [JsonIgnore] public ICollection<AccessDeviationDetection> Detections { get; set; } = new List<AccessDeviationDetection>();
}
