using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class AccessImpactService
{
    public Task BeginTemporalReconciliationNoticeByInternalIdAsync(long internalTaskId, CancellationToken cancellationToken = default)
        => SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await TemporalCatalogNotice.BeginAsync(_db, internalTaskId, ct);
            return true;
        }, cancellationToken);
}
