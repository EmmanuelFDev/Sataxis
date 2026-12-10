using System.Text.Json.Serialization;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Operations;

public sealed record AccessRemediationManualCompletionRequest(
    string ResultSummary,
    string Comment,
    string? EvidenceReference = null
);
