using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

internal static class PersonIndependentAccessOperationQuery
{
    public static Task<IReadOnlyDictionary<long, IReadOnlyList<GovernedOperationSummaryDto>>> LoadAsync(
        SataxisDbContext db, IReadOnlyDictionary<long, IReadOnlyList<GovernedOperationSummaryDto>> visibleGoverned, CancellationToken ct)
        => IndependentAccessOperationSummaryQuery.LoadAsync(db, nameof(Person), visibleGoverned, ct);
}
