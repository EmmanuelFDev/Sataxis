using SATAxis.Application.Common;
using SATAxis.Application.Matrices;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public interface ISecurityMatrixExportQueryService
{
    Task<SecurityMatrixExportData?> GetAsync(
        Guid matrixId,
        bool includeOriginalFile,
        CancellationToken cancellationToken = default
    );
}
