using SATAxis.Application.Operations;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

public sealed class RecipientRetentionQueries(SataxisDbContext db) : IRecipientRetentionQueries
{
    public Task<RecipientRetentionDefaults> GetDefaultsAsync(CancellationToken cancellationToken = default)
        => RecipientRetentionPolicyResolver.ReadDefaultsAsync(db, cancellationToken);
    public Task<RecipientRetentionReviewResultsPage?> GetResultsAsync(Guid id, int page, int pageSize, CancellationToken cancellationToken = default)
        => RecipientRetentionReviewQuery.ReadAsync(db, id, page, pageSize, cancellationToken);
}
