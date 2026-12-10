using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Abstractions;

public interface ISoDService
{
    Task<SoDScanResultDto> RunScanAsync(
        RunSoDScanRequest request,
        CancellationToken cancellationToken = default
    );

}
