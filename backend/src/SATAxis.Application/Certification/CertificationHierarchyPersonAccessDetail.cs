using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;

namespace SATAxis.Application.Certification;

public sealed record CertificationHierarchyPersonAccessDetail(
    Guid RunId,
    string NodeKey,
    Guid PersonPublicId,
    string PersonName,
    string EmployeeNumber,
    string TechnicalPlatformName,
    string ApplicationName,
    CertificationPersonResultMetrics Metrics,
    IReadOnlyList<CertificationHierarchyAccessView> Accesses,
    long MaxEvidenceAttachmentBytes = 50L * 1024L * 1024L,
    IReadOnlyList<CertificationPersonIncident>? Incidents = null,
    [property: JsonIgnore] long? TechnicalPlatformId = null,
    [property: JsonIgnore] long? BusinessApplicationId = null
)
{
    public IReadOnlyList<CertificationEvaluation> Evaluations { get; init; } = [];
    public IReadOnlyList<CertificationAccessDeviationView> AccessDeviations { get; init; } = [];
}
