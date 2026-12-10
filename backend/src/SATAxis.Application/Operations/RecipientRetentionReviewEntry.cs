namespace SATAxis.Application.Operations;

public sealed record RecipientRetentionReviewEntry(Guid EntryId, Guid AccountId, string AccountName,
    Guid ApplicationId, string ApplicationName, Guid ConnectorId, string ConnectorName, string Outcome, string Reason);
