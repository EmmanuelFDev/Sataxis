using SATAxis.Application.Certification;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Services;

internal static class CertificationEvidencePackageViewProjector
{
    internal static CertificationEvidencePackageView? Project(
        CertificationEvidencePackage? package
    )
    {
        return package is null
            ? null
            : new CertificationEvidencePackageView(
                package.PublicId,
                package.PackageNumber,
                package.Name,
                package.Status,
                package.GeneratedAt,
                CertificationScopeSnapshotProjector.ToPublicJson(package.ScopeSummaryJson),
                package.IntegrityHash,
                package.StorageReference);
    }
}
