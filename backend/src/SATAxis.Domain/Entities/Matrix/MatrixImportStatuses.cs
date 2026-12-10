namespace SATAxis.Domain.Entities;

public static class MatrixImportStatuses
{
    public const string Uploaded = "Uploaded";
    public const string Parsed = "Parsed";
    public const string MappingPending = "MappingPending";
    public const string Validating = "Validating";
    public const string ValidatedWithErrors = "ValidatedWithErrors";
    public const string ReadyToCommit = "ReadyToCommit";
    public const string Committed = "Committed";
    public const string Cancelled = "Cancelled";
    public const string Failed = "Failed";
}
