using SATAxis.Sap.Contracts;

namespace SATAxis.Infrastructure.Services.Sap;

public sealed record SapRoleWriteResult(string Status, string ErrorCode, string Message)
{
    public bool Success => Status is "Applied" or "NoChange";
    public bool MutationPossible { get; init; }
    public bool Retryable => false;
    public string TechnicalErrorType { get; init; } = "";
    public IReadOnlyList<SapRoleAssignment> Before { get; init; } = Array.Empty<SapRoleAssignment>();
    public IReadOnlyList<SapRoleAssignment> Proposed { get; init; } = Array.Empty<SapRoleAssignment>();
    public IReadOnlyList<SapRoleAssignment> Observed { get; init; } = Array.Empty<SapRoleAssignment>();
    public IReadOnlyList<SapReturnMessage> Returns { get; init; } = Array.Empty<SapReturnMessage>();
}
