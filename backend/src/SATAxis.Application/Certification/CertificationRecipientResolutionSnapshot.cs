using System.Text.Json.Serialization;

namespace SATAxis.Application.Certification;

public sealed record CertificationRecipientResolutionSnapshot(
    string Status,
    string ReasonCode,
    Guid BusinessApplicationId,
    string BusinessApplicationCode,
    string BusinessApplicationName,
    Guid ConnectorId,
    string ConnectorCode,
    string ConnectorName,
    int CandidateCount,
    Guid? AccountId,
    string AccountName,
    string AccountTechnicalConnectionResolutionStatus,
    string ExternalAccountId,
    string ExternalAccountIdType,
    string ExternalScope,
    Guid? RelatedDeviationId = null,
    [property: JsonIgnore] long? BusinessApplicationConnectorInternalId = null
);
