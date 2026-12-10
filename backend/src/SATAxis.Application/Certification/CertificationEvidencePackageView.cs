using System.Text.Json;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Certification;

public sealed record CertificationEvidencePackageView(
    Guid Id,
    string PackageNumber,
    string Name,
    string Status,
    DateTimeOffset GeneratedAt,
    string ScopeSummaryJson,
    string IntegrityHash,
    string StorageReference
);
