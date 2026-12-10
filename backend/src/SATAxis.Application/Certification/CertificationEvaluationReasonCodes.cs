using SATAxis.Domain.Entities;

namespace SATAxis.Application.Certification;

public static class CertificationEvaluationReasonCodes
{
    public const string MissingRecipientAccount = AccessDeviationTypes.MissingRecipientAccount;
    public const string AmbiguousRecipientAccount = AccessDeviationTypes.AmbiguousRecipientAccount;
    public const string MissingApplicationConnector = "MissingApplicationConnector";
    public const string MissingSourceEvidence = "MissingSourceEvidence";
    public const string UnverifiedExternalIdentity = "UnverifiedExternalIdentity";
    public const string ExternalAccountNotIdentified = "ExternalAccountNotIdentified";
    public const string UnknownComparisonResult = "UnknownComparisonResult";
    public const string ExternalAccountAbsent = "ExternalAccountAbsent";
    public const string PermissionNotObserved = "PermissionNotObserved";
    public const string ConflictingAccountEvidence = "ConflictingAccountEvidence";
}
