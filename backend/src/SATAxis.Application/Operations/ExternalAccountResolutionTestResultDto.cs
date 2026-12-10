using System.Text.Json.Serialization;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Operations;

public sealed record ExternalAccountResolutionTestResultDto(
    bool Success,
    int MatchCount,
    string ResolutionStatus,
    string ExternalAccountId,
    string ExternalAccountIdType,
    string ExternalAccountScope,
    string ResolvedAccountName,
    string ExternalAccountStatus,
    string Message
);
