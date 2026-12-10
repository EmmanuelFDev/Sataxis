using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Matrices;

public sealed record SecurityMatrixApprovalResponse(
    Guid SecurityMatrixId,
    Guid SecurityMatrixVersionId,
    Guid ApproverSysUserId,
    string Decision,
    string Comment,
    DateTimeOffset DecidedAt
);
