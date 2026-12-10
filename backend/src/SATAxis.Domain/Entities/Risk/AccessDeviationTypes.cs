namespace SATAxis.Domain.Entities;

public static class AccessDeviationTypes
{
    public const string UnauthorizedAccess = "UnauthorizedAccess";
    public const string MissingRequiredAccess = "MissingRequiredAccess";
    public const string OrphanAccount = "OrphanAccount";
    public const string TerminatedUserWithAccess = "TerminatedUserWithAccess";
    public const string UnknownExternalAccess = "UnknownExternalAccess";
    public const string UnknownExternalUser = "UnknownExternalUser";
    public const string MatrixMismatch = "MatrixMismatch";
    public const string ManualReviewRequired = "ManualReviewRequired";
    public const string MissingRecipientAccount = "MissingRecipientAccount";
    public const string AmbiguousRecipientAccount = "AmbiguousRecipientAccount";
    public const string SoDViolation = "SoDViolation";
}
