using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Abstractions;

public interface IExternalAccountResolutionTestService
{
    Task<ExternalAccountResolutionTestResultDto?> TestByInternalIdAsync(
        long internalBusinessApplicationConnectorId,
        ExternalAccountResolutionTestRequest request,
        CancellationToken cancellationToken = default
    );
}
