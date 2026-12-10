using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Abstractions;

public interface ICertificationEvidencePackageService
{
    Task<CertificationEvidencePackageResultDto> GenerateAsync(
        CertificationEvidencePackageRequest request,
        CancellationToken cancellationToken = default
    );

}
