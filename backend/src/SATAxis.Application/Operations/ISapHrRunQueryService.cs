using SATAxis.Application.Common;
using SATAxis.Application.Matrices;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public interface ISapHrRunQueryService
{
    Task<IReadOnlyList<ConnectorRunPublicResponse>> GetRecentRunsAsync(
        int limit = 20,
        CancellationToken cancellationToken = default
    );
}
