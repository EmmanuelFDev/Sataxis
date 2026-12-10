using System.Text.Json.Serialization;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Operations;

public sealed record CertificationEvidencePackageResultDto(
    Guid PackageId,
    string PackageNumber,
    string IntegrityHash,
    int ItemCount
);
