namespace SATAxis.Application.Operations;

public sealed record RecipientRetentionReviewIntent(bool Requested, long ConnectorId, long MaximumRecipientId = 0);
