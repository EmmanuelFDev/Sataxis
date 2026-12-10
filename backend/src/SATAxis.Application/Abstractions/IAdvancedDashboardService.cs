using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Abstractions;

public interface IAdvancedDashboardService
{
    Task<object> GetDashboardAsync(
        string dashboardCode,
        CancellationToken cancellationToken = default
    );

}
