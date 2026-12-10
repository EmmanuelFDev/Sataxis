namespace SATAxis.Application.Operations;

public sealed record RecipientRetentionReviewResultsPage(
    IReadOnlyList<RecipientRetentionReviewEntry> Items, int Total, int Page, int PageSize,
    int Reviewed, int Retired, int Retained, int PendingVerification, int Failed, int Omitted, bool IsFinal);
