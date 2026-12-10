using System.Text.Json.Serialization;

namespace SATAxis.Application.Operations;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ReportValueDomain
{
    AuditAction,
    AuditModule,
    AuditEntity,
    AuditCategory,
    AuditEventType,
    Result,
    Status,
    Severity,
    Criticality,
    AccessComparison,
    EvidenceStatus,
    LoadType,
    CertificationTarget,
    MaterializationMode,
    QueryScope,
    ApplicationMode,
    PlatformProvider,
    PlatformChangeOperation,
    PlatformEvidenceStatus
}
