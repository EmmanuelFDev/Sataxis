namespace SATAxis.Application.Operations;

public sealed record RecipientRetentionReviewPageResult(bool HasMore, int Reviewed, int Retired,
    int Retained, int PendingVerification, string CheckpointJson);
