using System.Text.Json.Serialization;
using SATAxis.Application.Common;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record AccessChangeApprovalDecisionRequest(
    string? Comment = null,
    Guid? WorkflowId = null, int? ExpectedLevel = null, Guid? ObligationId = null, Guid? CycleId = null, string? RowVersion = null
);
