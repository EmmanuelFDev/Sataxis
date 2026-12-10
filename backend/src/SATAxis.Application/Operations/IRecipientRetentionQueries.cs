namespace SATAxis.Application.Operations;

public interface IRecipientRetentionQueries
{
    Task<RecipientRetentionDefaults> GetDefaultsAsync(CancellationToken cancellationToken = default);
    Task<RecipientRetentionReviewResultsPage?> GetResultsAsync(Guid id, int page, int pageSize, CancellationToken cancellationToken = default);
}
