namespace SATAxis.Application.Certification;

public sealed record CertificationSourceCoverageRecipient(
    long PersonId,
    long AccountId,
    long BusinessApplicationId,
    long TechnicalPlatformId,
    Guid ConnectorPublicId,
    string AccountName,
    string ApplicationName,
    string TechnicalPlatformName,
    string ConnectorName);
