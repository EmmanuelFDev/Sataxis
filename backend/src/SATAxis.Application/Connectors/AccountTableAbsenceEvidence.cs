using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SATAxis.Application.Certification;

namespace SATAxis.Application.Connectors;

public sealed record AccountTableAbsenceEvidence(
    string Kind,
    Guid ConnectorId,
    Guid ConnectionId,
    Guid ConnectorSourceRevision,
    Guid ConnectionSourceRevision,
    long? ApplicationId,
    string QueryHash,
    string LookupValue,
    bool ByExternalId)
{
    private const string EvidenceKind = "AccountTableLookup";

    public static string Create(Guid connectorId, Guid connectionId, Guid connectorRevision,
        Guid connectionRevision, long applicationId, string query, string lookupValue, bool byExternalId)
        => JsonSerializer.Serialize(new AccountTableAbsenceEvidence(EvidenceKind, connectorId, connectionId,
            connectorRevision, connectionRevision,
            query.Contains("@ApplicationCode", StringComparison.OrdinalIgnoreCase) ? applicationId : null,
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(query))), lookupValue, byExternalId));

    public static AccountTableAbsenceEvidence? Read(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            var evidence = JsonSerializer.Deserialize<AccountTableAbsenceEvidence>(json);
            return evidence is { Kind: EvidenceKind, QueryHash.Length: 64 }
                && evidence.ConnectorId != Guid.Empty && evidence.ConnectionId != Guid.Empty
                && !string.IsNullOrWhiteSpace(evidence.LookupValue) ? evidence : null;
        }
        catch (JsonException) { return null; }
    }

    public bool Matches(CertificationExternalAccountAbsence absence, CertificationAccessFact fact,
        CertificationRecipientResolutionSnapshot recipient)
        => ConnectorId == recipient.ConnectorId
            && (!ApplicationId.HasValue || ApplicationId == fact.BusinessApplicationId)
            && (ByExternalId
                ? LookupValue == recipient.ExternalAccountId
                : string.IsNullOrEmpty(recipient.ExternalAccountId) && LookupValue == recipient.AccountName
                    && LookupValue == absence.AccountName);
}
